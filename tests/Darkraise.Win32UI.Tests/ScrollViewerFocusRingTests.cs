namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A viewer whose content stands in from its sides by a focused control's halo reach can draw its own ring on that
/// line instead of at its bounds, so the ring hugs the content rather than floating a few pixels off it.
/// </summary>
[Collection("ThemeManager")]
public class ScrollViewerFocusRingTests
{
    public ScrollViewerFocusRingTests() => ThemeManager.Initialize();

    private const int W = 400;
    private const int H = 300;

    private static (ScrollViewer Viewer, InputRouter Router) Arrange(int inset)
    {
        var window = new Window { Width = W, Height = H };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var viewer = new ScrollViewer
        {
            Width = W,
            Height = H,
            IsVisualNode = true,
            FocusRingInset = inset,
        };
        window.Add(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, W, H));
        return (viewer, router);
    }

    private static List<RecordingDrawingContext.RecordedRect> Ring(ScrollViewer viewer)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.PaintFocusRing(ctx, W, H, viewer.CurrentBoxStyle);
        return ctx.Rects;
    }

    [Fact]
    public void WithNoInset_TheRingSitsAtTheBounds()
    {
        var (viewer, router) = Arrange(0);

        router.SetFocus(viewer, focusVisible: true);

        var rects = Ring(viewer);
        Assert.Equal(2, rects.Count);
        Assert.Equal((0f, 0f, (float)W, (float)H), (rects[0].X, rects[0].Y, rects[0].W, rects[0].H));
    }

    [Fact]
    public void AnInset_MovesTheWholeRingInByIt()
    {
        var (viewer, router) = Arrange(2);

        router.SetFocus(viewer, focusVisible: true);

        var rects = Ring(viewer);
        var reach = FocusRing.Default(ThemeManager.Current).Offset;
        Assert.Equal(2, rects.Count);
        Assert.Equal((2f, 2f, W - 4f, H - 4f), (rects[0].X, rects[0].Y, rects[0].W, rects[0].H));
        Assert.Equal(
            (2f - reach, 2f - reach, W - 4f + reach * 2, H - 4f + reach * 2),
            (rects[1].X, rects[1].Y, rects[1].W, rects[1].H)
        );
    }

    [Fact]
    public void ChangingTheInset_WhileFocused_RedrawsTheRingThere()
    {
        var (viewer, router) = Arrange(0);
        router.SetFocus(viewer, focusVisible: true);
        _ = viewer.CurrentBoxStyle;

        viewer.FocusRingInset = 3;

        Assert.Equal(3f, Ring(viewer)[0].X);
    }
}
