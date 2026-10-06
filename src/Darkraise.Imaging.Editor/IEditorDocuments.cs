using System.Collections.ObjectModel;
using Darkraise.Imaging.Editor.Canvas;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The open documents as the editor sees them (editor spec §9.4). The host owns the list, its order and
/// which document is active; the editor only follows them.
/// </summary>
public interface IEditorDocuments
{
    ReadOnlyObservableCollection<EditorDocument> Workspaces { get; }

    EditorDocument? Active { get; }

    event EventHandler? ActiveChanged;
}
