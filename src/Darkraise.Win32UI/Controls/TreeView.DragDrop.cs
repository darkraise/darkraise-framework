namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public partial class TreeView
{
    private const int DragThreshold = 4;
    private const long AutoExpandMs = 700;
    private const int EdgeZone = 16;

    private bool _dragArmed;
    private int _dragStartX;
    private int _dragStartY;
    private TreeNode? _dragPressNode;

    private bool _dragging;
    private List<TreeNode> _dragNodes = [];
    private TreeNode? _dropTarget;
    private TreeDropPosition _dropPos;

    private TreeNode? _hoverExpandNode;
    private long _hoverExpandStart;

    /// <summary>Enable dragging nodes to reorder or reparent them.</summary>
    public bool AllowDragDrop { get; set; }

    /// <summary>Raised on drop before <see cref="NodeDropped"/>; set <see cref="TreeDragEventArgs.Cancel"/> to veto.</summary>
    public event Action<TreeDragEventArgs>? NodeDropping;

    /// <summary>Raised on a valid, non-vetoed drop. The handler performs the move (e.g. <see cref="MoveNode"/>).</summary>
    public event Action<TreeDragEventArgs>? NodeDropped;

    /// <summary>Arm a potential drag from a node press; the drag begins once the pointer passes the threshold.</summary>
    private void ArmDrag(TreeNode node, int x, int y)
    {
        _dragArmed = true;
        _dragPressNode = node;
        _dragStartX = x;
        _dragStartY = y;
    }

    /// <summary>Update an armed/active drag for a pointer move. Returns true when the move is consumed.</summary>
    private bool UpdateDrag(int x, int y)
    {
        if (!_dragArmed)
            return false;

        if (!_dragging)
        {
            if (Math.Abs(x - _dragStartX) < DragThreshold && Math.Abs(y - _dragStartY) < DragThreshold)
                return true; // armed but still within the click slop
            BeginDrag();
        }

        if (ResolveDrop(x, y) is { } r)
        {
            _dropTarget = r.Target;
            _dropPos = r.Pos;
            HandleAutoExpand(r.Target, r.Pos);
        }
        else
        {
            _dropTarget = null;
            _hoverExpandNode = null;
        }

        AutoScrollEdge(y);
        Invalidate();
        return true;
    }

    private void BeginDrag()
    {
        _dragging = true;
        var pressNode = _dragPressNode!;
        _dragNodes = _selected.Contains(pressNode) ? new List<TreeNode>(_selected) : [pressNode];
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
    }

    /// <summary>Resolve the drop target + position for a pointer at (x, y), or null when off any row.</summary>
    private (TreeNode Target, TreeDropPosition Pos)? ResolveDrop(int x, int y)
    {
        int index = IndexAt(y);
        if (index < 0)
            return null;

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int rowTop = (ShowBorder ? 1 : 0) + index * itemHeight - _scroller.Offset;
        int offset = y - rowTop;
        int third = Math.Max(1, itemHeight / 3);

        TreeDropPosition pos =
            offset < third ? TreeDropPosition.Before
            : offset >= itemHeight - third ? TreeDropPosition.After
            : TreeDropPosition.Into;
        return (_flatNodes[index], pos);
    }

    /// <summary>Resolve and apply a drop on mouse-up. Returns true when a drag was completed.</summary>
    private bool FinishDragOnUp(int x, int y)
    {
        if (!_dragging)
        {
            _dragArmed = false; // a plain click, already handled on mouse-down
            return false;
        }

        var resolved = ResolveDrop(x, y);
        var dragged = _dragNodes;
        bool valid = resolved is { } rr && IsValidDrop(dragged, rr.Target, rr.Pos);
        EndDragState();

        if (valid && resolved is { } r)
        {
            var args = new TreeDragEventArgs(dragged, r.Target, r.Pos);
            NodeDropping?.Invoke(args);
            if (!args.Cancel)
                NodeDropped?.Invoke(args);
        }
        Invalidate();
        return true;
    }

    private void EndDragState()
    {
        bool had = _dragging || _dragArmed;
        _dragArmed = false;
        _dragging = false;
        _dragNodes = [];
        _dropTarget = null;
        _dragPressNode = null;
        _hoverExpandNode = null;
        if (had)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    /// <summary>A drop is invalid when the target is a dragged node or sits inside a dragged subtree.</summary>
    private static bool IsValidDrop(IReadOnlyList<TreeNode> dragged, TreeNode target, TreeDropPosition pos)
    {
        foreach (var d in dragged)
        {
            if (ReferenceEquals(d, target))
                return false;
            if (IsDescendant(target, d))
                return false;
        }
        return true;
    }

    private static bool IsDescendant(TreeNode node, TreeNode ancestor)
    {
        foreach (var child in ancestor.Children)
        {
            if (ReferenceEquals(child, node))
                return true;
            if (IsDescendant(node, child))
                return true;
        }
        return false;
    }

    private void HandleAutoExpand(TreeNode target, TreeDropPosition pos)
    {
        if (pos == TreeDropPosition.Into && target.ShowsExpander && !target.IsExpanded && !_dragNodes.Contains(target))
        {
            if (!ReferenceEquals(_hoverExpandNode, target))
            {
                _hoverExpandNode = target;
                _hoverExpandStart = Environment.TickCount64;
            }
            else if (Environment.TickCount64 - _hoverExpandStart >= AutoExpandMs)
            {
                ToggleExpand(target);
                _hoverExpandNode = null;
            }
        }
        else
        {
            _hoverExpandNode = null;
        }
    }

    private void AutoScrollEdge(int y)
    {
        if (y < EdgeZone)
            ScrollToY(_scroller.Offset - LineScrollAmount);
        else if (y > ViewHeight - EdgeZone)
            ScrollToY(_scroller.Offset + LineScrollAmount);
    }

    private void DrawDropIndicator(IDrawingContext ctx, Rectangle contentArea)
    {
        int index = _flatNodes.IndexOf(_dropTarget!);
        if (index < 0)
            return;

        var itemHeight = NodeHeight > 0 ? NodeHeight : Tokens.ControlHeight;
        int top = contentArea.Y + index * itemHeight - _scroller.Offset;
        int reserve = _contentHeight > contentArea.Height ? ScrollbarPainter.StripWidth : 0;
        int w = contentArea.Width - reserve;
        var color = Tokens.Primary.Base;

        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(InnerClipRadius)
        );
        if (_dropPos == TreeDropPosition.Into)
        {
            ctx.DrawRoundedRect(contentArea.X, top, w, itemHeight, SelectionRadius, color, 2f);
        }
        else
        {
            int lineY = _dropPos == TreeDropPosition.Before ? top : top + itemHeight;
            ctx.DrawLine(contentArea.X, lineY, contentArea.X + w, lineY, color, 2f);
        }
        ctx.RestoreState(state);
    }

    /// <summary>
    /// Move <paramref name="node"/> relative to <paramref name="target"/> per <paramref name="pos"/>,
    /// detaching it from its current parent first, then refresh. The convenience helper a
    /// <see cref="NodeDropped"/> handler typically calls. Invalid (self/descendant) moves are ignored.
    /// </summary>
    public void MoveNode(TreeNode node, TreeNode target, TreeDropPosition pos)
    {
        if (ReferenceEquals(node, target) || IsDescendant(target, node))
            return;

        var oldParent = FindParent(node);
        (oldParent?.Children ?? Nodes).Remove(node);

        if (pos == TreeDropPosition.Into)
        {
            target.Children.Add(node);
            target.IsExpanded = true;
        }
        else
        {
            var targetParent = FindParent(target);
            var list = targetParent?.Children ?? Nodes;
            int idx = list.IndexOf(target);
            if (idx < 0)
            {
                (oldParent?.Children ?? Nodes).Add(node); // target vanished — restore as root/sibling
                RefreshNodes();
                return;
            }
            list.Insert(pos == TreeDropPosition.After ? idx + 1 : idx, node);
        }

        RefreshNodes();
    }

    // ── Test seams ──
    internal bool IsDraggingForTest => _dragging;
    internal TreeDropPosition? DropPositionForTest => _dragging ? _dropPos : null;
    internal TreeNode? DropTargetForTest => _dropTarget;
}
