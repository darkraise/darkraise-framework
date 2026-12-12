using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Avif.TransformTests;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// costs.json: libaom's av1_fill_mode_rates and av1_fill_coeff_costs over the default CDFs of four qindex values;
// dist.json: its SSE, variance, Hadamard SATD and block error on seeded blocks at every size and depth.
public sealed class IntraSearchTests
{
    public static TheoryData<int> CostCases => Av1Vectors.Indexes("costs");

    public static TheoryData<int> DistCases => Av1Vectors.Indexes("dist");

    [Theory]
    [MemberData(nameof(CostCases))]
    public void Costs_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("costs")[index];
        JsonElement output = vector.GetProperty("out");
        FrameContext fc = DefaultCdfs.Create(vector.GetProperty("in").GetProperty("qindex").GetInt32());

        ModeCosts mode = CostTables.FillModeRates(fc);
        CoefficientCosts coeff = CostTables.FillCoeffCosts(fc);

        Assert.Equal(Ints(output, "partition"), mode.Partition);
        Assert.Equal(Ints(output, "skip_txfm"), mode.SkipTxfm);
        Assert.Equal(Ints(output, "y_mode"), mode.YMode);
        Assert.Equal(Ints(output, "uv_mode"), mode.UvMode);
        Assert.Equal(Ints(output, "filter_intra_mode"), mode.FilterIntraMode);
        Assert.Equal(Ints(output, "filter_intra"), mode.FilterIntra);
        Assert.Equal(Ints(output, "cfl"), mode.Cfl);
        Assert.Equal(Ints(output, "tx_size"), mode.TxSize);
        Assert.Equal(Ints(output, "intra_tx_type"), mode.IntraTxType);
        Assert.Equal(Ints(output, "angle_delta"), mode.AngleDelta);
        JsonElement[] contexts = [.. output.GetProperty("coeff").EnumerateArray()];
        for (int i = 0; i < contexts.Length; i++)
        {
            TxbCosts costs = coeff.ForContext(i / 2, i % 2, 0);
            Assert.Equal(Ints(contexts[i], "txb_skip"), costs.TxbSkip);
            Assert.Equal(Ints(contexts[i], "base_eob"), costs.BaseEob);
            Assert.Equal(Ints(contexts[i], "base"), costs.Base);
            Assert.Equal(Ints(contexts[i], "eob_extra"), costs.EobExtra);
            Assert.Equal(Ints(contexts[i], "dc_sign"), costs.DcSign);
            Assert.Equal(Ints(contexts[i], "lps"), costs.Lps);
        }

        JsonElement[] groups = [.. output.GetProperty("eob").EnumerateArray()];
        for (int i = 0; i < groups.Length; i++)
            Assert.Equal(Ints(groups[i], "eob"), coeff.EobCosts(i / 2, i % 2));
        Assert.Same(coeff.For(TxSize.Tx16x32, 1), coeff.For(TxSize.Tx16x32, 1));
        Assert.Equal(Ints(groups[5 * 2 + 1], "eob"), coeff.For(TxSize.Tx16x32, 1).Eob);
        Assert.Equal(Ints(contexts[3 * 2 + 1], "lps"), coeff.For(TxSize.Tx16x32, 1).Lps);
    }

    [Theory]
    [MemberData(nameof(DistCases))]
    public void Distortion_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("dist")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        var random = new VectorRandom(input.GetProperty("seed").GetUInt64());
        int depth = input.GetProperty("depth").GetInt32();
        int maximum = (1 << depth) - 1;
        switch (input.GetProperty("op").GetString())
        {
            case "pixels":
            {
                int w = input.GetProperty("w").GetInt32();
                int h = input.GetProperty("h").GetInt32();
                int stride = input.GetProperty("stride").GetInt32();
                int spread = input.GetProperty("spread").GetInt32();
                if (spread != maximum)
                    Assert.Equal((uint)spread - 1, random.Next(64));
                int centre = (int)random.Next((uint)maximum + 1);
                Assert.Equal(input.GetProperty("centre").GetInt32(), centre);
                var a = new ushort[h * stride];
                var b = new ushort[h * stride];
                for (int i = 0; i < a.Length; i++)
                {
                    a[i] = (ushort)random.Next((uint)maximum + 1);
                    b[i] = (ushort)Math.Clamp(centre + (int)random.Next((uint)(2 * spread + 1)) - spread, 0, maximum);
                }

                uint variance = Distortion.Variance(a, stride, b, stride, w, h, depth, out uint sse);

                Assert.Equal(output.GetProperty("sse").GetInt64(), Distortion.Sse(a, stride, b, stride, w, h));
                Assert.Equal(output.GetProperty("variance").GetUInt32(), variance);
                Assert.Equal(output.GetProperty("variance_sse").GetUInt32(), sse);
                break;
            }

            case "hadamard":
            {
                var size = (TxSize)input.GetProperty("size").GetInt32();
                int n = TxSizes.Width(size);
                int stride = input.GetProperty("stride").GetInt32();
                int range = input.GetProperty("range").GetInt32();
                if (input.GetProperty("k").GetInt32() < 2)
                    Assert.Equal((uint)range - 1, random.Next((uint)maximum));
                var diff = new short[n * stride];
                for (int i = 0; i < diff.Length; i++)
                    diff[i] = (short)((int)random.Next((uint)(2 * range + 1)) - range);
                var coeff = new int[n * n];

                Distortion.Hadamard(size, diff, stride, coeff, depth);

                ulong hash = Fnv.Offset;
                foreach (int c in coeff)
                    hash = Fnv.Add(hash, (uint)c, 4);
                Assert.Equal(output.GetProperty("fnv").GetString(), hash.ToString("x16", CultureInfo.InvariantCulture));
                Assert.Equal(output.GetProperty("satd").GetInt32(), Distortion.Satd(coeff));
                if (output.TryGetProperty("lp_fnv", out JsonElement lpFnv))
                {
                    var lp = new short[n * n];
                    Distortion.HadamardLp(size, diff, stride, lp);
                    ulong lpHash = Fnv.Offset;
                    foreach (short c in lp)
                        lpHash = Fnv.Add(lpHash, (ushort)c, 2);
                    Assert.Equal(lpFnv.GetString(), lpHash.ToString("x16", CultureInfo.InvariantCulture));
                    Assert.Equal(output.GetProperty("lp_satd").GetInt32(), Distortion.Satd(lp));
                }

                break;
            }

            default:
            {
                int count = input.GetProperty("count").GetInt32();
                int range = input.GetProperty("range").GetInt32();
                Assert.Equal((uint)(depth + 6) - (uint)BitLength(range), random.Next(6));
                var coeff = new int[count];
                var dqcoeff = new int[count];
                for (int i = 0; i < count; i++)
                {
                    coeff[i] = (int)random.Next((uint)(2 * range + 1)) - range;
                    dqcoeff[i] = coeff[i] + (int)random.Next(129) - 64;
                }

                long error = Distortion.BlockError(coeff, dqcoeff, depth, out long ssz);

                Assert.Equal(output.GetProperty("error").GetInt64(), error);
                Assert.Equal(output.GetProperty("ssz").GetInt64(), ssz);
                break;
            }
        }
    }

    private static int BitLength(int powerOfTwo) => System.Numerics.BitOperations.Log2((uint)powerOfTwo);

    private static int[] Ints(JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray().Select(e => e.GetInt32())];
}
