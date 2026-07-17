namespace Darkraise.Win32UIShowcase.CodeEditor.Model;

/// <summary>
/// One node of the seeded explorer tree (spec §4). <see cref="GitMark"/> is the muted
/// trailing letter ("M" modified, "U" untracked); null means no decoration.
/// </summary>
public sealed record WorkspaceNode(string Name, bool IsFolder, string? GitMark, IReadOnlyList<WorkspaceNode> Children)
{
    public WorkspaceNode(string name, string? gitMark = null)
        : this(name, IsFolder: false, gitMark, []) { }

    public WorkspaceNode(string name, params WorkspaceNode[] children)
        : this(name, IsFolder: true, GitMark: null, children) { }

    /// <summary>Folders outside the seeded working set boot collapsed (Direct2D, Theming, tests).</summary>
    public bool StartCollapsed { get; init; }
}
