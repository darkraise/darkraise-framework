using System.Collections.Immutable;

namespace Darkraise.Imaging.Formats.Dfp;

// Forward-compat carry for doc 10 §Versioning. A .dfp node whose "kind" a newer writer added has no M1
// LayerNode to model it, so FromManifest omits it from the editable tree (and warns). Doc 10 nonetheless
// promises the node survives a load→edit→save round-trip. This sidecar is that promise: it captures every
// omitted node's verbatim DfpUnknownDto plus its position in the layer tree (the id of the KNOWN group it
// was a child of + its index in that group's original child list), and ToManifest splices those nodes back
// at save time. It rides on the opened Document as an immutable value — edits create new revisions, but the
// file's unknown nodes never change, so one value set at open and carried forward is the whole mechanism.
//
// Scope (M1): an unrecognized node is preserved WHOLESALE as one raw blob — its entire subtree, including
// any children (known or unknown) nested inside it, travels inside its Raw JSON and is not individually
// lifted into the editable tree. Only unknown nodes sitting directly among a KNOWN group's children are
// tracked here for position-accurate re-insertion; that covers the common forward-compat case (a new leaf
// node kind, e.g. a future adjustment/filter). A referenced pixel surface an unknown node points at is NOT
// carried (the editable revision never loads it into the tile map) — parameter-only unknown nodes round-trip
// fully, an unknown node introducing a new raster surface loses those pixels. Full generality (individually
// editable children under an unknown parent; unknown-surface pixel carry) is deferred past M1.
/// <summary>What a file holds that this version does not know, kept for the next save.</summary>
public sealed record DfpUnknownNodeSidecar
{
    /// <summary>Nothing.</summary>
    public static readonly DfpUnknownNodeSidecar Empty = new();

    private readonly ImmutableArray<DfpUnknownNodeEntry> _entries = [];

    // Normalize default→empty so a sidecar constructed without entries is safely enumerable (mirrors the
    // manifest DTO graph's default-array handling).
    /// <summary>The unknown layers with their places.</summary>
    public ImmutableArray<DfpUnknownNodeEntry> Entries
    {
        get => _entries;
        init => _entries = value.IsDefault ? [] : value;
    }

    // A develop section the load could not MATERIALISE, carried for exactly the reason the nodes above
    // are: this build cannot model it, and dropping it on the next save would delete the only copy of a
    // newer version's develop recipe -- for a raw source, the link to the negative itself. Set when
    // FromManifest declines to build a DevelopState (a source kind this version cannot read, a develop
    // schema newer than it understands, a source surface the container does not carry, parameters it
    // cannot parse); ToManifest re-emits it verbatim whenever the revision carries no develop state of
    // its own. A revision that DOES carry one has been re-developed since, so the live state wins and
    // this is correctly discarded.
    /// <summary>How the base layer was developed, when this version cannot read it.</summary>
    public DfpDevelopDto? PreservedDevelop { get; init; }

    // The unknown fields of the known parts, put back beside what a save writes of them.
    internal DfpForeignFields? ForeignFields { get; init; }

    /// <summary>Whether there is nothing to keep.</summary>
    public bool IsEmpty => Entries.IsEmpty && PreservedDevelop is null && ForeignFields is null;
}

// One preserved unknown node. ParentId is the id of the known group whose child list held it; Index is its
// position in that group's ORIGINAL (known+unknown interleaved) child list, used to re-insert it at save.
// Node carries the raw JSON that DfpNodeDtoConverter round-trips byte-for-identity.
/// <summary>An unknown layer with its place.</summary>
/// <param name="ParentId">The group that held it.</param>
/// <param name="Index">Its place in the group.</param>
/// <param name="Node">The layer.</param>
public sealed record DfpUnknownNodeEntry(uint ParentId, int Index, DfpUnknownDto Node);
