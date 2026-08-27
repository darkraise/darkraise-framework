namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// 360-degree angle selector — mirrors the web template's <c>&lt;AngleSlider&gt;</c>.
/// range-pickers.md §AngleSlider: a sunken ring track, a rounded-cap <c>Primary</c> sweep from 0° to
/// the current value, a 12px thumb riding the ring, a centered "{deg}°" readout, and a 12-o'clock
/// origin notch. 0° is at 12 o'clock and positive angles run clockwise (screen convention).
/// </summary>
public class AngleSlider : Control, IFrameTickable
{
    public AngleSlider()
    {
        UsesBoxModel = true;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    private float _valueDegrees;
    private bool _compact;
    private bool _initialized;
    private readonly AngleTween _tween = new();

    // Thumb-fill hover tempo (range-pickers.md States: "Hover ... 90ms in / 140ms out"; pressed is
    // instant, so it reads IsPressed directly rather than joining this blend).
    private float _hoverT;

    private const int DefaultSize = 80;
    private const int CompactSize = 48;
    private const float ThumbDiameter = 12f;
    private const float ThumbStroke = 1f;
    private const float NotchLength = 4f;
    private const float NotchWidth = 1f;

    [ThemeExempt(
        "focus geometry — §12's named exemption class: the 1px breathing gap between the ring track and the §6 "
            + "focus halo (range-pickers.md AngleSlider focus recipe: halo 'drawn just outside the ring track')"
    )]
    private const float FocusInnerGap = 1f;

    /// <summary>
    /// Current angle in degrees, normalised to <c>[0, 360)</c>. Setting this (e.g. from a binding)
    /// animates the sweep/thumb along the shorter arc via <see cref="AngleTween"/> (a framerate-independent
    /// decay at the range-pickers.md Motion tempo; reduced motion snaps) and raises
    /// <see cref="ValueChanged"/>, so it is safe to drive two-way bindings through it.
    /// Drag updates go through the instant (non-animated) internal path.
    /// </summary>
    public float ValueDegrees
    {
        get => _valueDegrees;
        set => SetValueDegrees(value, animate: true);
    }

    /// <summary>
    /// Degrees moved per arrow-key press (range-pickers.md:264, default 1°) and, when set, the grid
    /// both drag and keyboard snap to (Shift still moves 15° regardless). Alt held during a drag
    /// bypasses the snap. Defaults to 1° — matching the always-on 1° keyboard step that predates the
    /// drag-snap feature — so leaving it at its default keeps existing keyboard behavior unchanged;
    /// set it to <c>null</c> for a fully continuous (unsnapped) drag.
    /// </summary>
    public float? Step { get; set; } = 1f;

    /// <summary>48×48 box with the readout hidden — inspector rows and toolbars (range-pickers.md
    /// Variants). Default is the 80×80 box with the readout shown.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value)
                return;
            _compact = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    public event Action<float>? ValueChanged;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkShift = 0x10;
    private const int VkMenu = 0x12; // Alt
    private const float ShiftStepDegrees = 15f;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    private void SetValueDegrees(float value, bool animate)
    {
        if (!float.IsFinite(value))
            return;
        var normalized = Normalize(value);
        if (normalized == _valueDegrees)
            return;
        _valueDegrees = normalized;
        ValueChanged?.Invoke(_valueDegrees);

        if (animate && _initialized && IsVisualNode && OwnerWindow?.FrameScheduler is not null)
        {
            // Shorter-arc (D8): retarget to the numerically-nearest equivalent of `normalized` to the
            // tween's current (unwrapped) angle so AngleTween's plain linear ease never unwinds a full
            // turn crossing 0°/360°.
            _tween.To(_tween.Current + WrapDelta(_tween.Current, normalized));
            EnsureRegistered();
        }
        else
        {
            _tween.Snap(normalized);
        }
        Invalidate();
    }

    private static float Normalize(float deg) => ((deg % 360f) + 360f) % 360f;

    /// <summary>The delta (in (-180, 180]) to add to <paramref name="current"/> so it lands on the
    /// angle numerically nearest to <paramref name="target"/> — the shorter-arc adjustment.</summary>
    private static float WrapDelta(float current, float target)
    {
        float delta = target - current;
        return delta - 360f * MathF.Round(delta / 360f);
    }

    /// <summary>The angle actually painted (sweep + thumb) — the animated/dragged value, distinct
    /// from the committed <see cref="ValueDegrees"/> so a programmatic jump eases visually while the
    /// readout (range-pickers.md: "the current value") reports the real, already-committed number.</summary>
    private float DrawnDegrees => Normalize(_tween.Current);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int size = Math.Min(contentArea.Width, contentArea.Height);
        // Snap the ring's center to whole pixels — a half-pixel center makes the 4px ring stroke
        // render asymmetrically (range-pickers.md D2D notes).
        float cx = MathF.Round(contentArea.X + contentArea.Width / 2f);
        float cy = MathF.Round(contentArea.Y + contentArea.Height / 2f);
        float ringThickness = Tokens.SpacingXs;
        float r = size / 2f - ringThickness;
        if (r <= 0f)
            return;

        // Ring track.
        ctx.DrawEllipse(cx - r, cy - r, r * 2, r * 2, Tokens.SurfaceSunken, ringThickness);

        // Sweep — 0° at 12 o'clock, clockwise (D4). CircularProgressBar's arc mechanism: a zero sweep
        // draws nothing, a 360° sweep degenerates to a full ellipse (never reached in practice since
        // ValueDegrees is normalized to [0, 360)).
        float sweep = DrawnDegrees;
        if (sweep > 0.01f)
            ArcPainter.DrawArc(ctx, cx - r, cy - r, r * 2, ringThickness, -90f, sweep, Tokens.Primary.Base);

        // Origin notch — just outside the ring at 12 o'clock; drops to BorderSubtle when disabled
        // (the one recolor the disabled recipe names explicitly; sweep/thumb/readout just dim).
        var notchColor = Enabled ? Tokens.Border : Tokens.BorderSubtle;
        float notchTop = cy - r - ringThickness / 2f - NotchLength;
        ctx.FillRectangle(cx - NotchWidth / 2f, notchTop, NotchWidth, NotchLength, notchColor);

        // Thumb — centered ON the ring at the drawn angle.
        float rad = (sweep - 90f) * MathF.PI / 180f;
        float tx = cx + MathF.Cos(rad) * r;
        float ty = cy + MathF.Sin(rad) * r;
        float tr = ThumbDiameter / 2f;
        ctx.FillEllipse(tx - tr, ty - tr, ThumbDiameter, ThumbDiameter, Tokens.Border);
        ctx.FillEllipse(
            tx - tr + ThumbStroke,
            ty - tr + ThumbStroke,
            ThumbDiameter - 2 * ThumbStroke,
            ThumbDiameter - 2 * ThumbStroke,
            ThumbFillColor()
        );

        // Readout — the real committed value (not the mid-animation drawn one), hidden when Compact.
        if (!Compact)
        {
            bool emphasize = IsPressed;
            float fontSize = emphasize ? Tokens.FontSizeEmphasis : Tokens.FontSizeMd;
            int weight = emphasize ? Tokens.FontWeightBold : Tokens.FontWeightNormal;
            string text = Step is { } s && s > 0f && s < 1f ? $"{_valueDegrees:0.#}°" : $"{MathF.Round(_valueDegrees):0}°";
            Renderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                cx - r,
                cy - fontSize,
                r * 2,
                fontSize * 2,
                fontSize,
                weight,
                hAlign: 1,
                vAlign: 1
            );
        }

        // Focus-visible: a CIRCULAR 1px BorderFocus ring + 3px 25%-alpha halo just outside the ring
        // track — painted here (not via BoxStyle's rectangular ring, which would trace the bounding
        // square instead of the dial).
        if (IsFocusVisible)
        {
            float innerR = r + ringThickness / 2f + FocusInnerGap;
            ctx.DrawEllipse(cx - innerR, cy - innerR, innerR * 2, innerR * 2, Tokens.BorderFocus, 1f);
            float haloR = innerR + 0.5f + Tokens.FocusHaloWidth / 2f;
            var haloColor = Tokens.Primary.Base.WithAlpha((byte)(255 * Tokens.FocusHaloAlpha));
            ctx.DrawEllipse(cx - haloR, cy - haloR, haloR * 2, haloR * 2, haloColor, Tokens.FocusHaloWidth);
        }
    }

    private Color ThumbFillColor()
    {
        if (IsPressed)
            return Tokens.Primary.Pressed;
        if (_hoverT <= 0.001f)
            return Tokens.Primary.Base;
        if (_hoverT >= 0.999f)
            return Tokens.Primary.Hover;
        return Color.Lerp(Tokens.Primary.Base, Tokens.Primary.Hover, _hoverT);
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int d = Compact ? CompactSize : DefaultSize;
        return new(HasExplicitWidth ? AuthoredWidth : d, HasExplicitHeight ? AuthoredHeight : d);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The dial is a fixed-size circle centred in its box, so a wider box only adds empty margin.
        // Cap to the natural (or explicit) extent.
        int d = Compact ? CompactSize : DefaultSize;
        int w = HasExplicitWidth ? Width : d;
        int h = HasExplicitHeight ? Height : d;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, w), Math.Min(bounds.Height, h)));
        if (!_initialized)
        {
            _tween.Snap(_valueDegrees); // the first frame is not animated (idle-zero invariant)
            _initialized = true;
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            else
                NativeMethods.SetCapture(Handle);
            UpdateAngle(x, y, AltHeld());
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left)
        {
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            else
                NativeMethods.ReleaseCapture();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsPressed && Enabled)
            UpdateAngle(x, y, AltHeld());
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        EnsureRegistered();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        EnsureRegistered();
    }

    private static bool AltHeld() => (NativeMethods.GetKeyState(VkMenu) & 0x8000) != 0;

    private void UpdateAngle(int x, int y, bool bypassSnap)
    {
        int cx = Width / 2;
        int cy = Height / 2;
        // D4: 12 o'clock zero, clockwise — the Atan2 inverse of the paint mapping (θ − 90°): pointer
        // at top (screen angle −90°) yields 0°, pointer at right (screen angle 0°) yields 90°.
        float raw = MathF.Atan2(y - cy, x - cx) * 180f / MathF.PI + 90f;
        if (!bypassSnap && Step is { } step && step > 0f)
            raw = MathF.Round(raw / step) * step;
        SetValueDegrees(raw, animate: false); // drags track the pointer 1:1, instantly
    }

    /// <summary>Test seam: drives the real drag path without a live Alt key read (mirrors the
    /// explicit-shift keyboard seam below).</summary>
    internal void UpdateAngleForTest(int x, int y, bool altHeld) => UpdateAngle(x, y, altHeld);

    /// <summary>range-pickers.md:264 — Right/Up = +Step, Left/Down = −Step, Shift+arrow = 15°,
    /// Home = 0°; <see cref="ValueDegrees"/>'s setter already wraps across 0/360. Reads the live
    /// Shift state and forwards to the explicit-shift overload below.</summary>
    protected internal override bool OnKeyDown(int keyCode) =>
        OnKeyDown(keyCode, (NativeMethods.GetKeyState(VkShift) & 0x8000) != 0);

    /// <summary>
    /// Test seam mirroring <see cref="Core.InputRouter.HandleTabKey"/>: <c>GetKeyState</c> reads
    /// the live keyboard and isn't settable from a test, so the actual key logic takes an
    /// explicit <paramref name="shift"/> instead of reading it itself.
    /// </summary>
    internal bool OnKeyDown(int keyCode, bool shift)
    {
        float delta = shift ? ShiftStepDegrees : Step ?? 1f;

        switch (keyCode)
        {
            case VkRight:
            case VkUp:
                ValueDegrees += delta;
                return true;
            case VkLeft:
            case VkDown:
                ValueDegrees -= delta;
                return true;
            case VkHome:
                ValueDegrees = 0f;
                return true;
        }

        return base.OnKeyDown(keyCode);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool busy = _tween.Tick(deltaMs);

        float target = IsHovered && !IsPressed ? 1f : 0f;
        if (_hoverT != target)
        {
            float stepMs = target > _hoverT ? Tokens.MotionMicroMs : Tokens.HoverOutMs;
            float step = stepMs > 0f ? deltaMs / stepMs : float.MaxValue;
            if (MathF.Abs(target - _hoverT) <= step)
                _hoverT = target;
            else
                _hoverT += MathF.Sign(target - _hoverT) * step;
            busy = true;
        }

        if (!busy)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    private void EnsureRegistered()
    {
        if (TickScheduler is null && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
        }
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal float DrawnDegreesForTest => DrawnDegrees;

    internal float HoverTForTest => _hoverT;

    // Test-only: retarget the value without the live-scheduler gate so OnFrameTick easing can be
    // exercised headlessly, mirroring CircularProgressBar.AnimateToForTest.
    internal void AnimateToForTest(float value)
    {
        _tween.To(_tween.Current + WrapDelta(_tween.Current, Normalize(value)));
        _valueDegrees = Normalize(value);
    }
}
