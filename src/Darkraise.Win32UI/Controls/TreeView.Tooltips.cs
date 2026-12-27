namespace Darkraise.Win32UI.Controls;

public partial class TreeView
{
    private Tooltip? _trimmedTooltip;

    // The node the tooltip is pointed at; null while it is detached.
    private TreeNode? _trimmedTooltipNode;

    /// <summary>When true, the pointer resting on a node whose label the last paint trimmed
    /// (<see cref="TreeNode.IsTextTrimmed"/>), or which asks for it (<see cref="TreeNode.AlwaysShowsTooltip"/>), shows one shared tooltip with the node's
    /// <see cref="TreeNode.Tooltip"/>, or its <see cref="TreeNode.Text"/>. The tip hides when the pointer
    /// leaves the node or the tree scrolls. It replaces the row tooltip a tree shows for a cut row by default
    /// (name and description whole), so a row never shows both. Default false.</summary>
    public bool ShowsTrimmedTooltips
    {
        get => _showsTrimmedTooltips;
        set
        {
            _showsTrimmedTooltips = value;
            SyncTrimmedTooltip();
            SyncRowTooltip();
        }
    }
    private bool _showsTrimmedTooltips;

    internal Tooltip? TrimmedTooltipForTest => _trimmedTooltip;

    /// <summary>
    /// Points the one shared tooltip at the hovered node while its label is trimmed. Called on pointer
    /// moves, not on a scroll's hover change: a scroll hides the tip until the pointer moves again. Only
    /// the text changes between nodes; re-assigning the target would close an open tip (the
    /// <c>TabControl.SyncTooltip</c> rule).
    /// </summary>
    private void SyncTrimmedTooltip()
    {
        var node =
            _showsTrimmedTooltips
            && _hoveredNode is { } hovered
            && (hovered.IsTextTrimmed || hovered is { AlwaysShowsTooltip: true, Tooltip: not null })
                ? hovered
                : null;
        if (ReferenceEquals(node, _trimmedTooltipNode))
            return;
        if (node is null)
        {
            HideTrimmedTooltip();
            return;
        }

        _trimmedTooltipNode = node;
        _trimmedTooltip ??= new Tooltip();
        _trimmedTooltip.Text = node.Tooltip ?? node.Text;
        if (!ReferenceEquals(_trimmedTooltip.Target, this))
            _trimmedTooltip.Target = this;
        // The tree's MouseEntered has already passed, and a click may have cancelled the last node's
        // dwell, so each newly hovered node starts its own (an open tip stays open with the new text).
        _trimmedTooltip.BeginHover();
    }

    private void HideTrimmedTooltip()
    {
        _trimmedTooltipNode = null;
        if (_trimmedTooltip is not null)
            _trimmedTooltip.Target = null;
    }
}
