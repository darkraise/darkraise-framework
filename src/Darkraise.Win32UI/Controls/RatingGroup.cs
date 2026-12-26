namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Icon-rating selector — mirrors the web template's <c>&lt;RatingGroup&gt;</c>. Renders
/// <see cref="Max"/> glyphs of <see cref="Icon"/> (default <see cref="IconKind.Star"/>) in a row.
/// <see cref="Value"/> is a <see cref="double"/>: whole values fill whole glyphs, fractional values
/// fill a glyph partially (left-to-right), so <c>3.5</c> shows three full glyphs and a half. Clicking
/// commits a value (snapped to halves when <see cref="AllowHalf"/> is set, otherwise whole); hovering
/// previews it. Active glyphs wipe in and the hovered glyph pops, animated through the frame scheduler.
/// </summary>
public class RatingGroup : Control, IFrameTickable
{
    private const float FillTweenMs = 180f;
    private const float ScaleTweenMs = 130f;
    private const float HoverScale = 1.22f;

    public RatingGroup()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
        Focusable = true;
    }

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkDelete = 0x2E;
    private const int VkBack = 0x08;

    private int _max = 5;
    private double _value;
    private double? _hoverValue;
    private int _hoverIndex = -1;
    private float[] _fill = new float[5];
    private float[] _scale = new float[5];
    private bool _initialized;

    public int Max
    {
        get => _max;
        set
        {
            var v = System.Math.Max(0, value);
            if (_max == v)
                return;
            _max = v;
            _fill = new float[_max];
            _scale = new float[_max];
            for (int i = 0; i < _max; i++)
                _scale[i] = 1f;
            _value = System.Math.Clamp(_value, 0, _max);
            _hoverValue = null;
            _hoverIndex = -1;
            _initialized = false;
            RequestHostLayout();
        }
    }

    /// <summary>The rating, in <c>[0, Max]</c>. Fractional values render a partial final glyph.</summary>
    public double Value
    {
        get => _value;
        set
        {
            if (!double.IsFinite(value))
                return;
            var v = System.Math.Clamp(value, 0, _max);
            if (_value == v)
                return;
            _value = v;
            ValueChanged?.Invoke(_value);
            SyncTargets();
        }
    }

    private bool _isReadOnly;

    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            _isReadOnly = value;
            Cursor = value ? CursorType.Arrow : CursorType.Hand;
            // range-pickers.md:352-353 — readonly instances stay out of the tab order.
            Focusable = !value;
            if (value)
                ClearHoverPreview(); // the pointer may rest on a glyph, and only leaving would end its preview
        }
    }

    /// <summary>When set, clicking the left half of a glyph commits a <c>.5</c> step.</summary>
    public bool AllowHalf { get; set; }

    /// <summary>The glyph drawn for each rating item (default <see cref="IconKind.Star"/>).</summary>
    public IconKind Icon { get; set; } = IconKind.Star;

    public int IconSize { get; set; } = 20;

    private int? _gap;

    /// <summary>Gap between glyphs. Defaults to <c>Tokens.SpacingXs</c> (range-pickers.md:297).</summary>
    public int Gap
    {
        get => _gap ?? Tokens.SpacingXs;
        set => _gap = value;
    }

    public event System.Action<double>? ValueChanged;

    private int Stride => IconSize + Gap;
    private double Effective => _hoverValue ?? _value;

    // Per-item fill fraction in [0,1]: item i is filled by however much of the value falls past it.
    private float FillFraction(int i) => (float)System.Math.Clamp(Effective - i, 0.0, 1.0);

    private float ScaleTarget(int i) => i == _hoverIndex ? HoverScale : 1f;

    private void SyncTargets()
    {
        if (_initialized && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            TickScheduler = fs;
            TickScheduler.RegisterContinuous(this);
        }
        else
        {
            Snap();
        }
        Invalidate();
    }

    private void Snap()
    {
        for (int i = 0; i < _max; i++)
        {
            _fill[i] = FillFraction(i);
            _scale[i] = ScaleTarget(i);
        }
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool busy = false;
        float fStep = deltaMs / FillTweenMs;
        float sStep = deltaMs / ScaleTweenMs;
        for (int i = 0; i < _max; i++)
        {
            busy |= Approach(ref _fill[i], FillFraction(i), fStep);
            busy |= Approach(ref _scale[i], ScaleTarget(i), sStep);
        }
        if (!busy)
        {
            TickScheduler?.UnregisterContinuous(this);
            TickScheduler = null;
        }
    }

    private static bool Approach(ref float v, float target, float step)
    {
        if (!float.IsFinite(target))
        {
            v = 0f;
            return false;
        }
        if (System.MathF.Abs(v - target) <= step)
        {
            v = target;
            return false;
        }
        v += System.MathF.Sign(target - v) * step;
        return true;
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (!_initialized)
        {
            Snap();
            _initialized = true;
        }
    }

    // range-pickers.md:323 — 1px BorderFocus + 3px 25%-alpha halo around the whole glyph row,
    // RadiusSm corners, keyboard-only (IsFocusVisible).
    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Radius = new CornerRadius(Tokens.RadiusSm),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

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

    /// <summary>range-pickers.md:347-348 — Right/Up = +step, Left/Down = −step (step = 0.5 with
    /// AllowHalf, else 1); Home = 1 (lowest real rating), End = Max; Delete/Backspace = 0.</summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (IsReadOnly)
            return base.OnKeyDown(keyCode);

        double step = AllowHalf ? 0.5 : 1.0;

        switch (keyCode)
        {
            case VkRight:
            case VkUp:
                Value += step;
                return true;
            case VkLeft:
            case VkDown:
                Value -= step;
                return true;
            case VkHome:
                Value = 1;
                return true;
            case VkEnd:
                Value = _max;
                return true;
            case VkDelete:
            case VkBack:
                Value = 0;
                return true;
        }

        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Rating is the user's current choice, which is exactly what the accent means — the
        // semantic Warning amber never decorates stars (range-pickers.md, §1.3 leakage ban).
        // _hoverValue distinguishes an unconfirmed preview from the committed Value.
        var active =
            IsPressed ? Tokens.Primary.Pressed
            : _hoverValue.HasValue ? Tokens.Primary.Hover
            : Tokens.Primary.Base;
        var empty = Tokens.ForegroundSubtle;
        for (int i = 0; i < _max; i++)
        {
            // The hover "pop" grows the glyph about its own centre by drawing it larger and
            // re-centring — not via a ctx scale transform, which needs a world-space pivot and
            // drifts the icon once the control sits at a non-zero position.
            float cx = contentArea.X + i * Stride + IconSize / 2f;
            float cy = contentArea.Y + contentArea.Height / 2f;
            float sc = i < _scale.Length ? _scale[i] : 1f;
            float size = IconSize * sc;
            float x = cx - size / 2f;
            float y = cy - size / 2f;

            IconPainter.Stroke(ctx, Icon, x, y, size, empty, 1.35f);

            float frac = i < _fill.Length ? _fill[i] : 0f;
            if (frac >= 0.999f)
            {
                IconPainter.Fill(ctx, Icon, x, y, size, active);
            }
            else if (frac > 0.01f)
            {
                // Reveal the left `frac` of the filled glyph (a partial/half star). An axis-aligned
                // clip keeps the glyph undistorted; SaveState/RestoreState restores any outer clip.
                var st = ctx.SaveState();
                ctx.SetClip(
                    (int)System.MathF.Round(x),
                    (int)System.MathF.Round(y),
                    (int)System.MathF.Round(size * frac),
                    (int)System.MathF.Ceiling(size)
                );
                IconPainter.Fill(ctx, Icon, x, y, size, active);
                ctx.RestoreState(st);
            }
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int w = _max > 0 ? _max * IconSize + (_max - 1) * Gap : 0;
        return new Layout.Size(HasExplicitWidth ? AuthoredWidth : w, HasExplicitHeight ? AuthoredHeight : IconSize + 4);
    }

    // Map a pointer x to a rating value: the cell index plus a whole step, or a half step on the
    // glyph's left side when AllowHalf is set.
    private double ValueFromPointer(int x)
    {
        if (Stride <= 0 || _max <= 0)
            return 0;
        int idx = System.Math.Clamp(x / Stride, 0, _max - 1);
        if (AllowHalf && x - idx * Stride < IconSize / 2)
            return System.Math.Clamp(idx + 0.5, 0, _max);
        return System.Math.Clamp(idx + 1, 0, _max);
    }

    private int IndexFromPointer(int x) => Stride > 0 && _max > 0 ? System.Math.Clamp(x / Stride, 0, _max - 1) : -1;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (!Enabled)
        {
            // No Enabled-change hook to react to (Control.Enabled isn't virtual), so the cursor is
            // resynced opportunistically here, matching how IsReadOnly's setter drives it.
            Cursor = CursorType.Arrow;
            ClearHoverPreview();
            return;
        }
        Cursor = IsReadOnly ? CursorType.Arrow : CursorType.Hand;
        if (IsReadOnly)
            return;
        double newHover = ValueFromPointer(x);
        int newIndex = IndexFromPointer(x);
        if (newHover != _hoverValue || newIndex != _hoverIndex)
        {
            _hoverValue = newHover;
            _hoverIndex = newIndex;
            SyncTargets();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        ClearHoverPreview();
    }

    private void ClearHoverPreview()
    {
        if (_hoverValue is not null || _hoverIndex != -1)
        {
            _hoverValue = null;
            _hoverIndex = -1;
            SyncTargets();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (IsReadOnly || button != MouseButton.Left)
            return;
        Value = ValueFromPointer(x); // setter raises ValueChanged and syncs the animation targets
    }

    protected override void OnDisposing()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
        base.OnDisposing();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal float FillForTest(int i) => _fill[i];

    // Test-only: retarget the value without the live-scheduler snap so OnFrameTick eases the fill.
    internal void AnimateValueForTest(double v) => _value = System.Math.Clamp(v, 0, _max);
}
