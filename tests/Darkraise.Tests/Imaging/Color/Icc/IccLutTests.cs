using Darkraise.Imaging.Color.Icc;
using Xunit;

namespace Darkraise.Imaging.Tests.Color.Icc;

public sealed class IccLutTests
{
    // A curv table has no entry cap, so a domain over 32,767 times a word must not overflow into a negative cell.
    [Theory]
    [InlineData(40_001)]
    [InlineData(65_536)]
    [InlineData(200_001)]
    public void A_long_sampled_curve_interpolates_without_overflow(int entries)
    {
        var table = new ushort[entries];
        for (int i = 0; i < entries; i++)
            table[i] = (ushort)((long)i * 65535 / (entries - 1));
        foreach (int word in new[] { 1, 0x7FFF, 0x8000, 0xC000, 0xFFFE })
        {
            int got = IccWords.Lerp(table, word);
            Assert.InRange(got, word - 2, word + 2);
        }
    }

    [Fact]
    public void Interpolation_returns_the_nodes_and_a_hand_computed_point()
    {
        var linear3 = OfGrid(3, Grid(3, n => n[0] + (2 * n[1]) + (4 * n[2])));
        Span<float> one = stackalloc float[1];
        for (int node = 0; node < 8; node++)
        {
            float r = node >> 2,
                g = (node >> 1) & 1,
                b = node & 1;
            linear3.Interpolate([r, g, b], one);
            Assert.Equal(r + (2 * g) + (4 * b), one[0] * Full, tolerance: 0.001f);
        }
        linear3.Interpolate([0.5f, 0.25f, 0.75f], one);
        Assert.Equal(4.0f, one[0] * Full, tolerance: 0.001f);

        var linear4 = OfGrid(4, Grid(4, n => n[0] + (2 * n[1]) + (4 * n[2]) + (8 * n[3])));
        linear4.Interpolate([0.5f, 0.25f, 0.75f, 0.5f], one);
        Assert.Equal(8.0f, one[0] * Full, tolerance: 0.001f);

        // Trilinear interpolation would give 0.5 * 0.25 * 0.75 = 0.09375.
        var corner3 = OfGrid(3, Grid(3, n => n[0] * n[1] * n[2]));
        corner3.Interpolate([0.5f, 0.25f, 0.75f], one);
        Assert.Equal(0.25f, one[0] * Full, tolerance: 0.001f);

        // LittleCMS's order for four inputs: linear along the first, tetrahedral in the other three (0.25 * 0.5).
        // Tetrahedral in the first three and linear along the fourth would give 0.25 * 0.75 = 0.1875.
        var corner4 = OfGrid(4, Grid(4, n => n[0] * n[1] * n[2] * n[3]));
        corner4.Interpolate([0.5f, 0.5f, 0.25f, 0.75f], one);
        Assert.Equal(0.125f, one[0] * Full, tolerance: 0.001f);
    }

    private static IccLut OfGrid(int inputs, ushort[] table)
    {
        var points = new int[inputs];
        Array.Fill(points, 2);
        return new IccLut(isLut16: false, [new IccGrid(points, 1, table, trilinear: false)]);
    }

    // The largest value the grids below hold, stored as the word 65535.
    private const float Full = 15f;

    // A two-point grid in ICC order (the first input varies slowest), one output per node.
    private static ushort[] Grid(int inputs, Func<int[], float> value)
    {
        var table = new ushort[1 << inputs];
        var node = new int[inputs];
        for (int index = 0; index < table.Length; index++)
        {
            for (int i = 0; i < inputs; i++)
                node[i] = (index >> (inputs - 1 - i)) & 1;
            table[index] = (ushort)MathF.Round(value(node) * 65535f / Full);
        }
        return table;
    }
}
