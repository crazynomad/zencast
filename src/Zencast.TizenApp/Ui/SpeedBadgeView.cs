using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Subtle top-right real-time network speed badge displayed during playback when enabled.
/// </summary>
internal sealed class SpeedBadgeView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly View _dot;
    private readonly TextLabel _label;

    public View Root { get; }
    public bool IsVisible { get; private set; }

    public SpeedBadgeView(Size2D windowSize)
    {
        var w = windowSize.Width > 0 ? windowSize.Width : 1920;
        var h = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = w / 1920f;
        _sy = h / 1080f;

        Root = new View
        {
            Position = Pos(1624, 44),
            Size = Sz(236, 44),
            BackgroundColor = new Color(0.04f, 0.06f, 0.11f, 0.62f)
        };

        Root.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(236, 2),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 0.65f)
        });

        _dot = new View
        {
            Position = Pos(16, 17),
            Size = Sz(10, 10),
            BackgroundColor = new Color(0.22f, 0.74f, 0.97f, 1.0f)
        };
        Root.Add(_dot);

        _label = new TextLabel("↓ 0 KB/s")
        {
            TextColor = new Color(0.90f, 0.95f, 1.0f, 0.95f),
            PointSize = Pt(18),
            HorizontalAlignment = HorizontalAlignment.End,
            VerticalAlignment = VerticalAlignment.Center,
            Position = Pos(32, 4),
            Size = Sz(188, 36)
        };
        Root.Add(_label);

        Root.Hide();
    }

    public void Update(string speedText, bool activeTransfer, bool isDirect = false)
    {
        _label.Text = isDirect ? speedText : $"↓ {speedText}";
        _dot.BackgroundColor = activeTransfer || isDirect
            ? new Color(0.24f, 0.85f, 0.58f, 1.0f)
            : new Color(0.55f, 0.65f, 0.78f, 0.85f);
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

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
