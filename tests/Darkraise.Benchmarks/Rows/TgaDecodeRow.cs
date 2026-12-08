using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

// benchmark.simple's TGAs decoded to Rgba8, against stb_image.
internal static class TgaDecodeRow
{
    public const string Id = "tga.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Decode(registry, inputs, SimpleFormat.Tga, warmup, passes);
}
