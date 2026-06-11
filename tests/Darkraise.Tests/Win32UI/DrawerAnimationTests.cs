using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class DrawerAnimationTests
{
    public DrawerAnimationTests() => ThemeManager.Initialize();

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
        var scrim = ctx.Rects.First(r =>
            r.Op == "FillRectangle" && r.Color.R == 0 && r.Color.G == 0 && r.Color.B == 0 && r.W == 800f
        );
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
            r.Op == "FillRectangle" && r.W == 100 && r.Color.R == Marker.DefaultFill.R && r.Color.G == Marker.DefaultFill.G
        );
        var contentMid = mid.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 100 && r.Color.R == Marker.DefaultFill.R && r.Color.G == Marker.DefaultFill.G
        );
        Assert.Equal(contentSettled.X + chromeDx, contentMid.X, 1);
    }

    [Fact]
    public void Open_ReattachesToTopOfParent()
    {
        var host = new Panel();
        host.IsVisualNode = true;
        var drawer = new Drawer();
        host.Add(drawer);
        host.Add(new Panel()); // later sibling would normally paint on top
        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        drawer.IsOpen = true;

        Assert.Same(drawer, host.Children[^1]);
    }

    [Fact]
    public void Escape_DismissesWhenDismissible()
    {
        var drawer = OpenDrawer();
        drawer.OnKeyDown(0x1B);
        Assert.False(drawer.IsOpen);
    }

    [Fact]
    public void Dismiss_UsesTheVisuallySlidSheetRect()
    {
        var drawer = OpenDrawer(); // Side=Right, sheet final rect x in [440, 800)
        drawer.SetAnimProgressForTests(0.5f); // eased 0.875 -> sheet displaced +45px -> visual sheet x in [485, 845)

        drawer.OnMouseDown(MouseButton.Left, 460, 300); // visually scrim, logically sheet
        Assert.False(drawer.IsOpen); // dismisses — click landed on visible scrim

        var drawer2 = OpenDrawer();
        drawer2.SetAnimProgressForTests(0.5f);
        drawer2.OnMouseDown(MouseButton.Left, 500, 300); // visually sheet
        Assert.True(drawer2.IsOpen); // no dismiss — click landed on the visible sheet
    }

    [Fact]
    public void ClipToBounds_OnlyWhileAnimating()
    {
        var drawer = OpenDrawer();
        Darkraise.Win32UI.Graphics.IVisualEffect fx = drawer;
        Assert.False(fx.ClipToBounds); // settled
        drawer.SetAnimProgressForTests(0.5f);
        Assert.True(fx.ClipToBounds); // mid-slide: window-body clip hides off-edge part
    }
}
