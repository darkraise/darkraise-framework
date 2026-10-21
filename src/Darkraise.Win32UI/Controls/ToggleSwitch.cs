namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A toggle switch control — pill-shaped track with sliding circle thumb.
/// </summary>
public class ToggleSwitch : Control, IFrameTickable
{
    public ToggleSwitch()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    // actions.md: "Tab focuses the switch; Space and Enter toggle. Left arrow sets off, Right arrow
    // sets on (absolute, not relative)."
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    private ControlSize _size = ControlSize.Md;

    /// <summary>
    /// The size ramp step (design-system.md's shared Sm/Md/Lg pattern, the identical recipe to
    /// <see cref="CheckBox.Size"/> and <see cref="RadioButton.Size"/>). Default
    /// <see cref="ControlSize.Md"/> reproduces the pre-ramp ToggleSwitch exactly (44x24 track,
    /// 18px thumb). Drives the track/thumb footprint — resolved once in <see cref="SizeMetrics"/>
    /// and read by all four geometry consumers: <see cref="InSwitchArea"/> (the hit gate), the
    /// manually painted focus ring in <see cref="OnPaintForeground"/>, the track/thumb paint in
    /// <see cref="OnPaintContent"/>, and <see cref="MeasureOverride"/> — so none of the four can
    /// disagree (the same DWrite measure-vs-paint rule, extended here to hit-testing and the
    /// ring). An explicit <see cref="TrackWidth"/> or <see cref="TrackHeight"/> override still
    /// wins over the ramp. The label stays at <c>Tokens.FontSizeMd</c> at every step — unlike
    /// CheckBox/RadioButton, the switch has no size-coupled type in the spec.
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

    private ToggleSwitchVariant _variant = ToggleSwitchVariant.Filled;

    /// <summary>
    /// Track/stroke chrome (<see cref="ToggleSwitchVariant"/>). Default <see cref="ToggleSwitchVariant.Filled"/>
    /// reproduces the pre-variant paint exactly: <see cref="OnPaintContent"/>'s colour resolution only takes
    /// the <see cref="ToggleSwitchVariant.Outlined"/> branch when this is set. <see cref="ComputeBoxStyle"/>
    /// is unaffected either way — the track is painted content, not the box.
    /// </summary>
    public ToggleSwitchVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            Invalidate();
        }
    }

    // TrackWidth/TrackHeight/ThumbSize/ThumbMargin are intentionally NOT in the {IsOn, Size, Variant}
    // Draml-exposed trio (see DramlRegistry) — they're raw-pixel escape hatches, matching the
    // CheckBox.IndicatorSize/IndicatorGap convention. The semantic Size ramp is the Draml-exposed knob.
    private int _trackWidth;
    private int _trackHeight;

    /// <summary>Width of the track in pixels. 0 = use the <see cref="Size"/> ramp default (44 at Md).</summary>
    public int TrackWidth
    {
        get => _trackWidth > 0 ? _trackWidth : SizeMetrics().TrackWidth;
        set => _trackWidth = value;
    }

    /// <summary>Height of the track in pixels. 0 = use the <see cref="Size"/> ramp default (24 at Md).</summary>
    public int TrackHeight
    {
        get => _trackHeight > 0 ? _trackHeight : SizeMetrics().TrackHeight;
        set => _trackHeight = value;
    }

    /// <summary>Diameter of the sliding thumb. Always the <see cref="Size"/> ramp value (14/18/22) — no manual override.</summary>
    private int ThumbSize => SizeMetrics().ThumbSize;

    /// <summary>Gap between the thumb and the track edge. Constant (3px) at every <see cref="Size"/> step.</summary>
    private int ThumbMargin => SizeMetrics().ThumbMargin;

    /// <summary>
    /// Per-size (track width, track height, thumb size, thumb margin) — the ONE lookup
    /// <see cref="TrackWidth"/>, <see cref="TrackHeight"/>, <see cref="ThumbSize"/>, and
    /// <see cref="ThumbMargin"/> all resolve through, mirroring <c>CheckBox.SizeMetrics</c> so the
    /// ramps cannot drift. Md reproduces the framework's pre-ramp constants byte-for-byte (44x24
    /// track, 18px thumb, 3px margin); Sm/Lg step the track by 8px (width) / 4px (height) and the
    /// thumb by 4px in each direction from that same anchor — the margin holds at 3px at every
    /// size, so thumb size = track height - 2*margin remains internally consistent throughout.
    /// </summary>
    private (int TrackWidth, int TrackHeight, int ThumbSize, int ThumbMargin) SizeMetrics() =>
        Size switch
        {
            ControlSize.Sm => (36, 20, 14, 3),
            ControlSize.Lg => (52, 28, 22, 3),
            _ => (44, 24, 18, 3),
        };

    // Animation
    private double _thumbPosition; // 0.0 = off, 1.0 = on — the shared eased progress for thumb X and track color
    private double _thumbFrom; // _thumbPosition at the start of the active leg — the reversal anchor
    private float _thumbElapsedMs;
    private bool _animating;
    private const int AnimTimerId = 60;

    private bool _isOn;
    private bool _initialized;

    // Interaction is restricted to the switch graphic (the left TrackWidth column) so a stretched
    // control or its trailing label no longer toggles when clicked anywhere on the row. _pressInSwitch
    // gates the click; _overSwitch drives the hover fill and cursor.
    private bool _pressInSwitch;
    private bool _overSwitch;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
                return;
            _isOn = value;

            if (_initialized)
                StartAnimation();
            else
                _thumbPosition = value ? 1.0 : 0.0;

            IsOnChanged?.Invoke(value);
            Invalidate();
        }
    }

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        _thumbPosition = _isOn ? 1.0 : 0.0;
        _initialized = true;
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            _thumbPosition = _isOn ? 1.0 : 0.0;
            _initialized = true;
        }
    }

    private string? _label;

    public string? Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Invalidate();
            RequestHostLayout(); // the label extends the measured width beyond the track
        }
    }

    public event Action<bool>? IsOnChanged;

    // The switch graphic occupies the left TrackWidth column of the content box, where OnPaintContent
    // draws it. Only this column is interactive.
    private bool InSwitchArea(int x)
    {
        int localX = x - LocalContentBox().X;
        return localX >= 0 && localX < TrackWidth;
    }

    protected internal override void OnClick()
    {
        if (!Enabled || !_pressInSwitch)
            return;
        IsOn = !IsOn;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        switch (keyCode)
        {
            case VkLeft:
                IsOn = false;
                return true;
            case VkRight:
                IsOn = true;
                return true;
            case VkReturn:
            case VkSpace:
                // Keyboard activation always targets the switch itself — OnClick's _pressInSwitch
                // gate exists to keep a mouse click on the trailing label from toggling, which has
                // no keyboard equivalent (there is no "outside the switch column" via Tab/Enter/Space).
                _pressInSwitch = true;
                break;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            _pressInSwitch = InSwitchArea(x);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        InvalidateBoxStyle();
    }

    // Pressed only paints while the press originated in the switch column — a drag started on the
    // trailing label (outside the hit target) must not depress the track.
    private bool IsSwitchPressed => IsPressed && _pressInSwitch;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = InSwitchArea(x);
        Cursor = over ? CursorType.Hand : CursorType.Arrow;
        if (over != _overSwitch)
        {
            _overSwitch = over;
            InvalidateBoxStyle();
            Invalidate();
        }
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_overSwitch)
        {
            _overSwitch = false;
            Invalidate();
        }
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

    protected override BoxStyle ComputeBoxStyle() => new BoxStyle();

    // actions.md ToggleSwitch: "Focus ring — §6 ring + halo drawn around the track only, following
    // the pill radius; never around the label" (A-26) — so the ring is painted here around the
    // track rect instead of through BoxStyle.FocusRing, which would wrap the whole labeled box.
    // OnPaintForeground runs after the child clip is released, so the outside halo isn't clipped.
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        if (!IsFocusVisible)
            return;

        var trackY = contentArea.Y + (contentArea.Height - TrackHeight) / 2f;
        var ring = FocusRing.Default(Tokens);
        VisualTreeRenderer.PaintFocusRingAt(
            ctx,
            contentArea.X,
            trackY,
            TrackWidth,
            TrackHeight,
            new CornerRadius(TrackHeight / 2f),
            ring,
            ring.Width
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var ox = (float)contentArea.X;
        var oy = (float)contentArea.Y;

        // Track position (vertically centered)
        var trackY = oy + (h - TrackHeight) / 2f;

        // Track fill — actions.md ToggleSwitch states: ON rides the same Primary rest/hover/pressed
        // ramp as every other binary control; OFF stays a neutral well whose hover/press lift is
        // host-relative (§3.1: Surface1/Surface2 on the page, Surface3/BorderHover on overlays),
        // never picking up the accent. Press is gated to the switch column, matching the click gate.
        // actions.md:274-276: the track crossfades over the same 150ms as the thumb travel, so both
        // read _thumbPosition — the shared eased progress — rather than swapping instantly on _isOn.
        // restFill: the off-track rests at SurfaceSunken, so the step must clear the TRACK, not
        // just the host — without it, a base-hosted switch hovered to Surface1 over its own
        // Sunken track, which is 1.017:1 in light (invisible).
        var offColor =
            IsSwitchPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Sunken)
            : _overSwitch ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Sunken)
            : Tokens.SurfaceSunken;
        var onColor =
            IsSwitchPressed ? Tokens.Primary.Pressed
            : _overSwitch ? Tokens.Primary.Hover
            : Tokens.Primary.Base;

        // Outlined never fills the track with the accent — it stays the same Sunken well at every
        // state, so ON has to read through the stroke and thumb below instead of the fill.
        bool outlined = Variant == ToggleSwitchVariant.Outlined;
        var trackColor = outlined ? offColor : Color.Lerp(offColor, onColor, (float)_thumbPosition);

        ctx.FillRoundedRect(ox, trackY, TrackWidth, TrackHeight, TrackHeight / 2f, trackColor);

        // Outlined's stroke/thumb are the switch's only ON-state colour-carrying marks painted on a
        // neutral surface, so design-system.md §10's ≥3:1 UI-glyph floor governs — not the §3.4
        // on-color 2:1 rule, which only covers a foreground painted on the accent's OWN solid fill
        // (Filled's track), never SurfaceSunken. onColor's raw ramp step measured as low as 2.59:1
        // (Base) against SurfaceSunken in some palettes — under the 3:1 floor — so EnsureContrast
        // walks whichever ramp step (Base/Hover/Pressed) is active toward black/white until the pair
        // actually clears it, rather than trusting the ramp to already do so.
        var outlinedAccent = outlined ? ColorHelper.EnsureContrast(onColor, Tokens.SurfaceSunken, 3.0) : default;

        // OFF keeps a hairline edge in both variants (Filled's "the accent fill IS the edge" only
        // holds once ON, since Outlined's track never fills with the accent to begin with — so
        // Outlined strokes an accent edge there too). Pixel-snapped so the 1px stroke renders crisp
        // instead of straddling two rows.
        Color? borderColor =
            !_isOn ? (_overSwitch ? Tokens.BorderHover : Tokens.Border)
            : outlined ? outlinedAccent
            : null;
        if (borderColor is { } strokeColor)
        {
            float bx = MathF.Floor(ox) + 0.5f;
            float by = MathF.Floor(trackY) + 0.5f;
            float bh = TrackHeight - 1f;
            ctx.DrawRoundedRect(bx, by, TrackWidth - 1f, bh, bh / 2f, strokeColor, 1f);
        }

        // Thumb position (animated)
        var thumbOffX = ThumbMargin;
        var thumbOnX = TrackWidth - ThumbSize - ThumbMargin;
        var thumbX = ox + thumbOffX + (float)_thumbPosition * (thumbOnX - thumbOffX);
        var thumbY = trackY + ThumbMargin;

        // Thumb color — OFF is ForegroundMuted (not full-strength Foreground): the muted glyph
        // reserves full contrast for content that means something, matching Toggle's rest glyph.
        // ON: Filled's track is a solid Primary fill, so Primary.Foreground (tuned for contrast
        // against Primary.Base) reads correctly against it. Outlined's track stays SurfaceSunken, so
        // it shares the same contrast-guaranteed outlinedAccent as the stroke above instead (measured
        // as low as 1.01:1 with Primary.Foreground against SurfaceSunken in some palettes — invisible).
        var thumbColor =
            !_isOn ? Tokens.ForegroundMuted
            : outlined ? outlinedAccent
            : Tokens.Primary.Foreground;

        ctx.FillEllipse(thumbX, thumbY, ThumbSize, ThumbSize, thumbColor);

        // Label text (to the right of the track)
        if (!string.IsNullOrEmpty(Label))
        {
            var labelX = ox + TrackWidth + Tokens.SpacingSm;
            var labelColor = Tokens.Foreground;
            ThemeRenderer.DrawText(
                ctx,
                Label,
                labelColor,
                labelX,
                oy,
                w - TrackWidth - Tokens.SpacingSm,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    public override Size MeasureOverride(Size available)
    {
        int contentW = TrackWidth;
        if (!string.IsNullOrEmpty(Label))
            contentW += Tokens.SpacingSm + (int)ThemeRenderer.MeasureText(Label, Tokens.FontSizeMd).Width;
        var box = InflateByBoxInsets(new Size(contentW, Tokens.ControlHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // ── Animation ──

    private void StartAnimation()
    {
        // Re-anchor the active leg on every call, even if already animating — a mid-flight
        // direction reversal must resume from wherever _thumbPosition currently sits, not
        // restart from 0/1, or the tween would jump.
        _thumbFrom = _thumbPosition;
        _thumbElapsedMs = 0f;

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
            NativeMethods.SetTimer(Handle, AnimTimerId, 8, IntPtr.Zero);
        }
        else
        {
            // No frame source — e.g. popover-hosted content whose subtree has
            // no OwnerWindow. Snap to the target instead of latching
            // _animating with nothing to tick it, which froze the thumb at
            // its old position for every toggle after the first.
            _thumbPosition = _isOn ? 1.0 : 0.0;
        }
    }

    private void StopAnimation()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;

        if (_animating && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, AnimTimerId);

        _animating = false;
    }

    // actions.md:274-276 — the thumb (and the crossfading track) run the Movement curve over
    // 150ms in EITHER direction; the switch has no exit asymmetry, unlike CheckBox/RadioButton.
    // ThemeTokens.MotionStateMs already clamps to 0 under reduced motion, so a duration <= 0 here
    // settles on the very next tick for free.
    private void TickAnimation(float deltaMs)
    {
        var target = _isOn ? 1.0 : 0.0;
        float duration = ThemeTokens.MotionStateMs;

        _thumbElapsedMs += deltaMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _thumbElapsedMs / duration);
        float eased = Easing.Movement(raw);
        _thumbPosition = _thumbFrom + (target - _thumbFrom) * eased;

        if (raw >= 1f)
        {
            _thumbPosition = target;
            StopAnimation();
        }

        Invalidate();
    }

    void IFrameTickable.OnFrameTick(float deltaMs) => TickAnimation(deltaMs);

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        if (msg == Core.NativeConstants.WM_TIMER && (int)wParam == AnimTimerId)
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

    internal double ThumbProgressForTests => _thumbPosition;

    internal void TickForTests(float deltaMs) => TickAnimation(deltaMs);

    internal void SetThumbProgressForTest(float t) => _thumbPosition = t;

    // Set the target state and start _thumbPosition at the opposite end (without the
    // headless snap), so TickForTests can ease it across.
    internal void BeginThumbAnimForTests(bool target)
    {
        _isOn = target;
        _initialized = true;
        _thumbPosition = target ? 0.0 : 1.0;
        _thumbFrom = _thumbPosition;
        _thumbElapsedMs = 0f;
        _animating = true;
    }
}
