namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ProgressBarTests
{
    public ProgressBarTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext.RecordedRect Segment(ProgressBar pb)
    {
        var ctx = new RecordingDrawingContext();
        pb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 8));
        var primary = ThemeManager.Current.Primary.Base;
        return ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color.Equals(primary));
    }

    [Fact]
    public void Indeterminate_IsFrameTickable_SoTheSchedulerCanAnimateIt()
    {
        Assert.IsAssignableFrom<IFrameTickable>(new ProgressBar { IsIndeterminate = true });
    }

    [Fact]
    public void Indeterminate_BeforeAnimating_SegmentSitsOffTheLeftEdge()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };

        var seg = Segment(pb);

        // At rest the segment's trailing edge is at the track's left edge, so nothing is
        // visible — this is the "empty bar" the user sees when the animation never runs.
        Assert.True(seg.X + seg.W <= 0.01f, $"expected off-screen-left, got X={seg.X} W={seg.W}");
    }

    [Fact]
    public void Indeterminate_WhenTicked_SegmentSlidesIntoView()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            IsIndeterminate = true,
        };
        var tickable = (IFrameTickable)pb;

        for (int i = 0; i < 40; i++) // ~640 ms ≈ half a sweep
            tickable.OnFrameTick(16f);

        var seg = Segment(pb);

        Assert.True(seg.X < 200 && seg.X + seg.W > 0, $"segment should overlap the track, got X={seg.X} W={seg.W}");
    }

    [Fact]
    public void Determinate_FillWidthReflectsValue()
    {
        var pb = new ProgressBar
        {
            Width = 200,
            Height = 8,
            Min = 0,
            Max = 100,
            Value = 50,
        };

        var seg = Segment(pb);

        Assert.Equal(100f, seg.W, 1f); // 50% of a 200px track
    }
}
