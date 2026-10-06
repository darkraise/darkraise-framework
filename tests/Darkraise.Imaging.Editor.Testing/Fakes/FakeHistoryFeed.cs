using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

public sealed class FakeHistoryFeed : IHistoryFeed
{
    private HistorySnapshot _snapshot = new([], -1, 0, 0);

    /// <summary>Snapshot is an O(n) rebuild under a lock in the real log; the panel must not re-read it.</summary>
    public int SnapshotReads { get; private set; }

    public HistorySnapshot Snapshot
    {
        get
        {
            SnapshotReads++;
            return _snapshot;
        }
    }

    public bool CanUndo { get; set; }
    public bool CanRedo { get; set; }
    public bool IsDirty { get; set; }
    public HistoryEntryId? SavedEntryId { get; set; }
    public List<string> Calls { get; } = [];
    public CommandResult Result { get; set; } = CommandResult.Ok();

    public event Action<HistorySnapshot>? Changed;

    public void Publish(HistorySnapshot snapshot)
    {
        _snapshot = snapshot;
        Changed?.Invoke(snapshot);
    }

    public Task<CommandResult> UndoAsync(CancellationToken ct = default) => Record("undo");

    public Task<CommandResult> RedoAsync(CancellationToken ct = default) => Record("redo");

    public Task<CommandResult> JumpToAsync(HistoryEntryId id, CancellationToken ct = default) =>
        Record($"jump:{id.Value}");

    public Task<CommandResult> RevertToBaseAsync(CancellationToken ct = default) =>
        Record("revert");

    private Task<CommandResult> Record(string call)
    {
        Calls.Add(call);
        return Task.FromResult(Result);
    }

    public static HistorySnapshot SnapshotOf(int currentIndex, params string[] names) =>
        new(
            [
                .. names.Select(
                    (name, i) =>
                        new HistoryEntryInfo(
                            new HistoryEntryId((ulong)i + 1),
                            name,
                            HistoryEntryKind.Raster,
                            DateTime.UnixEpoch,
                            0,
                            false
                        )
                ),
            ],
            currentIndex,
            0,
            0
        );
}
