namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SwapTests
{
    public SwapTests() => ThemeManager.Initialize();

    [Fact]
    public void Click_TogglesIsOn_AndRaisesEvent()
    {
        var s = new Swap();
        bool? fired = null;
        s.IsOnChanged += v => fired = v;

        Assert.False(s.IsOn);
        s.OnClick();
        Assert.True(s.IsOn);
        Assert.True(fired);

        s.OnClick();
        Assert.False(s.IsOn);
    }

    [Fact]
    public void Content_IsNotHitTestable_SoTheClickReachesTheSwap()
    {
        var content = new Label { Text = "x" };
        _ = new Swap { OnContent = content };
        Assert.False(content.IsHitTestVisible);
    }

    [Fact]
    public void IsOn_SnapsProgress_WhenNotInitialized()
    {
        var s = new Swap();
        s.IsOn = true;
        Assert.Equal(1f, s.ProgressForTest);
    }

    [Fact]
    public void IsFrameTickable_AndProgressEasesTowardTarget()
    {
        var s = new Swap { Width = 40, Height = 40 };
        s.IsVisualNode = true;
        s.ArrangeOverride(new Rectangle(0, 0, 40, 40)); // initialize: _t = 0
        Assert.IsAssignableFrom<IFrameTickable>(s);

        s.SetIsOnForTest(true); // target becomes 1, but _t isn't snapped
        ((IFrameTickable)s).OnFrameTick(50f); // 50 / 200ms = 0.25
        Assert.InRange(s.ProgressForTest, 0.01f, 0.99f);
    }

    [Fact]
    public void MeasureOverride_ReturnsMaxOfBothContents()
    {
        var s = new Swap
        {
            OnContent = new Panel { Width = 20, Height = 20 },
            OffContent = new Panel { Width = 40, Height = 10 },
        };
        var size = s.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(40, size.Width);
        Assert.Equal(20, size.Height);
    }

    [Fact]
    public void Paint_MidTransition_CrossfadesBothContents()
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            OnContent = new Icon { Kind = IconKind.Sun, IconSize = 20 },
            OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
        };
        s.SetProgressForTest(0.5f); // mid-swap: both sides partly active

        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        Assert.True(ctx.Rects.Count(r => r.Op == "StrokePath") >= 2); // both icons drawn
    }

    [Fact]
    public void KeyDown_SpaceOrEnter_TogglesIsOn()
    {
        var s = new Swap();
        s.OnKeyDown(0x20); // Space
        Assert.True(s.IsOn);
        s.OnKeyDown(0x0D); // Enter
        Assert.False(s.IsOn);
        s.OnKeyDown(0x41); // 'A' — ignored
        Assert.False(s.IsOn);
    }

    // A horizontal dash: rotation visibly tilts it taller and scaling shrinks it (a near-circular icon
    // like sun/moon has a rotation-invariant bounding box, so it can't witness the rotate transform).
    private static RecordingDrawingContext.RecordedRect StrokeRect(SwapAnimation anim)
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            Animation = anim,
            OffContent = new Icon { Kind = IconKind.Minus, IconSize = 22 },
        };
        s.SetProgressForTest(0.5f); // mid-swap so the inactive side carries the transform
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        return ctx.Rects.Where(r => r.Op == "StrokePath").OrderByDescending(r => r.W * r.H).First();
    }

    [Fact]
    public void Paint_ScaleAnimation_ShrinksContent()
    {
        Assert.True(StrokeRect(SwapAnimation.Scale).W < StrokeRect(SwapAnimation.Fade).W);
    }

    [Fact]
    public void Paint_RotateAnimation_TiltsContent()
    {
        Assert.True(StrokeRect(SwapAnimation.Rotate).H > StrokeRect(SwapAnimation.Fade).H + 1f);
    }

    [Fact]
    public void Paint_RendersTheActiveContent()
    {
        var s = new Swap
        {
            Width = 40,
            Height = 40,
            OffContent = new Icon { Kind = IconKind.Moon, IconSize = 20 },
        };
        // IsOn is false by default → the off content is fully active and drawn (an icon → StrokePath).
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, 40, 40));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
    }
}
