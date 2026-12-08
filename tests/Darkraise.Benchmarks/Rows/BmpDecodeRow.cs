using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

// benchmark.simple's BMPs decoded to Rgba8, against libnsbmp.
internal static class BmpDecodeRow
{
    public const string Id = "bmp.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Decode(registry, inputs, SimpleFormat.Bmp, warmup, passes);
}
