using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Localization;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// 10-foot living-room standby view showing device discovery info, QR code, and remote shortcuts.
/// </summary>
internal sealed class StandbyView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly TextLabel _subtitleLabel;
    private readonly TextLabel _badgeLabel;
    private readonly TextLabel _devicePromptLabel;
    private readonly TextLabel _deviceNameLabel;
    private readonly TextLabel _stepsHeaderLabel;
    private readonly TextLabel _stepsBodyLabel;
    private readonly TextLabel _networkLabel;
    private readonly TextLabel _statusLabel;
    private readonly TextLabel _qrTitleLabel;
    private readonly TextLabel _qrSubtitleLabel;
    private readonly TextLabel _qrUrlLabel;
    private readonly TextLabel _qrFooterLabel;
    private readonly TextLabel _remoteFooterLabel;
    private readonly ImageView _qrImage;

    private AppLanguage _language;
    private bool _hasNetworkInfo;
    private string _lastIp = string.Empty;
    private bool _lastSsdpActive;
    private string _lastLogsUrl = string.Empty;
    private bool _hasQrUrl;
    private bool _hasCustomStatus;

    public View Root { get; }

    public StandbyView(Size2D windowSize, string initialDeviceName, AppLanguage initialLanguage = AppLanguage.En)
    {
        _language = initialLanguage;
        var w = windowSize.Width > 0 ? windowSize.Width : 1920;
        var h = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = w / 1920f;
        _sy = h / 1080f;

        Root = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.035f, 0.055f, 0.095f, 1.0f)
        };

        // Top subtle accent bar
        Root.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1920, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.85f)
        });

        // Header left: Brand
        Root.Add(new TextLabel("ZENCAST")
        {
            TextColor = new Color(0.22f, 0.74f, 0.97f, 1.0f),
            PointSize = Pt(28),
            Position = Pos(96, 62),
            Size = Sz(260, 46)
        });

        _subtitleLabel = new TextLabel("")
        {
            TextColor = new Color(0.65f, 0.73f, 0.84f, 1.0f),
            PointSize = Pt(20),
            Position = Pos(330, 66),
            Size = Sz(1090, 42)
        };
        Root.Add(_subtitleLabel);

        // Header right: Status pill
        var badgeBg = new View
        {
            Position = Pos(1460, 56),
            Size = Sz(364, 52),
            BackgroundColor = new Color(0.08f, 0.17f, 0.27f, 1.0f)
        };
        _badgeLabel = new TextLabel("")
        {
            TextColor = new Color(0.20f, 0.83f, 0.60f, 1.0f),
            PointSize = Pt(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(0, 0),
            Size = Sz(364, 52)
        };
        badgeBg.Add(_badgeLabel);
        Root.Add(badgeBg);

        // Left Card: Device name & connection guide
        var leftCard = new View
        {
            Position = Pos(96, 148),
            Size = Sz(1140, 760),
            BackgroundColor = new Color(0.07f, 0.10f, 0.165f, 1.0f)
        };
        leftCard.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1140, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.55f)
        });

        _devicePromptLabel = new TextLabel("")
        {
            TextColor = new Color(0.58f, 0.68f, 0.80f, 1.0f),
            PointSize = Pt(21),
            Position = Pos(52, 42),
            Size = Sz(1036, 36)
        };
        leftCard.Add(_devicePromptLabel);

        _deviceNameLabel = new TextLabel(initialDeviceName)
        {
            TextColor = Color.White,
            PointSize = Pt(52),
            Position = Pos(52, 88),
            Size = Sz(1030, 86)
        };
        leftCard.Add(_deviceNameLabel);

        // Divider
        leftCard.Add(new View
        {
            Position = Pos(52, 194),
            Size = Sz(1036, 2),
            BackgroundColor = new Color(0.16f, 0.22f, 0.32f, 1.0f)
        });

        // 3-step guide
        _stepsHeaderLabel = new TextLabel("")
        {
            TextColor = new Color(0.42f, 0.78f, 0.98f, 1.0f),
            PointSize = Pt(23),
            Position = Pos(52, 220),
            Size = Sz(980, 38)
        };
        leftCard.Add(_stepsHeaderLabel);

        _stepsBodyLabel = new TextLabel("")
        {
            TextColor = new Color(0.86f, 0.90f, 0.96f, 1.0f),
            PointSize = Pt(21),
            MultiLine = true,
            Position = Pos(52, 272),
            Size = Sz(1036, 160)
        };
        leftCard.Add(_stepsBodyLabel);

        // Network & Diagnostics box
        var netBox = new View
        {
            Position = Pos(52, 444),
            Size = Sz(1036, 178),
            BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 1.0f)
        };
        _networkLabel = new TextLabel("")
        {
            TextColor = new Color(0.70f, 0.80f, 0.92f, 1.0f),
            PointSize = Pt(20),
            MultiLine = true,
            Position = Pos(26, 20),
            Size = Sz(984, 140)
        };
        netBox.Add(_networkLabel);
        leftCard.Add(netBox);

        _statusLabel = new TextLabel("")
        {
            TextColor = new Color(0.24f, 0.85f, 0.58f, 1.0f),
            PointSize = Pt(25),
            MultiLine = true,
            Position = Pos(52, 650),
            Size = Sz(1036, 84)
        };
        leftCard.Add(_statusLabel);

        Root.Add(leftCard);

        // Right Card: Scan QR for web console / manual cast / rename
        var rightCard = new View
        {
            Position = Pos(1272, 148),
            Size = Sz(552, 760),
            BackgroundColor = new Color(0.07f, 0.10f, 0.165f, 1.0f)
        };
        rightCard.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(552, 4),
            BackgroundColor = new Color(0.20f, 0.83f, 0.60f, 0.65f)
        });

        _qrTitleLabel = new TextLabel("")
        {
            TextColor = Color.White,
            PointSize = Pt(28),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 42),
            Size = Sz(488, 48)
        };
        rightCard.Add(_qrTitleLabel);

        _qrSubtitleLabel = new TextLabel("")
        {
            TextColor = new Color(0.62f, 0.72f, 0.84f, 1.0f),
            PointSize = Pt(17),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(24, 96),
            Size = Sz(504, 48)
        };
        rightCard.Add(_qrSubtitleLabel);

        // White quiet-zone backing for sharp QR contrast
        var qrBackdrop = new View
        {
            Position = Pos(86, 160),
            Size = Sz(380, 380),
            BackgroundColor = Color.White
        };
        _qrImage = new ImageView
        {
            Position = Pos(16, 16),
            Size = Sz(348, 348)
        };
        qrBackdrop.Add(_qrImage);
        rightCard.Add(qrBackdrop);

        _qrUrlLabel = new TextLabel("")
        {
            TextColor = new Color(0.38f, 0.80f, 0.98f, 1.0f),
            PointSize = Pt(20),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 570),
            Size = Sz(488, 90)
        };
        rightCard.Add(_qrUrlLabel);

        _qrFooterLabel = new TextLabel("")
        {
            TextColor = new Color(0.50f, 0.60f, 0.72f, 1.0f),
            PointSize = Pt(17),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(32, 672),
            Size = Sz(488, 56)
        };
        rightCard.Add(_qrFooterLabel);

        Root.Add(rightCard);

        // Footer shortcut hint bar
        _remoteFooterLabel = new TextLabel("")
        {
            TextColor = new Color(0.55f, 0.64f, 0.76f, 1.0f),
            PointSize = Pt(17),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(96, 956),
            Size = Sz(1728, 44)
        };
        Root.Add(_remoteFooterLabel);

        ApplyLanguage(initialLanguage);
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
        _subtitleLabel.Text = ZencastStrings.StandbySubtitle(language);
        _devicePromptLabel.Text = ZencastStrings.StandbyDeviceNamePrompt(language);
        _stepsHeaderLabel.Text = ZencastStrings.StandbyStepsHeader(language);
        _stepsBodyLabel.Text = ZencastStrings.StandbyStepsBody(language);
        _qrTitleLabel.Text = ZencastStrings.StandbyQrTitle(language);
        _qrSubtitleLabel.Text = ZencastStrings.StandbyQrSubtitle(language);
        _qrFooterLabel.Text = ZencastStrings.StandbyQrFooter(language);
        _remoteFooterLabel.Text = ZencastStrings.StandbyRemoteFooter(language);

        if (_hasNetworkInfo)
        {
            ApplyNetworkBadgeAndText();
        }
        else
        {
            _badgeLabel.Text = ZencastStrings.StandbyBadgeInitializing(language);
            _networkLabel.Text = ZencastStrings.StandbyNetworkLoading(language);
        }

        if (!_hasQrUrl)
        {
            _qrUrlLabel.Text = ZencastStrings.StandbyQrGenerating(language);
        }

        if (!_hasCustomStatus)
        {
            _statusLabel.Text = ZencastStrings.StandbyDefaultStatus(language);
        }
    }

    public void UpdateDeviceName(string name)
    {
        _deviceNameLabel.Text = name;
    }

    public void UpdateNetworkInfo(string ip, bool ssdpActive, string logsUrl, string castUrl, string? qrImagePath)
    {
        _hasNetworkInfo = true;
        _lastIp = ip;
        _lastSsdpActive = ssdpActive;
        _lastLogsUrl = logsUrl;
        _hasQrUrl = true;

        ApplyNetworkBadgeAndText();
        _qrUrlLabel.Text = castUrl;

        if (!string.IsNullOrEmpty(qrImagePath))
        {
            _qrImage.ResourceUrl = qrImagePath;
        }
    }

    private void ApplyNetworkBadgeAndText()
    {
        _badgeLabel.Text = _lastSsdpActive
            ? ZencastStrings.StandbyBadgeSsdpActive(_language)
            : ZencastStrings.StandbyBadgeConsoleOnly(_language);
        _badgeLabel.TextColor = _lastSsdpActive
            ? new Color(0.20f, 0.83f, 0.60f, 1.0f)
            : new Color(0.96f, 0.68f, 0.25f, 1.0f);

        _networkLabel.Text = ZencastStrings.StandbyNetworkInfo(_language, _lastIp, _lastSsdpActive, _lastLogsUrl);
    }

    public void UpdateStatus(string text, bool isError = false)
    {
        _hasCustomStatus = true;
        _statusLabel.Text = text;
        _statusLabel.TextColor = isError
            ? new Color(0.97f, 0.44f, 0.44f, 1.0f)
            : new Color(0.24f, 0.85f, 0.58f, 1.0f);
    }

    public void Show() => Root.Show();
    public void Hide() => Root.Hide();

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
