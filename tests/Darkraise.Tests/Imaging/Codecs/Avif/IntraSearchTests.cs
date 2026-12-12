using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Avif.TransformTests;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// costs.json: libaom's av1_fill_mode_rates and av1_fill_coeff_costs over the default CDFs of four qindex values;
// dist.json: its SSE, variance, Hadamard SATD and block error on seeded blocks at every size and depth;
// intra-search.json: the first 16x16 and 32x32 searches with both neighbours in 64x64 one-superblock frames at speeds
// 6 and 9, each with its source, block context, speed features and libaom's winner.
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

    [Theory]
    [InlineData(6)]
    [InlineData(9)]
    public void Search_picks_libaom_modes(int speed)
    {
        var cases = Av1Vectors
            .Load("intra-search")
            .Where(v => v.GetProperty("in").GetProperty("speed").GetInt32() == speed)
            .ToList();
        var mismatches = new List<string>();
        foreach (JsonElement vector in cases)
        {
            JsonElement input = vector.GetProperty("in");
            JsonElement output = vector.GetProperty("out");
            IntraSearchResult result;
            if (speed == 6)
            {
                RdCase rd = RdSetup(vector);
                result = IntraModeSearch.PickRd(
                    rd.Block,
                    rd.Source,
                    rd.Reconstruction,
                    Frame,
                    rd.Inputs,
                    rd.Context,
                    rd.Chroma,
                    output.GetProperty("best_rd_in").GetInt64()
                );
            }
            else
            {
                result = NonRd(vector);
            }

            string expected = Describe(
                output.GetProperty("mode").GetInt32(),
                output.GetProperty("angle_y").GetInt32(),
                output.GetProperty("filter_intra").GetInt32() != 0 ? output.GetProperty("filter_mode").GetInt32() : -1,
                output.GetProperty("uv_mode").GetInt32(),
                output.GetProperty("angle_uv").GetInt32(),
                output.GetProperty("cfl_idx").GetInt32(),
                output.GetProperty("cfl_signs").GetInt32(),
                output.GetProperty("tx_size").GetInt32(),
                output.GetProperty("tx_type").GetInt32(),
                output.GetProperty("rate").GetInt64(),
                output.GetProperty("dist").GetInt64(),
                output.GetProperty("rdcost").GetInt64()
            );
            string actual = Describe(
                (int)result.Mode,
                result.AngleDelta,
                result.Filter is { } f ? (int)f : -1,
                (int)result.UvMode,
                result.UvAngleDelta,
                result.CflAlphaIndex,
                result.CflAlphaSigns,
                (int)result.TxSize,
                (int)result.TxType,
                result.Rate,
                result.Distortion,
                result.RdCost
            );
            if (expected != actual)
                mismatches.Add($"seed {input.GetProperty("seed").GetInt64()}: libaom {expected}, ours {actual}");
        }

        Assert.Equal(32, cases.Count);
        Assert.True(mismatches.Count <= 1, string.Join(Environment.NewLine, mismatches));
    }

    [Fact]
    public void Rd_luma_search_matches_libaom()
    {
        var cases = Av1Vectors.Load("intra-search").Where(v => v.GetProperty("in").GetProperty("speed").GetInt32() == 6).ToList();
        var mismatches = new List<string>();
        foreach (JsonElement vector in cases)
        {
            JsonElement input = vector.GetProperty("in");
            JsonElement o = vector.GetProperty("out");
            RdCase rd = RdSetup(vector);
            BlockSize size = rd.Block.Size;

            IntraSearchResult result = IntraModeSearch.PickLuma(
                rd.Block,
                rd.Source,
                rd.Reconstruction,
                Frame,
                rd.Inputs,
                rd.Context,
                o.GetProperty("best_rd_in").GetInt64(),
                out int tokenOnly
            );

            string expected = Describe(
                o.GetProperty("mode").GetInt32(),
                o.GetProperty("angle_y").GetInt32(),
                o.GetProperty("tx_size").GetInt32(),
                o.GetProperty("tx_type").GetInt32(),
                o.GetProperty("rate_y").GetInt64(),
                o.GetProperty("rate_y_tokenonly").GetInt64(),
                o.GetProperty("dist_y").GetInt64()
            );
            string actual = Describe(
                (int)result.Mode,
                result.AngleDelta,
                (int)result.TxSize,
                (int)result.TxType,
                result.Rate,
                tokenOnly,
                result.Distortion
            );
            if (expected != actual)
                mismatches.Add($"seed {input.GetProperty("seed").GetInt64()} {size}: libaom {expected}, ours {actual}");
        }

        Assert.Equal(32, cases.Count);
        Assert.True(mismatches.Count <= 0, string.Join(Environment.NewLine, mismatches));
    }

    // A speed 9 vector's block, run through the non-RD search.
    private static IntraSearchResult NonRd(JsonElement vector)
    {
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int qindex = output.GetProperty("base_qindex").GetInt32();
        var size = (BlockSize)output.GetProperty("bsize").GetInt32();
        int side = BlockSizes.Width(size);
        int miRow = output.GetProperty("mi_row").GetInt32();
        int miCol = output.GetProperty("mi_col").GetInt32();
        var above = (PredictionMode)output.GetProperty("above_mode").GetInt32();
        var left = (PredictionMode)output.GetProperty("left_mode").GetInt32();
        ushort[] source = Samples(input.GetProperty("y").GetString()!);
        var reconstruction = new ushort[Frame * Frame];
        JsonElement luma = output.GetProperty("planes")[0];
        ushort[] aboveEdge = Samples(luma.GetProperty("above").GetString()!);
        ushort[] leftEdge = Samples(luma.GetProperty("left").GetString()!);
        int origin = miRow * 4 * Frame + miCol * 4;
        for (int i = 0; i < aboveEdge.Length; i++)
            reconstruction[origin - Frame - 1 + i] = aboveEdge[i];
        for (int i = 0; i < leftEdge.Length; i++)
            reconstruction[origin + i * Frame - 1] = leftEdge[i];
        var block = new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = size,
            Partition = (PartitionType)output.GetProperty("partition").GetInt32(),
            MiRow = miRow,
            MiCol = miCol,
            MiRows = Frame / 4,
            MiCols = Frame / 4,
            HaveTop = miRow > 0,
            HaveLeft = miCol > 0,
            PlaneWidth = side,
            PlaneHeight = side,
            EnableEdgeFilter = true,
            EdgeFilterType = IsSmooth(above) || IsSmooth(left) ? 1 : 0,
        };
        int rdmult = Av1Math.RdMult(Quantizer.DcStep(qindex, 8), 8);
        uint variance = IntraModeSearch.SourceVariance(source.AsSpan(origin), Frame, side, side, 8);
        Assert.Equal(output.GetProperty("rdmult").GetInt32(), rdmult);
        Assert.Equal(output.GetProperty("source_variance").GetUInt32(), variance);
        var features = new SpeedFeatures
        {
            UseNonRdPickMode = Flag(output, "rt_sf.use_nonrd_pick_mode"),
            PruneIntraModeUsingBestSadSoFar = Flag(output, "rt_sf.prune_intra_mode_using_best_sad_so_far"),
            PruneHPredUsingBestModeSoFar = Flag(output, "rt_sf.prune_h_pred_using_best_mode_so_far"),
            EnableIntraModePruningUsingNeighbors = Flag(output, "rt_sf.enable_intra_mode_pruning_using_neighbors"),
        };
        var inputs = new IntraSearchInputs(
            8,
            Quantizer.For(qindex, 8),
            rdmult,
            CostTables.FillModeRates(DefaultCdfs.Create(qindex)),
            above,
            left,
            output.GetProperty("above_skip").GetInt32() + output.GetProperty("left_skip").GetInt32(),
            variance,
            features
        );

        return IntraModeSearch.PickLumaNonRd(block, source, reconstruction, Frame, inputs);
    }

    private sealed record RdCase(
        IntraBlock Block,
        ushort[] Source,
        ushort[] Reconstruction,
        IntraSearchInputs Inputs,
        LumaRdContext Context,
        ChromaRdContext Chroma
    );

    // A speed 6 vector's luma block (its plane and the recon edges in a 64x64 frame), the chroma planes of its 4:2:0
    // 32x32 frame with their edges and entropy bytes, the speed features and libaom's x->rdmult.
    private static RdCase RdSetup(JsonElement vector)
    {
        JsonElement input = vector.GetProperty("in");
        JsonElement o = vector.GetProperty("out");
        int qindex = o.GetProperty("base_qindex").GetInt32();
        var size = (BlockSize)o.GetProperty("bsize").GetInt32();
        int side = BlockSizes.Width(size);
        int miRow = o.GetProperty("mi_row").GetInt32();
        int miCol = o.GetProperty("mi_col").GetInt32();
        var above = (PredictionMode)o.GetProperty("above_mode").GetInt32();
        var left = (PredictionMode)o.GetProperty("left_mode").GetInt32();
        ushort[] source = Samples(input.GetProperty("y").GetString()!);
        var reconstruction = new ushort[Frame * Frame];
        JsonElement luma = o.GetProperty("planes")[0];
        ushort[] aboveEdge = Samples(luma.GetProperty("above").GetString()!);
        ushort[] leftEdge = Samples(luma.GetProperty("left").GetString()!);
        int origin = miRow * 4 * Frame + miCol * 4;
        for (int i = 0; i < aboveEdge.Length; i++)
            reconstruction[origin - Frame - 1 + i] = aboveEdge[i];
        for (int i = 0; i < leftEdge.Length; i++)
            reconstruction[origin + i * Frame - 1] = leftEdge[i];
        var block = new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = size,
            Partition = (PartitionType)o.GetProperty("partition").GetInt32(),
            MiRow = miRow,
            MiCol = miCol,
            MiRows = Frame / 4,
            MiCols = Frame / 4,
            HaveTop = miRow > 0,
            HaveLeft = miCol > 0,
            PlaneWidth = side,
            PlaneHeight = side,
            EnableEdgeFilter = true,
            EdgeFilterType = IsSmooth(above) || IsSmooth(left) ? 1 : 0,
        };
        // x->rdmult after the all-intra superblock modifier (intra_sb_rdmult_modifier), which the partition
        // search computes: at most the frame's rdmult.
        int rdmult = o.GetProperty("rdmult").GetInt32();
        Assert.InRange(
            rdmult,
            Av1Math.RdMult(Quantizer.DcStep(qindex, 8), 8) * 80 >> 7,
            Av1Math.RdMult(Quantizer.DcStep(qindex, 8), 8)
        );
        uint variance = IntraModeSearch.SourceVariance(source.AsSpan(origin), Frame, side, side, 8);
        var features = new SpeedFeatures
        {
            ChromaIntraPruningWithHog = Int(o, "intra_sf.chroma_intra_pruning_with_hog"),
            PruneChromaModesUsingLumaWinner = Flag(o, "intra_sf.prune_chroma_modes_using_luma_winner"),
            PruneSmoothIntraModeForChroma = Flag(o, "intra_sf.prune_smooth_intra_mode_for_chroma"),
            CflSearchRange = Int(o, "intra_sf.cfl_search_range"),
            IntraUvModeMask = Ints(o, "intra_uv_mode_mask"),
            IntraPruningWithHog = Int(o, "intra_sf.intra_pruning_with_hog"),
            DisableSmoothIntra = Flag(o, "intra_sf.disable_smooth_intra"),
            PruneFilterIntraLevel = Int(o, "intra_sf.prune_filter_intra_level"),
            TopIntraModelCountAllowed = Int(o, "intra_sf.top_intra_model_count_allowed"),
            AdaptTopModelRdCountUsingNeighbors = Flag(o, "intra_sf.adapt_top_model_rd_count_using_neighbors"),
            PruneLumaOddDeltaAnglesInIntra = Flag(o, "intra_sf.prune_luma_odd_delta_angles_in_intra"),
            IntraTxSizeSearchInitDepthSqr = Int(o, "tx_sf.intra_tx_size_search_init_depth_sqr"),
            IntraTxSizeSearchInitDepthRect = Int(o, "tx_sf.intra_tx_size_search_init_depth_rect"),
            AdaptiveTxbSearchLevel = Int(o, "tx_sf.adaptive_txb_search_level"),
            PruneIntraTxDepthsUsingNn = Flag(o, "tx_sf.prune_intra_tx_depths_using_nn"),
            UseRdBasedBreakoutForIntraTxSearch = Flag(o, "tx_sf.use_rd_based_breakout_for_intra_tx_search"),
            UseChromaTrellisRdMult = Flag(o, "tx_sf.use_chroma_trellis_rd_mult"),
            FastIntraTxTypeSearch = Int(o, "tx_sf.tx_type_search.fast_intra_tx_type_search"),
            UseReducedIntraTxset = Int(o, "tx_sf.tx_type_search.use_reduced_intra_txset"),
            SkipTxSearch = Flag(o, "tx_sf.tx_type_search.skip_tx_search"),
            TxDomainDistLevel = Int(o, "rd_sf.tx_domain_dist_level"),
            TxDomainDistThresLevel = Int(o, "rd_sf.tx_domain_dist_thres_level"),
            OptimizeCoefficients = Int(o, "rd_sf.optimize_coefficients"),
            PerformCoeffOpt = Int(o, "rd_sf.perform_coeff_opt"),
            EnableWinnerModeForCoeffOpt = Flag(o, "winner_mode_sf.enable_winner_mode_for_coeff_opt"),
            EnableWinnerModeForTxSizeSrch = Flag(o, "winner_mode_sf.enable_winner_mode_for_tx_size_srch"),
            TxSizeSearchLevel = Int(o, "winner_mode_sf.tx_size_search_level"),
            EnableWinnerModeForUseTxDomainDist = Flag(o, "winner_mode_sf.enable_winner_mode_for_use_tx_domain_dist"),
            MultiWinnerModeType = Int(o, "winner_mode_sf.multi_winner_mode_type"),
            DcBlkPredLevel = Int(o, "winner_mode_sf.dc_blk_pred_level"),
            PruneWinnerModeEvalLevel = Int(o, "winner_mode_sf.prune_winner_mode_eval_level"),
            IntraYModeMask = Ints(o, "intra_y_mode_mask"),
        };
        FrameContext fc = DefaultCdfs.Create(qindex);
        var inputs = new IntraSearchInputs(
            8,
            Quantizer.For(qindex, 8),
            rdmult,
            CostTables.FillModeRates(fc),
            above,
            left,
            o.GetProperty("above_skip").GetInt32() + o.GetProperty("left_skip").GetInt32(),
            variance,
            features
        );
        int maxSide = TxSizes.Width(ModeInfoWriter.MaxTxSize(size));
        int txContext =
            (miRow > 0 && Ints(o, "above_txfm")[0] >= maxSide ? 1 : 0)
            + (miCol > 0 && Ints(o, "left_txfm")[0] >= maxSide ? 1 : 0);
        var context = new LumaRdContext(
            qindex,
            CostTables.FillCoeffCosts(fc),
            txContext,
            [.. Ints(luma, "above_ctx").Select(v => (byte)v)],
            [.. Ints(luma, "left_ctx").Select(v => (byte)v)]
        );

        const int chromaFrame = Frame / 2;
        var chromaBlock = block with
        {
            SubX = 1,
            SubY = 1,
            PlaneWidth = Math.Max(side >> 1, 4),
            PlaneHeight = Math.Max(side >> 1, 4),
            EdgeFilterType = 0,
        };
        int chromaOrigin = (miRow * 2) * chromaFrame + miCol * 2;
        (ushort[] Source, ushort[] Recon, byte[] Above, byte[] Left) Plane(int p, string name)
        {
            JsonElement plane = o.GetProperty("planes")[p];
            var recon = new ushort[chromaFrame * chromaFrame];
            ushort[] top = Samples(plane.GetProperty("above").GetString()!);
            ushort[] west = Samples(plane.GetProperty("left").GetString()!);
            for (int i = 0; i < top.Length; i++)
                recon[chromaOrigin - chromaFrame - 1 + i] = top[i];
            for (int i = 0; i < west.Length; i++)
                recon[chromaOrigin + i * chromaFrame - 1] = west[i];
            return (
                Samples(input.GetProperty(name).GetString()!),
                recon,
                [.. Ints(plane, "above_ctx").Select(v => (byte)v)],
                [.. Ints(plane, "left_ctx").Select(v => (byte)v)]
            );
        }

        var u = Plane(1, "u");
        var v = Plane(2, "v");
        bool cflAllowed = ModeInfoWriter.CflAllowed(size, false, 1, 1);
        var chroma = new ChromaRdContext(
            chromaBlock,
            u.Source,
            v.Source,
            u.Recon,
            v.Recon,
            chromaFrame,
            u.Above,
            u.Left,
            v.Above,
            v.Left,
            cflAllowed,
            cflAllowed ? new ChromaFromLuma(1, 1) : null
        );
        return new RdCase(block, source, reconstruction, inputs, context, chroma);
    }

    private static int Int(JsonElement output, string name) => output.GetProperty(name).GetInt32();

    private const int Frame = 64;

    private static string Describe(params long[] fields) => string.Join(' ', fields);

    private static bool IsSmooth(PredictionMode mode) =>
        mode is PredictionMode.Smooth or PredictionMode.SmoothV or PredictionMode.SmoothH;

    private static bool Flag(JsonElement output, string name) => output.GetProperty(name).GetInt32() != 0;

    private static ushort[] Samples(string hex) => [.. Convert.FromHexString(hex).Select(b => (ushort)b)];

    private static int BitLength(int powerOfTwo) => System.Numerics.BitOperations.Log2((uint)powerOfTwo);

    private static int[] Ints(JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray().Select(e => e.GetInt32())];
}
