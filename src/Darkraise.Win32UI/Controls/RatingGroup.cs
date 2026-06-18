namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Icon-rating selector — mirrors the web template's <c>&lt;RatingGroup&gt;</c>. Renders
/// <see cref="Max"/> glyphs of <see cref="Icon"/> (default <see cref="IconKind.Star"/>) in a row:
/// active glyphs are filled with the accent, empty ones are a muted outline. Clicking the
/// <i>n</i>-th glyph sets <see cref="Value"/> to <i>n</i>; hovering previews it. Active glyphs
/// fade in and the hovered glyph pops, animated through the window frame scheduler.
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
    }

    private int _max = 5;
    private int _value;
    private int _hoverValue = -1;
    private float[] _fill = new float[5];
    private float[] _scale = new float[5];
    private bool _initialized;
    private FrameScheduler? _scheduler;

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
            _initialized = false;
            RequestHostLayout();
        }
    }

    public int Value
    {
        get => _value;
        set
        {
            var v = System.Math.Clamp(value, 0, _max);
            if (_value == v)
                return;
            _value = v;
            SyncTargets();
        }
    }

    public bool IsReadOnly { get; set; }

    /// <summary>The glyph drawn for each rating item (default <see cref="IconKind.Star"/>).</summary>
    public IconKind Icon { get; set; } = IconKind.Star;

    public int IconSize { get; set; } = 20;
    public int Gap { get; set; } = 4;

    public event System.Action<int>? ValueChanged;

    private int Stride => IconSize + Gap;
    private int ActiveUpTo => _hoverValue > 0 ? _hoverValue : _value;

    private float FillTarget(int i) => i < ActiveUpTo ? 1f : 0f;

    private float ScaleTarget(int i) => i == _hoverValue - 1 ? HoverScale : 1f;

    private void SyncTargets()
    {
        if (_initialized && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
        {
            _scheduler = fs;
            _scheduler.RegisterContinuous(this);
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
            _fill[i] = FillTarget(i);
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
            busy |= Approach(ref _fill[i], FillTarget(i), fStep);
            busy |= Approach(ref _scale[i], ScaleTarget(i), sStep);
        }
        if (!busy)
        {
            _scheduler?.UnregisterContinuous(this);
            _scheduler = null;
        }
    }

    private static bool Approach(ref float v, float target, float step)
    {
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

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var active = Tokens.Warning.Base;
        var empty = Tokens.ForegroundMuted;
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

            IconPainter.Stroke(ctx, Icon, x, y, size, empty, 1.8f);
            float fill = i < _fill.Length ? _fill[i] : 0f;
            if (fill > 0.01f)
                IconPainter.Fill(ctx, Icon, x, y, size, active.WithAlpha((byte)(fill * 255f)));
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int w = _max > 0 ? _max * IconSize + (_max - 1) * Gap : 0;
        return new Layout.Size(HasExplicitWidth ? Width : w, HasExplicitHeight ? Height : IconSize + 4);
    }

    private int ItemAt(int x) => Stride > 0 ? System.Math.Clamp(x / Stride + 1, 0, _max) : 0;

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (IsReadOnly)
            return;
        int newHover = ItemAt(x);
        if (newHover != _hoverValue)
        {
            _hoverValue = newHover;
            SyncTargets();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_hoverValue != -1)
        {
            _hoverValue = -1;
            SyncTargets();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (IsReadOnly || button != MouseButton.Left)
            return;
        int newValue = ItemAt(x);
        if (newValue != _value)
        {
            _value = newValue;
            ValueChanged?.Invoke(newValue);
            SyncTargets();
        }
    }

    protected override void OnDisposing()
    {
        _scheduler?.UnregisterContinuous(this);
        _scheduler = null;
        base.OnDisposing();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal float FillForTest(int i) => _fill[i];

    // Test-only: retarget the value without the live-scheduler snap so OnFrameTick eases the fill.
    internal void AnimateValueForTest(int v) => _value = System.Math.Clamp(v, 0, _max);
}
