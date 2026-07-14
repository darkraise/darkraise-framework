namespace Darkraise.Win32UI.Controls;

/// <summary>
/// One node in a <see cref="CascadeSelect"/> hierarchy. Deliberately slim — unlike
/// <see cref="TreeView"/>'s node type, it carries no decorations, actions, or <c>IsExpanded</c> state
/// that would dangle on a drill-in dropdown.
/// </summary>
public class CascadeNode
{
    public CascadeNode() { }

    public CascadeNode(string text) => Text = text;

    public string Text { get; set; } = "";

    /// <summary>Child nodes — populated eagerly by the consumer, or lazily via <see cref="CascadeSelect.LoadChildren"/>.</summary>
    public List<CascadeNode> Children { get; } = [];

    /// <summary>
    /// True when this branch has children not yet loaded. <see cref="CascadeSelect.LoadChildren"/> is
    /// invoked once on the first drill-in and the result is cached into <see cref="Children"/>.
    /// </summary>
    public bool HasLazyChildren { get; set; }

    /// <summary>True when this node is a branch (drills deeper) rather than a leaf (commits).</summary>
    public bool HasChildren => Children.Count > 0 || HasLazyChildren;

    /// <summary>
    /// Set by the consumer to mark a branch whose children are still resolving out-of-band —
    /// <see cref="CascadeSelect.LoadChildren"/> itself is synchronous (async loaders are out of
    /// scope). While true, drilling into this node renders static skeleton rows instead of invoking
    /// <see cref="CascadeSelect.LoadChildren"/>; the level header stays interactive so the user can
    /// back out without waiting.
    /// </summary>
    public bool IsLoading { get; set; }

    /// <summary>Arbitrary consumer payload carried alongside the node.</summary>
    public object? Tag { get; set; }
}
