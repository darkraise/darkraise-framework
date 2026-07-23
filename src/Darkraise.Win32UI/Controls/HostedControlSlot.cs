namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Shared mechanism for hosting a real <see cref="Control"/> inside a slot — a DataGrid body cell or a
/// TreeView node row. Owns the captured explicit-size intent per hosted control and provides the render,
/// hit-test, and local-coordinate mapping that both consumers previously duplicated verbatim. Consumers
/// keep their own storage of <em>which</em> control is hosted where (cells vs nodes); the slot owns only
/// the size/centering/coordinate <em>mechanism</em>.
/// </summary>
/// <remarks>
/// Coordinate contract: a slot occupies a content rectangle in the consumer's own control coordinates.
/// The hosted control is arranged to its drawn size — the captured intended size when smaller than the
/// slot, otherwise the full slot — and centered within the slot. <see cref="Render"/> clips to the slot
/// then translates by the centering offset before drawing. <see cref="HitTest"/> and <see cref="Local"/>
/// map a consumer-coordinate pointer through the SAME centering offset (and down the subtree), so a click
/// resolves to exactly where the control was drawn. Render and hit-test therefore stay in lockstep by
/// construction — a single implementation, so they cannot drift apart.
/// </remarks>
internal sealed class HostedControlSlot
{
    // Each hosted control's requested size, captured once at host-creation time (consumers overwrite
    // Width/Height every render, which would otherwise erase the explicit-size flag). A control whose
    // intended size is smaller than its slot renders centered; otherwise it fills the slot.
    private readonly Dictionary<Control, (int? W, int? H)> _intent = [];

    /// <summary>Capture <paramref name="control"/>'s explicit-size intent once, at host-creation time.</summary>
    public void CaptureIntent(Control control) =>
        _intent[control] = (control.HasExplicitWidth ? control.Width : null, control.HasExplicitHeight ? control.Height : null);

    /// <summary>Forget a control's captured intent when it is detached or disposed.</summary>
    public void Forget(Control control) => _intent.Remove(control);

    private (int? W, int? H) Intent(Control control) => _intent.TryGetValue(control, out var intent) ? intent : (null, null);

    /// <summary>The drawn size and centering offset of a hosted control inside a slot, given its intended size.</summary>
    private static (int UseW, int UseH, int OffX, int OffY) Fit(int w, int h, int? intendedW, int? intendedH)
    {
        int useW = intendedW is int iw && iw > 0 && iw < w ? iw : w;
        int useH = intendedH is int ih && ih > 0 && ih < h ? ih : h;
        return (useW, useH, (w - useW) / 2, (h - useH) / 2);
    }

    private static void Arrange(Control control, int w, int h)
    {
        control.Width = w;
        control.Height = h;
        control.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    /// <summary>
    /// Size, arrange, clip, and render <paramref name="control"/> inside the slot at (x, y, w, h), reusing
    /// the full box-model render pipeline so the consumer writes no render code. With no captured intent the
    /// control fills the slot; a captured size smaller than the slot is centered within it.
    /// </summary>
    public void Render(IDrawingContext ctx, Control control, int x, int y, int w, int h)
    {
        var (iw, ih) = Intent(control);
        var (useW, useH, offX, offY) = Fit(w, h, iw, ih);
        Arrange(control, useW, useH);
        var state = ctx.SaveState();
        ctx.SetClip(x, y, w, h);
        ctx.Translate(x + offX, y + offY);
        VisualTreeRenderer.Render(control, ctx, useW, useH);
        ctx.RestoreState(state);
    }

    /// <summary>
    /// Resolve the deepest hit control within <paramref name="host"/>'s subtree (or the host itself for a
    /// leaf), plus the point local to that hit control, for a consumer-coordinate pointer at (x, y) over the
    /// slot at <paramref name="content"/>. The host is arranged to the slot first so hit-testing coordinates
    /// are valid even without a paint.
    /// </summary>
    public (Control Target, int LocalX, int LocalY) HitTest(Control host, Rectangle content, int x, int y)
    {
        var (iw, ih) = Intent(host);
        var (useW, useH, offX, offY) = Fit(content.Width, content.Height, iw, ih);
        Arrange(host, useW, useH);
        var target = HitTestEngine.HitTest(host, x - content.X - offX, y - content.Y - offY) ?? host;
        var (lx, ly) = Local(target, host, content, x, y);
        return (target, lx, ly);
    }

    /// <summary>
    /// Point local to <paramref name="target"/> (a node within <paramref name="host"/>'s subtree) for a
    /// consumer-coordinate pointer at (x, y), honoring the slot's centering offset. Shared by the press
    /// hit-test and the press-drag / release forwarding so all three use the SAME origin (a slider drag must
    /// match its press).
    /// </summary>
    public (int X, int Y) Local(Control target, Control host, Rectangle content, int x, int y)
    {
        var (iw, ih) = Intent(host);
        var (_, _, offX, offY) = Fit(content.Width, content.Height, iw, ih);
        int lx = x - content.X - offX;
        int ly = y - content.Y - offY;
        for (Control? c = target; c is not null && c != host; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (lx, ly);
    }
}
