namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MarqueeTests
{
    public MarqueeTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_ClipsScrollingTextToTheContentArea()
    {
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Text = "Deploy succeeded • 4 jobs queued • Cache warmed • All systems nominal.    ",
        };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        marquee.PaintContentForTest(ctx, content);

        // The scrolling copies run past the box edges; the clip is what keeps them inside.
        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
    }

    // ── Reduced motion (Task 5.3, M-27): feedback.md — offset rests at 0, no ticking. The
    // ellipsis/tooltip/"Show all" affordance is out of scope, ledgered for a later phase. ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 500, Height = 24 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void FrameTick_RestsOffsetAtZero_AndUnregisters_WhenAnimationsAreDisabledMidScroll()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // registers with the FrameScheduler

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        Assert.True(marquee.OffsetForTest > 0f);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-scroll
        fx.OnFrameTick(16f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee), "a frozen Marquee must stop ticking");
    }

    [Fact]
    public void OnPaintContent_ReRegisters_AfterAnimationsAreReEnabled()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        using (var scope = new MotionSettingsScope(false))
        {
            marquee.OwnerWindow = window;
            marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // reduced motion: never registers
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

            marquee.PaintContentForTest(ctx, content);
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee)); // still reduced
        }

        // Animations back on (scope disposed) — the next paint pass (the WM_SETTINGCHANGE
        // handler's invalidate) must re-arm it.
        marquee.PaintContentForTest(ctx, content);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    // ── Stop + visibility gating (Task 5.5, M-26): composes with the 5.3 reduced-motion gate above —
    // same OnFrameTick rest-and-unregister / paint-time re-arm shape, extended to also read IsScrolling
    // and Visible rather than adding a second mechanism. ──

    [Fact]
    public void IsScrolling_False_UnregistersAndRestsOffsetAtZero()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        Assert.True(marquee.OffsetForTest > 0f);

        marquee.IsScrolling = false;

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void IsScrolling_SameValue_IsNoOp()
    {
        var marquee = new Marquee();
        Assert.True(marquee.IsScrolling);

        marquee.IsScrolling = true; // guarded setter — no-op on the same value

        Assert.True(marquee.IsScrolling);
    }

    [Fact]
    public void IsScrolling_TrueAgain_ReRegistersAfterPaint_NotBeforeAPaintPass()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        marquee.IsScrolling = false;
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.IsScrolling = true;
        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(marquee),
            "flipping the flag alone must not register — only a paint pass re-arms, mirroring the reduced-motion gate"
        );

        var ctx = new RecordingDrawingContext();
        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void Visible_False_UnregistersOnNextTick_NotImmediately()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.Visible = false;
        Assert.True(
            window.FrameScheduler!.IsRegisteredContinuousForTest(marquee),
            "still registered until the next tick observes the hidden state"
        );

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(16f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void Visible_TrueAgain_ReArmsOnPaint()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        marquee.Visible = false;
        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(16f);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.Visible = true;
        var ctx = new RecordingDrawingContext();
        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    // ── Pause on hover (Task 3.10): holds the offset in place rather than routing through
    // IsScrolling, whose setter resets the offset to 0 — that would snap the strip back to the
    // start on every mouse-over instead of freezing it where it stands. ──

    [Fact]
    public void PauseOnHover_OnMouseEnter_HoldsOffsetAcrossTicks()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float heldOffset = marquee.OffsetForTest;
        Assert.True(heldOffset > 0f);

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);
        fx.OnFrameTick(500f);

        Assert.Equal(heldOffset, marquee.OffsetForTest);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee), "must stay registered to resume on leave");
    }

    [Fact]
    public void PauseOnHover_OnMouseLeave_ResumesFromTheHeldOffset_NotFromZero()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float heldOffset = marquee.OffsetForTest;

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f); // paused — offset must not move

        // Anti-IsScrolling-trap assertion: the offset must still be the pre-leave value, not 0 —
        // if pause were wired through IsScrolling, this would already have snapped to 0.
        Assert.Equal(heldOffset, marquee.OffsetForTest);

        marquee.OnMouseLeave();
        fx.OnFrameTick(500f);

        Assert.True(marquee.OffsetForTest > heldOffset, "resuming must advance from the held offset, not restart from 0");
    }

    [Fact]
    public void PauseOnHover_False_OnMouseEnter_DoesNotFreeze()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" }; // PauseOnHover defaults to false
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float offsetBeforeHover = marquee.OffsetForTest;

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);

        Assert.True(marquee.OffsetForTest > offsetBeforeHover);
    }

    [Fact]
    public void PauseOnHover_ReducedMotion_OffsetStaysZero_TickerUnaffected()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();

        using var scope = new MotionSettingsScope(false);
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // reduced motion: never registers

        var fx = (IFrameTickable)marquee;
        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.OnMouseLeave();
        fx.OnFrameTick(500f);

        Assert.Equal(0f, marquee.OffsetForTest);
    }

    // ── Custom control content (T-3.11): a Marquee scrolls an arbitrary control as a non-child visual
    // node — measured/arranged ONCE per paint, drawn once per wrap copy at the scroll offsets, mirroring
    // Swap's non-child render recipe. ──

    // Counts Measure/Arrange/render invocations and draws a single marker rect so the wrap copies are
    // findable in the recorded stream.
    private sealed class SpyContent : Control
    {
        public int ArrangeCount;
        public int RenderCount;

        public SpyContent()
        {
            UsesBoxModel = true;
            Width = 100;
            Height = 16;
        }

        public override Size MeasureOverride(Size available) => new(100, 16);

        public override void ArrangeOverride(Rectangle bounds)
        {
            ArrangeCount++;
            base.ArrangeOverride(bounds);
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            RenderCount++;
            ctx.FillRectangle(
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                ThemeManager.Current.Foreground
            );
        }
    }

    private sealed class DisposeSpy : Control
    {
        public bool Disposed;

        protected override void OnDisposing()
        {
            Disposed = true;
            base.OnDisposing();
        }
    }

    // Throws instead of silently overflowing the stack if a paint pass re-enters host layout.
    private sealed class LayoutCountingWindow : Window
    {
        public int LayoutCount;

        public override void PerformLayout()
        {
            if (++LayoutCount > 30)
                throw new System.InvalidOperationException(
                    "Marquee paint re-entered host layout — measure/arrange inside the paint pass must not RequestHostLayout."
                );
            base.PerformLayout();
        }
    }

    [Fact]
    public void OnPaintContent_MeasuresAndArrangesContentOncePerPaint_ThenRendersEachWrapCopy()
    {
        var content = new SpyContent();
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Content = content,
        };
        var ctx = new RecordingDrawingContext();

        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        // Arranged exactly once, but rendered once per wrap copy — the content is 100 wide, so several
        // copies fit the 500-wide viewport.
        Assert.Equal(1, content.ArrangeCount);
        Assert.True(content.RenderCount >= 2, $"expected multiple wrap copies, saw {content.RenderCount}");
        Assert.Equal(content.RenderCount, ctx.Rects.Count(r => r.Op == "FillRectangle"));

        // The copies sit at the wrap offsets: 100-wide content + a 2 x SpacingXl gap.
        float full = 100 + 2 * ThemeManager.Current.SpacingXl;
        var xs = ctx.Rects.Where(r => r.Op == "FillRectangle").Select(r => r.X).OrderBy(x => x).ToList();
        Assert.Equal(0f, xs[0], 1f);
        Assert.Equal(full, xs[1], 1f);
    }

    [Fact]
    public void OnPaintContent_MeasuringContentDoesNotReEnterHostLayout()
    {
        var window = new LayoutCountingWindow();
        var content = new SpyContent();
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Width = 500,
            Height = 24,
            Content = content,
        };
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        window.LayoutCount = 0; // baseline after setup — only the paint pass is under test
        var ctx = new RecordingDrawingContext();
        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.Equal(0, window.LayoutCount);
        Assert.True(content.RenderCount >= 1, "the paint pass must still complete and draw the content");
    }

    [Fact]
    public void OnPaintContent_ClipsScrollingContentToTheContentArea()
    {
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Content = new Label { Text = "status", Width = 100 },
        };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        marquee.PaintContentForTest(ctx, content);

        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
    }

    [Fact]
    public void Content_ReplacingInstance_DisposesTheOldOne()
    {
        var first = new DisposeSpy();
        var marquee = new Marquee { Content = first };

        marquee.Content = new DisposeSpy();

        Assert.True(first.Disposed, "assigning a new Content must dispose the replaced instance");
    }

    [Fact]
    public void Content_SameInstance_IsNotDisposed()
    {
        var content = new DisposeSpy();
        var marquee = new Marquee { Content = content };

        marquee.Content = content; // guarded setter — no-op on the same instance

        Assert.False(content.Disposed);
    }

    [Fact]
    public void Dispose_DisposesTheContent()
    {
        var content = new DisposeSpy();
        var marquee = new Marquee { Content = content };

        marquee.Dispose();

        Assert.True(content.Disposed);
    }

    [Fact]
    public void Content_IsNotHitTestable_SoTheClickReachesTheMarquee()
    {
        var content = new Label { Text = "x" };
        _ = new Marquee { Content = content };
        Assert.False(content.IsHitTestVisible);
    }

    [Fact]
    public void OnPaintContent_ContentNull_StillRendersText()
    {
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Text = "status ticker",
        };
        var ctx = new RecordingDrawingContext();

        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.Contains(ctx.Texts, t => t.Text == "status ticker");
    }

    [Fact]
    public void OnPaintContent_ContentWinsOverText()
    {
        var content = new SpyContent();
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Text = "SHOULD-NOT-RENDER",
            Content = content,
        };
        var ctx = new RecordingDrawingContext();

        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.True(content.RenderCount >= 1, "Content must render");
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "SHOULD-NOT-RENDER");
    }
}
