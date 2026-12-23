using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// speed-features.json: libaom's all-intra speed features at speeds 6 and 9 for three frame sizes and two cq values;
// partition.json: libaom's block sizes and luma modes per 8x8, frame size and decoded SSE for 128x128 4:2:0 frames
// coded at speeds 6 and 9 with the in-loop filters off.
public sealed class PartitionSearchTests
{
    private const int Frame = 128;

    public static TheoryData<int> SpeedFeatureCases => Av1Vectors.Indexes("speed-features");

    public static TheoryData<int> PartitionCases => Av1Vectors.Indexes("partition");

    // Each field SpeedFeatures declares, by the kernel's "<group>.<field>" name.
    private static readonly (string Name, Func<SpeedFeatures, int> Read)[] Fields =
    [
        ("rt_sf.use_nonrd_pick_mode", f => B(f.UseNonRdPickMode)),
        ("rt_sf.prune_intra_mode_using_best_sad_so_far", f => B(f.PruneIntraModeUsingBestSadSoFar)),
        ("rt_sf.prune_h_pred_using_best_mode_so_far", f => B(f.PruneHPredUsingBestModeSoFar)),
        ("rt_sf.enable_intra_mode_pruning_using_neighbors", f => B(f.EnableIntraModePruningUsingNeighbors)),
        ("intra_sf.intra_pruning_with_hog", f => f.IntraPruningWithHog),
        ("intra_sf.chroma_intra_pruning_with_hog", f => f.ChromaIntraPruningWithHog),
        ("intra_sf.disable_smooth_intra", f => B(f.DisableSmoothIntra)),
        ("intra_sf.prune_filter_intra_level", f => f.PruneFilterIntraLevel),
        ("intra_sf.prune_smooth_intra_mode_for_chroma", f => B(f.PruneSmoothIntraModeForChroma)),
        ("intra_sf.prune_chroma_modes_using_luma_winner", f => B(f.PruneChromaModesUsingLumaWinner)),
        ("intra_sf.cfl_search_range", f => f.CflSearchRange),
        ("intra_sf.top_intra_model_count_allowed", f => f.TopIntraModelCountAllowed),
        ("intra_sf.adapt_top_model_rd_count_using_neighbors", f => B(f.AdaptTopModelRdCountUsingNeighbors)),
        ("intra_sf.prune_luma_odd_delta_angles_in_intra", f => B(f.PruneLumaOddDeltaAnglesInIntra)),
        ("tx_sf.intra_tx_size_search_init_depth_sqr", f => f.IntraTxSizeSearchInitDepthSqr),
        ("tx_sf.intra_tx_size_search_init_depth_rect", f => f.IntraTxSizeSearchInitDepthRect),
        ("tx_sf.adaptive_txb_search_level", f => f.AdaptiveTxbSearchLevel),
        ("tx_sf.prune_intra_tx_depths_using_nn", f => B(f.PruneIntraTxDepthsUsingNn)),
        ("tx_sf.use_rd_based_breakout_for_intra_tx_search", f => B(f.UseRdBasedBreakoutForIntraTxSearch)),
        ("tx_sf.use_chroma_trellis_rd_mult", f => B(f.UseChromaTrellisRdMult)),
        ("tx_sf.tx_type_search.fast_intra_tx_type_search", f => f.FastIntraTxTypeSearch),
        ("tx_sf.tx_type_search.use_reduced_intra_txset", f => f.UseReducedIntraTxset),
        ("tx_sf.tx_type_search.skip_tx_search", f => B(f.SkipTxSearch)),
        ("rd_sf.tx_domain_dist_level", f => f.TxDomainDistLevel),
        ("rd_sf.tx_domain_dist_thres_level", f => f.TxDomainDistThresLevel),
        ("rd_sf.optimize_coefficients", f => f.OptimizeCoefficients),
        ("rd_sf.perform_coeff_opt", f => f.PerformCoeffOpt),
        ("winner_mode_sf.enable_winner_mode_for_coeff_opt", f => B(f.EnableWinnerModeForCoeffOpt)),
        ("winner_mode_sf.enable_winner_mode_for_tx_size_srch", f => B(f.EnableWinnerModeForTxSizeSrch)),
        ("winner_mode_sf.tx_size_search_level", f => f.TxSizeSearchLevel),
        ("winner_mode_sf.enable_winner_mode_for_use_tx_domain_dist", f => B(f.EnableWinnerModeForUseTxDomainDist)),
        ("winner_mode_sf.multi_winner_mode_type", f => f.MultiWinnerModeType),
        ("winner_mode_sf.dc_blk_pred_level", f => f.DcBlkPredLevel),
        ("winner_mode_sf.prune_winner_mode_eval_level", f => f.PruneWinnerModeEvalLevel),
        ("part_sf.partition_search_type", f => (int)f.PartitionSearchType),
        ("part_sf.default_min_partition_size", f => (int)f.DefaultMinPartitionSize),
        ("part_sf.default_max_partition_size", f => (int)f.DefaultMaxPartitionSize),
        ("part_sf.max_intra_bsize", f => (int)f.MaxIntraBsize),
        ("part_sf.use_square_partition_only_threshold", f => (int)f.UseSquarePartitionOnlyThreshold),
        ("part_sf.prune_ext_partition_types_search_level", f => f.PruneExtPartitionTypesSearchLevel),
        ("part_sf.prune_part4_search", f => f.PrunePart4Search),
        ("part_sf.ml_prune_partition", f => B(f.MlPrunePartition)),
        ("part_sf.ml_early_term_after_part_split_level", f => f.MlEarlyTermAfterPartSplitLevel),
        ("part_sf.less_rectangular_check_level", f => f.LessRectangularCheckLevel),
        ("part_sf.partition_search_breakout_rate_thr", f => f.PartitionSearchBreakoutRateThr),
        ("part_sf.partition_search_breakout_dist_thr", f => (int)f.PartitionSearchBreakoutDistThr),
        ("part_sf.ml_partition_search_breakout_model_index", f => f.MlPartitionSearchBreakoutModelIndex),
        ("part_sf.ml_4_partition_search_level_index", f => f.Ml4PartitionSearchLevelIndex),
        ("part_sf.intra_cnn_based_part_prune_level", f => f.IntraCnnBasedPartPruneLevel),
        ("part_sf.ext_partition_eval_thresh", f => (int)f.ExtPartitionEvalThresh),
        ("part_sf.ext_part_eval_based_on_cur_best", f => B(f.ExtPartEvalBasedOnCurBest)),
        ("part_sf.rect_partition_eval_thresh", f => (int)f.RectPartitionEvalThresh),
        ("part_sf.prune_ext_part_using_split_info", f => f.PruneExtPartUsingSplitInfo),
        ("part_sf.prune_rectangular_split_based_on_qidx", f => f.PruneRectangularSplitBasedOnQidx),
        ("part_sf.prune_rect_part_using_4x4_var_deviation", f => B(f.PruneRectPartUsing4x4VarDeviation)),
        ("part_sf.prune_rect_part_using_none_pred_mode", f => B(f.PruneRectPartUsingNonePredMode)),
        ("part_sf.early_term_after_none_split", f => B(f.EarlyTermAfterNoneSplit)),
        ("part_sf.ml_predict_breakout_level", f => f.MlPredictBreakoutLevel),
        ("part_sf.prune_sub_8x8_partition_level", f => f.PruneSub8x8PartitionLevel),
        ("part_sf.reuse_best_prediction_for_part_ab", f => B(f.ReuseBestPredictionForPartAb)),
        ("part_sf.use_best_rd_for_pruning", f => B(f.UseBestRdForPruning)),
        ("part_sf.skip_non_sq_part_based_on_none", f => f.SkipNonSqPartBasedOnNone),
        ("part_sf.split_partition_penalty_level", f => f.SplitPartitionPenaltyLevel),
    ];

    [Theory]
    [MemberData(nameof(SpeedFeatureCases))]
    public void Speed_features_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("speed-features")[index];
        JsonElement output = vector.GetProperty("out");
        JsonElement input = vector.GetProperty("in");
        SpeedFeatures features = SpeedFeatures.ForAllIntra(
            input.GetProperty("speed").GetInt32(),
            input.GetProperty("width").GetInt32(),
            input.GetProperty("height").GetInt32()
        );

        var expected = Fields.Select(f => $"{f.Name}={output.GetProperty(f.Name).GetInt32()}").ToList();
        var actual = Fields.Select(f => $"{f.Name}={f.Read(features)}").ToList();
        Assert.Equal(expected, actual);
        Assert.Equal(Masks(output, "intra_y_mode_mask"), features.IntraYModeMask);
        Assert.Equal(Masks(output, "intra_uv_mode_mask"), features.IntraUvModeMask);
    }

    [Theory]
    [MemberData(nameof(PartitionCases))]
    public void Partitions_close_to_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("partition")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        var picture = new Av1Picture(
            Plane(input, "y", Frame),
            Plane(input, "u", Frame / 2),
            Plane(input, "v", Frame / 2),
            Av1ChromaLayout.Y420
        );
        var settings = new Av1EncodeSettings
        {
            BaseQIndex = output.GetProperty("base_qindex").GetInt32(),
            Speed = input.GetProperty("speed").GetInt32(),
            LoopFilterOff = true,
        };

        var sizes = new int[256];
        var modes = new int[256];
        Av1FrameEncoder.BlockHook = (r, c, mi) =>
        {
            for (int y = r; y < r + BlockSizes.MiHeight(mi.Size); y += 2)
            {
                for (int x = c; x < c + BlockSizes.MiWidth(mi.Size); x += 2)
                {
                    sizes[(y / 2) * 16 + x / 2] = (int)mi.Size;
                    modes[(y / 2) * 16 + x / 2] = (int)mi.YMode;
                }
            }
        };
        Av1EncodedFrame encoded;
        try
        {
            encoded = Av1FrameEncoder.Encode(picture, settings, CancellationToken.None);
        }
        finally
        {
            Av1FrameEncoder.BlockHook = null;
        }

        int[] expectedSizes = Ints(output, "bsize");
        int[] expectedModes = Ints(output, "y_mode");
        int same = Enumerable.Range(0, 256).Count(i => sizes[i] == expectedSizes[i] && modes[i] == expectedModes[i]);
        long[] sse =
        [
            Sse(picture.Y, encoded.Reconstruction.Y),
            Sse(picture.U!, encoded.Reconstruction.U!),
            Sse(picture.V!, encoded.Reconstruction.V!),
        ];
        long expectedSse = output.GetProperty("sse").EnumerateArray().Sum(e => e.GetInt64());
        int expectedBytes = output.GetProperty("frame_bytes").GetInt32();
        string report =
            $"bytes {encoded.FrameObus.Length} vs {expectedBytes}, sse {sse.Sum()} vs {expectedSse}, {same}/256 blocks";
        Assert.True(same >= 256 * 9 / 10, report);
        Assert.True(Math.Abs(encoded.FrameObus.Length - expectedBytes) <= expectedBytes / 100.0, report);
        Assert.True(Math.Abs(sse.Sum() - expectedSse) <= expectedSse / 100.0, report);
    }

    // AV1 has no chroma block for the vertical halves in 4:2:2, so libaom's variance partition splits there. Halves 5
    // apart give each 32x32 block a variance of 256 * 2.5 * 2.5 = 1600, at qindex 33 exactly its threshold
    // (120 * an AC step of 40 / 3), which neither keeps nor splits it: the halves decide.
    [Theory]
    [InlineData(Av1ChromaLayout.Y422, true, BlockSize.Block16x16)]
    [InlineData(Av1ChromaLayout.Y420, true, BlockSize.Block16x32)]
    [InlineData(Av1ChromaLayout.Y444, true, BlockSize.Block16x32)]
    [InlineData(Av1ChromaLayout.Mono, true, BlockSize.Block16x32)]
    [InlineData(Av1ChromaLayout.Y422, false, BlockSize.Block32x16)]
    [InlineData(Av1ChromaLayout.Y420, false, BlockSize.Block32x16)]
    internal void Halves_without_a_chroma_block_split(Av1ChromaLayout layout, bool columns, BlockSize expected)
    {
        var luma = new Av1Plane(64, 64, 8);
        for (int i = 0; i < luma.Samples.Length; i++)
            luma.Samples[i] = (ushort)(((columns ? i % 64 : i / 64) & 16) == 0 ? 100 : 105);
        Av1Plane? Chroma()
        {
            if (layout == Av1ChromaLayout.Mono)
                return null;
            (int subX, int subY) = Av1SequenceHeader.Subsampling(layout);
            var plane = new Av1Plane(64 >> subX, 64 >> subY, 8);
            Array.Fill(plane.Samples, (ushort)128);
            return plane;
        }

        var sizes = new HashSet<BlockSize>();
        Av1FrameEncoder.BlockHook = (_, _, mi) => sizes.Add(mi.Size);
        try
        {
            Av1FrameEncoder.Encode(
                new Av1Picture(luma, Chroma(), Chroma(), layout),
                new Av1EncodeSettings
                {
                    BaseQIndex = 33,
                    Layout = layout,
                    Speed = 9,
                },
                CancellationToken.None
            );
        }
        finally
        {
            Av1FrameEncoder.BlockHook = null;
        }

        Assert.Equal([expected], sizes);
    }

    // A10: a token cancelled once superblock 3 is coded stops a 512x512 encode before superblock 5 begins.
    [Fact]
    public void Cancels_per_superblock()
    {
        Av1Plane Noise(int side, int salt)
        {
            var plane = new Av1Plane(side, side, 8);
            for (int i = 0; i < plane.Samples.Length; i++)
                plane.Samples[i] = (ushort)(((uint)(i * 2654435761u) ^ (uint)(salt * 40503)) >> 24);
            return plane;
        }

        var picture = new Av1Picture(Noise(512, 0), Noise(256, 1), Noise(256, 2), Av1ChromaLayout.Y420);
        using var cancellation = new CancellationTokenSource();
        int last = -1;
        Av1FrameEncoder.SuperblockHook = index =>
        {
            last = index;
            if (index == 4)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Av1FrameEncoder.Encode(picture, new Av1EncodeSettings { BaseQIndex = 96, Speed = 9 }, cancellation.Token)
            );
        }
        finally
        {
            Av1FrameEncoder.SuperblockHook = null;
        }

        Assert.Equal(4, last);
    }

    private static Av1Plane Plane(JsonElement input, string name, int side)
    {
        var plane = new Av1Plane(side, side, 8);
        byte[] bytes = Convert.FromHexString(input.GetProperty(name).GetString()!);
        for (int i = 0; i < bytes.Length; i++)
            plane.Samples[i] = bytes[i];
        return plane;
    }

    private static long Sse(Av1Plane a, Av1Plane b)
    {
        long sum = 0;
        for (int i = 0; i < a.Samples.Length; i++)
            sum += (long)(a.Samples[i] - b.Samples[i]) * (a.Samples[i] - b.Samples[i]);
        return sum;
    }

    private static int[] Ints(JsonElement output, string name) =>
        [.. output.GetProperty(name).EnumerateArray().Select(e => e.GetInt32())];

    private static int B(bool value) => value ? 1 : 0;

    private static int[] Masks(JsonElement output, string name) =>
        [.. output.GetProperty(name).EnumerateArray().Select(e => e.GetInt32())];
}
