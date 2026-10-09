using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDisabledDimTests
{
    public WindowDisabledDimTests() => ThemeManager.Initialize();

    [Fact]
    public void DisabledWindow_BlursOwnerBackdrop_ByDefault()
    {
        // DisabledBackdropBlur defaults to true, so the disabled scrim routes through
        // FillRoundedRectBackdropBlur instead of a flat fill. RecordingDrawingContext doesn't
        // override that member, so it runs IDrawingContext's default fallback — which itself
        // delegates to FillRoundedRect (see DrawerAnimationTests.MidAnimation_BackdropAlphaTracksEasedProgress
        // for the same fallback asserted on ModalDialog/Drawer) — giving the blur path a
        // distinct, headlessly-assertable op from the flat-fill path.
        var window = new Window();
        window.SetDisabledDimForTest(true);

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.W == 800 && r.H == 600 && r.Color.R == 0 && r.Color.A == 100
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
    }

    [Fact]
    public void DisabledWindow_OptOut_PaintsFlatDimScrim()
    {
        // Opting out (DisabledBackdropBlur = false) must flip the recorded op back to the flat
        // fill — the teeth on the default-blur assertion above.
        var window = new Window { DisabledBackdropBlur = false };
        window.SetDisabledDimForTest(true);

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.W == 800 && r.H == 600 && r.Color.R == 0 && r.Color.A == 100
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
    }

    [Fact]
    public void DisabledWindow_Minimized_SkipsBlur_PaintsFlatDimScrim()
    {
        // Blurring the whole client every paint has real GPU cost (Direct2DDrawingContext's
        // impl snapshots the render target and composites offset copies) — paying that while
        // the window isn't even visible would be pure waste. DisabledBackdropBlur stays true
        // (the default) here; only IsMinimized flips, via the SetMinimizedForTest seam (a bare
        // Window's Handle is IntPtr.Zero, so the real IsIconic(Handle) read is unreachable in
        // tests without it) — so this pins the minimised-skip half of the gate independently of
        // the opt-out half already covered above.
        var window = new Window();
        window.SetDisabledDimForTest(true);
        window.SetMinimizedForTest(true);

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.W == 800 && r.H == 600 && r.Color.R == 0 && r.Color.A == 100
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
    }

    [Fact]
    public void EnabledWindow_PaintsNoScrim()
    {
        var window = new Window();

        var ctx = new RecordingDrawingContext();
        window.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 800 && r.Color.R == 0 && r.Color.A == 100);
    }
}
