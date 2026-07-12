namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The draggable divider between two <see cref="Resizable"/> panels. It is a focusable leaf so it is
/// the unambiguous hit-test target over its band, owns the resize cursor, and drives the drag through
/// mouse capture (the pointer can leave the band mid-drag). Renders a hairline with an optional grip.
/// </summary>
internal sealed class ResizableHandle : Control
{
    private const float NudgeStep = 5f; // percent per arrow-key press

    private readonly Resizable _owner;
    private bool _hover;
    private float _grabOffset; // pointer offset from the band centre at grab, so it stays pinned

    public ResizableHandle(Resizable owner)
    {
        _owner = owner;
        Focusable = true;
        UsesBoxModel = true;
        UpdateCursor(owner.Orientation);
    }

    public int Index { get; set; }
    public bool ShowGrip { get; set; } = true;

    public void UpdateCursor(Orientation orientation) =>
        Cursor = orientation == Orientation.Horizontal ? CursorType.SizeWE : CursorType.SizeNS;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        _hover = true;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hover = false;
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        _grabOffset = (horizontal ? x : y) - (horizontal ? Width : Height) / 2f;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (!IsPressed)
            return;
        // x/y are handle-local; add the handle's own arranged offset to get the pointer position in
        // the owner's content space (stable even as the handle is re-arranged mid-drag), then remove
        // the grab offset so the band stays pinned under the original grab point (no first-move snap).
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        float pointer = (horizontal ? x + X : y + Y) - _grabOffset;
        _owner.ResizeFromHandle(Index, pointer);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        float delta =
            _owner.Orientation == Orientation.Horizontal
                ? keyCode switch
                {
                    0x25 => -NudgeStep, // VK_LEFT
                    0x27 => NudgeStep, // VK_RIGHT
                    _ => 0f,
                }
                : keyCode switch
                {
                    0x26 => -NudgeStep, // VK_UP
                    0x28 => NudgeStep, // VK_DOWN
                    _ => 0f,
                };
        if (delta == 0f)
            return false;
        _owner.NudgeHandle(Index, delta);
        return true;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        bool active = IsPressed || _hover || IsFocusVisible;

        if (active)
            ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, Tokens.Surface3);

        var lineColor = active ? Tokens.Primary.Base : Tokens.Border;
        if (horizontal)
            ctx.FillRectangle(area.X + area.Width / 2f - 0.5f, area.Y, 1f, area.Height, lineColor);
        else
            ctx.FillRectangle(area.X, area.Y + area.Height / 2f - 0.5f, area.Width, 1f, lineColor);

        if (!ShowGrip)
            return;

        // Three dots along the band's long axis: a vertical split shows a horizontal row, a
        // horizontal split shows a vertical column. ForegroundMuted so the affordance stays visible
        // against either adjacent surface (a Border/Surface tint would vanish).
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        var dotColor = active ? Tokens.Primary.Base : Tokens.ForegroundMuted;
        const float radius = 1.4f;
        const float spacing = 4f;
        for (int i = -1; i <= 1; i++)
        {
            float dx = horizontal ? cx : cx + i * spacing;
            float dy = horizontal ? cy + i * spacing : cy;
            ctx.FillEllipse(dx - radius, dy - radius, 2 * radius, 2 * radius, dotColor);
        }
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);

    internal void BeginDragForTest(int x, int y)
    {
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        _grabOffset = (horizontal ? x : y) - (horizontal ? Width : Height) / 2f;
    }

    internal void DragToForTest(int x, int y)
    {
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        float pointer = (horizontal ? x + X : y + Y) - _grabOffset;
        _owner.ResizeFromHandle(Index, pointer);
    }

    internal void KeyDownForTest(int keyCode) => OnKeyDown(keyCode);
}
