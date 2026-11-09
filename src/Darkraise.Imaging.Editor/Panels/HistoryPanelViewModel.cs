using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>One history row. A null Id is the synthetic base-state row that doc 11 renders first.</summary>
public sealed record HistoryRowModel(HistoryEntryId? Id, string DisplayName, bool IsCurrent, bool IsSaved, bool IsFuture);

/// <summary>
/// The headless half of the History panel (FR-UI-07). Row 0 is always the base state, so CurrentRowIndex
/// is never negative — the raw cursor is -1 for every freshly opened document (HistoryLog.cs:56).
/// </summary>
public sealed class HistoryPanelViewModel : ObservableObject, IDisposable
{
    /// <summary>Doc 11's base-state row label.</summary>
    public const string BaseRowName = "Open";

    private readonly IHistoryFeed _feed;
    private IReadOnlyList<HistoryRowModel> _rows = [];
    private int _currentRowIndex;
    private bool _wouldDiscardLaterStates;
    private CommandFailure? _lastFailure;

    private readonly Func<bool>? _mayJump;

    /// <param name="feed">The document's history.</param>
    /// <param name="mayJump">Asked before a row click, an undo or a redo; false refuses it (spec §3.1). Its owner says why.</param>
    public HistoryPanelViewModel(IHistoryFeed feed, Func<bool>? mayJump = null)
    {
        _feed = feed;
        _mayJump = mayJump;
        _feed.Changed += Rebuild;
        Rebuild(feed.Snapshot); // the only read of the O(n) property
    }

    public IReadOnlyList<HistoryRowModel> Rows
    {
        get => _rows;
        private set => Set(ref _rows, value);
    }

    /// <summary>Index into Rows, base row included; always in range.</summary>
    public int CurrentRowIndex
    {
        get => _currentRowIndex;
        private set => Set(ref _currentRowIndex, value);
    }

    /// <summary>
    /// True when a redo tail exists. Doc 12: the discard warning belongs to the next EDIT from an
    /// earlier state, not to the jump — jumping alone keeps the tail (HistoryLog.cs:181-183).
    /// </summary>
    public bool WouldDiscardLaterStates
    {
        get => _wouldDiscardLaterStates;
        private set => Set(ref _wouldDiscardLaterStates, value);
    }

    public CommandFailure? LastFailure
    {
        get => _lastFailure;
        private set => Set(ref _lastFailure, value);
    }

    public bool CanUndo => _feed.CanUndo;
    public bool CanRedo => _feed.CanRedo;

    public Task<bool> UndoAsync(CancellationToken ct = default) =>
        Refused ? Task.FromResult(false) : RunAsync(_feed.UndoAsync(ct));

    public Task<bool> RedoAsync(CancellationToken ct = default) =>
        Refused ? Task.FromResult(false) : RunAsync(_feed.RedoAsync(ct));

    public Task<bool> ActivateAsync(HistoryRowModel row, CancellationToken ct = default) =>
        Refused ? Task.FromResult(false) : RunAsync(row.Id is { } id ? _feed.JumpToAsync(id, ct) : _feed.RevertToBaseAsync(ct));

    private bool Refused => _mayJump is not null && !_mayJump();

    private async Task<bool> RunAsync(Task<CommandResult> operation)
    {
        var result = await operation.ConfigureAwait(true);
        LastFailure = result.Succeeded ? null : result.Failure;
        return result.Succeeded;
    }

    private void Rebuild(HistorySnapshot snapshot)
    {
        var saved = _feed.SavedEntryId;
        var rows = new List<HistoryRowModel>(snapshot.Entries.Length + 1)
        {
            new(
                Id: null,
                DisplayName: BaseRowName,
                IsCurrent: snapshot.CurrentIndex < 0,
                IsSaved: saved is null && !_feed.IsDirty,
                IsFuture: false
            ),
        };
        for (int i = 0; i < snapshot.Entries.Length; i++)
        {
            var entry = snapshot.Entries[i];
            rows.Add(
                new HistoryRowModel(
                    entry.Id,
                    entry.DisplayName,
                    IsCurrent: i == snapshot.CurrentIndex,
                    IsSaved: saved == entry.Id,
                    IsFuture: i > snapshot.CurrentIndex
                )
            );
        }
        Rows = rows;
        CurrentRowIndex = snapshot.CurrentIndex + 1;
        WouldDiscardLaterStates = snapshot.CurrentIndex < snapshot.Entries.Length - 1;
        Raise(nameof(CanUndo));
        Raise(nameof(CanRedo));
    }

    public void Dispose() => _feed.Changed -= Rebuild;
}
