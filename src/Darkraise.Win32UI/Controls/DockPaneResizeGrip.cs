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

    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    // §10: the grip was a focusable-but-keyboard-dead tab stop. Arrows move the pane edge in the
    // arrow's screen direction; the step is the grip's own band thickness (the one size this
    // control already owns), so a press moves the edge by exactly one grab-band.
    internal bool NudgeByKey(int keyCode)
    {
        bool rightEdge = _owner.Edge == DockEdge.Right;
        int delta = keyCode switch
        {
            0x25 when rightEdge => +Thickness, // VK_LEFT — edge moves left, pane grows
            0x27 when rightEdge => -Thickness, // VK_RIGHT — pane shrinks
            0x26 when !rightEdge => +Thickness, // VK_UP — bottom pane grows
            0x28 when !rightEdge => -Thickness, // VK_DOWN — bottom pane shrinks
            _ => 0,
        };
        if (delta == 0)
            return false;
        _owner.SetExtentFromDrag(_owner.CurrentExtentForGrip + delta);
        return true;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        return NudgeByKey(keyCode);
    }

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

    [ThemeExempt(
        "the 4px dot pitch is spec-fixed grip-glyph geometry — containers.md:232: 'three 3px dots spaced 4px "
            + "along the band's long axis' (DockPane's grip mirrors Resizable's per CL-33); glyph geometry like an "
            + "icon path, not layout spacing"
    )]
    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle area)
    {
        // Resizable's grip rule (CL-33, D6 recipe): rest ForegroundMuted, hover dims toward the
        // accent (a hint, not the full color) so pressed/dragging stays the visibly STRONGER,
        // full-accent step — never mere hover/focus (focus-visible is the §6 ring above).
        var dot =
            IsPressed ? Tokens.Primary.Base
            : IsHovered ? Color.Lerp(Tokens.ForegroundMuted, Tokens.Primary.Base, 0.6f)
            : Tokens.ForegroundMuted;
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
