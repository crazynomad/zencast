using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Localization;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Minimalist 10-foot living-room standby screen focused on device name, ready status, and cast prompt.
/// Technical QR console, LAN IP, SSDP diagnostics, and settings live inside SettingsOverlayView.
/// </summary>
internal sealed class StandbyView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly TextLabel _badgeLabel;
    private readonly TextLabel _deviceNameLabel;
    private readonly TextLabel _promptLabel;
    private readonly TextLabel _statusLabel;
    private readonly TextLabel _settingsHintLabel;

    private AppLanguage _language;
    private bool _hasNetworkStatus;
    private bool _lastSsdpActive;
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
            Position = new Position(0, 0, 0),
            Size = new Size(w, h, 0),
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.032f, 0.050f, 0.088f, 1.0f)
        };

        // Top subtle accent hairline
        Root.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1920, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.85f)
        });

        // Header left: understated brand mark
        Root.Add(new TextLabel("ZENCAST")
        {
            TextColor = new Color(0.22f, 0.74f, 0.97f, 0.90f),
            PointSize = Pt(26),
            Position = Pos(96, 58),
            Size = Sz(260, 44)
        });

        // Header right: Ready status pill
        var badgeBg = new View
        {
            Position = Pos(1524, 52),
            Size = Sz(300, 48),
            BackgroundColor = new Color(0.075f, 0.145f, 0.235f, 1.0f)
        };
        _badgeLabel = new TextLabel("")
        {
            TextColor = new Color(0.20f, 0.83f, 0.60f, 1.0f),
            PointSize = Pt(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(0, 0),
            Size = Sz(300, 48)
        };
        badgeBg.Add(_badgeLabel);
        Root.Add(badgeBg);

        // Center hero: prominent device name
        _deviceNameLabel = new TextLabel(initialDeviceName)
        {
            TextColor = Color.White,
            PointSize = Pt(76),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(160, 320),
            Size = Sz(1600, 130)
        };
        Root.Add(_deviceNameLabel);

        // Short centered accent divider
        Root.Add(new View
        {
            Position = Pos(880, 476),
            Size = Sz(160, 3),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.65f)
        });

        // Single clear casting prompt
        _promptLabel = new TextLabel("")
        {
            TextColor = new Color(0.78f, 0.85f, 0.94f, 1.0f),
            PointSize = Pt(28),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(200, 514),
            Size = Sz(1520, 96)
        };
        Root.Add(_promptLabel);

        // Live playback / error status line
        _statusLabel = new TextLabel("")
        {
            TextColor = new Color(0.24f, 0.85f, 0.58f, 1.0f),
            PointSize = Pt(23),
            MultiLine = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(240, 650),
            Size = Sz(1440, 84)
        };
        Root.Add(_statusLabel);

        // Subtle footer hint to open settings overlay
        _settingsHintLabel = new TextLabel("")
        {
            TextColor = new Color(0.50f, 0.60f, 0.72f, 1.0f),
            PointSize = Pt(18),
            HorizontalAlignment = HorizontalAlignment.Center,
            Position = Pos(120, 960),
            Size = Sz(1680, 44)
        };
        Root.Add(_settingsHintLabel);

        ApplyLanguage(initialLanguage);
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
        _promptLabel.Text = ZencastStrings.StandbyMinimalPrompt(language);
        _settingsHintLabel.Text = ZencastStrings.StandbyMinimalSettingsHint(language);

        if (_hasNetworkStatus)
        {
            ApplyBadgeText();
        }
        else
        {
            _badgeLabel.Text = ZencastStrings.StandbyBadgeInitializing(language);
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

    public void UpdateNetworkStatus(bool ssdpActive)
    {
        _hasNetworkStatus = true;
        _lastSsdpActive = ssdpActive;
        ApplyBadgeText();
    }

    private void ApplyBadgeText()
    {
        _badgeLabel.Text = _lastSsdpActive
            ? ZencastStrings.StandbyMinimalBadgeReady(_language)
            : ZencastStrings.StandbyMinimalBadgeConsoleOnly(_language);
        _badgeLabel.TextColor = _lastSsdpActive
            ? new Color(0.20f, 0.83f, 0.60f, 1.0f)
            : new Color(0.96f, 0.68f, 0.25f, 1.0f);
    }

    public void UpdateStatus(string text, bool isError = false)
    {
        _hasCustomStatus = true;
        _statusLabel.Text = text;
        _statusLabel.TextColor = isError
            ? new Color(0.97f, 0.44f, 0.44f, 1.0f)
            : new Color(0.24f, 0.85f, 0.58f, 1.0f);
    }

    public void Show()
    {
        Root.Opacity = 1.0f;
        Root.Show();
    }
    public void Hide() => Root.Hide();

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
