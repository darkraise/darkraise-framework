using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging;

public readonly record struct HistoryEntryId(ulong Value);

public enum HistoryEntryKind : byte
{
    Raster,
    Structural,
    Session,
    Group,
    Revert,
}

public sealed record HistoryEntryInfo(
    HistoryEntryId Id,
    string DisplayName,
    HistoryEntryKind Kind,
    DateTime TimestampUtc,
    long CostBytes,
    bool IsSpilled
);

public sealed record HistorySnapshot(
    ImmutableArray<HistoryEntryInfo> Entries,
    int CurrentIndex,
    long ResidentBytes,
    long SpilledBytes
);

public sealed class HistoryChangedEventArgs(HistorySnapshot snapshot) : EventArgs
{
    public HistorySnapshot Snapshot { get; } = snapshot;
}

// Recording contract — called by the command executor (Document.ExecuteAsync) on the document's
// single-writer queue at commit time.
internal interface IHistoryRecorder
{
    void Record(in HistoryRecord record);
}

internal readonly record struct HistoryRecord(
    string DisplayName,
    HistoryEntryKind Kind,
    DocumentRevision After,
    TileDeltaBundle Deltas,
    DocumentCommand? Command,
    // The command's canvas-space dirty region (CommandContext.DirtyRegion, already offset-corrected
    // by the commands that mark it — see e.g. BrushStrokeSession.DirtyCanvasRect). Undo/redo publish
    // this instead of re-deriving from the bundle's surface-local tile indices, which drop the
    // layer's Offset and mis-invalidate a moved layer's composite cache.
    RectI DirtyRegion
);
