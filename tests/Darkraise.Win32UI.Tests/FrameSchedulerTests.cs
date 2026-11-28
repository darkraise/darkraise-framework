namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="FrameScheduler"/> continuous-tick contract. <see cref="FrameScheduler.Tick"/> drops any
/// registered continuous control whose <c>OwnerWindow</c> is null (treating it as orphaned by a
/// remove/dispose) before ticking it. Non-tree tickables — such as <see cref="Tooltip"/>'s hover-delay
/// shim — must therefore set <c>OwnerWindow</c> before registering, or they never receive a tick.
/// </summary>
[Collection("ThemeManager")]
public class FrameSchedulerTests
{
    public FrameSchedulerTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class TickProbe : Control, IFrameTickable
    {
        public int Ticks;

        void IFrameTickable.OnFrameTick(float deltaMs) => Ticks++;
    }

    [Fact]
    public void A7_the_timer_asks_for_the_frame_interval_and_no_timer_period_import_exists()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);

        scheduler.RegisterContinuous(new TickProbe { OwnerWindow = window });

        Assert.Equal([new FrameScheduler.TimerEventForTest(true, FrameScheduler.FrameIntervalMs)], scheduler.TimerEventsForTest);
        Assert.Equal(15, FrameScheduler.FrameIntervalMs);
        var periodImports = typeof(Control)
            .Assembly.GetTypes()
            .SelectMany(t =>
                t.GetMethods(
                    System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Static
                        | System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.DeclaredOnly
                )
            )
            .Where(m => m.Name is "timeBeginPeriod" or "timeEndPeriod");
        Assert.Empty(periodImports);
    }

    [Fact]
    public void A11_the_timer_stops_once_the_last_registration_is_gone()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var first = new TickProbe { OwnerWindow = window };
        var second = new TickProbe { OwnerWindow = window };

        scheduler.RegisterContinuous(first);
        bool runningAfterFirstRegistration = scheduler.IsTimerRunningForTest;
        scheduler.Register(second);
        scheduler.UnregisterContinuous(first);
        bool runningAfterFirstUnregistration = scheduler.IsTimerRunningForTest;
        scheduler.Unregister(second);

        Assert.True(runningAfterFirstRegistration);
        Assert.True(runningAfterFirstUnregistration);
        Assert.Equal(new FrameScheduler.TimerEventForTest(false, 0), scheduler.TimerEventsForTest[^1]);
        Assert.Single(scheduler.TimerEventsForTest, e => e.Started);
        Assert.False(scheduler.IsTimerRunningForTest);
    }

    [Fact]
    public void Tick_TicksContinuousControlWithOwnerWindow()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var probe = new TickProbe { OwnerWindow = window };

        scheduler.RegisterContinuous(probe);
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
    }

    [Fact]
    public void Tick_DropsContinuousControlWithoutOwnerWindow_BeforeTicking()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var probe = new TickProbe(); // OwnerWindow is null — this is the state that silently broke tooltips

        scheduler.RegisterContinuous(probe);
        scheduler.Tick();

        Assert.Equal(0, probe.Ticks);
    }

    [Fact]
    public void Tick_RepaintsOnTheFrameWhoseTickReleasesTheLastRegistration()
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        var probe = new SettlingProbe(scheduler) { OwnerWindow = window };

        scheduler.RegisterContinuous(probe);
        scheduler.Tick();

        Assert.Equal(1, probe.Ticks);
        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
        Assert.Equal(1, window.InvalidateVisualCountForTest);
    }

    private sealed class SettlingProbe(FrameScheduler scheduler) : Control, IFrameTickable
    {
        public int Ticks;

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            Ticks++;
            scheduler.UnregisterContinuous(this);
        }
    }

    private sealed class QuietProbe(bool changedVisuals) : Control, IQuietFrameTickable
    {
        public int Ticks;

        public bool LastTickChangedVisuals => changedVisuals;

        void IFrameTickable.OnFrameTick(float deltaMs) => Ticks++;
    }

    private sealed class TransitionProbe : Control
    {
        private bool _pressed;

        public TransitionProbe() => UsesBoxModel = true;

        protected override BoxStyle ComputeBoxStyle() =>
            _pressed ? BoxStyle.Default with { Background = Color.FromArgb(255, 200, 0, 0) } : BoxStyle.Default;

        public void Press()
        {
            _ = CurrentBoxStyle;
            _pressed = true;
            InvalidateBoxStyle(animate: true);
        }
    }

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, true, false, 1)]
    [InlineData(false, false, true, 1)]
    public void Step_InvalidatesOnlyWhenATickChangedVisuals(
        bool quietChanged,
        bool withPlainTickable,
        bool withBoxTransition,
        int expectedInvalidations
    )
    {
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        window.SetFrameSchedulerForTest(scheduler);
        var quiet = new QuietProbe(quietChanged) { OwnerWindow = window };
        scheduler.RegisterContinuous(quiet);
        var plain = new TickProbe { OwnerWindow = window };
        if (withPlainTickable)
            scheduler.RegisterContinuous(plain);
        if (withBoxTransition)
        {
            var transition = new TransitionProbe { OwnerWindow = window };
            transition.Press();
            Assert.True(transition.BoxTransition is { IsAnimating: true });
        }

        int before = window.InvalidateVisualCountForTest;
        scheduler.Step(8f);

        Assert.Equal(expectedInvalidations, window.InvalidateVisualCountForTest - before);
        Assert.Equal(1, quiet.Ticks);
        Assert.Equal(withPlainTickable ? 1 : 0, plain.Ticks);
    }
}

/// <summary>
/// design-system.md §11 / feedback.md D2D notes for the Sonner toast deck: a SETTLED deck — collapsed
/// or expanded, hovered or not, with no dismiss pending — must hold ZERO continuous registrations.
/// Both the group object (collapse⇄expand tween, leave grace) and each member toast (enter/leave tween,
/// dwell clock) release their ticks the moment they have nothing left to animate or count.
///
/// The one documented exception is an UNRESOLVED leave: while the grace is armed and true pointer
/// containment keeps re-confirming it, the group object holds a tick, because the pointer's eventual
/// exit from embedded rich content produces no event the deck could otherwise wait for.
/// </summary>
[Collection("ThemeManager")]
public class ToastStackIdleTickTests
{
    public ToastStackIdleTickTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        return window;
    }

    private static void WithStackMode(Action body)
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        try
        {
            body();
        }
        finally
        {
            Toast.StackBehavior = previous;
        }
    }

    private static void Cleanup(Window window)
    {
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            window.Remove(toast);
    }

    [Fact]
    public void SettledDeck_HoldsZeroContinuousRegistrations_ThroughHoverAndCollapse() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            var scheduler = window.FrameScheduler!;
            try
            {
                var t1 = Toast.Show(window, "one", duration: TimeSpan.Zero)!;
                var t2 = Toast.Show(window, "two", duration: TimeSpan.Zero)!;
                var t3 = Toast.Show(window, "three", duration: TimeSpan.Zero)!;
                Assert.True(scheduler.ContinuousRegistrationCountForTest > 0); // enter tweens are live

                foreach (var toast in new[] { t1, t2, t3 })
                    ((IFrameTickable)toast).OnFrameTick(10_000f);
                ((IFrameTickable)t3.Stack!).OnFrameTick(10_000f);
                ((IFrameTickable)t3.Stack!).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest); // settled collapsed = idle

                t3.Card.OnMouseEnter(); // expand tween registers the group only
                ((IFrameTickable)t3.Stack!).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest); // settled expanded (hovered) = idle

                t3.Card.OnMouseLeave(); // leave grace + collapse tween
                ((IFrameTickable)t3.Stack!).OnFrameTick(400f);
                ((IFrameTickable)t3.Stack!).OnFrameTick(10_000f);
                ((IFrameTickable)t3.Stack!).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest); // settled collapsed again = idle
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void HoveredDeck_ReleasesTheDwellRegistration_AndResumeReclaimsIt() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            var scheduler = window.FrameScheduler!;
            try
            {
                var toast = Toast.Show(window, "closing soon", duration: TimeSpan.FromSeconds(5))!;
                ((IFrameTickable)toast).OnFrameTick(300f); // enter settles; the dwell clock keeps its tick
                Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest);

                toast.Card.OnMouseEnter();
                ((IFrameTickable)toast).OnFrameTick(16f); // frozen clock → the toast lets go of its tick
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest); // hovered + settled = idle

                toast.Card.OnMouseLeave();
                ((IFrameTickable)toast.Stack!).OnFrameTick(400f); // grace lapses → dwell re-registers
                Assert.True(scheduler.IsRegisteredContinuousForTest(toast));
            }
            finally
            {
                Cleanup(window);
            }
        });

    /// <summary>The exception named in the class summary, pinned both ways: an unresolved leave keeps
    /// exactly one registration (the group object polling for an exit nothing will announce), and the
    /// deck drops back to zero the moment the pointer really is outside.</summary>
    [Fact]
    public void UnresolvedLeave_KeepsOneGroupRegistration_AndReleasesItOnceThePointerIsOutside() =>
        WithStackMode(() =>
        {
            var window = WireWindow();
            var scheduler = window.FrameScheduler!;
            var router = new InputRouter(window);
            window.SetInputRouterForTest(router);
            try
            {
                _ = Toast.Show(window, "older plain toast", duration: TimeSpan.Zero)!;
                var undo = new Button { Text = "Undo" };
                var rich = Toast.Show(window, undo, duration: TimeSpan.Zero)!;
                var stack = rich.Stack!;
                foreach (var toast in window.Children.OfType<Toast>().ToArray())
                {
                    toast.ArrangeOverride(new Rectangle(0, 0, 800, 600));
                    ((IFrameTickable)toast).OnFrameTick(10_000f);
                }
                ((IFrameTickable)stack).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);

                router.HandleMouseMove(rich.Card.X + 4, rich.Card.Y + rich.Card.Height / 2);
                ((IFrameTickable)stack).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest); // settled expanded = idle

                // Onto the embedded button: the card leaves, the button bubbles nothing.
                int ux = rich.Card.X + undo.X + undo.Width / 2;
                int uy = rich.Card.Y + undo.Y + undo.Height / 2;
                router.HandleMouseMove(ux, uy);
                Assert.Same(undo, window.HoveredControl);

                ((IFrameTickable)stack).OnFrameTick(400f); // grace lapses, containment re-confirms it
                Assert.True(stack.HoveredForTest);
                Assert.True(scheduler.IsRegisteredContinuousForTest(stack));
                Assert.Equal(1, scheduler.ContinuousRegistrationCountForTest); // the group object alone

                router.HandleMouseMove(ux, 596); // out of the deck, entering no card
                ((IFrameTickable)stack).OnFrameTick(400f);
                Assert.False(stack.HoveredForTest);
                ((IFrameTickable)stack).OnFrameTick(10_000f);
                ((IFrameTickable)stack).OnFrameTick(10_000f);
                Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
            }
            finally
            {
                Cleanup(window);
            }
        });

    [Fact]
    public void ExpandMode_PersistentToast_ReleasesItsTickOnceTheEnterSettles()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        try
        {
            var toast = Toast.Show(window, "stays until closed", duration: TimeSpan.Zero)!;
            Assert.True(scheduler.IsRegisteredContinuousForTest(toast));

            ((IFrameTickable)toast).OnFrameTick(10_000f);
            // No dwell clock to run (persistent) → nothing left to animate → zero registrations.
            Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
        }
        finally
        {
            foreach (var t in window.Children.OfType<Toast>().ToArray())
                window.Remove(t);
        }
    }
}
