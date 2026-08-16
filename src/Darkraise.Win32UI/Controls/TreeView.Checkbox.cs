namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class TreeView
{
    // Checkbox column geometry. The box sits in its own column between the expander area and the
    // node content: arrow[ArrowAreaSize] | lead-gap | checkbox[box] | gap | icon + label.
    // The Md rung of the ramp below; named for what it is so the ramp can step around it.
    private const int BaseCheckBoxSize = 16;

    private static int CheckBoxLeadGap => ThemeManager.Current.SpacingXs;

    /// <summary>
    /// Size ramp for the checkbox column, mirroring <see cref="CheckBox.Size"/>'s pattern:
    /// <see cref="ControlSize.Md"/> (the default) reproduces the pre-ramp tree checkbox exactly, and
    /// Sm/Lg step the box by <c>SpacingXs</c>. Lg also widens the gap to the node content, since a
    /// bigger box crowding the label is the thing a caller reaching for Lg is trying to fix.
    /// </summary>
    public ControlSize CheckBoxSize { get; set; } = ControlSize.Md;

    /// <summary>
    /// The resolved box footprint and its gap to the node content. The single lookup that paint,
    /// hit-testing and the content column all read, so none of them can resolve a different box for
    /// the same <see cref="CheckBoxSize"/> — the same invariant <c>CheckBox.SizeMetrics</c> keeps.
    /// <para>
    /// data.md TreeView row layout: the leading glyph column runs at the SpacingXs tempo
    /// (chevron -> 4px gap -> next glyph); the Md rung keeps that rhythm.
    /// </para>
    /// </summary>
    private (int Box, int Gap) CheckBoxMetrics()
    {
        var tokens = ThemeManager.Current;
        return CheckBoxSize switch
        {
            ControlSize.Sm => (BaseCheckBoxSize - tokens.SpacingXs, tokens.SpacingXs),
            ControlSize.Lg => (BaseCheckBoxSize + tokens.SpacingXs, tokens.SpacingSm),
            _ => (BaseCheckBoxSize, tokens.SpacingXs),
        };
    }

    /// <summary>
    /// When true, every <see cref="TreeNode.IsCheckable"/> node renders a tri-state checkbox in its own
    /// column. Checking is tracked independently of the row-highlight selection. Default false.
    /// </summary>
    public bool ShowCheckBoxes { get; set; }

    /// <summary>
    /// Raised once for each node whose <see cref="TreeNode.CheckState"/> actually changed. A single
    /// user toggle can cascade to descendants and ancestors, so this may fire several times per click.
    /// </summary>
    public event Action<TreeNode>? NodeCheckStateChanged;

    /// <summary>
    /// Every node currently fully <see cref="TreeNodeCheckState.Checked"/>, walking the entire tree —
    /// including collapsed branches. This is the result set to act on.
    /// </summary>
    public IReadOnlyList<TreeNode> CheckedNodes
    {
        get
        {
            var list = new List<TreeNode>();
            foreach (var root in Nodes)
                CollectChecked(root, list);
            return list;
        }
    }

    private static void CollectChecked(TreeNode node, List<TreeNode> into)
    {
        if (node.CheckState == TreeNodeCheckState.Checked)
            into.Add(node);
        foreach (var child in node.Children)
            CollectChecked(child, into);
    }

    /// <summary>
    /// Set a node's check state, cascading the same state to every descendant and rolling the
    /// aggregate up through its ancestors. Raises <see cref="NodeCheckStateChanged"/> per changed node.
    /// </summary>
    public void SetChecked(TreeNode node, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(node);
        ApplyCheck(node, isChecked ? TreeNodeCheckState.Checked : TreeNodeCheckState.Unchecked);
    }

    /// <summary>
    /// Recompute every parent's aggregate state from its leaves, bottom-up. Call after populating
    /// nodes with their own initial <see cref="TreeNode.CheckState"/> so partial parents become
    /// <see cref="TreeNodeCheckState.Indeterminate"/>. Raises no events.
    /// </summary>
    public void RefreshCheckStates()
    {
        foreach (var root in Nodes)
            RollUp(root);
        Invalidate();
    }

    // Bottom-up recompute used by RefreshCheckStates; returns the (possibly updated) state of `node`.
    private static TreeNodeCheckState RollUp(TreeNode node)
    {
        if (node.Children.Count == 0)
            return node.CheckState;

        int checkedCount = 0,
            uncheckedCount = 0;
        foreach (var child in node.Children)
        {
            var s = RollUp(child);
            if (s == TreeNodeCheckState.Checked)
                checkedCount++;
            else if (s == TreeNodeCheckState.Unchecked)
                uncheckedCount++;
        }

        node.CheckState = Aggregate(node.Children.Count, checkedCount, uncheckedCount);
        return node.CheckState;
    }

    // Toggle from a user gesture (checkbox click or Space). An already-fully-checked node clears;
    // anything else (unchecked or indeterminate) checks the whole subtree.
    private void ToggleCheck(TreeNode node)
    {
        if (!Enabled || !node.IsCheckable)
            return;
        var target = node.CheckState == TreeNodeCheckState.Checked ? TreeNodeCheckState.Unchecked : TreeNodeCheckState.Checked;
        ApplyCheck(node, target);
    }

    private void ApplyCheck(TreeNode node, TreeNodeCheckState target)
    {
        var changed = new List<TreeNode>();
        SetSubtree(node, target, changed);
        RollUpAncestors(node, changed);

        foreach (var n in changed)
            NodeCheckStateChanged?.Invoke(n);

        if (changed.Count > 0)
            Invalidate();
    }

    private static void SetSubtree(TreeNode node, TreeNodeCheckState state, List<TreeNode> changed)
    {
        if (node.CheckState != state)
        {
            node.CheckState = state;
            changed.Add(node);
        }
        foreach (var child in node.Children)
            SetSubtree(child, state, changed);
    }

    private void RollUpAncestors(TreeNode node, List<TreeNode> changed)
    {
        var parent = FindParent(node);
        while (parent is not null)
        {
            int checkedCount = 0,
                uncheckedCount = 0;
            foreach (var child in parent.Children)
            {
                if (child.CheckState == TreeNodeCheckState.Checked)
                    checkedCount++;
                else if (child.CheckState == TreeNodeCheckState.Unchecked)
                    uncheckedCount++;
            }

            var newState = Aggregate(parent.Children.Count, checkedCount, uncheckedCount);
            if (parent.CheckState != newState)
            {
                parent.CheckState = newState;
                changed.Add(parent);
            }
            parent = FindParent(parent);
        }
    }

    private static TreeNodeCheckState Aggregate(int total, int checkedCount, int uncheckedCount) =>
        checkedCount == total ? TreeNodeCheckState.Checked
        : uncheckedCount == total ? TreeNodeCheckState.Unchecked
        : TreeNodeCheckState.Indeterminate;

    // ── Rendering & hit-testing ──

    // Draws the checkbox glyph for a node at the column origin (content-area coords), if checkable.
    private void DrawNodeCheckBox(IDrawingContext ctx, TreeNode node, int columnX, int nodeY, int itemHeight)
    {
        if (!node.IsCheckable)
            return;
        int box = CheckBoxMetrics().Box;
        float cbY = nodeY + (itemHeight - box) / 2f;
        CheckGlyphPainter.Paint(
            ctx,
            columnX,
            cbY,
            box,
            node.CheckState == TreeNodeCheckState.Checked,
            node.CheckState == TreeNodeCheckState.Indeterminate,
            Tokens,
            Enabled
        );
    }

    // The checkbox column's x for a node at the given indent, relative to the row origin.
    private static int CheckBoxX(int indent) => indent + ArrowAreaSize + CheckBoxLeadGap;

    /// <summary>
    /// Where a node's content (icon + label, a template, or a hosted control) starts, relative to the row
    /// origin. Every consumer of the content column must resolve it here: the checkbox column is reserved for
    /// every node when enabled — even one that paints no glyph — so labels stay aligned down the tree.
    /// </summary>
    private int NodeContentX(TreeNode node)
    {
        var (box, gap) = CheckBoxMetrics();
        return CheckBoxX(IndentFor(node.Level)) + (ShowCheckBoxes ? box + gap : 0);
    }

    // True when a content-local x falls in the checkbox column for a node at the given indent.
    // Mirrors the arrow-area convention: x is relative to the content origin, ignoring the 1px border.
    private bool InCheckBox(int x, int indent)
    {
        int cbX = CheckBoxX(indent);
        return x >= cbX && x < cbX + CheckBoxMetrics().Box;
    }

    // ── Test seams ──
    internal void ToggleCheckForTest(TreeNode node) => ToggleCheck(node);
}
