using System.Collections.ObjectModel;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>An <see cref="IEditorDocuments"/> a test drives directly: no tab strip, no registry.</summary>
public sealed class FakeEditorDocuments : IEditorDocuments
{
    private readonly ObservableCollection<EditorDocument> _workspaces = [];

    public FakeEditorDocuments() => Workspaces = new(_workspaces);

    public ReadOnlyObservableCollection<EditorDocument> Workspaces { get; }

    public EditorDocument? Active { get; private set; }

    public event EventHandler? ActiveChanged;

    /// <summary>Adds the document and makes it active, as a host's open does.</summary>
    public void Add(EditorDocument workspace)
    {
        _workspaces.Add(workspace);
        SetActive(workspace);
    }

    public void SetActive(EditorDocument? workspace)
    {
        Active = workspace;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }
}
