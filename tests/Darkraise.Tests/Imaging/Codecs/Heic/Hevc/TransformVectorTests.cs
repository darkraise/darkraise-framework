using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// transform.json: HM's xITrMxN (both inverse passes) for the DCT at 4 to 32 and the 4x4 DST, at depths 8 and 10, on
// single coefficients, sparse low-frequency blocks, dense blocks and blocks at the 16-bit extremes.
public sealed class TransformVectorTests
{
    public static TheoryData<int> TransformCases => HevcVectors.Indexes("transform");

    [Theory]
    [MemberData(nameof(TransformCases))]
    public void Inverse_transform_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("transform")[index];
        JsonElement input = vector.GetProperty("in");
        int size = input.GetProperty("size").GetInt32();
        int[] coefficients = HevcVectors.Int16s(input.GetProperty("coefficients"));
        int[] residual = new int[size * size];

        HevcInverseTransform.Inverse(
            coefficients,
            residual,
            int.Log2(size),
            input.GetProperty("dst").GetInt32() == 1,
            input.GetProperty("depth").GetInt32()
        );

        Assert.Equal(HevcVectors.Int16s(vector.GetProperty("out").GetProperty("residual")), residual);
    }

    [Fact]
    public void Transform_vectors_cover_every_size_kind_and_depth()
    {
        var seen = HevcVectors
            .Load("transform")
            .Select(v => v.GetProperty("in"))
            .Select(i => (i.GetProperty("size").GetInt32(), i.GetProperty("dst").GetInt32(), i.GetProperty("depth").GetInt32()))
            .ToHashSet();
        foreach (int depth in (int[])[8, 10])
        {
            Assert.Contains((4, 1, depth), seen);
            foreach (int size in (int[])[4, 8, 16, 32])
                Assert.Contains((size, 0, depth), seen);
        }
    }

    // 8.6.4.2 for transform_skip_flag: r = d << 7, then (r + (1 << (bdShift - 1))) >> bdShift with bdShift = 20 - depth.
    [Theory]
    [InlineData(8, 0, 0)]
    [InlineData(8, 16, 1)]
    [InlineData(8, 15, 0)]
    [InlineData(8, -16, 0)]
    [InlineData(8, -17, -1)]
    [InlineData(8, 32767, 1024)]
    [InlineData(8, -32768, -1024)]
    [InlineData(10, 4, 1)]
    [InlineData(10, 3, 0)]
    [InlineData(10, -5, -1)]
    [InlineData(10, 32767, 4096)]
    public void Transform_skip_scales_as_the_standard(int depth, int coefficient, int expected)
    {
        int[] coefficients = new int[16];
        Array.Fill(coefficients, coefficient);
        int[] residual = new int[16];

        HevcInverseTransform.TransformSkip(coefficients, residual, 2, depth);

        int bdShift = 20 - depth;
        int standard = ((coefficient << 7) + (1 << (bdShift - 1))) >> bdShift;
        Assert.Equal(standard, expected);
        Assert.All(residual, r => Assert.Equal(expected, r));
    }
}
