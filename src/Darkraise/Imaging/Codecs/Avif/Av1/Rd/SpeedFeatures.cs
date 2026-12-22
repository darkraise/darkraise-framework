// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/speed_features.h, av1/encoder/speed_features.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The SPEED_FEATURES fields the intra searches read, each at libaom's default (speed 0) value; the speed presets
// override them.
internal sealed class SpeedFeatures
{
    // rt_sf.use_nonrd_pick_mode: the non-RD intra search in place of the RD one.
    internal bool UseNonRdPickMode { get; init; }

    // rt_sf.prune_intra_mode_using_best_sad_so_far.
    internal bool PruneIntraModeUsingBestSadSoFar { get; init; }

    // rt_sf.prune_h_pred_using_best_mode_so_far.
    internal bool PruneHPredUsingBestModeSoFar { get; init; }

    // rt_sf.enable_intra_mode_pruning_using_neighbors.
    internal bool EnableIntraModePruningUsingNeighbors { get; init; }

    // intra_sf.intra_pruning_with_hog.
    internal int IntraPruningWithHog { get; init; }

    // intra_sf.disable_smooth_intra.
    internal bool DisableSmoothIntra { get; init; }

    // intra_sf.prune_filter_intra_level.
    internal int PruneFilterIntraLevel { get; init; }

    // intra_sf.top_intra_model_count_allowed.
    internal int TopIntraModelCountAllowed { get; init; } = 4;

    // intra_sf.adapt_top_model_rd_count_using_neighbors.
    internal bool AdaptTopModelRdCountUsingNeighbors { get; init; }

    // intra_sf.prune_luma_odd_delta_angles_in_intra.
    internal bool PruneLumaOddDeltaAnglesInIntra { get; init; }

    // tx_sf.intra_tx_size_search_init_depth_sqr.
    internal int IntraTxSizeSearchInitDepthSqr { get; init; }

    // tx_sf.intra_tx_size_search_init_depth_rect.
    internal int IntraTxSizeSearchInitDepthRect { get; init; }

    // tx_sf.adaptive_txb_search_level.
    internal int AdaptiveTxbSearchLevel { get; init; }

    // tx_sf.prune_intra_tx_depths_using_nn.
    internal bool PruneIntraTxDepthsUsingNn { get; init; }

    // tx_sf.use_rd_based_breakout_for_intra_tx_search.
    internal bool UseRdBasedBreakoutForIntraTxSearch { get; init; }

    // tx_sf.use_chroma_trellis_rd_mult.
    internal bool UseChromaTrellisRdMult { get; init; }

    // tx_sf.tx_type_search.fast_intra_tx_type_search.
    internal int FastIntraTxTypeSearch { get; init; }

    // tx_sf.tx_type_search.use_reduced_intra_txset.
    internal int UseReducedIntraTxset { get; init; }

    // tx_sf.tx_type_search.skip_tx_search.
    internal bool SkipTxSearch { get; init; }

    // rd_sf.tx_domain_dist_level.
    internal int TxDomainDistLevel { get; init; }

    // rd_sf.tx_domain_dist_thres_level.
    internal int TxDomainDistThresLevel { get; init; }

    // rd_sf.optimize_coefficients (TRELLIS_OPT_TYPE; FULL_TRELLIS_OPT).
    internal int OptimizeCoefficients { get; init; } = 1;

    // rd_sf.perform_coeff_opt.
    internal int PerformCoeffOpt { get; init; }

    // winner_mode_sf.enable_winner_mode_for_coeff_opt.
    internal bool EnableWinnerModeForCoeffOpt { get; init; }

    // winner_mode_sf.enable_winner_mode_for_tx_size_srch.
    internal bool EnableWinnerModeForTxSizeSrch { get; init; }

    // winner_mode_sf.tx_size_search_level.
    internal int TxSizeSearchLevel { get; init; }

    // winner_mode_sf.enable_winner_mode_for_use_tx_domain_dist.
    internal bool EnableWinnerModeForUseTxDomainDist { get; init; }

    // winner_mode_sf.multi_winner_mode_type.
    internal int MultiWinnerModeType { get; init; }

    // winner_mode_sf.dc_blk_pred_level.
    internal int DcBlkPredLevel { get; init; }

    // winner_mode_sf.prune_winner_mode_eval_level.
    internal int PruneWinnerModeEvalLevel { get; init; }

    // intra_sf.intra_y_mode_mask, by max_txsize_lookup (TX_4X4 to TX_64X64).
    internal int[] IntraYModeMask { get; init; } = [0x1FFF, 0x1FFF, 0x1FFF, 0x1FFF, 0x1FFF];

    // intra_sf.intra_uv_mode_mask, by txsize_sqr_up_map of the chroma transform: UV_INTRA_MODE_ALL.
    internal int[] IntraUvModeMask { get; init; } = [0x3FFF, 0x3FFF, 0x3FFF, 0x3FFF, 0x3FFF];

    // intra_sf.chroma_intra_pruning_with_hog.
    internal int ChromaIntraPruningWithHog { get; init; }

    // intra_sf.prune_chroma_modes_using_luma_winner.
    internal bool PruneChromaModesUsingLumaWinner { get; init; }

    // intra_sf.prune_smooth_intra_mode_for_chroma.
    internal bool PruneSmoothIntraModeForChroma { get; init; }

    // intra_sf.cfl_search_range: CFL_MAGS_SIZE (33) at speed 0.
    internal int CflSearchRange { get; init; } = 33;

    // part_sf.partition_search_type: SEARCH_PARTITION (av1_rd_pick_partition) or VAR_BASED_PARTITION.
    internal PartitionSearchType PartitionSearchType { get; init; }

    // part_sf.default_min_partition_size.
    internal BlockSize DefaultMinPartitionSize { get; init; }

    // part_sf.default_max_partition_size: BLOCK_LARGEST at speed 0.
    internal BlockSize DefaultMaxPartitionSize { get; init; } = BlockSize.Block128x128;

    // part_sf.max_intra_bsize: BLOCK_LARGEST at speed 0.
    internal BlockSize MaxIntraBsize { get; init; } = BlockSize.Block128x128;

    // part_sf.use_square_partition_only_threshold.
    internal BlockSize UseSquarePartitionOnlyThreshold { get; init; } = BlockSize.Block128x128;

    // part_sf.prune_ext_partition_types_search_level.
    internal int PruneExtPartitionTypesSearchLevel { get; init; }

    // part_sf.prune_part4_search.
    internal int PrunePart4Search { get; init; }

    // part_sf.ml_prune_partition.
    internal bool MlPrunePartition { get; init; }

    // part_sf.ml_early_term_after_part_split_level.
    internal int MlEarlyTermAfterPartSplitLevel { get; init; }

    // part_sf.less_rectangular_check_level.
    internal int LessRectangularCheckLevel { get; init; }

    // part_sf.partition_search_breakout_rate_thr.
    internal int PartitionSearchBreakoutRateThr { get; init; }

    // part_sf.partition_search_breakout_dist_thr.
    internal long PartitionSearchBreakoutDistThr { get; init; }

    // part_sf.ml_partition_search_breakout_model_index.
    internal int MlPartitionSearchBreakoutModelIndex { get; init; }

    // part_sf.ml_4_partition_search_level_index.
    internal int Ml4PartitionSearchLevelIndex { get; init; }

    // part_sf.intra_cnn_based_part_prune_level.
    internal int IntraCnnBasedPartPruneLevel { get; init; }

    // part_sf.ext_partition_eval_thresh.
    internal BlockSize ExtPartitionEvalThresh { get; init; } = BlockSize.Block8x8;

    // part_sf.ext_part_eval_based_on_cur_best.
    internal bool ExtPartEvalBasedOnCurBest { get; init; }

    // part_sf.rect_partition_eval_thresh.
    internal BlockSize RectPartitionEvalThresh { get; init; } = BlockSize.Block128x128;

    // part_sf.prune_ext_part_using_split_info.
    internal int PruneExtPartUsingSplitInfo { get; init; }

    // part_sf.prune_rectangular_split_based_on_qidx.
    internal int PruneRectangularSplitBasedOnQidx { get; init; }

    // part_sf.prune_rect_part_using_4x4_var_deviation.
    internal bool PruneRectPartUsing4x4VarDeviation { get; init; }

    // part_sf.prune_rect_part_using_none_pred_mode.
    internal bool PruneRectPartUsingNonePredMode { get; init; }

    // part_sf.early_term_after_none_split.
    internal bool EarlyTermAfterNoneSplit { get; init; }

    // part_sf.ml_predict_breakout_level.
    internal int MlPredictBreakoutLevel { get; init; }

    // part_sf.prune_sub_8x8_partition_level.
    internal int PruneSub8x8PartitionLevel { get; init; }

    // part_sf.reuse_best_prediction_for_part_ab.
    internal bool ReuseBestPredictionForPartAb { get; init; }

    // part_sf.use_best_rd_for_pruning.
    internal bool UseBestRdForPruning { get; init; }

    // part_sf.skip_non_sq_part_based_on_none.
    internal int SkipNonSqPartBasedOnNone { get; init; }

    // part_sf.split_partition_penalty_level.
    internal int SplitPartitionPenaltyLevel { get; init; }

    // rt_sf.var_part_split_threshold_shift.
    internal int VarPartSplitThresholdShift { get; init; } = 7;

    // rt_sf.force_large_partition_blocks_intra.
    internal bool ForceLargePartitionBlocksIntra { get; init; }

    // rt_sf.vbp_prune_16x16_split_using_min_max_sub_blk_var.
    internal bool VbpPrune16x16SplitUsingMinMaxSubBlkVar { get; init; }

    // inter_sf.coeff_cost_upd_level and mode_cost_upd_level (both equal at the all-intra speeds): whether the
    // coefficient and mode costs are refilled from the adapted CDFs before every superblock rather than before every
    // superblock row.
    internal bool CostUpdatePerSuperblock { get; init; } = true;

    // set_allintra_speed_features_framesize_independent's and _framesize_dependent's search fields for speed 6 or 9
    // (the encoder codes no other speed) and a frame of width x height: the all-intra base, then each level's changes
    // up to the speed.
    internal static SpeedFeatures ForAllIntra(int speed, int width, int height)
    {
        if (speed is not (6 or 9))
            throw new NotSupportedException($"Speed {speed} is not ported.");
        bool is720pOrLarger = Math.Min(width, height) >= 720;
        return new SpeedFeatures
        {
            PartitionSearchType = speed >= 9 ? PartitionSearchType.VarBased : PartitionSearchType.Search,
            DefaultMinPartitionSize = speed >= 9 ? BlockSize.Block8x8 : BlockSize.Block4x4,
            DefaultMaxPartitionSize = BlockSize.Block32x32,
            MaxIntraBsize = is720pOrLarger ? BlockSize.Block128x128 : BlockSize.Block32x32,
            UseSquarePartitionOnlyThreshold = BlockSize.Block16x16,
            PruneExtPartitionTypesSearchLevel = 1,
            PrunePart4Search = 3,
            MlPrunePartition = true,
            MlEarlyTermAfterPartSplitLevel = 0,
            LessRectangularCheckLevel = 2,
            PartitionSearchBreakoutRateThr = is720pOrLarger ? 200 : 120,
            PartitionSearchBreakoutDistThr = is720pOrLarger ? 1L << 26 : 1L << 24,
            MlPartitionSearchBreakoutModelIndex = 0,
            Ml4PartitionSearchLevelIndex = 3,
            IntraCnnBasedPartPruneLevel = 2,
            ExtPartitionEvalThresh = BlockSize.Block128x128,
            ExtPartEvalBasedOnCurBest = false,
            RectPartitionEvalThresh = BlockSize.Block128x128,
            PruneExtPartUsingSplitInfo = 2,
            PruneRectangularSplitBasedOnQidx = 2,
            PruneRectPartUsing4x4VarDeviation = true,
            PruneRectPartUsingNonePredMode = true,
            EarlyTermAfterNoneSplit = true,
            MlPredictBreakoutLevel = 3,
            PruneSub8x8PartitionLevel = 1,
            ReuseBestPredictionForPartAb = true,
            UseBestRdForPruning = true,
            SkipNonSqPartBasedOnNone = 0,
            SplitPartitionPenaltyLevel = 0,
            IntraPruningWithHog = 4,
            ChromaIntraPruningWithHog = 0,
            DisableSmoothIntra = true,
            PruneFilterIntraLevel = 2,
            PruneSmoothIntraModeForChroma = true,
            PruneChromaModesUsingLumaWinner = true,
            CflSearchRange = 1,
            TopIntraModelCountAllowed = 2,
            AdaptTopModelRdCountUsingNeighbors = true,
            PruneLumaOddDeltaAnglesInIntra = true,
            IntraTxSizeSearchInitDepthSqr = 1,
            IntraTxSizeSearchInitDepthRect = 1,
            AdaptiveTxbSearchLevel = 2,
            PruneIntraTxDepthsUsingNn = true,
            UseRdBasedBreakoutForIntraTxSearch = true,
            UseChromaTrellisRdMult = true,
            FastIntraTxTypeSearch = 2,
            UseReducedIntraTxset = 1,
            SkipTxSearch = true,
            TxDomainDistLevel = 3,
            TxDomainDistThresLevel = 3,
            OptimizeCoefficients = 3,
            PerformCoeffOpt = 6,
            EnableWinnerModeForCoeffOpt = true,
            EnableWinnerModeForTxSizeSrch = true,
            EnableWinnerModeForUseTxDomainDist = true,
            MultiWinnerModeType = 0,
            DcBlkPredLevel = 1,
            PruneWinnerModeEvalLevel = 1,
            UseNonRdPickMode = speed >= 8,
            PruneHPredUsingBestModeSoFar = speed >= 9,
            EnableIntraModePruningUsingNeighbors = speed >= 9,
            PruneIntraModeUsingBestSadSoFar = speed >= 9,
            VarPartSplitThresholdShift = 7,
            ForceLargePartitionBlocksIntra = speed >= 8 && is720pOrLarger,
            VbpPrune16x16SplitUsingMinMaxSubBlkVar = speed >= 9,
            CostUpdatePerSuperblock = speed < 9,
        };
    }
}

// PARTITION_SEARCH_TYPE values the all-intra speeds 6 and 9 use.
internal enum PartitionSearchType
{
    Search = 0,
    VarBased = 2,
}
