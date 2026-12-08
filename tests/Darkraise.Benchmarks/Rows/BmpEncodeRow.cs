using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;

namespace Darkraise.Benchmarks;

// The pixels of benchmark.simple's BMPs written as 24-bit BMPs, the corpus's own setting, against stb_image_write.
internal static class BmpEncodeRow
{
    public const string Id = "bmp.encode";

    internal static readonly BmpEncoderOptions Options = new() { Depth = BmpDepth.Rgb24 };

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Encode(registry, inputs, SimpleFormat.Bmp, Options, checksumBytes: false, warmup, passes);
}
