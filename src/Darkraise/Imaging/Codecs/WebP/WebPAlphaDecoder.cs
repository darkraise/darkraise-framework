// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dec/alpha_dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.WebP;

// ALPH decoding as libwebp runs it: ALPHInit's one-byte header (method, filter, pre-processing, reserved bits), method
// 0's raw plane or method 1's header-less VP8L stream (its green channel), then dsp/filters.c's unfilters row by row,
// each row predicted from the one above. libwebp pulls alpha rows from the VP8 row loop, but never decodes ALPH
// incrementally: any failure fails the frame. Pre-processing 1 (quantised levels) only allows dithering, which
// WebPDecode leaves off (alpha_dithering_strength 0), so it changes no output.
internal static class WebPAlphaDecoder
{
    // ALPHA_HEADER_LEN.
    private const int HeaderBytes = 1;
    private const int RowsPerCheck = 256;

    // Decodes the ALPH payload of a width x height frame into alphaPlane (width bytes per row; the caller sizes and
    // charges it). charged is the running total of the decode against limits.MaxDecompressedBytes; this adds method 1's
    // ARGB buffer and Vp8LDecoder adds its own. The ALPH chunk precedes the image, so a cut input never cuts it: the
    // payload is decoded whole whatever cutOff says. With cutOff false a failure is MalformedFileException; with cutOff
    // true it is no alpha row (rowsDecoded 0, the plane zero), as libwebp fails the first alpha row the VP8 row loop asks
    // for, so the caller refuses a cut frame whose VP8 data emitted any row.
    internal static void Decode(
        ReadOnlySpan<byte> alph,
        int width,
        int height,
        Span<byte> alphaPlane,
        bool cutOff,
        DecodeLimits limits,
        ref long charged,
        CancellationToken ct,
        out int rowsDecoded
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        long size = (long)width * height;
        if (alphaPlane.Length < size)
            throw new ArgumentException(
                $"The alpha plane holds {alphaPlane.Length} bytes; the frame has {size} pixels.",
                nameof(alphaPlane)
            );

        WebPCodec.BitstreamDecodersCreated++;
        Span<byte> plane = alphaPlane[..(int)size];
        try
        {
            DecodePlane(alph, width, height, plane, limits, ref charged, ct);
            rowsDecoded = height;
        }
        catch (MalformedFileException) when (cutOff)
        {
            plane.Clear();
            rowsDecoded = 0;
        }
    }

    // Writes rows [0, rows) of alphaPlane into the alpha bytes of rgba (Rgba8 rows of stride bytes), as EmitAlphaRGB
    // writes the alpha of each row the RGB rows emitted.
    internal static void Merge(ReadOnlySpan<byte> alphaPlane, int width, int rows, Span<byte> rgba, int stride)
    {
        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<byte> source = alphaPlane.Slice(y * width, width);
            Span<byte> row = rgba.Slice(y * stride, 4 * width);
            for (int x = 0; x < width; x++)
                row[4 * x + 3] = source[x];
        }
    }

    private static void DecodePlane(
        ReadOnlySpan<byte> alph,
        int width,
        int height,
        Span<byte> plane,
        DecodeLimits limits,
        ref long charged,
        CancellationToken ct
    )
    {
        if (alph.Length <= HeaderBytes)
            throw new MalformedFileException($"The ALPH chunk holds {alph.Length} bytes; its header and data need more.");
        int method = alph[0] & 0x03;
        int filter = (alph[0] >> 2) & 0x03;
        int preProcessing = (alph[0] >> 4) & 0x03;
        int reserved = (alph[0] >> 6) & 0x03;
        if (method > 1)
            throw new MalformedFileException($"ALPH compression method {method} is not defined.");
        if (preProcessing > 1)
            throw new MalformedFileException($"ALPH pre-processing {preProcessing} is not defined.");
        if (reserved != 0)
            throw new MalformedFileException($"The ALPH header's reserved bits are {reserved}, not 0.");

        ReadOnlySpan<byte> data = alph[HeaderBytes..];
        if (method == 0)
        {
            if (data.Length < plane.Length)
                throw new MalformedFileException(
                    $"The uncompressed ALPH data holds {data.Length} bytes; the {width}x{height} frame needs {plane.Length}."
                );
            Unfilter(filter, data[..plane.Length], plane, width, height, ct);
            return;
        }

        long bytes = (long)plane.Length * sizeof(uint);
        if (bytes > Array.MaxLength)
            throw new ImageLimitExceededException($"The ALPH lossless data needs {bytes} bytes, past the largest buffer.");
        if (charged + bytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The ALPH lossless data needs {bytes} bytes beyond the {charged} already charged; the limit is {limits.MaxDecompressedBytes}."
            );
        charged += bytes;
        uint[] argb = AllocationHook.Allocate<uint>(plane.Length);
        Vp8LDecoder.Decode(data, width, height, argb, Vp8LDecodeMode.AlphaGreen, false, limits, ref charged, ct, out _);
        // WebPExtractGreen, then the unfilters in place, as ExtractAlphaRows and ExtractPalettedAlphaRows run them.
        for (int i = 0; i < plane.Length; i++)
            plane[i] = (byte)(argb[i] >> 8);
        Unfilter(filter, plane, plane, width, height, ct);
    }

    // WebPUnfilters[filter] over every row, the first with no row above. input may be output: each byte is read before
    // its own output byte is written.
    private static void Unfilter(
        int filter,
        ReadOnlySpan<byte> input,
        Span<byte> output,
        int width,
        int height,
        CancellationToken ct
    )
    {
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> prev = y == 0 ? default : output.Slice((y - 1) * width, width);
            ReadOnlySpan<byte> row = input.Slice(y * width, width);
            Span<byte> dst = output.Slice(y * width, width);
            switch (filter)
            {
                case 0:
                    if (!row.Overlaps(dst))
                        row.CopyTo(dst);
                    break;
                case 1:
                    HorizontalUnfilter(prev, row, dst);
                    break;
                case 2:
                    VerticalUnfilter(prev, row, dst);
                    break;
                default:
                    GradientUnfilter(prev, row, dst);
                    break;
            }
            if ((y + 1) % RowsPerCheck == 0)
                WebPCheckpoints.Check(WebPCheckpoint.AlphaRows, y + 1, ct);
        }
    }

    // HorizontalUnfilter_C: each byte from its left neighbour, the first from the byte above (0 on the first row).
    private static void HorizontalUnfilter(ReadOnlySpan<byte> prev, ReadOnlySpan<byte> input, Span<byte> output)
    {
        byte pred = prev.IsEmpty ? (byte)0 : prev[0];
        for (int i = 0; i < input.Length; i++)
        {
            output[i] = (byte)(pred + input[i]);
            pred = output[i];
        }
    }

    // VerticalUnfilter_C: each byte from the byte above; the first row as HorizontalUnfilter_C.
    private static void VerticalUnfilter(ReadOnlySpan<byte> prev, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (prev.IsEmpty)
        {
            HorizontalUnfilter(prev, input, output);
            return;
        }
        for (int i = 0; i < input.Length; i++)
            output[i] = (byte)(prev[i] + input[i]);
    }

    // GradientUnfilter_C: each byte from left + top - top-left clipped to 0-255; the first row as HorizontalUnfilter_C,
    // and the first byte of a row predicted from the byte above (left and top-left start as that byte).
    private static void GradientUnfilter(ReadOnlySpan<byte> prev, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (prev.IsEmpty)
        {
            HorizontalUnfilter(prev, input, output);
            return;
        }
        byte top = prev[0];
        byte topLeft = top;
        byte left = top;
        for (int i = 0; i < input.Length; i++)
        {
            top = prev[i];
            left = (byte)(input[i] + GradientPredictor(left, top, topLeft));
            topLeft = top;
            output[i] = left;
        }
    }

    private static int GradientPredictor(int a, int b, int c)
    {
        int g = a + b - c;
        return (g & ~0xff) == 0 ? g
            : g < 0 ? 0
            : 255;
    }
}
