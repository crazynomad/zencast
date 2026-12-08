using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Localization;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// 10-foot living-room initial loading card and mid-playback rebuffering pill overlay.
/// </summary>
internal sealed class BufferingOverlayView
{
    private const float ShimmerTrackWidth = 916f;
    private const float ShimmerBarWidth = 240f;
    private const float RebufferBarWidth = 960f;

    private readonly float _sx;
    private readonly float _sy;

    private readonly View _initialCard;
    private readonly TextLabel _initialPlatformLabel;
    private readonly TextLabel _initialSpeedLabel;
    private readonly TextLabel _initialTitleLabel;
    private readonly TextLabel _initialCopyLabel;
    private readonly View _shimmerBar;
    private float _shimmerX;

    private readonly View _rebufferingPill;
    private readonly TextLabel _rebufferingCopyLabel;
    private readonly TextLabel _rebufferingSpeedLabel;
    private readonly View _rebufferingFill;

    private AppLanguage _language;

    public View Root { get; }
    public bool IsInitialLoadingVisible { get; private set; }
    public bool IsRebufferingVisible { get; private set; }

    public BufferingOverlayView(Size2D windowSize, AppLanguage initialLanguage = AppLanguage.En)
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
            BackgroundColor = Color.Transparent
        };

        // 1) Centered initial loading card (1020 x 370)
        _initialCard = new View
        {
            Position = Pos(450, 355),
            Size = Sz(1020, 370),
            BackgroundColor = new Color(0.055f, 0.082f, 0.138f, 0.96f)
        };
        _initialCard.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1020, 4),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.95f)
        });

        _initialPlatformLabel = new TextLabel(ZencastStrings.BufferingDefaultPlatformBadge(initialLanguage))
        {
            TextColor = new Color(0.22f, 0.74f, 0.97f, 1.0f),
            PointSize = Pt(22),
            Position = Pos(52, 34),
            Size = Sz(540, 38)
        };
        _initialCard.Add(_initialPlatformLabel);

        _initialSpeedLabel = new TextLabel("")
        {
            TextColor = new Color(0.30f, 0.86f, 0.64f, 1.0f),
            PointSize = Pt(22),
            HorizontalAlignment = HorizontalAlignment.End,
            Position = Pos(620, 34),
            Size = Sz(348, 38)
        };
        _initialCard.Add(_initialSpeedLabel);

        _initialTitleLabel = new TextLabel(ZencastStrings.BufferingPreparingFallbackTitle(initialLanguage))
        {
            TextColor = Color.White,
            PointSize = Pt(42),
            Position = Pos(52, 102),
            Size = Sz(916, 68)
        };
        _initialCard.Add(_initialTitleLabel);

        _initialCopyLabel = new TextLabel("")
        {
            TextColor = new Color(0.76f, 0.84f, 0.94f, 1.0f),
            PointSize = Pt(25),
            MultiLine = true,
            Position = Pos(52, 192),
            Size = Sz(916, 86)
        };
        _initialCard.Add(_initialCopyLabel);

        var shimmerTrack = new View
        {
            Position = Pos(52, 312),
            Size = Sz(ShimmerTrackWidth, 8),
            BackgroundColor = new Color(0.16f, 0.22f, 0.32f, 0.95f)
        };
        _shimmerBar = new View
        {
            Position = Pos(0, 0),
            Size = Sz(ShimmerBarWidth, 8),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 1.0f)
        };
        shimmerTrack.Add(_shimmerBar);
        _initialCard.Add(shimmerTrack);
        _initialCard.Hide();
        Root.Add(_initialCard);

        // 2) Bottom-center mid-playback rebuffering pill (960 x 76), positioned above PlayerOsdView (y=816)
        _rebufferingPill = new View
        {
            Position = Pos(480, 706),
            Size = Sz(RebufferBarWidth, 76),
            BackgroundColor = new Color(0.045f, 0.068f, 0.115f, 0.88f)
        };
        _rebufferingPill.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(RebufferBarWidth, 2),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.75f)
        });

        _rebufferingCopyLabel = new TextLabel("")
        {
            TextColor = Color.White,
            PointSize = Pt(21),
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(28, 14),
            Size = Sz(710, 42)
        };
        _rebufferingPill.Add(_rebufferingCopyLabel);

        _rebufferingSpeedLabel = new TextLabel("")
        {
            TextColor = new Color(0.30f, 0.86f, 0.64f, 1.0f),
            PointSize = Pt(20),
            HorizontalAlignment = HorizontalAlignment.End,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(740, 14),
            Size = Sz(192, 42)
        };
        _rebufferingPill.Add(_rebufferingSpeedLabel);

        var rebufferTrack = new View
        {
            Position = Pos(0, 70),
            Size = Sz(RebufferBarWidth, 6),
            BackgroundColor = new Color(0.18f, 0.24f, 0.34f, 0.90f)
        };
        _rebufferingFill = new View
        {
            Position = Pos(0, 0),
            Size = Sz(0, 6),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 1.0f)
        };
        rebufferTrack.Add(_rebufferingFill);
        _rebufferingPill.Add(rebufferTrack);

        _rebufferingPill.Hide();
        Root.Add(_rebufferingPill);
        Root.Hide();
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
    }

    public void ShowInitialLoading(string? platformName, string title, string copyLine, string? speedText, bool showSpeed)
    {
        IsRebufferingVisible = false;
        _rebufferingPill.Hide();

        IsInitialLoadingVisible = true;
        _shimmerX = 0f;
        _shimmerBar.Position = Pos(0, 0);

        UpdateInitialLoading(platformName, title, copyLine, speedText, showSpeed);
        _initialCard.Show();
        Root.Show();
    }

    public void UpdateInitialLoading(string? platformName, string title, string copyLine, string? speedText, bool showSpeed)
    {
        _initialPlatformLabel.Text = string.IsNullOrWhiteSpace(platformName)
            ? ZencastStrings.BufferingDefaultPlatformBadge(_language)
            : ZencastStrings.BufferingPlatformBadge(_language, platformName!);

        var cleanTitle = string.IsNullOrWhiteSpace(title)
            ? ZencastStrings.PreparingVideoTitle(_language)
            : title.Trim();
        if (cleanTitle.Length > 26)
        {
            cleanTitle = cleanTitle.Substring(0, 26) + "…";
        }

        _initialTitleLabel.Text = cleanTitle;
        _initialCopyLabel.Text = copyLine;

        if (showSpeed && !string.IsNullOrWhiteSpace(speedText))
        {
            _initialSpeedLabel.Text = FormatSpeedDisplay(speedText!);
            _initialSpeedLabel.Show();
        }
        else
        {
            _initialSpeedLabel.Text = "";
            _initialSpeedLabel.Hide();
        }
    }

    public void StepShimmer()
    {
        if (!IsInitialLoadingVisible)
        {
            return;
        }

        _shimmerX += 26f;
        if (_shimmerX > ShimmerTrackWidth)
        {
            _shimmerX = -ShimmerBarWidth;
        }

        var visibleStart = Math.Max(0f, _shimmerX);
        var visibleEnd = Math.Min(ShimmerTrackWidth, _shimmerX + ShimmerBarWidth);
        var visibleW = Math.Max(0f, visibleEnd - visibleStart);
        _shimmerBar.Position = Pos(visibleStart, 0);
        _shimmerBar.Size = Sz(visibleW, 8);
    }

    public void ShowRebuffering(int percent, string copyLine, string? speedText, bool showSpeed)
    {
        IsInitialLoadingVisible = false;
        _initialCard.Hide();

        IsRebufferingVisible = true;
        var clamped = Math.Max(0, Math.Min(99, percent));
        _rebufferingCopyLabel.Text = $"◌ {copyLine}";
        _rebufferingFill.Size = Sz(RebufferBarWidth * (clamped / 100f), 6);

        if (showSpeed && !string.IsNullOrWhiteSpace(speedText))
        {
            _rebufferingSpeedLabel.Text = FormatSpeedDisplay(speedText!);
            _rebufferingSpeedLabel.Show();
        }
        else
        {
            _rebufferingSpeedLabel.Text = "";
            _rebufferingSpeedLabel.Hide();
        }

        _rebufferingPill.Show();
        Root.Show();
    }

    private static string FormatSpeedDisplay(string speedText) =>
        speedText.StartsWith("⚡", StringComparison.Ordinal) ? speedText : $"↓ {speedText}";

    public void HideRebuffering()
    {
        if (!IsRebufferingVisible)
        {
            return;
        }

        IsRebufferingVisible = false;
        _rebufferingPill.Hide();
        if (!IsInitialLoadingVisible)
        {
            Root.Hide();
        }
    }

    public void HideAll()
    {
        IsInitialLoadingVisible = false;
        IsRebufferingVisible = false;
        _initialCard.Hide();
        _rebufferingPill.Hide();
        Root.Hide();
    }

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
