using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

internal static class PngDecodeRow
{
    public const string Id = "png.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        var sources = new List<IByteSource>(inputs.Count);
        try
        {
            for (int i = 0; i < inputs.Count; i++)
            {
                sources.Add(ByteSource.FromMemory(inputs[i]));
                RequireEightBit(registry, sources[i], i);
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    foreach (IByteSource source in sources)
                    {
                        registry.DecodeToBuffer(source, target: null).Dispose();
                    }
                }
            );
            return new RowResult(times, DecodedChecksum(registry, sources), null);
        }
        finally
        {
            foreach (IByteSource source in sources)
            {
                source.Dispose();
            }
        }
    }

    internal static void RequireEightBit(CodecRegistry registry, IByteSource source, int index)
    {
        using PixelBuffer native = registry.DecodeToBuffer(source, target: null);
        if (native.Format.SampleType != SampleType.UInt8)
        {
            throw new InvalidDataException($"input {index}: only 8-bit samples are supported");
        }
    }

    internal static string DecodedChecksum(CodecRegistry registry, IReadOnlyList<IByteSource> sources)
    {
        var decoded = new List<PixelBuffer>(sources.Count);
        try
        {
            foreach (IByteSource source in sources)
            {
                decoded.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8));
            }

            return Checksum.Of(decoded);
        }
        finally
        {
            foreach (PixelBuffer buffer in decoded)
            {
                buffer.Dispose();
            }
        }
    }
}
