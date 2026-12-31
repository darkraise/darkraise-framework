namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Numeric input mirroring the web template's <c>&lt;NumberInput&gt;</c>: a single bordered
/// surface containing a borderless field on the left and a stacked chevron-up / chevron-down
/// stepper column on the right (with a divider against the field and between the two steppers).
/// </summary>
public class NumberInput : Panel, IScrollable
{
    private const int StepperWidth = 28; // web .dr-number-input-trigger-group is w-7 (1.75rem)

    private readonly TextBox _input;
    private readonly NumberInputStepper _stepper;
    private bool _fieldFocused;
    private double _value;
    private bool _blank;
    private double _snapshotValue;
    private string _snapshotText = "";

    public NumberInput()
    {
        UsesBoxModel = true;
        Padding = Padding.Zero;

        var dock = new DockLayout();
        Layout = dock;

        // The wrapper owns the border; the field is chromeless. Its Submitted and Cancelled wiring
        // below only commits or restores the value, so Enter continues to the enclosing dialog's
        // default action and Escape to its dismissal.
        _input = new TextBox
        {
            Flat = true,
            SubmitConsumesEnter = false,
            CancelConsumesEscape = false,
        };

        // Add the stepper first so the Right dock claims its 28px before the field fills the rest.
        _stepper = new NumberInputStepper { Width = StepperWidth };
        _stepper.IncrementClicked += () => Step(Step1);
        _stepper.DecrementClicked += () => Step(-Step1);
        _stepper.Pressed += () => _input.Focus(); // a stepper click focuses the field
        Add(_stepper);
        dock.SetDockPosition(_stepper, DockPosition.Right);

        _input.FocusGained += OnFieldFocusGained;
        _input.FocusLost += OnFieldFocusLost;
        _input.FocusVisibleChanged += () => InvalidateBoxStyle(animate: false);
        _input.Submitted += Commit; // COMMIT before Submitted forwards (decision 1)
        _input.Cancelled += RestoreSnapshot; // Esc restores the FocusGained snapshot (decision 1)
        _input.TextChanged += _ => RefreshStepperBounds();
        _input.KeyInterceptor = HandleKeyIntercept; // decision 2 — Up/Down/PageUp/PageDown stepping
        Add(_input);
        dock.SetDockPosition(_input, DockPosition.Fill);

        RefreshStepperBounds();
    }

    public double Value
    {
        get => _value;
        set => ApplyValue(value);
    }

    /// <summary>
    /// Shows no value: the field reads empty while <see cref="Value"/> keeps its last number, for a field with nothing
    /// to show (a curve with no point selected). Setting <see cref="Value"/> ends the blank; leaving a blank field
    /// untouched is no error.
    /// </summary>
    public bool IsBlank
    {
        get => _blank;
        set
        {
            if (_blank == value)
                return;
            _blank = value;
            _input.Text = value ? "" : FormatValue(_value);
            RefreshStepperBounds();
            Invalidate();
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
            Invalidate();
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
            Invalidate();
        }
    }

    /// <summary>Raised whenever a COMMIT (blur, Enter, a keyboard/wheel/chevron step, or Esc-restore)
    /// actually changes the committed value. Never fires from a mid-edit keystroke — decision 1.</summary>
    public event Action<double>? ValueChanged;

    private bool _hasError;

    /// <summary>
    /// Owned by the wrapper — the inner <see cref="TextBox"/> is Flat, so setting <c>HasError</c> on
    /// it directly is a silent no-op (Flat early-returns <c>ComputeBoxStyle</c> before checking it).
    /// Guarded setter: a no-op set skips the repaint. Commit (see <see cref="Commit"/>) sets/clears
    /// this per decision 1; a consumer may also set it externally for server-side validation.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    private bool _showStepper = true;

    /// <summary>
    /// When false, the stepper column is hidden — wheel and keyboard stepping still work (the
    /// contract's Plain variant, for dense grid editors where 24px of chevrons per cell is noise).
    /// </summary>
    public bool ShowStepper
    {
        get => _showStepper;
        set
        {
            if (_showStepper == value)
                return;
            _showStepper = value;
            _stepper.Visible = value;
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Per-character allowlist applied to the inner field (see <see cref="TextBox.CharacterFilter"/>):
    /// a rejected printable character is swallowed before the native EDIT inserts it, while control
    /// characters (Backspace, clipboard chords) always pass. A DataGrid Number cell sets this to a
    /// numeric allowlist so typing letters no-ops at the keystroke.
    /// </summary>
    public Func<char, bool>? CharacterFilter
    {
        get => _input.CharacterFilter;
        set => _input.CharacterFilter = value;
    }

    private Func<double, string>? _format;

    /// <summary>
    /// The text shown for a committed value. Null shows the invariant-culture number, as before. A host
    /// with units or a sign ("48 px", "+0.35") sets this and a matching <see cref="Parse"/>. Setting it
    /// reformats the field in place; the value does not change, so <see cref="ValueChanged"/> is not raised.
    /// </summary>
    public Func<double, string>? Format
    {
        get => _format;
        set
        {
            _format = value;
            _input.Text = _blank ? "" : FormatValue(_value);
            Invalidate();
        }
    }

    /// <summary>
    /// Reads typed text back into a number. Null parses invariant-culture floats, as before. Returning
    /// null leaves the value where it was and sets <see cref="HasError"/>, exactly like unparseable text.
    /// </summary>
    public Func<string, double?>? Parse { get; set; }

    /// <summary>The field's current text, committed or mid-edit.</summary>
    public string Text => _input.Text;

    /// <summary>Test hooks for hosts in other assemblies (darkfoto); each runs the keyboard's own path.</summary>
    public void SetTextForHostTest(string text) => _input.Text = text;

    /// <inheritdoc cref="SetTextForHostTest"/>
    public void BlurForHostTest() => _input.RaiseFocusLostForTest();

    /// <inheritdoc cref="SetTextForHostTest"/>
    public void SubmitForHostTest() => _input.RaiseSubmittedForTest();

    /// <inheritdoc cref="SetTextForHostTest"/>
    public void CancelForHostTest() => _input.HandleEscapeKey();

    private string FormatValue(double value) =>
        _format is { } format ? format(value) : value.ToString(CultureInfo.InvariantCulture);

    private double? ParseText(string text)
    {
        if (Parse is { } parse)
            return parse(text);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>
    /// Whether Enter stops at this field once its value is committed. False by default: the commit is
    /// the field's own bookkeeping, so Enter goes on to the enclosing dialog's default action. Set
    /// true when a <see cref="Submitted"/> handler is the whole action.
    /// </summary>
    public bool SubmitConsumesEnter
    {
        get => _input.SubmitConsumesEnter;
        set => _input.SubmitConsumesEnter = value;
    }

    /// <summary>
    /// Whether Escape stops at this field once its value is restored. False by default: the restore is
    /// the field's own bookkeeping, so Escape goes on to close the enclosing dialog, drawer or popover.
    /// Set true when a <see cref="Cancelled"/> handler is the whole action.
    /// </summary>
    public bool CancelConsumesEscape
    {
        get => _input.CancelConsumesEscape;
        set => _input.CancelConsumesEscape = value;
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

    /// <summary>
    /// Commits any transient typed text into <see cref="Value"/> through the same parse → clamp →
    /// reformat path a blur or Enter runs (unparseable text keeps the last committed value and flags
    /// <see cref="HasError"/>). An inline host (DataGrid) calls this before reading
    /// <see cref="Value"/>, so a commit triggered outside the field's own blur/Enter — e.g. a
    /// headless test or a lifecycle-driven close — still reflects mid-typed text.
    /// </summary>
    internal void CommitInput() => Commit();

    internal void StepForTest(int direction) => Step(Step1 * direction);

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.HandleTabKey"/>'s testability shape: the
    /// production <see cref="HandleKeyIntercept"/> reads <c>Ctrl</c> from the real keyboard via
    /// <see cref="NativeMethods.GetKeyState"/>, which is non-deterministic headlessly — this takes
    /// the modifier explicitly instead.
    /// </summary>
    internal bool HandleKeyStepForTest(int vk, bool ctrl) => HandleKeyStep(vk, ctrl);

    private bool HandleKeyIntercept(int vk)
    {
        bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL
        return HandleKeyStep(vk, ctrl);
    }

    /// <summary>
    /// decision 2: Up/Down step by <see cref="Step1"/>, PageUp/PageDown by 10×, Ctrl+Up/Ctrl+Down jump
    /// to Max/Min (a no-op when that bound is unset). Left/Right/Backspace/Delete are NOT handled here
    /// — returning false for them leaves caret editing untouched in the native EDIT.
    /// </summary>
    private bool HandleKeyStep(int vk, bool ctrl)
    {
        switch (vk)
        {
            case VirtualKeys.Up when ctrl:
                JumpTo(_max);
                return true;
            case VirtualKeys.Up:
                Step(Step1);
                return true;
            case VirtualKeys.Down when ctrl:
                JumpTo(_min);
                return true;
            case VirtualKeys.Down:
                Step(-Step1);
                return true;
            case VirtualKeys.Prior:
                Step(Step1 * 10);
                return true;
            case VirtualKeys.Next:
                Step(-Step1 * 10);
                return true;
            default:
                return false;
        }
    }

    /// <summary>decision 3: mouse wheel steps only while the field holds focus (focus-gate — never
    /// change values under a scrolling pointer); multiple notches in one message batch into one step.
    /// A horizontal scroll (tilt wheel, touchpad) never steps: it falls through to the scroller behind.</summary>
    internal bool HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || !_fieldFocused)
            return false;
        Step(Step1 * delta / NativeConstants.WHEEL_DELTA);
        return true;
    }

    bool IScrollable.HandleScroll(int delta, bool horizontal) => HandleScroll(delta, horizontal);

    private void OnFieldFocusGained()
    {
        _fieldFocused = true;
        _snapshotValue = _value;
        _snapshotText = _input.Text;
        InvalidateBoxStyle();
    }

    private void OnFieldFocusLost()
    {
        _fieldFocused = false;
        Commit();
        InvalidateBoxStyle();
    }

    /// <summary>
    /// decision 1: parse the field's text. Success clamps to [Min,Max], reformats, and clears
    /// HasError; failure sets HasError and leaves the text as typed — the committed value stays at
    /// whatever it last successfully committed to.
    /// </summary>
    private void Commit()
    {
        if (_blank && _input.Text.Length == 0)
            return;
        if (ParseText(_input.Text) is { } parsed)
            ApplyValue(parsed);
        else
            HasError = true;
    }

    /// <summary>Esc restores the FocusGained snapshot verbatim (text AND value) and clears HasError —
    /// undoes everything done in this edit session, including any already-committed keyboard steps.</summary>
    private void RestoreSnapshot()
    {
        bool changed = !_value.Equals(_snapshotValue);
        _input.Text = _snapshotText;
        _value = _snapshotValue;
        HasError = false;
        RefreshStepperBounds();
        if (changed)
            ValueChanged?.Invoke(_value);
    }

    /// <summary>Single funnel for every write to the committed value: clamps, reformats the field,
    /// clears HasError, refreshes the at-bound chevrons, and fires ValueChanged if it actually moved.</summary>
    private void ApplyValue(double raw)
    {
        var clamped = Clamp(raw);
        bool changed = !_value.Equals(clamped);
        _value = clamped;
        _blank = false;
        _input.Text = FormatValue(clamped);
        HasError = false;
        RefreshStepperBounds();
        if (changed)
            ValueChanged?.Invoke(_value);
    }

    private double Clamp(double v)
    {
        if (_min.HasValue && v < _min.Value)
            v = _min.Value;
        if (_max.HasValue && v > _max.Value)
            v = _max.Value;
        return v;
    }

    private void RefreshStepperBounds()
    {
        // The transient (possibly mid-typed) text feeds the at-bound refresh when it parses; an
        // unparseable transient falls back to the last committed value (decision 1).
        double v = ParseText(_input.Text) ?? _value;
        _stepper.CanIncrement = !_max.HasValue || v < _max.Value;
        _stepper.CanDecrement = !_min.HasValue || v > _min.Value;
    }

    /// <summary>A key-step/wheel-notch/chevron-click first COMMITS any transient text (so typing "5"
    /// then Up yields 6, not snapshot+1 — decision 2), then steps + clamps + reformats.</summary>
    private void Step(double delta)
    {
        Commit();
        Value = Math.Round(_value + delta, 10); // kill binary FP noise (e.g. 1.1 + 0.1 → 1.2000000000000002)
    }

    private void JumpTo(double? bound)
    {
        Commit();
        if (bound.HasValue)
            Value = bound.Value;
    }

    /// <summary>
    /// Disabling mid-edit cancels the edit, as Esc does: the value and text go back to where the edit started, and the
    /// field gives up focus, so a disabled field neither takes more keys nor commits what was typed on a later blur.
    /// </summary>
    protected override void OnDisabled()
    {
        base.OnDisabled();
        if (!_fieldFocused)
            return;
        RestoreSnapshot();
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router && ReferenceEquals(router.FocusedControl, _input))
            router.SetFocus(null);
    }

    protected override void OnEnabledChanged()
    {
        base.OnEnabledChanged();
        _input.Enabled = Enabled;
        _stepper.Enabled = Enabled;
    }

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        var border =
            HasError ? Tokens.Destructive.Base
            : _fieldFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        // §6/TI-6: the halo is keyboard-only, keyed off the inner field's ring state;
        // destructive-tinted while invalid.
        FocusRing? ring = null;
        if (_input.IsFocusVisible && Enabled)
            ring = FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null);
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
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
/// <para>
/// Also usable on its own as an <see cref="AdornedInput.Suffix"/>, for a field whose value is a
/// STRING the host steps itself rather than a <see cref="NumberInput"/>'s double. Such a host sets
/// <see cref="AdornedInput.SuffixFillsEdge"/>, gives the column a width, and drives
/// <see cref="CanIncrement"/>/<see cref="CanDecrement"/> from its own bounds.
/// </para>
/// </summary>
public sealed class NumberInputStepper : Control, IFrameTickable
{
    // contract's pinned interaction tempo (text-input.md §NumberInput "Stepper pressed"): NOT
    // reduced-motion clamped — stepping is interaction, not §7 decoration, so it must keep working
    // with OS animations off.
    private const float InitialRepeatDelayMs = 400f;
    private const float RepeatIntervalMs = 150f;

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

    // Auto-repeat state (decision 4) — separate from hover: held half currently repeating, 0 = none.
    private int _heldHalf;
    private float _heldMs;
    private float _nextRepeatMs;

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
    public override Size MeasureOverride(Size available) => new(HasExplicitWidth ? AuthoredWidth : 28, Tokens.ControlHeight);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        float x = contentArea.X,
            y = contentArea.Y,
            w = contentArea.Width,
            h = contentArea.Height;
        float halfH = h / 2f;
        float midY = y + halfH;
        bool enabled = Enabled;

        // Pressed (Surface3, instant) wins over hover (Surface2) on the active half only — decision 5.
        if (enabled && _heldHalf == 1 && _canIncrement)
            ctx.FillRectangle(x + 1, y, w - 1, halfH, Tokens.Surface3);
        else if (enabled && _hoverHalf == 1 && _canIncrement)
            ctx.FillRectangle(x + 1, y, w - 1, halfH, Tokens.Surface2);

        if (enabled && _heldHalf == -1 && _canDecrement)
            ctx.FillRectangle(x + 1, midY, w - 1, h - halfH, Tokens.Surface3);
        else if (enabled && _hoverHalf == -1 && _canDecrement)
            ctx.FillRectangle(x + 1, midY, w - 1, h - halfH, Tokens.Surface2);

        // Dividers: left (against the field) and the horizontal split between the steppers.
        // Pixel-aligned 1px fills — a DrawLine centred on a fractional coordinate anti-aliases
        // across two rows/columns and reads as a blurry 2px line.
        ctx.FillRectangle(MathF.Round(x), y, 1f, h, Tokens.Border);
        ctx.FillRectangle(x, MathF.Round(midY), w, 1f, Tokens.Border);

        const float icon = 12f; // web [&_svg]:size-3
        DrawChevron(ctx, IconKind.ChevronUp, x, y, w, halfH, icon, _hoverHalf == 1, enabled, _canIncrement);
        DrawChevron(ctx, IconKind.ChevronDown, x, midY, w, h - halfH, icon, _hoverHalf == -1, enabled, _canDecrement);
    }

    private static void DrawChevron(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float w,
        float h,
        float icon,
        bool hovered,
        bool controlEnabled,
        bool canUseHalf
    )
    {
        // A whole-control disable already rides the automatic per-node opacity wrap (VisualTreeRenderer
        // dims the ENTIRE paint) — using the same 45% alpha again here would double-dim it. The at-bound
        // dim (decision 6) is a per-glyph alpha and only applies while the control itself stays enabled.
        var color =
            !controlEnabled ? Tokens.ForegroundMuted
            : !canUseHalf ? Tokens.ForegroundMuted.WithAlpha((byte)(255 * ThemeTokens.DisabledOpacity))
            : hovered ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        IconPainter.Stroke(ctx, kind, x + (w - icon) / 2f, y + (h - icon) / 2f, icon, color);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int half = y < Height / 2 ? 1 : -1;
        if (half != _hoverHalf)
        {
            _hoverHalf = half;
            Invalidate();
        }
        // Pointer-leave of the held half stops the repeat (D2D note) — moving to the other half or off
        // the column entirely both count; a fresh mouse-down is required to resume.
        if (_heldHalf != 0 && half != _heldHalf)
            EndRepeat();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoverHalf != 0)
        {
            _hoverHalf = 0;
            Invalidate();
        }
        EndRepeat();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled)
            return;
        Pressed?.Invoke(); // clicking anywhere in the stepper column focuses the field
        int half = y < Height / 2 ? 1 : -1;
        if (half == 1 && _canIncrement)
        {
            IncrementClicked?.Invoke();
            BeginRepeat(1);
        }
        else if (half == -1 && _canDecrement)
        {
            DecrementClicked?.Invoke();
            BeginRepeat(-1);
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        EndRepeat();
    }

    private void BeginRepeat(int half)
    {
        _heldHalf = half;
        _heldMs = 0f;
        _nextRepeatMs = InitialRepeatDelayMs;
        TickScheduler = OwnerWindow?.FrameScheduler;
        TickScheduler?.RegisterContinuous(this);
    }

    private void EndRepeat()
    {
        if (_heldHalf == 0)
            return;
        _heldHalf = 0;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_heldHalf == 0)
            return;
        _heldMs += deltaMs;
        while (_heldMs >= _nextRepeatMs)
        {
            if (!CanRepeatHeldHalf())
            {
                EndRepeat();
                return;
            }
            if (_heldHalf == 1)
                IncrementClicked?.Invoke();
            else
                DecrementClicked?.Invoke();
            _nextRepeatMs += RepeatIntervalMs;

            // Re-check immediately: the step that was just fired may itself have exhausted the
            // bound — unregister right away rather than waiting for the next tick to notice.
            if (!CanRepeatHeldHalf())
            {
                EndRepeat();
                return;
            }
        }
    }

    private bool CanRepeatHeldHalf() => _heldHalf == 1 ? _canIncrement : _canDecrement;

    /// <summary>Test seam mirroring <see cref="Marquee.PaintContentForTest"/> — exercises the paint
    /// pass without a live message loop.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);
}
