using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

namespace Darkraise.AotTests.Modules;

// The statistics of the HEVC encoder's SAO decision, as the kernels of SimdChecks.HevcEncoder.cs: every width must give the
// scalar result, on blocks cut at the picture's edge too.
internal static partial class SimdChecks
{
    private static void RegisterHevcSaoSearch(List<Check> checks) =>
        checks.Add(new(HevcModule, "simd HevcSaoSearchSimd.EdgeStatistics", HevcSaoEdgeStatistics));

    // Reconstructed samples from a narrow range, so that every category is met, or lines of the lowest and highest value
    // whose source is the other one, whose sums are the largest there are.
    private static void HevcSaoEdgeStatistics(CheckContext context)
    {
        const int Stride = 70;
        Random random = context.Random(3621);
        foreach (int depth in (int[])[8, 10])
        {
            int largest = (1 << depth) - 1;
            for (int width = 4; width <= 64; width += 4)
            {
                foreach (int height in (int[])[4, 24, 64])
                {
                    foreach (bool isExtreme in (bool[])[false, true])
                    {
                        ushort[] reconstruction = new ushort[Stride * 64];
                        ushort[] source = new ushort[Stride * 64];
                        for (int i = 0; i < source.Length; i++)
                        {
                            bool isLow = (i % Stride & 1) == 0;
                            reconstruction[i] = (ushort)(isExtreme ? (isLow ? 0 : largest) : (largest / 2) + random.Next(-3, 4));
                            source[i] = (ushort)(isExtreme ? (isLow ? largest : 0) : random.Next(largest + 1));
                        }

                        foreach (int across in (int[])[1, Stride, Stride + 1, Stride - 1])
                        {
                            foreach (int mask in (int[])[0xffff, 0xff])
                            {
                                HevcAgree(
                                    context,
                                    $"SAO edges {width}x{height} across {across} mask {mask:x} extreme {isExtreme} at {depth} bits",
                                    () =>
                                    {
                                        int[] sums = new int[4];
                                        int[] counts = new int[4];
                                        HevcSaoSearchSimd.EdgeStatistics(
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
                                        return [.. sums.Select(sum => (long)sum), .. counts.Select(count => (long)count)];
                                    }
                                );
                            }
                        }
                    }
                }
            }
        }
    }
}
