using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Encodes the pixels of the corpus's sequential files at quality 90 with 4:2:0 chroma, baseline or progressive, as
// jpeg_bench does; the checksum covers what the last timed pass's files decode to.
internal static class JpegEncodeRow
{
    public const string Id = "jpeg.encode";
    public const string ProgressiveId = "jpeg.encode.progressive";

    public static RowResult Run(IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        Run(inputs, warmup, passes, progressive: false);

    public static RowResult RunProgressive(IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        Run(inputs, warmup, passes, progressive: true);

    private static RowResult Run(IReadOnlyList<byte[]> inputs, int warmup, int passes, bool progressive)
    {
        var codec = new JpegCodec();
        var registry = CodecRegistry.CreateDefault();
        var options = new JpegEncoderOptions
        {
            Quality = 90,
            Subsampling = ChromaSubsampling.Y420,
            Progressive = progressive,
        };
        List<IByteSource> sources = CodecRowHelpers.Sources(JpegInputs.Select(inputs, progressive: false));
        var buffers = new List<PixelBuffer>(sources.Count);
        var streams = new List<MemoryStream>(sources.Count);
        var encoded = new List<IByteSource>(sources.Count);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                CodecRowHelpers.RequireEightBit(registry, sources[i], i);
                buffers.Add(registry.DecodeToBuffer(sources[i], target: null));
                streams.Add(new MemoryStream());
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < buffers.Count; i++)
                    {
                        streams[i].SetLength(0);
                        codec.Encode([new EncodeFrame(buffers[i])], streams[i], options, CancellationToken.None);
                    }
                }
            );

            long[] bytesOut = new long[streams.Count];
            for (int i = 0; i < streams.Count; i++)
            {
                bytesOut[i] = streams[i].Length;
                encoded.Add(ByteSource.FromMemory(streams[i].ToArray()));
            }

            return new RowResult(times, CodecRowHelpers.DecodedChecksum(registry, encoded), bytesOut);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(encoded);
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(buffers);
            CodecRowHelpers.DisposeAll(sources);
        }
    }
}
