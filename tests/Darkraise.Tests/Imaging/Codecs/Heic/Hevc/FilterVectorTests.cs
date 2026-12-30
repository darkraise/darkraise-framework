using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// deblock-luma.json, deblock-chroma.json and sao.json: HM-18.0's xEdgeFilterLuma decisions with xPelFilterLuma,
// xEdgeFilterChroma's QP and tc derivation with xPelFilterChroma, and offsetBlock, at depths 8 and 10. Each deblocking
// vector is four lines across a vertical edge; the tests also run it transposed, across a horizontal edge. SAO runs at
// every width.
public sealed class FilterVectorTests
{
    public static TheoryData<int> LumaCases => HevcVectors.Indexes("deblock-luma");

    public static TheoryData<int> ChromaCases => HevcVectors.Indexes("deblock-chroma");

    public static TheoryData<int> SaoCases => HevcVectors.Indexes("sao");

    [Theory]
    [MemberData(nameof(LumaCases))]
    public void Luma_edge_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("deblock-luma")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int depth = input.GetProperty("depth").GetInt32();
        int qp = (input.GetProperty("qpP").GetInt32() + input.GetProperty("qpQ").GetInt32() + 1) >> 1;
        int beta = HevcDeblocking.Beta(qp, input.GetProperty("betaOffsetDiv2").GetInt32(), depth);
        int tc = HevcDeblocking.Tc(qp, input.GetProperty("bs").GetInt32(), input.GetProperty("tcOffsetDiv2").GetInt32(), depth);
        Assert.Equal(output.GetProperty("beta").GetInt32(), beta);
        Assert.Equal(output.GetProperty("tc").GetInt32(), tc);

        bool noP = input.GetProperty("noFilterP").GetInt32() != 0;
        bool noQ = input.GetProperty("noFilterQ").GetInt32() != 0;
        int[] expected = HevcVectors.Int16s(output.GetProperty("samples"));
        foreach (bool transposed in (bool[])[false, true])
        {
            ushort[] samples = Samples(HevcVectors.Int16s(input.GetProperty("samples")), 8, transposed);
            HevcLumaEdge edge = transposed
                ? HevcDeblocking.FilterLuma(samples, 4 * 4, 4, 1, beta, tc, noP, noQ, depth)
                : HevcDeblocking.FilterLuma(samples, 4, 1, 8, beta, tc, noP, noQ, depth);

            Assert.Equal(output.GetProperty("decision").GetInt32(), edge.Decision);
            Assert.Equal(output.GetProperty("filterP").GetInt32() != 0, edge.FilterP);
            Assert.Equal(output.GetProperty("filterQ").GetInt32() != 0, edge.FilterQ);
            Assert.Equal(expected, Values(samples, transposed));
        }
    }

    [Theory]
    [MemberData(nameof(ChromaCases))]
    public void Chroma_edge_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("deblock-chroma")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int depth = input.GetProperty("depth").GetInt32();
        int qp = (input.GetProperty("qpP").GetInt32() + input.GetProperty("qpQ").GetInt32() + 1) >> 1;
        int qpC = HevcDeblocking.ChromaQp(qp + input.GetProperty("chromaQpOffset").GetInt32());
        int tc = HevcDeblocking.Tc(qpC, 2, input.GetProperty("tcOffsetDiv2").GetInt32(), depth);
        Assert.Equal(output.GetProperty("qpC").GetInt32(), qpC);
        Assert.Equal(output.GetProperty("tc").GetInt32(), tc);

        bool noP = input.GetProperty("noFilterP").GetInt32() != 0;
        bool noQ = input.GetProperty("noFilterQ").GetInt32() != 0;
        int[] expected = HevcVectors.Int16s(output.GetProperty("samples"));
        foreach (bool transposed in (bool[])[false, true])
        {
            ushort[] samples = Samples(HevcVectors.Int16s(input.GetProperty("samples")), 4, transposed);
            if (transposed)
                HevcDeblocking.FilterChroma(samples, 2 * 4, 4, 1, 4, tc, noP, noQ, depth);
            else
                HevcDeblocking.FilterChroma(samples, 2, 1, 4, 4, tc, noP, noQ, depth);

            Assert.Equal(expected, Values(samples, transposed));
        }
    }

    [Theory]
    [MemberData(nameof(SaoCases))]
    public void Sao_block_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("sao")[index];
        JsonElement input = vector.GetProperty("in");
        int width = input.GetProperty("width").GetInt32();
        int height = input.GetProperty("height").GetInt32();
        int stride = width + 2;
        ushort[] source = [.. HevcVectors.Int16s(input.GetProperty("samples")).Select(v => (ushort)v)];
        int[] offsets = [.. input.GetProperty("offsets").EnumerateArray().Select(v => v.GetInt32())];
        bool[] flags = [.. input.GetProperty("available").EnumerateArray().Select(v => v.GetInt32() != 0)];
        var available = HevcSaoNeighbours.None;
        for (int i = 0; i < flags.Length; i++)
        {
            if (flags[i])
                available |= (HevcSaoNeighbours)(1 << i);
        }

        int[] expected = HevcVectors.Int16s(vector.GetProperty("out").GetProperty("samples"));
        foreach (SimdWidth simd in HevcVectors.Widths)
        {
            ushort[] result = (ushort[])source.Clone();
            using (HevcSimd.Force(simd))
            {
                HevcSaoFilter.OffsetBlock(
                    input.GetProperty("depth").GetInt32(),
                    input.GetProperty("type").GetInt32(),
                    offsets,
                    source,
                    stride + 1,
                    result,
                    stride + 1,
                    stride,
                    width,
                    height,
                    available
                );
            }

            int[] inner = new int[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    inner[(y * width) + x] = result[((y + 1) * stride) + x + 1];
            }

            Assert.True(expected.AsSpan().SequenceEqual(inner), $"the {simd} path differs from HM");
            for (int x = 0; x < stride; x++)
            {
                Assert.Equal(source[x], result[x]);
                Assert.Equal(source[((height + 1) * stride) + x], result[((height + 1) * stride) + x]);
            }
        }
    }

    [Fact]
    public void Luma_vectors_cover_every_decision_and_exemption_at_both_depths()
    {
        var seen = HevcVectors
            .Load("deblock-luma")
            .Select(v =>
                (
                    v.GetProperty("in").GetProperty("depth").GetInt32(),
                    v.GetProperty("in").GetProperty("bs").GetInt32(),
                    v.GetProperty("out").GetProperty("decision").GetInt32()
                )
            )
            .ToHashSet();
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int bs in (int[])[1, 2])
            {
                foreach (int decision in (int[])[0, 1, 2])
                    Assert.Contains((depth, bs, decision), seen);
            }
        }

        IReadOnlyList<JsonElement> vectors = HevcVectors.Load("deblock-luma");
        Assert.Contains(vectors, v => Weak(v) && v.GetProperty("in").GetProperty("noFilterP").GetInt32() != 0);
        Assert.Contains(vectors, v => Weak(v) && v.GetProperty("in").GetProperty("noFilterQ").GetInt32() != 0);
        Assert.Contains(vectors, v => Weak(v) && v.GetProperty("out").GetProperty("filterP").GetInt32() == 0);
        Assert.Contains(vectors, v => Weak(v) && v.GetProperty("out").GetProperty("filterQ").GetInt32() == 0);

        static bool Weak(JsonElement v) => v.GetProperty("out").GetProperty("decision").GetInt32() == 1;
    }

    [Fact]
    public void Chroma_vectors_cover_the_qp_mapping_and_exemptions()
    {
        IReadOnlyList<JsonElement> vectors = HevcVectors.Load("deblock-chroma");
        int[] qpC = [.. vectors.Select(v => v.GetProperty("out").GetProperty("qpC").GetInt32())];
        Assert.Contains(qpC, q => q < 0);
        Assert.Contains(qpC, q => q is >= 30 and <= 37);
        Assert.Contains(qpC, q => q > 43);
        Assert.Contains(vectors, v => v.GetProperty("in").GetProperty("noFilterP").GetInt32() != 0);
        Assert.Contains(vectors, v => v.GetProperty("in").GetProperty("noFilterQ").GetInt32() != 0);
    }

    [Fact]
    public void Sao_vectors_cover_every_type_and_depth_with_missing_neighbours()
    {
        IReadOnlyList<JsonElement> vectors = HevcVectors.Load("sao");
        var seen = vectors
            .Select(v => v.GetProperty("in"))
            .Select(i => (i.GetProperty("type").GetInt32(), i.GetProperty("depth").GetInt32()))
            .ToHashSet();
        for (int type = 0; type <= 4; type++)
        {
            Assert.Contains((type, 8), seen);
            Assert.Contains((type, 10), seen);
        }

        for (int neighbour = 0; neighbour < 8; neighbour++)
        {
            Assert.Contains(
                vectors,
                v =>
                    v.GetProperty("in").GetProperty("type").GetInt32() < 4
                    && v.GetProperty("in").GetProperty("available")[neighbour].GetInt32() == 0
            );
        }
    }

    // Table 8-12 (tC' and beta') ends, and its use at higher depths: beta' and tC' scale by 1 << (BitDepth - 8).
    [Theory]
    [InlineData(15, 0, 8, 0)]
    [InlineData(16, 0, 8, 6)]
    [InlineData(51, 0, 8, 64)]
    [InlineData(51, 6, 8, 64)]
    [InlineData(28, 0, 10, 72)]
    [InlineData(-6, -6, 10, 0)]
    public void Beta_follows_table_8_12(int qp, int offsetDiv2, int depth, int expected) =>
        Assert.Equal(expected, HevcDeblocking.Beta(qp, offsetDiv2, depth));

    [Theory]
    [InlineData(17, 1, 0, 8, 0)]
    [InlineData(18, 1, 0, 8, 1)]
    [InlineData(16, 2, 0, 8, 1)]
    [InlineData(51, 2, 0, 8, 24)]
    [InlineData(51, 2, 6, 8, 24)]
    [InlineData(37, 1, 0, 10, 16)]
    public void Tc_follows_table_8_12(int qp, int bs, int offsetDiv2, int depth, int expected) =>
        Assert.Equal(expected, HevcDeblocking.Tc(qp, bs, offsetDiv2, depth));

    // Table 8-10 for 4:2:0: QpC equals qPi below 30 (negative values included), qPi - 6 above 43.
    [Theory]
    [InlineData(-12, -12)]
    [InlineData(29, 29)]
    [InlineData(30, 29)]
    [InlineData(34, 33)]
    [InlineData(35, 33)]
    [InlineData(43, 37)]
    [InlineData(44, 38)]
    [InlineData(57, 51)]
    [InlineData(63, 57)]
    public void Chroma_qp_follows_table_8_10(int qPi, int expected) => Assert.Equal(expected, HevcDeblocking.ChromaQp(qPi));

    // A vector's lines (one after another, length samples each), or transposed so that each line is a column of a block
    // four samples wide; Values reads them back in the vector's order.
    private static ushort[] Samples(int[] values, int length, bool transposed) =>
        [.. (transposed ? Transpose(values, length) : values).Select(v => (ushort)v)];

    private static int[] Values(ushort[] samples, bool transposed)
    {
        int[] values = [.. samples.Select(v => (int)v)];
        return transposed ? Transpose(values, 4) : values;
    }

    private static int[] Transpose(int[] values, int columns)
    {
        int rows = values.Length / columns;
        int[] result = new int[values.Length];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
                result[(column * rows) + row] = values[(row * columns) + column];
        }

        return result;
    }
}
