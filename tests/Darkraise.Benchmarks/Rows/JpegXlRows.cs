using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Encodes the pixels of the first `photos` of benchmark.png's photographs with JpegXlCodec, lossless or at distance 1,
// one call per photograph, and stores the first `photos` files of benchmark.jpeg with TryRecompressJpeg, against
// jxl_bench's libjxl at the same efforts on one thread. The decode rows time decoding files each side's own encoder wrote
// from the same photographs at effort 7.
internal static class JpegXlRows
{
    public const string LosslessEffort3Id = "jxl.encode.lossless.e3";
    public const string LosslessEffort7Id = "jxl.encode.lossless.e7";
    public const string RecompressId = "jxl.recompress";
    public const string LossyEffort3Id = "jxl.encode.d1.e3";
    public const string LossyEffort5Id = "jxl.encode.d1.e5";
    public const string LossyEffort7Id = "jxl.encode.d1.e7";

    public const string DecodeLosslessId = "jxl.decode.lossless";
    public const string DecodeLossyId = "jxl.decode.d1";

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

    public static RowResult Decode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool lossless,
        int warmup,
        int passes
    ) =>
        CodecRowHelpers.DecodePhotographs(
            registry,
            inputs,
            Photos(options),
            RowName,
            photo =>
            {
                using var file = new MemoryStream();
                var settings = new JpegXlEncoderOptions { Lossless = lossless, Effort = 7 };
                new JpegXlCodec().Encode([new EncodeFrame(photo)], file, settings, CancellationToken.None);
                return file.ToArray();
            },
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

    internal static int Photos(string options) => CodecRowHelpers.Photos(options, RowName);
}
