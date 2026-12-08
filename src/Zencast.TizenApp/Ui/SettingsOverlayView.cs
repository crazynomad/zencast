using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Localization;
using Zencast.Core.Player;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Secondary Settings & Diagnostics overlay invoked via TV remote [OK / Up / Menu] from standby.
/// Hosts remote-controllable options (device name preset cycling + native IME keyboard, speed badge,
/// buffering copy style, UI language) on the left and the /cast QR code + network diagnostics on the right.
/// </summary>
internal sealed class SettingsOverlayView
{
    private const int RowCount = 4;

    private readonly float _sx;
    private readonly float _sy;
    private readonly Action<string> _onRenameRequested;
    private readonly Action<bool?, bool?, string?> _onDisplaySettingChanged;

    private readonly TextLabel _titleLabel;
    private readonly TextLabel _subtitleLabel;
    private readonly TextLabel _footerLabel;

    private readonly View[] _rowCards = new View[RowCount];
    private readonly View[] _rowAccents = new View[RowCount];
    private readonly TextLabel[] _rowTitles = new TextLabel[RowCount];
    private readonly TextLabel[] _rowHints = new TextLabel[RowCount];
    private readonly TextLabel[] _rowValues = new TextLabel[RowCount];

    private readonly View _nameInputBox;
    private readonly TextField _nameTextField;
    private InputMethodContext? _imeContext;
    private bool _imeEventsSubscribed;
    private bool _suppressImeCommit;

    private readonly TextLabel _debugTitleLabel;
    private readonly TextLabel _debugSubtitleLabel;
    private readonly ImageView _qrImage;
    private readonly TextLabel _qrUrlLabel;
    private readonly TextLabel _networkLabel;

    private AppLanguage _language;
    private string _deviceName;
    private bool _showNetworkSpeed;
    private bool _humorousBuffering;
    private string _languagePreference;
    private int _selectedIndex;

    private bool _hasNetworkInfo;
    private string _lastIp = string.Empty;
    private bool _lastSsdpActive;
    private string _lastLogsUrl = string.Empty;

    public View Root { get; }
    public bool IsVisible { get; private set; }
    public bool IsEditingName { get; private set; }

    public SettingsOverlayView(
        Size2D windowSize,
        AppLanguage initialLanguage,
        string initialDeviceName,
        bool showNetworkSpeed,
        bool humorousBuffering,
        string languagePreference,
        Action<string> onRenameRequested,
        Action<bool?, bool?, string?> onDisplaySettingChanged)
    {
        _language = initialLanguage;
        _deviceName = initialDeviceName;
        _showNetworkSpeed = showNetworkSpeed;
        _humorousBuffering = humorousBuffering;
        _languagePreference = LanguageHelper.NormalizePreference(languagePreference);
        _onRenameRequested = onRenameRequested;
        _onDisplaySettingChanged = onDisplaySettingChanged;

        var w = windowSize.Width > 0 ? windowSize.Width : 1920;
        var h = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = w / 1920f;
        _sy = h / 1080f;

        Root = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.015f, 0.024f, 0.045f, 0.88f)
        };

        var modal = new View
        {
            Position = Pos(96, 92),
            Size = Sz(1728, 896),
            BackgroundColor = new Color(0.060f, 0.090f, 0.148f, 1.0f)
        };
        modal.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1728, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.90f)
        });

        _titleLabel = new TextLabel("")
        {
            TextColor = Color.White,
            PointSize = Pt(32),
            Position = Pos(48, 30),
            Size = Sz(700, 48)
        };
        modal.Add(_titleLabel);

        _subtitleLabel = new TextLabel("")
        {
            TextColor = new Color(0.62f, 0.72f, 0.84f, 1.0f),
            PointSize = Pt(19),
            Position = Pos(48, 80),
            Size = Sz(980, 34)
        };
        modal.Add(_subtitleLabel);

        // Left column: 4 remote-controllable setting rows
        const float rowX = 48f;
        const float rowW = 980f;
        const float rowH = 144f;
        const float rowGap = 16f;
        const float firstRowY = 132f;

        for (var i = 0; i < RowCount; i++)
        {
            var y = firstRowY + i * (rowH + rowGap);
            var card = new View
            {
                Position = Pos(rowX, y),
                Size = Sz(rowW, rowH),
                BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 1.0f)
            };

            var accent = new View
            {
                Position = Pos(0, 0),
                Size = Sz(6, rowH),
                BackgroundColor = Color.Transparent
            };
            card.Add(accent);

            var title = new TextLabel("")
            {
                TextColor = Color.White,
                PointSize = Pt(24),
                Position = Pos(28, 22),
                Size = Sz(510, 38)
            };
            card.Add(title);

            var hint = new TextLabel("")
            {
                TextColor = new Color(0.58f, 0.68f, 0.80f, 1.0f),
                PointSize = Pt(17),
                MultiLine = true,
                Position = Pos(28, 66),
                Size = Sz(520, 62)
            };
            card.Add(hint);

            var val = new TextLabel("")
            {
                TextColor = new Color(0.38f, 0.82f, 0.98f, 1.0f),
                PointSize = Pt(22),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Position = Pos(568, 38),
                Size = Sz(384, 68)
            };
            card.Add(val);

            _rowCards[i] = card;
            _rowAccents[i] = accent;
            _rowTitles[i] = title;
            _rowHints[i] = hint;
            _rowValues[i] = val;
            modal.Add(card);
        }

        // Inline TextField inside Row 0 for Samsung TV IME keyboard input
        _nameInputBox = new View
        {
            Position = Pos(568, 36),
            Size = Sz(384, 72),
            BackgroundColor = new Color(0.025f, 0.040f, 0.075f, 1.0f)
        };
        _nameInputBox.Add(new View
        {
            Position = Pos(0, 69),
            Size = Sz(384, 3),
            BackgroundColor = new Color(0.20f, 0.83f, 0.60f, 1.0f)
        });

        _nameTextField = new TextField
        {
            Position = Pos(12, 6),
            Size = Sz(360, 60),
            TextColor = Color.White,
            PlaceholderTextColor = new Color(0.50f, 0.58f, 0.70f, 1.0f),
            PointSize = Pt(22),
            MaxLength = 48,
            Focusable = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        _nameTextField.KeyEvent += OnNameFieldKeyEvent;
        _nameInputBox.Add(_nameTextField);
        _nameInputBox.Hide();
        _rowCards[0].Add(_nameInputBox);

        // Right column: QR console & network diagnostics
        var rightPanel = new View
        {
            Position = Pos(1064, 132),
            Size = Sz(616, 624),
            BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 1.0f)
        };
        rightPanel.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(616, 4),
            BackgroundColor = new Color(0.20f, 0.83f, 0.60f, 0.75f)
        });

        _debugTitleLabel = new TextLabel("")
        {
            TextColor = Color.White,
            PointSize = Pt(25),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(24, 24),
            Size = Sz(568, 38)
        };
        rightPanel.Add(_debugTitleLabel);

        _debugSubtitleLabel = new TextLabel("")
        {
            TextColor = new Color(0.62f, 0.72f, 0.84f, 1.0f),
            PointSize = Pt(16),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(24, 66),
            Size = Sz(568, 40)
        };
        rightPanel.Add(_debugSubtitleLabel);

        var qrBackdrop = new View
        {
            Position = Pos(168, 118),
            Size = Sz(280, 280),
            BackgroundColor = Color.White
        };
        _qrImage = new ImageView
        {
            Position = Pos(14, 14),
            Size = Sz(252, 252)
        };
        qrBackdrop.Add(_qrImage);
        rightPanel.Add(qrBackdrop);

        _qrUrlLabel = new TextLabel("")
        {
            TextColor = new Color(0.38f, 0.80f, 0.98f, 1.0f),
            PointSize = Pt(19),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(24, 412),
            Size = Sz(568, 40)
        };
        rightPanel.Add(_qrUrlLabel);

        var netBox = new View
        {
            Position = Pos(24, 464),
            Size = Sz(568, 136),
            BackgroundColor = new Color(0.030f, 0.045f, 0.080f, 1.0f)
        };
        _networkLabel = new TextLabel("")
        {
            TextColor = new Color(0.70f, 0.80f, 0.92f, 1.0f),
            PointSize = Pt(17),
            MultiLine = true,
            Position = Pos(18, 14),
            Size = Sz(532, 108)
        };
        netBox.Add(_networkLabel);
        rightPanel.Add(netBox);

        modal.Add(rightPanel);

        _footerLabel = new TextLabel("")
        {
            TextColor = new Color(0.60f, 0.70f, 0.82f, 1.0f),
            PointSize = Pt(19),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(48, 818),
            Size = Sz(1632, 42)
        };
        modal.Add(_footerLabel);

        Root.Add(modal);
        Root.Hide();

        ApplyLanguage(initialLanguage);
        RefreshRowValues();
        RefreshSelectionVisuals();
    }

    public void Show(string deviceName, bool showNetworkSpeed, bool humorousBuffering, string languagePreference)
    {
        SyncState(deviceName, showNetworkSpeed, humorousBuffering, languagePreference);
        _selectedIndex = 0;
        IsVisible = true;
        RefreshSelectionVisuals();
        Root.Show();
    }

    public void Hide()
    {
        if (IsEditingName)
        {
            EndNameEdit(commit: false);
        }

        IsVisible = false;
        Root.Hide();
    }

    public void SyncState(string deviceName, bool showNetworkSpeed, bool humorousBuffering, string languagePreference)
    {
        _deviceName = deviceName;
        _showNetworkSpeed = showNetworkSpeed;
        _humorousBuffering = humorousBuffering;
        _languagePreference = LanguageHelper.NormalizePreference(languagePreference);
        RefreshRowValues();
    }

    public void UpdateNetworkInfo(string ip, bool ssdpActive, string logsUrl, string castUrl, string? qrImagePath)
    {
        _hasNetworkInfo = true;
        _lastIp = ip;
        _lastSsdpActive = ssdpActive;
        _lastLogsUrl = logsUrl;

        _qrUrlLabel.Text = castUrl;
        _networkLabel.Text = ZencastStrings.StandbyNetworkInfo(_language, ip, ssdpActive, logsUrl);

        if (!string.IsNullOrEmpty(qrImagePath))
        {
            _qrImage.ResourceUrl = qrImagePath;
        }
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
        _titleLabel.Text = ZencastStrings.SettingsTitle(language);
        _subtitleLabel.Text = ZencastStrings.SettingsSubtitle(language);
        _footerLabel.Text = ZencastStrings.SettingsFooterHints(language);

        _rowTitles[0].Text = ZencastStrings.SettingsRowDeviceName(language);
        _rowHints[0].Text = IsEditingName
            ? ZencastStrings.SettingsRowDeviceNameEditingHint(language)
            : ZencastStrings.SettingsRowDeviceNameHint(language);

        _rowTitles[1].Text = ZencastStrings.SettingsRowShowSpeed(language);
        _rowHints[1].Text = ZencastStrings.SettingsRowShowSpeedHint(language);

        _rowTitles[2].Text = ZencastStrings.SettingsRowHumor(language);
        _rowHints[2].Text = ZencastStrings.SettingsRowHumorHint(language);

        _rowTitles[3].Text = ZencastStrings.SettingsRowLanguage(language);
        _rowHints[3].Text = ZencastStrings.SettingsRowLanguageHint(language);

        _debugTitleLabel.Text = ZencastStrings.SettingsDebugTitle(language);
        _debugSubtitleLabel.Text = ZencastStrings.SettingsDebugSubtitle(language);

        if (_hasNetworkInfo)
        {
            _networkLabel.Text = ZencastStrings.StandbyNetworkInfo(language, _lastIp, _lastSsdpActive, _lastLogsUrl);
        }
        else
        {
            _networkLabel.Text = ZencastStrings.StandbyNetworkLoading(language);
            _qrUrlLabel.Text = ZencastStrings.StandbyQrGenerating(language);
        }

        RefreshRowValues();
    }

    public void MoveSelection(int delta)
    {
        if (!IsVisible || IsEditingName) return;
        _selectedIndex = ((_selectedIndex + delta) % RowCount + RowCount) % RowCount;
        RefreshSelectionVisuals();
    }

    public void HandleLeftRight(int delta)
    {
        if (!IsVisible || IsEditingName) return;

        switch (_selectedIndex)
        {
            case 0:
            {
                var nextName = DeviceNamePresets.CycleName(_deviceName, delta, _language);
                _deviceName = nextName;
                RefreshRowValues();
                _onRenameRequested(nextName);
                break;
            }
            case 1:
                ToggleShowSpeed();
                break;
            case 2:
                ToggleHumorousBuffering();
                break;
            case 3:
            {
                var nextPref = DeviceNamePresets.CycleLanguage(_languagePreference, delta);
                _languagePreference = nextPref;
                RefreshRowValues();
                _onDisplaySettingChanged(null, null, nextPref);
                break;
            }
        }
    }

    public void HandleOk()
    {
        if (!IsVisible || IsEditingName) return;

        switch (_selectedIndex)
        {
            case 0:
                BeginNameEdit();
                break;
            case 1:
                ToggleShowSpeed();
                break;
            case 2:
                ToggleHumorousBuffering();
                break;
            case 3:
            {
                var nextPref = DeviceNamePresets.CycleLanguage(_languagePreference, 1);
                _languagePreference = nextPref;
                RefreshRowValues();
                _onDisplaySettingChanged(null, null, nextPref);
                break;
            }
        }
    }

    public void CancelNameEdit()
    {
        if (!IsEditingName) return;
        EndNameEdit(commit: false);
    }

    private void ToggleShowSpeed()
    {
        _showNetworkSpeed = !_showNetworkSpeed;
        RefreshRowValues();
        _onDisplaySettingChanged(_showNetworkSpeed, null, null);
    }

    private void ToggleHumorousBuffering()
    {
        _humorousBuffering = !_humorousBuffering;
        RefreshRowValues();
        _onDisplaySettingChanged(null, _humorousBuffering, null);
    }

    private void BeginNameEdit()
    {
        IsEditingName = true;
        _suppressImeCommit = false;
        _rowValues[0].Hide();
        _nameTextField.Text = _deviceName;
        _nameInputBox.Show();
        _rowHints[0].Text = ZencastStrings.SettingsRowDeviceNameEditingHint(_language);
        RefreshSelectionVisuals();

        try
        {
            FocusManager.Instance.SetCurrentFocusView(_nameTextField);
            _imeContext ??= _nameTextField.GetInputMethodContext();
            if (_imeContext is not null)
            {
                if (!_imeEventsSubscribed)
                {
                    _imeContext.StatusChanged += OnImeStatusChanged;
                    _imeEventsSubscribed = true;
                }
                _imeContext.Activate();
                _imeContext.ShowInputPanel();
            }
        }
        catch
        {
            // Software keyboard may be unavailable in headless or non-TV tests
        }
    }

    private void EndNameEdit(bool commit)
    {
        if (!IsEditingName) return;
        IsEditingName = false;
        _suppressImeCommit = true;

        var candidate = _nameTextField.Text?.Trim();
        try
        {
            if (_imeContext is not null)
            {
                if (_imeEventsSubscribed)
                {
                    _imeContext.StatusChanged -= OnImeStatusChanged;
                    _imeEventsSubscribed = false;
                }
                _imeContext.HideInputPanel();
                _imeContext.Deactivate();
            }
            FocusManager.Instance.ClearFocus();
        }
        catch
        {
            // Ignore cleanup errors
        }

        _nameInputBox.Hide();
        _rowValues[0].Show();
        _rowHints[0].Text = ZencastStrings.SettingsRowDeviceNameHint(_language);

        if (commit && !string.IsNullOrWhiteSpace(candidate))
        {
            var trimmed = candidate!.Length > 48 ? candidate.Substring(0, 48) : candidate;
            _deviceName = trimmed;
            _onRenameRequested(trimmed);
        }

        RefreshRowValues();
        RefreshSelectionVisuals();
    }

    private void OnImeStatusChanged(object? sender, InputMethodContext.StatusChangedEventArgs e)
    {
        if (!e.StatusChanged && IsEditingName && !_suppressImeCommit)
        {
            EndNameEdit(commit: true);
        }
    }

    private bool OnNameFieldKeyEvent(object? sender, View.KeyEventArgs e)
    {
        if (!IsEditingName || e.Key.State != Key.StateType.Down)
        {
            return false;
        }

        switch (e.Key.KeyPressedName)
        {
            case "Return":
            case "Enter":
            case "Select":
                EndNameEdit(commit: true);
                return true;

            case "Escape":
            case "XF86Back":
                EndNameEdit(commit: false);
                return true;

            default:
                return false;
        }
    }

    private void RefreshRowValues()
    {
        _rowValues[0].Text = $"◀  {_deviceName}  ▶";
        _rowValues[1].Text = $"◀  {ZencastStrings.SettingsToggleValue(_language, _showNetworkSpeed)}  ▶";
        _rowValues[1].TextColor = _showNetworkSpeed
            ? new Color(0.24f, 0.85f, 0.58f, 1.0f)
            : new Color(0.65f, 0.72f, 0.82f, 1.0f);

        _rowValues[2].Text = $"◀  {ZencastStrings.SettingsToggleValue(_language, _humorousBuffering)}  ▶";
        _rowValues[2].TextColor = _humorousBuffering
            ? new Color(0.24f, 0.85f, 0.58f, 1.0f)
            : new Color(0.65f, 0.72f, 0.82f, 1.0f);

        _rowValues[3].Text = $"◀  {ZencastStrings.SettingsLanguageValue(_language, _languagePreference)}  ▶";
    }

    private void RefreshSelectionVisuals()
    {
        for (var i = 0; i < RowCount; i++)
        {
            var selected = i == _selectedIndex;
            if (selected)
            {
                _rowCards[i].BackgroundColor = new Color(0.095f, 0.148f, 0.238f, 1.0f);
                _rowAccents[i].BackgroundColor = (i == 0 && IsEditingName)
                    ? new Color(0.20f, 0.83f, 0.60f, 1.0f)
                    : new Color(0.22f, 0.74f, 0.97f, 1.0f);
            }
            else
            {
                _rowCards[i].BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 1.0f);
                _rowAccents[i].BackgroundColor = Color.Transparent;
            }
        }
    }

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
