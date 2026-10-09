namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Auto-dismiss survival for the Sonner deck (<see cref="ToastStackBehavior.Stack"/>). The deck's hover
/// flag freezes every member's dwell clock through <c>Toast.OnFrameTick</c>'s <c>Stack?.TimersPaused</c>
/// gate AND unregisters each settled member from the <see cref="FrameScheduler"/>, so a hover flag that
/// latches ON leaves no tick anywhere that could recover: the toasts stay on screen forever.
///
/// Two pointer gestures reach that state without ever delivering a card leave — a member removed from
/// under the pointer, and an exit whose last hover target is embedded rich content — and each is paired
/// here with a control that is the same gesture plus exactly ONE extra <c>HandleMouseMove</c>. That one
/// move is the whole difference between the deck recovering and latching, which is why the pairing is
/// kept rather than collapsed into a single assertion.
///
/// Lives in its own file: <c>ToastStackTests</c> in NotificationTests.cs already declares an identical
/// <c>WireWindow</c>, and its <c>Settle</c> helper ticks every toast unconditionally regardless of
/// scheduler registration, so it cannot model the frame-interleaved pump these gestures need.
/// </summary>
[Collection("ThemeManager")]
public class ToastStackAutoCloseTests
{
    public ToastStackAutoCloseTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        return window;
    }

    private static InputRouter WireRouter(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private static void RunStacked(Window window, Action<Window> body)
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        try
        {
            body(window);
        }
        finally
        {
            foreach (var toast in window.Children.OfType<Toast>().ToArray())
                window.Remove(toast);
            Toast.StackBehavior = previous;
        }
    }

    private static void RunStacked(Action<Window> body) => RunStacked(WireWindow(), body);

    private static void Arrange(Window window)
    {
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            toast.ArrangeOverride(new Rectangle(0, 0, 800, 600));
    }

    /// <summary>The demo's "Fire 5 stacked toasts" payload, verbatim (oldest first = deepest).</summary>
    private static Toast[] ShowDemoFive(Window window)
    {
        var t = new Toast[5];
        t[0] = Toast.Show(
            window,
            "Deploy started",
            "Pipeline #4821 is now running.",
            SemanticVariant.Info,
            TimeSpan.FromSeconds(12)
        )!;
        t[1] = Toast.Show(window, "Cache warmed", SemanticVariant.Success, TimeSpan.FromSeconds(14))!;
        t[2] = Toast.Show(window, "3 jobs queued for tonight's window.", SemanticVariant.Default, TimeSpan.FromSeconds(16))!;
        t[3] = Toast.Show(
            window,
            "Disk space low",
            "The build agent is below 10% free space.",
            SemanticVariant.Warning,
            TimeSpan.FromSeconds(18)
        )!;
        t[4] = Toast.Show(window, "All checks passed.", SemanticVariant.Success, TimeSpan.FromSeconds(20))!;
        return t;
    }

    /// <summary>
    /// Faithful model of <c>FrameScheduler.Tick</c>'s continuous loop: only controls ACTUALLY registered
    /// receive a tick, at a fixed simulated delta, interleaved per frame. Calls
    /// <see cref="IFrameTickable.OnFrameTick"/> directly and never routes through
    /// <c>ToastStack.EnsureTick</c>, whose no-scheduler branch settles the deck synchronously and would
    /// turn these tests falsely green.
    /// </summary>
    private static void Pump(Window window, ToastStack? stack, float totalMs, float stepMs = 16f)
    {
        var fs = window.FrameScheduler!;
        int steps = (int)MathF.Ceiling(totalMs / stepMs);
        for (int i = 0; i < steps; i++)
        {
            foreach (var toast in window.Children.OfType<Toast>().ToArray())
                if (fs.IsRegisteredContinuousForTest(toast))
                    ((IFrameTickable)toast).OnFrameTick(stepMs);
            if (stack is not null && fs.IsRegisteredContinuousForTest(stack))
                ((IFrameTickable)stack).OnFrameTick(stepMs);
        }
    }

    private static (int X, int Y) CloseCenter(Toast t)
    {
        var r = t.Card.CloseRectForTest();
        return (t.Card.X + r.X + r.Width / 2, t.Card.Y + r.Y + r.Height / 2);
    }

    private static (int X, int Y) BodyCenter(Toast t) => (t.Card.X + 40, t.Card.Y + t.Card.Height / 2);

    // ── The traps: why a scheduler-less headless deck cannot show a dwell defect at all ──

    /// <summary>Without a FrameScheduler, <c>EnsureTick</c> falls through to the synchronous settle, which
    /// clears the grace AND the hover flag with zero frame ticks driven — so a repro routed through it
    /// reports a healthy deck no matter what the deck actually does.</summary>
    [Fact]
    public void Without_a_scheduler_the_deck_self_recovers_with_zero_ticks()
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        var window = new Window { Width = 800, Height = 600 }; // deliberately NO FrameScheduler
        try
        {
            _ = Toast.Show(window, "one", duration: TimeSpan.Zero)!;
            var t2 = Toast.Show(window, "two", duration: TimeSpan.Zero)!;
            Assert.Null(window.FrameScheduler);

            t2.Card.OnMouseEnter();
            Assert.True(t2.Stack!.HoveredForTest);
            Assert.True(t2.Stack!.TimersPaused);

            t2.Card.OnMouseLeave();
            Assert.False(t2.Stack!.HoveredForTest);
            Assert.False(t2.Stack!.TimersPaused);
        }
        finally
        {
            foreach (var toast in window.Children.OfType<Toast>().ToArray())
                window.Remove(toast);
            Toast.StackBehavior = previous;
        }
    }

    /// <summary>Without a FrameScheduler, <c>Toast.StartAnim</c>'s snap branch dismisses any
    /// positive-duration toast at <c>Show</c> time, so such a window ends with everything closed for
    /// entirely the wrong reason. Side observation: the snap path runs before the handle propagates
    /// <c>OwnerWindow</c>, so the toast leaves the active registry but stays parented in the tree.</summary>
    [Fact]
    public void Without_a_scheduler_a_dwelling_toast_is_dismissed_at_show_time()
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        var window = new Window { Width = 800, Height = 600 };
        try
        {
            int before = Toast.ActiveCountForTest;
            var t = Toast.Show(window, "vanishes instantly", duration: TimeSpan.FromSeconds(20))!;
            Assert.Equal(before, Toast.ActiveCountForTest);
            Assert.False(t.LeavingForTest); // dismissed directly, never through the leave tween
            Assert.Null(t.OwnerWindow);
        }
        finally
        {
            foreach (var toast in window.Children.OfType<Toast>().ToArray())
                window.Remove(toast);
            Toast.StackBehavior = previous;
        }
    }

    // ── The undisturbed baseline ──

    [Fact]
    public void Plain_no_hover_dwell_closes_every_stacked_toast() =>
        RunStacked(window =>
        {
            int before = Toast.ActiveCountForTest;
            var t = ShowDemoFive(window);
            var stack = t[0].Stack!;
            Arrange(window);
            Assert.False(stack.TimersPaused);

            Pump(window, stack, 30_000f); // 30 simulated seconds; the longest dwell is 20s

            Assert.Equal(before, Toast.ActiveCountForTest);
            Assert.Empty(window.Children.OfType<Toast>());
        });

    // ── Removing the hovered member: no leave event exists to collapse the deck ──

    /// <summary>
    /// Closing the card under the pointer disposes it, and <c>InputRouter</c> has no removal
    /// notification, so <c>Window.HoveredControl</c> keeps pointing at the dead card and the stale leave
    /// it eventually fires reaches a null <c>Toast.Stack</c>. The oldest member is chosen deliberately:
    /// <c>Retarget</c> accumulates expanded offsets from the corner outward, so it sits at the top of the
    /// run and removing it reflows nothing — the pointer is left over a hole and can exit without ever
    /// entering another member card.
    /// </summary>
    [Fact]
    public void Closing_the_hovered_card_then_exiting_still_closes_the_survivors() =>
        RunStacked(window =>
        {
            var router = WireRouter(window);
            int before = Toast.ActiveCountForTest;
            var t = ShowDemoFive(window);
            var stack = t[0].Stack!;
            Arrange(window);
            Assert.NotNull(window.FrameScheduler); // the synchronous self-recovery branch is unreachable
            Pump(window, stack, 500f);

            // Collapsed: only the front (newest) card is hittable. Enter it.
            var (fx, fy) = BodyCenter(t[4]);
            router.HandleMouseMove(fx, fy);
            Assert.Same(t[4].Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            Pump(window, stack, 400f);

            // Walk up the expanded run to the oldest card.
            for (int i = 3; i >= 0; i--)
            {
                var (bx, by) = BodyCenter(t[i]);
                router.HandleMouseMove(bx, by);
            }
            Assert.Same(t[0].Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            for (int i = 0; i < 4; i++)
                Assert.True(t[i].StackOffsetForTest > t[i + 1].StackOffsetForTest);

            // Click its close X.
            var (cx, cy) = CloseCenter(t[0]);
            router.HandleMouseMove(cx, cy);
            router.HandleMouseDown(MouseButton.Left, cx, cy);
            router.HandleMouseUp(MouseButton.Left, cx, cy);

            // The leave tween completes while the pointer sits still, so no OnMouseLeave ever fires.
            Pump(window, stack, 2_000f);
            Assert.Equal(before + 4, Toast.ActiveCountForTest);
            Assert.Null(t[0].Stack);

            // Pointer moves straight up and out of the deck, crossing no other member card.
            router.HandleMouseMove(cx, 20);

            // A full simulated minute: every survivor's dwell (14s..20s) has long expired.
            Pump(window, stack, 60_000f);
            Assert.Equal(before, Toast.ActiveCountForTest);
        });

    /// <summary>Control for <see cref="Closing_the_hovered_card_then_exiting_still_closes_the_survivors"/>:
    /// the same gesture with ONE inserted <c>HandleMouseMove</c> across a surviving card on the way out.
    /// Same assertions, same exit coordinates, same single 60-second pump — and it passed even before the
    /// deck learned to re-check containment on removal.</summary>
    [Fact]
    public void One_extra_move_across_a_surviving_card_closes_everything() =>
        RunStacked(window =>
        {
            var router = WireRouter(window);
            int before = Toast.ActiveCountForTest;
            var t = ShowDemoFive(window);
            var stack = t[0].Stack!;
            Arrange(window);
            Assert.NotNull(window.FrameScheduler);
            Pump(window, stack, 500f);

            var (fx, fy) = BodyCenter(t[4]);
            router.HandleMouseMove(fx, fy);
            Assert.Same(t[4].Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            Pump(window, stack, 400f);

            for (int i = 3; i >= 0; i--)
            {
                var (bx, by) = BodyCenter(t[i]);
                router.HandleMouseMove(bx, by);
            }
            Assert.Same(t[0].Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            for (int i = 0; i < 4; i++)
                Assert.True(t[i].StackOffsetForTest > t[i + 1].StackOffsetForTest);

            var (cx, cy) = CloseCenter(t[0]);
            router.HandleMouseMove(cx, cy);
            router.HandleMouseDown(MouseButton.Left, cx, cy);
            router.HandleMouseUp(MouseButton.Left, cx, cy);

            Pump(window, stack, 2_000f);
            Assert.Equal(before + 4, Toast.ActiveCountForTest);
            Assert.Null(t[0].Stack);

            // ── The only difference from the test above: one extra move across a live member card. ──
            var (sx, sy) = BodyCenter(t[1]);
            router.HandleMouseMove(sx, sy);
            // ─────────────────────────────────────────────────────────────────────────────────────────

            router.HandleMouseMove(cx, 20);

            Pump(window, stack, 60_000f);
            Assert.Equal(before, Toast.ActiveCountForTest);
        });

    // ── Exiting via embedded rich content: the grace lapses while containment is still true ──

    /// <summary>
    /// Enter/leave reach only the deepest hit control, so sliding from a card onto its own embedded
    /// content fires the card's leave (arming the grace) while the pointer is genuinely still inside the
    /// deck. Staying hovered there is correct; what must not happen is the grace being spent — a lapsed
    /// grace lets <c>StopTick</c> unregister the deck the same frame, and only a fresh card leave could
    /// re-arm it, so an exit that re-crosses no card is never observed at all.
    /// </summary>
    [Fact]
    public void Exiting_through_an_embedded_rich_content_child_still_closes_the_deck() =>
        RunStacked(window =>
        {
            var router = WireRouter(window);
            int before = Toast.ActiveCountForTest;
            _ = Toast.Show(window, "older plain toast", duration: TimeSpan.FromSeconds(6))!;
            var undo = new Button { Text = "Undo" };
            var rich = Toast.Show(window, undo, duration: TimeSpan.FromSeconds(6))!;
            var stack = rich.Stack!;
            Arrange(window);
            Assert.NotNull(window.FrameScheduler);
            Pump(window, stack, 500f);

            // Enter the front (rich) card's own surface, away from the embedded button.
            router.HandleMouseMove(rich.Card.X + 4, rich.Card.Y + rich.Card.Height / 2);
            Assert.Same(rich.Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            Pump(window, stack, 400f);

            // Slide onto the embedded Undo button: the card gets a leave, the button bubbles nothing.
            int ux = rich.Card.X + undo.X + undo.Width / 2;
            int uy = rich.Card.Y + undo.Y + undo.Height / 2;
            router.HandleMouseMove(ux, uy);
            Assert.Same(undo, window.HoveredControl);

            // The grace expires while the pointer really is over the deck, so it must not collapse.
            Pump(window, stack, 600f);
            Assert.True(stack.HoveredForTest);

            // Leave the button through the bottom margin strip, re-entering no card.
            router.HandleMouseMove(ux, 596);

            // A full simulated minute: both 6s dwells have long expired.
            Pump(window, stack, 60_000f);
            Assert.Equal(before, Toast.ActiveCountForTest);
        });

    /// <summary>Control for <see cref="Exiting_through_an_embedded_rich_content_child_still_closes_the_deck"/>:
    /// the same gesture with ONE inserted <c>HandleMouseMove</c> back onto the card surface before leaving.
    /// Same assertions, same exit coordinates, same single 60-second pump — and it passed even before the
    /// grace learned to re-arm, because that one move delivers the card leave the deck was waiting on.</summary>
    [Fact]
    public void One_extra_move_back_onto_the_card_closes_everything() =>
        RunStacked(window =>
        {
            var router = WireRouter(window);
            int before = Toast.ActiveCountForTest;
            _ = Toast.Show(window, "older plain toast", duration: TimeSpan.FromSeconds(6))!;
            var undo = new Button { Text = "Undo" };
            var rich = Toast.Show(window, undo, duration: TimeSpan.FromSeconds(6))!;
            var stack = rich.Stack!;
            Arrange(window);
            Assert.NotNull(window.FrameScheduler);
            Pump(window, stack, 500f);

            router.HandleMouseMove(rich.Card.X + 4, rich.Card.Y + rich.Card.Height / 2);
            Assert.Same(rich.Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);
            Pump(window, stack, 400f);

            int ux = rich.Card.X + undo.X + undo.Width / 2;
            int uy = rich.Card.Y + undo.Y + undo.Height / 2;
            router.HandleMouseMove(ux, uy);
            Assert.Same(undo, window.HoveredControl);

            Pump(window, stack, 600f);
            Assert.True(stack.HoveredForTest);

            // ── The only difference from the test above: one extra move back onto the card surface. ──
            router.HandleMouseMove(rich.Card.X + 4, rich.Card.Y + rich.Card.Height / 2);
            // ─────────────────────────────────────────────────────────────────────────────────────────

            router.HandleMouseMove(ux, 596);

            Pump(window, stack, 60_000f);
            Assert.Equal(before, Toast.ActiveCountForTest);
        });

    /// <summary>
    /// Pins the ORDERING inside <c>ToastStack.Detach</c>: the containment re-check must run after
    /// <c>toast.Stack = null</c>. On a scheduler-less deck the re-check resolves synchronously, so a
    /// re-check armed before that assignment confirms containment against the very toast that is leaving,
    /// refuses to unhover, and leaves the deck latched. That misplacement compiles, runs, and breaks
    /// nothing else in the suite — this test is the only signal.
    /// Persistent toasts keep the scheduler-less snap path from dismissing them at show time.
    /// </summary>
    [Fact]
    public void Removing_the_hovered_member_unhovers_a_scheduler_less_deck()
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        var window = new Window { Width = 800, Height = 600 }; // no FrameScheduler: Detach settles inline
        window.SimulateHandleCreatedForTest();
        var router = WireRouter(window);
        try
        {
            var older = Toast.Show(window, "stays until closed", duration: TimeSpan.Zero)!;
            var front = Toast.Show(window, "closed from under the pointer", duration: TimeSpan.Zero)!;
            var stack = front.Stack!;
            Arrange(window);
            Assert.Null(window.FrameScheduler);

            var (fx, fy) = BodyCenter(front);
            router.HandleMouseMove(fx, fy);
            Assert.Same(front.Card, window.HoveredControl);
            Assert.True(stack.HoveredForTest);

            front.Dismiss(); // no scheduler → dismissed inline → Detach, with the pointer still on its card

            Assert.Same(front.Card, window.HoveredControl); // the router never learned the card is gone
            Assert.Null(front.Stack);
            Assert.Same(stack, older.Stack);
            Assert.False(stack.HoveredForTest);
            Assert.False(stack.TimersPaused);
        }
        finally
        {
            foreach (var toast in window.Children.OfType<Toast>().ToArray())
                window.Remove(toast);
            Toast.StackBehavior = previous;
        }
    }
}
