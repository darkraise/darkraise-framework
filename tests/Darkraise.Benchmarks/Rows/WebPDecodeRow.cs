using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// The WebP decode rows each read one kind of benchmark.webp's files, as webp_bench does: a still decodes to Rgba8
// against WebPDecodeRGBA, an animation to its composited Rgba8 frames against WebPAnimDecoder.
internal static class WebPDecodeRow
{
    public const string LossyId = "webp.decode.lossy";
    public const string LosslessId = "webp.decode.lossless";
    public const string AlphaId = "webp.decode.alpha";
    public const string AnimId = "webp.decode.anim";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, WebPInputKind kind, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        List<IByteSource> sources = CodecRowHelpers.Sources(WebPInputs.Select(inputs, kind));
        var decoded = new List<PixelBuffer>?[sources.Count];
        try
        {
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        List<PixelBuffer> frames =
                            kind == WebPInputKind.Anim
                                ? GifDecodeRow.DecodeFrames(registry, sources[i])
                                : [registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgba8)];
                        GifDecodeRow.DisposeFrames(decoded[i]);
                        decoded[i] = frames;
                    }
                }
            );
            return new RowResult(times, Checksum.Of([.. decoded.SelectMany(f => f!)]), null);
        }
        finally
        {
            foreach (List<PixelBuffer>? frames in decoded)
            {
                GifDecodeRow.DisposeFrames(frames);
            }

            CodecRowHelpers.DisposeAll(sources);
        }
    }
}

internal enum WebPInputKind
{
    Lossy,
    Lossless,
    Alpha,
    Anim,
    Other,
}

internal static class WebPInputs
{
    public static List<byte[]> Select(IReadOnlyList<byte[]> inputs, WebPInputKind kind)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        List<byte[]> selected = [.. inputs.Where(input => KindOf(input) == kind)];
        if (selected.Count == 0)
        {
            throw new InvalidDataException($"no {kind.ToString().ToLowerInvariant()} WebP input");
        }

        return selected;
    }

    // The first chunk names the kind: VP8 lossy, VP8L lossless; under VP8X the animation flag (0x02) makes it an
    // animation, otherwise the alpha flag (0x10) a still with alpha.
    internal static WebPInputKind KindOf(byte[] input)
    {
        ReadOnlySpan<byte> d = input;
        if (d.Length < 21 || !d[..4].SequenceEqual("RIFF"u8) || !d[8..12].SequenceEqual("WEBP"u8))
        {
            throw new InvalidDataException("input is not a WebP file");
        }

        ReadOnlySpan<byte> fourCc = d[12..16];
        if (fourCc.SequenceEqual("VP8 "u8))
        {
            return WebPInputKind.Lossy;
        }

        if (fourCc.SequenceEqual("VP8L"u8))
        {
            return WebPInputKind.Lossless;
        }

        if (fourCc.SequenceEqual("VP8X"u8))
        {
            if ((d[20] & 0x02) != 0)
            {
                return WebPInputKind.Anim;
            }

            if ((d[20] & 0x10) != 0)
            {
                return WebPInputKind.Alpha;
            }
        }

        return WebPInputKind.Other;
    }
}
