namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class Divider : Control
{
    public Divider()
    {
        UsesBoxModel = true;
    }

    private Orientation _orientation = Orientation.Horizontal;

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            Invalidate();
            RequestHostLayout(); // measure swaps the stretch/1px axes with the orientation
        }
    }

    private bool? _onOverlay;

    /// <summary>
    /// True when this divider is hosted on a <c>SurfaceOverlay</c>-family surface (popover, menu,
    /// dropdown list) — <c>Border</c> sinks below the §10 2:1 hairline floor there in every palette
    /// and mode, so the stroke escalates to <c>ForegroundSubtle</c> instead (design-system.md §10's own
    /// "decorative mark" token, verified ≥ 2:1 against <c>SurfaceOverlay</c> everywhere). Unset, it
    /// resolves from <see cref="Control.HostSurface"/> (overlay rungs escalate); an explicit set
    /// still wins for hosts the walk cannot see.
    /// </summary>
    public bool OnOverlay
    {
        get => _onOverlay ?? HostSurface.IsOverlayFamily();
        set
        {
            if (_onOverlay == value)
                return;
            _onOverlay = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Orientation == Orientation.Horizontal)
            Renderer.DrawDivider(
                ctx,
                contentArea.X,
                contentArea.Y + contentArea.Height / 2f,
                contentArea.X + contentArea.Width,
                contentArea.Y + contentArea.Height / 2f,
                OnOverlay
            );
        else
            Renderer.DrawDivider(
                ctx,
                contentArea.X + contentArea.Width / 2f,
                contentArea.Y,
                contentArea.X + contentArea.Width / 2f,
                contentArea.Y + contentArea.Height,
                OnOverlay
            );
    }

    public override Size MeasureOverride(Size available)
    {
        // Under an unbounded constraint (e.g. inside a ScrollViewer) stretching would return int.MaxValue
        // and overflow the host's extent accumulation; fall back to a small finite length instead.
        int stretchW = available.Width < int.MaxValue / 2 ? available.Width : 24;
        int stretchH = available.Height < int.MaxValue / 2 ? available.Height : 24;
        return Orientation == Orientation.Horizontal
            ? new Size(HasExplicitWidth ? Width : stretchW, Height > 0 ? Height : 1)
            : new Size(Width > 0 ? Width : 1, HasExplicitHeight ? Height : stretchH);
    }
}
