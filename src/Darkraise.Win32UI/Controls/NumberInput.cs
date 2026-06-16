namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Numeric input mirroring the web template's <c>&lt;NumberInput&gt;</c>: a single bordered
/// surface containing a borderless field on the left and a stacked chevron-up / chevron-down
/// stepper column on the right (with a divider against the field and between the two steppers).
/// </summary>
public class NumberInput : Panel
{
    private const int StepperWidth = 28; // web .dr-number-input-trigger-group is w-7 (1.75rem)

    private readonly TextBox _input;
    private readonly NumberInputStepper _stepper;
    private bool _fieldFocused;

    public NumberInput()
    {
        UsesBoxModel = true;
        Padding = new Padding(0);

        var dock = new DockLayout();
        Layout = dock;

        // Add the stepper first so the Right dock claims its 28px before the field fills the rest.
        _stepper = new NumberInputStepper { Width = StepperWidth };
        _stepper.IncrementClicked += () => Step(1);
        _stepper.DecrementClicked += () => Step(-1);
        _stepper.Pressed += () => _input.Focus(); // a stepper click focuses the field
        Add(_stepper);
        dock.SetDockPosition(_stepper, DockPosition.Right);

        _input = new TextBox { Flat = true }; // the wrapper owns the border; the field is chromeless
        _input.FocusGained += OnFieldFocusChanged;
        _input.FocusLost += OnFieldFocusChanged;
        _input.TextChanged += _ => RefreshStepperBounds();
        Add(_input);
        dock.SetDockPosition(_input, DockPosition.Fill);

        RefreshStepperBounds();
    }

    public double Value
    {
        get => double.TryParse(_input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        set
        {
            _input.Text = value.ToString(CultureInfo.InvariantCulture);
            RefreshStepperBounds();
        }
    }

    public double Step1 { get; set; } = 1.0;

    private double? _min;
    public double? Min
    {
        get => _min;
        set
        {
            _min = value;
            RefreshStepperBounds();
        }
    }

    private double? _max;
    public double? Max
    {
        get => _max;
        set
        {
            _max = value;
            RefreshStepperBounds();
        }
    }

    /// <summary>Raised when the user presses Enter in the field (forwarded from the inner text box).</summary>
    public event Action? Submitted
    {
        add => _input.Submitted += value;
        remove => _input.Submitted -= value;
    }

    /// <summary>Raised when the user presses Esc in the field (forwarded from the inner text box).</summary>
    public event Action? Cancelled
    {
        add => _input.Cancelled += value;
        remove => _input.Cancelled -= value;
    }

    /// <summary>Give the inner text field keyboard focus.</summary>
    public void Focus() => _input.Focus();

    /// <summary>The inner text field — lets a host wire the caret/selection or a context menu.</summary>
    internal TextBox InputBox => _input;

    internal void StepForTest(int direction) => Step(direction);

    private void OnFieldFocusChanged()
    {
        _fieldFocused = _input.IsFocused;
        InvalidateBoxStyle();
    }

    private void RefreshStepperBounds()
    {
        double v = Value;
        _stepper.CanIncrement = !_max.HasValue || v < _max.Value;
        _stepper.CanDecrement = !_min.HasValue || v > _min.Value;
    }

    private void Step(int direction)
    {
        var newValue = Value + Step1 * direction;
        if (_min.HasValue && newValue < _min.Value)
            newValue = _min.Value;
        if (_max.HasValue && newValue > _max.Value)
            newValue = _max.Value;
        Value = Math.Round(newValue, 10); // kill binary FP noise (e.g. 1.1 + 0.1 → 1.2000000000000002)
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        // Propagate the control's enabled state to the field and steppers (Enabled isn't virtual,
        // so this layout pass is the sync point — the demo sets Enabled in an object initializer).
        _input.Enabled = Enabled;
        _stepper.Enabled = Enabled;
        base.ArrangeOverride(bounds);
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var border =
            !Enabled ? Tokens.Border
            : _fieldFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Background,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = _fieldFocused && Enabled ? FocusRing.Input(Tokens) : null,
            ClipChildren = true, // web overflow-hidden — clips the stepper column corners to the radius
        };
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }
}

/// <summary>
/// The right-edge stepper column of a <see cref="NumberInput"/>: stacked chevron-up (increment)
/// and chevron-down (decrement) halves with a left divider against the field and a divider between
/// them. Mirrors the web template's <c>.dr-number-input-trigger-group</c>.
/// </summary>
internal sealed class NumberInputStepper : Control
{
    public NumberInputStepper()
    {
        Cursor = CursorType.Hand;
        UsesBoxModel = false; // the NumberInput wrapper owns the border/background
    }

    public event Action? IncrementClicked;
    public event Action? DecrementClicked;

    /// <summary>Fires on any left-click in the column so the host can focus the field.</summary>
    public event Action? Pressed;

    private bool _canIncrement = true;
    private bool _canDecrement = true;
    private int _hoverHalf; // 1 = top (increment), -1 = bottom (decrement), 0 = none

    public bool CanIncrement
    {
        get => _canIncrement;
        set
        {
            if (_canIncrement == value)
                return;
            _canIncrement = value;
            Invalidate();
        }
    }

    public bool CanDecrement
    {
        get => _canDecrement;
        set
        {
            if (_canDecrement == value)
                return;
            _canDecrement = value;
            Invalidate();
        }
    }

    // Report a fixed natural height (the column stretches to the control's height at arrange time);
    // returning available.Height here would inflate the parent's measured height to the page size.
    public override Size MeasureOverride(Size available) => new(Width > 0 ? Width : 28, Tokens.ControlHeight);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        float x = area.X,
            y = area.Y,
            w = area.Width,
            h = area.Height;
        float halfH = h / 2f;
        float midY = y + halfH;
        bool enabled = Enabled;

        // Hover fill (web hover:bg-muted) on the active half only.
        if (enabled && _hoverHalf == 1 && _canIncrement)
            ctx.FillRectangle(x + 1, y, w - 1, halfH, Tokens.Surface2);
        if (enabled && _hoverHalf == -1 && _canDecrement)
            ctx.FillRectangle(x + 1, midY, w - 1, h - halfH, Tokens.Surface2);

        // Dividers: left (against the field) and the horizontal split between the steppers.
        // Pixel-aligned 1px fills — a DrawLine centred on a fractional coordinate anti-aliases
        // across two rows/columns and reads as a blurry 2px line.
        ctx.FillRectangle(MathF.Round(x), y, 1f, h, Tokens.Border);
        ctx.FillRectangle(x, MathF.Round(midY), w, 1f, Tokens.Border);

        const float icon = 12f; // web [&_svg]:size-3
        DrawChevron(ctx, IconKind.ChevronUp, x, y, w, halfH, icon, _hoverHalf == 1, enabled && _canIncrement);
        DrawChevron(ctx, IconKind.ChevronDown, x, midY, w, h - halfH, icon, _hoverHalf == -1, enabled && _canDecrement);
    }

    private void DrawChevron(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float w,
        float h,
        float icon,
        bool hovered,
        bool active
    )
    {
        var color =
            !active ? Tokens.ForegroundSubtle
            : hovered ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        IconPainter.Stroke(ctx, kind, x + (w - icon) / 2f, y + (h - icon) / 2f, icon, color);
    }

    protected internal override void OnMouseMove(int mx, int my)
    {
        base.OnMouseMove(mx, my);
        int half = my < Height / 2 ? 1 : -1;
        if (half != _hoverHalf)
        {
            _hoverHalf = half;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoverHalf != 0)
        {
            _hoverHalf = 0;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int mx, int my)
    {
        base.OnMouseDown(button, mx, my);
        if (button != MouseButton.Left || !Enabled)
            return;
        Pressed?.Invoke(); // clicking anywhere in the stepper column focuses the field
        if (my < Height / 2)
        {
            if (_canIncrement)
                IncrementClicked?.Invoke();
        }
        else if (_canDecrement)
        {
            DecrementClicked?.Invoke();
        }
    }
}
