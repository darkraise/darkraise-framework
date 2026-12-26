using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Documents;

/// <summary>
/// Shared pin/preview/commit/cancel lifecycle for a gesture that publishes a live preview and folds into
/// exactly one undo entry. The base pins the baseline in its constructor; a derived constructor whose own
/// validation throws must call <see cref="AbortConstruction"/> to unwind that pin (the object is never
/// returned, so <see cref="Dispose"/> would never run otherwise).
///
/// <para><b>This is shared rather than copied on purpose.</b> The three rules of reference-count
/// choreography below — republish the baseline before committing, announce on cancel, and never
/// retain before a publish, which takes the chain's own reference — are the part of this seam that is
/// easiest to get wrong, and every way of getting it wrong is silent. A second session that copied them
/// is how one of them goes missing.</para>
/// </summary>
internal abstract class PinnedPreviewSession : IInteractiveSession
{
    protected readonly Document Doc;

    /// <summary>Pinned baseline: commit builds on it, cancel restores it.</summary>
    protected readonly DocumentRevision PreSession;

    protected readonly InteractiveContext Ctx;
    protected readonly Lock Gate = new();

    /// <summary>
    /// Names this session in the "closed" error, so a caller reading a stack trace learns which gesture
    /// refused. Each session type in this engine carries its own word ("shape", "text", "interactive").
    /// </summary>
    private readonly string _kind;

    protected bool Terminated; // committed or cancelled — no further edits
    private bool _disposed;

    // Every preview this session has started and not seen finish. Registered under Gate in the same step
    // as the Terminated check, so a commit or cancel — which sets Terminated under Gate — can await every
    // preview that got past the check and be sure no later one will start.
    private readonly List<Task> _inFlight = new();

    // Test seam: runs inside PreviewAsync after the Terminated check, with Gate held. Null in production.
    internal Action? BeforePreviewStartForTests;

    protected PinnedPreviewSession(Document doc, string kind)
    {
        Doc = doc;
        _kind = kind;
        PreSession = doc.Revisions.Pin();
        Ctx = new InteractiveContext(doc.Runtime.Store, PreSession);
    }

    public abstract void Update(in InteractiveInputValue input);
    public abstract Task<CommandResult> CommitAsync(CancellationToken ct = default);

    protected void ThrowIfClosed()
    {
        if (Terminated || _disposed)
            throw new InvalidOperationException($"{_kind} session is closed");
    }

    /// <summary>
    /// Publishes the gesture's current result as a VOLATILE revision built from the pinned baseline, so
    /// it appears on the canvas and never in history, and so each step replaces the last rather than
    /// compounding on it.
    ///
    /// <para>This replaced a self-rasterized path that allocated a canvas-sized surface, drew into it,
    /// and handed it to <c>InteractiveContext.PublishPreview</c> — which unions a dirty rectangle and
    /// DISCARDS the surface. That produced no pixels. Nothing self-rasterizes here: the compositor
    /// already knows how to draw whatever the command puts in the revision, so publishing a revision
    /// that CONTAINS the result is the whole of it.</para>
    /// </summary>
    protected Task PreviewAsync(DocumentCommand command, CancellationToken ct)
    {
        lock (Gate)
        {
            if (_disposed || Terminated)
                return Task.CompletedTask;
            BeforePreviewStartForTests?.Invoke();
            var task = Doc.PreviewInteractiveAsync(command, PreSession, ct);
            _inFlight.RemoveAll(t => t.IsCompleted);
            _inFlight.Add(task);
            return task;
        }
    }

    // Read under Gate by a derived session that must not touch its own resources once disposed.
    protected bool IsDisposed => _disposed;

    // Runs once, after the pin is released, for a derived session's own resources.
    protected virtual void OnDisposed() { }

    private DocumentCommand? _latestPreview;
    private bool _drainingLatest;

    /// <summary>
    /// Latest-wins preview for a session whose edits can arrive faster than a publish completes: only the
    /// newest command is published. The drain is registered like any preview, so a commit or cancel waits
    /// for it. Callable with Gate held — <see cref="Lock"/> is reentrant.
    /// </summary>
    protected void PostLatestPreview(DocumentCommand command)
    {
        lock (Gate)
        {
            if (_disposed || Terminated)
                return;
            _latestPreview = command;
            if (_drainingLatest)
                return;
            _drainingLatest = true;
            var drain = DrainLatestAsync();
            _inFlight.RemoveAll(t => t.IsCompleted);
            _inFlight.Add(drain);
        }
    }

    private async Task DrainLatestAsync()
    {
        while (true)
        {
            DocumentCommand? next;
            lock (Gate)
            {
                next = _latestPreview;
                _latestPreview = null;
                if (next is null || _disposed || Terminated)
                {
                    _drainingLatest = false;
                    return;
                }
            }
            try
            {
                await PreviewAsync(next, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // A preview must never surface (doc 00): the next one, or the commit, supersedes it.
            }
        }
    }

    internal Task PreviewsSettledForTests()
    {
        Task[] pending;
        lock (Gate)
            pending = [.. _inFlight];
        return Task.WhenAll(pending);
    }

    // The caller has set Terminated under Gate, so nothing can be registered after this snapshot.
    private async Task DrainPreviewsAsync()
    {
        Task[] pending;
        lock (Gate)
            pending = [.. _inFlight];
        try
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
        catch
        {
            // A failed or cancelled preview published nothing; the commit or restore that follows
            // decides what the document shows.
        }
    }

    // doc 11 §Step grouping: one gesture = one Session entry named from the command's DisplayName.
    //
    // The baseline is republished FIRST, dropping every preview, so the command runs against the state
    // the gesture started from and records exactly one step baseline → final. Without it the commit
    // would apply on top of the last preview — which already contains the gesture's result — and land it
    // a SECOND time. That is the shape of Document.CommitInteractiveAsync, which does the same thing for
    // the sessions that pin through BeginInteractive; these pin their own, so they do it here.
    protected async Task<CommandResult> Commit(DocumentCommand command, CancellationToken ct)
    {
        await DrainPreviewsAsync().ConfigureAwait(false);
        // CancellationToken.None: a republish refused by a cancelled token would leave the last preview
        // current, and the command below would then build on it.
        await Doc.PublishBaselineAsync(PreSession, CancellationToken.None).ConfigureAwait(false);
        CommandResult result;
        try
        {
            result = await Doc.ExecuteAsync(command, HistoryEntryKind.Session, ct).ConfigureAwait(false);
        }
        catch
        {
            // Nothing was published and the canvas still shows the last preview: put the baseline back
            // and say so.
            await Document.RestoreUnlessClosedAsync(Doc.RestoreSessionBaselineAsync(PreSession)).ConfigureAwait(false);
            throw;
        }
        if (!result.Succeeded)
            await Doc.RestoreSessionBaselineAsync(PreSession).ConfigureAwait(false);
        return result;
    }

    // Unwind the base pin when a derived constructor's validation throws before the session is returned.
    protected void AbortConstruction()
    {
        lock (Gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            PreSession.Release();
        }
    }

    public void Cancel()
    {
        lock (Gate)
        {
            if (Terminated)
                return; // already committed or cancelled — never re-publish over a commit
            Terminated = true;
        }
        try
        {
            DrainPreviewsAsync().GetAwaiter().GetResult();
            // Blocks until the writer lane has restored and announced the baseline, as TransformSession's
            // Cancel does, so a caller that reads the document next reads the baseline.
            Doc.RestoreSessionBaselineAsync(PreSession).GetAwaiter().GetResult();
        }
        finally
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            PreSession.Release(); // release the ctor pin, exactly once
        }
        OnDisposed();
    }
}
