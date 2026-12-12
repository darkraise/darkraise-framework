using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// speed-features.json: libaom's all-intra speed features at speeds 6 and 9 for three frame sizes and two cq values.
public sealed class PartitionSearchTests
{
    public static TheoryData<int> SpeedFeatureCases => Av1Vectors.Indexes("speed-features");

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

    private static int B(bool value) => value ? 1 : 0;

    private static int[] Masks(JsonElement output, string name) =>
        [.. output.GetProperty(name).EnumerateArray().Select(e => e.GetInt32())];
}
