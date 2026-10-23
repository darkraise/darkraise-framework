namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public partial class TreeView
{
    private const long AutoExpandMs = 700;
    private const int EdgeZone = 16;

    private bool _dragArmed;
    private int _dragStartX;
    private int _dragStartY;
    private TreeNode? _dragPressNode;

    private bool _dragging;
    private ReadOnlyCollection<TreeNode> _dragNodes = ReadOnlyCollection<TreeNode>.Empty;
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

    /// <summary>True from the moment a press travels past the drag threshold until the drop or cancel.</summary>
    protected bool IsDraggingNodes => _dragging;

    /// <summary>The nodes the drag carries; empty while there is no drag.</summary>
    protected IReadOnlyList<TreeNode> DraggedNodes => _dragNodes;

    /// <summary>Where a drop would land and how, or null while there is no drag or the pointer is off every row.</summary>
    protected (TreeNode Target, TreeDropPosition Position)? PendingDrop =>
        _dragging && _dropTarget is { } target ? (target, _dropPos) : null;

    /// <summary>The pointer's last position, in this control's coordinates.</summary>
    protected (int X, int Y) PointerPosition => (_mouseX, _mouseY);

    /// <summary>
    /// Where <paramref name="node"/>'s row is painted inside <paramref name="contentArea"/>, less the scrollbar strip
    /// when it shows, or null when the node is not in the flattened list (collapsed away or not in the tree).
    /// </summary>
    protected Rectangle? RowBounds(TreeNode node, Rectangle contentArea)
    {
        ArgumentNullException.ThrowIfNull(node);
        int index = IndexOfFlat(node);
        if (index < 0)
            return null;
        var itemHeight = ItemHeight;
        int top = contentArea.Y + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
        int reserve = VisualContentHeight > contentArea.Height ? ScrollbarPainter.StripWidth : 0;
        return new Rectangle(contentArea.X, top, contentArea.Width - reserve, itemHeight);
    }

    /// <summary>The bounds PaintRow hands the item template for <paramref name="node"/>: its row past the indent, expander and checkbox column, less the trailing 4 px; null as RowBounds.</summary>
    protected Rectangle? RowContentBounds(TreeNode node, Rectangle contentArea)
    {
        if (RowBounds(node, contentArea) is not { } row)
            return null;
        int x = NodeContentX(node);
        return new Rectangle(row.X + x, row.Y, Math.Max(0, row.Width - x - 4), row.Height);
    }

    /// <summary>
    /// Paints where the pending drop lands, in the foreground pass. The default is a 2 px accent line between rows,
    /// or a 2 px outline round a row being dropped into.
    /// </summary>
    protected virtual void PaintDropIndicator(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_dropTarget is not null)
            DrawDropIndicator(ctx, contentArea, _dropTarget, _dropPos);
    }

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
            // A press whose capture was lost or handed to a popup never sees its mouse-up, and must not start a drag on
            // a later hover.
            if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && !router.IsPressHeldBy(this))
            {
                _dragArmed = false;
                _dragPressNode = null;
                return false;
            }
            if (!SystemDragThreshold.Exceeds(x - _dragStartX, y - _dragStartY))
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
        List<TreeNode> carried = _selected.Contains(pressNode) ? new List<TreeNode>(_selected) : [pressNode];
        _dragNodes = carried.AsReadOnly();
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
    }

    /// <summary>Resolve the drop target + position for a pointer at (x, y), or null when off any row.</summary>
    private (TreeNode Target, TreeDropPosition Pos)? ResolveDrop(int x, int y)
    {
        int index = IndexAt(y);
        if (index < 0)
            return null;

        var itemHeight = ItemHeight;
        int rowTop = (ShowBorder ? 1 : 0) + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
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
        _dragNodes = ReadOnlyCollection<TreeNode>.Empty;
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
                ToggleExpand(target, animate: false);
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

    private void DrawDropIndicator(IDrawingContext ctx, Rectangle contentArea, TreeNode target, TreeDropPosition position)
    {
        if (RowBounds(target, contentArea) is not { } row)
            return;

        int top = row.Y;
        int itemHeight = row.Height;
        int w = row.Width;
        var color = Tokens.Primary.Base;

        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(InnerClipRadius)
        );
        if (position == TreeDropPosition.Into)
        {
            ctx.DrawRoundedRect(contentArea.X, top, w, itemHeight, SelectionRadius, color, 2f);
        }
        else
        {
            int lineY = position == TreeDropPosition.Before ? top : top + itemHeight;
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
