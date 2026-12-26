namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// What packing thousands of hinted islands costs: the work the packer counts itself, and the processor time it takes, which
/// also shows a sort or a pass that the counters leave out. Runs alone, as every class of its collection.
/// </summary>
[Collection("LayoutTiming")]
public class OrganicIslandPackerTimingTests(ITestOutputHelper output)
{
    private const float Gap = 32f;

    private sealed record HintedPacks(
        OrganicIslandPackingOutcome Small,
        OrganicIslandPackingOutcome Medium,
        OrganicIslandPackingOutcome Large,
        OrganicIslandPackingOutcome Repeated,
        OrganicIslandPackingOutcome PartitionedSmall,
        OrganicIslandPackingOutcome PartitionedMedium,
        TimeSpan CpuTime,
        TimeSpan Elapsed
    );

    // Shared so the work-count test and the time budget pay for the six packs once.
    private static readonly Lazy<HintedPacks> SixHintedPacks = new(() =>
    {
        // The packer runs on the calling thread only, so this thread's time is the packer's cost.
        var cpu = ThreadCpuTime.Now();
        var watch = Stopwatch.StartNew();
        var small = OrganicIslandPacker.PackDetailed(VariedItems(1_024), [], Gap, Gap, 1.25f);
        var medium = OrganicIslandPacker.PackDetailed(VariedItems(2_048), [], Gap, Gap, 1.25f);
        var large = OrganicIslandPacker.PackDetailed(VariedItems(4_096), [], Gap, Gap, 1.25f);
        var repeated = OrganicIslandPacker.PackDetailed(VariedItems(4_096).Reverse().ToArray(), [], Gap, Gap, 1.25f);
        var partitionedSmall = OrganicIslandPacker.PackDetailed(VariedItems(1_024), LayeredPrecedence(1_024), Gap, Gap, 1.25f);
        var partitionedMedium = OrganicIslandPacker.PackDetailed(VariedItems(2_048), LayeredPrecedence(2_048), Gap, Gap, 1.25f);
        return new(small, medium, large, repeated, partitionedSmall, partitionedMedium, ThreadCpuTime.Now() - cpu, watch.Elapsed);
    });

    [Fact]
    public void LargeHintedPackingHasLogarithmicBalancedRowWork()
    {
        var (small, medium, large, repeated, partitionedSmall, partitionedMedium, _, _) = SixHintedPacks.Value;
        output.WriteLine(
            "balanced-row comparisons: 1024={0}, 2048={1}, 4096={2}",
            small.Diagnostics.RowComparisons,
            medium.Diagnostics.RowComparisons,
            large.Diagnostics.RowComparisons
        );
        output.WriteLine(
            "bounded partition probes: 1024={0}, 2048={1}; candidates={2}/{3}",
            partitionedSmall.Diagnostics.PartitionProbes,
            partitionedMedium.Diagnostics.PartitionProbes,
            partitionedSmall.Diagnostics.CandidateEvaluations,
            partitionedMedium.Diagnostics.CandidateEvaluations
        );

        Assert.Equal(1_024, small.Translations.Count);
        Assert.Equal(2_048, medium.Translations.Count);
        Assert.Equal(4_096, large.Translations.Count);
        Assert.Equal(30, small.Diagnostics.WidthCandidateCount);
        Assert.Equal(4, small.Diagnostics.OrderCandidateCount);
        Assert.Equal(120, small.Diagnostics.CandidateEvaluations);
        Assert.Equal(0, small.Diagnostics.PartitionProbes);
        Assert.Equal(150, partitionedSmall.Diagnostics.CandidateEvaluations);
        Assert.Equal(150, partitionedMedium.Diagnostics.CandidateEvaluations);
        Assert.Equal(280_380, partitionedSmall.Diagnostics.PartitionProbes);
        Assert.Equal(560_880, partitionedMedium.Diagnostics.PartitionProbes);
        Assert.InRange(
            partitionedMedium.Diagnostics.PartitionProbes / (double)partitionedSmall.Diagnostics.PartitionProbes,
            1.9d,
            2.1d
        );
        Assert.True(small.Diagnostics.RowComparisons > small.Diagnostics.ItemCount);
        AssertComparisonsAreNLogN(small.Diagnostics);
        AssertComparisonsAreNLogN(medium.Diagnostics);
        AssertComparisonsAreNLogN(large.Diagnostics);
        Assert.InRange(medium.Diagnostics.RowComparisons / (double)small.Diagnostics.RowComparisons, 1.5d, 2.7d);
        Assert.InRange(large.Diagnostics.RowComparisons / (double)medium.Diagnostics.RowComparisons, 1.5d, 2.7d);
        Assert.Equal(large.Translations.OrderBy(pair => pair.Key), repeated.Translations.OrderBy(pair => pair.Key));
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void LargeHintedPackingStaysWithinBudget()
    {
        var (cpu, elapsed) = (SixHintedPacks.Value.CpuTime, SixHintedPacks.Value.Elapsed);
        output.WriteLine($"six hinted packs: {cpu.TotalMilliseconds:F0} ms CPU ({elapsed.TotalMilliseconds:F0} ms wall)");
        Assert.True(cpu < TimeSpan.FromSeconds(8), $"hinted packing took {cpu} of CPU time");
    }

    private static OrganicIslandPackingItem[] VariedItems(int count) =>
        Enumerable
            .Range(0, count)
            .Select(index => new OrganicIslandPackingItem(
                index,
                $"varied-{index:D5}",
                index % 17,
                new GraphRect(0f, 0f, 24f + ((index * 47) % 157), 20f + ((index * 31) % 139)),
                new OrganicIslandPackingHint(PreferUpperLeft: index == 0, PreferRightOrLower: index % 19 == 0)
            ))
            .ToArray();

    private static OrganicIslandPackingPrecedence[] LayeredPrecedence(int count) =>
        Enumerable.Range(7, count - 7).Select(index => new OrganicIslandPackingPrecedence(index - 7, index)).ToArray();

    private static void AssertComparisonsAreNLogN(OrganicIslandPackingDiagnostics diagnostics)
    {
        double limit =
            8d
            * diagnostics.WidthCandidateCount
            * diagnostics.OrderCandidateCount
            * diagnostics.ItemCount
            * Math.Ceiling(Math.Log2(diagnostics.ItemCount + 1d));
        Assert.True(
            diagnostics.RowComparisons <= limit,
            $"{diagnostics.RowComparisons} balanced-row comparisons exceeded {limit} for {diagnostics.ItemCount} items"
        );
    }
}
