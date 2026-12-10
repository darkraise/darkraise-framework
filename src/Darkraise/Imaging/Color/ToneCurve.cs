namespace Darkraise.Imaging.Color;

/// <summary>
/// A colour space's transfer characteristic: the mapping between an encoded channel value in [0,1]
/// and its linear-light counterpart (doc 03 §Profiles). Every conversion decodes through the SOURCE
/// profile's curve and re-encodes through the DESTINATION's; using one curve for both is a wrong
/// answer that a round trip cannot see, because the two errors cancel.
/// </summary>
internal abstract class ToneCurve
{
    public abstract float ToLinear(float encoded);

    public abstract float FromLinear(float linear);
}

/// <summary>
/// sRGB's piecewise curve, shared by sRGB and Display P3 — P3 differs from sRGB in its primaries, not
/// in its transfer function. It is deliberately not approximated by gamma 2.2: the two diverge most
/// near black, where sRGB is linear and a pure gamma is not.
/// </summary>
internal sealed class SrgbToneCurve : ToneCurve
{
    public static readonly SrgbToneCurve Instance = new();

    private SrgbToneCurve() { }

    public override float ToLinear(float encoded) => Srgb.Decode(encoded);

    public override float FromLinear(float linear) => Srgb.Encode(linear);
}

/// <summary>A pure power curve, which is what Adobe RGB (1998) and most synthetic profiles carry.</summary>
internal sealed class GammaToneCurve : ToneCurve
{
    private readonly float _gamma;
    private readonly float _inverse;

    public GammaToneCurve(float gamma)
    {
        _gamma = gamma;
        _inverse = 1f / gamma;
    }

    public float Gamma => _gamma;

    // MathF.Pow(0, x) is 0 and MathF.Pow of a negative base is NaN, so the guard is about the
    // negatives an out-of-gamut matrix produces, not about zero.
    public override float ToLinear(float encoded) => encoded <= 0f ? 0f : MathF.Pow(encoded, _gamma);

    public override float FromLinear(float linear) => linear <= 0f ? 0f : MathF.Pow(linear, _inverse);
}

/// <summary>
/// A curve read out of an ICC profile and sampled into managed memory, so evaluating it per pixel is a
/// table lookup with nothing native to keep alive.
/// </summary>
internal sealed class TabulatedToneCurve : ToneCurve
{
    // 8192 intervals put the sample spacing an order of magnitude below a 16-bit code step, so the
    // linear interpolation between samples costs less than the rounding that follows it.
    public const int Samples = 8192;

    private readonly float[] _toLinear; // index i holds the linear value of encoded i/Samples

    public TabulatedToneCurve(float[] toLinear)
    {
        _toLinear = toLinear;
    }

    public override float ToLinear(float encoded)
    {
        if (encoded <= 0f)
            return _toLinear[0];
        if (encoded >= 1f)
            return _toLinear[Samples];

        float scaled = encoded * Samples;
        int i = (int)scaled;
        float t = scaled - i;
        return _toLinear[i] + ((_toLinear[i + 1] - _toLinear[i]) * t);
    }

    // The inverse of a monotonic non-decreasing table: find the interval containing `linear` and
    // interpolate the encoded value back out. ICC requires TRCs to be non-decreasing, which is what
    // makes the binary search well defined.
    public override float FromLinear(float linear)
    {
        if (linear <= _toLinear[0])
            return 0f;
        if (linear >= _toLinear[Samples])
            return 1f;

        int low = 0;
        int high = Samples;
        while (high - low > 1)
        {
            int mid = (low + high) / 2;
            if (_toLinear[mid] <= linear)
                low = mid;
            else
                high = mid;
        }

        float span = _toLinear[high] - _toLinear[low];
        // A flat run has no unique inverse; its low edge is as good an answer as any other point in it
        // and is the one that keeps the result monotonic.
        float t = span <= 0f ? 0f : (linear - _toLinear[low]) / span;
        return (low + t) / Samples;
    }
}

/// <summary>
/// The three per-channel curves of an RGB profile. They are almost always identical, but ICC allows
/// them to differ and some camera and scanner profiles use that, so they are carried separately
/// rather than collapsed onto the red channel's.
/// </summary>
internal sealed class ToneCurveSet
{
    public static readonly ToneCurveSet Srgb = Uniform(SrgbToneCurve.Instance);

    public ToneCurveSet(ToneCurve red, ToneCurve green, ToneCurve blue)
    {
        Red = red;
        Green = green;
        Blue = blue;
    }

    public ToneCurve Red { get; }
    public ToneCurve Green { get; }
    public ToneCurve Blue { get; }

    public static ToneCurveSet Uniform(ToneCurve curve) => new(curve, curve, curve);
}
