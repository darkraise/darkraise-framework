using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Canvas;

[Flags]
public enum CanvasInputEffect : byte
{
    None = 0,
    ViewChanged = 1,
    BeginCapture = 2,
    EndCapture = 4,
    ToolPointerDown = 8,
    ToolPointerMove = 16,
    ToolPointerUp = 32,
}

public readonly record struct CanvasInputOutcome(
    CanvasInputEffect Effect,
    CanvasViewState View,
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "'Pointer' here is the input-device sense, matching CanvasPointerEvent and the "
            + "ToolPointerDown/Move/Up effects; nothing in this type refers to a memory pointer."
    )]
        CanvasPointerEvent Pointer
);

/// <summary>
/// The whole of the canvas input state machine, kept out of CanvasControl so wheel, pan and cursor
/// transitions are testable without a window (doc 12 §Document canvas, FR-UI-01). Coordinates arrive
/// as the framework delivers them, and are converted once here, because CanvasViewState works in
/// physical device pixels. The two paths do NOT agree on origin: InputRouter converts the button events
/// to control-local coordinates, while Window.HandleRetainedMouseWheel passes window-client ones. The
/// caller is responsible for handing this type control-local coordinates on both paths — CanvasControl
/// converts the wheel before it gets here.
/// </summary>
public sealed class CanvasInputReducer
{
    /// <summary>Win32 WHEEL_DELTA. One notch; high-resolution wheels report fractions of it.</summary>
    public const double WheelDelta = 120.0;

    /// <summary>Physical pixels the view travels per wheel notch when the wheel is not zooming.</summary>
    public const double ScrollPhysicalPixelsPerNotch = 120.0;

    private const int RawWheelDelta = (int)WheelDelta;

    private PointD? _panAnchor;
    private PointerButton _heldButton;
    private int _zoomResidualDelta;

    /// <summary>Window.DpiScale, pushed in by the control on creation and on every DPI change.</summary>
    public double DpiScale { get; set; } = 1.0;

    /// <summary>True while the Space temporary-pan latch is down (CommandId.TemporaryPan).</summary>
    public bool SpaceHeld { get; private set; }

    public bool IsPanning => _panAnchor is not null;

    internal bool IsButtonHeld => _heldButton != PointerButton.None;

    /// <summary>Idempotent: Window.PreviewKeyDown repeats while the key is held.</summary>
    public void BeginTemporaryPan() => SpaceHeld = true;

    /// <summary>Driven by Control.OnKeyUp(int keyCode) for VK_SPACE 0x20.</summary>
    public void EndTemporaryPan() => SpaceHeld = false;

    /// <summary>
    /// Drops every latch: the drag anchor, the held button, the Space temporary-pan latch and any
    /// part-notch wheel residue. Called from CanvasControl.HandleLostFocus, for the case where focus
    /// moves to another control inside the same window mid-gesture and delivers neither the mouse-up nor
    /// the key-up that would otherwise close the latch; and from CanvasControl.ResetInput, when the
    /// active document changes underneath the canvas.
    ///
    /// Also called from CanvasControl.HandleCaptureLost, when something outside the window takes the mouse
    /// capture mid-drag (another application comes to the front). Both first end the press in hand through
    /// <see cref="Interrupt"/>, so a tool is never left with a drag whose release will not come.
    /// </summary>
    public void Reset()
    {
        _panAnchor = null;
        _heldButton = PointerButton.None;
        _zoomResidualDelta = 0;
        SpaceHeld = false;
    }

    public CanvasInputOutcome MouseDown(
        CanvasViewState view,
        MouseButton button,
        int x,
        int y,
        KeyModifiers modifiers,
        int clickCount
    )
    {
        var physical = ToPhysical(x, y);
        if (IsPanning)
            return new CanvasInputOutcome(CanvasInputEffect.None, view, Pointer(view, physical, button, modifiers, clickCount));

        // The framework's OnMouseMove carries no button, so whoever owns the drag state machine has to
        // remember it; CanvasPointerEvent defines Button on a move sample as the button currently held.
        _heldButton = ToPointerButton(button);

        if (button == MouseButton.Middle || SpaceHeld)
        {
            _panAnchor = physical;
            return new CanvasInputOutcome(
                CanvasInputEffect.BeginCapture,
                view,
                Pointer(view, physical, button, modifiers, clickCount)
            );
        }

        return new CanvasInputOutcome(
            CanvasInputEffect.BeginCapture | CanvasInputEffect.ToolPointerDown,
            view,
            Pointer(view, physical, button, modifiers, clickCount)
        );
    }

    public CanvasInputOutcome MouseMove(CanvasViewState view, int x, int y, KeyModifiers modifiers)
    {
        var physical = ToPhysical(x, y);
        if (_panAnchor is { } anchor)
        {
            var delta = new PointD(physical.X - anchor.X, physical.Y - anchor.Y);
            _panAnchor = physical; // re-anchor so the next move reports its own increment
            var panned = view.WithPan(delta);
            return new CanvasInputOutcome(
                CanvasInputEffect.ViewChanged,
                panned,
                Pointer(panned, physical, _heldButton, modifiers, 0)
            );
        }

        return new CanvasInputOutcome(
            CanvasInputEffect.ToolPointerMove,
            view,
            Pointer(view, physical, _heldButton, modifiers, 0)
        );
    }

    public CanvasInputOutcome MouseUp(CanvasViewState view, MouseButton button, int x, int y, KeyModifiers modifiers)
    {
        var physical = ToPhysical(x, y);
        var pointer = Pointer(view, physical, ToPointerButton(button), modifiers, 1);
        _heldButton = PointerButton.None;
        if (IsPanning)
        {
            _panAnchor = null;
            return new CanvasInputOutcome(CanvasInputEffect.EndCapture, view, pointer);
        }

        return new CanvasInputOutcome(CanvasInputEffect.EndCapture | CanvasInputEffect.ToolPointerUp, view, pointer);
    }

    /// <summary>
    /// Ends the press in hand where the pointer was last seen, as its release would have: the mouse-up will not
    /// arrive. An outcome with no effect when no button is held.
    /// </summary>
    public CanvasInputOutcome Interrupt(CanvasViewState view, int x, int y, KeyModifiers modifiers)
    {
        var button = _heldButton switch
        {
            PointerButton.Left => MouseButton.Left,
            PointerButton.Right => MouseButton.Right,
            PointerButton.Middle => MouseButton.Middle,
            _ => (MouseButton?)null,
        };
        return button is { } held
            ? MouseUp(view, held, x, y, modifiers)
            : new CanvasInputOutcome(
                CanvasInputEffect.None,
                view,
                Pointer(view, ToPhysical(x, y), PointerButton.None, modifiers, 0)
            );
    }

    public CanvasInputOutcome Wheel(CanvasViewState view, in MouseWheelInput e)
    {
        var cursor = ToPhysical(e.X, e.Y);

        if ((e.Modifiers & KeyModifiers.Ctrl) != 0)
        {
            var rungs = ConsumeZoomRungs(e.Delta);
            if (rungs == 0)
                // The delta was banked, not spent. Reporting ViewChanged here would re-spec the
                // viewport and repaint for a numerically identical view on every sub-notch event a
                // high-resolution wheel sends.
                return new CanvasInputOutcome(
                    CanvasInputEffect.None,
                    view,
                    Pointer(view, cursor, PointerButton.None, e.Modifiers, 0)
                );

            var zoomed = view.WithZoomAtCursor(rungs, cursor);
            return new CanvasInputOutcome(
                CanvasInputEffect.ViewChanged,
                zoomed,
                Pointer(zoomed, cursor, PointerButton.None, e.Modifiers, 0)
            );
        }

        // Window.HandleRetainedMouseWheel already folds MK_SHIFT into Horizontal, so the flag alone
        // picks the axis; testing KeyModifiers.Shift here as well would double-count it.
        var travel = e.Delta / WheelDelta * ScrollPhysicalPixelsPerNotch;
        var panDelta = e.Horizontal ? new PointD(travel, 0) : new PointD(0, travel);
        var scrolled = view.WithPan(panDelta);
        return new CanvasInputOutcome(
            CanvasInputEffect.ViewChanged,
            scrolled,
            Pointer(scrolled, cursor, PointerButton.None, e.Modifiers, 0)
        );
    }

    /// <summary>
    /// Whole ladder rungs earned by <paramref name="delta"/>, carrying the remainder into the next
    /// event. A high-resolution wheel reports fractions of WHEEL_DELTA, so rounding each event up would
    /// zoom several rungs where a standard wheel moves one, and truncating each event would never zoom
    /// at all. Accumulated in raw delta units rather than fractional notches so the arithmetic is exact.
    /// </summary>
    private int ConsumeZoomRungs(int delta)
    {
        // A reversal must respond to its own first whole notch instead of being absorbed by residue
        // earned in the opposite direction.
        if (_zoomResidualDelta != 0 && Math.Sign(delta) != Math.Sign(_zoomResidualDelta))
            _zoomResidualDelta = 0;

        _zoomResidualDelta += delta;
        var rungs = _zoomResidualDelta / RawWheelDelta;
        _zoomResidualDelta -= rungs * RawWheelDelta;
        return rungs;
    }

    private PointD ToPhysical(int x, int y) => new(x * DpiScale, y * DpiScale);

    private static CanvasPointerEvent Pointer(
        CanvasViewState view,
        PointD physical,
        MouseButton button,
        KeyModifiers modifiers,
        int clickCount
    ) => Pointer(view, physical, ToPointerButton(button), modifiers, clickCount);

    private static CanvasPointerEvent Pointer(
        CanvasViewState view,
        PointD physical,
        PointerButton button,
        KeyModifiers modifiers,
        int clickCount
    ) => new(view.ScreenToDocument(physical), physical, button, modifiers, clickCount);

    private static PointerButton ToPointerButton(MouseButton button) =>
        button switch
        {
            MouseButton.Left => PointerButton.Left,
            MouseButton.Right => PointerButton.Right,
            MouseButton.Middle => PointerButton.Middle,
            _ => PointerButton.None,
        };
}
