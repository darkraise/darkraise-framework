using System.Collections.Concurrent;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class LiveMatchTests
{
    static readonly TimeSpan Five = TimeSpan.FromSeconds(5);
    static readonly AutoRect First = AutoRect.FromXYWH(0, 0, 4, 4);
    static readonly AutoRect Second = AutoRect.FromXYWH(1, 1, 4, 4);
    static readonly AutoRect Third = AutoRect.FromXYWH(2, 2, 4, 4);

    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void TheLine_CountsTheMatches_AndGivesTheBestScore()
    {
        var rect = AutoRect.FromXYWH(0, 0, 2, 2);
        Assert.Equal("no match", LiveMatch.Line([]));
        Assert.Equal("1 match, best 1.00", LiveMatch.Line([new ImageMatch(rect, 1)]));
        Assert.Equal(
            "3 matches, best 0.99",
            LiveMatch.Line([new ImageMatch(rect, 0.99), new ImageMatch(rect, 0.97), new ImageMatch(rect, 0.96)])
        );
    }

    [Fact]
    public void Run_MatchesTheSelectionAgainstTheWholeSnapshot()
    {
        var snapshot = TestImages.Noise(200, 100, 3);
        TestImages.Plant(snapshot, snapshot.SubImage(10, 10, 20, 20), 150, 50);
        Assert.Equal("2 matches, best 1.00", LiveMatch.Run(snapshot, AutoRect.FromXYWH(10, 10, 20, 20), 0.95, Token));
        Assert.Equal("1 match, best 1.00", LiveMatch.Run(snapshot, AutoRect.FromXYWH(60, 60, 20, 20), 0.95, Token));
    }

    [Fact]
    public void ASelectionSmallerThanTwoByTwo_IsNotMatched()
    {
        Assert.False(LiveMatch.Matchable(AutoRect.FromXYWH(0, 0, 1, 5)));
        Assert.False(LiveMatch.Matchable(AutoRect.FromXYWH(0, 0, 5, 1)));
        Assert.True(LiveMatch.Matchable(AutoRect.FromXYWH(0, 0, 2, 2)));
        Assert.Equal(TimeSpan.FromMilliseconds(150), LiveMatch.Delay);
    }

    [Fact]
    public async Task ANewerSelection_CancelsTheRunInFlight_AndOnlyItsLineIsReported()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource<(AutoRect, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reports = new ConcurrentQueue<AutoRect>();
        using var runner = new LiveMatchRunner(
            (selection, token) =>
            {
                if (selection == First)
                {
                    started.TrySetResult();
                    token.WaitHandle.WaitOne(Five);
                    if (token.IsCancellationRequested)
                        cancelled.TrySetResult();
                    token.ThrowIfCancellationRequested();
                }
                return $"line {selection.Left}";
            },
            (selection, line) =>
            {
                reports.Enqueue(selection);
                reported.TrySetResult((selection, line));
            },
            TimeSpan.Zero
        );
        runner.Request(First);
        await started.Task.WaitAsync(Five, Token);
        runner.Request(Second);
        await cancelled.Task.WaitAsync(Five, Token);
        Assert.Equal((Second, "line 1"), await reported.Task.WaitAsync(Five, Token));
        await Task.Delay(100, Token);
        Assert.Equal([Second], reports);
    }

    [Fact]
    public async Task SelectionsWithinTheDelay_RunOnce_ForTheLastOne()
    {
        var runs = new ConcurrentQueue<AutoRect>();
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var runner = new LiveMatchRunner(
            (selection, _) =>
            {
                runs.Enqueue(selection);
                return "x";
            },
            (_, _) => reported.TrySetResult(),
            TimeSpan.FromMilliseconds(200)
        );
        runner.Request(First);
        runner.Request(Second);
        runner.Request(Third);
        await reported.Task.WaitAsync(Five, Token);
        await Task.Delay(300, Token);
        Assert.Equal([Third], runs);
    }

    [Fact]
    public async Task Cancel_DropsThePendingRun()
    {
        var runs = new ConcurrentQueue<AutoRect>();
        using var runner = new LiveMatchRunner(
            (selection, _) =>
            {
                runs.Enqueue(selection);
                return "x";
            },
            (_, _) => { },
            TimeSpan.FromMilliseconds(100)
        );
        runner.Request(First);
        runner.Cancel();
        await Task.Delay(300, Token);
        Assert.Empty(runs);
    }
}
