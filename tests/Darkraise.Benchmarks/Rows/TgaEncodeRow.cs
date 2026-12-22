using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tga;

namespace Darkraise.Benchmarks;

// The pixels of benchmark.simple's TGAs written as 24-bit run-length TGAs with a top-left origin, the corpus's own
// setting, against stb_image_write with run-length encoding on.
internal static class TgaEncodeRow
{
    public const string Id = "tga.encode";

    internal static readonly TgaEncoderOptions Options = new() { Kind = TgaKind.TrueColor24, Rle = true };

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Encode(registry, inputs, SimpleFormat.Tga, Options, checksumBytes: false, warmup, passes);
}
