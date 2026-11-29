namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Acceptance tests for the many-cards render cost design (A1, A2, A3, A6, A7), written from the spec's acceptance text.
[Collection("ThemeManager")]
public sealed class ManyCardsRenderCostAcceptanceTests : IDisposable
{
    public ManyCardsRenderCostAcceptanceTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    public void Dispose() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        return window;
    }

    private static void WithBehavior(ToastStackBehavior behavior, Action<Window> body)
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = behavior;
        var window = WireWindow();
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

    // One step that is far longer than the enter tween: the toast reaches its settled, fully shown state.
    private const float SettleMs = 1000f;

    // ---------------------------------------------------------------- A1

    [Fact]
    public void a1_dwell_steps_do_not_invalidate_and_toast_still_leaves_after_its_duration() =>
        WithBehavior(
            ToastStackBehavior.Expand,
            window =>
            {
                var scheduler = window.FrameScheduler!;
                var toast = Toast.Show(window, "dwelling", duration: TimeSpan.FromSeconds(4))!;

                scheduler.Step(SettleMs);
                int settled = window.InvalidateVisualCountForTest;

                // 1000 settle + 4 * 500 = 3000 ms at most of the 4000 ms dwell.
                for (int i = 0; i < 4; i++)
                {
                    scheduler.Step(500f);
                    Assert.Equal(settled, window.InvalidateVisualCountForTest);
                    Assert.False(toast.LeavingForTest);
                }

                // 3000 + 5 * 500 = 5500 ms of stepping: the 4000 ms duration has elapsed under any reading.
                for (int i = 0; i < 5; i++)
                    scheduler.Step(500f);

                Assert.True(toast.LeavingForTest);
            }
        );

    // ---------------------------------------------------------------- A2

    [Fact]
    public void a2_hovered_deck_holds_the_toast_and_it_leaves_after_the_remaining_dwell() =>
        WithBehavior(
            ToastStackBehavior.Stack,
            window =>
            {
                var scheduler = window.FrameScheduler!;
                var toast = Toast.Show(window, "hover me", duration: TimeSpan.FromSeconds(4))!;
                scheduler.Step(SettleMs);
                scheduler.Step(500f);
                scheduler.Step(500f);
                Assert.False(toast.LeavingForTest);

                toast.Card.OnMouseEnter();
                Assert.True(toast.Stack!.HoveredForTest);

                // Ten seconds of stepping and 2 s beyond a whole 4 s duration: still held while hovered.
                for (int i = 0; i < 20; i++)
                {
                    scheduler.Step(500f);
                    Assert.False(toast.LeavingForTest);
                }

                toast.Card.OnMouseLeave();
                scheduler.Step(100f);
                Assert.False(toast.LeavingForTest);

                // The settle step ends the enter tween inside its own tick, so all 1000 ms of it count as dwell:
                // 2000 ms had elapsed and 2000 ms remained when the hover began. The clock resumes only once the
                // deck's 300 ms leave grace lapses; toast and deck tick in either order within a frame, so the
                // resuming frame may add a whole 500 ms. 100 + 3 * 500 ms gives at most 1500 ms of resumed dwell.
                for (int i = 0; i < 3; i++)
                    scheduler.Step(500f);
                Assert.False(toast.LeavingForTest);

                // 100 + 8 * 500 ms covers the grace plus the remaining 2000 ms under either tick order.
                for (int i = 0; i < 5; i++)
                    scheduler.Step(500f);

                Assert.True(toast.LeavingForTest);
            }
        );

    [Fact]
    public void a2_changing_duration_mid_dwell_takes_effect_when_shortened() =>
        WithBehavior(
            ToastStackBehavior.Expand,
            window =>
            {
                var scheduler = window.FrameScheduler!;
                var toast = Toast.Show(window, "long", duration: TimeSpan.FromSeconds(10))!;
                scheduler.Step(SettleMs);
                for (int i = 0; i < 4; i++)
                    scheduler.Step(500f);
                Assert.False(toast.LeavingForTest);

                // At least 2000 ms of dwell has elapsed, well past the new 1 s duration.
                toast.Duration = TimeSpan.FromSeconds(1);
                scheduler.Step(100f);
                scheduler.Step(100f);

                Assert.True(toast.LeavingForTest);
            }
        );

    [Fact]
    public void a2_changing_duration_mid_dwell_takes_effect_when_extended() =>
        WithBehavior(
            ToastStackBehavior.Expand,
            window =>
            {
                var scheduler = window.FrameScheduler!;
                var toast = Toast.Show(window, "short", duration: TimeSpan.FromSeconds(3))!;
                scheduler.Step(SettleMs);
                scheduler.Step(500f);
                scheduler.Step(500f);
                Assert.False(toast.LeavingForTest);

                toast.Duration = TimeSpan.FromSeconds(10);

                // Dwell is at most 1000 + 1000 + 14 * 500 = 9000 ms, short of 10 s, yet past the old 3 s.
                for (int i = 0; i < 14; i++)
                {
                    scheduler.Step(500f);
                    Assert.False(toast.LeavingForTest);
                }

                // Dwell is at least 11000 ms by the end: the new 10 s duration has elapsed.
                for (int i = 0; i < 6; i++)
                    scheduler.Step(500f);

                Assert.True(toast.LeavingForTest);
            }
        );

    // ---------------------------------------------------------------- A3

    private sealed class PlainProbe : Control, IFrameTickable
    {
        public int Ticks;

        void IFrameTickable.OnFrameTick(float deltaMs) => Ticks++;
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

    public static TheoryData<string, int, int, bool, bool, int> StepCases() =>
        new()
        {
            { "one quiet tick, no change", 1, 0, false, false, 0 },
            { "three quiet ticks, no change", 3, 0, false, false, 0 },
            { "quiet tick that changed visuals", 0, 1, false, false, 1 },
            { "quiet no-change plus a quiet change", 1, 1, false, false, 1 },
            { "quiet no-change plus a plain tickable", 1, 0, true, false, 1 },
            { "quiet no-change plus a transition tick", 1, 0, false, true, 1 },
            { "plain tickable alone", 0, 0, true, false, 1 },
            { "transition alone", 0, 0, false, true, 1 },
        };

    [Theory]
    [MemberData(nameof(StepCases))]
    public void a3_step_invalidates_the_window_only_when_a_tick_changed_visuals(
        string name,
        int quietNoChange,
        int quietChanged,
        bool plain,
        bool transition,
        int expectedInvalidations
    )
    {
        _ = name;
        var window = new Window { Width = 100, Height = 100 };
        var scheduler = new FrameScheduler(window);
        window.SetFrameSchedulerForTest(scheduler);

        var probes = new List<QuietProbe>();
        for (int i = 0; i < quietNoChange; i++)
            probes.Add(new QuietProbe(false) { OwnerWindow = window });
        for (int i = 0; i < quietChanged; i++)
            probes.Add(new QuietProbe(true) { OwnerWindow = window });
        foreach (var probe in probes)
            scheduler.RegisterContinuous(probe);

        var plainProbe = new PlainProbe { OwnerWindow = window };
        if (plain)
            scheduler.RegisterContinuous(plainProbe);

        if (transition)
        {
            var box = new TransitionProbe { OwnerWindow = window };
            box.Press();
            Assert.True(box.BoxTransition is { IsAnimating: true });
        }

        int before = window.InvalidateVisualCountForTest;
        scheduler.Step(8f);

        Assert.Equal(expectedInvalidations, window.InvalidateVisualCountForTest - before);
        Assert.All(probes, p => Assert.Equal(1, p.Ticks));
        Assert.Equal(plain ? 1 : 0, plainProbe.Ticks);
    }

    // ---------------------------------------------------------------- A6 / A7

    private static readonly Size Offer = new(400, 100);

    // A non-visual host with no handle: a child's host-layout request stops at it and calls its PerformLayout.
    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    private static (CountingHost Host, Label Label) Measured(Label label)
    {
        var host = new CountingHost();
        host.Add(label);
        label.Measure(Offer);
        return (host, label);
    }

    [Fact]
    public void a6_same_natural_size_text_requests_no_host_layout_and_a_different_size_still_does()
    {
        var (host, label) = Measured(new Label { Text = "00", Mono = true });

        int before = host.Layouts;
        label.Text = "11";
        Assert.Equal(before, host.Layouts);

        label.Text = "ab";
        Assert.Equal(before, host.Layouts);

        label.Text = "abc";
        Assert.Equal(before + 1, host.Layouts);

        label.Measure(Offer);
        label.Text = "a";
        Assert.Equal(before + 2, host.Layouts);
    }

    [Fact]
    public void a7_wrapping_label_still_requests_host_layout()
    {
        var (host, label) = Measured(
            new Label
            {
                Text = "aa",
                Mono = true,
                Wrap = true,
            }
        );

        int before = host.Layouts;
        label.Text = "bb";

        Assert.Equal(before + 1, host.Layouts);
    }

    [Fact]
    public void a7_wrapping_label_with_only_a_pinned_width_still_requests_host_layout()
    {
        var (host, label) = Measured(
            new Label
            {
                Text = "aa",
                Mono = true,
                Wrap = true,
                Width = 200,
            }
        );

        int before = host.Layouts;
        label.Text = "bb";

        Assert.Equal(before + 1, host.Layouts);
    }

    [Fact]
    public void a7_pinned_width_label_keeps_its_existing_path_and_requests_no_host_layout()
    {
        var (host, label) = Measured(
            new Label
            {
                Text = "00",
                Mono = true,
                Width = 120,
            }
        );

        int before = host.Layouts;
        label.Text = "000";
        label.Text = "11";

        Assert.Equal(before, host.Layouts);
    }

    [Fact]
    public void a7_wrapping_label_with_pinned_width_and_height_keeps_its_existing_path_and_requests_no_host_layout()
    {
        var (host, label) = Measured(
            new Label
            {
                Text = "aa bb cc dd",
                Wrap = true,
                Width = 40,
                Height = 60,
            }
        );

        int before = host.Layouts;
        label.Text = "a much longer string that wraps onto further lines";

        Assert.Equal(before, host.Layouts);
    }

    [Fact]
    public void a7_empty_text_versus_non_empty_text_still_requests_host_layout()
    {
        var (host, label) = Measured(new Label { Text = "", Mono = true });

        int before = host.Layouts;
        label.Text = "x";
        Assert.Equal(before + 1, host.Layouts);

        label.Measure(Offer);
        label.Text = "";
        Assert.Equal(before + 2, host.Layouts);
    }

    [Fact]
    public void a7_font_size_change_that_alters_the_natural_size_still_requests_host_layout()
    {
        var medium = new Label { Text = "Size", FontSizeKind = FontSize.Md };
        var large = new Label { Text = "Size", FontSizeKind = FontSize.Lg };
        Assert.NotEqual(medium.Measure(Offer), large.Measure(Offer));

        var (host, label) = Measured(new Label { Text = "Size", FontSizeKind = FontSize.Md });
        int before = host.Layouts;
        label.FontSizeKind = FontSize.Lg;

        Assert.Equal(before + 1, host.Layouts);
    }

    [Fact]
    public void a7_font_weight_change_that_alters_the_natural_size_still_requests_host_layout()
    {
        var regular = new Label { Text = "Weight Weight Weight", FontWeight = 400 };
        var bold = new Label { Text = "Weight Weight Weight", FontWeight = 700 };
        Assert.NotEqual(regular.Measure(Offer), bold.Measure(Offer));

        var (host, label) = Measured(new Label { Text = "Weight Weight Weight", FontWeight = 400 });
        int before = host.Layouts;
        label.FontWeight = 700;

        Assert.Equal(before + 1, host.Layouts);
    }
}
