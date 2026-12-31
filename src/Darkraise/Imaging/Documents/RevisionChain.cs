namespace Darkraise.Imaging.Documents;

internal sealed class RevisionChain
{
    private DocumentRevision _current;
    private long _nextId;
    private long _contentVersion;
    private int _nextLayerId; // 0 is the root; per-document, deterministic, no global static
    private ulong _selectionVersion;
    private volatile bool _closed;

    // `takenIdFloor` covers ids that are TAKEN but absent from the live tree, so a scan of revision0
    // cannot see them: a .dfp's preserved unknown nodes are dropped from the editable tree yet keep their
    // ids, because the sidecar splices them back at save (doc 10 §Versioning). Seeding above them is what
    // stops a later edit from minting a colliding id. Saturating at int.MaxValue keeps a hostile file's
    // id from wrapping the allocator negative — ids arrive from untrusted manifest input.
    public RevisionChain(DocumentRevision revision0, uint takenIdFloor = 0)
    {
        _current = revision0;
        _nextId = revision0.Id.Value + 1;
        _contentVersion = revision0.ContentVersion;
        _selectionVersion = revision0.Selection.Active.Version;
        uint highest = Math.Max(HighestLayerId(revision0.Root), takenIdFloor);
        _nextLayerId = (int)Math.Min(highest, (uint)int.MaxValue); // first NextLayerId() = highest + 1
    }

    public DocumentRevision Current => Volatile.Read(ref _current);

    public RevisionId NextId() => new(Interlocked.Increment(ref _nextId) - 1);

    public long NextContentVersion() => Interlocked.Increment(ref _contentVersion);

    // Per document and never reset, so no two masks the document ever shows share a number: the editor's ants are
    // cached on the number alone, and one that restarted after a deselect could hand a new mask the old outline.
    public ulong NextSelectionVersion() => Interlocked.Increment(ref _selectionVersion);

    public LayerId NextLayerId() => new((uint)Interlocked.Increment(ref _nextLayerId));

    private static uint HighestLayerId(LayerNode node)
    {
        uint max = node.Id.Value;
        if (node is GroupLayer g)
            foreach (var c in g.Children)
                max = Math.Max(max, HighestLayerId(c));
        return max;
    }

    public DocumentRevision Publish(DocumentRevision next)
    {
        var previous = Interlocked.Exchange(ref _current, next);
        previous.Release(); // drop the old publishing reference
        return next;
    }

    // Swap the current-for-display revision WITHOUT appending an undo entry (doc 00 §Two-tier model):
    // used for live scrub previews and to restore the pinned baseline on commit/cancel. Unlike Publish
    // (which adopts the caller's created-list reference), this takes the chain's OWN reference via
    // TryRetain — the volatile-preview path then releases every created revision unconditionally,
    // leaving exactly the chain's ref. The caller must keep a live reference to `revision` (a session
    // pin or a fresh created revision), so TryRetain cannot observe zero.
    public void PublishVolatile(DocumentRevision revision)
    {
        // Self-publish guard: republishing the already-current revision (commit with no preview shown,
        // or an idempotent re-publish) would Exchange it for itself and then Release it — dropping the
        // live publishing reference toward zero and freeing the tree out from under the document.
        if (ReferenceEquals(Volatile.Read(ref _current), revision))
            return;
        if (!revision.TryRetain())
            throw new InvalidOperationException("PublishVolatile target has already been released to zero");
        var previous = Interlocked.Exchange(ref _current, revision);
        previous.Release(); // drop the previously-current publishing reference
    }

    // Progress is guaranteed: Publish's Interlocked.Exchange (barrier) is sequenced before
    // previous.Release() (barrier), so a reader that observes c's refcount hit zero will also
    // observe the advanced _current on reload — the retry never spins on the same dead revision.
    //
    // The one release with no Publish behind it is Close's, after which the refcount stays at zero: Close sets
    // _closed before that release, so the reload that follows a failed retain sees it. A closed chain refuses even
    // while something else still holds its last revision, so the answer does not depend on who that is.
    /// <exception cref="ObjectDisposedException">The document is closed.</exception>
    public DocumentRevision Pin()
    {
        while (true)
        {
            if (_closed)
                throw new ObjectDisposedException(nameof(Document), "The document is closed.");
            var c = Current;
            if (!c.TryRetain())
                continue; // c hit zero concurrently; reload Current — must not resurrect a freed revision
            if (ReferenceEquals(c, Current))
                return c; // won the race: c is still current
            c.Release(); // superseded mid-pin; retry
        }
    }

    // Drops the publishing reference, once. The caller holds the document's write gate, so no Publish runs beside it.
    public void Close()
    {
        _closed = true;
        Current.Release();
    }
}
