using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Color;

public enum PixelLayout : byte
{
    Bgra8Straight,
    Bgra16Straight,
}

public readonly record struct ColorTransformKey(
    ColorProfileId From,
    ColorProfileId To,
    PixelLayout Layout
);

public sealed class ColorTransform
{
    private readonly Matrix3 _srcToDst; // source-linear -> dest-linear
    private readonly PixelLayout _layout;
    private readonly ToneCurveSet _from;
    private readonly ToneCurveSet _to;

    internal ColorTransform(
        Matrix3 srcToDst,
        bool isIdentity,
        PixelLayout layout,
        ToneCurveSet from,
        ToneCurveSet to
    )
    {
        _srcToDst = srcToDst;
        IsIdentity = isIdentity;
        _layout = layout;
        _from = from;
        _to = to;
    }

    public bool IsIdentity { get; }

    // Transforms `pixelCount` BGRA pixels at `_layout`; alpha passthrough. Each channel is decoded
    // through the SOURCE profile's transfer curve and re-encoded through the DESTINATION's — the two
    // are not the same curve, and using one for both cancels out in a round trip while being wrong in
    // each single direction. Identity is a straight copy the caller (Stage 5 export) can skip entirely.
    // Rendering intents are not implemented; every conversion takes this one path.
    public void Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)
    {
        if (_layout == PixelLayout.Bgra8Straight)
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                float b = _from.Blue.ToLinear(source[o] / 255f),
                    g = _from.Green.ToLinear(source[o + 1] / 255f),
                    r = _from.Red.ToLinear(source[o + 2] / 255f);
                _srcToDst.Apply(r, g, b, out float or, out float og, out float ob);
                destination[o] = Depth8.FromUnit(_to.Blue.FromLinear(Clamp01(ob)));
                destination[o + 1] = Depth8.FromUnit(_to.Green.FromLinear(Clamp01(og)));
                destination[o + 2] = Depth8.FromUnit(_to.Red.FromLinear(Clamp01(or)));
                destination[o + 3] = source[o + 3];
            }
        else
        {
            var s = MemoryMarshal.Cast<byte, ushort>(source);
            var d = MemoryMarshal.Cast<byte, ushort>(destination);
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                float b = _from.Blue.ToLinear(s[o] / 65535f),
                    g = _from.Green.ToLinear(s[o + 1] / 65535f),
                    r = _from.Red.ToLinear(s[o + 2] / 65535f);
                _srcToDst.Apply(r, g, b, out float or, out float og, out float ob);
                d[o] = Depth16.FromUnit(_to.Blue.FromLinear(Clamp01(ob)));
                d[o + 1] = Depth16.FromUnit(_to.Green.FromLinear(Clamp01(og)));
                d[o + 2] = Depth16.FromUnit(_to.Red.FromLinear(Clamp01(or)));
                d[o + 3] = s[o + 3];
            }
        }
    }

    private static float Clamp01(float v) =>
        v < 0f ? 0f
        : v > 1f ? 1f
        : v;
}
