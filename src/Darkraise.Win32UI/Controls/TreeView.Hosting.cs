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

    // Each hosted control's requested size, captured once (the tree overwrites Width/Height every
    // render, which would otherwise erase the explicit-size flag). Smaller-than-cell renders centered.
    private readonly Dictionary<Control, (int? W, int? H)> _hostedIntent = [];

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
            _hostedIntent[control] = (
                control.HasExplicitWidth ? control.Width : null,
                control.HasExplicitHeight ? control.Height : null
            );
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
        var (iw, ih) = _hostedIntent.TryGetValue(control, out var intent) ? intent : (null, null);
        RenderHostedControl(ctx, control, bounds.X, bounds.Y, bounds.Width, bounds.Height, iw, ih);
    }

    private static void RenderHostedControl(
        IDrawingContext ctx,
        Control control,
        int x,
        int y,
        int w,
        int h,
        int? intendedW,
        int? intendedH
    )
    {
        var (useW, useH, offX, offY) = HostedFit(w, h, intendedW, intendedH);
        control.Width = useW;
        control.Height = useH;
        control.ArrangeOverride(new Rectangle(0, 0, useW, useH));
        var state = ctx.SaveState();
        ctx.SetClip(x, y, w, h);
        ctx.Translate(x + offX, y + offY);
        VisualTreeRenderer.Render(control, ctx, useW, useH);
        ctx.RestoreState(state);
    }

    private static (int UseW, int UseH, int OffX, int OffY) HostedFit(int w, int h, int? intendedW, int? intendedH)
    {
        int useW = intendedW is int iw && iw > 0 && iw < w ? iw : w;
        int useH = intendedH is int ih && ih > 0 && ih < h ? ih : h;
        return (useW, useH, (w - useW) / 2, (h - useH) / 2);
    }

    /// <summary>The content rectangle (after the indent + expander) of a flat row, in control coordinates.</summary>
    private Rectangle ContentRectForIndex(int index)
    {
        var node = _flatNodes[index];
        int border = ShowBorder ? 1 : 0;
        var itemHeight = ItemHeight;
        int reserve = _contentHeight > ViewHeight ? ScrollbarPainter.StripWidth : 0;
        int contentX = border + NodeContentX(node);
        int y = border + index * itemHeight - _scroller.Offset;
        int contentW = Width - border - contentX - 4 - reserve;
        return new Rectangle(contentX, y, Math.Max(0, contentW), itemHeight);
    }

    internal Rectangle ContentRectForIndexForTest(int index) => ContentRectForIndex(index);

    private (Control Target, int LocalX, int LocalY) HostedHitAt(Control host, Rectangle content, int x, int y)
    {
        var (iw, ih) = _hostedIntent.TryGetValue(host, out var intent) ? intent : (null, null);
        var (useW, useH, offX, offY) = HostedFit(content.Width, content.Height, iw, ih);
        host.Width = useW;
        host.Height = useH;
        host.ArrangeOverride(new Rectangle(0, 0, useW, useH));
        var target = HitTestEngine.HitTest(host, x - content.X - offX, y - content.Y - offY) ?? host;
        var (lx, ly) = HostedLocal(target, host, content, x, y);
        return (target, lx, ly);
    }

    private (int X, int Y) HostedLocal(Control target, Control host, Rectangle content, int x, int y)
    {
        var (iw, ih) = _hostedIntent.TryGetValue(host, out var intent) ? intent : (null, null);
        var (_, _, offX, offY) = HostedFit(content.Width, content.Height, iw, ih);
        int lx = x - content.X - offX;
        int ly = y - content.Y - offY;
        for (Control? c = target; c is not null && c != host; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (lx, ly);
    }

    private int IndexAt(int y)
    {
        var itemHeight = ItemHeight;
        int index = (y + _scroller.Offset) / itemHeight;
        return index >= 0 && index < _flatNodes.Count ? index : -1;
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
        var (target, lx, ly) = HostedHitAt(host, content, x, y);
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
        int index = _flatNodes.IndexOf(_pressedHostNode);
        if (index >= 0)
        {
            var content = ContentRectForIndex(index);
            var (lx, ly) = HostedLocal(_pressedHostTarget, _pressedHost, content, x, y);
            _pressedHostTarget.OnMouseMove(lx, ly);
            Invalidate();
        }
        return true;
    }

    private bool RouteHostedMouseUp(int x, int y)
    {
        if (_pressedHostTarget is null || _pressedHost is null || _pressedHostNode is null)
            return false;
        int index = _flatNodes.IndexOf(_pressedHostNode);
        if (index >= 0)
        {
            var content = ContentRectForIndex(index);
            var (lx, ly) = HostedLocal(_pressedHostTarget, _pressedHost, content, x, y);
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
        _hostedIntent.Remove(control);
        control.OwnerWindow = null;
        control.Dispose();
    }

    private void ClearHostedControls()
    {
        foreach (var control in _hosted.Values)
        {
            _hostedIntent.Remove(control);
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
    }
}
