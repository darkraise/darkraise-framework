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
        List<IByteSource> sources = CodecRowHelpers.Sources(inputs);
        var decoded = new PixelBuffer?[sources.Count];
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                CodecRowHelpers.RequireEightBit(registry, sources[i], i);
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        CodecRowHelpers.Keep(decoded, i, registry.DecodeToBuffer(sources[i], target: null));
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
