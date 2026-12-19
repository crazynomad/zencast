using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Zencast.Core.Player;

namespace Zencast.TizenApp.Ui;

/// <summary>
/// Solid black letterbox/pillarbox matte bars rendered on the bottom-most NUI layer around the video punch-hole,
/// preventing underlying TV apps (e.g. Lelink) from bleeding through transparent margins of non-16:9 videos.
/// </summary>
internal sealed class VideoMatteView
{
    private readonly int _canvasW;
    private readonly int _canvasH;
    private readonly View _topBar;
    private readonly View _bottomBar;
    private readonly View _leftBar;
    private readonly View _rightBar;

    public View Root { get; }

    public VideoMatteView(Size2D windowSize)
    {
        _canvasW = windowSize.Width > 0 ? windowSize.Width : 1920;
        _canvasH = windowSize.Height > 0 ? windowSize.Height : 1080;

        Root = new View
        {
            Position = new Position(0, 0, 0),
            Size = new Size(_canvasW, _canvasH, 0),
            BackgroundColor = Color.Transparent
        };

        _topBar = CreateMatteBar();
        _bottomBar = CreateMatteBar();
        _leftBar = CreateMatteBar();
        _rightBar = CreateMatteBar();

        Root.Add(_topBar);
        Root.Add(_bottomBar);
        Root.Add(_leftBar);
        Root.Add(_rightBar);

        Root.Hide();
    }

    public void ShowForVideo(int videoWidth, int videoHeight)
    {
        var layout = VideoLetterboxLayout.Compute(_canvasW, _canvasH, videoWidth, videoHeight);
        ApplyBar(_topBar, layout.TopBar);
        ApplyBar(_bottomBar, layout.BottomBar);
        ApplyBar(_leftBar, layout.LeftBar);
        ApplyBar(_rightBar, layout.RightBar);

        if (layout.HasBars)
        {
            Root.Show();
        }
        else
        {
            Root.Hide();
        }
    }

    public void Hide()
    {
        _topBar.Hide();
        _bottomBar.Hide();
        _leftBar.Hide();
        _rightBar.Hide();
        Root.Hide();
    }

    private static View CreateMatteBar()
    {
        var view = new View
        {
            Position = new Position(0, 0, 0),
            Size = new Size(0, 0, 0),
            BackgroundColor = Color.Black
        };
        view.Hide();
        return view;
    }

    private static void ApplyBar(View bar, MatteRect rect)
    {
        if (rect.IsEmpty)
        {
            bar.Hide();
            return;
        }

        bar.Position = new Position(rect.X, rect.Y, 0);
        bar.Size = new Size(rect.Width, rect.Height, 0);
        bar.Show();
    }
}
