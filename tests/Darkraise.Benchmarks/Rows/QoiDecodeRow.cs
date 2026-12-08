using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

// benchmark.simple's QOIs decoded to Rgba8, against qoi.h's qoi_decode.
internal static class QoiDecodeRow
{
    public const string Id = "qoi.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Decode(registry, inputs, SimpleFormat.Qoi, warmup, passes);
}
