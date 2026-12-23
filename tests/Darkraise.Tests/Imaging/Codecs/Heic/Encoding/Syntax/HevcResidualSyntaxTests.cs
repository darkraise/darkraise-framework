using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

public class HevcResidualSyntaxTests
{
    public static TheoryData<string> Kernels() => [.. HeicEncodeCorpus.Kernels.Select(kernels => kernels.File)];

    [Theory]
    [MemberData(nameof(Kernels))]
    public void Counted_levels_cost_what_the_reference_counts_and_leave_its_contexts(string file)
    {
        HevcLevelBitsRecord[] records = [.. HevcEncodeTrace.Kernels(file).OfType<HevcLevelBitsRecord>()];
        Assert.Equal([4, 8, 16, 32], records.Select(record => record.Size).Distinct().Order());
        foreach (HevcLevelBitsRecord record in records)
        {
            byte[] contexts = [.. record.Contexts];
            var counter = new HevcBitCounter(contexts, record.IsAdapting);
            HevcEncoderSyntax.Residual(ref counter, record.Levels, int.Log2(record.Size), record.IsLuma, record.Scan);
            Assert.Equal(record.Bits, counter.Bits / 32768.0);
            Assert.Equal(record.IsAdapting ? record.ContextsAfter : record.Contexts, contexts);
        }
    }

    // The largest magnitude, alone at (3, 0) of an 8x8 luma block, the tenth position of the diagonal scan. Its remainder is
    // 32765: a prefix of 3 + 14 ones and 32765 - 3 - (2^14 - 1) in 14 bits.
    [Fact]
    public void The_largest_level_keeps_all_its_bins()
    {
        short[] levels = new short[64];
        levels[3] = short.MinValue;
        var sink = new HevcRecordingSink();
        HevcEncoderSyntax.Residual(ref sink, levels, 3, true, 0);
        Assert.Equal(
            [
                // last_sig_coeff_x_prefix 3 of 5 and last_sig_coeff_y_prefix 0.
                "34:1",
                "34:1",
                "35:1",
                "35:0",
                "64:0",
                // sig_coeff_flag of the nine positions before it, by x + y of 3, of 1 or 2, and of 0.
                "104:0",
                "104:0",
                "104:0",
                "105:0",
                "105:0",
                "105:0",
                "105:0",
                "105:0",
                "95:0",
                // Greater than one and two, the sign, the remainder.
                "140:1",
                "163:1",
                "1/1",
                "262142/18",
                "16379/14",
            ],
            sink.Bins
        );
    }
}
