namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A toast's dwell frames advance only its clock, so they must not repaint the window; the clock itself, the
/// leave tween, the hovered-deck freeze and a mid-dwell <see cref="Toast.Duration"/> change must still work.
/// Time moves only through <see cref="FrameScheduler.Step"/>, so the scheduler's repaint decision is under test.
/// </summary>
[Collection("ThemeManager")]
public class ToastDwellRepaintTests
{
    private const float FrameMs = 16f;

    public ToastDwellRepaintTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        window.SimulateHandleCreatedForTest();
        return window;
    }

    private static void Step(Window window, float totalMs)
    {
        int steps = (int)MathF.Ceiling(totalMs / FrameMs);
        for (int i = 0; i < steps; i++)
            window.FrameScheduler!.Step(FrameMs);
    }

    /// <summary>One frame, returning only what that frame left pending.</summary>
    private static (Rectangle? Dirty, bool WholeWindow) StepFrame(Window window)
    {
        window.TakePendingInvalidation();
        window.FrameScheduler!.Step(FrameMs);
        return window.TakePendingInvalidation();
    }

    // Opacity ignores changes under 0.001, so it can rest just short of 1 once the enter tween is done.
    private static void Settle(Window window, params Toast[] toasts)
    {
        Step(window, Toast.OpenMsForTest + FrameMs);
        Assert.All(toasts, t => Assert.Equal(1f, t.Opacity, 0.002f));
    }

    private static void Cleanup(Window window)
    {
        foreach (var toast in window.Children.OfType<Toast>().ToArray())
            window.Remove(toast);
    }

    [Fact]
    public void DwellFramesDoNotRepaintTheWindow()
    {
        var window = WireWindow();
        try
        {
            var toast = Toast.Show(window, "Connected", duration: TimeSpan.FromSeconds(4))!;
            Settle(window, toast);

            for (int i = 0; i < (int)MathF.Ceiling(3_000f / FrameMs); i++)
                Assert.Equal((null, false), StepFrame(window));

            Assert.False(toast.LeavingForTest);
        }
        finally
        {
            Cleanup(window);
        }
    }

    [Fact]
    public void EnterTweenFramesStillRepaintTheWindow()
    {
        var window = WireWindow();
        try
        {
            var toast = Toast.Show(window, "Connected", duration: TimeSpan.FromSeconds(4))!;

            int frames = 0;
            for (; frames < 1_000 && toast.Opacity < 0.999f; frames++)
            {
                var pending = StepFrame(window);
                Assert.True(pending.Dirty is not null || pending.WholeWindow, $"enter frame {frames} did not repaint");
            }
            Assert.True(frames > 1);
        }
        finally
        {
            Cleanup(window);
        }
    }

    [Fact]
    public void TheToastStillLeavesOnceItsDurationElapses()
    {
        var window = WireWindow();
        try
        {
            var toast = Toast.Show(window, "Connected", duration: TimeSpan.FromSeconds(4))!;
            Settle(window, toast);

            for (int i = 0; i < 1_000 && !toast.LeavingForTest; i++)
                window.FrameScheduler!.Step(FrameMs);
            Assert.True(toast.LeavingForTest);

            (Rectangle? Dirty, bool WholeWindow) last = default;
            for (int i = 0; i < 1_000 && window.Children.Contains(toast); i++)
            {
                last = StepFrame(window);
                Assert.True(last.Dirty is not null || last.WholeWindow, $"leave frame {i} did not repaint");
            }
            Assert.DoesNotContain(toast, window.Children);
            Assert.True(last.WholeWindow);
        }
        finally
        {
            Cleanup(window);
        }
    }

    [Fact]
    public void AHoveredDeckFreezesTheDwellAndResumesAfter()
    {
        var previous = Toast.StackBehavior;
        Toast.StackBehavior = ToastStackBehavior.Stack;
        var window = WireWindow();
        try
        {
            var router = new InputRouter(window);
            window.SetInputRouterForTest(router);
            var older = Toast.Show(window, "Older", duration: TimeSpan.FromSeconds(4))!;
            var front = Toast.Show(window, "Front", duration: TimeSpan.FromSeconds(4))!;
            foreach (var toast in new[] { older, front })
                toast.ArrangeOverride(new Rectangle(0, 0, 800, 600));
            Settle(window, older, front);
            Step(window, 1_000f);

            router.HandleMouseMove(front.Card.X + 40, front.Card.Y + front.Card.Height / 2);
            Assert.True(front.Stack!.TimersPaused);
            Step(window, 10_000f);
            Assert.False(older.LeavingForTest);
            Assert.False(front.LeavingForTest);

            router.HandleMouseMove(front.Card.X + 40, 20);
            Step(window, 2_900f);
            Assert.False(older.LeavingForTest);
            Assert.False(front.LeavingForTest);

            Step(window, 700f);
            Assert.True(older.LeavingForTest);
            Assert.True(front.LeavingForTest);
        }
        finally
        {
            Cleanup(window);
            Toast.StackBehavior = previous;
        }
    }

    [Fact]
    public void ChangingDurationMidDwellTakesEffect()
    {
        var window = WireWindow();
        try
        {
            var toast = Toast.Show(window, "Connected", duration: TimeSpan.FromSeconds(4))!;
            Settle(window, toast);
            Step(window, 1_000f);

            toast.Duration = TimeSpan.FromMilliseconds(1500);
            Step(window, 600f);

            Assert.True(toast.LeavingForTest);
        }
        finally
        {
            Cleanup(window);
        }
    }
}
