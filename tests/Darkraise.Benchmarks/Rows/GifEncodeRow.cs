using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Every input's composited frames encoded with default options (median cut, 256 colours, no dither, local tables), so
// a corpus frame of at most 256 colours takes the exact path, against giflib's EGifSpew of the same frames with each
// frame's exact table. The checksum covers the decoded output's frames in order.
internal static class GifEncodeRow
{
    public const string Id = "gif.encode";

    private static readonly GifEncoderOptions Options = new();

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        var frames = new List<List<EncodeFrame>>(inputs.Count);
        var streams = new List<MemoryStream>(inputs.Count);
        var outputs = new List<IByteSource>(inputs.Count);
        var decoded = new List<PixelBuffer>();
        try
        {
            foreach (byte[] input in inputs)
            {
                using IByteSource source = ByteSource.FromMemory(input);
                List<PixelBuffer> buffers = GifDecodeRow.DecodeFrames(registry, source, out List<TimeSpan> delays);
                frames.Add([.. buffers.Select((buffer, k) => new EncodeFrame(buffer, delays[k]))]);
                streams.Add(new MemoryStream());
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < frames.Count; i++)
                    {
                        streams[i].SetLength(0);
                        registry.Encode("gif", frames[i], streams[i], Options);
                    }
                }
            );

            long[] bytesOut = new long[streams.Count];
            for (int i = 0; i < streams.Count; i++)
            {
                bytesOut[i] = streams[i].Length;
                IByteSource output = ByteSource.FromMemory(streams[i].ToArray());
                outputs.Add(output);
                decoded.AddRange(GifDecodeRow.DecodeFrames(registry, output));
            }

            return new RowResult(times, Checksum.Of(decoded), bytesOut);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(decoded);
            CodecRowHelpers.DisposeAll(outputs);
            CodecRowHelpers.DisposeAll(streams);
            foreach (List<EncodeFrame> file in frames)
            {
                CodecRowHelpers.DisposeAll(file.Select(f => f.Buffer));
            }
        }
    }
}
