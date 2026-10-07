using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Documents;

public sealed partial class Document
{
    // Forward-compat carry from a .dfp opened with unknown-kind nodes (doc 10 §Versioning). The .dfp reader
    // (Task 10) sets this once at open from IDocumentSerializer.FromManifest's captured sidecar; it is never
    // mutated afterwards. That immutability is the point: editing produces new revisions, but the FILE's
    // unknown nodes do not change, so a single set-at-open value survives every edit and is read back by the
    // save path (Task 11) — ToManifest(CurrentRevision, collector, UnknownNodes) — to re-emit them at their
    // recorded tree positions. Null for a document not opened from a .dfp (e.g. New, or a flattened WIC open)
    // and for a .dfp with no unknown nodes.
    internal DfpUnknownNodeSidecar? UnknownNodes { get; }

    /// <summary>
    /// The <c>sourceFingerprint</c> the .dfp this document was opened from carried (modder-adoption spec
    /// D-MA6), or null for a document opened from anything else. File provenance, not document state: set
    /// once at open, never part of a revision, never undone, and unchanged by a later save of this
    /// document (the file that save writes carries whatever that save's callback returned).
    /// </summary>
    public string? SourceFingerprint { get; }
}
