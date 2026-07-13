namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal sealed class DockPaneResizeGrip : Control
{
    internal const int Thickness = 8;

    private readonly DockPane _owner;
    private int _startScreen;
    private int _startExtent;

    public DockPaneResizeGrip(DockPane owner)
    {
        _owner = owner;
        Focusable = true;
        UsesBoxModel = true;
        Cursor = owner.Edge == DockEdge.Right ? CursorType.SizeWE : CursorType.SizeNS;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    public override Size MeasureOverride(Size available) =>
        _owner.Edge == DockEdge.Right
            ? new Size(Thickness, available.Height < int.MaxValue / 2 ? available.Height : Thickness)
            : new Size(available.Width < int.MaxValue / 2 ? available.Width : Thickness, Thickness);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;
        NativeMethods.GetCursorPos(out var p);
        _startScreen = _owner.Edge == DockEdge.Right ? p.X : p.Y;
        _startExtent = _owner.CurrentExtentForGrip;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (!IsPressed)
            return;
        NativeMethods.GetCursorPos(out var p);
        int now = _owner.Edge == DockEdge.Right ? p.X : p.Y;
        // The cursor delta is physical screen px; the pane extent is logical.
        float scale = (OwnerWindow ?? FindOwnerWindow())?.DpiScale ?? 1f;
        _owner.SetExtentFromDrag(_startExtent - DpiUtil.ToLogical(now - _startScreen, scale));
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Left && IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle area)
    {
        bool active = IsPressed || IsHovered || IsFocusVisible;
        var dot = active ? Tokens.Primary.Base : Tokens.ForegroundMuted;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        const float r = 1.4f;
        const float spacing = 4f;
        bool isRightEdge = _owner.Edge == DockEdge.Right;
        for (int i = -1; i <= 1; i++)
        {
            float dx = isRightEdge ? cx : cx + i * spacing;
            float dy = isRightEdge ? cy + i * spacing : cy;
            ctx.FillEllipse(dx - r, dy - r, 2 * r, 2 * r, dot);
        }
    }
}
