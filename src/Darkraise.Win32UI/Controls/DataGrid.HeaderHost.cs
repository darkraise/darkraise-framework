namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public partial class DataGrid
{
    private readonly HashSet<Control> _attachedHeaderControls = [];
    private Control? _hoveredHeaderControl;
    private Control? _pressedHeaderControl;
    private int _pressedHeaderCol = -1;

    private bool HasHeaderControls()
    {
        foreach (var c in Columns)
            if (c.HeaderContent is not null)
                return true;
        return false;
    }

    /// <summary>
    /// Idempotent per-paint reconcile: wire every referenced HeaderContent control as a visual node
    /// owned by the grid's window (propagating to composite subtrees) and detach orphans. Cheap
    /// (O(columns)); a no-op when no column hosts a control and none are attached.
    /// </summary>
    private void SyncHeaderControls()
    {
        if (_attachedHeaderControls.Count == 0 && !HasHeaderControls())
            return;

        var referenced = new HashSet<Control>();
        foreach (var col in Columns)
        {
            if (col.HeaderContent is not { } control)
                continue;
            referenced.Add(control);
            control.IsVisualNode = true;
            // Set OwnerWindow only while null so we re-attempt each paint until the grid has a window
            // (a column can be configured before the grid is shown), then stop.
            if (control.OwnerWindow is null)
            {
                control.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
                if (control is ContainerControl cc)
                    ContainerControl.PropagateVisualMode(cc);
            }
            _attachedHeaderControls.Add(control);
        }

        if (_attachedHeaderControls.Count != referenced.Count)
        {
            var orphans = new List<Control>();
            foreach (var c in _attachedHeaderControls)
                if (!referenced.Contains(c))
                    orphans.Add(c);
            foreach (var c in orphans)
            {
                DetachHeaderControl(c);
                _attachedHeaderControls.Remove(c);
                if (ReferenceEquals(_hoveredHeaderControl, c))
                    _hoveredHeaderControl = null;
                if (ReferenceEquals(_pressedHeaderControl, c))
                {
                    _pressedHeaderControl = null;
                    _pressedHeaderCol = -1;
                }
            }
        }
    }

    /// <summary>
    /// Recursively unregister ticking and clear the visual-node/owner wiring for a control and its
    /// subtree. Does NOT dispose — the consumer owns the instance and may reuse it (Detach-not-dispose).
    /// </summary>
    private static void DetachHeaderControl(Control control)
    {
        control.OwnerWindow?.FrameScheduler?.UnregisterContinuous(control);
        control.IsVisualNode = false;
        control.OwnerWindow = null;
        if (control is ContainerControl cc)
            foreach (var child in cc.Children)
                DetachHeaderControl(child);
    }

    protected override void OnDisposing()
    {
        foreach (var control in _attachedHeaderControls)
            DetachHeaderControl(control);
        _attachedHeaderControls.Clear();
        base.OnDisposing();
    }

    /// <summary>
    /// Render a hosted header control filling its header cell, clipped to the cell. Reuses the full
    /// box-model render pipeline so the consumer writes no render code.
    /// </summary>
    private void RenderHeaderControl(IDrawingContext ctx, Control control, int x, int originY, int cw)
    {
        control.Width = cw;
        control.Height = HeaderHeight;
        control.ArrangeOverride(new Layout.Rectangle(0, 0, cw, HeaderHeight));
        var state = ctx.SaveState();
        ctx.SetClip(x, originY, cw, HeaderHeight);
        ctx.Translate(x, originY);
        VisualTreeRenderer.Render(control, ctx, cw, HeaderHeight);
        ctx.RestoreState(state);
    }

    /// <summary>
    /// Resolve the deepest hit control within a header control's subtree (or the control itself for a
    /// leaf), plus the point local to that hit control, for a header pointer at grid coords (x, y).
    /// </summary>
    private (Control Target, int LocalX, int LocalY) HeaderControlHit(
        Control headerControl,
        int col,
        int x,
        int y,
        int[] colWidths,
        int bw
    )
    {
        var cell = HeaderCellRect(col, bw, colWidths);
        int lx = x - cell.X;
        int ly = y - cell.Y;
        var target = HitTestEngine.HitTest(headerControl, lx, ly) ?? headerControl;
        for (Control? c = target; c is not null && c != headerControl; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (target, lx, ly);
    }
}
