using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Search;

public class HevcCtuSearchModesTests
{
    public static TheoryData<string, int> Files => HevcKernelTraces.Files;

    [Theory]
    [MemberData(nameof(Files))]
    public void The_rough_search_tries_the_reference_modes_at_its_costs(string file, int depth)
    {
        var modes = new HevcCtuSearchModes(depth);
        HevcKernelTraces.Check<HevcRoughModesRecord>(
            file,
            record =>
            {
                record.Left.AsSpan(1).ToArray().Reverse().Concat(record.Top).ToArray().CopyTo(modes.Start(Log2(record.Size)));
                modes.Search(record.Source, record.Size, record.Candidates, record.SqrtLambda, record.Contexts);
                (int, double)[] found = [.. modes.Modes.ToArray().Zip(modes.Costs.ToArray())];
                Assert.Equal(record.Modes, found);
            }
        );
    }

    private static int Log2(int size) => int.Log2(size);
}
