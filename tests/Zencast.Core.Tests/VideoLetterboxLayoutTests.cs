using Xunit;
using Zencast.Core.Player;

namespace Zencast.Core.Tests;

public sealed class VideoLetterboxLayoutTests
{
    [Theory]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(1920, 1080, 3840, 2160)]
    [InlineData(1920, 1080, 1280, 720)]
    public void Compute_Standard16By9_ProducesNoBars(int cw, int ch, int vw, int vh)
    {
        var layout = VideoLetterboxLayout.Compute(cw, ch, vw, vh);

        Assert.False(layout.HasBars);
        Assert.Equal(0, layout.Hole.X);
        Assert.Equal(0, layout.Hole.Y);
        Assert.Equal(cw, layout.Hole.Width);
        Assert.Equal(ch, layout.Hole.Height);
        Assert.True(layout.TopBar.IsEmpty);
        Assert.True(layout.BottomBar.IsEmpty);
        Assert.True(layout.LeftBar.IsEmpty);
        Assert.True(layout.RightBar.IsEmpty);
    }

    [Theory]
    [InlineData(1920, 1080, 1920, 804, 138, 804, 138)]
    [InlineData(1920, 1080, 1920, 960, 60, 960, 60)]
    [InlineData(1920, 1080, 3840, 1600, 140, 800, 140)]
    public void Compute_WideCinemaAspect_ProducesTopAndBottomBars(
        int cw, int ch, int vw, int vh, int expectedTop, int expectedHoleH, int expectedBottom)
    {
        var layout = VideoLetterboxLayout.Compute(cw, ch, vw, vh);

        Assert.True(layout.HasBars);
        Assert.Equal(0, layout.Hole.X);
        Assert.Equal(expectedTop, layout.Hole.Y);
        Assert.Equal(cw, layout.Hole.Width);
        Assert.Equal(expectedHoleH, layout.Hole.Height);

        Assert.Equal(new MatteRect(0, 0, cw, expectedTop), layout.TopBar);
        Assert.Equal(new MatteRect(0, expectedTop + expectedHoleH, cw, expectedBottom), layout.BottomBar);
        Assert.True(layout.LeftBar.IsEmpty);
        Assert.True(layout.RightBar.IsEmpty);
    }

    [Theory]
    [InlineData(1920, 1080, 1440, 1080, 240, 1440, 240)]
    [InlineData(1920, 1080, 640, 480, 240, 1440, 240)]
    [InlineData(1920, 1080, 1080, 1920, 656, 608, 656)]
    public void Compute_NarrowOrPortraitAspect_ProducesLeftAndRightBars(
        int cw, int ch, int vw, int vh, int expectedLeft, int expectedHoleW, int expectedRight)
    {
        var layout = VideoLetterboxLayout.Compute(cw, ch, vw, vh);

        Assert.True(layout.HasBars);
        Assert.Equal(expectedLeft, layout.Hole.X);
        Assert.Equal(0, layout.Hole.Y);
        Assert.Equal(expectedHoleW, layout.Hole.Width);
        Assert.Equal(ch, layout.Hole.Height);

        Assert.True(layout.TopBar.IsEmpty);
        Assert.True(layout.BottomBar.IsEmpty);
        Assert.Equal(new MatteRect(0, 0, expectedLeft, ch), layout.LeftBar);
        Assert.Equal(new MatteRect(expectedLeft + expectedHoleW, 0, expectedRight, ch), layout.RightBar);
    }

    [Theory]
    [InlineData(1920, 1080, 0, 0)]
    [InlineData(1920, 1080, -1, 1080)]
    [InlineData(1920, 1080, 1920, -10)]
    public void Compute_UnknownOrInvalidVideoSize_FallsBackToFullHole(int cw, int ch, int vw, int vh)
    {
        var layout = VideoLetterboxLayout.Compute(cw, ch, vw, vh);

        Assert.False(layout.HasBars);
        Assert.Equal(new MatteRect(0, 0, cw, ch), layout.Hole);
    }
}
