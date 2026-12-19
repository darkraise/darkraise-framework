namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class RadioButton : Control, IFrameTickable
{
    public RadioButton()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    // selection.md: Space selects a STANDALONE radio (inside a RadioGroup the group owns the
    // keyboard and the option is not focusable); Enter never toggles selection controls.
    protected override bool ActivatesOnSpace => true;

    // State-change transition: 0 = empty ring, 1 = selected (Primary fill in,
    // inner dot grown to full). Eases on select/deselect.
    private double _selectT;
    private double _selectFrom; // _selectT at the start of the active leg — the reversal anchor
    private float _selectElapsedMs;
    private bool _animating;
    private bool _initialized;
    private const int SelectAnimTimerId = 62;

    private double SelectTarget => _isSelected ? 1.0 : 0.0;

    private ControlSize _size = ControlSize.Md;

    /// <summary>
    /// The size ramp step (design-system.md's shared Sm/Md/Lg pattern, the identical recipe to
    /// <see cref="CheckBox.Size"/>). Default <see cref="ControlSize.Md"/> reproduces the pre-ramp
    /// RadioButton exactly. Drives the indicator footprint, the indicator-to-label gap, and the label
    /// font size — resolved once in <see cref="SizeMetrics"/> and read by both <see cref="MeasureOverride"/>
    /// and <see cref="OnPaintContent"/> so the two never disagree (the DWrite measure-vs-paint rule). An
    /// explicit <see cref="IndicatorSize"/> or <see cref="IndicatorGap"/> still wins over the ramp, and
    /// <see cref="InnerDotDiameter"/> keeps scaling for free off <see cref="IndicatorSize"/>. Size is
    /// per-option — a <see cref="RadioGroup"/> does not propagate it across its options.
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
    private int _innerDotDiameter;

    /// <summary>Size of the radio circle. 0 = use the <see cref="Size"/> ramp default (18 at Md).</summary>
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
    /// Per-size (indicator, gap, label font size) — the ONE lookup <see cref="MeasureOverride"/> and
    /// <see cref="OnPaintContent"/> both read (via <see cref="IndicatorSize"/> and <see cref="IndicatorGap"/>
    /// when unset), mirroring <c>CheckBox.SizeMetrics</c> so the two ramps cannot drift. Md reproduces the
    /// framework's pre-ramp constants (<c>SpacingLg + 2</c> = 18, <c>SpacingSm</c> = 8, <c>FontSizeMd</c>)
    /// byte-for-byte; Sm/Lg step the indicator by <c>SpacingXs</c> in each direction from that same anchor.
    /// </summary>
    private (int Indicator, int Gap, float FontSize) SizeMetrics() =>
        Size switch
        {
            ControlSize.Sm => (Tokens.SpacingLg + 2 - Tokens.SpacingXs, Tokens.SpacingXs, Tokens.FontSizeSm),
            ControlSize.Lg => (Tokens.SpacingLg + 2 + Tokens.SpacingXs, Tokens.SpacingMd, Tokens.FontSizeLg),
            _ => (Tokens.SpacingLg + 2, Tokens.SpacingSm, Tokens.FontSizeMd),
        };

    /// <summary>Diameter of the inner dot when selected. 0 = use theme default (IndicatorSize / 3).</summary>
    public int InnerDotDiameter
    {
        get => _innerDotDiameter > 0 ? _innerDotDiameter : IndicatorSize / 3;
        set => _innerDotDiameter = value;
    }

    private string _text = "";
    private bool _isSelected;

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            Invalidate();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            _isSelected = value;
            OnSelectStateChanged();
        }
    }

    public string GroupName { get; set; } = "";

    public event Action<bool>? SelectedChanged;

    private bool _groupInvalid;

    /// <summary>
    /// selection.md RadioButton Invalid row: "handled at group level — the atom shows a
    /// <c>Destructive</c> stroke when its group is invalid" (unselected indicators only).
    /// Internal: written by <see cref="RadioGroup.HasError"/>, never a public API on the atom.
    /// </summary>
    internal bool GroupInvalid
    {
        get => _groupInvalid;
        set
        {
            if (_groupInvalid == value)
                return;
            _groupInvalid = value;
            Invalidate(); // the stroke is content-painted, not box-styled
        }
    }

    private bool _groupReadOnly;

    /// <summary>Written by <see cref="RadioGroup.IsReadOnly"/>. The button selects itself in
    /// <see cref="OnClick"/> before its group hears anything, so the gate has to live here.</summary>
    internal bool GroupReadOnly
    {
        get => _groupReadOnly;
        set
        {
            if (_groupReadOnly == value)
                return;
            _groupReadOnly = value;
            Cursor = value ? CursorType.Arrow : CursorType.Hand;
            Invalidate();
        }
    }

    protected internal override bool IsReadOnlyVisual => _groupReadOnly;

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle();

    // selection.md RadioButton: the ring circles the indicator only, as CheckBox rings its box, so it is painted here
    // rather than through BoxStyle.FocusRing, which would wrap the whole labelled row. Ellipse strokes are centred on
    // their geometry, so each circle is offset by half its stroke: the ring fills the indicator's outermost pixel and
    // the halo sits just outside it.
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        if (!IsFocusVisible)
            return;

        var ring = FocusRing.Default(Tokens);
        float s = IndicatorSize;
        float x = contentArea.X;
        float y = IndicatorTop(contentArea);
        float halo = ring.Width / 2f;
        ctx.DrawEllipse(x - halo, y - halo, s + ring.Width, s + ring.Width, ring.Color, ring.Width);
        // A selected disc is the BorderFocus colour, so the flush ring would vanish into it. It takes the dot's
        // on-colour one pixel inside the edge instead, framed by the fill on both sides, as the checked CheckBox does.
        if (_isSelected)
            ctx.DrawEllipse(x + 1.5f, y + 1.5f, s - 3f, s - 3f, Tokens.Primary.Foreground, 1f);
        else if (ring.InnerColor is { } inner)
            ctx.DrawEllipse(x + 0.5f, y + 0.5f, s - 1f, s - 1f, inner, ring.InnerWidth);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;

        DrawIndicator(ctx, contentArea.X, IndicatorTop(contentArea));

        // Label text — vertically centered, left-aligned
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

        // Unselected ring base — always painted; the selected look fades in over it.
        // Hover/pressed washes are host-relative (§3.1/§6), resolved via HostSurface; the circle
        // rests at Surface1, so the step must clear its own rest fill as well as the host. The
        // stroke emphasizes to ControlBorderHover on hover AND pressed — BorderFocus is focus-only.
        // Read-only freezes the ladder at rest, as CheckBox does: the pointer still hovers a read-only option.
        var unselFill =
            _groupReadOnly ? Tokens.Surface1
            : IsPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Surface1)
            : IsHovered ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Surface1)
            : Tokens.Surface1;
        // A group-level error strokes only the UNSELECTED indicators (selection.md Invalid row)
        // and outranks hover — hover feedback stays visible in the fill.
        var border =
            _groupInvalid && !_isSelected ? Tokens.Destructive.Base
            : _groupReadOnly ? Tokens.ControlBorder
            : IsPressed || IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        ctx.FillEllipse(x, y, s, s, border);
        ctx.FillEllipse(x + 1f, y + 1f, s - 2f, s - 2f, unselFill);

        float t = (float)_selectT;
        if (t <= 0.001f)
            return;

        // Selected: Primary fill fades in (covering the ring at t == 1) and the
        // inner white dot scales up from the centre.
        var selFill =
            _groupReadOnly ? Tokens.Primary.Base
            : IsPressed ? Tokens.Primary.Pressed
            : IsHovered ? Tokens.Primary.Hover
            : Tokens.Primary.Base;
        ctx.FillEllipse(x, y, s, s, selFill.WithAlpha((byte)(t * 255f)));

        float dot = InnerDotDiameter * t;
        float dotOffset = (s - dot) / 2f;
        ctx.FillEllipse(x + dotOffset, y + dotOffset, dot, dot, Tokens.Primary.Foreground);
    }

    protected internal override void OnClick()
    {
        if (!Enabled || _groupReadOnly)
            return;

        _isSelected = true;

        // Deselect siblings with the same GroupName — their IsSelected setter
        // eases their dot back out.
        if (Parent is ContainerControl container && !string.IsNullOrEmpty(GroupName))
        {
            foreach (var child in container.Children)
            {
                if (child is RadioButton rb && !ReferenceEquals(rb, this) && rb.GroupName == GroupName)
                {
                    rb.IsSelected = false;
                    rb.InvalidateBoxStyle();
                }
            }
        }

        SelectedChanged?.Invoke(true);
        OnSelectStateChanged();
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
        _selectT = SelectTarget;
        _initialized = true;
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _selectT = SelectTarget; // snap the initial state; only later changes animate
            _initialized = true;
        }
    }

    private void OnSelectStateChanged()
    {
        if (!_initialized)
            _selectT = SelectTarget; // pre-attach / initial value snaps
        else if (Math.Abs(_selectT - SelectTarget) > 0.001)
            StartAnimation();
        Invalidate();
    }

    private void StartAnimation()
    {
        // Re-anchor the active leg on every call, even if already animating — a mid-flight
        // direction reversal (deselect while still selecting) must resume from wherever
        // _selectT currently sits, not restart from 0/1, or the tween would jump.
        _selectFrom = _selectT;
        _selectElapsedMs = 0f;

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
            NativeMethods.SetTimer(Handle, SelectAnimTimerId, 8, IntPtr.Zero);
        }
        else
        {
            // No frame source — snap, never latch _animating with nothing to tick it.
            _selectT = SelectTarget;
        }
    }

    private void StopAnimation()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        if (_animating && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, SelectAnimTimerId);
        _animating = false;
    }

    // selection.md:114-117 — 150ms Entrance forward (deselected -> selected), 90ms
    // (MotionStateMs * MotionExitFactor) Exit reverse. ThemeTokens.MotionStateMs already clamps to 0
    // under reduced motion, so a duration <= 0 here settles on the very next tick for free.
    private void TickAnimation(float deltaMs)
    {
        double target = SelectTarget;
        bool forward = target >= 1.0;
        float duration = forward ? ThemeTokens.MotionStateMs : ThemeTokens.MotionStateMs * ThemeTokens.MotionExitFactor;

        _selectElapsedMs += deltaMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _selectElapsedMs / duration);
        float eased = forward ? Easing.Entrance(raw) : Easing.Exit(raw);
        _selectT = _selectFrom + (target - _selectFrom) * eased;

        if (raw >= 1f)
        {
            _selectT = target;
            StopAnimation();
        }

        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => TickAnimation(deltaMs);

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_TIMER && (int)wParam == SelectAnimTimerId)
        {
            TickAnimation(8f); // matches the SetTimer interval above
            return IntPtr.Zero;
        }
        return base.HandleMessage(msg, wParam, lParam);
    }

    protected override void OnDisposing()
    {
        StopAnimation();
        base.OnDisposing();
    }

    internal double SelectProgressForTests => _selectT;

    internal void TickForTests(float deltaMs) => TickAnimation(deltaMs);

    // Set the target state and start _selectT at the opposite end (without the
    // headless snap), so TickForTests can ease it across.
    internal void BeginSelectAnimForTests(bool target)
    {
        _isSelected = target;
        _initialized = true;
        _selectT = target ? 0.0 : 1.0;
        _selectFrom = _selectT;
        _selectElapsedMs = 0f;
        _animating = true;
    }
}
