using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Localization;
using Zencast.Core.Player;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Full-screen living-room photo frame overlay with EXIF/manual rotation, downsampled decoding, and a toggleable info bar.
/// </summary>
internal sealed class PhotoOverlayView
{
    private readonly float _sx;
    private readonly float _sy;
    private readonly int _canvasW;
    private readonly int _canvasH;

    private readonly ImageView _imageView;
    private readonly View _infoBar;
    private readonly TextLabel _badgeLabel;
    private readonly TextLabel _metaLabel;
    private readonly TextLabel _titleLabel;
    private readonly TextLabel _hintsLabel;

    private AppLanguage _language;
    private ImageInspectionResult _currentInspection;
    private string _currentTitle = string.Empty;
    private int _manualRotation;
    private bool _infoVisible = true;

    public View Root { get; }
    public bool IsVisible { get; private set; }
    public bool IsInfoVisible => _infoVisible;

    public PhotoOverlayView(Size2D windowSize, AppLanguage initialLanguage = AppLanguage.En)
    {
        _language = initialLanguage;
        _canvasW = windowSize.Width > 0 ? windowSize.Width : 1920;
        _canvasH = windowSize.Height > 0 ? windowSize.Height : 1080;
        _sx = _canvasW / 1920f;
        _sy = _canvasH / 1080f;

        Root = new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = new Color(0.02f, 0.025f, 0.04f, 1.0f)
        };

        _imageView = new ImageView
        {
            ParentOrigin = ParentOrigin.Center,
            PivotPoint = PivotPoint.Center,
            PositionUsesPivotPoint = true,
            Position = new Position(0, 0, 0),
            Size = new Size(_canvasW, _canvasH, 0),
            OrientationCorrection = false
        };
        Root.Add(_imageView);

        // Bottom info bar (matches PlayerOsdView aesthetic)
        _infoBar = new View
        {
            Position = Pos(112, 860),
            Size = Sz(1696, 160),
            BackgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.84f)
        };
        _infoBar.Add(new View
        {
            Position = Pos(0, 0),
            Size = Sz(1696, 3),
            BackgroundColor = new Color(0.20f, 0.83f, 0.60f, 0.85f)
        });

        _badgeLabel = new TextLabel(ZencastStrings.PhotoBadge(initialLanguage))
        {
            TextColor = new Color(0.20f, 0.83f, 0.60f, 1.0f),
            PointSize = Pt(22),
            Position = Pos(48, 22),
            Size = Sz(420, 36)
        };
        _infoBar.Add(_badgeLabel);

        _metaLabel = new TextLabel("")
        {
            TextColor = new Color(0.75f, 0.84f, 0.94f, 1.0f),
            PointSize = Pt(21),
            HorizontalAlignment = HorizontalAlignment.End,
            Position = Pos(960, 22),
            Size = Sz(688, 36)
        };
        _infoBar.Add(_metaLabel);

        _titleLabel = new TextLabel("")
        {
            TextColor = Color.White,
            PointSize = Pt(32),
            Position = Pos(48, 62),
            Size = Sz(1600, 46)
        };
        _infoBar.Add(_titleLabel);

        _hintsLabel = new TextLabel(ZencastStrings.PhotoRemoteHints(initialLanguage))
        {
            TextColor = new Color(0.62f, 0.70f, 0.82f, 1.0f),
            PointSize = Pt(18),
            Position = Pos(48, 116),
            Size = Sz(1600, 30)
        };
        _infoBar.Add(_hintsLabel);

        Root.Add(_infoBar);
        Root.Hide();
    }

    public void ApplyLanguage(AppLanguage language)
    {
        _language = language;
        _badgeLabel.Text = ZencastStrings.PhotoBadge(language);
        _hintsLabel.Text = ZencastStrings.PhotoRemoteHints(language);
        UpdateMetaLabel();
    }

    public void ShowPhoto(string localFilePath, string title, ImageInspectionResult inspection)
    {
        _currentInspection = inspection;
        _currentTitle = string.IsNullOrWhiteSpace(title)
            ? ZencastStrings.PhotoBadge(_language)
            : title.Trim();
        _manualRotation = 0;

        var totalRot = NormalizeRotation(inspection.ExifRotationDegrees + _manualRotation);
        var (boxW, boxH) = MediaImageInspector.ComputeFittedBox(
            inspection.Width,
            inspection.Height,
            totalRot,
            _canvasW,
            _canvasH);

        var desiredW = inspection.Width > 0 ? Math.Min(inspection.Width, boxW) : _canvasW;
        var desiredH = inspection.Height > 0 ? Math.Min(inspection.Height, boxH) : _canvasH;

        var map = new PropertyMap();
        map.Add(ImageVisualProperty.URL, new PropertyValue(localFilePath));
        map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(Math.Max(1, desiredW)));
        map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(Math.Max(1, desiredH)));
        map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ShrinkToFit));

        _imageView.Size = new Size(boxW, boxH, 0);
        _imageView.Orientation = new Rotation(new Radian(new Degree(totalRot)), PositionAxis.Z);
        _imageView.Image = map;

        _titleLabel.Text = _currentTitle;
        UpdateMetaLabel();

        IsVisible = true;
        _infoVisible = true;
        _infoBar.Show();
        Root.Show();
    }

    public void RotateBy(int deltaDegrees)
    {
        if (!IsVisible)
        {
            return;
        }

        _manualRotation = NormalizeRotation(_manualRotation + deltaDegrees);
        var totalRot = NormalizeRotation(_currentInspection.ExifRotationDegrees + _manualRotation);
        var (boxW, boxH) = MediaImageInspector.ComputeFittedBox(
            _currentInspection.Width,
            _currentInspection.Height,
            totalRot,
            _canvasW,
            _canvasH);

        _imageView.Size = new Size(boxW, boxH, 0);
        _imageView.Orientation = new Rotation(new Radian(new Degree(totalRot)), PositionAxis.Z);

        UpdateMetaLabel();
        ShowInfoBar();
    }

    public void ShowInfoBar()
    {
        if (!IsVisible) return;
        _infoVisible = true;
        _infoBar.Show();
    }

    public void HideInfoBar()
    {
        _infoVisible = false;
        _infoBar.Hide();
    }

    public void ToggleInfoBar()
    {
        if (!IsVisible) return;
        if (_infoVisible)
        {
            HideInfoBar();
        }
        else
        {
            ShowInfoBar();
        }
    }

    public void Hide()
    {
        IsVisible = false;
        _infoVisible = false;
        _infoBar.Hide();
        Root.Hide();
        _imageView.Image = new PropertyMap();
    }

    private void UpdateMetaLabel()
    {
        var totalRot = NormalizeRotation(_currentInspection.ExifRotationDegrees + _manualRotation);
        var dims = _currentInspection.Width > 0 && _currentInspection.Height > 0
            ? $"{_currentInspection.Width} × {_currentInspection.Height}"
            : string.Empty;
        var rotText = totalRot != 0 ? ZencastStrings.PhotoRotatedLabel(_language, totalRot) : string.Empty;

        if (!string.IsNullOrEmpty(dims) && !string.IsNullOrEmpty(rotText))
        {
            _metaLabel.Text = $"{dims} · {rotText}";
        }
        else if (!string.IsNullOrEmpty(dims))
        {
            _metaLabel.Text = dims;
        }
        else
        {
            _metaLabel.Text = rotText;
        }
    }

    private static int NormalizeRotation(int deg) => ((deg % 360) + 360) % 360;

    private Position Pos(float x, float y) => new(x * _sx, y * _sy, 0);
    private Size Sz(float w, float h) => new(w * _sx, h * _sy, 0);
    private float Pt(float size) => size * Math.Min(_sx, _sy);
}
