using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// transform.json: HM's xITrMxN (both inverse passes) for the DCT at 4 to 32 and the 4x4 DST, at depths 8 and 10, on
// single coefficients, sparse low-frequency blocks, dense blocks and blocks at the 16-bit extremes, each at the scalar,
// 128-bit and 256-bit widths.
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
        int[] expected = HevcVectors.Int16s(vector.GetProperty("out").GetProperty("residual"));
        foreach (SimdWidth width in HevcVectors.Widths)
        {
            int[] residual = new int[size * size];
            using (HevcSimd.Force(width))
            {
                HevcInverseTransform.Inverse(
                    coefficients,
                    residual,
                    int.Log2(size),
                    input.GetProperty("dst").GetInt32() == 1,
                    input.GetProperty("depth").GetInt32()
                );
            }

            Assert.True(expected.AsSpan().SequenceEqual(residual), $"the {width} path differs from HM");
        }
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

    public static TheoryData<int> DequantCases => HevcVectors.Indexes("dequant");

    // dequant.json: HM's xDeQuantBlock with scaling lists off, the default lists and random explicit lists (HM's
    // stored raster 4x4 or 8x8 matrix and the DC value), every size, depths 8 and 10, QPs 0 to 51 + QpBdOffset.
    [Theory]
    [MemberData(nameof(DequantCases))]
    public void Dequantization_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("dequant")[index];
        JsonElement input = vector.GetProperty("in");
        int log2Size = input.GetProperty("log2Size").GetInt32();
        int sizeId = log2Size - 2;
        int mode = input.GetProperty("scaling").GetInt32();
        int[] matrix = [.. input.GetProperty("matrix").EnumerateArray().Select(e => e.GetInt32())];
        if (mode == 1)
            Assert.Equal(HevcScalingFactors.DefaultMatrix(sizeId, input.GetProperty("listId").GetInt32()).ToArray(), matrix);
        int[] factors = mode == 0 ? [] : HevcScalingFactors.Expand(matrix, input.GetProperty("dc").GetInt32(), sizeId);
        int[] coefficients = new int[1 << (2 * log2Size)];

        HevcDequantizer.Dequantize(
            HevcVectors.Int16s(input.GetProperty("levels")),
            coefficients,
            log2Size,
            input.GetProperty("depth").GetInt32(),
            input.GetProperty("qp").GetInt32(),
            factors
        );

        Assert.Equal(HevcVectors.Int16s(vector.GetProperty("out").GetProperty("coefficients")), coefficients);
    }

    [Fact]
    public void Dequant_vectors_cover_every_size_mode_and_depth()
    {
        var seen = HevcVectors
            .Load("dequant")
            .Select(v => v.GetProperty("in"))
            .Select(i =>
                (i.GetProperty("log2Size").GetInt32(), i.GetProperty("scaling").GetInt32(), i.GetProperty("depth").GetInt32())
            )
            .ToHashSet();
        for (int log2Size = 2; log2Size <= 5; log2Size++)
        {
            for (int mode = 0; mode < 3; mode++)
            {
                Assert.Contains((log2Size, mode, 8), seen);
                Assert.Contains((log2Size, mode, 10), seen);
            }
        }
    }

    // Table 7-6 in coded (up-right diagonal) order, placed through the scan, is HM's raster table.
    [Fact]
    public void Default_lists_are_table_7_6_in_raster_order()
    {
        int[] intra =
        [
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            17,
            16,
            17,
            16,
            17,
            18,
            17,
            18,
            18,
            17,
            18,
            21,
            19,
            20,
            21,
            20,
            19,
            21,
            24,
            22,
            22,
            24,
            24,
            22,
            22,
            24,
            25,
            25,
            27,
            30,
            27,
            25,
            25,
            29,
            31,
            35,
            35,
            31,
            29,
            36,
            41,
            44,
            41,
            36,
            47,
            54,
            54,
            47,
            65,
            70,
            65,
            88,
            88,
            115,
        ];
        int[] inter =
        [
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            16,
            17,
            17,
            17,
            17,
            17,
            18,
            18,
            18,
            18,
            18,
            18,
            20,
            20,
            20,
            20,
            20,
            20,
            20,
            24,
            24,
            24,
            24,
            24,
            24,
            24,
            24,
            25,
            25,
            25,
            25,
            25,
            25,
            25,
            28,
            28,
            28,
            28,
            28,
            28,
            33,
            33,
            33,
            33,
            33,
            41,
            41,
            41,
            41,
            54,
            54,
            54,
            71,
            71,
            91,
        ];
        ReadOnlySpan<byte> scan = HevcScan.Diagonal(8);
        int[] intraRaster = new int[64];
        int[] interRaster = new int[64];
        for (int i = 0; i < 64; i++)
        {
            intraRaster[scan[i]] = intra[i];
            interRaster[scan[i]] = inter[i];
        }

        for (int sizeId = 1; sizeId < 4; sizeId++)
        {
            Assert.Equal(intraRaster, HevcScalingFactors.DefaultMatrix(sizeId, 0).ToArray());
            Assert.Equal(interRaster, HevcScalingFactors.DefaultMatrix(sizeId, 3).ToArray());
        }

        Assert.All(HevcScalingFactors.DefaultMatrix(0, 0).ToArray(), v => Assert.Equal(16, v));
    }

    [Fact]
    public void Inferred_lists_expand_with_dc_16()
    {
        HevcScalingFactors factors = HevcScalingFactors.Create(
            Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream.HevcScalingList.Default()
        );
        ReadOnlySpan<int> intra32 = factors.Factors(3, 0);
        Assert.Equal(1024, intra32.Length);
        Assert.Equal(16, intra32[0]);
        Assert.Equal(115, intra32[1023]);
        Assert.Equal(HevcScalingFactors.DefaultMatrix(3, 0)[1], intra32[4]);
        Assert.Equal(91, factors.Factors(2, 5)[255]);
        Assert.Throws<InvalidOperationException>(() => factors.Factors(3, 1).Length);
    }

    // 7.4.5: a list that predicts from another one is that list, also where that is a default one.
    [Fact]
    public void A_list_predicted_from_a_default_list_is_that_default_list()
    {
        // All 20 lists are inferred, but the fourth of the 8x8 ones, for inter blocks, is the one before it, for intra blocks.
        const string Inferred = "01";
        string bits = string.Concat(Enumerable.Range(0, 20).Select(list => list == 9 ? "0010" : Inferred)) + "1";
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
        byte[] data = [.. bits.Chunk(8).Select(part => Convert.ToByte(new string(part), 2))];
        var reader = new Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream.HevcBitReader(data, null);

        HevcScalingFactors factors = HevcScalingFactors.Create(
            Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream.HevcScalingList.Read(ref reader)
        );

        Assert.Equal(HevcScalingFactors.DefaultMatrix(1, 2), factors.Factors(1, 3));
        Assert.Equal(HevcScalingFactors.DefaultMatrix(1, 4), factors.Factors(1, 4));
    }

    // 6.5.3's 4x4 up-right diagonal scan, as raster indexes.
    [Fact]
    public void Diagonal_scan_runs_up_right()
    {
        Assert.Equal([0, 4, 1, 8, 5, 2, 12, 9, 6, 3, 13, 10, 7, 14, 11, 15], HevcScan.Diagonal(4).ToArray());
        Assert.Equal([0, 2, 1, 3], HevcScan.Diagonal(2).ToArray());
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
