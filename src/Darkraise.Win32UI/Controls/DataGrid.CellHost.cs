namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public partial class DataGrid
{
    // Realized cell controls: one instance per (column, row item). The inner map is keyed by row-item
    // reference so value-equal record rows don't collide. The grid owns every instance it builds.
    private readonly Dictionary<DataGridColumn, Dictionary<object, Control>> _cellControls = [];

    // The consumer's requested size for each hosted cell control, captured ONCE at build time (the
    // grid overwrites Width/Height every paint, which would otherwise erase the explicit-size flag).
    // A control with an explicit size smaller than the cell renders centered; otherwise it fills.
    private readonly Dictionary<Control, (int? W, int? H)> _hostedIntent = [];
    private Control? _hoveredCellControl;
    private Control? _pressedCellControl; // the deepest hit target within the pressed cell's control subtree
    private Control? _pressedCellHost; // the cell-level control (== _pressedCellControl for a leaf)
    private int _pressedCellRow = -1;
    private int _pressedCellCol = -1;

    private void ClearPressedCellControl()
    {
        _pressedCellControl = null;
        _pressedCellHost = null;
        _pressedCellRow = _pressedCellCol = -1;
    }

    private bool ColumnHostsCellControl(int col) => col >= 0 && col < Columns.Count && Columns[col].CellControl is not null;

    /// <summary>
    /// Lazily builds (and attaches) the control hosting <paramref name="col"/>'s cell for
    /// <paramref name="item"/>, caching one instance per item. Re-attempts the owner-window wiring on
    /// every call (cheap, idempotent) so a control built before the grid is shown still attaches once
    /// the window exists.
    /// </summary>
    private Control GetOrCreateCellControl(DataGridColumn col, object item)
    {
        if (!_cellControls.TryGetValue(col, out var byItem))
        {
            byItem = new Dictionary<object, Control>(ReferenceEqualityComparer.Instance);
            _cellControls[col] = byItem;
        }
        if (!byItem.TryGetValue(item, out var control))
        {
            control = col.CellControl!(item);
            // Detached-host stamp (host-surface seam): cells rest on the grid's own SurfaceBase
            // plate, which the OwnerWindow-only attach hides from the HostSurface parent walk.
            control.HostSurfaceOverride ??= SurfaceLevel.Base;
            _hostedIntent[control] = (
                control.HasExplicitWidth ? control.Width : null,
                control.HasExplicitHeight ? control.Height : null
            );
            byItem[item] = control;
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

    /// <summary>Detach and dispose every realized cell control. The grid created them, so it owns disposal.</summary>
    private void ClearCellControls()
    {
        if (_cellControls.Count == 0)
            return;
        foreach (var byItem in _cellControls.Values)
        foreach (var control in byItem.Values)
        {
            if (ReferenceEquals(_hoveredCellControl, control))
                _hoveredCellControl = null;
            if (ReferenceEquals(_pressedCellControl, control) || ReferenceEquals(_pressedCellHost, control))
                ClearPressedCellControl();
            DetachHeaderControl(control); // shared detach: unregister tick, clear visual-node/owner, recurse
            _hostedIntent.Remove(control);
            control.Dispose();
        }
        _cellControls.Clear();
    }

    /// <summary>Renders a hosted body cell control, honoring its captured explicit-size intent (centered when smaller).</summary>
    private void RenderCellControl(IDrawingContext ctx, Control control, int x, int y, int w, int h)
    {
        var (iw, ih) = _hostedIntent.TryGetValue(control, out var intent) ? intent : (null, null);
        RenderHostedControl(ctx, control, x, y, w, h, iw, ih);
    }

    /// <summary>
    /// Size, arrange, clip, and render a hosted control inside a cell (header or body), reusing the full
    /// box-model render pipeline so the consumer writes no render code. With no intended size the control
    /// fills the cell; an intended size smaller than the cell is centered within it.
    /// </summary>
    private static void RenderHostedControl(
        IDrawingContext ctx,
        Control control,
        int x,
        int y,
        int w,
        int h,
        int? intendedW = null,
        int? intendedH = null
    )
    {
        var (useW, useH, offX, offY) = HostedFit(w, h, intendedW, intendedH);
        ArrangeHostedControl(control, useW, useH);
        var state = ctx.SaveState();
        ctx.SetClip(x, y, w, h);
        ctx.Translate(x + offX, y + offY);
        VisualTreeRenderer.Render(control, ctx, useW, useH);
        ctx.RestoreState(state);
    }

    /// <summary>The drawn size and centering offset of a hosted control inside a cell, given its intended size.</summary>
    private static (int UseW, int UseH, int OffX, int OffY) HostedFit(int w, int h, int? intendedW, int? intendedH)
    {
        int useW = intendedW is int iw && iw > 0 && iw < w ? iw : w;
        int useH = intendedH is int ih && ih > 0 && ih < h ? ih : h;
        return (useW, useH, (w - useW) / 2, (h - useH) / 2);
    }

    private static void ArrangeHostedControl(Control control, int w, int h)
    {
        control.Width = w;
        control.Height = h;
        control.ArrangeOverride(new Layout.Rectangle(0, 0, w, h));
    }

    /// <summary>
    /// Resolve the deepest hit control within a cell control's subtree (or the control itself for a
    /// leaf), plus the point local to that hit control, for a body pointer at grid coords (x, y). The
    /// host is arranged to the cell first so hit-testing coordinates are valid even without a paint.
    /// </summary>
    private (Control Target, int LocalX, int LocalY) CellControlHit(Control hostControl, int displayRow, int col, int x, int y)
    {
        var cell = CellRect(displayRow, col, EditorContentArea) ?? new Layout.Rectangle(0, 0, 0, 0);
        var (iw, ih) = _hostedIntent.TryGetValue(hostControl, out var intent) ? intent : (null, null);
        var (useW, useH, offX, offY) = HostedFit(cell.Width, cell.Height, iw, ih);
        ArrangeHostedControl(hostControl, useW, useH);
        var target = HitTestEngine.HitTest(hostControl, x - cell.X - offX, y - cell.Y - offY) ?? hostControl;
        var (lx, ly) = CellControlLocal(target, hostControl, displayRow, col, x, y);
        return (target, lx, ly);
    }

    /// <summary>
    /// Point local to <paramref name="target"/> (a node within <paramref name="host"/>'s subtree) for a
    /// grid pointer at (x, y), honoring the cell's centering offset. Shared by the press hit-test and the
    /// press-drag / release forwarding so all three use the SAME origin (a slider drag must match its press).
    /// </summary>
    private (int X, int Y) CellControlLocal(Control target, Control host, int displayRow, int col, int x, int y)
    {
        var cell = CellRect(displayRow, col, EditorContentArea) ?? new Layout.Rectangle(0, 0, 0, 0);
        var (iw, ih) = _hostedIntent.TryGetValue(host, out var intent) ? intent : (null, null);
        var (_, _, offX, offY) = HostedFit(cell.Width, cell.Height, iw, ih);
        int lx = x - cell.X - offX;
        int ly = y - cell.Y - offY;
        for (Control? c = target; c is not null && c != host; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (lx, ly);
    }
}
