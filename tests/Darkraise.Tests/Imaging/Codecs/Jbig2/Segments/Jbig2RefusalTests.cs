using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// The refuse rows of conformance/jbig2 that fail in a header or in the segment layer's own charges, without a byte of
// coded data read.
public sealed class Jbig2RefusalTests
{
    // Rows only the coded data's procedures can refuse.
    private static readonly string[] Procedures =
    [
        "refuse-halftone-grid-too-large",
        "refuse-patterns-too-many",
        "refuse-symbols-too-many",
        "refuse-symbols-empty-classes",
        "refuse-symbols-empty-export-runs",
    ];

    public static TheoryData<string, string> Refusals
    {
        get
        {
            TheoryData<string, string> refusals = [];
            foreach (Row row in Rows().Where(row => row.Refuse is not null && !Procedures.Contains(row.Id)))
            {
                refusals.Add(row.Id, row.Refuse!);
            }

            return refusals;
        }
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_header_no_page_can_come_of_is_refused(string id, string kind)
    {
        Exception? failure = Record.Exception(() =>
        {
            Jbig2Document document = Open(Case(id + ".jb2"));
            document.Decode(0, new Jbig2StandIn().Procedures, CancellationToken.None);
        });
        Assert.NotNull(failure);
        TestContext.Current.TestOutputHelper!.WriteLine($"{id}: {failure.GetType().Name}: {failure.Message}");
        Type expected = kind switch
        {
            "malformed" => typeof(MalformedFileException),
            "limit" => typeof(LimitExceededException),
            _ => typeof(UnsupportedFormatException),
        };
        Assert.IsType(expected, failure);
    }

    [Fact]
    public void Twenty_four_rows_need_no_coded_data() => Assert.Equal(24, Refusals.Count);

    // 60,000 by 60,000 pixels: 450 MB as a bitmap.
    [Fact]
    public void A_region_over_the_limits_fails_before_an_allocation()
    {
        Jbig2Document document = Open(Case("refuse-region-too-large.jb2"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<LimitExceededException>(() => document.Decode(0, CancellationToken.None));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 65_536);
    }
}
