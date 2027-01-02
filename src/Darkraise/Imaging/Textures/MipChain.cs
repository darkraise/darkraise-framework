using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Textures;

/// <summary>Builds the mip chain of a texture: the image, then each level half the size of the one before, down to 1x1.</summary>
public static class MipChain
{
    private const int C = TexturePixels.Channels;

    /// <summary>The number of levels of a full chain: 1 + floor(log2(max(width, height))).</summary>
    /// <param name="width">The width of level 0.</param>
    /// <param name="height">The height of level 0.</param>
    /// <returns>The level count, level 0 included.</returns>
    public static int LevelCount(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return 1 + (31 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Max(width, height)));
    }

    /// <summary>
    /// Builds the mip chain of <paramref name="source"/>. Level 0 is a copy of the source; each further level is
    /// max(1, size / 2) of the one before and is filtered from it. Every level has the source's format (a CMYK source
    /// gives <see cref="PixelFormat.Rgba8"/>) and belongs to the caller, who disposes each one.
    /// </summary>
    /// <param name="source">The full-size image, in any interleaved gray or RGB format.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The levels, largest first.</returns>
    /// <exception cref="NotSupportedException">The source's format is planar or otherwise unreadable.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="MipOptions.MaxLevels"/> is below 1, or <see cref="MipOptions.AlphaCutoff"/> is outside 0 to 1.</exception>
    public static IReadOnlyList<PixelBuffer> Generate(
        PixelBuffer source,
        MipOptions? options = null,
        CancellationToken cancellationToken = default
    ) => GenerateLevels(source, options, premultiplied: false, cancellationToken);

    // Premultiplied says that the source's colour is multiplied by its alpha, whatever its format says: a level whose
    // alpha is scaled to keep its coverage then has its colour scaled with it.
    internal static IReadOnlyList<PixelBuffer> GenerateLevels(
        PixelBuffer source,
        MipOptions? options,
        bool premultiplied,
        CancellationToken cancellationToken
    )
    {
        TexturePixels.CheckReadable(source, nameof(source));
        options ??= new MipOptions();
        if (options.MaxLevels is { } most)
            ArgumentOutOfRangeException.ThrowIfLessThan(most, 1, nameof(options));
        if (!(options.AlphaCutoff >= 0f && options.AlphaCutoff <= 1f))
            throw new ArgumentOutOfRangeException(nameof(options), options.AlphaCutoff, "The alpha cutoff is between 0 and 1.");

        int width = source.Width;
        int height = source.Height;
        int count = Math.Min(LevelCount(width, height), options.MaxLevels ?? int.MaxValue);
        PixelFormat format = TexturePixels.OutputFormat(source.Format);
        bool linear = options.SrgbCorrect && !options.NormalMap;
        var levels = new List<PixelBuffer>(count);
        try
        {
            float[] current = TexturePixels.ReadAll(source, cancellationToken);
            levels.Add(TexturePixels.WriteAll((float[])current.Clone(), width, height, format, source, cancellationToken));
            if (count == 1)
                return levels;

            Decode(current, linear, options.NormalMap);
            float steps = format.SampleType switch
            {
                SampleType.UInt8 => byte.MaxValue,
                SampleType.UInt16 => ushort.MaxValue,
                _ => 0f,
            };
            float coverage = options.PreserveAlphaCoverage ? Coverage(current, options.AlphaCutoff, 1f, steps) : 0f;
            for (int level = 1; level < count; level++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int nextWidth = Math.Max(1, width / 2);
                int nextHeight = Math.Max(1, height / 2);
                current = Downsample(current, width, height, nextWidth, nextHeight, options, cancellationToken);
                width = nextWidth;
                height = nextHeight;
                if (options.NormalMap)
                    Normalize(current);

                float[] stored = (float[])current.Clone();
                if (options.PreserveAlphaCoverage)
                    ScaleAlpha(stored, AlphaScale(stored, options.AlphaCutoff, coverage, steps));
                Encode(stored, linear, options.NormalMap);
                if (premultiplied && options.PreserveAlphaCoverage)
                    ScaleColour(stored, current);
                levels.Add(TexturePixels.WriteAll(stored, width, height, format, source, cancellationToken));
            }
            return levels;
        }
        catch
        {
            foreach (PixelBuffer level in levels)
                level.Dispose();
            throw;
        }
    }

    private static void Decode(float[] pixels, bool linear, bool normal)
    {
        if (!linear && !normal)
            return;
        for (int i = 0; i < pixels.Length; i += C)
        {
            for (int c = 0; c < 3; c++)
                pixels[i + c] = normal ? (pixels[i + c] * 2f) - 1f : SrgbTransfer.Decode(pixels[i + c]);
        }
    }

    private static void Encode(float[] pixels, bool linear, bool normal)
    {
        if (!linear && !normal)
            return;
        for (int i = 0; i < pixels.Length; i += C)
        {
            for (int c = 0; c < 3; c++)
                pixels[i + c] = normal ? (pixels[i + c] * 0.5f) + 0.5f : SrgbTransfer.Encode(pixels[i + c]);
        }
    }

    private static void Normalize(float[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += C)
            NormalMaps.NormalizeVector(ref pixels[i], ref pixels[i + 1], ref pixels[i + 2]);
    }

    // The share of the pixels whose alpha, once scaled and stored in `steps` steps (0 for a float format), passes.
    private static float Coverage(float[] pixels, float cutoff, float scale, float steps)
    {
        int passing = 0;
        for (int i = 3; i < pixels.Length; i += C)
        {
            float alpha = TexturePixels.Saturate(pixels[i] * scale);
            if (steps > 0f)
                alpha = MathF.Floor((alpha * steps) + 0.5f) / steps;
            if (alpha > cutoff)
                passing++;
        }
        return passing / (float)(pixels.Length / C);
    }

    // The scale nearest to 1 at which the level's coverage is the smallest it can have from the wanted one up, or the
    // largest it can have when it cannot reach that. A coverage rises in steps, so many scales give the same one.
    private static float AlphaScale(float[] pixels, float cutoff, float wanted, float steps)
    {
        const float Most = 8f;
        float unscaled = Coverage(pixels, cutoff, 1f, steps);
        if (unscaled == wanted)
            return 1f;
        if (unscaled < wanted)
        {
            float reached = MathF.Min(wanted, Coverage(pixels, cutoff, Most, steps));
            return unscaled >= reached ? 1f : Bisect(1f, Most, scale => Coverage(pixels, cutoff, scale, steps) >= reached).Above;
        }
        float lowest = Bisect(0f, 1f, scale => Coverage(pixels, cutoff, scale, steps) >= wanted).Above;
        float kept = Coverage(pixels, cutoff, lowest, steps);
        return unscaled == kept ? 1f : Bisect(lowest, 1f, scale => Coverage(pixels, cutoff, scale, steps) > kept).Below;
    }

    // The two sides of the point between low and high from which on the test passes; it passes at high.
    private static (float Below, float Above) Bisect(float low, float high, Func<float, bool> passes)
    {
        for (int step = 0; step < 20; step++)
        {
            float middle = (low + high) * 0.5f;
            if (passes(middle))
                high = middle;
            else
                low = middle;
        }
        return (low, high);
    }

    // Scales each pixel's colour by what its alpha was scaled by.
    private static void ScaleColour(float[] scaled, float[] unscaled)
    {
        for (int i = 0; i < scaled.Length; i += C)
        {
            float scale = unscaled[i + 3] > 0f ? scaled[i + 3] / unscaled[i + 3] : 0f;
            for (int c = 0; c < 3; c++)
                scaled[i + c] *= scale;
        }
    }

    private static void ScaleAlpha(float[] pixels, float scale)
    {
        for (int i = 3; i < pixels.Length; i += C)
            pixels[i] = MathF.Min(1f, pixels[i] * scale);
    }

    private readonly record struct Taps(int[] Starts, int Count, float[] Weights);

    private static float[] Downsample(
        float[] source,
        int width,
        int height,
        int nextWidth,
        int nextHeight,
        MipOptions options,
        CancellationToken cancellationToken
    )
    {
        Taps across = BuildTaps(width, nextWidth, options.Filter);
        Taps down = BuildTaps(height, nextHeight, options.Filter);
        bool wrap = options.Wrap;

        float[] narrow = new float[nextWidth * height * C];
        TexturePixels.Rows(
            width,
            height,
            y =>
            {
                ReadOnlySpan<float> row = source.AsSpan(y * width * C, width * C);
                Span<float> target = narrow.AsSpan(y * nextWidth * C, nextWidth * C);
                for (int x = 0; x < nextWidth; x++)
                {
                    float r = 0f,
                        g = 0f,
                        b = 0f,
                        a = 0f;
                    for (int t = 0; t < across.Count; t++)
                    {
                        float weight = across.Weights[(x * across.Count) + t];
                        int p = Index(across.Starts[x] + t, width, wrap) * C;
                        r += row[p] * weight;
                        g += row[p + 1] * weight;
                        b += row[p + 2] * weight;
                        a += row[p + 3] * weight;
                    }
                    target[x * C] = r;
                    target[(x * C) + 1] = g;
                    target[(x * C) + 2] = b;
                    target[(x * C) + 3] = a;
                }
            },
            cancellationToken
        );

        float[] result = new float[nextWidth * nextHeight * C];
        int rowLength = nextWidth * C;
        TexturePixels.Rows(
            nextWidth,
            nextHeight,
            y =>
            {
                Span<float> target = result.AsSpan(y * rowLength, rowLength);
                for (int t = 0; t < down.Count; t++)
                {
                    float weight = down.Weights[(y * down.Count) + t];
                    if (weight == 0f)
                        continue;
                    ReadOnlySpan<float> row = narrow.AsSpan(Index(down.Starts[y] + t, height, wrap) * rowLength, rowLength);
                    for (int i = 0; i < rowLength; i++)
                        target[i] += row[i] * weight;
                }
            },
            cancellationToken
        );
        return result;
    }

    private static int Index(int value, int size, bool wrap) =>
        wrap ? TexturePixels.Wrap(value, size) : Math.Clamp(value, 0, size - 1);

    // For each output pixel, the first source pixel it reads and the normalised weight of each of Count taps.
    private static Taps BuildTaps(int size, int nextSize, MipFilter filter)
    {
        double scale = size / (double)nextSize;
        double radius = filter switch
        {
            MipFilter.Box => 0.5,
            MipFilter.Triangle => 1.0,
            _ => 3.0,
        };
        int count = (int)Math.Ceiling(2 * radius * scale) + 1;
        int[] starts = new int[nextSize];
        float[] weights = new float[nextSize * count];
        Span<double> raw = count <= 64 ? stackalloc double[count] : new double[count];
        for (int i = 0; i < nextSize; i++)
        {
            double centre = (i + 0.5) * scale;
            int start = (int)Math.Floor(centre - (radius * scale));
            starts[i] = start;
            double sum = 0;
            for (int t = 0; t < count; t++)
            {
                double weight;
                if (filter == MipFilter.Box)
                {
                    // The length of source pixel [start + t, start + t + 1] the output pixel covers.
                    double left = Math.Max(start + t, centre - (0.5 * scale));
                    double right = Math.Min(start + t + 1, centre + (0.5 * scale));
                    weight = Math.Max(0, right - left);
                }
                else
                {
                    double x = (start + t + 0.5 - centre) / scale;
                    weight = filter == MipFilter.Triangle ? Math.Max(0, 1 - Math.Abs(x)) : Kaiser(x, radius);
                }
                raw[t] = weight;
                sum += weight;
            }
            for (int t = 0; t < count; t++)
                weights[(i * count) + t] = (float)(raw[t] / sum);
        }
        return new Taps(starts, count, weights);
    }

    private static double Kaiser(double x, double radius)
    {
        const double Alpha = 4.0;
        double t = x / radius;
        if (Math.Abs(t) >= 1)
            return 0;
        double sinc = Math.Abs(x) < 1e-9 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
        return sinc * Bessel0(Alpha * Math.Sqrt(1 - (t * t))) / Bessel0(Alpha);
    }

    // The modified Bessel function of the first kind, order 0, by its power series.
    private static double Bessel0(double x)
    {
        double sum = 1;
        double term = 1;
        double half = x * 0.5;
        for (int k = 1; k < 32; k++)
        {
            term *= (half / k) * (half / k);
            sum += term;
            if (term < 1e-12 * sum)
                break;
        }
        return sum;
    }
}
