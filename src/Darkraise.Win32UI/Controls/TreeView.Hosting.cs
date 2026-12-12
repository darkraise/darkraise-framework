namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public partial class TreeView
{
    // Realized hosted controls, keyed by node reference. The tree owns disposal.
    private readonly Dictionary<TreeNode, Control> _hosted = new(ReferenceEqualityComparer.Instance);

    // Shared hosting mechanism (size intent, render, hit-test, local mapping). The tree keeps its own
    // per-node ownership map above; the slot owns only the centering/coordinate machinery.
    private readonly HostedControlSlot _hostSlot = new();

    private Control? _pressedHost;
    private Control? _pressedHostTarget; // deepest hit within the pressed host's subtree
    private TreeNode? _pressedHostNode;

    private Control GetOrCreateHostedControl(TreeNode node)
    {
        if (!_hosted.TryGetValue(node, out var control))
        {
            control = node.HostedContent!;
            // Detached-host stamp (host-surface seam): rows rest on the tree's own SurfaceBase
            // plate when bordered; a borderless tree is transparent, so they rest on whatever the
            // tree itself rests on.
            control.HostSurfaceOverride ??= ShowBorder ? SurfaceLevel.Base : HostSurface;
            _hostSlot.CaptureIntent(control);
            _hosted[node] = control;
        }

        control.IsVisualNode = true;
        if (control.OwnerWindow is null)
        {
            control.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
            if (control is ContainerControl cc)
                ContainerControl.PropagateVisualMode(cc);
        }
        return control;
    }

    private void RenderHostedNode(IDrawingContext ctx, TreeNode node, Rectangle bounds)
    {
        var control = GetOrCreateHostedControl(node);
        _hostSlot.Render(ctx, control, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    /// <summary>The content rectangle (after the indent + expander) of a flat row, in control coordinates.</summary>
    private Rectangle ContentRectForIndex(int index)
    {
        var node = _flatNodes[index];
        int border = ShowBorder ? 1 : 0;
        var itemHeight = ItemHeight;
        int reserve = VisualContentHeight > ViewHeight ? ScrollbarPainter.StripWidth : 0;
        int contentX = border + NodeContentX(node);
        int y = border + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
        int contentW = Width - border - contentX - 4 - reserve;
        return new Rectangle(contentX, y, Math.Max(0, contentW), itemHeight);
    }

    internal Rectangle ContentRectForIndexForTest(int index) => ContentRectForIndex(index);

    /// <summary>
    /// The width the node's content paint (<c>PaintContent</c>, <c>ItemTemplate</c>, the structured label or a hosted
    /// control) receives at the current size and scroll state; 0 when the node is not in the flattened list or the tree
    /// has no width.
    /// </summary>
    public int RowTextWidth(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        int index = IndexOfFlat(node);
        if (index < 0 || Width <= 0)
            return 0;
        return ContentRectForIndex(index).Width;
    }

    private int IndexAt(int y)
    {
        return _reveal.FlatIndexAt(y + _scroller.Offset, ItemHeight, _flatNodes.Count);
    }

    /// <summary>Routes a left press into a hosted control. Returns true when the press was consumed.</summary>
    private bool TryHostedMouseDown(int x, int y)
    {
        int index = IndexAt(y);
        if (index < 0)
            return false;
        var node = _flatNodes[index];
        if (node.HostedContent is null)
            return false;
        var content = ContentRectForIndex(index);
        if (x < content.X || x >= content.X + content.Width)
            return false;

        var host = GetOrCreateHostedControl(node);
        var (target, lx, ly) = _hostSlot.HitTest(host, content, x, y);
        _pressedHost = host;
        _pressedHostTarget = target;
        _pressedHostNode = node;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        target.OnMouseDown(MouseButton.Left, lx, ly);
        Invalidate();
        return true;
    }

    private bool RouteHostedMouseMove(int x, int y)
    {
        if (_pressedHostTarget is null || _pressedHost is null || _pressedHostNode is null)
            return false;
        int index = IndexOfFlat(_pressedHostNode);
        if (index >= 0)
        {
            var content = ContentRectForIndex(index);
            var (lx, ly) = _hostSlot.Local(_pressedHostTarget, _pressedHost, content, x, y);
            _pressedHostTarget.OnMouseMove(lx, ly);
            Invalidate();
        }
        return true;
    }

    private bool RouteHostedMouseUp(int x, int y)
    {
        if (_pressedHostTarget is null || _pressedHost is null || _pressedHostNode is null)
            return false;
        int index = IndexOfFlat(_pressedHostNode);
        if (index >= 0)
        {
            var content = ContentRectForIndex(index);
            var (lx, ly) = _hostSlot.Local(_pressedHostTarget, _pressedHost, content, x, y);
            _pressedHostTarget.OnMouseUp(MouseButton.Left, lx, ly);
        }
        _pressedHost = null;
        _pressedHostTarget = null;
        _pressedHostNode = null;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
        return true;
    }

    /// <summary>Dispose hosted controls whose nodes are no longer anywhere in the tree.</summary>
    private void PruneHostedControls()
    {
        var alive = new HashSet<TreeNode>(ReferenceEqualityComparer.Instance);
        foreach (var root in Nodes)
            CollectNodes(root, alive);

        List<TreeNode>? dead = null;
        foreach (var node in _hosted.Keys)
            if (!alive.Contains(node))
                (dead ??= []).Add(node);

        if (dead is null)
            return;
        foreach (var node in dead)
            DisposeHosted(node);
    }

    private static void CollectNodes(TreeNode node, HashSet<TreeNode> set)
    {
        set.Add(node);
        foreach (var child in node.Children)
            CollectNodes(child, set);
    }

    private void DisposeHosted(TreeNode node)
    {
        if (!_hosted.Remove(node, out var control))
            return;
        if (ReferenceEquals(_pressedHost, control))
        {
            _pressedHost = null;
            _pressedHostTarget = null;
            _pressedHostNode = null;
        }
        _hostSlot.Forget(control);
        control.OwnerWindow = null;
        control.Dispose();
    }

    private void ClearHostedControls()
    {
        foreach (var control in _hosted.Values)
        {
            _hostSlot.Forget(control);
            control.OwnerWindow = null;
            control.Dispose();
        }
        _hosted.Clear();
        _pressedHost = null;
        _pressedHostTarget = null;
        _pressedHostNode = null;
    }

    protected override void OnDisposing()
    {
        base.OnDisposing();
        ClearHostedControls();
        _rowTooltip?.Dispose();
        _rowTooltip = null;
    }
}
