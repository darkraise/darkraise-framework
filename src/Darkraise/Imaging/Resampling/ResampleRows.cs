using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Resampling;

// The steps between a row's stored samples and the floats the passes filter. Every width gives the scalar bits.
internal static partial class ResampleRows
{
    private static SimdWidth Width => ResamplePasses.ForcedWidth ?? SimdSupport.Detected;

    // Samples as fractions of 255.
    internal static void FromBytes(ReadOnlySpan<byte> samples, Span<float> values)
    {
        int done = Width switch
        {
            SimdWidth.V256 => FromBytesV256(samples, values),
            SimdWidth.V128 => FromBytesV128(samples, values),
            _ => 0,
        };
        for (int i = done; i < values.Length; i++)
            values[i] = samples[i] / 255f;
    }

    // Samples as fractions of 65535.
    internal static void FromWords(ReadOnlySpan<ushort> samples, Span<float> values)
    {
        int done = Width switch
        {
            SimdWidth.V256 => FromWordsV256(samples, values),
            SimdWidth.V128 => FromWordsV128(samples, values),
            _ => 0,
        };
        for (int i = done; i < values.Length; i++)
            values[i] = samples[i] / 65535f;
    }

    // Every channel but alpha times alpha.
    internal static void Premultiply(Span<float> values, int channels, int alpha)
    {
        int done = 0;
        if (channels == 4 && alpha is 0 or 3)
        {
            done = Width switch
            {
                SimdWidth.V256 => PremultiplyV256(values, alpha),
                SimdWidth.V128 => PremultiplyV128(values, alpha),
                _ => 0,
            };
        }

        for (int offset = done; offset < values.Length; offset += channels)
        {
            Span<float> pixel = values.Slice(offset, channels);
            float a = pixel[alpha];
            for (int c = 0; c < pixel.Length; c++)
            {
                if (c != alpha)
                    pixel[c] *= a;
            }
        }
    }

    // Every channel but alpha divided by alpha, or 0 where alpha is 0.
    internal static void Unpremultiply(Span<float> values, int channels, int alpha)
    {
        int done = 0;
        if (channels == 4 && alpha is 0 or 3)
        {
            done = Width switch
            {
                SimdWidth.V256 => UnpremultiplyV256(values, alpha),
                SimdWidth.V128 => UnpremultiplyV128(values, alpha),
                _ => 0,
            };
        }

        for (int offset = done; offset < values.Length; offset += channels)
        {
            Span<float> pixel = values.Slice(offset, channels);
            float a = pixel[alpha];
            for (int c = 0; c < pixel.Length; c++)
            {
                if (c != alpha)
                    pixel[c] = a != 0f ? pixel[c] / a : 0f;
            }
        }
    }

    // The nearest 8-bit samples, halves to even; a NaN is 0.
    internal static void ToBytes(ReadOnlySpan<float> values, Span<byte> samples)
    {
        int done = Width switch
        {
            SimdWidth.V256 => ToBytesV256(values, samples),
            SimdWidth.V128 => ToBytesV128(values, samples),
            _ => 0,
        };
        for (int i = done; i < values.Length; i++)
            samples[i] = (byte)MathF.Round(Unit(values[i]) * 255f);
    }

    // The nearest 16-bit samples, halves to even; a NaN is 0.
    internal static void ToWords(ReadOnlySpan<float> values, Span<ushort> samples)
    {
        int done = Width switch
        {
            SimdWidth.V256 => ToWordsV256(values, samples),
            SimdWidth.V128 => ToWordsV128(values, samples),
            _ => 0,
        };
        for (int i = done; i < values.Length; i++)
            samples[i] = (ushort)MathF.Round(Unit(values[i]) * 65535f);
    }

    private static float Unit(float value) =>
        value >= 1f ? 1f
        : value > 0f ? value
        : 0f;
}
