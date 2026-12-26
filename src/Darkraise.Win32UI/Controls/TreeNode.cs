namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

public class TreeNode
{
    public string Text { get; set; } = "";
    public List<TreeNode> Children { get; } = [];
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
    public object? Tag { get; set; }

    // ── Checkbox (active only when TreeView.ShowCheckBoxes is on) ──

    /// <summary>
    /// Tri-state check status, independent of the row-highlight selection. The owning
    /// <see cref="TreeView"/> cascades this to descendants and rolls it up to ancestors.
    /// </summary>
    public TreeNodeCheckState CheckState { get; set; } = TreeNodeCheckState.Unchecked;

    /// <summary>Ergonomic view of <see cref="CheckState"/>: reads true only when fully Checked.</summary>
    public bool IsChecked
    {
        get => CheckState == TreeNodeCheckState.Checked;
        set => CheckState = value ? TreeNodeCheckState.Checked : TreeNodeCheckState.Unchecked;
    }

    /// <summary>When false, this node renders no checkbox and ignores check clicks (e.g. a header row).</summary>
    public bool IsCheckable { get; set; } = true;
    public int Level { get; internal set; }
    public bool HasChildren => Children.Count > 0;

    // ── Structured content ──

    /// <summary>Leading glyph drawn before the label.</summary>
    public IconKind? Icon { get; set; }

    /// <summary>Leading glyph used while expanded (e.g. an open folder); falls back to <see cref="Icon"/>.</summary>
    public IconKind? ExpandedIcon { get; set; }

    /// <summary>Tint for the leading icon; falls back to <see cref="Foreground"/> then the theme foreground.</summary>
    public Color? IconColor { get; set; }

    /// <summary>Per-node text tint (e.g. git status colours); falls back to the theme foreground.</summary>
    public Color? Foreground { get; set; }

    /// <summary>Draws this row's label in italics — the convention for a provisional entry, such as an
    /// editor's preview document in an open-documents list.</summary>
    public bool Italic { get; set; }

    /// <summary>The tip shown while the pointer rests on this node and its label is trimmed (see
    /// <see cref="TreeView.ShowsTrimmedTooltips"/>); null shows <see cref="Text"/>.</summary>
    public string? Tooltip { get; set; }

    /// <summary>Shows <see cref="Tooltip"/> in a tree with <see cref="TreeView.ShowsTrimmedTooltips"/> even while the
    /// label is whole, for a tip that says more than the label does.</summary>
    public bool AlwaysShowsTooltip { get; set; }

    /// <summary>Whether the last paint trimmed this node's label. The tree's own paint sets it each paint; a
    /// <see cref="PaintContent"/> hook that trims its text sets it itself.</summary>
    public bool IsTextTrimmed { get; set; }

    /// <summary>Muted secondary text after the label, such as a file's folder. When the row runs short it trims
    /// first; the label trims only when it does not fit on its own, and then no description shows.</summary>
    public string? Description { get; set; }

    /// <summary>Right-aligned adornments shown when the row is not hovered.</summary>
    public List<TreeDecoration> TrailingDecorations { get; } = [];

    /// <summary>Right-aligned hover actions shown (in place of decorations) while the row is hovered.</summary>
    public List<TreeNodeAction> Actions { get; } = [];

    // ── Lazy loading ──

    /// <summary>Force an expander arrow even with no children yet (so expanding can load them).</summary>
    public bool HasExpander { get; set; }

    /// <summary>Show a spinner in place of the expander while children load.</summary>
    public bool IsLoading { get; set; }

    // ── Custom-content escapes ──

    /// <summary>Per-node raw paint hook; takes precedence over structured content for this node.</summary>
    public Action<IDrawingContext, TreeViewItemContext>? PaintContent { get; set; }

    /// <summary>An opt-in live control hosted in this node's content area; the tree owns its lifecycle.</summary>
    public Control? HostedContent { get; set; }

    /// <summary>True when this node should draw an expander arrow.</summary>
    public bool ShowsExpander => HasChildren || HasExpander;
}
