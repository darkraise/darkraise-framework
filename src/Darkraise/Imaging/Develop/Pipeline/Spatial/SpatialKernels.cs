using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Develop;

/// <summary>The luminance row of the develop working space (D65-adapted ProPhoto).</summary>
internal static class WorkingLuma
{
    internal static readonly float R;
    internal static readonly float G;
    internal static readonly float B;

    static WorkingLuma()
    {
        Matrix3.ProPhotoToXyz.Apply(1, 0, 0, out _, out R, out _);
        Matrix3.ProPhotoToXyz.Apply(0, 1, 0, out _, out G, out _);
        Matrix3.ProPhotoToXyz.Apply(0, 0, 1, out _, out B, out _);
    }

    internal static float Of(float r, float g, float b) => R * r + G * g + B * b;
}

/// <summary>
/// The tile path's stencils (spec §3.2). Every read clamps to the plane, and every output pixel sums its
/// taps in a fixed order that does not depend on where the plane starts, which is what lets a tile
/// render equal a whole-image render bit for bit.
/// </summary>
internal static class SpatialKernels
{
    private static int Clamp(int v, int max) =>
        v < 0 ? 0
        : v > max ? max
        : v;

    /// <summary>The B3-spline <c>[1, 4, 6, 4, 1] / 16</c>, separable, with holes of <paramref name="hole"/>
    /// pixels (the à-trous transform's scale).</summary>
    internal static void B3Smooth(float[] src, float[] dst, float[] scratch, int w, int h, int hole) =>
        B3Smooth(src, dst, scratch, w, h, hole, SimdSupport.Detected);

    // The vector paths evaluate each output with the same operations in the same order as the scalar
    // one, and the JIT never fuses a multiply into an add, so the three agree bit for bit (the checks
    // compare them); `width` exists only so they can.
    internal static void B3Smooth(float[] src, float[] dst, float[] scratch, int w, int h, int hole, SimdWidth width)
    {
        int mx = w - 1,
            my = h - 1;
        int innerEnd = w - 2 * hole;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int x = 0;
            if (width != SimdWidth.Scalar)
            {
                int head = Math.Min(2 * hole, w);
                for (; x < head; x++)
                    scratch[row + x] = B3Tap(src, row, x, hole, mx);
            }
            if (width == SimdWidth.V256)
            {
                for (; x + Lanes <= innerEnd; x += Lanes)
                {
                    var s =
                        Vector256.Create(6f) * Load(src, row + x)
                        + Vector256.Create(4f) * (Load(src, row + x - hole) + Load(src, row + x + hole))
                        + (Load(src, row + x - 2 * hole) + Load(src, row + x + 2 * hole));
                    Store(s * Vector256.Create(1f / 16f), scratch, row + x);
                }
            }
            else if (width == SimdWidth.V128)
            {
                for (; x + Lanes128 <= innerEnd; x += Lanes128)
                {
                    var s =
                        Vector128.Create(6f) * Load128(src, row + x)
                        + Vector128.Create(4f) * (Load128(src, row + x - hole) + Load128(src, row + x + hole))
                        + (Load128(src, row + x - 2 * hole) + Load128(src, row + x + 2 * hole));
                    Store(s * Vector128.Create(1f / 16f), scratch, row + x);
                }
            }
            for (; x < w; x++)
                scratch[row + x] = B3Tap(src, row, x, hole, mx);
        }
        for (int y = 0; y < h; y++)
        {
            int up1 = Clamp(y - hole, my) * w,
                dn1 = Clamp(y + hole, my) * w,
                up2 = Clamp(y - 2 * hole, my) * w,
                dn2 = Clamp(y + 2 * hole, my) * w,
                row = y * w;
            int x = 0;
            if (width == SimdWidth.V256)
            {
                for (; x + Lanes <= w; x += Lanes)
                {
                    var s =
                        Vector256.Create(6f) * Load(scratch, row + x)
                        + Vector256.Create(4f) * (Load(scratch, up1 + x) + Load(scratch, dn1 + x))
                        + (Load(scratch, up2 + x) + Load(scratch, dn2 + x));
                    Store(s * Vector256.Create(1f / 16f), dst, row + x);
                }
            }
            else if (width == SimdWidth.V128)
            {
                for (; x + Lanes128 <= w; x += Lanes128)
                {
                    var s =
                        Vector128.Create(6f) * Load128(scratch, row + x)
                        + Vector128.Create(4f) * (Load128(scratch, up1 + x) + Load128(scratch, dn1 + x))
                        + (Load128(scratch, up2 + x) + Load128(scratch, dn2 + x));
                    Store(s * Vector128.Create(1f / 16f), dst, row + x);
                }
            }
            for (; x < w; x++)
            {
                float s =
                    6f * scratch[row + x] + 4f * (scratch[up1 + x] + scratch[dn1 + x]) + (scratch[up2 + x] + scratch[dn2 + x]);
                dst[row + x] = s * (1f / 16f);
            }
        }
    }

    private const int Lanes = 8;
    private const int Lanes128 = 4;

    private static Vector256<float> Load(float[] a, int index) => Vector256.Create(new ReadOnlySpan<float>(a, index, Lanes));

    private static void Store(Vector256<float> v, float[] a, int index) => v.CopyTo(new Span<float>(a, index, Lanes));

    private static Vector128<float> Load128(float[] a, int index) =>
        Vector128.Create(new ReadOnlySpan<float>(a, index, Lanes128));

    private static void Store(Vector128<float> v, float[] a, int index) => v.CopyTo(new Span<float>(a, index, Lanes128));

    private static float B3Tap(float[] src, int row, int x, int hole, int mx)
    {
        float s =
            6f * src[row + x]
            + 4f * (src[row + Clamp(x - hole, mx)] + src[row + Clamp(x + hole, mx)])
            + (src[row + Clamp(x - 2 * hole, mx)] + src[row + Clamp(x + 2 * hole, mx)]);
        return s * (1f / 16f);
    }

    internal static float[] GaussianWeights(float sigma)
    {
        int r = (int)MathF.Ceiling(3f * sigma);
        var weights = new float[2 * r + 1];
        float sum = 0f;
        for (int k = -r; k <= r; k++)
        {
            float v = MathF.Exp(-(k * k) / (2f * sigma * sigma));
            weights[k + r] = v;
            sum += v;
        }
        for (int i = 0; i < weights.Length; i++)
            weights[i] /= sum;
        return weights;
    }

    internal static void Gaussian(float[] src, float[] dst, float[] scratch, int w, int h, float[] weights) =>
        Gaussian(src, dst, scratch, w, h, weights, SimdSupport.Detected);

    internal static void Gaussian(float[] src, float[] dst, float[] scratch, int w, int h, float[] weights, SimdWidth width)
    {
        int r = weights.Length / 2,
            mx = w - 1,
            my = h - 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int x = 0;
            if (width != SimdWidth.Scalar)
            {
                int head = Math.Min(r, w);
                for (; x < head; x++)
                    scratch[row + x] = GaussianTap(src, row, x, weights, r, mx);
            }
            if (width == SimdWidth.V256)
            {
                for (; x + Lanes <= w - r; x += Lanes)
                {
                    var s = Vector256<float>.Zero;
                    for (int k = -r; k <= r; k++)
                        s += Vector256.Create(weights[k + r]) * Load(src, row + x + k);
                    Store(s, scratch, row + x);
                }
            }
            else if (width == SimdWidth.V128)
            {
                for (; x + Lanes128 <= w - r; x += Lanes128)
                {
                    var s = Vector128<float>.Zero;
                    for (int k = -r; k <= r; k++)
                        s += Vector128.Create(weights[k + r]) * Load128(src, row + x + k);
                    Store(s, scratch, row + x);
                }
            }
            for (; x < w; x++)
                scratch[row + x] = GaussianTap(src, row, x, weights, r, mx);
        }
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            int x = 0;
            if (width == SimdWidth.V256)
            {
                for (; x + Lanes <= w; x += Lanes)
                {
                    var s = Vector256<float>.Zero;
                    for (int k = -r; k <= r; k++)
                        s += Vector256.Create(weights[k + r]) * Load(scratch, Clamp(y + k, my) * w + x);
                    Store(s, dst, row + x);
                }
            }
            else if (width == SimdWidth.V128)
            {
                for (; x + Lanes128 <= w; x += Lanes128)
                {
                    var s = Vector128<float>.Zero;
                    for (int k = -r; k <= r; k++)
                        s += Vector128.Create(weights[k + r]) * Load128(scratch, Clamp(y + k, my) * w + x);
                    Store(s, dst, row + x);
                }
            }
            for (; x < w; x++)
            {
                float s = 0f;
                for (int k = -r; k <= r; k++)
                    s += weights[k + r] * scratch[Clamp(y + k, my) * w + x];
                dst[row + x] = s;
            }
        }
    }

    private static float GaussianTap(float[] src, int row, int x, float[] weights, int r, int mx)
    {
        float s = 0f;
        for (int k = -r; k <= r; k++)
            s += weights[k + r] * src[row + Clamp(x + k, mx)];
        return s;
    }

    internal static void Range3x3(float[] src, int w, int h, float[] lo, float[] hi) =>
        Range3x3(src, w, h, lo, hi, SimdSupport.Detected);

    // The chunks read the nine taps in the scalar order and compare with the scalar `<` and `>`, so ties
    // between -0 and +0 keep whichever the scalar loop saw first. Columns whose taps would clamp stay scalar.
    internal static void Range3x3(float[] src, int w, int h, float[] lo, float[] hi, SimdWidth width)
    {
        int mx = w - 1,
            my = h - 1;
        for (int y = 0; y < h; y++)
        {
            int x = 0;
            int up = Clamp(y - 1, my) * w,
                mid = y * w,
                down = Clamp(y + 1, my) * w;
            if (width == SimdWidth.V256 && w >= Lanes + 2)
            {
                Range3x3At(src, w, mx, my, 0, y, lo, hi);
                for (x = 1; x + Lanes + 1 <= w; x += Lanes)
                {
                    var min = Vector256.Create(float.MaxValue);
                    var max = Vector256.Create(float.MinValue);
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int row =
                            dy < 0 ? up
                            : dy == 0 ? mid
                            : down;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            var v = Load(src, row + x + dx);
                            min = Vector256.ConditionalSelect(Vector256.LessThan(v, min), v, min);
                            max = Vector256.ConditionalSelect(Vector256.GreaterThan(v, max), v, max);
                        }
                    }
                    Store(min, lo, mid + x);
                    Store(max, hi, mid + x);
                }
            }
            else if (width == SimdWidth.V128 && w >= Lanes128 + 2)
            {
                Range3x3At(src, w, mx, my, 0, y, lo, hi);
                for (x = 1; x + Lanes128 + 1 <= w; x += Lanes128)
                {
                    var min = Vector128.Create(float.MaxValue);
                    var max = Vector128.Create(float.MinValue);
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int row =
                            dy < 0 ? up
                            : dy == 0 ? mid
                            : down;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            var v = Load128(src, row + x + dx);
                            min = Vector128.ConditionalSelect(Vector128.LessThan(v, min), v, min);
                            max = Vector128.ConditionalSelect(Vector128.GreaterThan(v, max), v, max);
                        }
                    }
                    Store(min, lo, mid + x);
                    Store(max, hi, mid + x);
                }
            }
            for (; x < w; x++)
                Range3x3At(src, w, mx, my, x, y, lo, hi);
        }
    }

    private static void Range3x3At(float[] src, int w, int mx, int my, int x, int y, float[] lo, float[] hi)
    {
        float min = float.MaxValue,
            max = float.MinValue;
        for (int dy = -1; dy <= 1; dy++)
        {
            int row = Clamp(y + dy, my) * w;
            for (int dx = -1; dx <= 1; dx++)
            {
                float v = src[row + Clamp(x + dx, mx)];
                if (v < min)
                    min = v;
                if (v > max)
                    max = v;
            }
        }
        lo[y * w + x] = min;
        hi[y * w + x] = max;
    }

    /// <summary>
    /// Linear R, G, B in the three planes become sRGB-encoded luma Y in <paramref name="p0"/> and the
    /// opponent channels <c>Cb = B′ − Y</c> in <paramref name="p1"/> and <c>Cr = R′ − Y</c> in
    /// <paramref name="p2"/> (spec §3.4).
    /// </summary>
    internal static void ToLumaChroma(float[] p0, float[] p1, float[] p2, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float er = SrgbTransfer.Encode(p0[i]),
                eg = SrgbTransfer.Encode(p1[i]),
                eb = SrgbTransfer.Encode(p2[i]);
            float y = WorkingLuma.Of(er, eg, eb);
            p0[i] = y;
            p1[i] = eb - y;
            p2[i] = er - y;
        }
    }

    internal static void FromLumaChroma(float[] p0, float[] p1, float[] p2, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float y = p0[i];
            float eb = p1[i] + y,
                er = p2[i] + y;
            float eg = (y - WorkingLuma.R * er - WorkingLuma.B * eb) / WorkingLuma.G;
            p0[i] = SrgbTransfer.Decode(er);
            p1[i] = SrgbTransfer.Decode(eg);
            p2[i] = SrgbTransfer.Decode(eb);
        }
    }
}
