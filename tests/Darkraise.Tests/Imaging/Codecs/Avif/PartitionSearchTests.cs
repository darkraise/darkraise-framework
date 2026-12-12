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
    ];

    [Theory]
    [MemberData(nameof(SpeedFeatureCases))]
    public void Speed_features_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("speed-features")[index];
        JsonElement output = vector.GetProperty("out");
        SpeedFeatures features = SpeedFeatures.ForAllIntra(vector.GetProperty("in").GetProperty("speed").GetInt32());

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
