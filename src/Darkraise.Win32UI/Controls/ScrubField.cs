namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A number shown as a labelled bar whose fill marks the value. Dragging sideways scrubs it; a click without a drag,
/// Enter or F2 turns it into a text field. Built on <see cref="NumberInput"/>: the value, bounds, step, format and
/// commit rules are its own, and its text box is the editor while editing.
/// <para>Pointer: a press and a horizontal move past the system drag threshold starts a scrub, which changes the
/// value by <see cref="NumberInput.Step1"/> per <see cref="ScrubPixelsPerStep"/> pixels, ten times that with Shift
/// and a tenth with Alt. <see cref="ScrubStarted"/>, then <see cref="NumberInput.ValueChanged"/> per step, then
/// <see cref="ScrubCompleted"/>: committed on release, uncommitted (value restored) on Escape or a lost capture.</para>
/// </summary>
public class ScrubField : NumberInput, IScrollable
{
    private const int VkShift = 0x10;
    private const int SmHeight = 22;
    private const int MdHeight = 26;
    private const byte RestFillAlpha = 36;
    private const byte ScrubFillAlpha = 56;

    private string _label = "";
    private string _unit = "";
    private double? _fillOrigin;
    private ScrubFieldSize _size = ScrubFieldSize.Md;
    private bool _editing;
    private bool _plain;

    // A left press is armed until its release, a cancel, or a lost capture. _dragged records that the pointer left
    // the drag-threshold box in any direction, which is what stops the release from entering editing.
    private bool _armed;
    private bool _dragged;
    private bool _scrubbing;
    private int _pressX;
    private int _pressY;
    private int _anchorX;
    private double _anchorValue;
    private double _startValue;

    public ScrubField()
    {
        Focusable = true;
        Cursor = CursorType.SizeWE;
        ShowStepper = false;
        InputBox.Visible = false;
        InputBox.IsHitTestVisible = false;
        ValueChanged += _ => Invalidate();
        // NumberInput's own Submitted/Cancelled/FocusLost handlers were attached first, so the value is committed
        // or restored before the field returns to display.
        Submitted += OnFieldSubmitted;
        Cancelled += OnFieldCancelled;
        CancelConsumesEscape = true; // Escape only leaves the edit, never also closes the enclosing dialog
        InputBox.FocusLost += OnFieldFocusLost;
    }

    /// <summary>The name painted at the left in display state.</summary>
    public string Label
    {
        get => _label;
        set
        {
            value ??= "";
            if (_label == value)
                return;
            _label = value;
            Invalidate();
        }
    }

    /// <summary>Painted after the value: "48 px" for a unit that starts with a letter, "48%" for a symbol.</summary>
    public string Unit
    {
        get => _unit;
        set
        {
            value ??= "";
            if (_unit == value)
                return;
            _unit = value;
            Invalidate();
        }
    }

    /// <summary>How many pixels of horizontal drag make one <see cref="NumberInput.Step1"/>.</summary>
    public int ScrubPixelsPerStep { get; set; } = 4;

    /// <summary>
    /// Where the fill starts. Null fills from <see cref="NumberInput.Min"/>; a two-sided value sets its neutral
    /// value here so the fill grows from it either way. Clamped into the bounds when painted.
    /// </summary>
    public double? FillOrigin
    {
        get => _fillOrigin;
        set
        {
            if (_fillOrigin == value)
                return;
            _fillOrigin = value;
            Invalidate();
        }
    }

    /// <summary>The height step: <see cref="ScrubFieldSize.Sm"/> 22, <see cref="ScrubFieldSize.Md"/> 26.</summary>
    public ScrubFieldSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>
    /// Reads as plain text at rest: no fill and a transparent border until the pointer is over it, the box
    /// appearing while it scrubs, is edited or has an error. The border width never changes, so the text stays put.
    /// </summary>
    public bool IsPlain
    {
        get => _plain;
        set
        {
            if (_plain == value)
                return;
            _plain = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>True while the text box is shown for typing.</summary>
    public bool IsEditing => _editing;

    /// <summary>A drag passed the threshold and the scrub began; no value has changed yet.</summary>
    public event EventHandler? ScrubStarted;

    /// <summary>The scrub ended: <see cref="ScrubCompletedEventArgs.Committed"/> is false when it was cancelled and
    /// the start value restored.</summary>
    public event EventHandler<ScrubCompletedEventArgs>? ScrubCompleted;

    internal string DisplayText => IsBlank ? "" : Compose(Text, _unit);

    internal static string Compose(string text, string unit) =>
        unit.Length == 0 ? text
        : char.IsLetter(unit[0]) ? text + " " + unit
        : text + unit;

    private int FieldHeight => _size == ScrubFieldSize.Sm ? SmHeight : MdHeight;

    private static float InnerRadius => MathF.Max(0f, Tokens.RadiusMd - 1f);

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? AuthoredWidth : Tokens.Cell * 4, HasExplicitHeight ? AuthoredHeight : FieldHeight);

    protected override BoxStyle ComputeBoxStyle()
    {
        var tokens = Tokens;
        var border =
            HasError ? tokens.Destructive.Base
            : _scrubbing || _editing ? tokens.BorderFocus
            : IsHovered ? tokens.ControlBorderHover
            : tokens.ControlBorder;
        bool ring = Enabled && (IsFocusVisible || (_editing && InputBox.IsFocusVisible));
        bool boxed = !_plain || HasError || _scrubbing || _editing;
        return new BoxStyle
        {
            Background = boxed ? tokens.SurfaceSunken : null,
            BorderColor = boxed || IsHovered ? border : Color.Transparent,
            BorderWidth = 1f,
            Radius = new CornerRadius(tokens.RadiusMd),
            FocusRing = ring ? FocusRing.Default(tokens) : null,
            ClipChildren = true,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (_editing || contentArea.Width <= 0 || contentArea.Height <= 0)
            return;

        var tokens = Tokens;
        float x = contentArea.X,
            y = contentArea.Y,
            w = contentArea.Width,
            h = contentArea.Height;

        if (ValueFraction() is { } value)
        {
            float origin = OriginFraction();
            float from = MathF.Min(origin, value);
            float to = MathF.Max(origin, value);
            float fillWidth = w * (to - from);
            if (fillWidth > 0f)
            {
                var accent = tokens.Primary.Base;
                ctx.FillRoundedRectSides(
                    x + w * from,
                    y,
                    fillWidth,
                    h,
                    InnerRadius,
                    accent.WithAlpha(_scrubbing ? ScrubFillAlpha : RestFillAlpha),
                    roundLeft: from <= 0f,
                    roundRight: to >= 1f
                );
                float edge = MathF.Min(x + w * value, x + w - 1f);
                ctx.FillRectangle(MathF.Round(edge), y, 1f, h, accent);
            }
        }

        float inset = tokens.SpacingSm;
        float textWidth = MathF.Max(0f, w - inset * 2);
        var display = DisplayText;
        var (valueWidth, _) = ctx.MeasureText(display, tokens.FontFamily, tokens.FontSizeSmall, 0);
        float labelWidth = MathF.Max(0f, textWidth - valueWidth - tokens.SpacingSm);
        if (_label.Length > 0)
            ctx.DrawText(
                _label,
                tokens.FontFamily,
                tokens.FontSizeSmall,
                0,
                tokens.ForegroundMuted,
                x + inset,
                y,
                labelWidth,
                h,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );
        ctx.DrawText(
            display,
            tokens.FontFamily,
            tokens.FontSizeSmall,
            0,
            tokens.Foreground,
            x + inset,
            y,
            textWidth,
            h,
            hAlign: 2,
            vAlign: 1
        );
    }

    private float? ValueFraction()
    {
        if (IsBlank || Min is not { } min || Max is not { } max || max <= min)
            return null;
        return (float)((Math.Clamp(Value, min, max) - min) / (max - min));
    }

    private float OriginFraction()
    {
        if (Min is not { } min || Max is not { } max || max <= min || _fillOrigin is not { } origin)
            return 0f;
        return (float)((Math.Clamp(origin, min, max) - min) / (max - min));
    }

    // ── Pointer ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled || _editing)
            return;
        _armed = true;
        _dragged = false;
        _scrubbing = false;
        _pressX = x;
        _pressY = y;
        _startValue = Value;
        CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        MoveScrub(x, y, InputState.IsKeyDown(VkShift), InputState.IsKeyDown(VirtualKeys.Alt));
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_armed)
            return;
        _armed = false;
        bool scrubbed = _scrubbing;
        if (scrubbed)
            EndScrub();
        // State is settled before the release, so nothing the release triggers can see a scrub still running.
        ReleaseMouseCapture();
        if (scrubbed)
            ScrubCompleted?.Invoke(this, new ScrubCompletedEventArgs(true));
        else if (!_dragged)
            BeginEdit();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (!CancelScrub())
            _armed = false;
    }

    private void MoveScrub(int x, int y, bool shift, bool alt)
    {
        if (!_armed)
            return;
        if (!_scrubbing)
        {
            int dx = x - _pressX;
            if (SystemDragThreshold.Exceeds(dx, y - _pressY))
                _dragged = true;
            if (Math.Abs(dx) <= SystemDragThreshold.X)
                return;
            _scrubbing = true;
            _anchorX = _pressX;
            _anchorValue = _startValue;
            InvalidateBoxStyle(animate: false);
            Invalidate();
            ScrubStarted?.Invoke(this, EventArgs.Empty);
        }

        int pixels = Math.Max(1, ScrubPixelsPerStep);
        int steps = (x - _anchorX) / pixels;
        if (steps == 0)
            return;
        double factor =
            shift ? 10
            : alt ? 0.1
            : 1;
        _anchorX += steps * pixels;
        Value = Math.Round(_anchorValue + steps * Step1 * factor, 10);
        _anchorValue = Value;
    }

    private void EndScrub()
    {
        _scrubbing = false;
        InvalidateBoxStyle(animate: false);
        Invalidate();
    }

    /// <summary>Ends a running scrub without committing it. Returns false when no scrub was running.</summary>
    private bool CancelScrub()
    {
        if (!_scrubbing)
            return false;
        _armed = false;
        EndScrub();
        ReleaseMouseCapture();
        Value = _startValue;
        ScrubCompleted?.Invoke(this, new ScrubCompletedEventArgs(false));
        return true;
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        CancelScrub();
        _armed = false;
        EndEdit(refocus: false);
    }

    protected override void OnDisposing()
    {
        CancelScrub();
        base.OnDisposing();
    }

    // ── Keyboard and wheel ──

    protected internal override bool OnKeyDown(int keyCode) => HandleKey(keyCode, InputState.IsKeyDown(VkShift));

    private bool HandleKey(int keyCode, bool shift)
    {
        if (keyCode == VirtualKeys.Escape && CancelScrub())
            return true;
        if (_editing || !Enabled)
            return base.OnKeyDown(keyCode);

        double step = Step1 * (shift ? 10 : 1);
        switch (keyCode)
        {
            case VirtualKeys.Return:
            case VirtualKeys.F2:
                BeginEdit();
                return true;
            case VirtualKeys.Left:
            case VirtualKeys.Down:
                StepBy(-step);
                return true;
            case VirtualKeys.Right:
            case VirtualKeys.Up:
                StepBy(step);
                return true;
            default:
                return base.OnKeyDown(keyCode);
        }
    }

    // Re-implemented: NumberInput gates the wheel on its text box's focus, which display state never has.
    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal)
            return false;
        if (_editing)
            return HandleScroll(delta, horizontal);
        if (!IsFocused || !Enabled)
            return false;
        StepBy(Step1 * delta / NativeConstants.WHEEL_DELTA);
        return true;
    }

    private void StepBy(double delta) => Value = Math.Round(Value + delta, 10);

    // ── Editing ──

    private void BeginEdit()
    {
        if (_editing || !Enabled)
            return;
        _editing = true;
        InputBox.IsHitTestVisible = true;
        InputBox.Visible = true;
        InputBox.Select(0, InputBox.Text.Length);
        InputBox.Focus();
        InvalidateBoxStyle(animate: false);
        Invalidate();
    }

    private void EndEdit(bool refocus)
    {
        if (!_editing)
            return;
        _editing = false;
        bool keyboard = InputBox.IsFocusVisible;
        InputBox.Visible = false;
        InputBox.IsHitTestVisible = false;
        InvalidateBoxStyle(animate: false);
        Invalidate();
        if (refocus)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: keyboard);
    }

    private void OnFieldSubmitted() => EndEdit(refocus: true);

    private void OnFieldCancelled() => EndEdit(refocus: true);

    private void OnFieldFocusLost() => EndEdit(refocus: false);

    // ── Test seams ──

    internal void ScrubMoveForTest(int x, int y, bool shift, bool alt) => MoveScrub(x, y, shift, alt);

    internal bool KeyDownForTest(int keyCode, bool shift) => HandleKey(keyCode, shift);

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);
}

/// <summary>The height steps of a <see cref="ScrubField"/>.</summary>
public enum ScrubFieldSize
{
    /// <summary>22 px: option strips and dense panels.</summary>
    Sm,

    /// <summary>26 px.</summary>
    Md,
}

/// <summary>How a scrub ended.</summary>
public sealed class ScrubCompletedEventArgs(bool committed) : EventArgs
{
    /// <summary>True on release; false on Escape or a lost capture, after the start value was restored.</summary>
    public bool Committed { get; } = committed;
}
