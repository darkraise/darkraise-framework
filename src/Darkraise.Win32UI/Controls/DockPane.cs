namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// An inline edge-docked panel that takes layout space and pushes its siblings (it never overlays,
/// unlike <see cref="Drawer"/>/<see cref="Sheet"/>). Hosts a single <see cref="Content"/> control;
/// the docked extent is content-sized by default or a fixed <see cref="Extent"/>, and animates in/out
/// with <see cref="IsOpen"/>. Placed in a parent <see cref="DockLayout"/> (e.g. the AppShell's) so it
/// persists across page navigation.
/// </summary>
public class DockPane : Panel
{
    private readonly DockLayout _dock = new();
    private Control? _content;

    public DockPane()
    {
        Surface = SurfaceLevel.Sidebar;
        ShowBorder = false;
        Padding = new Padding(0);
        Layout = _dock;
    }

    /// <summary>Edge this pane anchors to. Drives the measured axis and the inner-edge divider/grip side.</summary>
    public DockEdge Edge { get; set; } = DockEdge.Right;

    /// <summary>Hosted content; in content-sized mode it determines the docked extent.</summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (value is not null)
            {
                Add(value);
                _dock.SetDockPosition(value, DockPosition.Fill);
            }
            RequestHostLayout();
        }
    }

    /// <summary>Fixed docked size in px (width for Right, height for Bottom). 0 (default) = content-sized.</summary>
    public int Extent { get; set; }

    /// <summary>Lower clamp for the docked extent (px). Default 0.</summary>
    public int MinExtent { get; set; }

    /// <summary>Upper clamp for the docked extent (px). Default int.MaxValue.</summary>
    public int MaxExtent { get; set; } = int.MaxValue;

    /// <summary>True when the docked axis is horizontal (Edge == Right) — the extent is the pane width.</summary>
    private bool Horizontal => Edge == DockEdge.Right;

    /// <summary>The natural (un-animated) docked extent before <see cref="MinExtent"/>/<see cref="MaxExtent"/> clamp.</summary>
    private protected virtual int NaturalExtent(Size available)
    {
        if (Extent > 0)
            return Extent;
        if (_content is null)
            return 0;
        var c = _content.MeasureOverride(available);
        return Horizontal ? c.Width : c.Height;
    }

    /// <summary>The extent to report this layout pass, after clamp and (Task 3) open-fraction scaling.</summary>
    private int EffectiveExtent(Size available) => System.Math.Clamp(NaturalExtent(available), MinExtent, ClampMax);

    private int ClampMax => MaxExtent <= 0 ? int.MaxValue : MaxExtent;

    public override Size MeasureOverride(Size available)
    {
        int extent = EffectiveExtent(available);
        return Horizontal ? new Size(extent, available.Height) : new Size(available.Width, extent);
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle area)
    {
        base.OnPaintForeground(ctx, area);
        // 1px divider on the INNER edge (facing the content): left for a Right pane, top for a Bottom pane.
        if (Horizontal)
            ctx.DrawLine(0.5f, 0, 0.5f, Height, Tokens.Border, 1f);
        else
            ctx.DrawLine(0, 0.5f, Width, 0.5f, Tokens.Border, 1f);
    }
}
