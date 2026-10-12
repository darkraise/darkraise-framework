using Darkraise.Imaging.Formats.Png;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

[Portable]
public sealed class PngFiltersTests
{
    private static byte[] Bytes(int length, int seed) =>
        [.. Enumerable.Range(0, length).Select(i => (byte)((i * 73) + (seed * 31) + (i * i)))];

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(10, 20, 20, 10)] // p = 10: the left byte is exact
    [InlineData(10, 20, 10, 20)] // p = 20: the byte above is exact
    [InlineData(10, 20, 15, 15)] // p = 15: the upper-left byte is exact
    [InlineData(4, 6, 0, 6)] // p = 10: above (4 away) beats left (6 away)
    [InlineData(2, 2, 0, 2)] // a tie goes to the left byte
    [InlineData(255, 0, 0, 255)]
    [InlineData(12, 6, 10, 6)] // p = 8: above and upper-left both 2 away, nearer than left; the byte above wins
    public void Paeth_PicksTheNeighbourNearestTheGradient(byte a, byte b, byte c, byte expected) =>
        Assert.Equal(expected, PngFilters.Paeth(a, b, c));

    [Fact]
    public void Filter_ProducesTheResidualsOfEachType()
    {
        byte[] row = [10, 20, 40, 80];
        byte[] previous = [4, 6, 30, 100];
        var residual = new byte[4];

        PngFilters.Filter(0, row, previous, 1, residual);
        Assert.Equal(new byte[] { 10, 20, 40, 80 }, residual);
        PngFilters.Filter(1, row, previous, 1, residual);
        Assert.Equal(new byte[] { 10, 10, 20, 40 }, residual);
        PngFilters.Filter(2, row, previous, 1, residual);
        Assert.Equal(new byte[] { 6, 14, 10, 236 }, residual);
        PngFilters.Filter(3, row, previous, 1, residual);
        Assert.Equal(new byte[] { 8, 12, 15, 10 }, residual);
        PngFilters.Filter(4, row, previous, 1, residual);
        Assert.Equal(new byte[] { 6, 10, 10, 236 }, residual);
    }

    [Fact]
    public void Filter_ReachesBackAWholePixel()
    {
        byte[] row = [10, 20, 13, 25];
        var residual = new byte[4];

        PngFilters.Filter(1, row, new byte[4], 2, residual);

        Assert.Equal(new byte[] { 10, 20, 3, 5 }, residual);
    }

    [Theory]
    [MemberData(nameof(TypesAndUnits))]
    public void Unfilter_UndoesFilter(int type, int unit, int length)
    {
        byte[] row = Bytes(length, seed: type + unit);
        byte[] previous = Bytes(length, seed: 99);
        var residual = new byte[length];

        PngFilters.Filter((byte)type, row, previous, unit, residual);
        PngFilters.Unfilter((byte)type, residual, previous, unit);

        Assert.Equal(row, residual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Unfilter_ANonPositiveUnit_IsRefused(int unit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PngFilters.Unfilter(1, new byte[4], new byte[4], unit));

    [Fact]
    public void Unfilter_APreviousRowShorterThanTheRow_IsRefused() =>
        Assert.Throws<ArgumentException>(() => PngFilters.Unfilter(2, new byte[4], new byte[3], 1));

    public static TheoryData<int, int, int> TypesAndUnits()
    {
        var data = new TheoryData<int, int, int>();
        for (int type = 0; type < PngFilters.Count; type++)
        {
            foreach (int unit in new[] { 1, 2, 3, 4, 6, 8 })
            {
                data.Add(type, unit, 24);
                data.Add(type, unit, 1); // a row shorter than one pixel
                data.Add(type, unit, 0); // an empty row
            }
        }
        return data;
    }

    [Fact]
    public void Unfilter_AnUnknownType_IsMalformed() =>
        Assert.Throws<MalformedFileException>(() => PngFilters.Unfilter(5, new byte[4], new byte[4], 1));

    [Fact]
    public void Filter_AnUnknownType_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PngFilters.Filter(5, new byte[4], new byte[4], 1, new byte[4]));

    [Fact]
    public void FilterBest_PicksTheSmallestResiduals_AndTheLowerTypeOnATie()
    {
        byte[] flat = [7, 7, 7, 7, 7, 7, 7, 7];
        var output = new byte[9];

        // Sub and Paeth both leave one 7; Sub is the lower type.
        PngFilters.FilterBest(flat, new byte[8], 1, output, new byte[8]);

        Assert.Equal(new byte[] { 1, 7, 0, 0, 0, 0, 0, 0, 0 }, output);
    }

    [Fact]
    public void FilterBest_OnAllZeros_KeepsTypeNone()
    {
        var output = new byte[5];
        Array.Fill(output, (byte)0xEE);

        PngFilters.FilterBest(new byte[4], new byte[4], 4, output, new byte[4]);

        Assert.Equal(new byte[5], output);
    }

    [Fact]
    public void FilterBest_PicksUp_WhenTheRowRepeatsTheOneAbove()
    {
        byte[] row = [200, 13, 90, 41, 250, 3];
        var output = new byte[7];

        PngFilters.FilterBest(row, row, 3, output, new byte[6]);

        Assert.Equal(new byte[] { 2, 0, 0, 0, 0, 0, 0 }, output);
    }

    // A residual of 0x80 is -128 as a signed byte, whose absolute value overflows an sbyte.
    [Fact]
    public void FilterBest_ScoresTheMostNegativeResidual()
    {
        var output = new byte[3];

        PngFilters.FilterBest([0x80, 0x80], new byte[2], 2, output, new byte[2]);

        Assert.Equal(new byte[] { 0, 0x80, 0x80 }, output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void FilterBest_OutputUnfiltersBackToTheRow(int unit)
    {
        byte[] row = Bytes(40, seed: unit);
        byte[] previous = Bytes(40, seed: 7);
        var output = new byte[41];

        PngFilters.FilterBest(row, previous, unit, output, new byte[40]);
        byte[] restored = output[1..];
        PngFilters.Unfilter(output[0], restored, previous, unit);

        Assert.InRange(output[0], 0, PngFilters.Count - 1);
        Assert.Equal(row, restored);
    }
}
