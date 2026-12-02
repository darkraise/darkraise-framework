using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// jpeg.decode and jpeg.decode.scaled8 decode the corpus's sequential files, jpeg.decode.progressive its progressive
// ones, as jpeg_bench does; scaled8 asks for an eighth of each side, which JpegCodec meets with its 1/8 IDCT.
internal static class JpegDecodeRow
{
    public const string Id = "jpeg.decode";
    public const string ProgressiveId = "jpeg.decode.progressive";
    public const string Scaled8Id = "jpeg.decode.scaled8";

    public static RowResult Run(IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        Run(inputs, warmup, passes, progressive: false, denominator: 1);

    public static RowResult RunProgressive(IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        Run(inputs, warmup, passes, progressive: true, denominator: 1);

    public static RowResult RunScaled8(IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        Run(inputs, warmup, passes, progressive: false, denominator: 8);

    private static RowResult Run(IReadOnlyList<byte[]> inputs, int warmup, int passes, bool progressive, int denominator)
    {
        var codec = new JpegCodec();
        List<IByteSource> sources = CodecRowHelpers.Sources(JpegInputs.Select(inputs, progressive));
        var decoded = new PixelBuffer?[sources.Count];
        try
        {
            var requests = new DecodeRequest[sources.Count];
            for (int i = 0; i < sources.Count; i++)
            {
                ImageInfo info = codec.Identify(sources[i], DecodeLimits.Default, CancellationToken.None);
                if (info.BitsPerSample != 8)
                {
                    throw new InvalidDataException($"input {i}: only 8-bit samples are supported");
                }

                requests[i] =
                    denominator == 1
                        ? new DecodeRequest()
                        : new DecodeRequest
                        {
                            TargetSize = new SizeI(
                                (info.Width + denominator - 1) / denominator,
                                (info.Height + denominator - 1) / denominator
                            ),
                        };
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        using var sink = new BufferSink();
                        codec.Decode(sources[i], requests[i], sink, CancellationToken.None);
                        CodecRowHelpers.Keep(decoded, i, sink.TakeBuffer());
                    }
                }
            );
            return new RowResult(times, CodecRowHelpers.ChecksumOf(decoded), null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(decoded);
            CodecRowHelpers.DisposeAll(sources);
        }
    }
}

// The files of a JPEG corpus a row reads, chosen by frame type, since the rows share one corpus and get its bytes
// without names.
internal static class JpegInputs
{
    public static List<byte[]> Select(IReadOnlyList<byte[]> inputs, bool progressive)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        List<byte[]> selected = [.. inputs.Where(input => IsProgressive(input) == progressive)];
        if (selected.Count == 0)
        {
            throw new InvalidDataException(progressive ? "no progressive input" : "no sequential input");
        }

        return selected;
    }

    // The frame type of the first SOFn marker: SOF2, SOF6, SOF10 and SOF14 are progressive.
    internal static bool IsProgressive(byte[] input)
    {
        if (input.Length < 4 || input[0] != 0xFF || input[1] != 0xD8)
        {
            throw new InvalidDataException("input is not a JPEG");
        }

        int at = 2;
        while (at + 4 <= input.Length)
        {
            if (input[at] != 0xFF)
            {
                break;
            }

            byte marker = input[at + 1];
            if (marker == 0xFF)
            {
                at++;
                continue;
            }

            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                return marker is 0xC2 or 0xC6 or 0xCA or 0xCE;
            }

            at += 2 + ((input[at + 2] << 8) | input[at + 3]);
        }

        throw new InvalidDataException("input has no frame header");
    }
}
