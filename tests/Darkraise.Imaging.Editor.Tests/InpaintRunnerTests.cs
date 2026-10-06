using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class InpaintRunnerTests
{
    private static (
        InpaintRunner Runner,
        OperationTracker Tracker,
        List<string> Reported,
        EditorDocument Workspace,
        FakeInpaintPort Port
    ) New()
    {
        // Serialized, as the UI thread serializes them in the app: with no UI context here, two
        // cancelled jobs end on two pool threads at once, and the tracker's collection is not
        // thread-safe.
        var ui = new Lock();
        var tracker = new OperationTracker(
            TimeProvider.System,
            post: a =>
            {
                lock (ui)
                    a();
            }
        );
        var reported = new List<string>();
        var port = new FakeInpaintPort();
        var surface = new FakeDocumentSurface { Inpaint = port };
        var workspace = new EditorDocument(surface, "a", post: a => a());
        return (
            new InpaintRunner(
                tracker,
                message =>
                {
                    lock (ui)
                        reported.Add(message);
                }
            ),
            tracker,
            reported,
            workspace,
            port
        );
    }

    private static readonly ContentAwareFillRequest Req = new(new LayerId(1), false, 1f);

    private static SpotHealRequest Heal(double x) =>
        new(new LayerId(1), [new(x, 10)], 5, 1f, false);

    private static Task<CommandResult> Forever(CancellationToken ct) =>
        Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => CommandResult.Ok(), ct);

    [Fact]
    public async Task TheFillRunsAsALongOperationWithACancelSource()
    {
        var (runner, tracker, _, ws, port) = New();
        var gate = new TaskCompletionSource<CommandResult>();
        port.Behaviour = (_, _) => gate.Task;

        var run = runner.StartFillAsync(ws, Req);

        var op = Assert.Single(tracker.Running);
        Assert.True(op.CanCancel);
        Assert.True(runner.IsRunning(ws.Surface.Id));
        gate.SetResult(CommandResult.Ok());
        await Bounded(run);
        Assert.Empty(tracker.Running);
        Assert.False(runner.IsRunning(ws.Surface.Id));
    }

    [Fact]
    public async Task ARefusalIsReported()
    {
        var (runner, _, reported, ws, port) = New();
        port.Behaviour = (_, _) =>
            Task.FromResult(
                CommandResult.Fail(
                    new CommandFailure("NoSelection", "Select the area to fill first.")
                )
            );

        await Bounded(runner.StartFillAsync(ws, Req));

        Assert.Equal("Select the area to fill first.", Assert.Single(reported));
    }

    [Fact]
    public async Task ACancelIsReported()
    {
        var (runner, tracker, reported, ws, port) = New();
        port.Behaviour = (_, ct) => Forever(ct);

        var run = runner.StartFillAsync(ws, Req);
        tracker.Running[0].Cancel();
        await Bounded(run);

        Assert.Equal("Content-Aware Fill was cancelled.", Assert.Single(reported));
    }

    [Fact]
    public async Task CancelAndWaitReturnsOnlyOnceTheFillHasEnded()
    {
        var (runner, _, _, ws, port) = New();
        port.Behaviour = (_, ct) => Forever(ct);
        var run = runner.StartFillAsync(ws, Req);

        await runner.CancelAndWaitAsync(ws.Surface.Id);

        Assert.True(run.IsCompleted);
        Assert.False(runner.IsRunning(ws.Surface.Id));
    }

    [Fact]
    public async Task CancelAllWaitsForEveryFill()
    {
        var (runner, tracker, _, ws, port) = New();
        port.Behaviour = (_, ct) => Forever(ct);
        var otherPort = new FakeInpaintPort { Behaviour = (_, ct) => Forever(ct) };
        var other = new EditorDocument(
            new FakeDocumentSurface { Inpaint = otherPort },
            "b",
            post: a => a()
        );
        var first = runner.StartFillAsync(ws, Req);
        var second = runner.StartFillAsync(other, Req);

        await runner.CancelAllAndWaitAsync();

        Assert.True(first.IsCompleted && second.IsCompleted);
        Assert.Empty(tracker.Running);
    }

    [Fact]
    public async Task ASecondStartOnTheSameDocumentIsIgnoredWhileOneRuns()
    {
        var (runner, _, _, ws, port) = New();
        var gate = new TaskCompletionSource<CommandResult>();
        port.Behaviour = (_, _) => gate.Task;

        var first = runner.StartFillAsync(ws, Req);
        await Bounded(runner.StartFillAsync(ws, Req));

        Assert.Single(port.Requests);
        gate.SetResult(CommandResult.Ok());
        await Bounded(first);
    }

    [Fact]
    public async Task ChangedFiresWhenAFillStartsAndEnds()
    {
        var (runner, _, _, ws, _) = New();
        int changes = 0;
        runner.Changed += () => changes++;

        await Bounded(runner.StartFillAsync(ws, Req));

        Assert.Equal(2, changes);
    }

    // The runner's own continuation resumes through the UI context. At quit that loop has stopped and
    // drops what is posted to it, so a close that waited for the runner's task would never return.
    [Fact]
    public async Task CancelAndWaitReturnsEvenWhenTheUiContextNoLongerRuns()
    {
        var (runner, _, _, ws, port) = New();
        port.Behaviour = (_, ct) => Forever(ct);
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new StoppedLoopContext());
        try
        {
            _ = runner.StartFillAsync(ws, Req);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await runner
            .CancelAndWaitAsync(ws.Surface.Id)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AnUnexpectedFailureIsReportedRatherThanLost()
    {
        var (runner, _, reported, ws, port) = New();
        port.Behaviour = (_, _) =>
            Task.FromException<CommandResult>(new InvalidOperationException("boom"));

        await Bounded(runner.StartFillAsync(ws, Req));

        Assert.Equal("boom", Assert.Single(reported));
    }

    [Fact]
    public async Task TheDocumentReadsAsRunningWhenTheStartIsAnnounced()
    {
        var (runner, _, _, ws, port) = New();
        var gate = new TaskCompletionSource<CommandResult>();
        port.Behaviour = (_, _) => gate.Task;
        bool? runningAtStart = null;
        runner.Changed += () => runningAtStart ??= runner.IsRunning(ws.Surface.Id);

        var run = runner.StartFillAsync(ws, Req);

        Assert.True(runningAtStart);
        gate.SetResult(CommandResult.Ok());
        await Bounded(run);
    }

    private sealed class StoppedLoopContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public async Task HealsRunOneAtATimeInTheOrderTheyWereAskedFor()
    {
        var (runner, _, _, ws, port) = New();
        var gates = new List<TaskCompletionSource<CommandResult>>();
        port.Behaviour = (_, _) =>
        {
            var gate = new TaskCompletionSource<CommandResult>();
            gates.Add(gate);
            return gate.Task;
        };

        var first = runner.HealAsync(ws, Heal(1));
        var second = runner.HealAsync(ws, Heal(2));
        var third = runner.HealAsync(ws, Heal(3));

        // Only the first has reached the port: each pins the picture current when it starts.
        Assert.Equal([1.0], port.HealRequests.Select(r => r.Path[0].X));
        gates[0].SetResult(CommandResult.Ok());
        Assert.True(await Bounded(first));
        await WaitUntil(() => port.HealRequests.Count == 2);
        gates[1].SetResult(CommandResult.Fail(new CommandFailure("DocumentChanged", "moved")));
        Assert.False(await Bounded(second));
        await WaitUntil(() => port.HealRequests.Count == 3);
        gates[2].SetResult(CommandResult.Ok());
        Assert.True(await Bounded(third));

        Assert.Equal([1.0, 2.0, 3.0], port.HealRequests.Select(r => r.Path[0].X));
        await WaitUntil(() => !runner.IsRunning(ws.Surface.Id));
    }

    [Fact]
    public async Task AFillIsIgnoredWhileHealsAreQueued()
    {
        var (runner, _, _, ws, port) = New();
        var gate = new TaskCompletionSource<CommandResult>();
        port.Behaviour = (_, _) => gate.Task;
        var heal = runner.HealAsync(ws, Heal(1));

        Assert.False(await Bounded(runner.StartFillAsync(ws, Req)));

        Assert.Empty(port.Requests);
        gate.SetResult(CommandResult.Ok());
        await Bounded(heal);
    }

    [Fact]
    public async Task CancelAndWaitDropsTheWaitingHealsAndEndsTheRunningOne()
    {
        var (runner, _, reported, ws, port) = New();
        port.Behaviour = (_, ct) => Forever(ct);
        var running = runner.HealAsync(ws, Heal(1));
        var waiting = runner.HealAsync(ws, Heal(2));

        await runner
            .CancelAndWaitAsync(ws.Surface.Id)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Single(port.HealRequests);
        Assert.False(await Bounded(waiting));
        Assert.False(await Bounded(running));
        Assert.Equal("Spot Healing was cancelled.", Assert.Single(reported));
    }

    [Fact]
    public async Task AHealRefusalIsReportedInItsOwnWords()
    {
        var (runner, _, reported, ws, port) = New();
        port.Behaviour = (_, _) =>
            Task.FromResult(
                CommandResult.Fail(new CommandFailure("OutsideSelection", "The spot is outside."))
            );

        Assert.False(await Bounded(runner.HealAsync(ws, Heal(1))));

        Assert.Equal("The spot is outside.", Assert.Single(reported));
    }

    // Bounded, so a runner that never ends a job fails the test instead of hanging the run.
    private static Task<bool> Bounded(Task<bool> task) =>
        task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task NothingToSampleInsideASelectionNamesTheSelection()
    {
        var (runner, _, reported, ws, port) = New();
        ((FakeSelectionPort)((FakeDocumentSurface)ws.Surface).Selection).HasSelection = true;
        port.Behaviour = (_, _) =>
            Task.FromResult(
                CommandResult.Fail(
                    new CommandFailure(
                        "NothingToSample",
                        "There is nothing around the spot to heal it from."
                    )
                )
            );

        Assert.False(await Bounded(runner.HealAsync(ws, Heal(1))));

        Assert.Equal(InpaintRunner.TightSelectionMessage, Assert.Single(reported));
    }

    [Fact]
    public async Task NothingToSampleWithoutASelectionKeepsTheEnginesWords()
    {
        var (runner, _, reported, ws, port) = New();
        port.Behaviour = (_, _) =>
            Task.FromResult(
                CommandResult.Fail(
                    new CommandFailure(
                        "NothingToSample",
                        "There is nothing around the spot to heal it from."
                    )
                )
            );

        await Bounded(runner.HealAsync(ws, Heal(1)));

        Assert.Equal("There is nothing around the spot to heal it from.", Assert.Single(reported));
    }
}
