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

    // Shared hosting mechanism (size intent, render, hit-test, local mapping). The grid keeps its own
    // per-cell ownership map above; the slot owns only the centering/coordinate machinery.
    private readonly HostedControlSlot _cellSlot = new();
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
            _cellSlot.CaptureIntent(control);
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
            _cellSlot.Forget(control);
            control.Dispose();
        }
        _cellControls.Clear();
    }

    /// <summary>Renders a hosted body cell control, honoring its captured explicit-size intent (centered when smaller).</summary>
    private void RenderCellControl(IDrawingContext ctx, Control control, int x, int y, int w, int h) =>
        _cellSlot.Render(ctx, control, x, y, w, h);

    /// <summary>
    /// Resolve the deepest hit control within a cell control's subtree (or the control itself for a
    /// leaf), plus the point local to that hit control, for a body pointer at grid coords (x, y). The
    /// grid owns the cell rectangle (inset via <see cref="CellContentRect"/>, the same rect the render
    /// site uses); the slot owns the arrange + centering + hit mechanism.
    /// </summary>
    private (Control Target, int LocalX, int LocalY) CellControlHit(Control hostControl, int displayRow, int col, int x, int y)
    {
        var cell = CellRect(displayRow, col, EditorContentArea) ?? new Layout.Rectangle(0, 0, 0, 0);
        return _cellSlot.HitTest(hostControl, CellContentRect(cell.X, cell.Y, cell.Width, cell.Height), x, y);
    }

    /// <summary>
    /// Point local to <paramref name="target"/> (a node within <paramref name="host"/>'s subtree) for a
    /// grid pointer at (x, y), honoring the cell's centering offset. Shared by the press hit-test and the
    /// press-drag / release forwarding so all three use the SAME origin (a slider drag must match its press).
    /// </summary>
    private (int X, int Y) CellControlLocal(Control target, Control host, int displayRow, int col, int x, int y)
    {
        var cell = CellRect(displayRow, col, EditorContentArea) ?? new Layout.Rectangle(0, 0, 0, 0);
        return _cellSlot.Local(target, host, CellContentRect(cell.X, cell.Y, cell.Width, cell.Height), x, y);
    }
}
