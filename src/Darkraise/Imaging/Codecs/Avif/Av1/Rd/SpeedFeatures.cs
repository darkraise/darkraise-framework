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
}
