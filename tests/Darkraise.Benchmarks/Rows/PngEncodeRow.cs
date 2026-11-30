using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

internal static class PngEncodeRow
{
    public const string Id = "png.encode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        var buffers = new List<PixelBuffer>(inputs.Count);
        var streams = new List<MemoryStream>(inputs.Count);
        var encoded = new List<IByteSource>(inputs.Count);
        try
        {
            for (int i = 0; i < inputs.Count; i++)
            {
                using IByteSource source = ByteSource.FromMemory(inputs[i]);
                PngDecodeRow.RequireEightBit(registry, source, i);
                buffers.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8));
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
                        registry.Encode("png", [new EncodeFrame(buffers[i])], streams[i], new PngEncoderOptions());
                    }
                }
            );

            long[] bytesOut = new long[streams.Count];
            for (int i = 0; i < streams.Count; i++)
            {
                bytesOut[i] = streams[i].Length;
                encoded.Add(ByteSource.FromMemory(streams[i].ToArray()));
            }

            return new RowResult(times, PngDecodeRow.DecodedChecksum(registry, encoded), bytesOut);
        }
        finally
        {
            foreach (IByteSource source in encoded)
            {
                source.Dispose();
            }

            foreach (MemoryStream stream in streams)
            {
                stream.Dispose();
            }

            foreach (PixelBuffer buffer in buffers)
            {
                buffer.Dispose();
            }
        }
    }
}
