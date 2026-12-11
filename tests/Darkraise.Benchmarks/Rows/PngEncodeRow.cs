using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

internal static class PngEncodeRow
{
    public const string Id = "png.encode";

    public const string AutoId = "png.encode.auto";

    // Forced, so the row keeps measuring the RGBA encode now that default options choose the smallest form.
    internal static readonly PngEncoderOptions Options = new() { ColorType = PngColorType.Rgba, BitDepth = 8 };

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return Run(
            registry,
            inputs,
            warmup,
            passes,
            (buffer, stream) => registry.Encode("png", [new EncodeFrame(buffer)], stream, Options)
        );
    }

    // Default options: the encoder chooses the smallest lossless form, against libpng's RGBA encode of the same input.
    public static RowResult RunAuto(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var options = new PngEncoderOptions();
        return Run(
            registry,
            inputs,
            warmup,
            passes,
            (buffer, stream) => registry.Encode("png", [new EncodeFrame(buffer)], stream, options)
        );
    }

    internal static RowResult Run(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        int warmup,
        int passes,
        Action<PixelBuffer, Stream> encode
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(encode);
        var buffers = new List<PixelBuffer>(inputs.Count);
        var streams = new List<MemoryStream>(inputs.Count);
        var encoded = new List<IByteSource>(inputs.Count);
        try
        {
            for (int i = 0; i < inputs.Count; i++)
            {
                using IByteSource source = ByteSource.FromMemory(inputs[i]);
                CodecRowHelpers.RequireEightBit(registry, source, i);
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
                        encode(buffers[i], streams[i]);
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
        }
    }
}
