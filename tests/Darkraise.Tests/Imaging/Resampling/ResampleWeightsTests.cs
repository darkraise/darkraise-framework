using Darkraise.Imaging.Resampling;
using Xunit;

namespace Darkraise.Imaging.Tests.Resampling;

public sealed class ResampleWeightsTests
{
    private static readonly ResampleFilter[] s_kernelFilters =
    [
        ResampleFilter.Box,
        ResampleFilter.Bilinear,
        ResampleFilter.Bicubic,
        ResampleFilter.Mitchell,
        ResampleFilter.Lanczos3,
    ];

    [Fact]
    public void Bilinear_four_to_two()
    {
        ResampleWeights table = Build(ResampleFilter.Bilinear, 0, 4, 2);

        Assert.Equal(2, table.Length);
        AssertRow(table, 0, 0, [0.5f, 0.375f, 0.125f]);
        AssertRow(table, 1, 1, [0.125f, 0.375f, 0.5f]);
    }

    [Fact]
    public void Bilinear_two_to_four_folds_the_edges_and_drops_zero_taps()
    {
        ResampleWeights table = Build(ResampleFilter.Bilinear, 5, 2, 4);

        AssertRow(table, 0, 5, [1f]);
        AssertRow(table, 1, 5, [0.75f, 0.25f]);
        AssertRow(table, 2, 5, [0.25f, 0.75f]);
        AssertRow(table, 3, 6, [1f]);

        // At an equal length every centre is a pixel centre and the two neighbours weigh zero.
        ResampleWeights same = Build(ResampleFilter.Bilinear, 0, 3, 3);
        for (int i = 0; i < 3; i++)
        {
            AssertRow(same, i, i, [1f]);
        }
    }

    [Theory]
    [InlineData(8, 4)]
    [InlineData(37, 10)]
    [InlineData(10, 37)]
    [InlineData(1, 5)]
    [InlineData(5, 1)]
    public void Rows_sum_to_one_inside_the_bound(int sourceLength, int targetLength)
    {
        foreach (ResampleFilter filter in s_kernelFilters)
        {
            foreach (int sourceStart in new[] { 0, 3 })
            {
                ResampleWeights table = Build(filter, sourceStart, sourceLength, targetLength);
                double bound = ((2 * ResampleKernel.Radius(filter)) + 2) * Math.Max(sourceLength, targetLength);

                Assert.Equal(targetLength, table.Length);
                Assert.True(table.WeightCount <= bound, $"{filter}: {table.WeightCount} weights over {bound}");
                for (int i = 0; i < targetLength; i++)
                {
                    ReadOnlySpan<float> row = table.Row(i);
                    double sum = 0;
                    foreach (float weight in row)
                    {
                        sum += weight;
                    }

                    Assert.Equal(1.0, sum, 1e-6);
                    Assert.InRange(row.Length, 1, table.Stride);
                    Assert.Equal(row.Length, table.Count(i));
                    Assert.InRange(table.First(i), sourceStart, sourceStart + sourceLength - 1);
                    Assert.InRange(table.First(i) + row.Length - 1, sourceStart, sourceStart + sourceLength - 1);
                }
            }
        }
    }

    [Fact]
    public void A_region_keeps_every_tap_inside_it()
    {
        foreach (ResampleFilter filter in s_kernelFilters)
        {
            foreach (int targetLength in new[] { 1, 2, 5, 13 })
            {
                ResampleWeights table = Build(filter, 3, 5, targetLength);
                for (int i = 0; i < targetLength; i++)
                {
                    Assert.True(table.First(i) >= 3, $"{filter} to {targetLength}: tap {table.First(i)}");
                    Assert.True(table.First(i) + table.Count(i) - 1 <= 7, $"{filter} to {targetLength}: past 7");
                }
            }
        }
    }

    [Fact]
    public void Taps_never_step_back()
    {
        // Tripling with Catmull-Rom centres every third output on a pixel, where the trimmed row is that pixel alone:
        // it takes its zero taps back so that it neither starts after its successor nor ends before its predecessor.
        ResampleWeights tripled = Build(ResampleFilter.Bicubic, 0, 4, 12);
        AssertRow(tripled, 4, 0, [0f, 1f, 0f]);

        foreach (ResampleFilter filter in s_kernelFilters)
        {
            foreach ((int source, int target) in new[] { (4, 12), (12, 4), (9, 9), (37, 10), (10, 37), (7, 21), (21, 7), (5, 1) })
            {
                ResampleWeights table = Build(filter, 2, source, target);
                for (int i = 1; i < target; i++)
                {
                    Assert.True(table.First(i) >= table.First(i - 1), $"{filter} {source} to {target}: first tap of {i}");
                    Assert.True(
                        table.First(i) + table.Count(i) >= table.First(i - 1) + table.Count(i - 1),
                        $"{filter} {source} to {target}: last tap of {i}"
                    );
                    Assert.InRange(table.Count(i), 1, table.Stride);
                }
            }
        }
    }

    [Fact]
    public void Build_refuses_what_it_cannot_tabulate()
    {
        byte[] storage = new byte[ResampleWeights.StorageLength(ResampleFilter.Bilinear, 4, 2)];

        Assert.Throws<ArgumentOutOfRangeException>(() => ResampleWeights.Build(ResampleFilter.Nearest, 0, 4, 2, storage));
        Assert.Throws<ArgumentOutOfRangeException>(() => ResampleWeights.Build(ResampleFilter.Bilinear, 0, 0, 2, storage));
        Assert.Throws<ArgumentOutOfRangeException>(() => ResampleWeights.Build(ResampleFilter.Bilinear, 0, 4, 0, storage));
        Assert.Throws<ArgumentException>(() => ResampleWeights.Build(ResampleFilter.Bilinear, 0, 4, 2, new byte[8]));
    }

    private static ResampleWeights Build(ResampleFilter filter, int sourceStart, int sourceLength, int targetLength)
    {
        byte[] storage = new byte[ResampleWeights.StorageLength(filter, sourceLength, targetLength)];
        return ResampleWeights.Build(filter, sourceStart, sourceLength, targetLength, storage);
    }

    private static void AssertRow(ResampleWeights table, int index, int first, float[] expected)
    {
        Assert.Equal(first, table.First(index));
        ReadOnlySpan<float> row = table.Row(index);
        Assert.Equal(expected.Length, row.Length);
        for (int k = 0; k < expected.Length; k++)
        {
            Assert.Equal(expected[k], row[k], 1e-7f);
        }
    }
}
