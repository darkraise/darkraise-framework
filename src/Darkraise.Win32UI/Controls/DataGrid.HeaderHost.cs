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
            // Detached-host stamp (host-surface seam): header cells rest on the SurfaceHeader band.
            control.HostSurfaceOverride ??= SurfaceLevel.Header;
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
        ClearCellControls();
        base.OnDisposing();
    }

    /// <summary>
    /// Render a hosted header control filling its header cell, clipped to the cell. Reuses the full
    /// box-model render pipeline so the consumer writes no render code.
    /// </summary>
    private void RenderHeaderControl(IDrawingContext ctx, Control control, DataGridColumn col, int x, int originY, int cw)
    {
        var (useW, useH, offX, offY) = HeaderControlFit(control, col, cw);
        control.SetAuthoredWidth(useW);
        control.SetAuthoredHeight(useH);
        control.ArrangeOverride(new Layout.Rectangle(0, 0, useW, useH));
        var state = ctx.SaveState();
        ctx.SetClip(x, originY, cw, HeaderHeight);
        ctx.Translate(x + offX, originY + offY);
        VisualTreeRenderer.Render(control, ctx, useW, useH);
        ctx.RestoreState(state);
    }

    /// <summary>
    /// Size + position of a hosted header control within its header cell, per the column's header
    /// alignment. Left (the default) FILLS the cell inset by <see cref="HeaderPaddingH"/> on both
    /// sides (content draws at its own left, past the density-driven gap); Center/Right MEASURE the
    /// control and align it (centered vertically) so e.g. a bare select-all checkbox can sit in the
    /// middle of the header cell. <see cref="HeaderControlHit"/> calls this SAME method, so the
    /// inset can never drift between render and hit-test.
    /// </summary>
    private (int UseW, int UseH, int OffX, int OffY) HeaderControlFit(Control control, DataGridColumn col, int cw)
    {
        var align = col.EffectiveHeaderAlignment;
        if (align == DataGridColumnAlignment.Left)
        {
            int pad = HeaderPaddingH;
            return (Math.Max(0, cw - pad * 2), HeaderHeight, pad, 0);
        }

        var desired = control.Measure(new Layout.Size(cw, HeaderHeight));
        int useW = desired.Width > 0 && desired.Width < cw ? desired.Width : cw;
        int useH = desired.Height > 0 && desired.Height < HeaderHeight ? desired.Height : HeaderHeight;
        int offX = align == DataGridColumnAlignment.Right ? cw - useW : (cw - useW) / 2;
        int offY = (HeaderHeight - useH) / 2;
        return (useW, useH, offX, offY);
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
        var (useW, useH, offX, offY) = HeaderControlFit(headerControl, Columns[col], cell.Width);
        headerControl.SetAuthoredWidth(useW);
        headerControl.SetAuthoredHeight(useH);
        headerControl.ArrangeOverride(new Layout.Rectangle(0, 0, useW, useH));
        int lx = x - cell.X - offX;
        int ly = y - cell.Y - offY;
        var target = HitTestEngine.HitTest(headerControl, lx, ly) ?? headerControl;
        for (Control? c = target; c is not null && c != headerControl; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (target, lx, ly);
    }
}
