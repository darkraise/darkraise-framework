namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// design-system.md §11: continuous per-frame effects "must stop when idle." FrameScheduler had no
/// count-only seam to assert that in one place (Task 5.5), so a regression in any single control's
/// unregister path only ever surfaced as a battery-draining 8ms timer, never a failing assertion. This
/// locks the whole representative idle-state set at zero.
///
/// Deliberately EXCLUDED — sanctioned continuous loops that stay §11-compliant precisely because they
/// are NOT idle: Spinner (always-on busy indicator), indeterminate ProgressBar/CircularProgressBar,
/// pulsing Skeleton, a RUNNING CountdownTimer, a SCROLLING Marquee, and Spin-type Animate (the
/// reduced-motion-exempt busy cue). None of those belong in an idle-zero set by definition.
/// </summary>
[Collection("ThemeManager")]
public class IdleTickRegistrationTests
{
    public IdleTickRegistrationTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void RepresentativeIdleSet_HoldsZeroContinuousRegistrations()
    {
        var window = WireWindow();
        var scheduler = window.FrameScheduler!;
        var bounds = new Rectangle(0, 0, 100, 40);

        // Never-started CountdownTimer (M-2): IsRunning defaults false, so ArrangeOverride must not register.
        var neverStarted = new CountdownTimer { IsVisualNode = true, OwnerWindow = window };
        neverStarted.ArrangeOverride(bounds);

        // Paused CountdownTimer.
        var paused = new CountdownTimer { IsVisualNode = true, OwnerWindow = window };
        paused.ArrangeOverride(bounds);
        paused.Start();
        paused.Pause();

        // Elapsed CountdownTimer.
        var elapsed = new CountdownTimer
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Initial = TimeSpan.FromMilliseconds(50),
        };
        elapsed.ArrangeOverride(bounds);
        elapsed.Start();
        ((IFrameTickable)elapsed).OnFrameTick(200f);

        // Stopped Marquee (M-26): IsScrolling = false.
        var stoppedMarquee = new Marquee
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Text = "ticker",
        };
        stoppedMarquee.ArrangeOverride(bounds);
        stoppedMarquee.IsScrolling = false;

        // Hidden Marquee (M-26): Visible = false, driven past the next tick.
        var hiddenMarquee = new Marquee
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Text = "ticker",
        };
        hiddenMarquee.ArrangeOverride(bounds);
        hiddenMarquee.Visible = false;
        ((IFrameTickable)hiddenMarquee).OnFrameTick(16f);

        // Determinate ProgressBar — never registers in the first place.
        var progressBar = new ProgressBar
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Value = 40,
        };
        progressBar.ArrangeOverride(bounds);

        // Settled CircularProgressBar — determinate, value tween finished.
        var circular = new CircularProgressBar { IsVisualNode = true, OwnerWindow = window };
        circular.ArrangeOverride(bounds);
        circular.Value = 75;
        ((IFrameTickable)circular).OnFrameTick(100_000f);

        // Settled ToggleSwitch/CheckBox/RadioButton (Task 5.4): unregister once the state tween settles.
        var toggle = new ToggleSwitch { IsVisualNode = true, OwnerWindow = window };
        toggle.ArrangeOverride(bounds);
        toggle.IsOn = true;
        ((IFrameTickable)toggle).OnFrameTick(1000f);

        var checkBox = new CheckBox { IsVisualNode = true, OwnerWindow = window };
        checkBox.ArrangeOverride(bounds);
        checkBox.IsChecked = true;
        ((IFrameTickable)checkBox).OnFrameTick(1000f);

        var radioButton = new RadioButton { IsVisualNode = true, OwnerWindow = window };
        radioButton.ArrangeOverride(bounds);
        radioButton.IsSelected = true;
        ((IFrameTickable)radioButton).OnFrameTick(1000f);

        // Inactive Animate (IsActive = false) — never registers.
        var animate = new Animate
        {
            IsVisualNode = true,
            OwnerWindow = window,
            IsActive = false,
        };
        animate.ArrangeOverride(bounds);

        // Released NumberInputStepper (Phase 7.3, TI-4 decision 4): a chevron press registers for
        // auto-repeat, but mouse-up must unregister it — a stepper the user isn't actively holding
        // down holds no registration, same as every other control above.
        var releasedStepper = new NumberInputStepper
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Width = 28,
            Height = 24,
        };
        releasedStepper.ArrangeOverride(new Rectangle(0, 0, 28, 24));
        releasedStepper.OnMouseDown(MouseButton.Left, 5, 2);
        releasedStepper.OnMouseUp(MouseButton.Left, 5, 2);

        // Settled CascadeSelect drill motion (Phase 7.7): the drill-in overlay's one FrameScheduler
        // registration (D7) must unregister once the level slide finishes, not just when the popover
        // itself closes. (MarkOpenForTest never fires Popover.Opened, so the trigger's chevron tween
        // never registers on this HWND-free path — the registration under test is the overlay's.)
        var cascade = new CascadeSelect
        {
            IsVisualNode = true,
            OwnerWindow = window,
            Width = 200,
        };
        var region = new CascadeNode("Region");
        region.Children.Add(new CascadeNode("City"));
        cascade.Roots.Add(region);
        cascade.ArrangeOverride(new Rectangle(0, 0, 200, ThemeManager.Current.ControlHeight));
        cascade.MarkOpenForTest();
        var overlay = cascade.OverlayForTest!;
        overlay.IsVisualNode = true;
        overlay.OwnerWindow = window;
        overlay.ArrangeOverride(new Rectangle(0, 0, 200, 8 * ThemeManager.Current.Cell));
        overlay.DrillInto(region);
        overlay.TickForTest(1000f); // past the 150ms drill duration — settles

        // Fresh AngleSlider (Phase 7.10 D8) — default value 0°, never registers.
        var freshAngle = new AngleSlider { IsVisualNode = true, OwnerWindow = window };
        freshAngle.ArrangeOverride(new Rectangle(0, 0, 80, 80));

        // Settled AngleSlider — programmatic angle-change tween finished, hover blend at rest.
        var angle = new AngleSlider { IsVisualNode = true, OwnerWindow = window };
        angle.ArrangeOverride(new Rectangle(0, 0, 80, 80));
        angle.ValueDegrees = 200f;
        ((IFrameTickable)angle).OnFrameTick(100_000f);

        Assert.Equal(0, scheduler.ContinuousRegistrationCountForTest);
    }
}
