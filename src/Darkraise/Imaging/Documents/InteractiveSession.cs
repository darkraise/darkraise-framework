using System.Collections.Concurrent;
using Darkraise.Imaging.Scheduling;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

// An interactive handler that folds its committed surface into the revision itself rather than the default
// single background raster: a brush stroke can land in any layer, a layer's mask, or the document's Quick
// Mask. Scrub handlers that do not implement this keep the Stage-3 default (Root.Children[0]).
internal interface IInteractiveCommitTarget
{
    /// <summary>
    /// Folds this handler's committed surface back into the document and returns the new revision. The
    /// handler, not the commit command, decides where the surface belongs.
    /// </summary>
    DocumentRevision Fold(CommandContext ctx, TileSurface committed);
}

// A handler that can show its gesture while it is in progress. Both members are called only from the
// session's drain job, on the interactive lane, where the handler's own state is written.
internal interface IStrokePreviewSource
{
    bool HasPendingPreview { get; }

    DocumentCommand? BuildPreviewCommand(TileStore store);
}

internal sealed class InteractiveSession : IInteractiveSession
{
    private readonly Document _doc;
    private readonly InteractiveDescriptor _descriptor;
    private readonly IInteractiveHandler _handler;
    private readonly DocumentRevision _preSession;
    private readonly InteractiveContext _ctx;
    private readonly ConcurrentQueue<InteractiveInputValue> _queue = new(); // point-queue mode
    private readonly Lock _latestGate = new();
    private InteractiveInputValue _latest; // latest-wins mode; too large to be written in one piece
    private int _hasLatest;
    private int _draining;
    private int _terminal;
    private volatile bool _disposed;
    private int _publishing; // 1 while a preview publish is in flight: at most one at a time

    // Drain jobs and preview publishes not yet finished. A job or publish that schedules follow-on work
    // counts it BEFORE counting itself done, so this never reads zero while work is chained.
    private int _outstanding;

    internal InteractiveSession(Document doc, InteractiveDescriptor descriptor, IInteractiveHandler handler)
        : this(doc, descriptor, handler, doc.Revisions.Pin()) { }

    // Adopts a pin the caller already took, so a handler built against that same revision composites from
    // exactly the revision this session restores.
    internal InteractiveSession(
        Document doc,
        InteractiveDescriptor descriptor,
        IInteractiveHandler handler,
        DocumentRevision pinnedBaseline
    )
    {
        _doc = doc;
        _descriptor = descriptor;
        _handler = handler;
        _preSession = pinnedBaseline; // restore target for Cancel
        _ctx = new InteractiveContext(doc.Runtime.Store, _preSession);
    }

    public void Update(in InteractiveInputValue input) // µs-scale mailbox post
    {
        if (_descriptor.Coalescing == InteractiveCoalescing.PointQueue)
            _queue.Enqueue(input);
        else
        {
            lock (_latestGate)
                _latest = input;
            Volatile.Write(ref _hasLatest, 1);
        }
        ScheduleDrain();
    }

    private void ScheduleDrain()
    {
        if (Interlocked.Exchange(ref _draining, 1) == 1)
            return; // one drain job in flight
        Interlocked.Increment(ref _outstanding);
        try
        {
            EnqueueDrain();
        }
        catch (ObjectDisposedException)
        {
            AbandonDrain();
        }
    }

    // The engine is disposed, so no drain will run again: forget the input, or a commit, cancel or dispose of this
    // session would wait for it for ever.
    private void AbandonDrain()
    {
        // Ahead of the clearing: an Update that still saw this drain in flight left its input to it.
        Interlocked.Exchange(ref _draining, 0);
        _queue.Clear();
        Volatile.Write(ref _hasLatest, 0);
        Interlocked.Decrement(ref _outstanding);
    }

    private void EnqueueDrain() =>
        _doc.Runtime.Workers.Enqueue(
            EngineJob.Sliced(
                JobLane.Interactive,
                ctx =>
                {
                    try
                    {
                        if (_descriptor.Coalescing == InteractiveCoalescing.PointQueue)
                        {
                            while (_queue.TryDequeue(out var pt))
                                _handler.OnUpdate(pt, _ctx);
                        }
                        else if (Interlocked.Exchange(ref _hasLatest, 0) == 1)
                        {
                            InteractiveInputValue newest;
                            lock (_latestGate)
                                newest = _latest;
                            _handler.OnUpdate(newest, _ctx); // coalesced: only the newest
                        }
                        TryPublishPreview();
                    }
                    finally
                    {
                        // Always reset even if a preview handler throws, else _draining strands at 1
                        // and every future ScheduleDrain no-ops — wedging CommitAsync forever. A full
                        // fence, not a release write: the reads below must not move ahead of it, or this
                        // job and a concurrent Update or publish can each see the other still busy and
                        // neither schedules the next drain.
                        Interlocked.Exchange(ref _draining, 0);
                        if (HasPending() || PreviewDue())
                            ScheduleDrain(); // input arrived during the drain, or a preview is owed
                        Interlocked.Decrement(ref _outstanding);
                    }
                    return true;
                },
                _ => AbandonDrain()
            )
        );

    // Drain job only: reads the handler's stroke state on the lane that writes it.
    private bool PreviewDue() =>
        Volatile.Read(ref _terminal) == 0
        && Volatile.Read(ref _publishing) == 0
        && _handler is IStrokePreviewSource { HasPendingPreview: true };

    // Drain job only. Builds at most one preview and starts its publish; while one is in flight the
    // coverage keeps accumulating, and that publish's completion schedules the drain that sends it.
    private void TryPublishPreview()
    {
        if (Volatile.Read(ref _terminal) == 1 || _handler is not IStrokePreviewSource source)
            return;
        if (!source.HasPendingPreview)
            return;
        if (Interlocked.CompareExchange(ref _publishing, 1, 0) != 0)
            return;
        DocumentCommand? command;
        try
        {
            command = source.BuildPreviewCommand(_doc.Runtime.Store);
        }
        catch
        {
            Volatile.Write(ref _publishing, 0);
            throw;
        }
        if (command is null)
        {
            Volatile.Write(ref _publishing, 0);
            return;
        }
        Interlocked.Increment(ref _outstanding);
        _ = PublishAsync(command);
    }

    private async Task PublishAsync(DocumentCommand command)
    {
        try
        {
            await _doc.PreviewInteractiveAsync(command, _preSession, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // A preview must never surface (doc 00): the next one, or the commit, supersedes it.
        }
        finally
        {
            Volatile.Write(ref _publishing, 0);
            if (Volatile.Read(ref _terminal) == 0)
                ScheduleDrain(); // sends whatever coverage accumulated while this one was in flight
            Interlocked.Decrement(ref _outstanding);
        }
    }

    private bool HasPending() =>
        _descriptor.Coalescing == InteractiveCoalescing.PointQueue ? !_queue.IsEmpty : Volatile.Read(ref _hasLatest) == 1;

    public async Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        Volatile.Write(ref _terminal, 1);
        CommandResult result;
        try
        {
            // Drain any tail input, then fold the gesture into exactly one revision via the write queue.
            await WaitForQuiescenceAsync(ct).ConfigureAwait(false);
            // doc 11 §Step grouping: one gesture = one Session entry named from the InteractiveDescriptor
            // (here, the brush/pencil/eraser stroke's DisplayName).
            result = await _doc.ExecuteAsync(
                    new InteractiveCommitCommand(_descriptor.DisplayName, _handler),
                    HistoryEntryKind.Session,
                    ct
                )
                .ConfigureAwait(false);
        }
        catch
        {
            // Nothing was published, and the canvas may still show gesture state: put the baseline back
            // and say so — after everything already in flight has finished, as cancel does, or a
            // publish still queued could land over the restore.
            await WaitForQuiescenceAsync(CancellationToken.None).ConfigureAwait(false);
            await _doc.RestoreSessionBaselineAsync(_preSession).ConfigureAwait(false);
            throw;
        }
        if (!result.Succeeded)
            await _doc.RestoreSessionBaselineAsync(_preSession).ConfigureAwait(false);
        return result;
    }

    public void Cancel()
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            return; // a commit or an earlier cancel already owns how this gesture ends
        try
        {
            WaitForQuiescenceAsync(CancellationToken.None).GetAwaiter().GetResult();
            // Blocks until the writer lane has restored and announced the baseline, as TransformSession's
            // Cancel does, so a caller that reads the document next reads the baseline.
            _doc.RestoreSessionBaselineAsync(_preSession).GetAwaiter().GetResult();
        }
        finally
        {
            Dispose();
        }
    }

    private async Task WaitForQuiescenceAsync(CancellationToken ct)
    {
        while (HasPending() || Volatile.Read(ref _outstanding) != 0)
            await Task.Delay(1, ct).ConfigureAwait(false);
    }

    internal Task WaitForIdleForTests() => WaitForQuiescenceAsync(CancellationToken.None);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (Interlocked.Exchange(ref _terminal, 1) == 0)
            WaitForQuiescenceAsync(CancellationToken.None).GetAwaiter().GetResult();
        _preSession.Release();
        (_handler as IDisposable)?.Dispose();
    }

    private sealed class InteractiveCommitCommand(string name, IInteractiveHandler handler) : DocumentCommand
    {
        public override string DisplayName => name;

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            var surface = handler.Commit(ctx, out var delta);
            ctx.RecordDelta(delta);
            // A stroke handler folds its own surface into its target. A scrub handler that names none
            // targets the Stage-3 default single background raster, which is a raster layer by
            // construction — so that branch keeps the cast the handler branch no longer needs.
            if (handler is IInteractiveCommitTarget target)
                return target.Fold(ctx, surface);

            var fallback = (RasterLayer)ctx.Revision.Root.Children[0];
            return ctx.With(
                root: TreeOps.Replace(ctx.Revision.Root, fallback.Id, fallback.WithSurface(surface, fallback.Offset))
            );
        }
    }
}
