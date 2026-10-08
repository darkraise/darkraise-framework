using System.Collections.ObjectModel;
using Darkraise.Imaging.Editor.Canvas;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// A host's open documents as the editor sees them: their order, which one is active, and the only path that
/// closes them. A host with one document per tab gives each tab a registry holding that one document. It
/// deliberately holds no reference to the engine's DocumentManager: that type raises Changed(Opened) from inside
/// OpenAsync itself, so a registry that both subscribed and accepted an Add from the host's open path would
/// register every document twice. A host adds documents through <see cref="DocumentAdoptionGuard"/>.
/// </summary>
public sealed class DocumentRegistry : IEditorDocuments
{
    private readonly ObservableCollection<EditorDocument> _workspaces = [];
    private int _untitledCount;

    public DocumentRegistry() => Workspaces = new ReadOnlyObservableCollection<EditorDocument>(_workspaces);

    public ReadOnlyObservableCollection<EditorDocument> Workspaces { get; }
    public EditorDocument? Active { get; private set; }
    public event EventHandler? ActiveChanged;

    /// <summary>
    /// Monotonic across the session: a number is never reused after its document closes, so two live
    /// untitled documents can never share a title.
    /// </summary>
    public string NextUntitledTitle() => $"Untitled-{++_untitledCount}";

    /// <summary>
    /// Registers the workspace and activates it. This is what keeps a freshly opened document's frame
    /// source from staying suspended — <see cref="EditorDocument.EnsureFrames"/> suspends a source
    /// created while its workspace is inactive, and activation here happens before anything else can see
    /// the workspace.
    /// </summary>
    public void Add(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (_workspaces.Contains(workspace))
            return;
        _workspaces.Add(workspace);
        try
        {
            SetActive(workspace);
        }
        catch
        {
            // SetActive requires the workspace to already be registered (its own guard clause), so the
            // append above cannot be reordered after it. A throw here — e.g. the newly active
            // workspace's frame source failing to resume — must not leave a half-registered workspace
            // behind for the caller to carry around.
            _workspaces.Remove(workspace);
            throw;
        }
    }

    public void SetActive(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (!_workspaces.Contains(workspace))
            throw new InvalidOperationException("Workspace is not registered.");
        if (ReferenceEquals(Active, workspace))
            return;

        // Activate the incoming workspace BEFORE touching Active or deactivating the outgoing one: if
        // Activate() throws (e.g. its frame source fails to resume), Active must still name whichever
        // workspace was genuinely left active — either the untouched previous one, or null — never the
        // workspace whose activation failed. A host's tab strip depends on "Active is always a member of
        // Workspaces" holding even when a caller like Add rolls back a failed registration.
        workspace.Activate();
        Active?.Deactivate();
        Active = workspace;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Awaited before a workspace is disposed, by <see cref="CloseAsync"/> and by
    /// <see cref="BeforeCloseAllAsync"/>. Content-aware fill uses it to release its pinned revision
    /// before the engine closes the document, because a pin racing a close can spin forever.
    /// </summary>
    public Func<EditorDocument, Task>? BeforeClose { get; set; }

    /// <summary>Runs <see cref="BeforeClose"/> for every open workspace. A host's quit closes documents
    /// without <see cref="CloseAsync"/>, so its shutdown calls this first.</summary>
    public async Task BeforeCloseAllAsync()
    {
        if (BeforeClose is not { } hook)
            return;
        // Not resumed on the UI context: at quit this runs after the message loop has stopped, and a
        // continuation posted to it would never run.
        foreach (var workspace in _workspaces.ToList())
            await hook(workspace).ConfigureAwait(false);
    }

    /// <summary>
    /// Promotes a neighbour if the workspace was active, removes it, then closes its document. The
    /// registry owns document lifetime, so this is the only close path a host needs.
    /// </summary>
    public async Task CloseAsync(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var index = _workspaces.IndexOf(workspace);
        if (index < 0)
            return;

        // Repointed before the removal, never after: RemoveAt raises CollectionChanged synchronously
        // and every handler on it reads Active, so repointing afterwards publishes a window in which
        // Active names a workspace that is no longer in Workspaces — the exact state SetActive
        // rejects. The promoted neighbour is chosen and activated while it is still in the collection.
        var wasActive = ReferenceEquals(Active, workspace);
        if (wasActive)
        {
            Active = null;
            workspace.Deactivate();
            if (_workspaces.Count > 1)
            {
                // The tab that will slide into the closed one's slot, or the new last tab.
                var promoted = _workspaces[index + 1 < _workspaces.Count ? index + 1 : index - 1];
                Active = promoted;
                promoted.Activate();
            }
        }

        _workspaces.RemoveAt(index);
        if (wasActive)
            ActiveChanged?.Invoke(this, EventArgs.Empty);

        if (BeforeClose is { } hook)
            await hook(workspace).ConfigureAwait(true);
        await workspace.DisposeAsync().ConfigureAwait(true);
    }
}
