using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;
using Darkraise.Imaging.Tests.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;

public class HevcSaoSearchSimdTests
{
    private const int Stride = 70;

    // Lines of 0 and 1023 whose source is the other value: 31 of the 62 lines inside a 64x64 block are below both
    // neighbours, 31 above both, and every error is as large as it can be.
    [Theory]
    [InlineData(1, false)]
    [InlineData(Stride, true)]
    [InlineData(Stride + 1, false)]
    [InlineData(Stride - 1, false)]
    public void The_largest_errors_of_a_whole_block_add_up(int across, bool isHorizontal) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            ushort[] reconstruction = Filled((x, y) => ((isHorizontal ? y : x) & 1) * 1023);
            ushort[] source = Filled((x, y) => 1023 - (((isHorizontal ? y : x) & 1) * 1023));
            (int[] sums, int[] counts) = Statistics(source, reconstruction, 64, 64, across, 0xffff);
            Assert.Equal([31 * 62, 0, 0, 31 * 62], counts);
            Assert.Equal([31 * 62 * 1023, 0, 0, -31 * 62 * 1023], sums);
        });

    // A slope of steps: each column of 5 is above the 3 before it and equal to the 5 after it, and so on.
    [Fact]
    public void A_sample_equal_to_one_neighbour_is_in_a_middle_category() =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int[] columns = [3, 5, 5, 3, 1, 1];
            ushort[] reconstruction = Filled((x, y) => columns[x % 6]);
            ushort[] source = Filled((x, y) => columns[x % 6] + x % 6);

            // Columns 1 and 2 of six are above one neighbour, 4 and 5 below one; 0 and 3 lie between theirs. Of the
            // columns 1 to 30, five are each.
            (int[] sums, int[] counts) = Statistics(source, reconstruction, 32, 3, 1, 0xffff);
            Assert.Equal([0, 10, 10, 0], counts);
            Assert.Equal([0, 5 * (4 + 5), 5 * (1 + 2), 0], sums);
        });

    [Fact]
    public void Only_the_bits_of_the_mask_count() =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            ushort[] reconstruction = Filled((x, y) => (x & 1) == 0 ? 0x100 : 0x0ff);
            ushort[] source = Filled((x, y) => 0x201);
            (int[] sums, int[] counts) = Statistics(source, reconstruction, 34, 4, 1, 0xff);
            Assert.Equal([32, 0, 0, 32], counts);
            Assert.Equal([32, 0, 0, 32 * (1 - 255)], sums);
        });

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Every_width_sorts_as_the_scalar_path(int bitDepth)
    {
        var random = new Random(20261223);
        for (int width = 4; width <= 64; width += 4)
        {
            foreach (int height in (int[])[4, 20, 64])
            {
                // Close values, so that every category is met.
                ushort[] reconstruction = Filled((_, _) => (1 << (bitDepth - 1)) + random.Next(-3, 4));
                ushort[] source = Filled((_, _) => random.Next(1 << bitDepth));
                foreach (int across in (int[])[1, Stride, Stride + 1, Stride - 1])
                {
                    foreach (int mask in (int[])[0xffff, 0xff])
                    {
                        int[] sums = new int[4];
                        int[] counts = new int[4];
                        HevcSaoSearchSimd.EdgeStatisticsScalar(
                            source,
                            reconstruction,
                            Stride,
                            width,
                            height,
                            across,
                            mask,
                            sums,
                            counts
                        );
                        foreach (SimdWidth simd in HevcVectors.Widths)
                        {
                            using (HevcSimd.Force(simd))
                            {
                                string at = $"{simd} {width}x{height} across {across} mask {mask}";
                                (int[] otherSums, int[] otherCounts) = Statistics(
                                    source,
                                    reconstruction,
                                    width,
                                    height,
                                    across,
                                    mask
                                );
                                Assert.Equal((at, string.Join(",", counts)), (at, string.Join(",", otherCounts)));
                                Assert.Equal((at, string.Join(",", sums)), (at, string.Join(",", otherSums)));
                            }
                        }
                    }
                }
            }
        }
    }

    private static (int[] Sums, int[] Counts) Statistics(
        ushort[] source,
        ushort[] reconstruction,
        int width,
        int height,
        int across,
        int mask
    )
    {
        int[] sums = [-1, -1, -1, -1];
        int[] counts = [-1, -1, -1, -1];
        int samples = (Stride * (height - 1)) + width;
        HevcSaoSearchSimd.EdgeStatistics(
            source.AsSpan(0, samples),
            reconstruction.AsSpan(0, samples),
            Stride,
            width,
            height,
            across,
            mask,
            sums,
            counts
        );
        return (sums, counts);
    }

    private static ushort[] Filled(Func<int, int, int> at) =>
        [.. Enumerable.Range(0, Stride * 64).Select(i => (ushort)at(i % Stride, i / Stride))];
}
