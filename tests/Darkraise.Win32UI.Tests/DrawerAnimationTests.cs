using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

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

    // ── T-6.12: Header / Body / Footer three-part anatomy (mirrors ModalDialog) ──

    [Fact]
    public void HeaderBodyFooter_ArrangeInThreeBands()
    {
        var header = new Marker();
        var body = new Marker();
        var footer = new Marker();
        var drawer = new Drawer
        {
            Header = header,
            Content = body,
            Footer = footer,
        };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        // Sheet = (440, 0, 360, 600). Pad=16, HeaderH=56, FooterH=60; close reserve = CloseHit 28 + gap 8 = 36.
        // Header: top band, right-inset to clear the close button.
        Assert.Equal(456, header.X); // 440 + 16
        Assert.Equal(16, header.Y); // 0 + 16
        Assert.Equal(292, header.Width); // 360 - 32 - 36
        Assert.Equal(24, header.Height); // 56 - 32

        // Body: between the reserves — top = Pad(16) + HeaderReserve(56); height loses both bands.
        Assert.Equal(456, body.X);
        Assert.Equal(72, body.Y); // 16 + 56
        Assert.Equal(328, body.Width); // 360 - 32
        Assert.Equal(452, body.Height); // 600 - 32 - 56 - 60

        // Footer: bottom band (mirrors ModalDialog's + 12 / - 24 inset).
        Assert.Equal(456, footer.X);
        Assert.Equal(552, footer.Y); // 600 - 60 + 12
        Assert.Equal(328, footer.Width);
        Assert.Equal(36, footer.Height); // 60 - 24
    }

    [Fact]
    public void Sheet_HeaderBodyFooter_ArrangeInThreeBands()
    {
        var header = new Marker();
        var body = new Marker();
        var footer = new Marker();
        var sheet = new Sheet
        {
            Header = header,
            Content = body,
            Footer = footer,
        }; // Side=Bottom, Extent=480
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.IsOpen = true;

        // SheetRect(bottom) = (0, 120, 800, 480), Bottom = 600.
        Assert.Equal(16, header.X);
        Assert.Equal(136, header.Y); // 120 + 16
        Assert.Equal(732, header.Width); // 800 - 32 - 36
        Assert.Equal(24, header.Height);

        Assert.Equal(16, body.X);
        Assert.Equal(192, body.Y); // 120 + 16 + 56
        Assert.Equal(768, body.Width); // 800 - 32
        Assert.Equal(332, body.Height); // 480 - 32 - 56 - 60

        Assert.Equal(16, footer.X);
        Assert.Equal(552, footer.Y); // 600 - 60 + 12
        Assert.Equal(768, footer.Width);
        Assert.Equal(36, footer.Height);
    }

    [Fact]
    public void HeaderFooter_PaintHairlines_ThatRideTheSlideInLockstep()
    {
        var drawer = new Drawer
        {
            Header = new Marker(),
            Content = new Marker(),
            Footer = new Marker(),
        };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        // Two full-width hairlines: header at sheet.Y + HeaderH (56.5), footer at sheet.Bottom - FooterH (540.5).
        var settled = Render(drawer);
        var hairlinesSettled = settled.Rects.Where(r => r.Op == "DrawLine" && r.W > 300).OrderBy(r => r.Y).ToList();
        Assert.Equal(2, hairlinesSettled.Count);
        Assert.Equal(56.5f, hairlinesSettled[0].Y, 1);
        Assert.Equal(540.5f, hairlinesSettled[1].Y, 1);

        // Mid-slide: both hairlines shift right by the SAME dx as the sheet chrome (lockstep).
        var surface = ThemeManager.Current.SurfaceRaised;
        var sheetSettled = settled.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );
        drawer.SetAnimProgressForTests(0.5f);
        var mid = Render(drawer);
        var sheetMid = mid.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );
        float dx = sheetMid.X - sheetSettled.X;
        Assert.True(dx > 0);
        var hairlinesMid = mid.Rects.Where(r => r.Op == "DrawLine" && r.W > 300).OrderBy(r => r.Y).ToList();
        Assert.Equal(2, hairlinesMid.Count);
        Assert.Equal(hairlinesSettled[0].X + dx, hairlinesMid[0].X, 1);
        Assert.Equal(hairlinesSettled[1].X + dx, hairlinesMid[1].X, 1);
    }

    [Fact]
    public void NullHeaderFooter_BodyGeometryAndPaint_StayByteIdentical()
    {
        // Explicit-size body: close-button reserve only, no header/footer bands, no hairlines.
        var body = new Marker { Width = 100, Height = 40 };
        var drawer = new Drawer { Content = body };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        Assert.Equal(456, body.X); // 440 + 16
        Assert.Equal(52, body.Y); // 16 + 36 (close reserve) — unchanged from today
        Assert.Equal(100, body.Width);
        Assert.Equal(40, body.Height);

        var ctx = Render(drawer);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.W > 300); // only the × glyph draws lines
    }

    [Fact]
    public void Sheet_NullHeaderFooter_PaintsNoHairlines()
    {
        var sheet = new Sheet { Content = new Marker() };
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.IsOpen = true;

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(sheet, ctx, 800, 600);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.W > 300);
    }

    [Fact]
    public void CloseButton_StaysLastChild_WithHeaderAndFooter()
    {
        // Adding Header/Footer children must NOT break the close-button last-child reorder.
        var drawer = new Drawer
        {
            Header = new Marker(),
            Content = new Marker(),
            Footer = new Marker(),
        };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Same(drawer.CloseButtonForTest, drawer.Children[^1]);
    }

    // ── T-6.13: the close × moves INSIDE the header band, vertically centred beside the
    // title — mirrors ModalDialog.CloseRect(card) exactly once a Header is populated. ──

    [Fact]
    public void HeaderCloseButton_IsCenteredInHeaderBand_RightAlignedWithPad()
    {
        // Sheet = (440, 0, 360, 600). HeaderH=56, CloseHit=28 -> Y centers at (56-28)/2 = 14.
        var drawer = new Drawer { Header = new Marker() };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var close = drawer.CloseButtonForTest;
        Assert.Equal(756, close.X); // 800 - 16 - 28
        Assert.Equal(14, close.Y); // 0 + (56 - 28) / 2
        Assert.Equal(28, close.Width);
        Assert.Equal(28, close.Height);
    }

    [Fact]
    public void Sheet_HeaderCloseButton_IsCenteredInHeaderBand()
    {
        // SheetRect(bottom) = (0, 120, 800, 480) -> close Y = 120 + (56 - 28) / 2 = 134.
        var sheet = new Sheet { Header = new Marker() };
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.IsOpen = true;

        var close = sheet.CloseButtonForTest;
        Assert.Equal(756, close.X); // 800 - 16 - 28
        Assert.Equal(134, close.Y); // 120 + (56 - 28) / 2
        Assert.Equal(28, close.Width);
        Assert.Equal(28, close.Height);
    }

    [Fact]
    public void NoHeader_CloseButton_StaysAtTheOriginalTopRightPosition()
    {
        // No Header slot populated -> no header band exists; the close × keeps its pre-T-6.13
        // top-right (Pad-inset) position exactly as it did before this task (byte-identical,
        // matching NullHeaderFooter_BodyGeometryAndPaint_StayByteIdentical's body-geometry pin).
        var drawer = OpenDrawer();
        var close = drawer.CloseButtonForTest;
        Assert.Equal(756, close.X);
        Assert.Equal(16, close.Y); // sheet.Y + Pad, unchanged
    }

    [Fact]
    public void HeaderCloseButton_PaintedGlyphCentersOnItsOwnArrangedRect_PaintEqualsHit()
    {
        var drawer = new Drawer { Header = new Marker() };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var close = drawer.CloseButtonForTest;
        var ctx = Render(drawer);

        // The × glyph draws as two crossing diagonals; RecordingDrawingContext records each as its
        // bounding box, so both diagonals land on the identical (cx-g, cy-g, 2g, 2g) box — asserting
        // that box sits centered inside (and never outside) the close button's OWN arranged rect is
        // exactly "paint == hit": both derive from the one CloseRect(sheet) computation.
        var glyphBoxes = ctx.Rects.Where(r => r.Op == "DrawLine" && r.W < 20).ToList();
        Assert.Equal(2, glyphBoxes.Count);
        Assert.All(
            glyphBoxes,
            box =>
            {
                Assert.True(box.X >= close.X && box.X + box.W <= close.X + close.Width);
                Assert.True(box.Y >= close.Y && box.Y + box.H <= close.Y + close.Height);
                Assert.Equal(close.X + close.Width / 2f, box.X + box.W / 2f, 1);
                Assert.Equal(close.Y + close.Height / 2f, box.Y + box.H / 2f, 1);
            }
        );
    }

    [Fact]
    public void Header_ReclaimsFullWidth_WhenShowCloseButtonFalse()
    {
        // ShowCloseButton=false collapses the header content's right-inset (no reserved slot for a
        // missing X) — the header band height itself does not collapse, only the width pull-in.
        var header = new Marker();
        var drawer = new Drawer { Header = header, ShowCloseButton = false };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        Assert.False(drawer.CloseButtonForTest.Visible);
        Assert.Equal(328, header.Width); // 360 - 32, no closeInset
    }

    [Fact]
    public void Sheet_Header_ReclaimsFullWidth_WhenShowCloseButtonFalse()
    {
        // Exercises the exact configuration ModalDemos' "Header, no close button" Sheet demo builds.
        var header = new Marker();
        var sheet = new Sheet { Header = header, ShowCloseButton = false };
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.IsOpen = true;

        Assert.False(sheet.CloseButtonForTest.Visible);
        Assert.Equal(768, header.Width); // 800 - 32, no closeInset
    }

    // ── T-6.14: ScrollBody — Content auto-wrapped in an internal scrollable viewport ──

    // Mirrors Window.HandleRetainedMouseWheel: hit-test for the deepest control, then
    // walk up calling IScrollable.HandleScroll until one consumes the wheel.
    private static Control? RouteWheel(Control root, int x, int y, int delta)
    {
        var current = HitTestEngine.HitTest(root, x, y);
        while (current is not null)
        {
            if (current is IScrollable s && s.HandleScroll(delta, horizontal: false))
                return current;
            current = current.Parent;
        }
        return null;
    }

    [Fact]
    public void ScrollBody_DefaultsToFalse_NoWrapperCreated()
    {
        var marker = new Marker { Width = 100, Height = 40 };
        var drawer = new Drawer { Content = marker };

        Assert.False(drawer.ScrollBody);
        Assert.Null(drawer.BodyScrollForTest);
        Assert.Contains(marker, drawer.Children); // direct child, unwrapped — today's behaviour
    }

    [Fact]
    public void Content_GetterReturnsConsumerInstance_WhenScrollBodyFalse()
    {
        var marker = new Marker();
        var drawer = new Drawer { Content = marker };
        Assert.Same(marker, drawer.Content);
    }

    [Fact]
    public void Content_GetterReturnsConsumerInstance_WhenScrollBodyTrue_AndIsWrappedInternally()
    {
        var marker = new Marker();
        var drawer = new Drawer { ScrollBody = true, Content = marker };

        Assert.Same(marker, drawer.Content); // getter identity preserved regardless of the wrap
        Assert.DoesNotContain(marker, drawer.Children); // not a direct child — wrapped instead
        Assert.NotNull(drawer.BodyScrollForTest);
        Assert.Contains(marker, drawer.BodyScrollForTest!.Children);
    }

    [Fact]
    public void Content_SetBeforeScrollBody_IsReWrapped_WhenScrollBodyToggledOn()
    {
        var marker = new Marker();
        var drawer = new Drawer { Content = marker };
        Assert.Contains(marker, drawer.Children); // direct child before the toggle

        drawer.ScrollBody = true;

        Assert.Same(marker, drawer.Content); // identity preserved across the re-wrap
        Assert.DoesNotContain(marker, drawer.Children); // moved into the wrapper
        Assert.NotNull(drawer.BodyScrollForTest);
        Assert.Contains(marker, drawer.BodyScrollForTest!.Children);
    }

    [Fact]
    public void Content_ToggledScrollBodyOff_UnwrapsBackToDirectChild()
    {
        var marker = new Marker();
        var drawer = new Drawer { ScrollBody = true, Content = marker };

        drawer.ScrollBody = false;

        Assert.Same(marker, drawer.Content); // identity preserved across the unwrap
        Assert.Contains(marker, drawer.Children); // direct child again
        Assert.Null(drawer.BodyScrollForTest); // the (now empty) wrapper was torn down
    }

    [Fact]
    public void DisposingTheDrawer_DisposesTheWrapper_AndTheConsumerContent_NoLeak()
    {
        var marker = new Marker();
        var host = new Panel();
        host.IsVisualNode = true;
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        host.Add(drawer);
        var wrapper = drawer.BodyScrollForTest;
        Assert.NotNull(wrapper);
        Assert.False(marker.IsDisposed);
        Assert.False(wrapper!.IsDisposed);

        host.Remove(drawer); // tears down the whole drawer subtree

        Assert.True(drawer.IsDisposed);
        Assert.True(wrapper.IsDisposed); // wrapper is control-owned — must not leak
        Assert.True(marker.IsDisposed); // consumer content follows Content's existing ownership contract
    }

    [Fact]
    public void ReassigningContent_WhileScrollBodyTrue_DisposesOldContent_ButNotTheWrapper()
    {
        var oldMarker = new Marker();
        var newMarker = new Marker();
        var drawer = new Drawer { ScrollBody = true, Content = oldMarker };
        var wrapper = drawer.BodyScrollForTest;

        drawer.Content = newMarker;

        Assert.True(oldMarker.IsDisposed); // replaced content is disposed (existing Content contract)
        Assert.False(newMarker.IsDisposed);
        Assert.False(wrapper!.IsDisposed); // the wrapper is reused, not torn down on a mere content swap
        Assert.Same(wrapper, drawer.BodyScrollForTest);
        Assert.Same(newMarker, drawer.Content);
    }

    [Fact]
    public void TogglingScrollBodyOff_DoesNotDisposeContent_OnlyTheWrapper()
    {
        var marker = new Marker();
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        var wrapper = drawer.BodyScrollForTest!;

        drawer.ScrollBody = false;

        Assert.False(marker.IsDisposed); // re-parented, not discarded — Detach/Add, never Remove
        Assert.True(wrapper.IsDisposed); // the wrapper itself is control-owned and torn down
        Assert.Same(marker, drawer.Content);
        Assert.Contains(marker, drawer.Children);
    }

    [Fact]
    public void ScrollBody_ContentSetAfterArrange_WrapperGetsTheBodyRect_NotFullBounds()
    {
        var drawer = new Drawer { ScrollBody = true };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600)); // sized before any Content exists

        drawer.Content = new Marker { Height = 2000 }; // first assignment creates the wrapper

        var scroll = drawer.BodyScrollForTest!;
        Assert.Equal(800 - 360 + 16, scroll.X); // sheet.X + Pad, not 0
        Assert.Equal(360 - 16 * 2, scroll.Width); // body width, not the full 800
        Assert.True(scroll.MaxScrollY > 0); // a correct viewport still reports the tall body as scrollable
    }

    [Fact]
    public void ScrollBody_TallContent_ReportsScrollableRange()
    {
        var marker = new Marker { Height = 2000 };
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var scroll = drawer.BodyScrollForTest!;
        Assert.True(scroll.ContentHeight >= 2000);
        Assert.True(scroll.MaxScrollY > 0); // taller than the body viewport -> scrollable
    }

    [Fact]
    public void ScrollBody_ShortContent_IsNotScrollable()
    {
        var marker = new Marker { Height = 40 };
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        Assert.Equal(0, drawer.BodyScrollForTest!.MaxScrollY);
    }

    [Fact]
    public void ScrollBody_ScrollTo_ShiftsThePaintedContent_WithinTheBodyRect()
    {
        var marker = new Marker { Height = 2000 };
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var before = Render(drawer).Rects.First(r => r.Op == "FillRectangle" && r.H == 2000 && r.Color.R == Marker.DefaultFill.R);

        drawer.BodyScrollForTest!.ScrollTo(200);
        var after = Render(drawer).Rects.First(r => r.Op == "FillRectangle" && r.H == 2000 && r.Color.R == Marker.DefaultFill.R);

        Assert.Equal(before.X, after.X, 1); // pure vertical scroll — X unaffected
        Assert.Equal(before.Y - 200, after.Y, 1);
    }

    [Fact]
    public void ScrollBody_ScrollOffset_ComposesWithTheSlideTransform_MidAnimation()
    {
        // The scrolled content must both slide with the sheet (chrome dx) AND sit at its scrolled
        // offset (Y) simultaneously — the ScrollViewer lives inside the same transformed pass as
        // the rest of the sheet's children (IVisualEffect applies once, at the Drawer node).
        var marker = new Marker { Height = 2000 };
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;

        var settled = Render(drawer);
        var contentSettled = settled.Rects.First(r =>
            r.Op == "FillRectangle" && r.H == 2000 && r.Color.R == Marker.DefaultFill.R
        );
        var surface = ThemeManager.Current.SurfaceRaised;
        var sheetSettled = settled.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );

        drawer.BodyScrollForTest!.ScrollTo(200);
        drawer.SetAnimProgressForTests(0.5f);
        var mid = Render(drawer);
        var contentMid = mid.Rects.First(r => r.Op == "FillRectangle" && r.H == 2000 && r.Color.R == Marker.DefaultFill.R);
        var sheetMid = mid.Rects.First(r =>
            r.Op == "FillRectangle" && r.W == 360 && r.Color.R == surface.R && r.Color.G == surface.G && r.Color.B == surface.B
        );

        float chromeDx = sheetMid.X - sheetSettled.X;
        Assert.True(chromeDx > 0);
        Assert.Equal(contentSettled.X + chromeDx, contentMid.X, 1); // slide dx applies
        Assert.Equal(contentSettled.Y - 200, contentMid.Y, 1); // scroll offset applies too
    }

    [Fact]
    public void ScrollBody_WheelOverBody_RoutesThroughTheFocusScope_ToTheInnerScrollViewer()
    {
        using var clock = new SmoothScrollerClock();
        var marker = new Marker { Height = 2000 };
        var drawer = new Drawer { ScrollBody = true, Content = marker };
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true; // pushes the drawer's focus scope (PushFocusScope)

        // Body rect for Side=Right/Extent=360, no header/footer: sheet (440,0,360,600), body
        // (456, 52, 328, 532) — well inside it, over the marker.
        var hit = HitTestEngine.HitTest(drawer, 600, 300);
        Assert.Same(marker, hit);

        var consumer = RouteWheel(drawer, 600, 300, -NativeConstants.WHEEL_DELTA);
        Assert.Same(drawer.BodyScrollForTest, consumer);
    }

    // ── T-6.15: grab handle + swipe-down-to-dismiss ──
    //
    // Sheet in an 800x600 host: SheetRect(Bottom) = (0, 120, 800, 480). The painted pill is
    // 36x4 at SpacingSm(8) below the sheet top -> (382, 128, 36, 4); the drag band is the strip
    // above the content inset -> (0, 120, 800, 16), so y in [120, 136).
    private const int PillPressX = 400;
    private const int PillPressY = 126;

    private static Sheet OpenSheet()
    {
        var sheet = new Sheet(); // Side=Bottom, Extent=480, ShowDragHandle=true
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.IsOpen = true; // no FrameScheduler -> snaps shown
        return sheet;
    }

    /// <summary>Top edge of the painted sheet panel — the only 800x480 SurfaceRaised fill.</summary>
    private static float PaintedSheetTop(RecordingDrawingContext ctx)
    {
        var surface = ThemeManager.Current.SurfaceRaised;
        // Tolerances, not exact floats: a fractional slide offset leaves the recorded extent a
        // hair under its nominal size (480 -> 479.99997) once it round-trips through the transform.
        return ctx
            .Rects.First(r =>
                r.Op == "FillRectangle"
                && MathF.Abs(r.W - 800f) < 0.5f
                && MathF.Abs(r.H - 480f) < 0.5f
                && r.Color.R == surface.R
                && r.Color.G == surface.G
                && r.Color.B == surface.B
            )
            .Y;
    }

    private static List<RecordingDrawingContext.RecordedRect> Pills(RecordingDrawingContext ctx) =>
        ctx.Rects.Where(r => r.Op == "FillRoundedRect" && MathF.Abs(r.W - 36f) < 0.5f && MathF.Abs(r.H - 4f) < 0.5f).ToList();

    [Fact]
    public void Sheet_PaintsGrabberPill_AtSpacingSmBelowTheTopEdge()
    {
        var sheet = OpenSheet();
        var tokens = ThemeManager.Current;

        var pill = Assert.Single(Pills(Render(sheet)));
        Assert.Equal(382f, pill.X, 1); // (800 - 36) / 2 — horizontally centred
        Assert.Equal(120f + tokens.SpacingSm, pill.Y, 1);
        Assert.Equal(2f, pill.Radius, 1); // radius = half height -> a pill
        Assert.Equal(tokens.ForegroundSubtle, pill.Color);
    }

    [Fact]
    public void Drawer_PaintsNoGrabberPill_ByDefault()
    {
        var drawer = OpenDrawer();
        Assert.False(drawer.ShowDragHandle);
        Assert.Empty(Pills(Render(drawer)));
    }

    [Fact]
    public void GrabberPill_IsGatedOnBottomAnchoring_NotJustTheFlag()
    {
        var drawer = new Drawer { ShowDragHandle = true }; // Side=Right
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;
        Assert.Empty(Pills(Render(drawer)));

        drawer.Side = Drawer.DrawerSide.Bottom;
        Assert.Single(Pills(Render(drawer)));
    }

    [Fact]
    public void GrabberPill_PaintedRect_LiesInsideTheBandThatAcceptsTheDrag()
    {
        // paint == hit: the pill is painted from GrabberRect and the drag band is derived from that
        // same rect, so the visible affordance can never sit outside what actually starts a drag.
        var sheet = OpenSheet();
        var pill = Assert.Single(Pills(Render(sheet)));

        // Top-left and bottom-right pixels of the painted pill both begin a drag.
        foreach (var (x, y) in new[] { ((int)pill.X, (int)pill.Y), ((int)(pill.X + pill.W) - 1, (int)(pill.Y + pill.H) - 1) })
        {
            var probe = OpenSheet();
            probe.OnMouseDown(MouseButton.Left, x, y);
            probe.OnMouseMove(x, y + 60);
            Assert.Equal(180f, PaintedSheetTop(Render(probe)), 1); // 120 + 60 -> the drag took
        }
    }

    [Fact]
    public void PressBelowTheGrabberBand_StartsNoDrag_AndDoesNotDismiss()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, 136); // first row below the 16px band
        sheet.OnMouseMove(PillPressX, 400);

        Assert.True(sheet.IsOpen); // inside the sheet — no scrim dismissal either
        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1); // unmoved
    }

    [Fact]
    public void DraggingTheGrabberDown_MovesTheSheetOneToOneWithThePointer()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);

        sheet.OnMouseMove(PillPressX, PillPressY + 100);
        Assert.Equal(220f, PaintedSheetTop(Render(sheet)), 1); // 120 + 100 exactly — no easing curve

        sheet.OnMouseMove(PillPressX, PillPressY + 40); // dragging back up follows too
        Assert.Equal(160f, PaintedSheetTop(Render(sheet)), 1);
    }

    [Fact]
    public void GrabbingTheHandleMidSlide_DoesNotJumpTheSheet()
    {
        // The ease switches off for the drag, so the gesture has to start from where the sheet is
        // being DRAWN, not from the raw scalar behind it.
        var sheet = OpenSheet();
        sheet.SetAnimProgressForTests(0.5f); // part-way through the open slide
        float before = PaintedSheetTop(Render(sheet));
        int pressY = (int)before + 8; // inside the displaced handle band

        sheet.OnMouseDown(MouseButton.Left, PillPressX, pressY);
        sheet.OnMouseMove(PillPressX, pressY); // pressed, pointer has not travelled yet

        Assert.Equal(before, PaintedSheetTop(Render(sheet)), 1);
    }

    [Fact]
    public void DraggingTheGrabberUp_IsClampedAtFullyOpen()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY - 200);

        var ctx = Render(sheet);
        Assert.Equal(120f, PaintedSheetTop(ctx), 1); // never rides above the docked edge
        // The scrim alpha is the direct read-out of shown-ness, and unlike the panel position it
        // stays sensitive above 1 (the slide transform is skipped once progress settles) — so this is
        // what actually catches an unclamped drag overshooting fully-open.
        var backdrop = ThemeTokens.ScrimModalBackdrop;
        var painted = ctx.Rects.First(r => r.Op == "FillRoundedRect" && r.W == 800f && r.Color.R == 0 && r.Color.B == 0);
        Assert.Equal(backdrop.A, painted.Color.A);
    }

    [Fact]
    public void FrameTick_DoesNotAdvanceProgress_WhileDragging()
    {
        // The tick and the drag share _animProgress; the tick must yield entirely mid-drag or it
        // would drag the sheet back toward _animTarget under the user's pointer.
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 100);

        ((Darkraise.Win32UI.Graphics.IFrameTickable)sheet).OnFrameTick(5000f); // would slam to target

        Assert.Equal(220f, PaintedSheetTop(Render(sheet)), 1); // still exactly where the pointer left it
    }

    [Fact]
    public void FrameTick_ResumesAfterTheDragEnds()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 100);
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 100); // above threshold -> snap back

        sheet.SetAnimProgressForTests(0.5f);
        sheet.SetAnimTargetForTests(1f);
        ((Darkraise.Win32UI.Graphics.IFrameTickable)sheet).OnFrameTick(5000f);

        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1); // the tick owns the scalar again
    }

    [Fact]
    public void ReleasingBelowTheDismissThreshold_Dismisses()
    {
        // modals.md §Sheet Motion: releasing with less than 60% of the sheet still on screen
        // dismisses. Extent 480 -> more than 192px of travel.
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 250);
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 250);

        Assert.False(sheet.IsOpen);
    }

    [Fact]
    public void ReleasingAboveTheDismissThreshold_SnapsBack()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 150); // 150/480 -> 69% still shown
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 150);

        Assert.True(sheet.IsOpen);
        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1); // back at the docked edge
        Assert.False(((Darkraise.Win32UI.Graphics.IVisualEffect)sheet).ClipToBounds); // settled, not mid-tween
    }

    [Fact]
    public void Escape_MidDrag_StillDismisses()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 60);

        Assert.True(sheet.OnKeyDown(0x1B));
        Assert.False(sheet.IsOpen);
    }

    [Fact]
    public void ScrimClick_MidDrag_StillDismisses()
    {
        var sheet = OpenSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 60);

        sheet.OnMouseDown(MouseButton.Left, PillPressX, 20); // above the sheet -> scrim
        Assert.False(sheet.IsOpen);
    }

    [Fact]
    public void NonDismissibleSheet_DoesNotDragOnGrabberPress()
    {
        // Drag-to-dismiss is a dismissal path, so it obeys Dismissible exactly like Esc and the
        // scrim click do. The pill still paints — it is the sheet's visual signature.
        var sheet = OpenSheet();
        sheet.Dismissible = false;
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 250);
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 250);

        Assert.True(sheet.IsOpen);
        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1);
        Assert.Single(Pills(Render(sheet)));
    }

    // ── T-3.12: grab-handle hover fill + hand cursor ──

    [Fact]
    public void HoveringTheGrabberBand_PaintsForegroundMutedFill()
    {
        var sheet = OpenSheet();
        var tokens = ThemeManager.Current;

        sheet.OnMouseMove(PillPressX, PillPressY); // enters the band, no press

        var pill = Assert.Single(Pills(Render(sheet)));
        Assert.Equal(tokens.ForegroundMuted, pill.Color);
    }

    [Fact]
    public void GrabberFill_RestHoverDragging_AreTheNamedTokensAndMutuallyDistinct()
    {
        var sheet = OpenSheet();
        var tokens = ThemeManager.Current;

        var rest = Assert.Single(Pills(Render(sheet)));
        Assert.Equal(tokens.ForegroundSubtle, rest.Color);

        sheet.OnMouseMove(PillPressX, PillPressY);
        var hover = Assert.Single(Pills(Render(sheet)));
        Assert.Equal(tokens.ForegroundMuted, hover.Color);

        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 10); // now dragging — tops the ramp over hover
        var dragging = Assert.Single(Pills(Render(sheet)));
        Assert.Equal(tokens.Foreground, dragging.Color);

        // Pinning each state to its token alone would still pass a bug that collapsed two states
        // onto the same value in a theme where those tokens happen to sit close together — the ramp
        // only means something once the three are also confirmed distinct from one another.
        Assert.NotEqual(rest.Color, hover.Color);
        Assert.NotEqual(hover.Color, dragging.Color);
        Assert.NotEqual(rest.Color, dragging.Color);
    }

    [Fact]
    public void GrabberHover_ClearsOnMouseLeave()
    {
        // The pointer leaving the WINDOW entirely never runs through OnMouseMove at all — a flag
        // only cleared by re-checking band containment on the next move would stay stuck hovered
        // forever once the cursor exits the sheet.
        var sheet = OpenSheet();
        var tokens = ThemeManager.Current;

        sheet.OnMouseMove(PillPressX, PillPressY);
        Assert.Equal(tokens.ForegroundMuted, Assert.Single(Pills(Render(sheet))).Color);
        Assert.Equal(CursorType.Hand, sheet.Cursor);

        sheet.OnMouseLeave();

        Assert.Equal(tokens.ForegroundSubtle, Assert.Single(Pills(Render(sheet))).Color);
        Assert.Equal(CursorType.Arrow, sheet.Cursor);
    }

    [Fact]
    public void Cursor_IsHandOverTheBand_AndArrowElsewhereOnTheSheet()
    {
        // Moving from the band down into the sheet body is NOT a hit-target change (both are the
        // Drawer itself — no child covers the sheet's body), so no OnMouseLeave fires for it either;
        // the cursor still has to flip back on this path, not only on a real window-leave.
        var sheet = OpenSheet();
        Assert.Equal(CursorType.Arrow, sheet.Cursor);

        sheet.OnMouseMove(PillPressX, PillPressY);
        Assert.Equal(CursorType.Hand, sheet.Cursor);

        sheet.OnMouseMove(PillPressX, 400);
        Assert.Equal(CursorType.Arrow, sheet.Cursor);
    }

    [Fact]
    public void GrabberHover_IsGatedOnDragHandleActive()
    {
        // Side=Right on a plain Drawer: ShowDragHandle defaults off, so DragHandleActive is false.
        // DragHandleActive already gates both the pill's paint (OnPaintContent) and the drag's hit
        // test (OnMouseDown) — the same flag gating hover cannot disable it on a sheet where the
        // handle IS shown, because no such configuration exists (nothing to hover when nothing paints).
        var drawer = OpenDrawer();
        drawer.OnMouseMove(400, 8); // coordinates that would land inside a Bottom sheet's band

        Assert.Equal(CursorType.Arrow, drawer.Cursor);
        Assert.Empty(Pills(Render(drawer)));
    }

    [Fact]
    public void ReducedMotion_DragStillTracksThePointer_AndTheReleaseTweenIsInstant()
    {
        // modals.md §Sheet Motion: "Reduced motion: instant show/hide but drag still tracks (it is
        // manipulation, not animation)." Tracking is identical to motion-on; only the release tween
        // collapses, and it does so through the §7 token clamp already in DefaultOpenDurationMs.
        using var motion = new MotionSettingsScope(false);
        var sheet = OpenSheet();
        Assert.Equal(TimeSpan.Zero, sheet.OpenDuration);

        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 100);
        Assert.Equal(220f, PaintedSheetTop(Render(sheet)), 1); // tracks 1:1 with animations off

        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 100);
        sheet.SetAnimProgressForTests(0.2f);
        ((Darkraise.Win32UI.Graphics.IFrameTickable)sheet).OnFrameTick(1f);
        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1); // one 1ms tick settles it

        MotionSettingsScope.Set(true);
        var animated = OpenSheet();
        animated.SetAnimProgressForTests(0.2f);
        ((Darkraise.Win32UI.Graphics.IFrameTickable)animated).OnFrameTick(1f);
        Assert.True(PaintedSheetTop(Render(animated)) > 120f); // the same tick is still mid-tween
    }

    // ── T-6.15 fix round 1: the release seam. Both tests below run the WITH-scheduler tween branch
    // (StartAnim), not the discrete no-scheduler snap — a mapping discontinuity between the drag and
    // the tween that follows it is only observable on the branch that actually tweens. ──

    private static Sheet OpenSheetWithTween()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        // Every open/close reorders the sheet (Detach + Add), and ContainerControl.Add only
        // propagates OwnerWindow when the child is already a visual node or the parent is one.
        // Detach has just cleared the child's flag, so on a Window that never realized an HWND the
        // re-Add silently drops OwnerWindow — and StartAnim() then falls through to the discrete
        // no-scheduler branch, leaving these tests unable to observe the tween at all. Marking the
        // WINDOW a visual node (what realizing one really does) makes the propagation hold for the
        // first Add and every later one, so no test body has to remember to restore anything.
        window.IsVisualNode = true;
        var sheet = new Sheet();
        window.Add(sheet);
        sheet.IsOpen = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        sheet.SetAnimProgressForTests(1f); // settled open; the enter tween is not what these exercise
        Assert.NotNull(sheet.OwnerWindow?.FrameScheduler); // the branch under test must really be live
        return sheet;
    }

    [Fact]
    public void ReleasingASnapBackDrag_TweensWithoutTeleporting()
    {
        var sheet = OpenSheetWithTween();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 150);
        float lastDragFrame = PaintedSheetTop(Render(sheet));
        Assert.Equal(270f, lastDragFrame, 1); // 120 + 150

        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 150);

        // Release seam: no time has elapsed, so the first paint after the pointer lifts must be
        // exactly where the drag left the sheet.
        Assert.Equal(lastDragFrame, PaintedSheetTop(Render(sheet)), 1);

        // The spring-back has to be a visible journey, not an instant snap.
        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sheet;
        fx.OnFrameTick((float)sheet.OpenDuration.TotalMilliseconds / 8f);
        float mid = PaintedSheetTop(Render(sheet));
        Assert.InRange(mid, 121f, 269f);

        // Settle seam: lands exactly on the docked edge.
        fx.OnFrameTick((float)sheet.OpenDuration.TotalMilliseconds);
        Assert.Equal(120f, PaintedSheetTop(Render(sheet)), 1);
        Assert.True(sheet.IsOpen);
    }

    [Fact]
    public void ReleasingADismissDrag_TweensOutWithoutTeleporting()
    {
        var sheet = OpenSheetWithTween();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 288); // past the 60% threshold
        float lastDragFrame = PaintedSheetTop(Render(sheet));
        Assert.Equal(408f, lastDragFrame, 1); // 120 + 288

        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 288);
        Assert.False(sheet.IsOpen);

        // Release seam: the exit must start from where the finger let go, never snap back up first.
        Assert.Equal(lastDragFrame, PaintedSheetTop(Render(sheet)), 1);

        var fx = (Darkraise.Win32UI.Graphics.IFrameTickable)sheet;
        fx.OnFrameTick((float)sheet.CloseDuration.TotalMilliseconds / 8f);
        Assert.InRange(PaintedSheetTop(Render(sheet)), 409f, 600f); // keeps going DOWN and out

        fx.OnFrameTick((float)sheet.CloseDuration.TotalMilliseconds);
        Assert.False(sheet.Visible); // exit completes
    }

    [Fact]
    public void AfterASnapBackTweenSettles_TheEasedMappingResumes()
    {
        // The endpoints are the only values where the linear and eased mappings agree, so settling
        // is the one safe place to switch back — and it must actually happen, or every later tween
        // on this sheet would run linear too.
        var sheet = OpenSheetWithTween();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 150);
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 150);
        ((Darkraise.Win32UI.Graphics.IFrameTickable)sheet).OnFrameTick((float)sheet.OpenDuration.TotalMilliseconds * 2f); // run the spring-back to completion

        sheet.SetAnimTargetForTests(0f);
        sheet.SetAnimProgressForTests(0.5f);

        float eased = 120f + (1f - OverlayMotion.Ease(0.5f, entering: false)) * 480f;
        Assert.Equal(eased, PaintedSheetTop(Render(sheet)), 1);
    }

    [Fact]
    public void AfterADismissTweenSettles_TheEasedMappingResumes()
    {
        var sheet = OpenSheetWithTween();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 288);
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 288);
        ((Darkraise.Win32UI.Graphics.IFrameTickable)sheet).OnFrameTick((float)sheet.CloseDuration.TotalMilliseconds * 2f); // run the exit to completion
        Assert.False(sheet.Visible);

        sheet.IsOpen = true;
        sheet.SetAnimProgressForTests(0.5f);

        float eased = 120f + (1f - OverlayMotion.Ease(0.5f, entering: true)) * 480f;
        Assert.Equal(eased, PaintedSheetTop(Render(sheet)), 1);
    }
}
