using System.Collections.ObjectModel;

namespace Darkraise.Win32UI.Controls;

public partial class TreeView
{
    // All selected nodes (the primary is _selectedNode). With TreeSelectionMode.One this never exceeds one.
    private readonly List<TreeNode> _selected = [];

    // The Shift-range anchor — the last node selected without Shift.
    private TreeNode? _anchor;

    /// <summary>Whether one node or many may be selected at once.</summary>
    public TreeSelectionMode SelectionMode { get; set; } = TreeSelectionMode.One;

    // A live read-only view: the list itself would let a caller cast it back and change the selection behind the
    // tree's back.
    private ReadOnlyCollection<TreeNode>? _selectedView;

    /// <summary>Every selected node, read-only and live; the primary is <see cref="SelectedNode"/>.</summary>
    public IReadOnlyList<TreeNode> SelectedNodes => _selectedView ??= _selected.AsReadOnly();

    /// <summary>Raised whenever the set of selected nodes changes (single or multi).</summary>
    public event Action<IReadOnlyList<TreeNode>>? SelectionChangedMulti;

    private void RaiseSelectionChangedMulti() => SelectionChangedMulti?.Invoke(SelectedNodes);

    /// <summary>Collapse the selection to exactly <paramref name="node"/> (or clear it when null).</summary>
    private void SelectOnly(TreeNode? node)
    {
        var oldPrimary = _selectedNode;
        if (oldPrimary == node && _selected.Count <= 1)
            return; // unchanged

        foreach (var n in _selected)
            n.IsSelected = false;
        _selected.Clear();

        _selectedNode = node;
        if (node is not null)
        {
            node.IsSelected = true;
            _selected.Add(node);
        }

        Invalidate();
        if (node is not null && node != oldPrimary)
            SelectionChanged?.Invoke(node);
        RaiseSelectionChangedMulti();
    }

    /// <summary>Resolve a left-click into a selection change, honoring mode and Ctrl/Shift.</summary>
    private void SelectFromClick(TreeNode node, bool ctrl, bool shift)
    {
        if (SelectionMode == TreeSelectionMode.One)
        {
            SelectOnly(node);
            _anchor = node;
            return;
        }

        if (shift && _anchor is not null)
        {
            SelectRange(_anchor, node);
        }
        else if (ctrl)
        {
            ToggleSelected(node);
            _anchor = node;
        }
        else
        {
            SelectOnly(node);
            _anchor = node;
        }
    }

    /// <summary>Select the inclusive flat-list range between <paramref name="anchor"/> and <paramref name="target"/>.</summary>
    private void SelectRange(TreeNode anchor, TreeNode target)
    {
        int a = IndexOfFlat(anchor);
        int b = IndexOfFlat(target);
        if (a < 0 || b < 0)
        {
            SelectOnly(target);
            return;
        }
        if (a > b)
            (a, b) = (b, a);

        foreach (var n in _selected)
            n.IsSelected = false;
        _selected.Clear();
        for (int i = a; i <= b; i++)
        {
            _flatNodes[i].IsSelected = true;
            _selected.Add(_flatNodes[i]);
        }

        _selectedNode = target;
        Invalidate();
        SelectionChanged?.Invoke(target);
        RaiseSelectionChangedMulti();
    }

    /// <summary>Add or remove <paramref name="node"/> from the selection (Ctrl-click).</summary>
    private void ToggleSelected(TreeNode node)
    {
        if (_selected.Remove(node))
        {
            node.IsSelected = false;
            if (_selectedNode == node)
                _selectedNode = _selected.Count > 0 ? _selected[^1] : null;
        }
        else
        {
            _selected.Add(node);
            node.IsSelected = true;
            _selectedNode = node;
        }

        Invalidate();
        if (_selectedNode is not null)
            SelectionChanged?.Invoke(_selectedNode);
        RaiseSelectionChangedMulti();
    }

    /// <summary>Select every visible (flattened) node. No-op outside Extended mode.</summary>
    private void SelectAllVisible()
    {
        if (SelectionMode != TreeSelectionMode.Extended || _flatNodes.Count == 0)
            return;

        _selected.Clear();
        foreach (var n in _flatNodes)
        {
            n.IsSelected = true;
            _selected.Add(n);
        }
        _selectedNode = _flatNodes[^1];
        _anchor = _flatNodes[0];

        Invalidate();
        RaiseSelectionChangedMulti();
    }

    /// <summary>
    /// Move the keyboard cursor to <paramref name="target"/>. With Shift in Extended mode this
    /// extends the range from the anchor; otherwise it selects only the target and resets the anchor.
    /// </summary>
    private void MoveCursor(TreeNode? target, bool shift)
    {
        if (target is null)
            return;

        if (SelectionMode == TreeSelectionMode.Extended && shift && _anchor is not null)
        {
            SelectRange(_anchor, target);
        }
        else
        {
            SelectOnly(target);
            _anchor = target;
        }
        EnsureVisible(target);
    }

    // ── Test seams ──
    internal void SelectFromClickForTest(TreeNode node, bool ctrl, bool shift) => SelectFromClick(node, ctrl, shift);

    internal void HandleKeyForTest(int keyCode, bool ctrl, bool shift) => HandleKey(keyCode, ctrl, shift);
}
