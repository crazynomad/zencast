using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Dlna;
using Zencast.Core.Localization;
using Zencast.Core.Player;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Translucent bottom OSD overlay showing title, transport state, progress bar, and remote hints.
/// </summary>
internal sealed class PlayerOsdView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly float _barTrackWidth;
    private readonly TextLabel _stateLabel;
    private readonly TextLabel _titleLabel;
    private readonly TextLabel _timeLabel;
    private readonly TextLabel _hintsLabel;
    private readonly View _progressFill;
    private readonly View _progressThumb;

    private AppLanguage _language;

    public View Root { get; }
    public bool IsVisible { get; private set; }

    public PlayerOsdView(Size2D windowSize, AppLanguage initialLanguage = AppLanguage.En)
    {
        _language = initialLanguage;
        var w = windowSize.Width > 0 ? windowSize.Width : 1920;
        var h = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = w / 1920f;
        _sy = h / 1080f;
        _barTrackWidth = 1600f;

        Root = new View
        {
            Position = Pos(112, 816),
            Size = Sz(1696, 204),
            BackgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.86f)
        };

        // Top accent hairline
        Root.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1696, 3),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.85f)
        });

        _stateLabel = new TextLabel(ZencastStrings.OsdStatePlaying(initialLanguage))
        {
            TextColor = new Color(0.22f, 0.74f, 0.97f, 1.0f),
            PointSize = Pt(22),
            Position = Pos(48, 26),
            Size = Sz(860, 38)
        };
        Root.Add(_stateLabel);

        _timeLabel = new TextLabel("00:00:00 / 00:00:00")
        {
            TextColor = new Color(0.82f, 0.88f, 0.96f, 1.0f),
            PointSize = Pt(24),
            HorizontalAlignment = HorizontalAlignment.End,
            Position = Pos(1080, 26),
            Size = Sz(568, 38)
        };
        Root.Add(_timeLabel);

        _titleLabel = new TextLabel(ZencastStrings.DefaultMediaTitle(initialLanguage))
        {
            TextColor = Color.White,
            PointSize = Pt(34),
            Position = Pos(48, 68),
            Size = Sz(1600, 50)
        };
        Root.Add(_titleLabel);

        // Progress track
        var trackBg = new View
        {
            Position = Pos(48, 134),
            Size = Sz(_barTrackWidth, 10),
            BackgroundColor = new Color(0.22f, 0.27f, 0.36f, 0.90f)
        };
        _progressFill = new View
        {
            Position = Pos(0, 0),
            Size = Sz(0, 10),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 1.0f)
        };
        _progressThumb = new View
        {
            Position = Pos(-6, -4),
            Size = Sz(18, 18),
            BackgroundColor = Color.White
        };
        trackBg.Add(_progressFill);
        trackBg.Add(_progressThumb);
        Root.Add(trackBg);

        _hintsLabel = new TextLabel(ZencastStrings.OsdRemoteHints(initialLanguage))
        {
            TextColor = new Color(0.62f, 0.70f, 0.82f, 1.0f),
            PointSize = Pt(18),
            Position = Pos(48, 160),
            Size = Sz(1600, 30)
        };
        Root.Add(_hintsLabel);

        Root.Hide();
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
        _hintsLabel.Text = ZencastStrings.OsdRemoteHints(language);
    }

    public void Update(PlaybackInfo info, string? overrideStatus = null, TimeSpan? previewPosition = null)
    {
        var pos = previewPosition ?? info.Position;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        var dur = info.Duration;

        _titleLabel.Text = SoapParser.ExtractMediaTitle(info.CurrentMetadata, info.CurrentUri, _language);

        if (!string.IsNullOrEmpty(overrideStatus))
        {
            _stateLabel.Text = overrideStatus!;
            _stateLabel.TextColor = new Color(0.20f, 0.83f, 0.60f, 1.0f);
        }
        else if (info.State == PlaybackTransportState.PausedPlayback)
        {
            _stateLabel.Text = ZencastStrings.OsdStatePaused(_language);
            _stateLabel.TextColor = new Color(0.96f, 0.72f, 0.25f, 1.0f);
        }
        else
        {
            _stateLabel.Text = ZencastStrings.OsdStatePlaying(_language);
            _stateLabel.TextColor = new Color(0.22f, 0.74f, 0.97f, 1.0f);
        }

        _timeLabel.Text = dur > TimeSpan.Zero
            ? $"{FormatTime(pos)} / {FormatTime(dur)}"
            : FormatTime(pos);

        var ratio = dur > TimeSpan.Zero
            ? Math.Max(0.0, Math.Min(1.0, pos.TotalMilliseconds / dur.TotalMilliseconds))
            : 0.0;
        var fillW = (float)(_barTrackWidth * ratio);
        _progressFill.Size = Sz(fillW, 10);
        _progressThumb.Position = Pos(Math.Max(0, fillW - 9), -4);
    }

    public void Show()
    {
        IsVisible = true;
        Root.Show();
    }

    public void Hide()
    {
        IsVisible = false;
        Root.Hide();
    }

    private static string FormatTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        var hours = (int)ts.TotalHours;
        return hours > 0
            ? $"{hours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
