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
    // containers.md keyboard: 1% per arrow press, 10% with Shift.
    private const float NudgeStep = 1f;
    private const float ShiftNudgeStep = 10f;

    // The three-dot grip affordance is drawn geometry like an icon path.
    [ThemeExempt("grip-dot glyph radius — no radius token family applies at sub-2px scale")]
    private const float GripDotRadius = 1.4f;

    [ThemeExempt(
        "dot pitch of the grip glyph, paired to the fixed 1.4px dot radius — binding it to density-scaled "
            + "SpacingXs would distort the glyph while its dot size stays constant"
    )]
    private const float GripDotPitch = 4f;

    private const int VkShift = 0x10;
    private const int VkReturn = 0x0D;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;

    private readonly Resizable _owner;
    private bool _hover;

    // A real drag is in progress — distinguishes a drag-ending mouse-up from the double-click-reset
    // press, which returns before arming this.
    private bool _dragging;
    private float _grabOffset; // pointer offset from the band centre at grab, so it stays pinned
    private int _pressX; // press origin, handle-local — the SystemDragThreshold baseline
    private int _pressY;
    private long _lastPressTick; // managed double-click detection (WM_LBUTTONDBLCLK is not routed)

    /// <summary>Fires once when a pointer drag ends (mouse-up after a real drag started). The
    /// double-click reset and keyboard nudges/snaps never touch this — only a completed pointer
    /// drag commits.</summary>
    internal event System.Action? DragCompleted;

    public ResizableHandle(Resizable owner)
    {
        _owner = owner;
        Focusable = true;
        UsesBoxModel = true;
        UpdateCursor(owner.Orientation);
    }

    public int Index { get; set; }
    public bool ShowGrip { get; set; } = true;

    public ResizeHandleStyle HandleStyle { get; set; } = ResizeHandleStyle.Line;

    [ThemeExempt(
        "hover strength of the gap-handle tint. SelectionFill (the same accent at 14%) was reported as "
            + "hard to see on a 6px band, which is a narrower target than the list rows that token is sized for"
    )]
    private const float GapHoverAlpha = 0.22f;

    [ThemeExempt("pressed strength of the gap-handle tint; it has to read stronger than GapHoverAlpha")]
    private const float GapPressedAlpha = 0.45f;

    public void UpdateCursor(Orientation orientation) =>
        Cursor = orientation == Orientation.Horizontal ? CursorType.SizeWE : CursorType.SizeNS;

    // containers.md focus-visible: §6 ring around the full band rect.
    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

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

        // containers.md: double-click resets the pair to its initial split (150ms ease). Reset
        // instead of starting a drag — the second press's move events must not fight the tween.
        long now = Environment.TickCount64;
        bool isDoubleClick = now - _lastPressTick <= NativeMethods.GetDoubleClickTime();
        _lastPressTick = now;
        if (isDoubleClick)
        {
            // reportCommit: true — a reset (this double-click, or Enter below) settles the split at a
            // specific value, exactly like a drag ending, so it persists the same way.
            _owner.ResetHandle(Index, reportCommit: true);
            return;
        }

        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        _grabOffset = (horizontal ? x : y) - (horizontal ? Width : Height) / 2f;
        _pressX = x;
        _pressY = y;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        Invalidate();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (!IsPressed)
            return;
        // Below the system's click/drag tolerance this is jitter, not a drag: gate the resize on
        // the same condition as the commit flag, not just the flag, or a sub-threshold wobble would
        // nudge the pane visibly without ever persisting it — worse than either bug this guards
        // against. Only gates BEFORE the drag is confirmed (matching TabDragController's Pressed ->
        // Dragging latch): once _dragging is true, later moves must still track the pointer even if
        // it wanders back near the press point, or the resize would freeze there instead of following
        // the hand back.
        if (!_dragging && !SystemDragThreshold.Exceeds(x - _pressX, y - _pressY))
            return;
        _dragging = true;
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
        if (button == MouseButton.Left)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            if (_dragging)
            {
                _dragging = false;
                DragCompleted?.Invoke();
            }
        }
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        return OnKeyDown(keyCode, InputState.IsKeyDown(VkShift));
    }

    /// <summary>Test seam mirroring Slider's explicit-modifier overload: <c>GetKeyState</c> reads
    /// the real keyboard, which a headless test can't hold down.</summary>
    internal bool OnKeyDown(int keyCode, bool shift)
    {
        switch (keyCode)
        {
            case VkHome: // snap the pair to its min
                _owner.SnapHandle(Index, toMin: true);
                return true;
            case VkEnd: // snap the pair to its max
                _owner.SnapHandle(Index, toMin: false);
                return true;
            case VkReturn: // reset to the initial split (150ms ease-in-out); settles the split
                // the same as a drag ending does, so it commits too
                _owner.ResetHandle(Index, reportCommit: true);
                return true;
        }

        float step = shift ? ShiftNudgeStep : NudgeStep;
        float delta =
            _owner.Orientation == Orientation.Horizontal
                ? keyCode switch
                {
                    0x25 => -step, // VK_LEFT
                    0x27 => step, // VK_RIGHT
                    _ => 0f,
                }
                : keyCode switch
                {
                    0x26 => -step, // VK_UP
                    0x28 => step, // VK_DOWN
                    _ => 0f,
                };
        if (delta == 0f)
            return false;
        _owner.NudgeHandle(Index, delta);
        return true;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        if (HandleStyle == ResizeHandleStyle.Gap)
        {
            PaintGap(ctx, area);
            if (ShowGrip)
                PaintGrip(ctx, area);
            return;
        }

        bool horizontal = _owner.Orientation == Orientation.Horizontal;

        // CL-33 (containers.md states, D6 recipe): NO band fill ("a filled 8px bar reads as a
        // scrollbar"); hover dims the hairline toward the accent (a hint, not the full color) so
        // pressed/dragging stays the visibly STRONGER, full-accent step; while focused (no hover)
        // the hairline holds BorderHover so the target of arrow keys is evident.
        var lineColor =
            IsPressed ? Tokens.Primary.Base
            : _hover ? Color.Lerp(Tokens.Border, Tokens.Primary.Base, 0.6f)
            : IsFocusVisible ? Tokens.BorderHover
            : Tokens.Border;
        if (horizontal)
            ctx.FillRectangle(area.X + area.Width / 2f - 0.5f, area.Y, 1f, area.Height, lineColor);
        else
            ctx.FillRectangle(area.X, area.Y + area.Height / 2f - 0.5f, area.Width, 1f, lineColor);

        if (!ShowGrip)
            return;

        PaintGrip(ctx, area);
    }

    // Three dots along the band's long axis: a vertical split shows a horizontal row, a
    // horizontal split shows a vertical column. ForegroundMuted so the affordance stays visible
    // against either adjacent surface (a Border/Surface tint would vanish). Hover dims toward
    // the same accent as the hairline (D6 recipe); pressed/dragging is the full, stronger color.
    // Both styles paint through here so their dots cannot drift apart.
    private void PaintGrip(IDrawingContext ctx, Rectangle area)
    {
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        var dotColor =
            IsPressed ? Tokens.Primary.Base
            : _hover ? Color.Lerp(Tokens.ForegroundMuted, Tokens.Primary.Base, 0.6f)
            : Tokens.ForegroundMuted;
        const float radius = GripDotRadius;
        const float spacing = GripDotPitch;
        for (int i = -1; i <= 1; i++)
        {
            float dx = horizontal ? cx : cx + i * spacing;
            float dy = horizontal ? cy + i * spacing : cy;
            ctx.FillEllipse(dx - radius, dy - radius, 2 * radius, 2 * radius, dotColor);
        }
    }

    private void PaintGap(IDrawingContext ctx, Rectangle area)
    {
        if (!IsPressed && !_hover)
            return;
        var fill = Tokens.Primary.Base.WithAlpha((byte)(255 * (IsPressed ? GapPressedAlpha : GapHoverAlpha)));
        float radius = Math.Min(Tokens.RadiusSm, Math.Min(area.Width, area.Height) / 2f);
        ctx.FillRoundedRect(area.X, area.Y, area.Width, area.Height, radius, fill);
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
