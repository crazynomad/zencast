namespace Zencast.Core.Player;

/// <summary>
/// Integer pixel rectangle used for letterbox/pillarbox matte layout.
/// </summary>
public readonly struct MatteRect
{
    public static readonly MatteRect Empty = new(0, 0, 0, 0);

    public MatteRect(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// Letterbox / pillarbox matte bars surrounding a centered video hole on a transparent punch-hole window.
/// </summary>
public readonly struct VideoLetterboxLayout
{
    public VideoLetterboxLayout(
        MatteRect hole,
        MatteRect topBar,
        MatteRect bottomBar,
        MatteRect leftBar,
        MatteRect rightBar)
    {
        Hole = hole;
        TopBar = topBar;
        BottomBar = bottomBar;
        LeftBar = leftBar;
        RightBar = rightBar;
    }

    public MatteRect Hole { get; }
    public MatteRect TopBar { get; }
    public MatteRect BottomBar { get; }
    public MatteRect LeftBar { get; }
    public MatteRect RightBar { get; }
    public bool HasBars => !TopBar.IsEmpty || !BottomBar.IsEmpty || !LeftBar.IsEmpty || !RightBar.IsEmpty;

    public static VideoLetterboxLayout Compute(int canvasWidth, int canvasHeight, int videoWidth, int videoHeight)
    {
        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            return new VideoLetterboxLayout(MatteRect.Empty, MatteRect.Empty, MatteRect.Empty, MatteRect.Empty, MatteRect.Empty);
        }

        if (videoWidth <= 0 || videoHeight <= 0)
        {
            return new VideoLetterboxLayout(
                new MatteRect(0, 0, canvasWidth, canvasHeight),
                MatteRect.Empty,
                MatteRect.Empty,
                MatteRect.Empty,
                MatteRect.Empty);
        }

        var scale = Math.Min((double)canvasWidth / videoWidth, (double)canvasHeight / videoHeight);
        var fitW = Clamp((int)Math.Round(videoWidth * scale), 1, canvasWidth);
        var fitH = Clamp((int)Math.Round(videoHeight * scale), 1, canvasHeight);

        var holeX = (canvasWidth - fitW) / 2;
        var holeY = (canvasHeight - fitH) / 2;

        // Treat near-fullscreen margins (<= 2px per side) as full-bleed to avoid hairline clipping.
        var topGap = holeY;
        var bottomGap = canvasHeight - (holeY + fitH);
        if (topGap <= 2 && bottomGap <= 2)
        {
            holeY = 0;
            fitH = canvasHeight;
        }

        var leftGap = holeX;
        var rightGap = canvasWidth - (holeX + fitW);
        if (leftGap <= 2 && rightGap <= 2)
        {
            holeX = 0;
            fitW = canvasWidth;
        }

        var hole = new MatteRect(holeX, holeY, fitW, fitH);
        var topBar = holeY > 0 ? new MatteRect(0, 0, canvasWidth, holeY) : MatteRect.Empty;
        var bottomY = holeY + fitH;
        var bottomH = canvasHeight - bottomY;
        var bottomBar = bottomH > 0 ? new MatteRect(0, bottomY, canvasWidth, bottomH) : MatteRect.Empty;
        var leftBar = holeX > 0 ? new MatteRect(0, holeY, holeX, fitH) : MatteRect.Empty;
        var rightX = holeX + fitW;
        var rightW = canvasWidth - rightX;
        var rightBar = rightW > 0 ? new MatteRect(rightX, holeY, rightW, fitH) : MatteRect.Empty;

        return new VideoLetterboxLayout(hole, topBar, bottomBar, leftBar, rightBar);
    }

    private static int Clamp(int value, int min, int max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
