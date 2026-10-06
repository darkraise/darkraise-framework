using Darkraise.Imaging;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The History panel's read/jump surface. HistoryLog is sealed with an internal constructor
/// (History/HistoryLog.cs:22, :148) and there is no engine-side interface, so the panel binds here and
/// HistoryLogFeed adapts the real log (port canon, H2-01). Changed carries the snapshot that raised it
/// so the panel never re-reads the O(n) Snapshot property.
/// </summary>
public interface IHistoryFeed
{
    HistorySnapshot Snapshot { get; }
    bool CanUndo { get; }
    bool CanRedo { get; }
    bool IsDirty { get; }

    /// <summary>Null means "saved at base state" or "the saved entry left the log" (HistoryLog.cs:116-126).</summary>
    HistoryEntryId? SavedEntryId { get; }

    event Action<HistorySnapshot>? Changed;

    Task<CommandResult> UndoAsync(CancellationToken ct = default);
    Task<CommandResult> RedoAsync(CancellationToken ct = default);
    Task<CommandResult> JumpToAsync(HistoryEntryId id, CancellationToken ct = default);

    /// <summary>
    /// Returns to the pre-first-entry state. Separate from JumpToAsync because the engine has no
    /// base-state sentinel: DoJump fails with UnknownHistoryEntry for any id not in the log
    /// (HistoryLog.cs:443-455).
    /// </summary>
    Task<CommandResult> RevertToBaseAsync(CancellationToken ct = default);
}
