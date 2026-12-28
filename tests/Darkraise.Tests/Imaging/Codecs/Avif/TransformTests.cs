using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// fwd-txfm.json and inv-txfm.json: libaom's av1_fwd_txfm2d_<size>_c and av1_inv_txfm2d_add_<size>_c (and the 4x4
// Walsh-Hadamard pair) over every size, every intra type and depths 8, 10 and 12, on residuals and predictions the
// harness's xorshift draws; scan.json: the scans and base-level context offsets of every size.
public sealed class TransformTests
{
    public static TheoryData<int> ForwardCases => Av1Vectors.Indexes("fwd-txfm");

    public static TheoryData<int> InverseCases => Av1Vectors.Indexes("inv-txfm");

    public static TheoryData<int> ScanCases => Av1Vectors.Indexes("scan");

    [Theory]
    [MemberData(nameof(ForwardCases))]
    public void Forward_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("fwd-txfm")[index];
        JsonElement input = vector.GetProperty("in");
        var size = (TxSize)input.GetProperty("size").GetInt32();
        var type = (TxType)input.GetProperty("type").GetInt32();
        int depth = input.GetProperty("depth").GetInt32();
        int stride = input.GetProperty("stride").GetInt32();
        int w = TxSizes.Width(size);
        int h = TxSizes.Height(size);

        var random = new VectorRandom(input.GetProperty("seed").GetUInt64());
        short[] residual = Residual(random, w, h, stride, depth, input.GetProperty("pattern").GetInt32());
        int[] coeffs = new int[TxSizes.CodedArea(size)];
        if (input.GetProperty("wht").GetInt32() == 1)
            ForwardTransform.Wht(residual, stride, coeffs);
        else
            ForwardTransform.Apply(residual, stride, coeffs, size, type, depth);

        ulong hash = Fnv.Offset;
        foreach (int value in coeffs)
            hash = Fnv.Add(hash, (uint)value, 4);
        JsonElement output = vector.GetProperty("out");
        Assert.Equal(Ints(output.GetProperty("head")), coeffs[..8]);
        Assert.Equal(output.GetProperty("fnv").GetString(), hash.ToString("x16", CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(InverseCases))]
    public void Inverse_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("inv-txfm")[index];
        JsonElement input = vector.GetProperty("in");
        var size = (TxSize)input.GetProperty("size").GetInt32();
        var type = (TxType)input.GetProperty("type").GetInt32();
        int depth = input.GetProperty("depth").GetInt32();
        int stride = input.GetProperty("stride").GetInt32();
        int dcQ = input.GetProperty("dc_q").GetInt32();
        int acQ = input.GetProperty("ac_q").GetInt32();
        int shift = input.GetProperty("shift").GetInt32();
        int eob = input.GetProperty("eob").GetInt32();
        int[] levels = Ints(input.GetProperty("levels"));
        int w = TxSizes.Width(size);
        int h = TxSizes.Height(size);

        // decodetxb.c's dequantisation, as the harness applies it.
        ReadOnlySpan<short> scan = TxSizes.Scan(size, type);
        int[] dqcoeffs = new int[TxSizes.CodedArea(size)];
        int maximum = (1 << (7 + depth)) - 1;
        int minimum = -(1 << (7 + depth));
        for (int j = 0; j < eob; j++)
        {
            int pos = scan[j];
            int level = Math.Abs(levels[j]) & 0xFFFFF;
            int dq = (int)((long)level * (pos == 0 ? dcQ : acQ) & 0xFFFFFF) >> shift;
            dqcoeffs[pos] = Math.Clamp(levels[j] < 0 ? -dq : dq, minimum, maximum);
        }

        var random = new VectorRandom(input.GetProperty("dest_seed").GetUInt64());
        ushort[] dest = Prediction(random, w, h, stride, depth, input.GetProperty("pattern").GetInt32());
        if (input.GetProperty("wht").GetInt32() == 1)
            InverseTransform.WhtAddTo(dqcoeffs, dest, stride, depth, eob);
        else
            InverseTransform.AddTo(dqcoeffs, dest, stride, size, type, depth, eob);

        ulong hash = Fnv.Offset;
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                hash = Fnv.Add(hash, dest[r * stride + c], 2);
        }

        JsonElement output = vector.GetProperty("out");
        int[] head = [.. dest.AsSpan(0, Math.Min(8, w)).ToArray().Select(v => (int)v)];
        Assert.Equal(Ints(output.GetProperty("head")), head);
        Assert.Equal(output.GetProperty("fnv").GetString(), hash.ToString("x16", CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(ScanCases))]
    public void Scans_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("scan")[index];
        var size = (TxSize)vector.GetProperty("in").GetProperty("size").GetInt32();
        JsonElement output = vector.GetProperty("out");
        int[] kinds = Ints(output.GetProperty("kinds"));
        string[] names = ["default", "mrow", "mcol"];
        for (int t = 0; t < kinds.Length; t++)
        {
            int[] expected = Ints(output.GetProperty(names[kinds[t]]));
            int[] actual = [.. TxSizes.Scan(size, (TxType)t).ToArray().Select(v => (int)v)];
            Assert.Equal(expected, actual);
        }

        int[] offsets = [.. TxSizes.NzMapContextOffset(size).ToArray().Select(v => (int)v)];
        Assert.Equal(Ints(output.GetProperty("nz_map_ctx_offset")), offsets);
    }

    [Fact]
    public void An_empty_block_is_left_as_predicted()
    {
        ushort[] dest = [.. Enumerable.Range(0, 64).Select(i => (ushort)i)];
        ushort[] before = [.. dest];
        InverseTransform.AddTo(new int[64], dest, 8, TxSize.Tx8x8, TxType.DctDct, 8, 0);
        InverseTransform.WhtAddTo(new int[16], dest, 8, 8, 0);
        Assert.Equal(before, dest);
    }

    [Theory]
    [InlineData("FlipAdstDct")]
    [InlineData("DctFlipAdst")]
    [InlineData("FlipAdstFlipAdst")]
    [InlineData("AdstFlipAdst")]
    [InlineData("FlipAdstAdst")]
    [InlineData("VFlipAdst")]
    [InlineData("HFlipAdst")]
    public void Flipped_types_undo_their_inverse(string name)
    {
        TxType type = Enum.Parse<TxType>(name);
        Assert.False(TxSizes.Allows(TxSizes.IntraSet(TxSize.Tx8x8), type));
        var random = new Random(6);
        short[] differences = [.. Enumerable.Range(0, 64).Select(_ => (short)random.Next(-100, 101))];
        var values = new int[64];
        ForwardTransform.Apply(differences, 8, values, TxSize.Tx8x8, type, 8);
        var samples = new ushort[64];
        Array.Fill(samples, (ushort)128);
        InverseTransform.AddTo(values, samples, 8, TxSize.Tx8x8, type, 8, 64);
        for (int i = 0; i < 64; i++)
            Assert.InRange(samples[i] - 128 - differences[i], -1, 1);
    }

    // get_flip_cfg: an inverse flipped ADST is the unflipped type's output mirrored down the columns, along the rows,
    // or both.
    [Theory]
    [InlineData("FlipAdstDct", "AdstDct", true, false)]
    [InlineData("DctFlipAdst", "DctAdst", false, true)]
    [InlineData("FlipAdstFlipAdst", "AdstAdst", true, true)]
    [InlineData("AdstFlipAdst", "AdstAdst", false, true)]
    [InlineData("FlipAdstAdst", "AdstAdst", true, false)]
    [InlineData("VFlipAdst", "VAdst", true, false)]
    [InlineData("HFlipAdst", "HAdst", false, true)]
    public void Inverse_flipped_types_mirror_the_unflipped_output(string flipped, string plain, bool upDown, bool leftRight)
    {
        const int Side = 8;
        int[] coefficients = [.. Enumerable.Range(0, Side * Side).Select(i => (i * 37 % 23) - 11)];
        var flippedOut = new ushort[Side * Side];
        var plainOut = new ushort[Side * Side];
        Array.Fill(flippedOut, (ushort)512);
        Array.Fill(plainOut, (ushort)512);
        InverseTransform.AddTo(coefficients, flippedOut, Side, TxSize.Tx8x8, Enum.Parse<TxType>(flipped), 10, Side * Side);
        InverseTransform.AddTo(coefficients, plainOut, Side, TxSize.Tx8x8, Enum.Parse<TxType>(plain), 10, Side * Side);
        for (int r = 0; r < Side; r++)
        {
            for (int c = 0; c < Side; c++)
            {
                int mirrored = (upDown ? Side - 1 - r : r) * Side + (leftRight ? Side - 1 - c : c);
                Assert.Equal(plainOut[mirrored], flippedOut[r * Side + c]);
            }
        }
    }

    // residual_block: patterns 0 to 3 are extremes (all +max, all -max, a checkerboard, random signs), 4 to 7 uniform.
    internal static short[] Residual(VectorRandom random, int w, int h, int stride, int depth, int pattern)
    {
        int max = (1 << depth) - 1;
        var residual = new short[h * stride];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                int v = pattern switch
                {
                    0 => max,
                    1 => -max,
                    2 => ((r + c) & 1) != 0 ? max : -max,
                    3 => random.Next(2) != 0 ? max : -max,
                    _ => (int)random.Next(2u * (uint)max + 1) - max,
                };
                residual[r * stride + c] = (short)v;
            }
        }

        return residual;
    }

    // prediction_block: pattern 0 all zero, 1 all max, otherwise uniform.
    private static ushort[] Prediction(VectorRandom random, int w, int h, int stride, int depth, int pattern)
    {
        int max = (1 << depth) - 1;
        var prediction = new ushort[h * stride];
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
            {
                prediction[r * stride + c] = (ushort)(
                    pattern switch
                    {
                        0 => 0,
                        1 => max,
                        _ => (int)random.Next((uint)max + 1),
                    }
                );
            }
        }

        return prediction;
    }

    private static int[] Ints(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetInt32())];

    // av1_vectors.c's seed and next: a xorshift64 seeded by a golden-ratio multiply.
    internal sealed class VectorRandom(ulong seed)
    {
        private ulong _state = unchecked(seed * 0x9E3779B97F4A7C15UL + 1);

        internal uint Next(uint bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return (uint)((_state >> 11) % bound);
        }
    }

    internal static class Fnv
    {
        internal const ulong Offset = 0xcbf29ce484222325UL;

        internal static ulong Add(ulong hash, uint value, int bytes)
        {
            for (int i = 0; i < bytes; i++)
            {
                hash ^= (value >> (8 * i)) & 0xFF;
                hash = unchecked(hash * 0x100000001b3UL);
            }

            return hash;
        }
    }
}
