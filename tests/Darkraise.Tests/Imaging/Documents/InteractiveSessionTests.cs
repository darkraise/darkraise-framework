using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

/// <summary>
/// An opacity scrub whose COMMIT parks inside the command, on the worker lane, until it is let go —
/// and then, with <paramref name="refuse"/>, fails. Previews run untouched, so the gesture can still be
/// set up normally.
///
/// <para>This exists because the obvious way to write the "second commit while the first is in flight"
/// test does not actually produce one: the first commit reaches its own completion before the next
/// statement on the test thread runs, so the second call is refused by the CLOSED guard and the
/// in-flight guard is never reached. Parking the command is what holds the window open long enough to
/// aim at.</para>
/// </summary>
file sealed class BlockingScrubDescriptor(
    LayerId id,
    TaskCompletionSource started,
    TaskCompletionSource release,
    bool refuse = false
) : IInteractiveDescriptor<float>
{
    public string DisplayName => "Blocking Scrub";

    public IInteractiveHandler<float> CreateHandler(DocumentRevision baseline) => new Handler(id, started, release, refuse);

    private sealed class Handler(LayerId id, TaskCompletionSource started, TaskCompletionSource release, bool refuse)
        : IInteractiveHandler<float>
    {
        public DocumentCommand BuildCommand(float value) =>
            new BlockingCommand(
                new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Opacity: value)),
                started,
                release,
                refuse
            );
    }
}

file sealed class BlockingCommand(
    DocumentCommand inner,
    TaskCompletionSource started,
    TaskCompletionSource release,
    bool refuse = false
) : DocumentCommand
{
    public override string DisplayName => inner.DisplayName;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        if (!ctx.IsPreview)
        {
            started.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            if (refuse)
                // A ImagingException, so the commit comes back as CommandResult.Fail rather than
                // as a throw: that is the branch every realistic develop refusal takes, and the one the
                // failure-path re-arm was added for.
                throw new InvalidLayerOperationException(
                    LayerOperationError.UnknownLayer,
                    "the commit refused while the session was being torn down"
                );
        }
        return inner.Apply(ctx);
    }
}

file sealed class RecordingHandler : IInteractiveHandler
{
    public int Updates;
    public readonly List<double> Points = new();
    public InteractiveInputValue Last;

    public void OnUpdate(in InteractiveInputValue input, InteractiveContext ctx)
    {
        Interlocked.Increment(ref Updates);
        Last = input;
        if (input.Point is { } p)
            lock (Points)
                Points.Add(p.X);
    }

    public TileSurface Commit(CommandContext ctx, out TileDeltaSet delta)
    {
        using var w = ctx.OpenWriter(((RasterLayer)ctx.Revision.Root.Children[0]).Surface);
        w.GetTileSpan(new TileIndex(0, 0))[0] = 0x55;
        return w.Complete(out delta);
    }
}

// Reads its input at the start and again at the end of the first call, which waits in between.
file sealed class RereadingHandler : IInteractiveHandler, IDisposable
{
    public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly ManualResetEventSlim Leave = new();
    public readonly List<(object?, object?)> Seen = [];

    public void Dispose() => Leave.Dispose();

    public void OnUpdate(in InteractiveInputValue input, InteractiveContext ctx)
    {
        var first = input.Parameters;
        Entered.TrySetResult();
        Leave.Wait(TimeSpan.FromSeconds(60));
        Seen.Add((first, input.Parameters));
    }

    public TileSurface Commit(CommandContext ctx, out TileDeltaSet delta)
    {
        using var w = ctx.OpenWriter(((RasterLayer)ctx.Revision.Root.Children[0]).Surface);
        w.GetTileSpan(new TileIndex(0, 0))[0] = 0x22;
        return w.Complete(out delta);
    }
}

file sealed class ThrowingUpdateHandler : IInteractiveHandler
{
    public void OnUpdate(in InteractiveInputValue input, InteractiveContext ctx) =>
        throw new InvalidOperationException("preview boom");

    public TileSurface Commit(CommandContext ctx, out TileDeltaSet delta)
    {
        using var w = ctx.OpenWriter(((RasterLayer)ctx.Revision.Root.Children[0]).Surface);
        w.GetTileSpan(new TileIndex(0, 0))[0] = 0x11;
        return w.Complete(out delta);
    }
}

public sealed class InteractiveSessionTests
{
    private static async Task<Document> NewDoc(EngineRuntime e) =>
        await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent
        );

    [Fact]
    public async Task LatestWins_CoalescesRapidParameterUpdates()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var handler = new RecordingHandler();
        using var s = doc.BeginInteractive(new InteractiveDescriptor("Scrub", InteractiveCoalescing.LatestWins), handler);
        for (int i = 0; i < 200; i++)
            s.Update(InteractiveInput.Parameters(i));
        await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(handler.Updates < 200); // coalesced: far fewer than posts
        Assert.Equal(199, handler.Last.Parameters); // last value wins
    }

    [Fact]
    public async Task PointQueue_PreservesEveryPointInOrder()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var handler = new RecordingHandler();
        using var s = doc.BeginInteractive(new InteractiveDescriptor("Stroke", InteractiveCoalescing.PointQueue), handler);
        for (int i = 0; i < 50; i++)
            s.Update(InteractiveInput.Pointer(new PointD(i, 0)));
        await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(50, handler.Points.Count);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => (double)i), handler.Points);
    }

    [Fact]
    public async Task Commit_FoldsGestureIntoOneRevision()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        using var s = doc.BeginInteractive(
            new InteractiveDescriptor("Stroke", InteractiveCoalescing.PointQueue),
            new RecordingHandler()
        );
        s.Update(InteractiveInput.Pointer(new PointD(1, 1)));
        var result = await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(1, doc.CurrentRevision.Id.Value); // exactly one history-bearing revision
    }

    [Fact]
    public async Task Cancel_RestoresPreSessionRevision()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var before = doc.CurrentRevision;
        var s = doc.BeginInteractive(
            new InteractiveDescriptor("Stroke", InteractiveCoalescing.PointQueue),
            new RecordingHandler()
        );
        s.Update(InteractiveInput.Pointer(new PointD(1, 1)));
        s.Cancel();
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task ThrowingUpdateHandler_DoesNotWedgeSession()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        using var s = doc.BeginInteractive(
            new InteractiveDescriptor("Stroke", InteractiveCoalescing.PointQueue),
            new ThrowingUpdateHandler()
        );
        s.Update(InteractiveInput.Pointer(new PointD(1, 0))); // the drain's OnUpdate throws
        var commit = s.CommitAsync(TestContext.Current.CancellationToken);
        // WaitAsync rather than WhenAny + Task.Delay: a wedge now surfaces as a TimeoutException naming this
        // wait, instead of a bare Assert.True. HangGuard.Timeout is a wedge bound, not a latency claim — the
        // old 5s deadline failed under full-suite load while passing in isolation.
        await commit.WaitAsync(HangGuard.Timeout, TestContext.Current.CancellationToken);
        await commit; // completes — the throw must not wedge the session
    }

    private static LayerId BaseLayerId(Document doc) => doc.CurrentRevision.Root.Children[0].Id;

    [Fact]
    public async Task ACancelledCommit_LeavesTheSessionUsable()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await session.UpdateAsync(0.5f, TestContext.Current.CancellationToken);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CommitAsync(cts.Token));

        // The session is alive: it previews, and it commits. Before this task both threw
        // "interactive session is closed" and the app worked around it by exiting and re-entering.
        await session.UpdateAsync(0.25f, TestContext.Current.CancellationToken);
        var result = await session.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
    }

    /// <summary>
    /// The revived session still OWNS the document's single interactive slot. Without this the re-arm
    /// looks healthy from the session's side — it previews and it commits — while the document quietly
    /// hands a second session the same slot, and that second BeginInteractive overwrites the baseline
    /// pin field, leaking the revision the first session is still holding.
    /// </summary>
    [Fact]
    public async Task ACancelledCommit_KeepsTheInteractiveSlotHeld()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await session.UpdateAsync(0.5f, ct);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CommitAsync(cts.Token));

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)))
        );
        Assert.Equal("an interactive session is already active", refusal.Message);

        // And the slot comes back when the revived session finally ends, rather than wedging.
        await session.CancelAsync();
        var next = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await next.CancelAsync();
    }

    [Fact]
    public async Task ACancelledCommit_LeavesCancelAsyncSafe()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await session.UpdateAsync(0.5f, TestContext.Current.CancellationToken);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.CommitAsync(cts.Token));

        await session.CancelAsync(); // threw "interactive session is closed" before this task
    }

    [Fact]
    public async Task ASecondConcurrentCommit_IsRefused_AndRecordsOneHistoryEntry()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        // Asynchronous continuations on both: the command parks the worker thread, so a continuation
        // resumed inline on it would deadlock the very wait it is signalling.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = doc.BeginInteractive(new BlockingScrubDescriptor(BaseLayerId(doc), started, release));
        await session.UpdateAsync(0.5f, ct);

        int before = doc.History.Snapshot.Entries.Length;
        var first = session.CommitAsync(ct);
        try
        {
            await started.Task.WaitAsync(HangGuard.Timeout, ct); // parked: the commit is genuinely live

            // A statement body, so this binds Assert.Throws(Action) rather than the obsolete Func<Task>
            // overload: the refusal is synchronous, so there is no task here to await. The MESSAGE is
            // asserted because the closed guard throws the same type — without it this test passes on a
            // build where the in-flight guard has been deleted outright.
            var refusal = Assert.Throws<InvalidOperationException>(() =>
            {
                _ = session.CommitAsync(ct);
            });
            Assert.Equal("a commit is already in flight", refusal.Message);
            // The same window refuses a preview, for the same reason: the document's interactive state
            // is torn down while the command runs, so there is no baseline left to build one against.
            Assert.Throws<InvalidOperationException>(() =>
            {
                _ = session.UpdateAsync(0.75f, ct);
            });
        }
        finally
        {
            // In a finally so a failed assertion above fails THIS test rather than hanging the run: the
            // parked command holds the only worker thread, and the engine's dispose waits on it.
            release.TrySetResult();
        }

        Assert.True((await first).Succeeded);
        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
    }

    /// <summary>
    /// The person leaves Develop while the commit is still baking, so the session's terminal runs BEFORE
    /// the commit fails. The failure path must not then revive interactive state the terminated session
    /// no longer owns: nothing would ever release the fresh baseline pin, the document's single
    /// interactive slot would stay held, and that document could never enter Develop again.
    /// </summary>
    [Theory]
    [InlineData(false)] // DevelopSessionCoordinator.EndPortAsync on the uncommitted path: CancelAsync
    [InlineData(true)] // ...and on the committed one, which always reaches port.DisposeAsync()
    public async Task ATerminalDuringACommitThatThenFails_LeavesTheDocumentReusable(bool viaDispose)
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        var quiescent = baseline.RefCount; // before the session pins it

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = doc.BeginInteractive(new BlockingScrubDescriptor(BaseLayerId(doc), started, release, refuse: true));
        await session.UpdateAsync(0.5f, ct);

        var commit = session.CommitAsync(ct);
        try
        {
            await started.Task.WaitAsync(HangGuard.Timeout, ct); // parked: the commit is genuinely live
            // Bounded because the parked command holds both the write gate and the only worker: a
            // terminal that tried to roll back through the writer lane here would wait for a release
            // this method has not reached yet, and the deadlock would surface as a whole-suite hang
            // rather than as a TimeoutException naming this line.
            var terminal = viaDispose ? session.DisposeAsync().AsTask() : session.CancelAsync();
            await terminal.WaitAsync(HangGuard.Timeout, ct);
        }
        finally
        {
            // In a finally so a failed assertion above fails THIS test rather than hanging the run: the
            // parked command holds the only worker thread, and the engine's dispose waits on it.
            release.TrySetResult();
        }

        Assert.False((await commit).Succeeded);
        // Nothing re-pinned the baseline behind the terminal's back: the pin BeginInteractive took is
        // the one the commit's teardown released, and no second one replaced it.
        Assert.Equal(quiescent, baseline.RefCount);
        // And the document's single interactive slot came back, so it can enter Develop again — the
        // consequence that makes this worth guarding, since a held slot is held for the document's life.
        var next = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await next.CancelAsync();
        // The terminal stuck, seen from the session's own side. A commit that re-opened the session
        // behind it reports this as no exception at all.
        var closed = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = session.CancelAsync();
        });
        Assert.Equal("interactive session is closed", closed.Message);
    }

    /// <summary>
    /// The same interleaving with one more actor: the person leaves Develop mid-bake and goes straight
    /// back in, so a NEW session owns the document's single interactive slot by the time the old commit
    /// fails. Reachable rather than theoretical — the teardown frees the slot at the START of the bake,
    /// and BeginDevelopAsync's wait on the write gate is released by the very command completion that
    /// leads to the revival. The revival has to stand down: taking the slot over and then clearing it on
    /// the way out leaves the new session live over a document with no baseline, and leaks the revision
    /// it had pinned.
    /// </summary>
    [Theory]
    [InlineData(false)] // the new session arrives after the terminal
    [InlineData(true)] // ...and before it, which is what the terminal's own in-flight branch guards
    public async Task ACommitThatFailsUnderANewSession_LeavesThatSessionIntact(bool newSessionFirst)
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = doc.BeginInteractive(new BlockingScrubDescriptor(BaseLayerId(doc), started, release, refuse: true));
        await first.UpdateAsync(0.5f, ct);

        var commit = first.CommitAsync(ct);
        InteractiveSession<float> second;
        try
        {
            await started.Task.WaitAsync(HangGuard.Timeout, ct);
            // Both orders are reachable, and they exercise different guards: the terminal's own
            // in-flight branch is what stops it rolling back a baseline that is no longer its own.
            if (newSessionFirst)
            {
                second = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
                await first.CancelAsync().WaitAsync(HangGuard.Timeout, ct);
            }
            else
            {
                await first.CancelAsync().WaitAsync(HangGuard.Timeout, ct);
                second = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
            }
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.False((await commit).Succeeded);
        // The slot is still the second session's, rather than having been taken over and then handed
        // back by a revival that had no owner.
        var refusal = Assert.Throws<InvalidOperationException>(() =>
            doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)))
        );
        Assert.Equal("an interactive session is already active", refusal.Message);
        // And it is a working session, not a husk: it previews and it commits.
        await second.UpdateAsync(0.25f, ct);
        Assert.True((await second.CommitAsync(ct)).Succeeded);

        await e.Documents.CloseAsync(doc.Id);
        // Its baseline pin came back with its commit's teardown, which only holds while the field
        // naming that pin was still the second session's when the first commit finally failed.
        Assert.Equal(0, baseline.RefCount);
    }

    [Fact]
    public async Task ASucceededCommit_StillClosesTheSession()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await session.UpdateAsync(0.5f, TestContext.Current.CancellationToken);
        await session.CommitAsync(TestContext.Current.CancellationToken);

        var closed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.UpdateAsync(0.75f, TestContext.Current.CancellationToken)
        );
        // The MESSAGE, not just the type: the in-flight guard throws the same type from the same place,
        // so without this the test would pass on a build where a succeeded commit left the session
        // stuck reporting a commit that had already finished.
        Assert.Equal("interactive session is closed", closed.Message);
    }

    /// <summary>
    /// A session still live when the document closes must not strand its baseline pin. This was always
    /// true and never asserted; it becomes load-bearing here, because two paths now reach it — closing
    /// the document part-way through developing, and the re-armed pin a failed commit leaves behind for
    /// a session the person may then close rather than terminate.
    /// </summary>
    [Fact]
    public async Task ClosingTheDocument_ReleasesALiveSessionsBaselinePin()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)));
        await session.UpdateAsync(0.5f, TestContext.Current.CancellationToken);

        await e.Documents.CloseAsync(doc.Id);

        // Publishing reference gone with the chain, base anchor gone with the history log: whatever is
        // left is the session pin, and the pool cannot reclaim the baseline's tiles until it goes.
        Assert.Equal(0, baseline.RefCount);
        await session.DisposeAsync(); // a rollback against a closed document is a no-op, not a throw
    }

    /// <summary>
    /// The document closes while a commit is baking, and that commit then refuses. The revival on the
    /// failure path runs with NO write gate held — ExecuteCoreAsync drops it in its finally, before the
    /// revival — while the close is parked on that same gate, so the two run concurrently. Once the
    /// close is through it has released the current revision's publishing reference and disposed the
    /// history log's anchors, and a revival that pins after that throws out of RevisionChain.Pin, so the
    /// commit reports a closed document instead of its own refusal. Pinning just BEFORE the close's own pin
    /// release is the other losing half — that pin is then one nothing will ever drop, and the baseline's
    /// tiles never return to the pool.
    ///
    /// <para>Reachable from the shell: cancel the bake from the operation row, then press Ctrl+W before
    /// the cancellation lands. The natural window is the handful of instructions between the gate
    /// release and the pin, so the seam is what makes the losing interleaving deterministic rather than
    /// a coin toss — the same shape that RecoveryManager's pre-Pin drain exists for.</para>
    /// </summary>
    [Fact]
    public async Task AFailedCommitsRevival_StandsDownOnAClosedDocument()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = doc.BeginInteractive(new BlockingScrubDescriptor(BaseLayerId(doc), started, release, refuse: true));
        await session.UpdateAsync(0.5f, ct);

        using var reachedSeam = new ManualResetEventSlim();
        using var releaseSeam = new ManualResetEventSlim();
        doc.BeforeRearmPinForTests = () =>
        {
            reachedSeam.Set();
            // Runs on the commit's pool continuation, where TestContext.Current is unavailable, so this
            // carries no test token.
            releaseSeam.Wait(HangGuard.Timeout, CancellationToken.None);
        };

        var commit = session.CommitAsync(ct);
        try
        {
            await started.Task.WaitAsync(HangGuard.Timeout, ct); // parked: the bake holds the write gate
            var close = e.Documents.CloseAsync(doc.Id); // Ctrl+W: parks on that same gate
            release.TrySetResult(); // the bake refuses, and the revival parks at the seam
            Assert.True(reachedSeam.Wait(HangGuard.Timeout, ct), "the revival never reached the pre-pin seam");
            // The close takes the gate the bake just dropped and runs to completion while the revival is
            // held here. Bounded, because a close that has to wait on the revival is the deadlock the
            // OTHER shape of this fix would have introduced, and it must fail by name rather than hang.
            await close.WaitAsync(HangGuard.Timeout, ct);
        }
        finally
        {
            // Both in a finally so a failed assertion above fails THIS test rather than hanging the run:
            // the parked command holds the only worker thread, and the engine's dispose waits on it.
            release.TrySetResult();
            releaseSeam.Set();
        }

        Assert.False((await commit.WaitAsync(HangGuard.Timeout, ct)).Succeeded);
        // The publishing reference went with the chain and the anchors with the history log, so anything
        // still holding this revision is a pin the revival took behind the close's back.
        Assert.Equal(0, baseline.RefCount);
    }

    /// <summary>
    /// The other ordering of the same race, and the one that must NOT stand down: the revival gets in
    /// first, the session reopens over a fresh baseline pin, and the close arrives afterwards to find
    /// it. That pin is not the one <c>BeginInteractive</c> took — the commit's own teardown released
    /// that one before the bake — so the close's release is the only thing left that can ever drop it.
    /// </summary>
    [Fact]
    public async Task ARevivedSessionsFreshPin_IsReleasedByTheDocumentsClose()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        var quiescent = baseline.RefCount; // before the session pins it

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = doc.BeginInteractive(new BlockingScrubDescriptor(BaseLayerId(doc), started, release, refuse: true));
        await session.UpdateAsync(0.5f, ct);

        var commit = session.CommitAsync(ct);
        release.TrySetResult(); // nothing to interleave here: the revival is meant to win
        Assert.False((await commit.WaitAsync(HangGuard.Timeout, ct)).Succeeded);

        // The slot is still held, so the revival ran rather than standing down...
        var refusal = Assert.Throws<InvalidOperationException>(() =>
            doc.BeginInteractive(new LayerOpacityScrubDescriptor(BaseLayerId(doc)))
        );
        Assert.Equal("an interactive session is already active", refusal.Message);
        // ...and it took a real pin, above what the chain and the history log hold on their own.
        Assert.True(baseline.RefCount > quiescent, "the revival pinned nothing");

        await e.Documents.CloseAsync(doc.Id).WaitAsync(HangGuard.Timeout, ct);

        Assert.Equal(0, baseline.RefCount);
    }

    // A raw-sourced document must enter Develop exactly as an embedded-source one does. Before v0.20
    // BeginDevelopAsync type-tested for EmbeddedSource and threw, which is what kept raw files out of
    // Develop even after the decoder existed.
    [Fact]
    public async Task ARawSourcedDocument_EntersDevelop()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);

        var camera = new RawCameraColor(
            [2.0f, 1.0f, 1.5f, 1.0f],
            [1f, 1f, 1f, 1f],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f],
            "Sony",
            "ILCE-6400"
        );
        doc.SeedDevelopSourceForTests(
            new RawFileSource("C:/photos/IMG_0001.ARW", new string('a', 64), doc.BaseRasterForTests(), camera)
        );

        await using var session = await doc.BeginDevelopAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(session);
        Assert.Equal("ILCE-6400", Assert.IsType<RawFileSource>(doc.CurrentRevision.Develop!.Source).Camera.Model);
    }

    [Fact]
    public async Task LatestWins_TheHandlersInputStaysAsItWasWhenTheCallBegan()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewDoc(e);
        using var handler = new RereadingHandler();
        using var s = doc.BeginInteractive(new InteractiveDescriptor("Scrub", InteractiveCoalescing.LatestWins), handler);

        s.Update(InteractiveInput.Parameters(1));
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        s.Update(InteractiveInput.Parameters(2));
        handler.Leave.Set();
        await s.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Equal([(1, 1), (2, 2)], handler.Seen);
    }
}
