namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class CheckBox : Control, IFrameTickable
{
    public CheckBox()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    // selection.md: "Space toggles ... Enter does not toggle (it submits the form)" — Space-only,
    // unlike every other binary control in this task. Read-only withdraws the opt-in entirely (never
    // arms, so OnKeyUp's IsKeyActivationArmed check never fires OnClick) — the same shape as
    // Button.ActivatesOnEnter's busy gate.
    protected override bool ActivatesOnSpace => !_isReadOnly;

    // State-change transition: 0 = empty box, 1 = mark fully drawn. The mark
    // draws in (and the box cross-fades to Primary) on check, and reverses on
    // uncheck. _markIsCheck remembers which mark is retracting after the state
    // already flipped to unchecked.
    private double _checkT;
    private double _checkFrom; // _checkT at the start of the active leg — the reversal anchor
    private float _checkElapsedMs;
    private bool _markIsCheck = true;
    private bool _animating;
    private bool _initialized;
    private const int CheckAnimTimerId = 61;

    private double CheckTarget => _isChecked || _isIndeterminate ? 1.0 : 0.0;

    private ControlSize _size = ControlSize.Md;

    /// <summary>
    /// The size ramp step (design-system.md's shared Sm/Md/Lg pattern). Default
    /// <see cref="ControlSize.Md"/> reproduces the pre-ramp CheckBox exactly. Drives the
    /// indicator footprint, the indicator-to-label gap, and the label font size — resolved once
    /// in <see cref="SizeMetrics"/> and read by both <see cref="MeasureOverride"/> and
    /// <see cref="OnPaintContent"/> so the two never disagree (the DWrite measure-vs-paint
    /// rule). An explicit <see cref="IndicatorSize"/> or <see cref="IndicatorGap"/> still wins
    /// over the ramp.
    /// </summary>
    public ControlSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    private int _indicatorSize;
    private int _indicatorGap;

    /// <summary>Size of the check indicator square. 0 = use the <see cref="Size"/> ramp default (18 at Md).</summary>
    public int IndicatorSize
    {
        get => _indicatorSize > 0 ? _indicatorSize : SizeMetrics().Indicator;
        set => _indicatorSize = value;
    }

    /// <summary>Gap between indicator and text. 0 = use the <see cref="Size"/> ramp default (8 at Md).</summary>
    public int IndicatorGap
    {
        get => _indicatorGap > 0 ? _indicatorGap : SizeMetrics().Gap;
        set => _indicatorGap = value;
    }

    /// <summary>
    /// Per-size (indicator, gap, label font size) — the ONE lookup <see cref="MeasureOverride"/>
    /// and <see cref="OnPaintContent"/> both read (via <see cref="IndicatorSize"/> and
    /// <see cref="IndicatorGap"/> when unset), modelled on <c>Button.SizeMetrics</c>, so measure
    /// and paint can never resolve different values for the same <see cref="Size"/>. Md
    /// reproduces the framework's pre-ramp constants (<c>SpacingLg + 2</c> = 18,
    /// <c>SpacingSm</c> = 8, <c>FontSizeMd</c>) byte-for-byte; Sm/Lg step the indicator by
    /// <c>SpacingXs</c> in each direction from that same anchor.
    /// </summary>
    private (int Indicator, int Gap, float FontSize) SizeMetrics() =>
        Size switch
        {
            ControlSize.Sm => (Tokens.SpacingLg + 2 - Tokens.SpacingXs, Tokens.SpacingXs, Tokens.FontSizeSm),
            ControlSize.Lg => (Tokens.SpacingLg + 2 + Tokens.SpacingXs, Tokens.SpacingMd, Tokens.FontSizeLg),
            _ => (Tokens.SpacingLg + 2, Tokens.SpacingSm, Tokens.FontSizeMd),
        };

    private string _text = "";
    private bool _isChecked;
    private bool _isIndeterminate;

    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.CheckBoxElementProvider(this);

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            Invalidate();
        }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            // Unchanged AND not indeterminate: a genuine no-op. A box that IS indeterminate still
            // has a real transition to make even when value == _isChecked already (indeterminate
            // clears below), so the guard must not fire on that value equality alone.
            if (value == _isChecked && !_isIndeterminate)
                return;
            _isChecked = value;
            _isIndeterminate = false;
            if (value)
                _markIsCheck = true;
            OnCheckStateChanged();
            CheckedChanged?.Invoke(value);
        }
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set
        {
            _isIndeterminate = value;
            if (value)
            {
                _isChecked = false;
                _markIsCheck = false;
            }
            OnCheckStateChanged();
        }
    }

    /// <summary>
    /// When true, a user click cycles through all three states (unchecked → checked → indeterminate →
    /// unchecked). When false (the default), a click only toggles checked/unchecked and any
    /// programmatic <see cref="IsIndeterminate"/> resolves to checked on click. The indeterminate state
    /// can still be set programmatically in either mode (e.g. a select-all header reflecting a partial
    /// selection, which should not cycle into indeterminate on click).
    /// </summary>
    public bool IsThreeState { get; set; }

    public event Action<bool>? CheckedChanged;

    private bool _hasError;

    /// <summary>
    /// selection.md CheckBox Invalid row: the indicator stroke turns <c>Destructive</c> and the
    /// keyboard halo rings destructive. The 12px message renders in the wrapping <see cref="Field"/>,
    /// never inside the control.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            Invalidate(); // the stroke is content-painted, not box-styled — repaint explicitly
            InvalidateBoxStyle(animate: false); // error halo snaps, §6 Invalid row
        }
    }

    private bool _isBusy;
    private readonly BusySpinner _busySpinner = new();

    /// <summary>
    /// selection.md CheckBox Busy row: the indicator swaps to a 16px spinner in the same footprint,
    /// the label stays, clicks/Space are ignored, focus is kept. <see cref="Control.Enabled"/> is
    /// left untouched so the row does not dim — busy is a distinct state from disabled.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value)
            {
                // The mark is hidden behind the spinner, so a mid-flight check tween is pointless —
                // settle it; check-state changes while busy snap too (OnCheckStateChanged).
                StopAnimation();
                _checkT = CheckTarget;
                BusySpinner.Start(this);
            }
            else
            {
                BusySpinner.Stop(this);
            }
            Invalidate();
        }
    }

    private bool _isReadOnly;

    /// <summary>
    /// selection.md CheckBox ReadOnly row: the check value stays visible but a click, Space, and the
    /// Enter-does-nothing baseline all leave it untouched — mirroring <see cref="ComboBox.IsReadOnly"/>'s
    /// shape (<see cref="OnClick"/> early-returns; <see cref="ActivatesOnSpace"/> withdraws so Space never
    /// arms). The control stays focusable and tab-reachable — following <see cref="TextBox.IsReadOnly"/>'s
    /// precedent, never <see cref="RatingGroup"/>'s (which drops interactivity and the tab stop entirely).
    /// <see cref="Control.Enabled"/> is untouched. Visually it dims through the shared
    /// <see cref="Control.IsReadOnlyVisual"/> opacity layer (D8, <see cref="ThemeTokens.ReadOnlyOpacity"/>)
    /// — calmer than the full-opacity enabled ink but distinctly lighter than a disabled checkbox's
    /// <see cref="ThemeTokens.DisabledOpacity"/>. The pointer can still hover a read-only box, so
    /// <see cref="DrawIndicator"/> explicitly freezes its hover/press ladder at rest colors — unlike
    /// disabled (which drops <see cref="Control.IsHovered"/>/<see cref="Control.IsPressed"/> altogether via
    /// <see cref="Core.InputRouter"/>), a read-only box keeps receiving them and must ignore them itself.
    /// Cursor drops <see cref="CursorType.Hand"/> → <see cref="CursorType.Arrow"/>, matching
    /// <see cref="RatingGroup.IsReadOnly"/>'s cursor swap.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            Cursor = value ? CursorType.Arrow : CursorType.Hand;
            Invalidate();
        }
    }

    protected internal override bool IsReadOnlyVisual => _isReadOnly;

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle();

    // selection.md CheckBox: "1px BorderFocus + 3px accent halo at 25% alpha around the indicator only, not the
    // label" — so the ring is painted here around the indicator instead of through BoxStyle.FocusRing, which would
    // wrap the whole labeled box. OnPaintForeground runs after the child clip is released, so the outside halo isn't
    // clipped.
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        if (!IsFocusVisible)
            return;

        var ring = _hasError ? FocusRing.ForColorSet(Tokens, Tokens.Destructive) : FocusRing.Default(Tokens);
        float s = IndicatorSize;
        float x = contentArea.X;
        float y = IndicatorTop(contentArea);
        // A filled box's Primary fill is the BorderFocus colour, so the flush stroke would vanish into it and leave
        // only the faint halo. The ring takes the glyph's on-colour instead (as StatusBarItem rings its accent band),
        // one pixel inside the edge so the fill frames it on both sides; drawn after the halo so it is not tinted.
        // An invalid filled box keeps its red halo; its red stroke sits outside the fill (DrawIndicator).
        bool filled = !_isBusy && (_isChecked || _isIndeterminate);
        if (filled)
            ring = ring with { InnerColor = null };
        VisualTreeRenderer.PaintFocusRingAt(ctx, x, y, s, s, new CornerRadius(Tokens.RadiusSm), ring, ring.Width);
        if (filled)
            ctx.DrawRoundedRect(x + 1, y + 1, s - 2, s - 2, Math.Max(0, Tokens.RadiusSm - 1), Tokens.Primary.Foreground, 1f);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;

        int indicatorY = IndicatorTop(contentArea);

        if (_isBusy)
        {
            // Busy row: the 16px spinner replaces the indicator inside its own footprint; the
            // label below still paints (footprint and label unchanged).
            var indicatorRect = new Layout.Rectangle(contentArea.X, indicatorY, IndicatorSize, IndicatorSize);
            _busySpinner.Paint(ctx, indicatorRect, Tokens.Foreground);
        }
        else
        {
            DrawIndicator(ctx, contentArea.X, indicatorY);
        }

        // Label text — vertically centered, left-aligned, to the right of the indicator
        if (!string.IsNullOrEmpty(_text))
        {
            var fg = Tokens.Foreground;
            float textX = contentArea.X + IndicatorSize + IndicatorGap;
            ThemeRenderer.DrawText(
                ctx,
                _text,
                fg,
                textX,
                contentArea.Y,
                w - IndicatorSize - IndicatorGap,
                h,
                SizeMetrics().FontSize,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    // Vertically centered, on a whole pixel: half a pixel off, as an odd spare height gives, the 1px border would smear
    // over two rows and lose its contrast.
    private int IndicatorTop(Layout.Rectangle contentArea) => contentArea.Y + (contentArea.Height - IndicatorSize) / 2;

    private void DrawIndicator(IDrawingContext ctx, float x, float y)
    {
        float s = IndicatorSize;
        float radius = Tokens.RadiusSm;

        // Hover/pressed washes are host-relative (§3.1/§6), resolved via HostSurface; the box rests
        // at Surface1, so the step must clear its own rest fill as well as the host. The border
        // emphasizes to ControlBorderHover on hover AND pressed — BorderFocus is reserved for focus-visible.
        // Read-only freezes the whole ladder at rest: the pointer still hovers a read-only box (unlike
        // disabled, InputRouter doesn't withhold IsHovered/IsPressed for it), so the freeze has to
        // happen here rather than falling out of an already-false flag.
        var uncheckedFill =
            _isReadOnly ? Tokens.Surface1
            : IsPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Surface1)
            : IsHovered ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Surface1)
            : Tokens.Surface1;
        // Invalid outranks hover for the stroke (selection.md Invalid row) — hover feedback
        // stays visible in the fill.
        var border =
            _hasError ? Tokens.Destructive.Base
            : _isReadOnly ? Tokens.ControlBorder
            : IsPressed || IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        float t = (float)_checkT;

        if (t <= 0.001f)
        {
            // Empty box — exact unchecked appearance, no mark.
            ctx.FillRoundedRectWithBorder(x, y, s, s, radius, uncheckedFill, border);
            return;
        }

        // Cross-fade the box from the surface fill to Primary and fade the
        // border out as the mark draws in; at t == 1 this is the solid checked box.
        var checkedFill =
            _isReadOnly ? Tokens.Primary.Base
            : IsPressed ? Tokens.Primary.Pressed
            : IsHovered ? Tokens.Primary.Hover
            : Tokens.Primary.Base;
        ctx.FillRoundedRect(x, y, s, s, radius, Color.Lerp(uncheckedFill, checkedFill, t));
        if (t < 1f)
            ctx.DrawRoundedRect(x, y, s, s, radius, border.WithAlpha((byte)((1f - t) * 255f)), 1f);
        // Red on the Primary fill is about 1.3:1, so an invalid checked box strokes outside the fill instead, past a
        // 1 px gap of the surface behind it, where the stroke meets the background.
        if (_hasError)
            ctx.DrawRoundedRect(x - 2, y - 2, s + 4, s + 4, radius + 2, Tokens.Destructive.Base.WithAlpha((byte)(t * 255f)), 1f);

        var mark = Tokens.Primary.Foreground;
        float scale = s / 18f;
        if (_markIsCheck)
            DrawCheckmark(ctx, x, y, scale, mark, t);
        else
            DrawDash(ctx, x, y, scale, mark, t);
    }

    // Checkmark V (p0 -> p1 -> p2) revealed up to fraction t of its total length.
    private static void DrawCheckmark(IDrawingContext ctx, float x, float y, float scale, Color color, float t)
    {
        (float X, float Y) p0 = (x + 4 * scale, y + 9 * scale);
        (float X, float Y) p1 = (x + 7 * scale, y + 12 * scale);
        (float X, float Y) p2 = (x + 13 * scale, y + 6 * scale);
        float l1 = Dist(p0, p1),
            l2 = Dist(p1, p2);
        float drawn = t * (l1 + l2);
        if (drawn <= l1)
        {
            var e = Lerp(p0, p1, l1 > 0 ? drawn / l1 : 0);
            ctx.DrawLine(p0.X, p0.Y, e.X, e.Y, color, 2f);
        }
        else
        {
            ctx.DrawLine(p0.X, p0.Y, p1.X, p1.Y, color, 2f);
            var e = Lerp(p1, p2, l2 > 0 ? (drawn - l1) / l2 : 0);
            ctx.DrawLine(p1.X, p1.Y, e.X, e.Y, color, 2f);
        }
    }

    // Indeterminate dash revealed left-to-right by t.
    private static void DrawDash(IDrawingContext ctx, float x, float y, float scale, Color color, float t)
    {
        (float X, float Y) a = (x + 5 * scale, y + 9 * scale);
        (float X, float Y) b = (x + 13 * scale, y + 9 * scale);
        var e = Lerp(a, b, t);
        ctx.DrawLine(a.X, a.Y, e.X, e.Y, color, 2f);
    }

    private static float Dist((float X, float Y) a, (float X, float Y) b) =>
        MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    private static (float X, float Y) Lerp((float X, float Y) a, (float X, float Y) b, float f) =>
        (a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);

    protected internal override void OnClick()
    {
        if (!Enabled || _isBusy || _isReadOnly) // busy/read-only: input ignored, focus kept (§6 Busy/ReadOnly rows)
            return;

        if (IsThreeState)
        {
            // unchecked → checked → indeterminate → unchecked
            if (_isIndeterminate)
            {
                _isIndeterminate = false;
                _isChecked = false;
            }
            else if (_isChecked)
            {
                _isChecked = false;
                _isIndeterminate = true;
                _markIsCheck = false;
            }
            else
            {
                _isChecked = true;
                _markIsCheck = true;
            }
        }
        else if (_isIndeterminate)
        {
            _isIndeterminate = false;
            _isChecked = true;
        }
        else
        {
            _isChecked = !_isChecked;
        }

        if (_isChecked)
            _markIsCheck = true;
        OnCheckStateChanged();
        // CheckedChanged reports definite checked/unchecked only; the indeterminate step (three-state)
        // changes no boolean and is observable via IsIndeterminate. (Default mode never lands here.)
        if (!_isIndeterminate)
            CheckedChanged?.Invoke(_isChecked);
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        InvalidateBoxStyle();
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available)
    {
        float fontSize = SizeMetrics().FontSize;
        int textWidth = string.IsNullOrEmpty(_text) ? 0 : (int)ThemeRenderer.MeasureText(_text, fontSize).Width;
        int contentWidth = IndicatorSize + (textWidth > 0 ? IndicatorGap + textWidth : 0);
        int textHeight = (int)(fontSize + 4);
        var box = InflateByBoxInsets(new Size(contentWidth, Math.Max(IndicatorSize, textHeight)));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // ── State-change transition (mirrors ToggleSwitch) ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        _checkT = CheckTarget;
        _initialized = true;
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _checkT = CheckTarget; // snap the initial state; only later changes animate
            _initialized = true;
        }
        // Visual-node controls have no HWND to trigger registration earlier — lazily register the
        // first time OwnerWindow/FrameScheduler become available (Button's busy hook).
        if (_isBusy)
            BusySpinner.Start(this);
    }

    private void OnCheckStateChanged()
    {
        if (!_initialized || _isBusy)
            _checkT = CheckTarget; // pre-attach/initial value snaps; busy hides the mark behind the spinner
        else if (Math.Abs(_checkT - CheckTarget) > 0.001)
            StartAnimation();
        Invalidate();
    }

    private void StartAnimation()
    {
        // Re-anchor the active leg on every call, even if already animating — a mid-flight
        // direction reversal (uncheck while still checking) must resume from wherever _checkT
        // currently sits, not restart from 0/1, or the tween would jump.
        _checkFrom = _checkT;
        _checkElapsedMs = 0f;

        if (_animating)
            return;

        if (IsVisualNode && OwnerWindow?.FrameScheduler is { } scheduler)
        {
            _animating = true;
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
        else if (!IsVisualNode && Handle != IntPtr.Zero)
        {
            _animating = true;
            NativeMethods.SetTimer(Handle, CheckAnimTimerId, 8, IntPtr.Zero);
        }
        else
        {
            // No frame source — snap, never latch _animating with nothing to tick it.
            _checkT = CheckTarget;
        }
    }

    private void StopAnimation()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        if (_animating && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, CheckAnimTimerId);
        _animating = false;
    }

    // selection.md:51-54 — 150ms Entrance forward (unchecked -> checked/indeterminate), 90ms
    // (MotionStateMs * MotionExitFactor) Exit reverse. ThemeTokens.MotionStateMs already clamps to 0
    // under reduced motion, so a duration <= 0 here settles on the very next tick for free.
    private void TickAnimation(float deltaMs)
    {
        double target = CheckTarget;
        bool forward = target >= 1.0;
        float duration = forward ? ThemeTokens.MotionStateMs : ThemeTokens.MotionStateMs * ThemeTokens.MotionExitFactor;

        _checkElapsedMs += deltaMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _checkElapsedMs / duration);
        float eased = forward ? Easing.Entrance(raw) : Easing.Exit(raw);
        _checkT = _checkFrom + (target - _checkFrom) * eased;

        if (raw >= 1f)
        {
            _checkT = target;
            StopAnimation();
        }

        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        // Busy and the check tween never overlap (IsBusy settles the tween; state changes while
        // busy snap), so the continuous registration belongs to exactly one of them at a time.
        if (_isBusy)
        {
            _busySpinner.OnFrameTick(deltaMs);
            Invalidate();
            return;
        }
        TickAnimation(deltaMs);
    }

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && (int)wParam == CheckAnimTimerId)
        {
            TickAnimation(8f); // matches the SetTimer interval above
            return IntPtr.Zero;
        }
        return base.HandleMessage(msg, wParam, lParam);
    }

    protected override void OnDisposing()
    {
        BusySpinner.Stop(this);
        StopAnimation();
        base.OnDisposing();
    }

    internal double CheckProgressForTests => _checkT;

    internal void TickForTests(float deltaMs) => TickAnimation(deltaMs);

    // Set the target state and start _checkT at the opposite end (without the
    // headless snap), so TickForTests can ease it across.
    internal void BeginCheckAnimForTests(bool target)
    {
        _isChecked = target;
        _isIndeterminate = false;
        if (target)
            _markIsCheck = true;
        _initialized = true;
        _checkT = target ? 0.0 : 1.0;
        _checkFrom = _checkT;
        _checkElapsedMs = 0f;
        _animating = true;
    }
}
