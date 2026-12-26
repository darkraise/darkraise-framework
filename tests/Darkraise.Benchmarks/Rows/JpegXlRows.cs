using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Encodes the pixels of the first `photos` of benchmark.png's photographs with JpegXlCodec, lossless or at distance 1,
// one call per photograph, and stores the first `photos` files of benchmark.jpeg with TryRecompressJpeg, against
// jxl_bench's libjxl at the same efforts on one thread.
internal static class JpegXlRows
{
    public const string LosslessEffort3Id = "jxl.encode.lossless.e3";
    public const string LosslessEffort7Id = "jxl.encode.lossless.e7";
    public const string RecompressId = "jxl.recompress";
    public const string LossyEffort3Id = "jxl.encode.d1.e3";
    public const string LossyEffort5Id = "jxl.encode.d1.e5";
    public const string LossyEffort7Id = "jxl.encode.d1.e7";

    private const string RowName = "a JPEG XL row";

    public static RowResult Encode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool lossless,
        int effort,
        int warmup,
        int passes
    ) =>
        CodecRowHelpers.EncodePhotographs(
            registry,
            inputs,
            Photos(options),
            RowName,
            new JpegXlCodec(),
            new JpegXlEncoderOptions { Lossless = lossless, Effort = effort },
            warmup,
            passes
        );

    public static RowResult Recompress(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes)
    {
        List<IByteSource> sources = CodecRowHelpers.Photographs(inputs, Photos(options), RowName);
        List<MemoryStream> streams = [.. sources.Select(_ => new MemoryStream())];
        try
        {
            var codec = new JpegXlCodec();
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        streams[i].SetLength(0);
                        if (!codec.TryRecompressJpeg(sources[i], streams[i], null, DecodeLimits.Default, CancellationToken.None))
                        {
                            throw new InvalidDataException($"input {i}: JPEG XL cannot carry the JPEG");
                        }
                    }
                }
            );

            long[] bytesOut = [.. streams.Select(stream => stream.Length)];
            List<ReadOnlyMemory<byte>> files =
            [
                .. streams.Select(stream => new ReadOnlyMemory<byte>(stream.GetBuffer(), 0, (int)stream.Length)),
            ];
            return new RowResult(times, Checksum.OfBytes(files), bytesOut);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // rows.json gives each row {"photos": n}, which jxl_bench reads too.
    internal static int Photos(string options)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 1
            || !root.TryGetProperty("photos", out JsonElement photos)
            || !photos.TryGetInt32(out int count)
            || count < 1
        )
        {
            throw new BenchUsageException("a JPEG XL row takes the options {\"photos\": 1 or more}");
        }

        return count;
    }
}
