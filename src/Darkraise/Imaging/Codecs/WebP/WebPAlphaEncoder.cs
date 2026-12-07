// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/alpha_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// WEBP_FILTER_TYPE's filters, as an ALPH header's bits 2-3 carry them.
internal enum WebPAlphaFilter
{
    None = 0,
    Horizontal = 1,
    Vertical = 2,
    Gradient = 3,
}

// The ALPH payload libwebp's lossy WebPEncode writes, at WebPConfigInit's alpha settings: alpha_compression 1 (the
// plane as the green channel of a header-less VP8L stream), alpha_filtering 1 (the fast filter choice) and
// alpha_quality 100, so QuantizeLevels never runs and no pre-processing bit is set. Also utils/filters_utils.c's
// WebPEstimateBestFilter and the forward filters of dsp/filters.c.
internal static class WebPAlphaEncoder
{
    private const int NoCompression = 0;
    private const int LosslessCompression = 1;
    private const uint FilterTryNone = 1u << (int)WebPAlphaFilter.None;
    private const int MinColorsForFilterNone = 16;
    private const int MaxColorsForFilterNone = 192;

    // CompressAlphaJob and EncodeAlpha: header byte, then the compressed (or, when that is larger, the raw) plane.
    internal static byte[] Encode(
        ReadOnlySpan<byte> alpha,
        int width,
        int height,
        WebPEncoderOptions options,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        if (width <= 0 || height <= 0 || alpha.Length != width * height)
            throw new ArgumentException(
                $"{width}x{height} needs {width * height} alpha values, not {alpha.Length}.",
                nameof(alpha)
            );
        int effort = options.Effort;

        // ApplyFiltersAndEncode
        uint tryMap = GetFilterMap(alpha, width, height, effort);
        if (tryMap == FilterTryNone)
            return EncodeAlphaInternal(alpha, width, height, WebPAlphaFilter.None, effort, [], ct);
        byte[]? best = null;
        var filtered = new byte[alpha.Length];
        for (int filter = (int)WebPAlphaFilter.None; tryMap != 0; ++filter, tryMap >>= 1)
        {
            if ((tryMap & 1) != 0)
            {
                byte[] trial = EncodeAlphaInternal(alpha, width, height, (WebPAlphaFilter)filter, effort, filtered, ct);
                if (best is null || trial.Length < best.Length)
                    best = trial;
            }
        }
        return best!;
    }

    // GetFilterMap for WEBP_FILTER_FAST: the estimated filter (none for 16 colours or fewer), plus none from effort 4
    // on or above 192 colours.
    private static uint GetFilterMap(ReadOnlySpan<byte> alpha, int width, int height, int effort)
    {
        bool tryFilterNone = effort > 3;
        int numColors = GetNumColors(alpha);
        WebPAlphaFilter filter =
            numColors <= MinColorsForFilterNone ? WebPAlphaFilter.None : EstimateBestFilter(alpha, width, height);
        uint bitMap = 1u << (int)filter;
        if (tryFilterNone || numColors > MaxColorsForFilterNone)
            bitMap |= FilterTryNone;
        return bitMap;
    }

    private static int GetNumColors(ReadOnlySpan<byte> alpha)
    {
        Span<bool> color = stackalloc bool[256];
        foreach (byte a in alpha)
            color[a] = true;
        int colors = 0;
        foreach (bool seen in color)
        {
            if (seen)
                ++colors;
        }
        return colors;
    }

    // EncodeAlphaInternal at method 1 without level reduction. filteredBuffer is the plane-sized scratch the filter
    // writes into (empty when the filter is none).
    private static byte[] EncodeAlphaInternal(
        ReadOnlySpan<byte> data,
        int width,
        int height,
        WebPAlphaFilter filter,
        int effort,
        byte[] filteredBuffer,
        CancellationToken ct
    )
    {
        ReadOnlySpan<byte> alphaSrc = data;
        if (filter != WebPAlphaFilter.None)
        {
            Filter(data, width, height, filter, filteredBuffer);
            alphaSrc = filteredBuffer;
        }

        // EncodeLossless: the plane as green (WebPDispatchAlphaToGreen), exact, quality 8 x effort (100 at effort 6,
        // since alpha_quality 100 keeps use_quality_100).
        var argb = new uint[alphaSrc.Length];
        for (int i = 0; i < argb.Length; i++)
            argb[i] = (uint)alphaSrc[i] << 8;
        var config = new WebPEncoderOptions
        {
            Lossless = true,
            Exact = true,
            Effort = effort,
            Quality = effort == 6 ? 100 : 8 * effort,
        };
        byte[] compressed = Vp8LEncoder.Encode(argb, width, height, config, forAlpha: true, ct);

        int method = LosslessCompression;
        ReadOnlySpan<byte> output = compressed;
        if (compressed.Length > data.Length)
        {
            // compressed size is larger than source! Revert to uncompressed mode.
            method = NoCompression;
            output = alphaSrc;
        }
        var payload = new byte[1 + output.Length];
        payload[0] = (byte)(method | ((int)filter << 2));
        output.CopyTo(payload.AsSpan(1));
        return payload;
    }

    // WebPEstimateBestFilter: every other pixel of every other row scores each predictor by the distinct
    // differences (>> 4) it leaves; the lowest score wins, ties to the lower filter.
    internal static WebPAlphaFilter EstimateBestFilter(ReadOnlySpan<byte> data, int width, int height)
    {
        const int SMax = 16;
        Span<bool> bins = stackalloc bool[4 * SMax];
        for (int j = 2; j < height - 1; j += 2)
        {
            int p = j * width;
            int mean = data[p];
            for (int i = 2; i < width - 1; i += 2)
            {
                int value = data[p + i];
                int diff0 = Math.Abs(value - mean) >> 4;
                int diff1 = Math.Abs(value - data[p + i - 1]) >> 4;
                int diff2 = Math.Abs(value - data[p + i - width]) >> 4;
                int gradPred = GradientPredictor(data[p + i - 1], data[p + i - width], data[p + i - width - 1]);
                int diff3 = Math.Abs(value - gradPred) >> 4;
                bins[(int)WebPAlphaFilter.None * SMax + diff0] = true;
                bins[(int)WebPAlphaFilter.Horizontal * SMax + diff1] = true;
                bins[(int)WebPAlphaFilter.Vertical * SMax + diff2] = true;
                bins[(int)WebPAlphaFilter.Gradient * SMax + diff3] = true;
                mean = (3 * mean + value + 2) >> 2;
            }
        }
        var bestFilter = WebPAlphaFilter.None;
        int bestScore = int.MaxValue;
        for (int filter = 0; filter < 4; ++filter)
        {
            int score = 0;
            for (int i = 0; i < SMax; ++i)
            {
                if (bins[filter * SMax + i])
                    score += i;
            }
            if (score < bestScore)
            {
                bestScore = score;
                bestFilter = (WebPAlphaFilter)filter;
            }
        }
        return bestFilter;
    }

    // The forward filters of dsp/filters.c (stride = width): the first row is left-predicted after its first value,
    // which is copied; each later row starts predicted from above.
    internal static void Filter(ReadOnlySpan<byte> input, int width, int height, WebPAlphaFilter filter, Span<byte> output)
    {
        if (filter == WebPAlphaFilter.None)
        {
            input[..(width * height)].CopyTo(output);
            return;
        }
        output[0] = input[0];
        PredictLine(input.Slice(1, width - 1), input[..(width - 1)], output.Slice(1, width - 1));
        for (int row = 1; row < height; ++row)
        {
            ReadOnlySpan<byte> cur = input.Slice(row * width, width);
            ReadOnlySpan<byte> prev = input.Slice((row - 1) * width, width);
            Span<byte> dst = output.Slice(row * width, width);
            switch (filter)
            {
                case WebPAlphaFilter.Horizontal:
                    dst[0] = (byte)(cur[0] - prev[0]);
                    PredictLine(cur[1..], cur[..(width - 1)], dst[1..]);
                    break;
                case WebPAlphaFilter.Vertical:
                    PredictLine(cur, prev, dst);
                    break;
                default:
                    dst[0] = (byte)(cur[0] - prev[0]);
                    for (int w = 1; w < width; ++w)
                        dst[w] = (byte)(cur[w] - GradientPredictor(cur[w - 1], prev[w], prev[w - 1]));
                    break;
            }
        }
    }

    private static void PredictLine(ReadOnlySpan<byte> src, ReadOnlySpan<byte> pred, Span<byte> dst)
    {
        for (int i = 0; i < src.Length; ++i)
            dst[i] = (byte)(src[i] - pred[i]);
    }

    private static int GradientPredictor(byte a, byte b, byte c)
    {
        int g = a + b - c;
        return (g & ~0xff) == 0 ? g
            : g < 0 ? 0
            : 255; // clip to 8bit
    }
}
