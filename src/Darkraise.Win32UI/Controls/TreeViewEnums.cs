namespace Darkraise.Win32UI.Controls;

/// <summary>How many nodes a <see cref="TreeView"/> may have selected at once.</summary>
public enum TreeSelectionMode
{
    /// <summary>Exactly one node selected at a time (Ctrl/Shift ignored).</summary>
    Single,

    /// <summary>Ctrl toggles and Shift ranges to build a multi-node selection.</summary>
    Extended,
}

/// <summary>
/// Tri-state check status of a <see cref="TreeNode"/> when <see cref="TreeView.ShowCheckBoxes"/> is on.
/// Checking is tracked independently of the row-highlight selection.
/// </summary>
public enum TreeNodeCheckState
{
    /// <summary>Neither this node nor any descendant is checked.</summary>
    Unchecked,

    /// <summary>This node (and, for a parent, every descendant) is checked.</summary>
    Checked,

    /// <summary>Some but not all descendants are checked.</summary>
    Indeterminate,
}

/// <summary>Where a dragged node is dropped relative to the node under the cursor.</summary>
public enum TreeDropPosition
{
    /// <summary>Insert as a sibling immediately before the target.</summary>
    Before,

    /// <summary>Insert as a child of the target.</summary>
    Into,

    /// <summary>Insert as a sibling immediately after the target.</summary>
    After,
}

/// <summary>The kind of a <see cref="TreeDecoration"/> painted at a node's trailing edge.</summary>
public enum TreeDecorationKind
{
    /// <summary>A filled, rounded pill with short text (e.g. a git status letter).</summary>
    Badge,

    /// <summary>A small stroked icon glyph.</summary>
    Glyph,

    /// <summary>Muted secondary text (e.g. a child count).</summary>
    Text,
}

/// <summary>
/// How the current (primary) selected node is called out, on top of the constant selection fill
/// that every selected row (including multi-select members) always paints.
/// </summary>
public enum TreeSelectionStyle
{
    /// <summary>Fill plus a 1px <c>BorderFocus</c> outline around the current node while focused. The default.</summary>
    Outlined,

    /// <summary>Fill only — no outline. The pill itself is the cue, for a flatter look.</summary>
    Filled,

    /// <summary>Fill plus a <c>Primary.Base</c> vertical bar at the pill's left edge, in place of the outline.</summary>
    LeftIndicator,
}
