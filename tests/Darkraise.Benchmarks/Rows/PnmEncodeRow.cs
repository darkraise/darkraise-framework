using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Pnm;

namespace Darkraise.Benchmarks;

// The pixels of benchmark.simple's PPMs written as raw PPMs, the corpus's own setting, against libnetpbm's writer.
internal static class PnmEncodeRow
{
    public const string Id = "pnm.encode";

    internal static readonly PnmEncoderOptions Options = new() { Format = PnmFormat.Ppm };

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int warmup, int passes) =>
        SimpleInputs.Encode(registry, inputs, SimpleFormat.Pnm, Options, checksumBytes: false, warmup, passes);
}
