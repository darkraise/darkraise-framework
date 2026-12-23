using Darkraise.Imaging.Formats.Raw;
using static Darkraise.Tests.Imaging.Codecs.Raw.Correction.CorrectionFrames;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

public class BadPixelCorrectionTests
{
    private const int Size = 24;
    private const ushort Bad = 7;

    // Samples of even and of odd coordinate sums: a neighbour of the wrong colour group shows at once, whatever the phase.
    private static ushort Checker(int x, int y) => (ushort)(((x + y) & 1) == 0 ? 1000 : 5000);

    // The mean of samples that lie symmetrically around a hole is the sample that was there.
    private static ushort Ramp(int x, int y) => (ushort)(1000 + 40 * x + 300 * y);

    [Theory]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    [InlineData(0, 0)]
    [InlineData(23, 0)]
    [InlineData(0, 12)]
    [InlineData(23, 23)]
    [InlineData(5, 1)]
    public void A_bad_sample_takes_the_value_of_its_colour(int x, int y)
    {
        ushort[] whole = Make(Checker);

        Assert.Equal(whole, Constant(whole, 1, (x, y)));
        Assert.Equal(whole, Listed(whole, 1, Numbers((uint)y, (uint)x)));
    }

    [Fact]
    public void Bad_neighbours_are_left_out()
    {
        ushort[] whole = Make(Checker);

        Assert.Equal(whole, Constant(whole, 0, (10, 10), (11, 11), (9, 9), (12, 10), (10, 8), (0, 0), (1, 1)));
        Assert.Equal(whole, Listed(whole, 0, [], Numbers(3u, 3u, 5u, 7u), Numbers(3u, 6u, 9u, 7u), Numbers(20u, 0u, 21u, 24u)));
    }

    // dng_validate fills the middle of such blocks from the nearest good samples too: those of 3x3 two away, of 7x7 four away.
    [Theory]
    [InlineData(3u)]
    [InlineData(7u)]
    public void A_block_is_filled_from_the_nearest_good_samples_around_it(uint size)
    {
        ushort[] whole = Make(Ramp);
        uint from = 11 - size / 2;

        ushort[] samples = Listed(whole, 0, [], Numbers(from, from, from + size, from + size));

        Assert.Equal(Ramp(11, 11), samples[11 * Size + 11]);
        Assert.DoesNotContain(Bad, samples);
    }

    // One good sample at a time: a bad one of its colour within eight samples of it takes its value.
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    public void A_good_sample_is_found_eight_samples_away_and_no_further(uint phase)
    {
        foreach ((int goodX, int goodY) in new[] { (0, 0), (Size - 1, Size - 1), (12, 11), (3, 20) })
        {
            ushort[] samples = Make((x, y) => (x, y) == (goodX, goodY) ? (ushort)900 : Bad);
            ushort[] expected = Make(
                (x, y) =>
                {
                    (int across, int down) = (x - goodX, y - goodY);
                    bool green = ((x + y) & 1) == 0 == (phase == 1);
                    bool sameColor = green ? ((across + down) & 1) == 0 : ((across | down) & 1) == 0;
                    return sameColor && across * across + down * down <= 64 ? (ushort)900 : Bad;
                }
            );

            Assert.Equal(expected, Constant(samples, phase));
        }
    }

    // Beside an edge only the direction along it is calm. With the constant opcode, dng_validate takes the plain mean.
    [Fact]
    public void A_listed_sample_alone_takes_the_direction_that_changes_least()
    {
        ushort[] whole = Make(static (x, y) => (ushort)(x < 11 ? 2000 + 10 * y : 40000));
        int hole = 9 * Size + 10;

        Assert.Equal(2090, Listed(whole, 1, Numbers(9u, 10u))[hole]);
        Assert.Equal((2070 + 2110 + 2090 + 40000 + 2) / 4, Constant(whole, 1, (10, 9))[hole]);
    }

    // Red is 1000 and blue 3000. A red sample taken for a green one gets the mean of the four blue ones beside it.
    private static ushort RedFirst(int x, int y) =>
        (ushort)(
            (x & 1) != (y & 1) ? 2000
            : (x & 1) == 0 ? 1000
            : 3000
        );

    [Theory]
    [InlineData(0u, 1000)]
    [InlineData(1u, 3000)]
    [InlineData(2u, 3000)]
    [InlineData(3u, 1000)]
    public void Without_a_bayer_pattern_the_phase_names_the_green_samples_as_the_specification_says(uint phase, int filled) =>
        Assert.Equal(filled, Constant(Make(RedFirst), phase, (10, 10))[10 * Size + 10]);

    // dng_validate takes phases 0 and 3 for green, and files follow either reading.
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    public void The_pattern_of_the_picture_names_the_green_samples_whatever_the_phase(uint phase)
    {
        ushort[] red = Make(RedFirst);
        ushort[] green = Make(static (x, y) => RedFirst(x + 1, y));

        Assert.Equal(red, Constant(red, phase, new RawMosaic(2, 2, [0, 1, 1, 2]), (10, 10), (13, 4), (17, 17)));
        Assert.Equal(green, Constant(green, phase, new RawMosaic(2, 2, [1, 0, 2, 1]), (10, 10), (13, 4), (17, 17)));
    }

    [Fact]
    public void Points_and_rectangles_outside_the_picture_are_ignored()
    {
        ushort[] whole = Make(Checker);

        Assert.Equal(
            whole,
            Listed(
                whole,
                0,
                Numbers(24u, 0u, 0u, 24u, uint.MaxValue, uint.MaxValue),
                Numbers(22u, 22u, 80u, uint.MaxValue),
                Numbers(9u, 9u, 4u, 12u)
            )
        );
    }

    [Fact]
    public void A_picture_without_a_good_sample_stays_as_it_is()
    {
        ushort[] all = Make(static (_, _) => Bad);

        Assert.Equal(all, Constant(all, 0));
        Assert.Equal(all, Listed(all, 0, [], Numbers(0u, 0u, 24u, 24u)));
    }

    [Fact]
    public void A_constant_over_16_bits_marks_nothing()
    {
        ushort[] whole = Make(static (_, _) => 0);

        Assert.Equal(whole, Run(Picture(Size, Size, 1, whole), 1, List((4, 0, Numbers(65536u, 0u)))));
    }

    private static ushort[] Make(Func<int, int, ushort> sample) =>
        [.. Enumerable.Range(0, Size * Size).Select(i => sample(i % Size, i / Size))];

    private static ushort[] Constant(ushort[] whole, uint phase, params (int X, int Y)[] holes) =>
        Constant(whole, phase, null, holes);

    private static ushort[] Constant(ushort[] whole, uint phase, RawMosaic? mosaic, params (int X, int Y)[] holes)
    {
        ushort[] samples = [.. whole];
        foreach ((int x, int y) in holes)
            samples[y * Size + x] = Bad;
        return Run(Picture(Size, Size, 1, samples, mosaic), 1, List((4, 0, Numbers((uint)Bad, phase))), workers: 3);
    }

    // The samples a list names hold a wrong value, so one that is not replaced shows.
    private static ushort[] Listed(ushort[] whole, uint phase, byte[] points, params byte[][] rectangles)
    {
        ushort[] samples = [.. whole];
        byte[] parameters =
        [
            .. Numbers(phase, (uint)points.Length / 8, (uint)rectangles.Length),
            .. points,
            .. rectangles.SelectMany(rectangle => rectangle),
        ];
        foreach ((uint top, uint left, uint bottom, uint right) in Holes(parameters))
        {
            for (uint y = top; y < Math.Min(bottom, Size); y++)
            {
                for (uint x = left; x < Math.Min(right, Size); x++)
                    samples[y * Size + x] = Bad;
            }
        }

        return Run(Picture(Size, Size, 1, samples), 1, List((5, 0, parameters)), workers: 3);
    }

    private static IEnumerable<(uint Top, uint Left, uint Bottom, uint Right)> Holes(byte[] parameters)
    {
        uint At(int index) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(parameters.AsSpan(index * 4));
        int points = (int)At(1);
        for (int i = 0; i < points; i++)
        {
            (uint y, uint x) = (At(3 + 2 * i), At(4 + 2 * i));
            if (y < Size && x < Size)
                yield return (y, x, y + 1, x + 1);
        }

        for (int i = 0; i < At(2); i++)
        {
            int at = 3 + 2 * points + 4 * i;
            yield return (At(at), At(at + 1), At(at + 2), At(at + 3));
        }
    }
}
