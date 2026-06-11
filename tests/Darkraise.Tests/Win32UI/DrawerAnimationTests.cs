using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class DrawerAnimationTests
{
    public DrawerAnimationTests() => ThemeManager.Initialize();

    private static readonly Color MarkerColor = new(1, 2, 3, 255);

    private sealed class Marker : Control
    {
        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(0, 0, Width, Height, MarkerColor);
    }

    private static Drawer OpenDrawer()
    {
        var drawer = new Drawer(); // Side=Right, Extent=360
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // no FrameScheduler -> snaps shown
        return drawer;
    }

    private static RecordingDrawingContext Render(Drawer drawer)
    {
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(drawer, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void FrameTick_DoesNotFadeTheNode()
    {
        var drawer = OpenDrawer();
        drawer.SetAnimProgressForTests(0f); // _animTarget is 1 after IsOpen=true
        ((Darkraise.Win32UI.Graphics.IFrameTickable)drawer).OnFrameTick(75f); // mid-open tick
        Assert.Equal(1f, drawer.Opacity);
    }

    [Fact]
    public void MidAnimation_SheetIsOpaque_NoNodeFade()
    {
        var drawer = OpenDrawer();
        drawer.SetAnimProgressForTests(0.5f);
        var ctx = Render(drawer);
        Assert.Equal(1f, drawer.Opacity);
        Assert.DoesNotContain(ctx.OpacityPushes, o => o < 0.999f);
    }

    [Fact]
    public void MidAnimation_ScrimAlphaTracksEasedProgress()
    {
        var drawer = OpenDrawer();
        drawer.SetAnimProgressForTests(0.5f);
        var ctx = Render(drawer);
        var scrim = ctx.Rects.First(r => r.Op == "FillRectangle" && r.W == 800 && r.H == 600);
        Assert.Equal((byte)(96 * OverlayMotion.EaseOut(0.5f)), scrim.Color.A); // 84
    }

    [Fact]
    public void MidAnimation_SheetChromeAndContentSlideInLockstep()
    {
        var marker = new Marker { Width = 100, Height = 40 };
        var drawer = new Drawer();
        drawer.Content = marker;
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var surface = ThemeManager.Current.SurfaceRaised;
        var settled = Render(drawer);
        var sheetSettled = settled.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );

        drawer.SetAnimProgressForTests(0.5f);
        var mid = Render(drawer);
        var sheetMid = mid.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );

        float chromeDx = sheetMid.X - sheetSettled.X;
        Assert.Equal((1f - OverlayMotion.EaseOut(0.5f)) * 360f, chromeDx, 1); // 45px right

        // content must shift by the same dx
        var contentSettled = settled.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 100 && r.Color.R == MarkerColor.R && r.Color.G == MarkerColor.G
        );
        var contentMid = mid.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 100 && r.Color.R == MarkerColor.R && r.Color.G == MarkerColor.G
        );
        Assert.Equal(contentSettled.X + chromeDx, contentMid.X, 1);
    }
}
