using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging;

// The hybrid undo log (doc 11 §Undo log, D13): a linear list of entries plus a cursor. Each entry
// anchors its post-state DocumentRevision (O(1) undo/redo is anchor republication through the
// document's single-writer queue) and carries the raster edit's TileDeltaBundle (the D13 pre-images,
// captured free by COW; the accounting + dirty-region unit). Index -1 is the floor: the initial revision
// until the oldest entry is dropped, then that entry's post-state. All mutations run on the document
// queue; readers (Snapshot/CanUndo/CanRedo) take _gate so a concurrent read never tears.
//
// doc 11 §Budget participation & the ≥200-step guarantee: the log registers with the MemoryManager as
// participant "undo" at tier UndoLog and implements IEvictionHandler. Under pressure it first spills
// the oldest entries' uniquely-retained Before pre-images to scratch (TrySpill — anchors stay retained,
// entries stay fully undoable, un-spill is the pool's on-demand Lease path), and only as a last resort
// drops oldest entries entirely (TryRelease), never below MinUndoDepth.
public sealed class HistoryLog : IHistoryRecorder, IEvictionHandler
{
    private sealed class HistoryEntry(
        HistoryEntryId id,
        string displayName,
        HistoryEntryKind kind,
        DocumentRevision anchor,
        TileDeltaBundle deltas,
        DocumentCommand? command,
        DateTime timestampUtc,
        long costBytes,
        RectI dirtyRegion
    )
    {
        public HistoryEntryId Id { get; } = id;
        public string DisplayName { get; } = displayName;
        public HistoryEntryKind Kind { get; } = kind;
        public DocumentRevision Anchor { get; } = anchor;
        public TileDeltaBundle Deltas { get; } = deltas;
        public DocumentCommand? Command { get; } = command;
        public DateTime TimestampUtc { get; } = timestampUtc;
        public long CostBytes { get; } = costBytes;
        public RectI DirtyRegion { get; } = dirtyRegion;
        public bool Spilled { get; set; }

        // The recorded canvas-space region is the correct one; fall back to the bundle's surface-local
        // derivation only if it was somehow empty (no observed path produces that today).
        public RectI RepublishDirtyRegion => DirtyRegion.IsEmpty ? Deltas.DirtyRegion : DirtyRegion;
    }

    private readonly Document _doc;
    private readonly Lock _gate = new();

    // Index -1: the state the oldest entry undoes to. It starts as the initial revision; when the oldest
    // entry is dropped, that entry's anchor replaces it, so undo never skips back over dropped steps.
    // _floorId is the dropped entry's id (null while the floor is still the initial state), which lets
    // the saved marker be compared at the floor the same way as at an entry.
    private DocumentRevision _floorAnchor;
    private HistoryEntryId? _floorId;
    private readonly List<HistoryEntry> _entries = new();
    private int _cursor = -1; // -1 = the floor
    private ulong _nextId = 1;
    private bool _disposed;

    // doc 11 §Budget participation. Registered with the MemoryManager as "undo" (tier UndoLog); the
    // registration is disposed on teardown so a closed document stops receiving eviction callbacks.
    private readonly MemoryManager _memory;
    private readonly EngineDiagnostics _diagnostics;
    private readonly UndoSpillStore _spill;
    private readonly IDisposable _registration;

    // Bytes charged to the undo log: _residentBytes are the buffer-backed Before pre-images still in
    // RAM, _spilledBytes those pushed to scratch. Their sum is a part of MemoryStatus.UndoBytes; both
    // are surfaced through HistorySnapshot. Guarded by _gate (mutated only under it).
    private long _residentBytes;
    private long _spilledBytes;
    private long _publishedBytes;

    // doc 11 policy knobs. UndoResidentShare is the target ceiling on resident undo bytes (reserved for
    // proactive spill; the landed MemoryManager eviction is target-driven, so it is not consulted on the
    // callback path). MinUndoDepth floors how far TryRelease may shrink the tail.
    public double UndoResidentShare { get; set; } = 0.25;
    public int MinUndoDepth { get; set; } = 10;

    // doc 11 §Step grouping mechanism 3. OpenGroup/SetDisplayName/Dispose are called from user code on
    // any thread; Record/DoUndo/DoRedo run on the document queue. _gate is the single lock that makes
    // _openGroup and _entries consistent across both call paths (the Stage-2/14 lock precedent) — no
    // separate queue hop is introduced for the scope's open/close bookkeeping itself.
    private HistoryGroupScope? _openGroup;

    // doc 11 §Saved marker: the id of the state that matches the file, null for the initial state
    // (fresh/never-saved). It is never cleared when its entry leaves the log: ids are not reused, so a
    // marker that names neither a live entry nor the floor equals no position and the document reads
    // dirty everywhere, while a marker whose entry became the floor still reads clean there.
    private HistoryEntryId? _savedEntryId;

    // doc 11 §Recovery-on-relaunch flow (Task 20): a document materialized from a recovery store was
    // never actually saved to the state it holds, even though it starts with zero history entries (cursor
    // == base state, same as a truly fresh document) — the cursor/saved-marker comparison alone cannot
    // distinguish the two. Cleared by either MarkSaved overload, since a real save resolves exactly the
    // condition this flag reports.
    private bool _recoveredDirty;

    public int Capacity { get; set; } = 1000;

    public bool CanUndo
    {
        get
        {
            lock (_gate)
                return CanUndoUnlocked;
        }
    }

    public bool CanRedo
    {
        get
        {
            lock (_gate)
                return CanRedoUnlocked;
        }
    }

    // doc 11 §Saved marker: null when the marker was never set at the current cursor's ancestry, or
    // when it pointed at an entry that later left the log (tail eviction, capacity trim, or redo-tail
    // truncation/group coalescing) — "no longer reachable through history" per the doc's dirty rule.
    public HistoryEntryId? SavedEntryId
    {
        get
        {
            lock (_gate)
                return _savedEntryId is { } id && ContainsEntryUnlocked(id) ? id : null;
        }
    }

    // cursor ≠ saved marker. The initial state (_cursor == -1, nothing dropped) with no MarkSaved call
    // compares null == null, i.e. NOT dirty — a fresh document reads as saved until its first edit
    // (controller amendment 4).
    public bool IsDirty
    {
        get
        {
            lock (_gate)
                return _recoveredDirty || CurrentStateIdUnlocked != _savedEntryId;
        }
    }

    public event EventHandler<HistoryChangedEventArgs>? Changed;

    internal HistoryLog(Document doc, bool recoveredDirty = false)
    {
        _doc = doc;
        _memory = doc.Runtime.Memory;
        _diagnostics = doc.Runtime.Diagnostics;
        _spill = new UndoSpillStore(doc.Runtime.Store.Pool);
        // Pin the initial revision as the -1 anchor via the sanctioned protocol (TryRetain, never an
        // unconditional Retain). Fresh from construction it carries only the publishing reference, so
        // this cannot observe zero.
        _floorAnchor = doc.Revisions.Current;
        if (!_floorAnchor.TryRetain())
            throw new InvalidOperationException("initial revision already released");
        _registration = _memory.Register("undo", this, EvictionTier.UndoLog);
        _recoveredDirty = recoveredDirty;
    }

    // An open group scope blocks undo/redo: its trailing records are not yet coalesced, so "the entry
    // at the cursor" is not yet the group's final shape (see DoUndo/DoRedo's more specific rejection).
    private bool CanUndoUnlocked => _cursor >= 0 && _openGroup is null;
    private bool CanRedoUnlocked => _cursor < _entries.Count - 1 && _openGroup is null;

    private HistoryEntryId? CurrentStateIdUnlocked => _cursor < 0 ? _floorId : _entries[_cursor].Id;

    private bool ContainsEntryUnlocked(HistoryEntryId id)
    {
        for (int i = 0; i < _entries.Count; i++)
            if (_entries[i].Id == id)
                return true;
        return false;
    }

    void IHistoryRecorder.Record(in HistoryRecord r)
    {
        lock (_gate)
        {
            // Truncate the redo tail (linear history): drop from the end down to just above the cursor.
            for (int i = _entries.Count - 1; i > _cursor; i--)
                DropEntryUnlocked(i);
            // Anchor the post-state. History holds its own reference, independent of the chain's
            // publishing reference, so redo can republish it after the chain has moved on.
            if (!r.After.TryRetain())
                throw new InvalidOperationException("history anchor already released");
            var entry = new HistoryEntry(
                new HistoryEntryId(_nextId++),
                r.DisplayName,
                r.Kind,
                r.After,
                r.Deltas,
                r.Command,
                DateTime.UtcNow,
                r.Deltas.UniqueBytes,
                r.DirtyRegion
            );
            _entries.Add(entry);
            _cursor = _entries.Count - 1;
            Charge(entry);
            TrimToCapacityUnlocked();
            PublishUndoBytes();
        }
        RaiseChanged();
    }

    public Task<CommandResult> UndoAsync(CancellationToken ct = default) => _doc.RunHistoryActionAsync(DoUndo, ct);

    public Task<CommandResult> RedoAsync(CancellationToken ct = default) => _doc.RunHistoryActionAsync(DoRedo, ct);

    // doc 11 §History panel feed & jump. Multi-step undo/redo in ONE write-gate acquisition: the target
    // anchor is published once (O(1) state change, same RepublishAnchor path as DoUndo/DoRedo), never
    // via N sequential single-step republishes. The Changed dirty region is the UNION of every traversed
    // entry's RepublishDirtyRegion — spanning [cursor+1, target] on a forward jump (the entries being
    // redone) or [target+1, cursor] on a backward jump (the entries being undone) — so a panel click on
    // an entry 50 steps away recomposites only the union of what actually changed, not the whole canvas
    // (unless RepublishAnchor's own empty-region fallback kicks in, same as every other publish path).
    public Task<CommandResult> JumpToAsync(HistoryEntryId id, CancellationToken ct = default) =>
        _doc.RunHistoryActionAsync(() => DoJump(id), ct);

    // doc 11 §Step grouping mechanism 3. Record() is untouched by grouping — every ExecuteAsync commit
    // inside the bracket appends its own entry exactly as it would outside one. CloseGroup retroactively
    // folds the tail range [StartIndex, count) into one entry when the outermost scope disposes, so
    // this method only needs to snapshot where that range starts.
    public HistoryGroupScope OpenGroup(string displayName)
    {
        lock (_gate)
        {
            // Nested opens return the SAME instance (Depth counts them): the inner Dispose is a no-op
            // until the outermost one runs, which is exactly "nested scopes flatten into the outermost."
            // _cursor + 1, NOT _entries.Count: Record() truncates any redo tail before it appends, so if
            // the cursor is not already at the tail (the user undid at least once), the first in-group
            // entry lands at _cursor + 1, below a naively-captured _entries.Count. Using _cursor + 1
            // matches both cases (it equals _entries.Count when there is no redo tail to truncate).
            _openGroup ??= new HistoryGroupScope(this, displayName, _cursor + 1);
            _openGroup.Depth++;
            return _openGroup;
        }
    }

    internal void CloseGroup(HistoryGroupScope scope, string name)
    {
        lock (_gate)
        {
            // A stale/foreign scope object (e.g. a double-Dispose after the outermost already closed
            // and a new group opened) must never touch a DIFFERENT scope's state.
            if (!ReferenceEquals(_openGroup, scope))
                return;
            if (--scope.Depth > 0)
                return; // inner scope: keep collecting under the outer one
            // More than one record landed since the scope opened: fold them into one. Exactly one
            // record (or zero — an abandoned scope) needs no coalescing; it is already the final shape.
            // Counted by the cursor: the list can hold a redo tail that was there before the scope.
            if (_cursor > scope.StartIndex)
                CoalesceFromUnlocked(scope.StartIndex, name);
            _openGroup = null;
            // Trimming was deferred (see TrimToCapacityUnlocked) for every Record() while this scope
            // was open, so catch up now that the group's own range is settled. Skip when the cursor sits
            // below the list tail from a pre-existing redo tail — trimming there would violate
            // TrimToCapacityUnlocked's "index 0 is never the published entry" assumption (scope abandoned
            // or group coalesced below tail).
            if (_cursor == _entries.Count - 1)
                TrimToCapacityUnlocked();
            PublishUndoBytes();
        }
        RaiseChanged();
    }

    // Folds _entries[startIndex..] into one Group entry: the LAST record's anchor becomes the merged
    // entry's anchor (its tree already reaches every tile the group touched, via COW); every OTHER
    // grouped anchor is released exactly once (it was TryRetain'd at record time in Record() and would
    // otherwise leak — the Stage-3 C1 exactly-once-release class). Every grouped bundle's TileDeltaSets
    // are transplanted (not disposed) into one merged bundle, so their D13 pre-image pool charges carry
    // over unchanged instead of being released early and re-charged.
    private void CoalesceFromUnlocked(int startIndex, string name)
    {
        int count = _entries.Count - startIndex;
        var grouped = new HistoryEntry[count];
        for (int i = 0; i < count; i++)
            grouped[i] = _entries[startIndex + i];
        _entries.RemoveRange(startIndex, count);

        var sets = new List<TileDeltaSet>();
        RectI dirty = default;
        for (int i = 0; i < count; i++)
        {
            var e = grouped[i];
            if (i < count - 1)
                e.Anchor.Release();
            // The grouped entries' pre-image bytes carry over into the merged bundle unchanged (their
            // sets are transplanted, not disposed), so uncharge each here and re-charge the merged entry
            // below — a net-zero move that keeps the running total exact.
            Uncharge(e);
            sets.AddRange(e.Deltas.Sets);
            dirty = RectI.Union(dirty, e.DirtyRegion);
        }
        var last = grouped[count - 1];
        var mergedBundle = new TileDeltaBundle(sets.ToArray());
        var entry = new HistoryEntry(
            new HistoryEntryId(_nextId++),
            name,
            HistoryEntryKind.Group,
            last.Anchor, // ownership transfers here; already retained, no new TryRetain needed
            mergedBundle,
            null,
            DateTime.UtcNow,
            mergedBundle.UniqueBytes,
            dirty
        );
        _entries.Add(entry);
        _cursor = _entries.Count - 1;
        Charge(entry);
    }

    // doc 11 §Saved marker. The cursor-relative form: the caller marks the state at the current cursor
    // as saved. Correct only when the cursor cannot move under the caller — i.e. the caller runs on the
    // document queue (RevertToSavedCommand on commit, since post-revert state equals the file). Guarded
    // by the same _gate as every other mutation here, which is the "runs safely with the document queue"
    // discipline this class already uses for Record/DoUndo/DoRedo — MarkSaved's public shape is
    // synchronous void (doc 11 API sketch), so it does not itself hop onto the write queue.
    public void MarkSaved()
    {
        lock (_gate)
        {
            _savedEntryId = CurrentStateIdUnlocked;
            _recoveredDirty = false; // a recovered document's forced-dirty state resolves on its first save
        }
        RaiseChanged();
    }

    // The revision-keyed form for the background save path (doc 10's SaveAsync), which pins a revision
    // and writes it off the document queue WITHOUT the write gate. The marker must identify the entry
    // whose post-state was actually serialized, located by REFERENCE identity of that pinned revision —
    // never by the live cursor, which concurrent edits advance while the write is in flight. Keying off
    // the cursor would mark a later entry as saved and read the edits committed during the write as clean
    // (data loss). A save of the floor state matches the floor anchor (marker = the floor's id, which is
    // null while the floor is still the initial state).
    // If nothing matches — the pinned revision was trimmed out of the log mid-save, or it is a volatile
    // preview that never entered history — the marker is left untouched so the document stays dirty: a
    // spurious re-save prompt is safe, a silent-clean is not. The entry-list scan is race-free from a
    // foreign thread because it runs under _gate, the same lock Record/undo/redo take.
    public void MarkSaved(DocumentRevision saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        bool marked = false;
        lock (_gate)
        {
            if (ReferenceEquals(saved, _floorAnchor))
            {
                _savedEntryId = _floorId;
                marked = true;
            }
            else
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (ReferenceEquals(_entries[i].Anchor, saved))
                    {
                        _savedEntryId = _entries[i].Id;
                        marked = true;
                        break;
                    }
                }
            }
            if (marked)
                _recoveredDirty = false; // this save resolves the forced-dirty state too
        }
        if (marked)
            RaiseChanged();
    }

    private CommandResult DoUndo()
    {
        DocumentRevision anchor;
        RectI dirty;
        lock (_gate)
        {
            // Distinct failure code from "nothing to undo": the scope's trailing records are not yet
            // folded into their final entry, so there is no well-defined undo target while it is open.
            if (_openGroup is not null)
                return CommandResult.Fail(new CommandFailure("HistoryGroupOpen", "Cannot undo while a history group is open."));
            if (!CanUndoUnlocked)
                return CommandResult.Fail(new CommandFailure("NoUndo", "Nothing to undo."));
            dirty = _entries[_cursor].RepublishDirtyRegion; // the entry being undone
            _cursor--;
            anchor = _cursor < 0 ? _floorAnchor : _entries[_cursor].Anchor;
            PublishUndoBytes(); // cursor move does not change the charged total, but stays reported
        }
        _doc.RepublishAnchor(anchor, dirty);
        RaiseChanged();
        return CommandResult.Ok();
    }

    private CommandResult DoRedo()
    {
        DocumentRevision anchor;
        RectI dirty;
        lock (_gate)
        {
            if (_openGroup is not null)
                return CommandResult.Fail(new CommandFailure("HistoryGroupOpen", "Cannot redo while a history group is open."));
            if (!CanRedoUnlocked)
                return CommandResult.Fail(new CommandFailure("NoRedo", "Nothing to redo."));
            _cursor++;
            anchor = _entries[_cursor].Anchor;
            dirty = _entries[_cursor].RepublishDirtyRegion;
            PublishUndoBytes(); // cursor move does not change the charged total, but stays reported
        }
        _doc.RepublishAnchor(anchor, dirty);
        RaiseChanged();
        return CommandResult.Ok();
    }

    // doc 11 §History panel feed & jump. Un-spilling a jump target is nothing extra to do here: the
    // spilled Before pre-images stay pinned by the entry's anchor exactly as they do across undo/redo
    // (UndoSpillStore's on-demand path — the first tile Lease after republish reads scratch back), so a
    // jump landing below (or crossing) spilled entries needs only the same anchor republish as any other
    // jump target.
    private CommandResult DoJump(HistoryEntryId id)
    {
        DocumentRevision anchor;
        RectI dirty;
        lock (_gate)
        {
            if (_openGroup is not null)
                return CommandResult.Fail(new CommandFailure("HistoryGroupOpen", "Cannot jump while a history group is open."));
            int target = -1;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Id == id)
                {
                    target = i;
                    break;
                }
            }
            if (target < 0)
                return CommandResult.Fail(new CommandFailure("UnknownHistoryEntry", "History entry not found."));
            if (target == _cursor)
                return CommandResult.Ok(); // already there: no state change, no republish, no event

            dirty = default;
            if (target > _cursor)
                for (int i = _cursor + 1; i <= target; i++) // entries being redone
                    dirty = RectI.Union(dirty, _entries[i].RepublishDirtyRegion);
            else
                for (int i = target + 1; i <= _cursor; i++) // entries being undone
                    dirty = RectI.Union(dirty, _entries[i].RepublishDirtyRegion);

            _cursor = target;
            anchor = _cursor < 0 ? _floorAnchor : _entries[_cursor].Anchor;
            PublishUndoBytes(); // cursor move does not change the charged total, but stays reported
        }
        _doc.RepublishAnchor(anchor, dirty);
        RaiseChanged();
        return CommandResult.Ok();
    }

    public HistorySnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                var builder = ImmutableArray.CreateBuilder<HistoryEntryInfo>(_entries.Count);
                for (int i = 0; i < _entries.Count; i++)
                {
                    var e = _entries[i];
                    builder.Add(new HistoryEntryInfo(e.Id, e.DisplayName, e.Kind, e.TimestampUtc, e.CostBytes, e.Spilled));
                }
                return new HistorySnapshot(builder.MoveToImmutable(), _cursor, _residentBytes, _spilledBytes);
            }
        }
    }

    private void DropEntryUnlocked(int index)
    {
        var e = _entries[index];
        _entries.RemoveAt(index);
        Uncharge(e); // drop its byte charge before releasing (spilled ⇒ scratch, else ⇒ resident)
        e.Anchor.Release(); // release the anchor pin exactly once
        e.Deltas.Dispose(); // dispose the bundle → disposes its TileDeltaSets → frees the pre-images
    }

    // Drops index 0 and makes its post-state the floor. The entry's anchor is handed over, not released
    // (it is already retained, so no new TryRetain), and the floor it replaces is released exactly once.
    // Callers shift the cursor.
    private void DropOldestToFloorUnlocked()
    {
        var e = _entries[0];
        _entries.RemoveAt(0);
        Uncharge(e);
        _floorAnchor.Release();
        _floorAnchor = e.Anchor;
        _floorId = e.Id;
        e.Deltas.Dispose();
    }

    // doc 11 §Budget participation. A new entry starts fully resident; every entry that leaves the log
    // (trim, coalesce, evict) is uncharged from whichever bucket currently holds it. Callers hold _gate
    // and call PublishUndoBytes once the batch settles.
    private void Charge(HistoryEntry e) => _residentBytes += e.CostBytes;

    private void Uncharge(HistoryEntry e)
    {
        if (e.Spilled)
            _spilledBytes -= e.CostBytes;
        else
            _residentBytes -= e.CostBytes;
    }

    // The engine's figure is the sum over its documents, so each log adds only its own change.
    private void PublishUndoBytes()
    {
        long total = _residentBytes + _spilledBytes;
        _memory.AddUndoBytes(total - _publishedBytes);
        _publishedBytes = total;
    }

    // doc 11 §Budget participation, tier UndoLog first pass: push the oldest entries' uniquely-retained
    // Before pre-images to scratch (cold by definition), freeing their resident bytes while the anchor
    // keeps them undoable. Un-spill is on demand — a later undo/redo/jump republishes the anchor and the
    // first Lease of a spilled tile reads it back. The whole loop runs under _gate, which is the single
    // lock serializing this eviction callback against Record/DoUndo/coalesce/trim (the same discipline
    // the rest of the class uses). Returns the RAM actually reclaimed for the MemoryManager's tally.
    long IEvictionHandler.TrySpill(long targetBytes)
    {
        long freed = 0;
        lock (_gate)
        {
            for (int i = 0; i < _entries.Count && freed < targetBytes; i++)
            {
                var entry = _entries[i];
                if (entry.Spilled || entry.CostBytes == 0)
                    continue; // already on disk, or a zero-cost (uniform/structural) entry
                long entryFreed;
                try
                {
                    entryFreed = _spill.Spill(entry.Deltas);
                }
                catch (ScratchStorageException)
                {
                    // Scratch is dead/frozen: nothing more can spill. Drop oldest entries as the last
                    // resort so the callback still reclaims RAM (doc 11 §Error handling) — never a crash.
                    freed += DropOldestUnderPressureUnlocked(targetBytes - freed);
                    break;
                }
                entry.Spilled = true;
                _residentBytes -= entry.CostBytes;
                _spilledBytes += entry.CostBytes;
                freed += entryFreed;
            }
            PublishUndoBytes();
        }
        return freed;
    }

    // doc 11 §Budget participation, tier UndoLog second pass: the last resort after derived-cache
    // release and spill. Drops oldest entries entirely, never below MinUndoDepth.
    long IEvictionHandler.TryRelease(long targetBytes)
    {
        long freed;
        lock (_gate)
        {
            freed = DropOldestUnderPressureUnlocked(targetBytes);
            PublishUndoBytes();
        }
        return freed;
    }

    // Drop oldest entries whole (anchor release frees their unique buffers) until the target is met or a
    // floor is hit: never below MinUndoDepth, never while a group is open, and never index 0 when it is
    // the published entry or sits under a redo tail (_cursor must be above it — the same invariant
    // TrimToCapacityUnlocked relies on). Records the depth loss in diagnostics (doc 11 §Error handling).
    private long DropOldestUnderPressureUnlocked(long targetBytes)
    {
        long freed = 0;
        while (_entries.Count > MinUndoDepth && _cursor >= 1 && _openGroup is null && freed < targetBytes)
        {
            var entry = _entries[0];
            long reclaimed = entry.Spilled ? 0 : entry.CostBytes; // spilled bytes are on disk, not RAM
            DropOldestToFloorUnlocked();
            _cursor--;
            _diagnostics.AddUndoEntriesDropped(1);
            freed += reclaimed;
        }
        return freed;
    }

    private void TrimToCapacityUnlocked()
    {
        // Deferred while a group scope is open: dropping index 0 mid-group would shift the entries the
        // open scope's StartIndex points at (the same absolute-index-drift class as the OpenGroup fix
        // above), silently corrupting the pending coalesce range. CloseGroup re-invokes this once the
        // group's own range has settled, after its StartIndex is no longer in use.
        if (_openGroup is not null)
            return;
        int cap = Capacity < 1 ? 1 : Capacity;
        // Trimming happens only after an append (or from CloseGroup, guarded to the same effect), so the
        // cursor is at the tail: dropping index 0 (the oldest) never drops the current revision, and
        // shifting the cursor down keeps it aligned.
        while (_entries.Count > cap)
        {
            DropOldestToFloorUnlocked();
            _cursor--;
        }
    }

    private void RaiseChanged()
    {
        var handler = Changed;
        if (handler is null)
            return;
        var snapshot = Snapshot;
        try
        {
            handler(this, new HistoryChangedEventArgs(snapshot));
        }
        catch
        {
            // engine-thread event handlers must not break a history operation (doc 00)
        }
    }

    // Called by Document teardown on the drained write gate: release every anchor and dispose every
    // bundle so the pool returns to baseline (the Stage-3 C1 close-path leak class).
    internal void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            // Stop eviction callbacks before teardown; a call already parked on _gate observes the
            // cleared list and no-ops (MemoryManager releases its own gate before invoking handlers, so
            // this nested unregister cannot deadlock).
            _registration.Dispose();
            for (int i = 0; i < _entries.Count; i++)
            {
                _entries[i].Anchor.Release();
                // Disposing a spilled bundle releases its Before pre-images; on the final release the
                // pool frees each tile's scratch slot, so no spill file bytes are left behind.
                _entries[i].Deltas.Dispose();
            }
            _entries.Clear();
            _cursor = -1;
            _residentBytes = 0;
            _spilledBytes = 0;
            PublishUndoBytes();
            _floorAnchor.Release();
        }
    }
}
