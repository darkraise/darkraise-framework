using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

// benchmark.simple's PPMs decoded to Rgba8, against libnetpbm.
internal static class PnmDecodeRow
{
    public const string Id = "pnm.decode";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Decode(registry, inputs, SimpleFormat.Pnm, warmup, passes);
}
