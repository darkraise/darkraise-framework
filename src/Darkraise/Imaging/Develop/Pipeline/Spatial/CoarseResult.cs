using System.Collections.Concurrent;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>The level the coarse pass runs at (spec §3.3): the first whose long edge is 768 px or less.</summary>
internal static class CoarseLevel
{
    internal const int MaxLongEdge = 768;

    internal static int CeilShift(int value, int level) => (value + (1 << level) - 1) >> level;

    internal static int For(SizeI canvas)
    {
        int longEdge = Math.Max(canvas.Width, canvas.Height);
        int level = 0;
        while (CeilShift(longEdge, level) > MaxLongEdge)
            level++;
        return level;
    }
}

/// <summary>
/// Everything the coarse pass reads: what <see cref="CompiledDevelopPlan.Front"/> depends on, plus the
/// two coarse controls. The source, the document primaries and the camera are fixed per provider.
/// White balance compares by record equality, so temperature and tint count even in As Shot, which costs
/// only a rebuild.
/// </summary>
internal sealed record CoarseKey(
    WhiteBalanceSettings WhiteBalance,
    double ExposureEv,
    string? CameraProfileId,
    long? CameraProfileBytes,
    double Clarity,
    double Dehaze,
    PixelDepth Depth
)
{
    internal static CoarseKey For(DevelopParameters p, PixelDepth depth) =>
        new(
            p.WhiteBalance,
            p.Tone.ExposureEv,
            p.CameraProfileId,
            p.CameraProfileBytes,
            p.Presence.Clarity,
            p.Presence.Dehaze,
            depth
        );
}

/// <summary>
/// Fast-guided-filter coefficients <c>ā</c>, <c>b̄</c> at one pyramid level (He and Sun 2015). A finer level
/// reads them by bilinear interpolation between this level's pixel centres; a coarser level reads a
/// <see cref="Downsampled"/> copy, whose level is that coarser level.
/// </summary>
internal sealed class CoefficientMap(int level, int width, int height, float[] a, float[] b)
{
    internal int Level { get; } = level;
    internal int Width { get; } = width;
    internal int Height { get; } = height;
    internal float[] A { get; } = a;
    internal float[] B { get; } = b;

    internal CoefficientMap Downsampled(int level)
    {
        int f = 1 << (level - Level);
        int w = (Width + f - 1) / f,
            h = (Height + f - 1) / f;
        var a = new float[w * h];
        var b = new float[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double sa = 0,
                sb = 0;
            int count = 0;
            for (int j = y * f; j < Math.Min((y + 1) * f, Height); j++)
            for (int i = x * f; i < Math.Min((x + 1) * f, Width); i++)
            {
                sa += A[j * Width + i];
                sb += B[j * Width + i];
                count++;
            }
            a[y * w + x] = (float)(sa / count);
            b[y * w + x] = (float)(sb / count);
        }
        return new CoefficientMap(level, w, h, a, b);
    }

    /// <summary>The coefficients at level-<paramref name="level"/> pixel (<paramref name="x"/>,
    /// <paramref name="y"/>). At or above this map's level it reads the map's own pixel, so a caller at
    /// a coarser level passes the map <see cref="CoarseResult.MapsFor"/> returned.</summary>
    internal void Sample(int level, int x, int y, out float a, out float b)
    {
        if (level >= Level)
        {
            int i = Math.Clamp(y, 0, Height - 1) * Width + Math.Clamp(x, 0, Width - 1);
            a = A[i];
            b = B[i];
            return;
        }
        float scale = 1f / (1 << (Level - level));
        float fx = (x + 0.5f) * scale - 0.5f,
            fy = (y + 0.5f) * scale - 0.5f;
        int x0 = (int)MathF.Floor(fx),
            y0 = (int)MathF.Floor(fy);
        float tx = fx - x0,
            ty = fy - y0;
        int xa = Math.Clamp(x0, 0, Width - 1),
            xb = Math.Clamp(x0 + 1, 0, Width - 1),
            ya = Math.Clamp(y0, 0, Height - 1) * Width,
            yb = Math.Clamp(y0 + 1, 0, Height - 1) * Width;
        a = Lerp(Lerp(A[ya + xa], A[ya + xb], tx), Lerp(A[yb + xa], A[yb + xb], tx), ty);
        b = Lerp(Lerp(B[ya + xa], B[ya + xb], tx), Lerp(B[yb + xa], B[yb + xb], tx), ty);
    }

    /// <summary><see cref="Sample"/> for <paramref name="count"/> pixels along row <paramref name="y"/> from
    /// <paramref name="x"/>, into the first <paramref name="count"/> entries of the two arrays. The lane form
    /// runs the scalar operations in the scalar order, so the two agree bit for bit.</summary>
    internal void SampleRow(int level, int x, int y, int count, float[] a, float[] b, SimdWidth width)
    {
        int k = 0;
        if (width == SimdWidth.V256 && count >= ColorRows.Lanes)
        {
            var lane = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);
            var zero = Vector256<int>.Zero;
            var lastX = Vector256.Create(Width - 1);
            if (level >= Level)
            {
                var row = Vector256.Create(Math.Clamp(y, 0, Height - 1) * Width);
                for (; k + ColorRows.Lanes <= count; k += ColorRows.Lanes)
                {
                    var xs = Vector256.Create(x + k) + lane;
                    var at = row + Vector256.Min(Vector256.Max(xs, zero), lastX);
                    ColorRows.Store(ColorRows.Gather(A, at), a, k);
                    ColorRows.Store(ColorRows.Gather(B, at), b, k);
                }
            }
            else
            {
                float scale = 1f / (1 << (Level - level));
                float fy = (y + 0.5f) * scale - 0.5f;
                int y0 = (int)MathF.Floor(fy);
                var ty = Vector256.Create(fy - y0);
                var ya = Vector256.Create(Math.Clamp(y0, 0, Height - 1) * Width);
                var yb = Vector256.Create(Math.Clamp(y0 + 1, 0, Height - 1) * Width);
                var vScale = Vector256.Create(scale);
                var half = Vector256.Create(0.5f);
                for (; k + ColorRows.Lanes <= count; k += ColorRows.Lanes)
                {
                    var xs = Vector256.Create(x + k) + lane;
                    var fx = (Vector256.ConvertToSingle(xs) + half) * vScale - half;
                    var x0 = Vector256.ConvertToInt32(Vector256.Floor(fx));
                    var tx = fx - Vector256.ConvertToSingle(x0);
                    var xa = Vector256.Min(Vector256.Max(x0, zero), lastX);
                    var xb = Vector256.Min(Vector256.Max(x0 + Vector256<int>.One, zero), lastX);
                    ColorRows.Store(Bilinear(A, ya, yb, xa, xb, tx, ty), a, k);
                    ColorRows.Store(Bilinear(B, ya, yb, xa, xb, tx, ty), b, k);
                }
            }
        }
        else if (width == SimdWidth.V128 && count >= ColorRows.Lanes128)
        {
            var lane = Vector128.Create(0, 1, 2, 3);
            var zero = Vector128<int>.Zero;
            var lastX = Vector128.Create(Width - 1);
            if (level >= Level)
            {
                var row = Vector128.Create(Math.Clamp(y, 0, Height - 1) * Width);
                for (; k + ColorRows.Lanes128 <= count; k += ColorRows.Lanes128)
                {
                    var xs = Vector128.Create(x + k) + lane;
                    var at = row + Vector128.Min(Vector128.Max(xs, zero), lastX);
                    ColorRows.Store(ColorRows.Gather(A, at), a, k);
                    ColorRows.Store(ColorRows.Gather(B, at), b, k);
                }
            }
            else
            {
                float scale = 1f / (1 << (Level - level));
                float fy = (y + 0.5f) * scale - 0.5f;
                int y0 = (int)MathF.Floor(fy);
                var ty = Vector128.Create(fy - y0);
                var ya = Vector128.Create(Math.Clamp(y0, 0, Height - 1) * Width);
                var yb = Vector128.Create(Math.Clamp(y0 + 1, 0, Height - 1) * Width);
                var vScale = Vector128.Create(scale);
                var half = Vector128.Create(0.5f);
                for (; k + ColorRows.Lanes128 <= count; k += ColorRows.Lanes128)
                {
                    var xs = Vector128.Create(x + k) + lane;
                    var fx = (Vector128.ConvertToSingle(xs) + half) * vScale - half;
                    var x0 = Vector128.ConvertToInt32(Vector128.Floor(fx));
                    var tx = fx - Vector128.ConvertToSingle(x0);
                    var xa = Vector128.Min(Vector128.Max(x0, zero), lastX);
                    var xb = Vector128.Min(Vector128.Max(x0 + Vector128<int>.One, zero), lastX);
                    ColorRows.Store(Bilinear(A, ya, yb, xa, xb, tx, ty), a, k);
                    ColorRows.Store(Bilinear(B, ya, yb, xa, xb, tx, ty), b, k);
                }
            }
        }
        for (; k < count; k++)
            Sample(level, x + k, y, out a[k], out b[k]);
    }

    private static Vector256<float> Bilinear(
        float[] table,
        Vector256<int> ya,
        Vector256<int> yb,
        Vector256<int> xa,
        Vector256<int> xb,
        Vector256<float> tx,
        Vector256<float> ty
    ) =>
        Lerp(
            Lerp(ColorRows.Gather(table, ya + xa), ColorRows.Gather(table, ya + xb), tx),
            Lerp(ColorRows.Gather(table, yb + xa), ColorRows.Gather(table, yb + xb), tx),
            ty
        );

    private static Vector128<float> Bilinear(
        float[] table,
        Vector128<int> ya,
        Vector128<int> yb,
        Vector128<int> xa,
        Vector128<int> xb,
        Vector128<float> tx,
        Vector128<float> ty
    ) =>
        Lerp(
            Lerp(ColorRows.Gather(table, ya + xa), ColorRows.Gather(table, ya + xb), tx),
            Lerp(ColorRows.Gather(table, yb + xa), ColorRows.Gather(table, yb + xb), tx),
            ty
        );

    private static Vector256<float> Lerp(Vector256<float> p, Vector256<float> q, Vector256<float> t) => p + (q - p) * t;

    private static Vector128<float> Lerp(Vector128<float> p, Vector128<float> q, Vector128<float> t) => p + (q - p) * t;

    private static float Lerp(float p, float q, float t) => p + (q - p) * t;
}

/// <summary>
/// One coarse pass's output (spec §3.3): the haze colour and the dehaze and clarity coefficient maps
/// at <see cref="Level"/>, each null when its control is zero. Coarser copies are built on first use,
/// once, however many tile renders ask at the same time.
/// </summary>
internal sealed class CoarseResult(int level, (float R, float G, float B) haze, CoefficientMap? dehaze, CoefficientMap? clarity)
{
    private readonly ConcurrentDictionary<int, Lazy<(CoefficientMap? Dehaze, CoefficientMap? Clarity)>> _coarser = new();

    internal int Level { get; } = level;
    internal (float R, float G, float B) Haze { get; } = haze;
    internal CoefficientMap? Dehaze { get; } = dehaze;
    internal CoefficientMap? Clarity { get; } = clarity;

    internal (CoefficientMap? Dehaze, CoefficientMap? Clarity) MapsFor(int level)
    {
        if (level <= Level)
            return (Dehaze, Clarity);
        return _coarser
            .GetOrAdd(
                level,
                l => new Lazy<(CoefficientMap?, CoefficientMap?)>(
                    () => (Dehaze?.Downsampled(l), Clarity?.Downsampled(l)),
                    LazyThreadSafetyMode.ExecutionAndPublication
                )
            )
            .Value;
    }
}
