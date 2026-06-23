namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

public class TreeNode
{
    public string Text { get; set; } = "";
    public List<TreeNode> Children { get; } = [];
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
    public object? Tag { get; set; }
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
