namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Interpolates BoxStyle properties over a duration with cubic-bezier easing.
/// Driven by FrameScheduler.Tick() calls.
/// </summary>
internal sealed class TransitionEngine
{
    // Initialize struct fields to BoxStyle.Default — same reasoning as
    // Control._currentBoxStyle. default(BoxStyle) is zero-init memory
    // (Opacity = 0, ClipChildren = false), which silently breaks any
    // future caller that reads these before Start() runs. IsAnimating
    // currently gates the Current read so this is defensive — but cheap
    // and prevents the same gotcha from recurring.
    private BoxStyle _from = BoxStyle.Default;
    private BoxStyle _to = BoxStyle.Default;
    private float _elapsed;
    private float _duration;

    public BoxStyle Current { get; private set; } = BoxStyle.Default;
    public bool IsAnimating => _elapsed < _duration;

    public void Start(BoxStyle from, BoxStyle to, float durationMs = 150f)
    {
        _from = from;
        _to = to;
        _elapsed = 0f;
        _duration = durationMs;
        Current = from;
    }

    /// <summary>Advance animation by deltaMs. Returns interpolated BoxStyle.</summary>
    public BoxStyle Tick(float deltaMs)
    {
        _elapsed = MathF.Min(_elapsed + deltaMs, _duration);
        float t = _duration > 0 ? _elapsed / _duration : 1f;
        float eased = CubicEaseOut(t);

        Current = Interpolate(_from, _to, eased);
        return Current;
    }

    /// <summary>
    /// CSS cubic-bezier(0.4, 0, 0.2, 1) approximation.
    /// Simplified to cubic ease-out: 1 - (1 - t)^3, which closely matches
    /// the standard Tailwind/Material ease-out curve.
    /// </summary>
    private static float CubicEaseOut(float t)
    {
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    private static BoxStyle Interpolate(BoxStyle from, BoxStyle to, float t)
    {
        return new BoxStyle
        {
            Background = LerpNullableColor(from.Background, to.Background, t),
            BorderColor = LerpNullableColor(from.BorderColor, to.BorderColor, t),
            BorderWidth = to.BorderWidth,
            BorderThickness = to.BorderThickness,
            Radius = to.Radius,
            Shadows = to.Shadows,
            FocusRing = to.FocusRing,
            ClipChildren = to.ClipChildren,
            Opacity = from.Opacity + (to.Opacity - from.Opacity) * t,
        };
    }

    private static Color? LerpNullableColor(Color? from, Color? to, float t)
    {
        if (from is null && to is null)
            return null;
        var f = from ?? Color.Transparent;
        var tt = to ?? Color.Transparent;
        // A fully transparent endpoint adopts the other side's RGB so the fade is
        // a pure alpha ramp — interpolating from transparent BLACK would blend a
        // dark tint over the surface midway (visible as a dark hover flick).
        if (f.A == 0)
            f = new Color(tt.R, tt.G, tt.B, 0);
        else if (tt.A == 0)
            tt = new Color(f.R, f.G, f.B, 0);
        return Color.Lerp(f, tt, t);
    }
}
