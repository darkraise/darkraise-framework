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
    public void MidAnimation_BackdropAlphaTracksEasedProgress()
    {
        var drawer = OpenDrawer(); // BackdropBlur defaults to 8 -> blurred backdrop
        drawer.SetAnimProgressForTests(0.5f);
        var ctx = Render(drawer);
        // The default FillRoundedRectBackdropBlur impl records a full-window FillRoundedRect tint.
        var backdrop = ctx.Rects.First(r =>
            r.Op == "FillRoundedRect" && r.Color.R == 0 && r.Color.G == 0 && r.Color.B == 0 && r.W == 800f
        );
        Assert.Equal((byte)(110 * OverlayMotion.EaseOut(0.5f)), backdrop.Color.A);
    }

    [Fact]
    public void Backdrop_UsesBlur_WhenBackdropBlurEnabled()
    {
        var drawer = OpenDrawer(); // BackdropBlur defaults to 8
        var ctx = Render(drawer);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 800f && r.Color.R == 0 && r.Color.B == 0);
    }

    [Fact]
    public void Backdrop_FallsBackToFlatScrim_WhenBlurDisabled()
    {
        var drawer = OpenDrawer();
        drawer.BackdropBlur = 0f;
        var ctx = Render(drawer);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 800f && r.Color.R == 0 && r.Color.B == 0);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 800f);
    }

    [Fact]
    public void CloseButton_PaintsGlyphInTopRightOfSheet()
    {
        var drawer = OpenDrawer(); // Side=Right, Extent=360 -> sheet x in [440, 800)
        var ctx = Render(drawer);
        var glyph = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Equal(2, glyph.Count); // the two diagonals of the X
        Assert.All(glyph, l => Assert.True(l.X >= 740 && l.Y < 60, $"glyph at ({l.X},{l.Y}) not in the sheet's top-right"));
    }

    [Fact]
    public void CloseButton_NotPainted_WhenDisabled()
    {
        var drawer = OpenDrawer();
        drawer.ShowCloseButton = false;
        var ctx = Render(drawer);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine");
    }

    [Fact]
    public void ClickingCloseButton_ClosesDrawer()
    {
        // MS-30: the × is a real child control — the router routes the press+release to it and
        // fires its OnClick, which dismisses.
        var drawer = OpenDrawer();
        drawer.CloseButtonForTest.OnClick();
        Assert.False(drawer.IsOpen);
    }

    [Fact]
    public void CloseButton_ClosesEvenWhenNotDismissible()
    {
        var drawer = OpenDrawer();
        drawer.Dismissible = false;
        drawer.CloseButtonForTest.OnClick();
        Assert.False(drawer.IsOpen);
    }

    [Fact]
    public void CursorIsHand_OverCloseButton()
    {
        // The cursor resolves from the DEEPEST hovered control (Window WM_SETCURSOR rule) — the
        // × child owns the hand cursor now, positioned at the sheet's top-right by layout.
        var drawer = OpenDrawer(); // sheet (440,0,360,600) -> close rect (752, 20, 28, 28)
        var close = drawer.CloseButtonForTest;
        Assert.Equal(CursorType.Hand, close.Cursor);
        Assert.True(close.X >= 740 && close.Y < 60, $"close button at ({close.X},{close.Y}) not in the sheet's top-right");
    }

    [Fact]
    public void CloseButton_Hover_PaintsSubtleHoverFillAtRadiusSm()
    {
        // MS-30: hover state lives on the × child; same SubtleHoverFill chip at RadiusSm.
        var drawer = OpenDrawer();
        drawer.CloseButtonForTest.IsHovered = true;

        var tokens = ThemeManager.Current;
        var style = drawer.CloseButtonForTest.CurrentBoxStyle;
        Assert.Equal(tokens.SubtleHoverFill, style.Background);
        Assert.Equal(tokens.RadiusSm, style.Radius.TopLeft);
    }

    [Fact]
    public void CloseButton_IsTabbable_KeyboardOperable_AndRinged()
    {
        // MS-30: the × is individually focusable with the par-6 ring; Enter dismisses.
        var drawer = OpenDrawer();
        var close = drawer.CloseButtonForTest;
        Assert.True(close.Focusable);

        close.IsFocusVisible = true;
        Assert.NotNull(close.CurrentBoxStyle.FocusRing);

        Assert.True(close.OnKeyDown(0x0D));
        Assert.False(drawer.IsOpen);
    }

    [Fact]
    public void Content_IsPushedBelowHeader_WhenCloseButtonShown()
    {
        var marker = new Marker { Width = 100, Height = 40 };
        var drawer = new Drawer { Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // settled (no FrameScheduler)

        var ctx = Render(drawer);
        var content = ctx.Rects.First(r => r.Op == "FillRectangle" && r.W == 100 && r.Color.R == Marker.DefaultFill.R);
        Assert.Equal(52, content.Y, 1); // 16 top inset + 36 header reserve (CloseHit 28 + 8 gap)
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
        // Side=Right, sheet final (settled) rect x in [440, 800). Mid-animation the sheet is still
        // displaced toward its hidden (off-screen right) position by (1 - eased) * Extent — computed
        // from the real §7 Entrance curve rather than a pinned pixel offset, so this stays correct
        // regardless of the exact bezier shape.
        float eased = OverlayMotion.Ease(0.5f, entering: true);
        int visualSheetStart = 440 + (int)((1f - eased) * 360f);

        var drawer = OpenDrawer();
        drawer.SetAnimProgressForTests(0.5f);
        drawer.OnMouseDown(MouseButton.Left, visualSheetStart - 5, 300); // just left of the visible sheet -> scrim
        Assert.False(drawer.IsOpen); // dismisses — click landed on visible scrim

        var drawer2 = OpenDrawer();
        drawer2.SetAnimProgressForTests(0.5f);
        drawer2.OnMouseDown(MouseButton.Left, visualSheetStart + 5, 300); // just right of the edge -> sheet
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

    [Fact]
    public void OpenDuration_GovernsTheEnterTick()
    {
        var drawer = new Drawer { OpenDuration = TimeSpan.FromMilliseconds(200), CloseDuration = TimeSpan.FromMilliseconds(100) };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // snaps to 1 (no scheduler); _animTarget = 1
        drawer.SetAnimProgressForTests(0f);

        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)drawer;
        fx.OnFrameTick(100f); // 100/200 = halfway
        Assert.True(((Darkraise.Win32UI.Graphics.IVisualEffect)drawer).ClipToBounds); // still mid-animation
        fx.OnFrameTick(100f); // 200/200 = settled open
        Assert.False(((Darkraise.Win32UI.Graphics.IVisualEffect)drawer).ClipToBounds);
        Assert.True(drawer.Visible);
    }

    [Fact]
    public void CloseDuration_GovernsTheExitTick()
    {
        var drawer = new Drawer { OpenDuration = TimeSpan.FromMilliseconds(200), CloseDuration = TimeSpan.FromMilliseconds(100) };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // progress snapped to 1
        drawer.SetAnimTargetForTests(0f); // simulate an animated close without a scheduler

        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)drawer;
        fx.OnFrameTick(50f); // 50/100 = halfway out
        Assert.True(drawer.Visible);
        fx.OnFrameTick(50f); // 100/100 = close completes
        Assert.False(drawer.Visible); // completion hides the drawer
    }
}
