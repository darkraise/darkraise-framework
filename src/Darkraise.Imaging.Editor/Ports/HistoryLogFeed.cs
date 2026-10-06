using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Adapts one document's HistoryLog. Changed arrives on engine threads, so it is posted to the UI
/// thread before the panel sees it (global constraint 5).
/// </summary>
public sealed class HistoryLogFeed : IHistoryFeed, IDisposable
{
    private readonly HistoryLog _log;
    private readonly Action<Action> _post;

    public HistoryLogFeed(HistoryLog log, Action<Action>? post = null)
    {
        _log = log;
        _post = post ?? MessageLoop.BeginInvoke;
        _log.Changed += OnChanged;
    }

    public HistorySnapshot Snapshot => _log.Snapshot;
    public bool CanUndo => _log.CanUndo;
    public bool CanRedo => _log.CanRedo;
    public bool IsDirty => _log.IsDirty;
    public HistoryEntryId? SavedEntryId => _log.SavedEntryId;

    public event Action<HistorySnapshot>? Changed;

    public Task<CommandResult> UndoAsync(CancellationToken ct = default) => _log.UndoAsync(ct);

    public Task<CommandResult> RedoAsync(CancellationToken ct = default) => _log.RedoAsync(ct);

    public Task<CommandResult> JumpToAsync(HistoryEntryId id, CancellationToken ct = default) =>
        _log.JumpToAsync(id, ct);

    /// <summary>
    /// Repeated undo, because JumpToAsync has no base-state target (HistoryLog.cs:443-455). Each step
    /// is its own write-gate acquisition, unlike a real jump's single republish — ledgered as an engine
    /// FX request for a base-state jump rather than worked around further here.
    /// </summary>
    public async Task<CommandResult> RevertToBaseAsync(CancellationToken ct = default)
    {
        var result = CommandResult.Ok();
        while (_log.CanUndo)
        {
            result = await _log.UndoAsync(ct).ConfigureAwait(true);
            if (!result.Succeeded)
                return result;
        }
        return result;
    }

    private void OnChanged(object? sender, HistoryChangedEventArgs e) =>
        _post(() => Changed?.Invoke(e.Snapshot));

    public void Dispose() => _log.Changed -= OnChanged;
}
