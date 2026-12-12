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

    // set_allintra_speed_features_framesize_independent's search fields for speed 6 or 9 (the encoder codes no other
    // speed): the all-intra base, then each level's changes up to the speed.
    internal static SpeedFeatures ForAllIntra(int speed)
    {
        if (speed is not (6 or 9))
            throw new NotSupportedException($"Speed {speed} is not ported.");
        return new SpeedFeatures
        {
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
        };
    }
}
