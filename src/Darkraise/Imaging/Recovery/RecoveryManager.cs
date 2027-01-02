using System.Collections.Concurrent;
using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging;

public sealed record RecoveryOptions
{
    // D-MA13: a host that offers no recovery prompt turns it off. False creates no recovery store, takes no
    // snapshot, locks no session directory and runs no autosave timer; saves are unaffected.
    public bool Enabled { get; init; } = true;
    public TimeSpan AutosaveInterval { get; init; } = TimeSpan.FromMinutes(5); // FR-UI-12

    // Default: %LOCALAPPDATA%\<application name>\recovery (ApplicationPaths.DefaultRecoveryRoot).
    public string? RecoveryDirectory { get; init; }
    public long MaxRecoveryStoreBytes { get; init; } = 16L * 1024 * 1024 * 1024;
    public int RecoveryRetentionDays { get; init; } = 14;
}

public enum StorageHealthKind : byte
{
    LowDisk,
    ScratchNearCap,
    RecoveryNearCap,
    SnapshotFailed,
}

public sealed class StorageHealthChangedEventArgs(StorageHealthKind kind, string message, string? path) : EventArgs
{
    public StorageHealthKind Kind { get; } = kind;
    public string Message { get; } = message;
    public string? Path { get; } = path;
}

// doc 11 §Recovery-on-relaunch flow (Task 20). Id.Value IS the document's own guid (the recovery store's
// directory name, doc 11's layout) — deliberately, so RecoverAsync/DiscardAsync can resolve a candidate
// straight off disk without any scan-to-scan cache: a later scan lists exactly the same filesystem state,
// so there is nothing to keep in sync.
public readonly record struct RecoveryCandidateId(Guid Value);

public sealed record RecoveryCandidate(
    RecoveryCandidateId Id,
    string Title,
    string? OriginalPath,
    DateTime LastSnapshotUtc,
    long StoreBytes,
    bool IsReadable,
    ReadOnlyMemory<byte> PreviewPng
);

// Autosave + crash-recovery front door (doc 11 §Autosave & recovery store, §Public API sketch). Owns one
// RecoveryStore per open document (created lazily, on that document's first snapshot) and the
// AutosaveScheduler that drives them. ScanAsync/RecoverAsync/DiscardAsync (the recovery-on-relaunch flow)
// are Task 20 — this class covers only the write side: SnapshotNowAsync, NotifySaved, HeadGeneration, and
// the StorageHealthChanged signal.
public sealed class RecoveryManager : IDisposable
{
    // Small: this renders on every dirty tick of every open document, not once per save — keeping it well
    // below DfpSaveOptions' 2048 (the one-shot .dfp export preview) bounds the recurring encode cost.
    private const int PreviewMaxEdge = 512;

    private readonly EngineRuntime _runtime;
    private readonly string _recoveryRoot;
    private readonly string _sessionRoot;
    private readonly bool _enabled;
    private readonly Recovery.SessionLock? _sessionLock; // null while recovery is off (D-MA13)
    private readonly Recovery.AutosaveScheduler? _scheduler; // likewise
    private readonly ConcurrentDictionary<DocumentId, Recovery.RecoveryStore> _stores = new();

    // The revision each document's store last WROTE, retained (TryRetain, never a bare reference) so it
    // stays valid for the identity check the NEXT snapshot needs (RecoveryStore.WriteSnapshot's
    // ReferenceEquals fast path). RecoveryStore itself never retains — Task 18's contract makes the
    // caller the owner of this lifetime, so this dictionary IS that owner.
    private readonly ConcurrentDictionary<DocumentId, DocumentRevision> _lastSnapshotted = new();

    // The candidate a recovered document came from. Its store goes when the document is closed with its work given up,
    // when it is saved, and when the document's own store holds the work instead; until then it is what a later start
    // offers. Complete is false when the store could not be read in full: then only the host's decision deletes it.
    private readonly record struct RecoverySource(RecoveryCandidateId Id, Recovery.RecoveryStore Store, bool Complete);

    private readonly ConcurrentDictionary<DocumentId, RecoverySource> _sources = new();

    // Per-document mutual exclusion: guards both directions of the single-caller contract (RecoveryStore
    // permits at most one in-flight WriteSnapshot per document) AND serializes a snapshot against
    // NotifySaved's StampClean for the SAME document (both rewrite that store's current.json) AND against
    // a document-close release racing a still-running snapshot that is still reading the retained
    // revision above. A snapshot SKIPS when the gate is busy (best-effort tick); NotifySaved and close
    // WAIT for it, because those must always take effect.
    private readonly ConcurrentDictionary<DocumentId, object> _docGates = new();

    // Documents whose close has begun (PrepareForClose ran). Monotonic — a DocumentId is never reused
    // within a session — so once set, every later snapshot/NotifySaved for that id no-ops. That stops a
    // background job still queued at close time from re-creating the store/gate/retained-revision state
    // the close already tore down.
    private readonly ConcurrentDictionary<DocumentId, byte> _closing = new();

    // Serializes THIS engine's own liveness-probe passes — the periodic StorageHygiene sweep and the
    // relaunch scan (ScanAsync/FindStore) — so its own two probers never open the SAME dead session's
    // lock at the same instant. Both walk the shared recovery root opening sibling session.locks with
    // FileShare.None; without this gate one pass's probe handle, held for only the microseconds of its own
    // exclusive open, hands the other a sharing violation that reads as a false "alive" — silently dropping
    // a genuine recovery candidate. A leaf lock: neither pass ever takes a per-document gate, so it never
    // nests with _docGates or the close path. (Cross-engine collisions on a shared root are the retry in
    // SessionLock.IsDead's job — a second engine has its own gate — but the single-engine case is here.)
    private readonly Lock _probeGate = new();

    // Test seam: stalls a snapshot at the exact liveness-race point — after the document lookup, before
    // Revisions.Pin() — so a test can interleave a close there deterministically. Null in production.
    internal Action? BeforePinForTests;

    public event Action<StorageHealthChangedEventArgs>? StorageHealthChanged;

    // The same top-level directory ScanAsync walks (parent of every session's own subdirectory) —
    // exposed so EngineRuntime can point a StorageHygiene sweep at exactly the tree this manager itself
    // scans, instead of re-deriving ResolveBaseDirectory's default-path logic a second time.
    internal string RecoveryRoot => _recoveryRoot;

    // Lets StorageHygiene's own StorageHealthChanged (LowDisk, RecoveryNearCap) surface through this
    // manager's public event, so an app-shell subscriber has one signal to listen to instead of two.
    internal void RaiseStorageHealth(StorageHealthChangedEventArgs args) => StorageHealthChanged?.Invoke(args);

    // Runs the hygiene sweep under the same gate the relaunch scan holds. EngineRuntime owns the
    // StorageHygiene instance but drives it through here so this engine's sweep and scan — both on the
    // background lane — can never probe the recovery root's session locks concurrently.
    internal void RunSweepUnderProbeGate(Action sweep)
    {
        lock (_probeGate)
            sweep();
    }

    internal RecoveryManager(EngineRuntime runtime, RecoveryOptions options)
    {
        _runtime = runtime;
        _enabled = options.Enabled;
        _recoveryRoot = ResolveBaseDirectory(options.RecoveryDirectory, runtime.ApplicationName);
        _sessionRoot = Path.Combine(_recoveryRoot, runtime.SessionId);
        if (!_enabled)
            return; // D-MA13: nothing on disk, nothing scheduled; every write below is a no-op
        // Created and locked eagerly (not lazily on first snapshot, unlike the per-document stores below):
        // a session with zero dirty documents must still read as ALIVE for as long as it runs, and
        // ScanAsync's liveness probe (doc 11 §Recovery-on-relaunch flow step 1) has nothing else to check.
        Directory.CreateDirectory(_sessionRoot);
        _sessionLock = Recovery.SessionLock.Acquire(Path.Combine(_sessionRoot, "session.lock"));
        _scheduler = new Recovery.AutosaveScheduler(this, runtime.Documents, options.AutosaveInterval);
        runtime.Documents.Changed += OnDocumentLifecycleChanged;
    }

    internal bool HasAutosaveSchedulerForTests => _scheduler is not null;

    public Task SnapshotNowAsync(DocumentId id, CancellationToken ct = default) => RunBackground(() => SnapshotCore(id), ct);

    // Stamps cleanAtGeneration via the background lane (doc 11: called by SaveAsync on success).
    // Fire-and-forget by design (the public API sketch's `void` return) — a document with no recovery
    // store yet (never autosaved) is a silent no-op, correctly: there is nothing to mark clean.
    public void NotifySaved(DocumentId id, int generation)
    {
        try
        {
            _runtime.Workers.Enqueue(EngineJob.FromAction(JobLane.Background, _ => StampClean(id, generation)));
        }
        catch (ObjectDisposedException)
        {
            // The engine is being disposed, which closed the document: nothing is left to stamp, and the save that
            // calls this has written its file and must not be reported as failed.
        }
    }

    private void StampClean(DocumentId id, int generation)
    {
        if (!_enabled || _closing.ContainsKey(id))
            return;
        object gate = GateFor(id);
        Monitor.Enter(gate);
        try
        {
            if (_closing.ContainsKey(id))
                return; // close won the gate race and removed the store; nothing to stamp
            if (_stores.TryGetValue(id, out var store))
                store.StampClean(generation);
            DiscardSource(id);
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    public int HeadGeneration(DocumentId id) => _stores.TryGetValue(id, out var store) ? store.HeadGeneration : -1;

    // ---- Snapshots in a folder the host owns ---------------------------------------------------------

    // Past this many tile files the next write is a full one, which leaves one file and lets the rest be deleted.
    private const int MaxHostTileFiles = 48;

    private sealed class HostStore(string folder)
    {
        public string Folder { get; } = folder;
        public Recovery.RecoveryStore Store { get; } = Recovery.RecoveryStore.InFolder(folder);
        public DocumentRevision? Last { get; set; } // retained, like _lastSnapshotted
    }

    private readonly ConcurrentDictionary<DocumentId, HostStore> _hostStores = new();

    /// <summary>
    /// Writes an open document as it is now, layers and all, into a folder the host owns: for a host that keeps its
    /// own list of unsaved work instead of this manager's sessions. It works with <see cref="RecoveryOptions.Enabled"/>
    /// off. Only tiles changed since the last write to the same folder are written, off the calling thread, and the
    /// state written before stays readable until the new one is complete, so a process killed halfway loses nothing.
    /// <see cref="OpenSnapshotAsync"/> opens the folder again, in this process or a later one.
    /// </summary>
    /// <returns>False when the document is closed or closing: nothing was written.</returns>
    public Task<bool> WriteSnapshotAsync(DocumentId id, string folder, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        return RunBackground(() => WriteHostSnapshot(id, Path.GetFullPath(folder)), ct);
    }

    /// <summary>Opens what <see cref="WriteSnapshotAsync"/> wrote as a new document, which reads as changed since its last save.</summary>
    /// <exception cref="MalformedFileException">The folder holds no readable snapshot.</exception>
    public Task<Document> OpenSnapshotAsync(string folder, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        return RunBackground(
                async () =>
                {
                    var revision = Recovery
                        .RecoveryStore.InFolder(Path.GetFullPath(folder))
                        .Load(_runtime, out _, out var unknownNodes);
                    return await _runtime.Documents.AdoptRecoveredAsync(revision, unknownNodes).ConfigureAwait(false);
                },
                ct
            )
            .Unwrap();
    }

    private bool WriteHostSnapshot(DocumentId id, string folder)
    {
        if (_closing.ContainsKey(id))
            return false;
        // Waited for, not skipped when busy: the host asked for this state to be on disk.
        object gate = GateFor(id);
        Monitor.Enter(gate);
        try
        {
            if (_closing.ContainsKey(id) || _runtime.Documents.Find(id) is not { } doc)
                return false;
            if (
                !_hostStores.TryGetValue(id, out var host)
                || !string.Equals(host.Folder, folder, StringComparison.OrdinalIgnoreCase)
            )
            {
                host?.Last?.Release();
                _hostStores[id] = host = new HostStore(folder);
            }

            var pinned = doc.Revisions.Pin(); // editing continues while this writes
            try
            {
                if (ReferenceEquals(pinned, host.Last))
                    return true; // the folder holds this state already
                host.Store.WriteSnapshot(
                    pinned,
                    host.Store.TileFileCount > MaxHostTileFiles ? null : host.Last,
                    default,
                    doc.UnknownNodes
                );
                if (!pinned.TryRetain())
                    throw new InvalidOperationException("snapshotted revision was released while this snapshot still held it");
                host.Last?.Release();
                host.Last = pinned;
                host.Store.PruneSuperseded();
                return true;
            }
            finally
            {
                pinned.Release();
            }
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    private void ReleaseHostStore(DocumentId id)
    {
        if (_hostStores.TryRemove(id, out var host))
            host.Last?.Release();
    }

    // ---- Recovery-on-relaunch (doc 11 §Recovery-on-relaunch flow, Task 20) --------------------------

    // Enumerates every OTHER session's dead, dirty document stores. A live session (this one, or a
    // concurrently running instance sharing the same RecoveryDirectory) always fails SessionLock.IsDead
    // on its own session.lock, so scan and the live autosave path never contend for the same directory —
    // no extra exclusion logic is needed to keep the two separate.
    public Task<IReadOnlyList<RecoveryCandidate>> ScanAsync(CancellationToken ct = default) =>
        _enabled
            ? RunBackground<IReadOnlyList<RecoveryCandidate>>(() => ScanCore(ct), ct)
            : Task.FromResult<IReadOnlyList<RecoveryCandidate>>([]);

    /// <summary>
    /// Opens a candidate of <see cref="ScanAsync"/> as a new document, which reads as changed since its last save. The
    /// candidate's data belongs to the document from then on: it is deleted when the document is closed or saved, or
    /// when autosave has written the document anew, and it stays for the next start when neither happened.
    /// </summary>
    /// <param name="id">The candidate.</param>
    /// <param name="progress">Told how far the reading is.</param>
    /// <param name="ct">Cancels the recovery.</param>
    /// <returns>The recovered document, open in the engine's document manager.</returns>
    /// <exception cref="MalformedFileException">The candidate's data cannot be read; it is kept.</exception>
    public Task<Document> RecoverAsync(
        RecoveryCandidateId id,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => RunBackground(() => RecoverCoreAsync(id, progress, ct), ct).Unwrap();

    /// <summary>
    /// Deletes a candidate's data. A candidate that is gone already, because the document recovered from it was
    /// closed, saved or autosaved, needs nothing: the call succeeds.
    /// </summary>
    /// <param name="id">The candidate.</param>
    /// <param name="ct">Cancels the call before anything is deleted.</param>
    /// <returns>A task that ends when the data is deleted.</returns>
    /// <exception cref="InvalidOperationException">Recovery is disabled on this engine.</exception>
    public Task DiscardAsync(RecoveryCandidateId id, CancellationToken ct = default) =>
        RunBackground(() => DiscardCore(id, ct), ct);

    private List<RecoveryCandidate> ScanCore(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var list = new List<RecoveryCandidate>();
        if (!Directory.Exists(_recoveryRoot))
            return list;
        lock (_probeGate)
        {
            foreach (var sessionDir in Directory.EnumerateDirectories(_recoveryRoot))
            {
                if (!Recovery.SessionLock.IsDead(Path.Combine(sessionDir, "session.lock")))
                    continue; // a live session's own directory — never scanned
                foreach (var docDir in Directory.EnumerateDirectories(sessionDir))
                {
                    ct.ThrowIfCancellationRequested();
                    if (TryBuildCandidate(sessionDir, docDir) is { } candidate)
                        list.Add(candidate);
                }
            }
        }
        return list;
    }

    // Defensively parsed (doc 11 §Error handling): RecoveryStore.Probe funnels every corrupt-store shape
    // into RecoveryStoreState.Unreadable rather than throwing, so a bad candidate here never takes the
    // rest of the scan down with it.
    private static RecoveryCandidate? TryBuildCandidate(string sessionDir, string docDir)
    {
        string dirName = Path.GetFileName(docDir);
        if (!Guid.TryParseExact(dirName, "N", out var docGuid))
            return null; // not a recovery-store directory — ignore anything stray

        Recovery.RecoveryStoreProbe probe;
        try
        {
            probe = new Recovery.RecoveryStore(sessionDir, docGuid).Probe();
        }
        catch (IOException) when (!Directory.Exists(docDir))
        {
            return null; // deleted meanwhile: the document recovered from it was closed or saved
        }
        if (probe.State == Recovery.RecoveryStoreState.Clean)
            return null; // no unsaved work at head: hygiene's concern (retention sweep), not recovery's

        return new RecoveryCandidate(
            new RecoveryCandidateId(docGuid),
            // Document.Title/OriginalPath are app-shell (doc 12) concepts; the engine does not track
            // either at this stage, so a recovered candidate always reports the never-saved shape.
            "Untitled",
            null,
            probe.LastSnapshotUtc,
            probe.StoreBytes,
            probe.State == Recovery.RecoveryStoreState.Dirty,
            probe.PreviewPng
        );
    }

    private async Task<Document> RecoverCoreAsync(
        RecoveryCandidateId id,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress(0.0, "Reading recovery store"));
        var store = FindStore(id) ?? throw new InvalidOperationException($"No recovery candidate found for id {id.Value:N}.");
        // warnings has no carrier on this API's shape (doc 11's RecoverAsync returns a bare Document);
        // Load's own defensive parsing already turned any corrupt content into a thrown
        // MalformedFileException before reaching here, so what remains is non-fatal, droppable detail.
        var revision = store.Load(_runtime, out var warnings, out var unknownNodes);
        var doc = await _runtime.Documents.AdoptRecoveredAsync(revision, unknownNodes).ConfigureAwait(false);
        _sources[doc.Id] = new RecoverySource(id, store, warnings.IsEmpty);
        progress?.Report(new OperationProgress(1.0, "Done"));
        return doc;
    }

    private void DiscardCore(RecoveryCandidateId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        FindStore(id)?.Delete();
    }

    // RecoveryCandidateId.Value IS the document's own guid, so resolving a candidate is a filesystem
    // lookup, never a scan-to-scan cache. The liveness re-check guards a (practically impossible) guid
    // collision with a live session's own directory — belt and braces alongside ScanAsync's own filter.
    private Recovery.RecoveryStore? FindStore(RecoveryCandidateId id)
    {
        if (!_enabled)
            throw new InvalidOperationException("Recovery is disabled on this engine.");
        string docDirName = id.Value.ToString("N");
        if (Directory.Exists(_recoveryRoot))
            lock (_probeGate)
            {
                foreach (var sessionDir in Directory.EnumerateDirectories(_recoveryRoot))
                {
                    if (!Directory.Exists(Path.Combine(sessionDir, docDirName)))
                        continue;
                    if (!Recovery.SessionLock.IsDead(Path.Combine(sessionDir, "session.lock")))
                        continue;
                    return new Recovery.RecoveryStore(sessionDir, id.Value);
                }
            }
        return null;
    }

    // Test/save-point hook: drives one scheduler pass synchronously instead of waiting on the real timer.
    internal Task TickAsync(CancellationToken ct = default) => _scheduler?.TickAsync(ct) ?? Task.CompletedTask;

    // Stops the timer (must run before EngineRuntime tears down the worker pool it enqueues onto) and
    // releases every retained revision this manager still holds — normally empty by this point, since
    // each document's own Closed event already released its entry; this is the backstop for anything that
    // was still open at engine shutdown.
    internal void Shutdown()
    {
        _runtime.Documents.Changed -= OnDocumentLifecycleChanged;
        _scheduler?.Dispose();
        var remaining = new List<DocumentId>(_lastSnapshotted.Keys);
        foreach (var id in remaining)
            ReleaseDocumentState(id);
        foreach (var id in _hostStores.Keys)
            ReleaseHostStore(id);
        _sessionLock?.Dispose(); // released last: this session now reads as dead to a later ScanAsync
    }

    // Explicit implementation: satisfies CA1001 (this type owns the disposable _scheduler) without
    // exposing a public Dispose contract that is not part of the doc 11 RecoveryManager surface —
    // EngineRuntime tears this down through the internal Shutdown() above, in its own dispose order.
    void IDisposable.Dispose() => Shutdown();

    private void SnapshotCore(DocumentId id)
    {
        if (!_enabled || _closing.ContainsKey(id))
            return; // off, or closing: never START a snapshot, and never re-create state a close already removed
        object gate = GateFor(id);
        if (!Monitor.TryEnter(gate))
            return; // another snapshot (or a close-triggered release) already owns this document right now
        try
        {
            if (_closing.ContainsKey(id))
                return; // close set the flag and is draining this gate; bail before touching the store

            var doc = _runtime.Documents.Find(id);
            if (doc is null || !doc.History.IsDirty)
                return;

            var store = _stores.GetOrAdd(id, _ => new Recovery.RecoveryStore(_sessionRoot, id.Value));
            BeforePinForTests?.Invoke();
            var pinned = doc.Revisions.Pin(); // editing continues while this snapshot writes
            try
            {
                _lastSnapshotted.TryGetValue(id, out var last);
                byte[] preview = RenderPreview(pinned);
                store.WriteSnapshot(pinned, last, preview, doc.UnknownNodes);

                // Success: retain an EXTRA reference for the next tick's identity check, then release
                // the one it is replacing. Both steps must happen — leaking `last` pins its tiles
                // forever; releasing it before this swap (or skipping the retain) reopens the
                // use-after-free class this store's ownership contract exists to avoid.
                if (!pinned.TryRetain())
                    throw new InvalidOperationException("snapshotted revision was released while this snapshot still held it");
                _lastSnapshotted[id] = pinned;
                last?.Release();
                if (_sources.TryGetValue(id, out var source) && source.Complete)
                    DiscardSource(id);
            }
            catch (Exception ex)
            {
                // Keep the previous generation live (doc 11 §Error handling): current.json still points
                // at the last good snapshot, so a failed tick never regresses recoverability.
                Raise(StorageHealthKind.SnapshotFailed, ex.Message, null);
            }
            finally
            {
                pinned.Release();
            }
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    private byte[] RenderPreview(DocumentRevision revision)
    {
        using var compositor = new Compositor(new LayerTreeCompositeProvider(_runtime.Text), _runtime.Store);
        var sampler = new CompositeSampler(compositor, _runtime.Text);
        return DfpPreview.RenderPng(revision, PreviewMaxEdge, sampler, CancellationToken.None);
    }

    private void OnDocumentLifecycleChanged(object? sender, DocumentLifecycleEventArgs e)
    {
        if (e.Change != DocumentLifecycle.Closed)
            return;
        try
        {
            ReleaseDocumentState(e.Document.Id);
        }
        catch
        {
            // DocumentManager.CloseAsync does not shield this event's invocation (doc 00's shield is on
            // Document.Changed, a different event) — a bug here must not fail the caller's close.
        }
    }

    // Called by DocumentManager.CloseAsync BEFORE doc.CloseAsync() tears the revisions down. Drains any
    // in-flight snapshot for this document the same way Document.CloseAsync drains the RenderDirector
    // before releasing tiles: the snapshot may be stalled between its document lookup and Revisions.Pin(),
    // and at THIS point the current revision is still live, so waiting the snapshot out lets its Pin()
    // resolve against a live revision instead of failing on one the teardown has already released. Marking the document closing first stops any
    // not-yet-started snapshot from re-creating the state released here; a queued-but-unstarted snapshot
    // does not hold the gate, so acquiring it never blocks on work that will not run.
    // discardStore is false when the engine closes a document left open with unsaved work at its own shutdown: nobody
    // decided about that work, so the store stays for the next start to offer.
    internal void PrepareForClose(DocumentId id, bool discardStore)
    {
        _closing[id] = 0;
        object gate = GateFor(id);
        Monitor.Enter(gate);
        try
        {
            if (_stores.TryRemove(id, out var store) && discardStore)
                TryDelete(store);
            if (discardStore)
                DiscardSource(id);
            else
                _sources.TryRemove(id, out _);
            if (_lastSnapshotted.TryRemove(id, out var last))
                last.Release();
            ReleaseHostStore(id);
        }
        finally
        {
            Monitor.Exit(gate);
        }
        _docGates.TryRemove(id, out _);
    }

    // A candidate recovered twice stays as long as another document still stands for it.
    private void DiscardSource(DocumentId id)
    {
        if (_sources.TryRemove(id, out var source) && !_sources.Values.Any(other => other.Id == source.Id))
            TryDelete(source.Store);
    }

    private static void TryDelete(Recovery.RecoveryStore store)
    {
        try
        {
            store.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The close must go on; what is left of the store ages out in the hygiene sweep.
        }
    }

    private void ReleaseDocumentState(DocumentId id)
    {
        _stores.TryRemove(id, out _);
        if (!_docGates.TryRemove(id, out var gate))
        {
            if (_lastSnapshotted.TryRemove(id, out var lastNoGate))
                lastNoGate.Release();
            return;
        }
        // Wait out any snapshot currently reading the retained revision below before releasing it.
        Monitor.Enter(gate);
        try
        {
            if (_lastSnapshotted.TryRemove(id, out var last))
                last.Release();
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    private object GateFor(DocumentId id) => _docGates.GetOrAdd(id, static _ => new object());

    private void Raise(StorageHealthKind kind, string message, string? path) =>
        StorageHealthChanged?.Invoke(new StorageHealthChangedEventArgs(kind, message, path));

    // The env var lets CI/test hosts and portable installs redirect the recovery root without an
    // explicit RecoveryDirectory on every engine; unset, behavior is identical to before this existed.
    private static string ResolveBaseDirectory(string? configured, string applicationName) =>
        configured
        ?? Environment.GetEnvironmentVariable(ApplicationPaths.RecoveryRootVariable(applicationName))
        ?? ApplicationPaths.DefaultRecoveryRoot(applicationName);

    private Task RunBackground(Action action, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runtime.Workers.Enqueue(
            EngineJob.FromAction(
                JobLane.Background,
                _ =>
                {
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        action();
                        tcs.TrySetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        tcs.TrySetCanceled(ct);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                },
                ex => tcs.TrySetException(ex)
            ),
            CancellationToken.None // WorkerPool skips a cancelled entry, and this job alone completes the task
        );
        return tcs.Task;
    }

    private Task<T> RunBackground<T>(Func<T> func, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runtime.Workers.Enqueue(
            EngineJob.FromAction(
                JobLane.Background,
                _ =>
                {
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        tcs.TrySetResult(func());
                    }
                    catch (OperationCanceledException)
                    {
                        tcs.TrySetCanceled(ct);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                },
                ex => tcs.TrySetException(ex)
            ),
            CancellationToken.None // WorkerPool skips a cancelled entry, and this job alone completes the task
        );
        return tcs.Task;
    }
}
