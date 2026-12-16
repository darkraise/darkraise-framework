/*
 * av1_vectors: libaom 3.14.1's own functions on seeded inputs, printed as JSON test vectors for the AV1 port
 * (built by avif_build.py against the pinned libaom's sources; av1_vectors.py writes the files).
 *
 *   av1_vectors <kernel>   print {"kernel": k, "libaom": version, "cases": [{"in": ..., "out": ...}, ...]}
 *
 * Kernels:
 *   entenc          the range encoder through aom_writer: "in" {"adapt": 0|1, "cdfs": [[icdf..., count]], "ops":
 *                   [[0, cdf, symbol] aom_write_symbol (adapting when adapt is 1, else aom_write_cdf) | [1, bit]
 *                   aom_write_bit | [2, value, bits] aom_write_literal]}, "out" the bytes after aom_stop_encode in
 *                   lowercase hex, "cdfs" the CDFs after the last op; CDFs are libaom's stored form (32768 minus the
 *                   cumulative probability, then 0, then the adaptation counter)
 *   obu-header      aom_codec_get_global_headers after one frame (the sequence header OBU, header included) for a
 *                   grid of sizes, depths, layouts, ranges, CICP values, still/sequence and speeds 6 and 9
 *   speed-features  the all-intra speed-feature fields after one frame at speeds 6 and 9, sizes and quantizers
 *   txb             av1_write_coeffs_txb on seeded TX_8X8 DCT_DCT blocks of an intra DC_PRED block, luma or chroma,
 *                   with the default CDFs of a seeded base_qindex: "in" {"qindex", "plane", "skip_ctx", "dc_sign_ctx",
 *                   "eob", "coeffs" (64, libaom's column-major order)}, "out" {"bytes" after aom_stop_encode in hex,
 *                   "entropy_ctx" av1_get_txb_entropy_context}
 *   rgb2yuv         libavif's avifImageRGBToYUV (its built-in path: no libyuv, no libsharpyuv) on seeded 17x9 images:
 *                   "in" {"matrix" (CICP 6, 1, 9 or 0), "range" "full"|"limited", "depth" 8|10|12, "layout"
 *                   "420"|"422"|"444"|"mono", "rgb_depth" 8 for depth 8 else 16, "width", "height", "pixels" the
 *                   samples row by row (RGBA, or gray for mono)}, "out" {"y", "u", "v" (absent for mono), "a" (absent
 *                   for mono)}: each plane row by row at its own size; identity is coded 4:4:4 and 4:0:0 only, as
 *                   libavif refuses it subsampled
 *   yuv-to-rgb      libavif's avifImageYUVToRGB (built-in path, avifRGBImageSetDefaults' options: bilinear upsampling)
 *                   on seeded 17x9 and 16x10 images, the RGB 8-bit for 8-bit images and 16-bit above, gray for mono:
 *                   "in" {"matrix", "primaries", "range", "luma_depth", "chroma_depth", "layout", "alpha"
 *                   "none"|"full"|"limited", "premultiplied" 0|1, "width", "height", "y", "u", "v" (absent for mono), "a"
 *                   (when alpha)}, each plane row by row at its own size and depth; chroma of another depth is brought
 *                   to the luma depth by C4's shift and limited alpha widened by avifLimitedToFullY before libavif
 *                   converts; "out" {"rgb_depth", "channels", "pixels" row by row} or {"refused" the result string}
 *   rd-math         the RD arithmetic the all-intra speed-6 and speed-9 paths reach, one "site" per case (av1_vectors.py
 *                   holds the site table, every libaom transcendental call with why it is or is not reached):
 *                   "rd-mult" av1_compute_rd_mult for a key frame at tune=psnr ("in" qindex, depth and dc_q, the
 *                   av1_dc_quant_QTX step; "out" value), "log-dc-q-square" log1pf((float)(dc_q * dc_q) / 256.0f) with
 *                   dc_q shifted to 8 bits, "log-source-variance" log1pf((float)variance) ("out" bits, the float's IEEE
 *                   bits), "lapndz" av1_model_rd_from_var_lapndz ("in" var, n_log2, qstep; "out" rate, dist)
 *   scan            per transform size ("in" {"size"}, TX_SIZE order): "out" {"default", "mrow", "mcol"} the three scans of
 *                   av1_scan_orders, "kinds" which of them each TX_TYPE uses (0, 1, 2), "nz_map_ctx_offset" the size's
 *                   av1_nz_map_ctx_offset row; every array holds the 32-capped coded size's entries
 *   fwd-txfm        av1_fwd_txfm2d_<size>_c for every size, every type intra allows at it (av1_ext_tx_used of
 *                   av1_get_ext_tx_set_type, full set) and depths 8, 10 and 12, eight residual patterns each, plus
 *                   av1_fwht4x4_c ("wht" 1): "in" {"size", "type", "wht", "depth", "pattern", "seed", "stride"}, the
 *                   residual being residual_block(pattern) after seed(seed), row by row at the stride; "out" {"fnv"
 *                   FNV-1a 64 of the coded coefficients (the 32-capped count, int32 little endian), "head" the first 8}
 *   inv-txfm        av1_inv_txfm2d_add_<size>_c (av1_highbd_iwht4x4_add for "wht" 1) over the same grid: the residual's
 *                   own forward transform, quantised at a seeded qindex (wht: 0) and cut at a seeded eob, dequantised as
 *                   decodetxb.c does; "in" adds "qindex", "dc_q", "ac_q", "shift" (av1_get_tx_scale), "eob", "levels"
 *                   (signed, scan order, eob of them) and "dest_seed" (the prediction is prediction_block(pattern)
 *                   after seed(dest_seed), row by row at the stride); "out" {"fnv" of the w x h result (uint16 little
 *                   endian, row by row), "head" its first row's first 8 samples}
 *   quant           av1_quantize_fp_facade and av1_quantize_b_facade (their highbd forms above 8 bits; no quantisation
 *                   matrix, quant_b_adapt 0) with av1_build_quantizer's tables, on the forward transform of
 *                   residual_block(pattern) after seed(seed) (av1_fwht4x4_c when "wht" is 1), for every size at qindex 0,
 *                   1, 60, 128 and 255 and depths 8, 10 and 12: "in" {"size", "type", "wht", "depth", "pattern", "seed",
 *                   "stride", "qindex", "kind" "fp"|"b"}, "out" {"eob", "qfnv" and "dqfnv" (FNV-1a 64 of the coded
 *                   qcoeffs and dqcoeffs, int32 little endian), "qhead", "dqhead" (their first 8)}
 *   intra-pred      av1_predict_intra_block on a seeded 160x160 plane (lowbd at 8 bits, highbd at 10 and 12) with the
 *                   block at row and column 16: "in" {"seed", "depth", "size", "mode", "delta" (coded, -3..3),
 *                   "filter" (FILTER_INTRA_MODES for none), "bsize", "partition", "mi_row", "mi_col", "mi_rows",
 *                   "mi_cols", "ss_x", "ss_y", "have_top", "have_left", "wpx", "hpx", "row_off", "col_off",
 *                   "edge_filter", "edge_type"}; the plane is next(max + 1) row by row after seed(seed); "out" {"fnv"
 *                   of the w x h prediction (uint16 little endian)}
 *   intra-edge      "in" {"op": "filter", "sz", "strength", "depth", "seed"} -> {"fnv" of the sz filtered samples};
 *                   {"op": "upsample", "sz", "depth", "seed"} (p[-1..sz-1] seeded) -> {"fnv" of p[-2..2 sz - 2]};
 *                   {"op": "choice", "bs0", "bs1", "delta", "type"} -> {"strength" of intra_edge_filter_strength,
 *                   "upsample" of av1_use_intra_edge_upsample}
 *   optimize-b      av1_optimize_txb on the fp quantisation of a seeded block (as quant), with the coefficient costs
 *                   av1_fill_coeff_costs derives from the default CDFs of the case's qindex: "in" adds "plane",
 *                   "sharpness", "chroma_rd_mult" (use_chroma_trellis_rd_mult), "rdmult" (x->rdmult, av1_compute_rd_mult
 *                   of a key frame), "txb_skip_ctx", "dc_sign_ctx", "tx_type_cost" (the intra tx type cost libaom adds,
 *                   0 where it adds none), "quant_eob" and "costs" {"txb_skip" [13][2], "base_eob" [4][3], "base" [42][8],
 *                   "eob_extra" [9][2], "dc_sign" [3][2], "lps" [21][26], "eob" [2][11], each flattened row by row, of
 *                   the size's entropy context and the plane type}; "out" {"eob", "rate", "entropy_ctx", "qfnv",
 *                   "dqfnv", "qhead", "dqhead"}
 *   cfl             cfl_store_tx and av1_cfl_predict_block (libaom's lowbd path at 8 bits, highbd at 10 and 12) for every
 *                   luma block size of at most 32x32 whose chroma block exists at the layout (4:4:4 every size, 4:2:0
 *                   and 4:2:2 sizes of at least 8x8), every luma transform depth, the stored region all of the block's
 *                   transforms or the seeded top-left rows and columns of them: "in" {"seed", "depth", "ss_x", "ss_y",
 *                   "bsize", "luma_tx", "stored_rows", "stored_cols" (in transforms), "chroma_tx", "dc"}; the 32x32 luma
 *                   block is next(max + 1) row by row after seed(seed), the prediction before CfL is "dc" everywhere;
 *                   "out" {"q3" fnv of the padded subsampled luma (chroma_tx's w x h, uint16), "ac" fnv of the average-
 *                   subtracted buffer (int16), "pred" the fnv of the U prediction (uint16) for alpha_q3 -16..16}
 *
 *   costs           av1_fill_mode_rates (key frame, filter intra on) and av1_fill_coeff_costs over the default CDFs of
 *                   qindex 10, 40, 100 and 200 (one per coefficient CDF context): "in" {"qindex"}, "out" the ModeCosts
 *                   tables a key frame reads, each flattened row by row (y_mode over the five kf contexts, tx_size
 *                   MAX_TX_DEPTH + 1 entries a row) ("partition", "skip_txfm", "y_mode", "uv_mode",
 *                   "filter_intra_mode", "filter_intra", "cfl", "tx_size", "intra_tx_type", "angle_delta"), "coeff" one
 *                   object per TX_SIZES entropy context and plane type (as optimize-b's "costs") and "eob" one per eob
 *                   group (txsize_log2_minus4) and plane type
 *   dist            on seeded blocks at depths 8, 10 and 12: "op" "pixels" (every block size up to 64x64; "a" is
 *                   next(max + 1) and "b" centre + next(2 spread + 1) - spread clamped, both h rows at the stride after
 *                   seed(seed), a then b per sample) -> aom_sse/aom_highbd_sse and aom_variance<W>x<H> (lowbd at 8,
 *                   highbd_<depth> above) with its sse; "op" "hadamard" (TX_4X4 to TX_32X32, k 0 to 2: range 1 + next(max) below
 *                   k 2, else max; the residual next(2 range + 1) - range at the stride) -> av1_quick_txfm with use_hadamard, its fnv (int32) and aom_satd, plus at
 *                   8 bits aom_hadamard_lp_8x8/16x16 ("lp_fnv" int16, "lp_satd"); "op" "block-error" (count
 *                   coefficients next(2 range + 1) - range, each dequantised value the coefficient plus next(129) - 64)
 *                   -> av1_block_error (8) or av1_highbd_block_error with ssz
 *   intra-search    seeded 8-bit 4:2:0 64x64 frames (one superblock, so the default CDFs' costs hold; each plane four
 *                   quadrants of intra_search_plane's patterns) at speeds 6 and 9, encoded with deltaq-mode=0, seeds drawn
 *                   until each speed has 16 cases of side 16 and 16 of side 32: "in" {"seed", "speed", "side", "cq", "y",
 *                   "u", "v" the planes in hex}; "out", from the first intra block search of side x side with an above
 *                   and a left neighbour (the hook avif_build.py adds to av1_rd_pick_intra_mode_sb and
 *                   av1_nonrd_pick_intra_mode): the chosen modes, angle deltas, filter intra, CfL signs and index, tx
 *                   size and first tx type, rate, distortion, rdcost, rdmult, source variance, the speed features
 *                   searched, and what the search reads around the block (position, partition, the neighbours' modes,
 *                   skip flags and tx sizes, the tx size contexts, and per plane the entropy contexts and the
 *                   reconstruction above and to the left)
 *   loopfilter      aom_lpf_{vertical,horizontal}_{4,6,8,14}_c at depth 8 and aom_highbd_lpf_* at 10 and 12 on seeded
 *                   16x4 (vertical) or 4x16 (horizontal) blocks whose edge lies between samples 7 and 8, every level
 *                   0 to 63 with the sharpness (level + length + depth) % 8: "in" {"depth", "length", "dir" 0 vertical
 *                   1 horizontal, "level", "sharpness", "px" the block in memory order}, "out" {"mblim", "lim",
 *                   "hev_thr" (av1_loop_filter_init's thresholds), "px" after the filter}
 *   lpf-search      the loop filter levels av1_pick_filter_level chooses (CDEF and restoration off): per
 *                   speed 4 seeded 8-bit 4:2:0 128x128 frames of the partition patterns ("in" {"seed", "speed", "cq",
 *                   "depth" 8, "y", "u", "v"}) with the frame OBU's size and the squared error of libaom's decoded frame
 *                   per plane (partition's first 4 frames), and 3 frames of the seeded pattern at depths 8 (cq 63), 10
 *                   and 12 ("in" {"speed", "cq", "depth"});
 *                   "out" {"base_qindex", "filter_level" [level0, level1, u, v], "sharpness"[, "frame_bytes", "sse"]}
 *   cdef            av1_cdef_filter_fb (cdef_find_dir_c and cdef_filter_16_*_c) on seeded windows of 1 to 3 blocks a
 *                   side, every layout (luma, 4:2:0, 4:2:2 and 4:4:4 chroma, both chroma planes) with every primary
 *                   strength 0-15 and signalled secondary strength 0-3, depths 8, 10 and 12, damping 3-6, frame edges
 *                   (CDEF_VERY_LARGE beyond a seeded set of sides) and seeded skipped blocks: "in" {"depth", "pli",
 *                   "xdec", "ydec", "level", "sec" (the filter's 0, 1, 2 or 4), "damping", "blocks" [[by, bx]...],
 *                   "dir" (chroma: the luma directions), "width", "height", "window" (16-bit hex, the block area with
 *                   2 rows and 8 columns of border)}, "out" {"dst" (16-bit hex, 0 outside the listed blocks), "dir",
 *                   "var" (luma)}
 *   cdef-search     av1_cdef_search and av1_cdef_frame as libaom runs them (CDEF on, restoration off by the speed
 *                   features): per speed 4 seeded 8-bit 4:2:0 128x128 frames of the partition patterns, a 104x80 frame
 *                   and 64x64 frames over the other layouts and depths, each encoded twice, CDEF off then on: "in"
 *                   {"speed", "cq", "width", "height", "depth", "layout", "y", "u", "v" (the source), "recon" {"y",
 *                   "u", "v"} (the CDEF-off frame decoded, hex 8-bit or 16-bit big-endian), "skip" (skip_txfm per 4x4,
 *                   '0'/'1' in raster order)}, "out" {"base_qindex", "rdmult", "damping", "bits", "strengths",
 *                   "uv_strengths", "sb" (cdef_strength per 64x64, -1 where every block skips), "hash" (FNV-1a 64 of
 *                   the CDEF-on frame decoded, 2 little-endian bytes per sample, planes in order)}; then speed 9 from-Q
 *                   frames of the seeded pattern ("in" {"speed", "cq", "depth"}, "out" without the planes and hash)
 *   quality-map     libavif's quality on libaom, end to end: a seeded 64x64 4:2:0 8-bit image encoded through
 *                   avifEncoderWrite at each quality 0-100 (speed 6, one thread, tune=psnr, palette and intra block
 *                   copy off, as avif_reference drives it) and the file's mdat decoded by libaom: "in" {"quality"},
 *                   "out" {"base_qindex"} (AOMD_GET_LAST_QUANTIZER)
 *   film-grain      av1_add_film_grain on seeded pictures of every layout (4:0:0 as libaom decodes it, an I420 image
 *                   flagged monochrome) at depths 8 (8-bit images) and 10 and 12 (16-bit), odd and even sizes of 1 to 4
 *                   32-row bands, with seeded parameters within the ranges film_grain_params() codes (scaling points,
 *                   chroma from luma, AR lag 0-3, shifts, multipliers, overlap, clipping, the identity matrix): "in"
 *                   {"layout", "depth", "width", "height", "identity", "pattern", "picture" (the picture's seed), "grain"
 *                   {"seed", "y", "cb", "cr" ([[value, scaling]...]), "csfl", "scaling_shift", "lag", "ar_y", "ar_cb",
 *                   "ar_cr" (the coded coefficients minus 128), "ar_shift", "grain_scale_shift", "cb_mult",
 *                   "cb_luma_mult", "cb_offset", "cr_mult", "cr_luma_mult", "cr_offset", "overlap", "clip"}}, "out"
 *                   {"y", "u", "v"}: FNV-1a 64 of each plane at its own size, 2 little-endian bytes per sample (u and v
 *                   null for 4:0:0); the picture's samples come from seed(picture) and next(), plane by plane, row by
 *                   row: pattern 0 next(max + 1), 1 0 or max by next(2), 2 a level next(max + 1) drawn once per plane
 *                   plus next(17) - 8, clamped
 *
 * Every encoder is all-intra, one thread, end usage Q, tune=psnr, palette and intra block copy off, as
 * avif_reference drives libaom through libavif, with deltaq-mode=0 and enable-cdef=1 (CDEF stays off where a kernel
 * turns the loop filters off). av1_vectors_compressor is the accessor avif_build.py adds to
 * av1_cx_iface.c, because the codec's private context is defined only there.
 */
#include <inttypes.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "aom/aom_decoder.h"
#include "aom/aom_encoder.h"
#include "aom/aomdx.h"
#include "avif/avif.h"
#include "aom/aomcx.h"
#include "aom_dsp/bitwriter.h"
#include "av1/common/entropy.h"
#include "av1/common/entropymode.h"
#include "av1/common/scan.h"
#include "av1/encoder/av1_quantize.h"
#include "av1/encoder/encodemb.h"
#include "av1/encoder/encoder.h"
#include "av1/encoder/encodetxb.h"
#include "av1/encoder/hybrid_fwd_txfm.h"
#include "config/aom_dsp_rtcd.h"
#include "av1/encoder/rd.h"
#include "av1/encoder/txb_rdopt.h"
#include "av1/common/quant_common.h"
#include "av1/common/av1_txfm.h"
#include "av1/common/idct.h"
#include "av1/common/txb_common.h"
#include "config/av1_rtcd.h"
#include "config/aom_config.h"
#include "av1/common/reconintra.h"
#include "av1/common/cfl.h"
#include "av1/common/cdef.h"
#include "av1/encoder/pickcdef.h"
#include "av1/decoder/grain_synthesis.h"

/* reconintra.c again under renamed exports, for its file-static intra_edge_filter_strength. */
#define av1_dr_prediction_z1_c vectors_av1_dr_prediction_z1_c
#define av1_dr_prediction_z2_c vectors_av1_dr_prediction_z2_c
#define av1_dr_prediction_z3_c vectors_av1_dr_prediction_z3_c
#define av1_highbd_dr_prediction_z1_c vectors_av1_highbd_dr_prediction_z1_c
#define av1_highbd_dr_prediction_z2_c vectors_av1_highbd_dr_prediction_z2_c
#define av1_highbd_dr_prediction_z3_c vectors_av1_highbd_dr_prediction_z3_c
#define av1_filter_intra_taps vectors_av1_filter_intra_taps
#define av1_filter_intra_predictor_c vectors_av1_filter_intra_predictor_c
#define av1_filter_intra_edge_c vectors_av1_filter_intra_edge_c
#define av1_upsample_intra_edge_c vectors_av1_upsample_intra_edge_c
#define av1_highbd_filter_intra_edge_c vectors_av1_highbd_filter_intra_edge_c
#define av1_highbd_upsample_intra_edge_c vectors_av1_highbd_upsample_intra_edge_c
#define av1_predict_intra_block vectors_av1_predict_intra_block
#define av1_predict_intra_block_facade vectors_av1_predict_intra_block_facade
#define av1_init_intra_predictors vectors_av1_init_intra_predictors
#include "av1/common/reconintra.c"
#undef av1_dr_prediction_z1_c
#undef av1_dr_prediction_z2_c
#undef av1_dr_prediction_z3_c
#undef av1_highbd_dr_prediction_z1_c
#undef av1_highbd_dr_prediction_z2_c
#undef av1_highbd_dr_prediction_z3_c
#undef av1_filter_intra_taps
#undef av1_filter_intra_predictor_c
#undef av1_filter_intra_edge_c
#undef av1_upsample_intra_edge_c
#undef av1_highbd_filter_intra_edge_c
#undef av1_highbd_upsample_intra_edge_c
#undef av1_predict_intra_block
#undef av1_predict_intra_block_facade
#undef av1_init_intra_predictors

struct AV1_COMP * av1_vectors_compressor(aom_codec_ctx_t * ctx);

static uint64_t rng_state;

static void seed(uint64_t value)
{
    rng_state = value * 0x9E3779B97F4A7C15ull + 1;
}

static uint32_t next(uint32_t bound)
{
    rng_state ^= rng_state << 13;
    rng_state ^= rng_state >> 7;
    rng_state ^= rng_state << 17;
    return (uint32_t)((rng_state >> 11) % bound);
}

static void print_hex(const uint8_t * data, size_t size)
{
    putchar('"');
    for (size_t i = 0; i < size; ++i) {
        printf("%02x", data[i]);
    }
    putchar('"');
}

/* ---- entenc ---- */

#define MAX_CDFS 4
#define MAX_OPS 400

static void random_cdf(aom_cdf_prob * cdf, int nsymbs)
{
    /* nsymbs - 1 distinct cut points in [1, 32767], sorted. */
    int cuts[16];
    int count = 0;
    while (count < nsymbs - 1) {
        int value = 1 + (int)next(32767);
        int seen = 0;
        for (int i = 0; i < count; ++i) {
            seen |= cuts[i] == value;
        }
        if (!seen) {
            cuts[count++] = value;
        }
    }
    for (int i = 1; i < count; ++i) {
        for (int j = i; j > 0 && cuts[j - 1] > cuts[j]; --j) {
            int t = cuts[j];
            cuts[j] = cuts[j - 1];
            cuts[j - 1] = t;
        }
    }
    for (int i = 0; i < nsymbs - 1; ++i) {
        cdf[i] = (aom_cdf_prob)(CDF_PROB_TOP - cuts[i]);
    }
    cdf[nsymbs - 1] = 0;
    cdf[nsymbs] = 0;
}

static void entenc_case(int index)
{
    seed(1000 + (uint64_t)index);
    int adapt = index % 2;
    int cdf_count = 1 + (int)next(MAX_CDFS);
    int sizes[MAX_CDFS];
    aom_cdf_prob cdfs[MAX_CDFS][17];
    for (int c = 0; c < cdf_count; ++c) {
        sizes[c] = 2 + (int)next(15);
        random_cdf(cdfs[c], sizes[c]);
    }
    int op_count = index < 4 ? index * 3 : 1 + (int)next(MAX_OPS);
    int ops[MAX_OPS][3];
    for (int i = 0; i < op_count; ++i) {
        int kind = next(10) < 7 ? 0 : (int)next(2) + 1;
        ops[i][0] = kind;
        if (kind == 0) {
            ops[i][1] = (int)next((uint32_t)cdf_count);
            ops[i][2] = (int)next((uint32_t)sizes[ops[i][1]]);
        } else if (kind == 1) {
            ops[i][1] = (int)next(2);
            ops[i][2] = 0;
        } else {
            ops[i][2] = 1 + (int)next(16);
            ops[i][1] = (int)next(1u << ops[i][2]);
        }
    }

    printf("{\"in\": {\"adapt\": %d, \"cdfs\": [", adapt);
    for (int c = 0; c < cdf_count; ++c) {
        printf(c ? ", [" : "[");
        for (int i = 0; i <= sizes[c]; ++i) {
            printf(i ? ", %u" : "%u", cdfs[c][i]);
        }
        printf("]");
    }
    printf("], \"ops\": [");
    for (int i = 0; i < op_count; ++i) {
        if (ops[i][0] == 1) {
            printf(i ? ", [1, %d]" : "[1, %d]", ops[i][1]);
        } else {
            printf(i ? ", [%d, %d, %d]" : "[%d, %d, %d]", ops[i][0], ops[i][1], ops[i][2]);
        }
    }
    printf("]}, \"out\": ");

    static uint8_t buffer[1 << 16];
    aom_writer writer;
    memset(&writer, 0, sizeof(writer));
    writer.allow_update_cdf = (uint8_t)adapt;
    aom_start_encode(&writer, buffer);
    for (int i = 0; i < op_count; ++i) {
        if (ops[i][0] == 0) {
            if (adapt) {
                aom_write_symbol(&writer, ops[i][2], cdfs[ops[i][1]], sizes[ops[i][1]]);
            } else {
                aom_write_cdf(&writer, ops[i][2], cdfs[ops[i][1]], sizes[ops[i][1]]);
            }
        } else if (ops[i][0] == 1) {
            aom_write_bit(&writer, ops[i][1]);
        } else {
            aom_write_literal(&writer, ops[i][1], ops[i][2]);
        }
    }
    if (aom_stop_encode(&writer) < 0) {
        fprintf(stderr, "av1_vectors: aom_stop_encode failed in case %d\n", index);
        exit(1);
    }
    print_hex(buffer, writer.pos);
    printf(", \"cdfs\": [");
    for (int c = 0; c < cdf_count; ++c) {
        printf(c ? ", [" : "[");
        for (int i = 0; i <= sizes[c]; ++i) {
            printf(i ? ", %u" : "%u", cdfs[c][i]);
        }
        printf("]");
    }
    printf("]}");
}

static void entenc(void)
{
    for (int i = 0; i < 96; ++i) {
        printf(i ? ",\n" : "\n");
        entenc_case(i);
    }
}

/* ---- encoder cases ---- */

enum layout { MONO, Y420, Y422, Y444 };
static const char * layout_names[] = { "mono", "420", "422", "444" };

struct settings {
    int width, height, depth, layout, full_range, matrix, primaries, transfer, still, speed, cq;
};

static void fail_codec(aom_codec_ctx_t * codec, const char * what)
{
    fprintf(stderr, "av1_vectors: %s: %s (%s)\n", what, aom_codec_error(codec),
            aom_codec_error_detail(codec) ? aom_codec_error_detail(codec) : "");
    exit(1);
}

/* A kernel's own source planes (row-major at the plane width): 8-bit, or 16-bit above 8 bits. */
static const uint8_t * custom_planes[3];
static const uint16_t * custom_planes16[3];
/* partition's loop filters off (loop filter, CDEF, restoration), lpf-search's CDEF and restoration off, and the frame
   packet both keep. */
static int filters_off;
static int cdef_lr_off;
static uint8_t captured[1 << 20];
static size_t captured_size;

/* Opens an encoder as avif_reference drives libaom and encodes one frame of a seeded pattern. */
static void encode_one(aom_codec_ctx_t * codec, const struct settings * s)
{
    aom_codec_iface_t * iface = aom_codec_av1_cx();
    aom_codec_enc_cfg_t cfg;
    if (aom_codec_enc_config_default(iface, &cfg, AOM_USAGE_ALL_INTRA) != AOM_CODEC_OK) {
        fprintf(stderr, "av1_vectors: no all-intra configuration\n");
        exit(1);
    }
    cfg.g_w = (unsigned)s->width;
    cfg.g_h = (unsigned)s->height;
    cfg.g_threads = 1;
    cfg.g_bit_depth = (aom_bit_depth_t)s->depth;
    cfg.g_input_bit_depth = (unsigned)s->depth;
    cfg.g_profile = s->depth == 12 || s->layout == Y422 ? 2 : s->layout == Y444 ? 1 : 0;
    cfg.monochrome = s->layout == MONO;
    cfg.g_limit = s->still ? 1 : 0;
    cfg.rc_end_usage = AOM_Q;
    cfg.rc_min_quantizer = (unsigned)s->cq;
    cfg.rc_max_quantizer = (unsigned)s->cq;
    if (aom_codec_enc_init(codec, iface, &cfg, s->depth > 8 ? AOM_CODEC_USE_HIGHBITDEPTH : 0) != AOM_CODEC_OK) {
        fail_codec(codec, "aom_codec_enc_init");
    }
    if (aom_codec_control(codec, AOME_SET_CPUUSED, s->speed) != AOM_CODEC_OK ||
        aom_codec_control(codec, AOME_SET_CQ_LEVEL, s->cq) != AOM_CODEC_OK ||
        aom_codec_control(codec, AOME_SET_TUNING, AOM_TUNE_PSNR) != AOM_CODEC_OK ||
        aom_codec_control(codec, AV1E_SET_COLOR_RANGE, s->full_range) != AOM_CODEC_OK ||
        aom_codec_control(codec, AV1E_SET_MATRIX_COEFFICIENTS, s->matrix) != AOM_CODEC_OK ||
        aom_codec_control(codec, AV1E_SET_COLOR_PRIMARIES, s->primaries) != AOM_CODEC_OK ||
        aom_codec_control(codec, AV1E_SET_TRANSFER_CHARACTERISTICS, s->transfer) != AOM_CODEC_OK ||
        aom_codec_set_option(codec, "enable-palette", "0") != AOM_CODEC_OK ||
        aom_codec_set_option(codec, "enable-intrabc", "0") != AOM_CODEC_OK) {
        fail_codec(codec, "aom_codec_control");
    }
    if (aom_codec_set_option(codec, "deltaq-mode", "0") != AOM_CODEC_OK) {
        fail_codec(codec, "deltaq-mode");
    }
    if (!filters_off && !cdef_lr_off && aom_codec_set_option(codec, "enable-cdef", "1") != AOM_CODEC_OK) {
        fail_codec(codec, "enable-cdef");
    }
    if (filters_off && (aom_codec_set_option(codec, "loopfilter-control", "0") != AOM_CODEC_OK ||
                        aom_codec_set_option(codec, "enable-cdef", "0") != AOM_CODEC_OK ||
                        aom_codec_set_option(codec, "enable-restoration", "0") != AOM_CODEC_OK)) {
        fail_codec(codec, "filters off");
    }
    if (cdef_lr_off && (aom_codec_set_option(codec, "enable-cdef", "0") != AOM_CODEC_OK ||
                        aom_codec_set_option(codec, "enable-restoration", "0") != AOM_CODEC_OK)) {
        fail_codec(codec, "cdef and restoration off");
    }

    aom_img_fmt_t format = s->layout == Y444 ? AOM_IMG_FMT_I444 : s->layout == Y422 ? AOM_IMG_FMT_I422 : AOM_IMG_FMT_I420;
    if (s->depth > 8) {
        format |= AOM_IMG_FMT_HIGHBITDEPTH;
    }
    aom_image_t * image = aom_img_alloc(NULL, format, (unsigned)s->width, (unsigned)s->height, 1);
    if (!image) {
        fprintf(stderr, "av1_vectors: aom_img_alloc failed\n");
        exit(1);
    }
    image->bit_depth = (unsigned)s->depth;
    image->monochrome = s->layout == MONO;
    image->range = s->full_range ? AOM_CR_FULL_RANGE : AOM_CR_STUDIO_RANGE;
    seed((uint64_t)s->width * 31 + (uint64_t)s->height);
    int maximum = (1 << s->depth) - 1;
    for (int plane = 0; plane < 3; ++plane) {
        int plane_width = plane ? (s->width + (int)image->x_chroma_shift) >> image->x_chroma_shift : s->width;
        int plane_height = plane ? (s->height + (int)image->y_chroma_shift) >> image->y_chroma_shift : s->height;
        for (int y = 0; y < plane_height; ++y) {
            uint8_t * row = image->planes[plane] + (size_t)y * (size_t)image->stride[plane];
            for (int x = 0; x < plane_width; ++x) {
                int value = plane && s->layout == MONO ? (maximum + 1) / 2
                            : custom_planes16[0]          ? custom_planes16[plane][y * plane_width + x]
                            : custom_planes[0]            ? custom_planes[plane][y * plane_width + x]
                                : ((x * 3 + y * 5 + plane * 40) * maximum / 255 + (int)next(16)) % (maximum + 1);
                if (s->depth > 8) {
                    ((uint16_t *)row)[x] = (uint16_t)value;
                } else {
                    row[x] = (uint8_t)value;
                }
            }
        }
    }
    if (aom_codec_encode(codec, image, 0, 1, 0) != AOM_CODEC_OK) {
        fail_codec(codec, "aom_codec_encode");
    }
    aom_codec_iter_t iter = NULL;
    const aom_codec_cx_pkt_t * packet;
    captured_size = 0;
    while ((packet = aom_codec_get_cx_data(codec, &iter)) != NULL) {
        if (packet->kind == AOM_CODEC_CX_FRAME_PKT && captured_size + packet->data.frame.sz <= sizeof(captured)) {
            memcpy(captured + captured_size, packet->data.frame.buf, packet->data.frame.sz);
            captured_size += packet->data.frame.sz;
        }
    }
    aom_img_free(image);
}

static void print_settings(const struct settings * s)
{
    printf("{\"width\": %d, \"height\": %d, \"depth\": %d, \"layout\": \"%s\", \"fullRange\": %d, \"matrix\": %d, "
           "\"primaries\": %d, \"transfer\": %d, \"still\": %d, \"speed\": %d, \"cq\": %d}",
           s->width, s->height, s->depth, layout_names[s->layout], s->full_range, s->matrix, s->primaries,
           s->transfer, s->still, s->speed, s->cq);
}

static void obu_header(void)
{
    /* width, height, still, full range, colour (0 CICP 1/13 with BT.601, 1 an ICC beside the CICP, 2 sRGB with the
     * identity matrix where the layout allows), speed; 8448 wide is above level 5.1 (level 6.0 at 30 fps). */
    static const int variants[][6] = {
        { 64, 48, 1, 0, 0, 6 },  { 1, 1, 1, 1, 0, 6 },   { 300, 17, 0, 0, 0, 6 }, { 2049, 9, 0, 1, 1, 6 },
        { 8448, 16, 1, 1, 0, 6 }, { 300, 17, 0, 1, 2, 9 }, { 64, 48, 1, 0, 2, 9 },
    };
    int index = 0;
    for (int depth = 8; depth <= 12; depth += 2) {
        for (int layout = MONO; layout <= Y444; ++layout) {
            for (int variant = 0; variant < (int)(sizeof(variants) / sizeof(variants[0])); ++variant) {
                const int * v = variants[variant];
                struct settings s = { v[0], v[1], depth, layout, v[3], 6, 1, 13, v[2], v[5], 32 };
                if (v[4] == 1) {
                    /* An ICC beside the CICP: primaries and transfer unspecified; identity where the layout allows. */
                    s.primaries = 2;
                    s.transfer = 2;
                    s.matrix = layout == Y444 ? 0 : 1;
                } else if (v[4] == 2 && layout == Y444) {
                    s.matrix = 0;
                }
                aom_codec_ctx_t codec;
                encode_one(&codec, &s);
                aom_fixed_buf_t * headers = aom_codec_get_global_headers(&codec);
                if (!headers) {
                    fail_codec(&codec, "aom_codec_get_global_headers");
                }
                printf(index++ ? ",\n{\"in\": " : "\n{\"in\": ");
                print_settings(&s);
                printf(", \"out\": ");
                print_hex((const uint8_t *)headers->buf, headers->sz);
                printf("}");
                free(headers->buf);
                free(headers);
                aom_codec_destroy(&codec);
            }
        }
    }
}

#define SPEED_FEATURE_FIELDS(X)                                                                                          \
    X(part_sf, partition_search_type) X(part_sf, fixed_partition_size) X(part_sf, prune_ext_partition_types_search_level) \
    X(part_sf, prune_part4_search) X(part_sf, ml_prune_partition) X(part_sf, ml_early_term_after_part_split_level)       \
    X(part_sf, less_rectangular_check_level) X(part_sf, use_square_partition_only_threshold)                            \
    X(part_sf, auto_max_partition_based_on_simple_motion) X(part_sf, default_min_partition_size)                         \
    X(part_sf, default_max_partition_size) X(part_sf, adjust_var_based_rd_partitioning)                                 \
    X(part_sf, partition_search_breakout_rate_thr) X(part_sf, partition_search_breakout_dist_thr)                       \
    X(part_sf, ml_partition_search_breakout_model_index)                                                                \
    X(part_sf, ml_4_partition_search_level_index) X(part_sf, simple_motion_search_prune_agg)                            \
    X(part_sf, simple_motion_search_prune_rect) X(part_sf, simple_motion_search_split)                                  \
    X(part_sf, simple_motion_search_early_term_none) X(part_sf, simple_motion_search_reduce_search_steps)               \
    X(part_sf, max_intra_bsize) X(part_sf, intra_cnn_based_part_prune_level) X(part_sf, ext_partition_eval_thresh)      \
    X(part_sf, ext_part_eval_based_on_cur_best) X(part_sf, rect_partition_eval_thresh)                                  \
    X(part_sf, prune_ext_part_using_split_info) X(part_sf, prune_rectangular_split_based_on_qidx)                       \
    X(part_sf, prune_rect_part_using_4x4_var_deviation) X(part_sf, prune_rect_part_using_none_pred_mode)                \
    X(part_sf, early_term_after_none_split) X(part_sf, ml_predict_breakout_level)                                       \
    X(part_sf, prune_sub_8x8_partition_level) X(part_sf, simple_motion_search_rect_split)                               \
    X(part_sf, reuse_prev_rd_results_for_part_ab) X(part_sf, reuse_best_prediction_for_part_ab)                         \
    X(part_sf, use_best_rd_for_pruning) X(part_sf, skip_non_sq_part_based_on_none)                                      \
    X(part_sf, disable_8x8_part_based_on_qidx) X(part_sf, prune_h_or_v_4part_using_sms_info)                            \
    X(part_sf, split_partition_penalty_level) X(intra_sf, intra_pruning_with_hog)                                       \
    X(intra_sf, chroma_intra_pruning_with_hog) X(intra_sf, disable_smooth_intra)                                        \
    X(intra_sf, prune_smooth_intra_mode_for_chroma) X(intra_sf, prune_filter_intra_level)                               \
    X(intra_sf, prune_palette_search_level) X(intra_sf, prune_luma_palette_size_search_level)                           \
    X(intra_sf, prune_chroma_modes_using_luma_winner) X(intra_sf, cfl_search_range)                                     \
    X(intra_sf, top_intra_model_count_allowed) X(intra_sf, adapt_top_model_rd_count_using_neighbors)                    \
    X(intra_sf, prune_luma_odd_delta_angles_in_intra) X(intra_sf, early_term_chroma_palette_size_search)                \
    X(tx_sf, intra_tx_size_search_init_depth_sqr) X(tx_sf, intra_tx_size_search_init_depth_rect)                        \
    X(tx_sf, tx_size_search_lgr_block) X(tx_sf, txb_split_cap) X(tx_sf, adaptive_txb_search_level)                      \
    X(tx_sf, model_based_prune_tx_search_level) X(tx_sf, refine_fast_tx_search_results) X(tx_sf, prune_tx_size_level)   \
    X(tx_sf, prune_intra_tx_depths_using_nn) X(tx_sf, use_rd_based_breakout_for_intra_tx_search)                        \
    X(tx_sf, use_chroma_trellis_rd_mult) X(rd_sf, simple_model_rd_from_var) X(rd_sf, tx_domain_dist_level)              \
    X(rd_sf, tx_domain_dist_thres_level) X(rd_sf, optimize_coefficients) X(rd_sf, use_mb_rd_hash)                       \
    X(rd_sf, perform_coeff_opt) X(winner_mode_sf, enable_winner_mode_for_coeff_opt)                                     \
    X(winner_mode_sf, enable_winner_mode_for_tx_size_srch) X(winner_mode_sf, tx_size_search_level)                      \
    X(winner_mode_sf, enable_winner_mode_for_use_tx_domain_dist) X(winner_mode_sf, multi_winner_mode_type)              \
    X(winner_mode_sf, dc_blk_pred_level) X(winner_mode_sf, prune_winner_mode_eval_level) X(lpf_sf, lpf_pick)            \
    X(lpf_sf, use_coarse_filter_level_search) X(lpf_sf, adaptive_luma_loop_filter_skip)                                 \
    X(lpf_sf, skip_loop_filter_using_filt_error) X(lpf_sf, cdef_pick_method) X(lpf_sf, zero_low_cdef_strengths)         \
    X(lpf_sf, adaptive_cdef_mode) X(lpf_sf, dual_sgr_penalty_level) X(lpf_sf, switchable_lr_with_bias_level)            \
    X(lpf_sf, enable_sgr_ep_pruning) X(lpf_sf, disable_loop_restoration_chroma)                                         \
    X(lpf_sf, disable_loop_restoration_luma) X(lpf_sf, min_lr_unit_size) X(lpf_sf, max_lr_unit_size)                    \
    X(lpf_sf, prune_wiener_based_on_src_var) X(lpf_sf, prune_sgr_based_on_wiener) X(lpf_sf, reduce_wiener_window_size)  \
    X(lpf_sf, disable_wiener_filter) X(lpf_sf, disable_sgr_filter) X(lpf_sf, disable_wiener_coeff_refine_search)        \
    X(lpf_sf, use_downsampled_wiener_stats)

/* The fields the intra searches read beyond SPEED_FEATURE_FIELDS. */
#define SPEED_FEATURE_SEARCH_FIELDS(X)                                                                                   \
    X(tx_sf, tx_type_search.prune_2d_txfm_mode) X(tx_sf, tx_type_search.fast_intra_tx_type_search)                      \
    X(tx_sf, tx_type_search.use_reduced_intra_txset) X(tx_sf, tx_type_search.use_skip_flag_prediction)                  \
    X(tx_sf, tx_type_search.ml_tx_split_thresh) X(tx_sf, tx_type_search.skip_tx_search)                                 \
    X(tx_sf, tx_type_search.prune_tx_type_using_stats) X(tx_sf, tx_type_search.prune_tx_type_est_rd)                    \
    X(tx_sf, tx_type_search.winner_mode_tx_type_pruning) X(rt_sf, prune_intra_mode_using_best_sad_so_far)               \
    X(rt_sf, prune_h_pred_using_best_mode_so_far) X(rt_sf, enable_intra_mode_pruning_using_neighbors)                   \
    X(rt_sf, prune_palette_search_nonrd) X(rt_sf, hybrid_intra_pickmode) X(rt_sf, use_nonrd_pick_mode)

static void speed_features(void)
{
    static const int sizes[][2] = { { 64, 64 }, { 352, 288 }, { 1280, 720 } };
    int index = 0;
    for (int speed = 6; speed <= 9; speed += 3) {
        for (int size = 0; size < 3; ++size) {
            for (int cq = 10; cq <= 50; cq += 40) {
                struct settings s = { sizes[size][0], sizes[size][1], 8, Y420, 1, 6, 1, 13, 1, speed, cq };
                aom_codec_ctx_t codec;
                encode_one(&codec, &s);
                const struct AV1_COMP * cpi = av1_vectors_compressor(&codec);
                if (!cpi) {
                    fprintf(stderr, "av1_vectors: the encoder has no compressor\n");
                    exit(1);
                }
                const SPEED_FEATURES * sf = &cpi->sf;
                printf(index++ ? ",\n{\"in\": " : "\n{\"in\": ");
                print_settings(&s);
                printf(", \"out\": {\"base_qindex\": %d, \"allow_screen_content_tools\": %d, \"cdef_control\": %d",
                       cpi->common.quant_params.base_qindex, cpi->common.features.allow_screen_content_tools,
                       cpi->oxcf.tool_cfg.cdef_control);
#define PRINT_FIELD(group, name) printf(", \"" #group "." #name "\": %d", (int)sf->group.name);
                SPEED_FEATURE_FIELDS(PRINT_FIELD)
                SPEED_FEATURE_SEARCH_FIELDS(PRINT_FIELD)
#undef PRINT_FIELD
                printf(", \"intra_y_mode_mask\": [%d, %d, %d, %d, %d], \"intra_uv_mode_mask\": [%d, %d, %d, %d, %d]",
                       sf->intra_sf.intra_y_mode_mask[0], sf->intra_sf.intra_y_mode_mask[1],
                       sf->intra_sf.intra_y_mode_mask[2], sf->intra_sf.intra_y_mode_mask[3],
                       sf->intra_sf.intra_y_mode_mask[4], sf->intra_sf.intra_uv_mode_mask[0],
                       sf->intra_sf.intra_uv_mode_mask[1], sf->intra_sf.intra_uv_mode_mask[2],
                       sf->intra_sf.intra_uv_mode_mask[3], sf->intra_sf.intra_uv_mode_mask[4]);
                printf("}}");
                aom_codec_destroy(&codec);
            }
        }
    }
}

/* ---- txb ---- */

static int txb_level(void)
{
    int r = (int)next(100);
    if (r < 40) return 0;
    if (r < 70) return 1;
    if (r < 85) return 2;
    if (r < 95) return 3 + (int)next(12);
    return 15 + (int)next(3000);
}

static void txb_case(int index)
{
    static AV1_COMMON cm;
    static FRAME_CONTEXT fc;
    static MACROBLOCK x;
    static CB_COEFF_BUFFER cb;
    static tran_low_t tcoeff[64];
    static uint16_t eobs[1];
    static uint8_t entropy[1];
    memset(&cm, 0, sizeof(cm));
    memset(&fc, 0, sizeof(fc));
    memset(&x, 0, sizeof(x));
    memset(&cb, 0, sizeof(cb));
    memset(tcoeff, 0, sizeof(tcoeff));
    seed(5000 + (uint64_t)index);
    const int qindex = 1 + (int)next(255);
    const int plane = (int)next(2);
    const int skip_ctx = plane == 0 ? (int)next(7) : 7 + (int)next(6);
    const int dc_sign_ctx = (int)next(3);
    cm.fc = &fc;
    cm.quant_params.base_qindex = qindex;
    av1_init_mode_probs(&fc);
    av1_default_coef_probs(&cm);

    MB_MODE_INFO mbmi;
    memset(&mbmi, 0, sizeof(mbmi));
    mbmi.mode = DC_PRED;
    mbmi.uv_mode = UV_DC_PRED;
    mbmi.ref_frame[0] = INTRA_FRAME;
    mbmi.ref_frame[1] = NONE_FRAME;
    mbmi.bsize = BLOCK_8X8;
    mbmi.tx_size = TX_8X8;
    MB_MODE_INFO * mi = &mbmi;
    TX_TYPE tx_type_map[1] = { DCT_DCT };
    MB_MODE_INFO_EXT_FRAME ext;
    memset(&ext, 0, sizeof(ext));
    x.e_mbd.mi = &mi;
    x.e_mbd.tile_ctx = &fc;
    x.e_mbd.tx_type_map = tx_type_map;
    x.e_mbd.tx_type_map_stride = 1;
    x.cb_coef_buff = &cb;
    x.mbmi_ext_frame = &ext;
    cb.tcoeff[plane] = tcoeff;
    cb.eobs[plane] = eobs;
    cb.entropy_ctx[plane] = entropy;

    const SCAN_ORDER * scan_order = get_scan(TX_8X8, DCT_DCT);
    const int eob = index % 8 == 0 ? 0 : 1 + (int)next(64);
    for (int c = 0; c < eob; ++c) {
        int level = txb_level();
        if (c == eob - 1 && level == 0) level = 1 + (int)next(4);
        tcoeff[scan_order->scan[c]] = next(2) ? -level : level;
    }
    eobs[0] = (uint16_t)eob;
    entropy[0] = (uint8_t)(skip_ctx | (dc_sign_ctx << DC_SIGN_CTX_SHIFT));

    uint8_t buffer[8192];
    aom_writer writer;
    memset(&writer, 0, sizeof(writer));
    writer.allow_update_cdf = 1;
    aom_start_encode(&writer, buffer);
    av1_write_coeffs_txb(&cm, &x, &writer, 0, 0, plane, 0, TX_8X8);
    if (aom_stop_encode(&writer) < 0) {
        fprintf(stderr, "av1_vectors: aom_stop_encode failed in txb case %d\n", index);
        exit(1);
    }
    printf(index ? ",\n{\"in\": " : "\n{\"in\": ");
    printf("{\"qindex\": %d, \"plane\": %d, \"skip_ctx\": %d, \"dc_sign_ctx\": %d, \"eob\": %d, \"coeffs\": [", qindex,
           plane, skip_ctx, dc_sign_ctx, eob);
    for (int i = 0; i < 64; ++i) printf(i ? ", %d" : "%d", (int)tcoeff[i]);
    printf("]}, \"out\": {\"bytes\": ");
    print_hex(buffer, writer.pos);
    printf(", \"entropy_ctx\": %d}}", av1_get_txb_entropy_context(tcoeff, scan_order, eob));
}

static void txb(void)
{
    for (int i = 0; i < 64; ++i) txb_case(i);
}

/* ---- rgb2yuv ---- */

static void print_plane(const char * name, const uint8_t * plane, uint32_t row_bytes, uint32_t width, uint32_t height,
                        int wide)
{
    printf(", \"%s\": [", name);
    for (uint32_t y = 0; y < height; ++y) {
        for (uint32_t x = 0; x < width; ++x) {
            const uint8_t * at = plane + (size_t)y * row_bytes;
            int value = wide ? ((const uint16_t *)at)[x] : at[x];
            printf(x == 0 && y == 0 ? "%d" : ", %d", value);
        }
    }
    printf("]");
}

static int rgb2yuv_case(int index, int matrix, int full_range, int depth, int layout)
{
    static const avifPixelFormat formats[] = { AVIF_PIXEL_FORMAT_YUV400, AVIF_PIXEL_FORMAT_YUV420,
                                               AVIF_PIXEL_FORMAT_YUV422, AVIF_PIXEL_FORMAT_YUV444 };
    const uint32_t width = 17, height = 9;
    const int rgb_depth = depth == 8 ? 8 : 16;
    const int max = (1 << rgb_depth) - 1;
    avifImage * image = avifImageCreate(width, height, (uint32_t)depth, formats[layout]);
    if (!image) {
        fprintf(stderr, "av1_vectors: avifImageCreate failed in rgb2yuv case %d\n", index);
        exit(1);
    }
    image->matrixCoefficients = (avifMatrixCoefficients)matrix;
    image->yuvRange = full_range ? AVIF_RANGE_FULL : AVIF_RANGE_LIMITED;
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.depth = (uint32_t)rgb_depth;
    rgb.format = layout == MONO ? AVIF_RGB_FORMAT_GRAY : AVIF_RGB_FORMAT_RGBA;
    rgb.chromaDownsampling = AVIF_CHROMA_DOWNSAMPLING_AVERAGE;
    rgb.avoidLibYUV = AVIF_TRUE;
    if (avifRGBImageAllocatePixels(&rgb) != AVIF_RESULT_OK) {
        fprintf(stderr, "av1_vectors: avifRGBImageAllocatePixels failed in rgb2yuv case %d\n", index);
        exit(1);
    }
    const uint32_t channels = layout == MONO ? 1 : 4;
    seed(7000 + (uint64_t)index);
    printf(index ? ",\n{\"in\": " : "\n{\"in\": ");
    printf("{\"matrix\": %d, \"range\": \"%s\", \"depth\": %d, \"layout\": \"%s\", \"rgb_depth\": %d, \"width\": %u, "
           "\"height\": %u, \"pixels\": [", matrix, full_range ? "full" : "limited", depth, layout_names[layout],
           rgb_depth, width, height);
    for (uint32_t y = 0; y < height; ++y) {
        for (uint32_t x = 0; x < width * channels; ++x) {
            uint32_t pick = next(8);
            int value = pick == 0 ? 0 : pick == 1 ? max : (int)next((uint32_t)max + 1);
            uint8_t * row = rgb.pixels + (size_t)y * rgb.rowBytes;
            if (rgb_depth > 8) {
                ((uint16_t *)row)[x] = (uint16_t)value;
            } else {
                row[x] = (uint8_t)value;
            }
            printf(x == 0 && y == 0 ? "%d" : ", %d", value);
        }
    }
    printf("]}, \"out\": {\"layout\": \"%s\"", layout_names[layout]);
    avifResult result = avifImageRGBToYUV(image, &rgb);
    if (result != AVIF_RESULT_OK) {
        fprintf(stderr, "av1_vectors: avifImageRGBToYUV failed in rgb2yuv case %d: %s\n", index, avifResultToString(result));
        exit(1);
    }
    const int wide = depth > 8;
    print_plane("y", image->yuvPlanes[AVIF_CHAN_Y], image->yuvRowBytes[AVIF_CHAN_Y], width, height, wide);
    if (layout != MONO) {
        const uint32_t cw = layout == Y444 ? width : (width + 1) / 2;
        const uint32_t ch = layout == Y420 ? (height + 1) / 2 : height;
        print_plane("u", image->yuvPlanes[AVIF_CHAN_U], image->yuvRowBytes[AVIF_CHAN_U], cw, ch, wide);
        print_plane("v", image->yuvPlanes[AVIF_CHAN_V], image->yuvRowBytes[AVIF_CHAN_V], cw, ch, wide);
        print_plane("a", image->alphaPlane, image->alphaRowBytes, width, height, wide);
    }
    printf("}}");
    avifRGBImageFreePixels(&rgb);
    avifImageDestroy(image);
    return index + 1;
}

static void rgb2yuv(void)
{
    static const int matrices[] = { 6, 1, 9, 0 };
    static const int layouts[] = { Y420, Y422, Y444, MONO };
    int index = 0;
    for (int m = 0; m < 4; ++m) {
        for (int range = 1; range >= 0; --range) {
            for (int depth = 8; depth <= 12; depth += 2) {
                for (int l = 0; l < 4; ++l) {
                    if (matrices[m] == 0 && (layouts[l] == Y420 || layouts[l] == Y422)) continue;
                    index = rgb2yuv_case(index, matrices[m], range, depth, layouts[l]);
                }
            }
        }
    }
}

/* ---- yuv-to-rgb ---- */

int avifLimitedToFullY(uint32_t depth, int v);

struct yuv2rgb_case {
    int matrix, primaries, full_range, luma_depth, chroma_depth, layout;
    int alpha; /* 0 none, 1 full range, 2 limited range */
    int premultiplied;
};

static void print_plane_ints(const char * name, const int * values, size_t count)
{
    printf("\"%s\": [", name);
    for (size_t i = 0; i < count; ++i) printf(i ? ", %d" : "%d", values[i]);
    printf("]");
}

static int seeded_sample(int max)
{
    uint32_t pick = next(8);
    return pick == 0 ? 0 : pick == 1 ? max : (int)next((uint32_t)max + 1);
}

/* C4: chroma brought to the luma depth before libavif converts at equal depths. The rounded shift of a maximum
   sample passes the luma maximum; libavif clamps such samples of a 16-bit plane, so an 8-bit one is clamped alike
   rather than wrapped. */
static int chroma_to_luma_depth(int value, int chroma_depth, int luma_depth)
{
    int d = chroma_depth - luma_depth;
    int converted = d == 0 ? value : d < 0 ? value << -d : (value + (1 << (d - 1))) >> d;
    return converted > (1 << luma_depth) - 1 ? (1 << luma_depth) - 1 : converted;
}

static int yuv2rgb_case(int index, struct yuv2rgb_case c)
{
    static const avifPixelFormat formats[] = { AVIF_PIXEL_FORMAT_YUV400, AVIF_PIXEL_FORMAT_YUV420,
                                               AVIF_PIXEL_FORMAT_YUV422, AVIF_PIXEL_FORMAT_YUV444 };
    const uint32_t width = 17 - (uint32_t)(index % 2), height = 9 + (uint32_t)(index % 2);
    const int luma_max = (1 << c.luma_depth) - 1, chroma_max = (1 << c.chroma_depth) - 1;
    const uint32_t cw = c.layout == MONO ? 0 : c.layout == Y444 ? width : (width + 1) / 2;
    const uint32_t ch = c.layout == MONO ? 0 : c.layout == Y420 ? (height + 1) / 2 : height;
    avifImage * image = avifImageCreate(width, height, (uint32_t)c.luma_depth, formats[c.layout]);
    if (!image || avifImageAllocatePlanes(image, c.alpha ? AVIF_PLANES_ALL : AVIF_PLANES_YUV) != AVIF_RESULT_OK) {
        fprintf(stderr, "av1_vectors: avifImage allocation failed in yuv-to-rgb case %d\n", index);
        exit(1);
    }
    image->matrixCoefficients = (avifMatrixCoefficients)c.matrix;
    image->colorPrimaries = (avifColorPrimaries)c.primaries;
    image->yuvRange = c.full_range ? AVIF_RANGE_FULL : AVIF_RANGE_LIMITED;
    image->alphaPremultiplied = c.premultiplied ? AVIF_TRUE : AVIF_FALSE;
    const int wide = c.luma_depth > 8;
    int * y = malloc(sizeof(int) * width * height);
    int * u = malloc(sizeof(int) * (cw * ch + 1));
    int * v = malloc(sizeof(int) * (cw * ch + 1));
    int * a = malloc(sizeof(int) * width * height);
    seed(9000 + (uint64_t)index);
    for (uint32_t j = 0; j < height; ++j) {
        for (uint32_t i = 0; i < width; ++i) {
            int value = seeded_sample(luma_max);
            y[j * width + i] = value;
            uint8_t * row = image->yuvPlanes[AVIF_CHAN_Y] + (size_t)j * image->yuvRowBytes[AVIF_CHAN_Y];
            if (wide) ((uint16_t *)row)[i] = (uint16_t)value; else row[i] = (uint8_t)value;
        }
    }
    for (int p = 1; p <= 2; ++p) {
        int * stored = p == 1 ? u : v;
        for (uint32_t j = 0; j < ch; ++j) {
            for (uint32_t i = 0; i < cw; ++i) {
                int value = seeded_sample(chroma_max);
                stored[j * cw + i] = value;
                int converted = chroma_to_luma_depth(value, c.chroma_depth, c.luma_depth);
                uint8_t * row = image->yuvPlanes[p] + (size_t)j * image->yuvRowBytes[p];
                if (wide) ((uint16_t *)row)[i] = (uint16_t)converted; else row[i] = (uint8_t)converted;
            }
        }
    }
    if (c.alpha) {
        for (uint32_t j = 0; j < height; ++j) {
            for (uint32_t i = 0; i < width; ++i) {
                uint32_t pick = next(4);
                int value = pick == 0 ? 0 : pick == 1 ? luma_max : (int)next((uint32_t)luma_max + 1);
                a[j * width + i] = value;
                /* avifImageLimitedToFullAlpha, which libavif applies when it decodes limited-range alpha. */
                int full = c.alpha == 2 ? avifLimitedToFullY((uint32_t)c.luma_depth, value) : value;
                uint8_t * row = image->alphaPlane + (size_t)j * image->alphaRowBytes;
                if (wide) ((uint16_t *)row)[i] = (uint16_t)full; else row[i] = (uint8_t)full;
            }
        }
    }
    static const char * alpha_names[] = { "none", "full", "limited" };
    printf(index ? ",\n{\"in\": {" : "\n{\"in\": {");
    printf("\"matrix\": %d, \"primaries\": %d, \"range\": \"%s\", \"luma_depth\": %d, \"chroma_depth\": %d, "
           "\"layout\": \"%s\", \"alpha\": \"%s\", \"premultiplied\": %d, \"width\": %u, \"height\": %u, ",
           c.matrix, c.primaries, c.full_range ? "full" : "limited", c.luma_depth, c.chroma_depth,
           layout_names[c.layout], alpha_names[c.alpha], c.premultiplied, width, height);
    print_plane_ints("y", y, (size_t)width * height);
    if (c.layout != MONO) {
        printf(", ");
        print_plane_ints("u", u, (size_t)cw * ch);
        printf(", ");
        print_plane_ints("v", v, (size_t)cw * ch);
    }
    if (c.alpha) {
        printf(", ");
        print_plane_ints("a", a, (size_t)width * height);
    }
    printf("}, \"out\": {");

    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.depth = wide ? 16 : 8;
    rgb.format = c.layout == MONO ? (c.alpha ? AVIF_RGB_FORMAT_GRAYA : AVIF_RGB_FORMAT_GRAY)
                                  : (c.alpha ? AVIF_RGB_FORMAT_RGBA : AVIF_RGB_FORMAT_RGB);
    rgb.avoidLibYUV = AVIF_TRUE;
    if (avifRGBImageAllocatePixels(&rgb) != AVIF_RESULT_OK) {
        fprintf(stderr, "av1_vectors: avifRGBImageAllocatePixels failed in yuv-to-rgb case %d\n", index);
        exit(1);
    }
    avifResult result = avifImageYUVToRGB(image, &rgb);
    if (result != AVIF_RESULT_OK) {
        printf("\"refused\": \"%s\"}}", avifResultToString(result));
    } else {
        const uint32_t channels = avifRGBImagePixelSize(&rgb) / (wide ? 2 : 1);
        printf("\"rgb_depth\": %u, \"channels\": %u, \"pixels\": [", rgb.depth, channels);
        for (uint32_t j = 0; j < height; ++j) {
            const uint8_t * row = rgb.pixels + (size_t)j * rgb.rowBytes;
            for (uint32_t i = 0; i < width * channels; ++i) {
                int value = wide ? ((const uint16_t *)row)[i] : row[i];
                printf(i == 0 && j == 0 ? "%d" : ", %d", value);
            }
        }
        printf("]}}");
    }
    free(y);
    free(u);
    free(v);
    free(a);
    avifRGBImageFreePixels(&rgb);
    avifImageDestroy(image);
    return index + 1;
}

static void yuv_to_rgb(void)
{
    static const int layouts[] = { Y420, Y422, Y444, MONO };
    int index = 0;
    struct yuv2rgb_case c;
    /* Every matrix libavif computes from Kr and Kb, at each range, depth and layout. */
    static const int coefficients[] = { 1, 6, 9 };
    for (int m = 0; m < 3; ++m)
        for (int range = 1; range >= 0; --range)
            for (int depth = 8; depth <= 12; depth += 2)
                for (int l = 0; l < 4; ++l) {
                    c = (struct yuv2rgb_case){ coefficients[m], 1, range, depth, depth, layouts[l], 0, 0 };
                    index = yuv2rgb_case(index, c);
                }
    /* Identity (4:4:4 and monochrome only) and YCgCo (full range only). */
    for (int range = 1; range >= 0; --range)
        for (int depth = 8; depth <= 12; depth += 2)
            for (int l = 2; l < 4; ++l) {
                c = (struct yuv2rgb_case){ 0, 1, range, depth, depth, layouts[l], 0, 0 };
                index = yuv2rgb_case(index, c);
            }
    for (int depth = 8; depth <= 12; depth += 2)
        for (int l = 0; l < 4; ++l) {
            c = (struct yuv2rgb_case){ 8, 1, 1, depth, depth, layouts[l], 0, 0 };
            index = yuv2rgb_case(index, c);
        }
    /* Chromaticity-derived coefficients from four primaries (2 is unspecified: BT.709's values). */
    static const int derived_primaries[] = { 9, 12, 1, 2 };
    int p = 0;
    for (int range = 1; range >= 0; --range)
        for (int depth = 8; depth <= 12; depth += 2)
            for (int l = 0; l < 3; l += 2) {
                c = (struct yuv2rgb_case){ 12, derived_primaries[p++ % 4], range, depth, depth, layouts[l], 0, 0 };
                index = yuv2rgb_case(index, c);
            }
    /* The other table entries, and matrices without one (BT.601's values). */
    static const int others[] = { 4, 5, 7, 2, 15 };
    for (int m = 0; m < 5; ++m) {
        c = (struct yuv2rgb_case){ others[m], 1, 1, 8, 8, Y420, 0, 0 };
        index = yuv2rgb_case(index, c);
        c = (struct yuv2rgb_case){ others[m], 1, 0, 10, 10, Y444, 0, 0 };
        index = yuv2rgb_case(index, c);
    }
    /* Alpha: full and limited range, straight and premultiplied, at each depth and layout. */
    for (int alpha = 1; alpha <= 2; ++alpha)
        for (int premultiplied = 0; premultiplied <= 1; ++premultiplied)
            for (int depth = 8; depth <= 12; depth += 2)
                for (int l = 0; l < 4; ++l) {
                    c = (struct yuv2rgb_case){ 6, 1, 0, depth, depth, layouts[l], alpha, premultiplied };
                    index = yuv2rgb_case(index, c);
                }
    /* Premultiplied alpha through the identity copy, identity's slow routine and YCgCo. */
    for (int alpha = 1; alpha <= 2; ++alpha)
        for (int premultiplied = 0; premultiplied <= 1; ++premultiplied) {
            c = (struct yuv2rgb_case){ 0, 1, 1, 8, 8, Y444, alpha, premultiplied };
            index = yuv2rgb_case(index, c);
        }
    c = (struct yuv2rgb_case){ 0, 1, 1, 10, 10, Y444, 1, 1 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 0, 1, 0, 12, 12, Y444, 2, 1 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 8, 1, 1, 8, 8, Y420, 1, 1 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 8, 1, 1, 10, 10, Y444, 2, 1 };
    index = yuv2rgb_case(index, c);
    /* Chroma deeper or shallower than luma (C4). */
    static const int pairs[][2] = { { 8, 10 }, { 8, 12 }, { 10, 8 }, { 10, 12 }, { 12, 8 }, { 12, 10 } };
    for (int pair = 0; pair < 6; ++pair)
        for (int range = 1; range >= 0; --range)
            for (int l = 0; l < 3; l += 2) {
                c = (struct yuv2rgb_case){ 1, 1, range, pairs[pair][0], pairs[pair][1], layouts[l], 0, 0 };
                index = yuv2rgb_case(index, c);
            }
    /* Refusals: matrices libavif cannot convert, YCgCo in limited range, identity subsampled, YCgCo-R at these
       output depths. */
    static const int refused[] = { 3, 10, 11, 13, 14, 16, 17, 18 };
    for (int m = 0; m < 8; ++m) {
        c = (struct yuv2rgb_case){ refused[m], 1, 1, 8, 8, Y420, 0, 0 };
        index = yuv2rgb_case(index, c);
    }
    c = (struct yuv2rgb_case){ 8, 1, 0, 8, 8, Y420, 0, 0 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 8, 1, 0, 10, 10, MONO, 0, 0 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 0, 1, 1, 8, 8, Y420, 0, 0 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 0, 1, 1, 8, 8, Y422, 0, 0 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 16, 1, 1, 10, 10, Y444, 0, 0 };
    index = yuv2rgb_case(index, c);
    c = (struct yuv2rgb_case){ 17, 1, 1, 12, 12, Y444, 0, 0 };
    index = yuv2rgb_case(index, c);
}

/* ---- rd-math ---- */

static int rd_math_count;

static void rd_math_open(const char * site)
{
    printf("%s\n{\"in\": {\"site\": \"%s\", ", rd_math_count++ ? "," : "", site);
}

/* A float as its IEEE bits, so a tolerance in units in the last place is read exactly. */
static uint32_t float_bits(float value)
{
    uint32_t bits;
    memcpy(&bits, &value, sizeof(bits));
    return bits;
}

/* A double as its IEEE bits. */
static uint64_t double_bits(double value)
{
    uint64_t bits;
    memcpy(&bits, &value, sizeof(bits));
    return bits;
}

/* A seeded value spread over [0, 2^max_log2): a random bit length, then random bits below it. */
static uint64_t spread(int max_log2)
{
    const int length = (int)next((uint32_t)max_log2 + 1);
    if (length == 0) return 0;
    const uint64_t high = (uint64_t)next(1u << 16) << 32 | next(1u << 16) << 16 | next(1u << 16);
    return (high & ((1ull << length) - 1)) | 1ull << (length - 1);
}

static void rd_math(void)
{
    static const aom_bit_depth_t depths[] = { AOM_BITS_8, AOM_BITS_10, AOM_BITS_12 };
    for (int d = 0; d < 3; ++d) {
        for (int qindex = 0; qindex < 256; ++qindex) {
            const int dc_q = av1_dc_quant_QTX(qindex, 0, depths[d]);
            rd_math_open("rd-mult");
            printf("\"qindex\": %d, \"depth\": %d, \"dc_q\": %d}, \"out\": {\"value\": %d}}", qindex, (int)depths[d],
                   dc_q,
                   av1_compute_rd_mult(qindex, depths[d], KF_UPDATE, 0, 0, KEY_FRAME, 0, 0, AOM_TUNE_PSNR, ALLINTRA));
        }
    }
    /* intra_mode_cnn_partition and ml_predict_intra_tx_depth_prune: the whole domain, every qindex at every depth. */
    for (int d = 0; d < 3; ++d) {
        for (int qindex = 0; qindex < 256; ++qindex) {
            const int dc_q = av1_dc_quant_QTX(qindex, 0, depths[d]) >> (depths[d] - 8);
            rd_math_open("log-dc-q-square");
            printf("\"qindex\": %d, \"depth\": %d, \"dc_q\": %d}, \"out\": {\"bits\": %" PRIu32 "}}", qindex,
                   (int)depths[d], dc_q, float_bits(log1pf((float)(dc_q * dc_q) / 256.0f)));
        }
    }
    /* ml_predict_intra_tx_depth_prune: x->source_variance, at most 2047.5^2 for 12-bit sources, sampled 256 times. */
    seed(9100);
    for (int i = 0; i < 256; ++i) {
        const unsigned int variance = i < 4 ? (unsigned int)i : (unsigned int)spread(23);
        rd_math_open("log-source-variance");
        printf("\"variance\": %u}, \"out\": {\"bits\": %" PRIu32 "}}", variance,
               float_bits(log1pf((float)variance)));
    }
    /* log_sub_block_var (speed 6, av1_rd_pick_partition): log1p of a 4x4 variance over 16, at most 4095^2 for
       12-bit sources, sampled 256 times. */
    seed(9300);
    for (int i = 0; i < 256; ++i) {
        const unsigned int variance = i < 4 ? (unsigned int)i : (unsigned int)spread(24);
        rd_math_open("log-sub-block-variance");
        printf("\"variance\": %u}, \"out\": {\"bits\": %" PRIu64 "}}", variance,
               double_bits(log1p(variance / 16.0)));
    }
    /* av1_model_rd_from_var_lapndz (av1_model_rd_for_sb_uv at speed 9): variances up to a 64x64 12-bit block's,
       num_pels_log2 4 (4x4) to 12 (64x64), steps up to the 12-bit ac step >> 3. */
    seed(9200);
    for (int i = 0; i < 256; ++i) {
        const int64_t var = i < 2 ? i : (int64_t)spread(37);
        const unsigned int n_log2 = 4 + next(9);
        const unsigned int qstep = next(3657);
        int rate;
        int64_t dist;
        av1_model_rd_from_var_lapndz(var, n_log2, qstep, &rate, &dist);
        rd_math_open("lapndz");
        printf("\"var\": %" PRId64 ", \"n_log2\": %u, \"qstep\": %u}, \"out\": {\"rate\": %d, \"dist\": %" PRId64 "}}",
               var, n_log2, qstep, rate, dist);
    }
}

/* ---- scan, fwd-txfm, inv-txfm ---- */

static int coded_wide(TX_SIZE size) { return AOMMIN(tx_size_wide[size], 32); }

static int coded_high(TX_SIZE size) { return AOMMIN(tx_size_high[size], 32); }

static void print_shorts(const char * name, const int16_t * values, int count)
{
    printf("\"%s\": [", name);
    for (int i = 0; i < count; ++i) printf(i ? ", %d" : "%d", values[i]);
    printf("]");
}

static void scan_kernel(void)
{
    for (int s = 0; s < TX_SIZES_ALL; ++s) {
        const int n = coded_wide(s) * coded_high(s);
        const int16_t * kinds[3] = { av1_scan_orders[s][DCT_DCT].scan, av1_scan_orders[s][V_DCT].scan,
                                     av1_scan_orders[s][H_DCT].scan };
        printf(s ? ",\n{\"in\": {\"size\": %d}, \"out\": {" : "\n{\"in\": {\"size\": %d}, \"out\": {", s);
        print_shorts("default", kinds[0], n);
        printf(", ");
        print_shorts("mrow", kinds[1], n);
        printf(", ");
        print_shorts("mcol", kinds[2], n);
        printf(", \"kinds\": [");
        for (int t = 0; t < TX_TYPES; ++t) {
            const int16_t * used = av1_scan_orders[s][t].scan;
            const int kind = used == kinds[0] ? 0 : used == kinds[1] ? 1 : used == kinds[2] ? 2 : -1;
            printf(t ? ", %d" : "%d", kind);
        }
        printf("], \"nz_map_ctx_offset\": [");
        for (int i = 0; i < n; ++i) printf(i ? ", %d" : "%d", av1_nz_map_ctx_offset[s][i]);
        printf("]}}");
    }
}

typedef void (*fwd_txfm_fn)(const int16_t * input, int32_t * output, int stride, TX_TYPE tx_type, int bd);
typedef void (*inv_txfm_fn)(const int32_t * input, uint16_t * output, int stride, TX_TYPE tx_type, int bd);

static const fwd_txfm_fn fwd_txfm_fns[TX_SIZES_ALL] = {
    av1_fwd_txfm2d_4x4_c,   av1_fwd_txfm2d_8x8_c,   av1_fwd_txfm2d_16x16_c, av1_fwd_txfm2d_32x32_c,
    av1_fwd_txfm2d_64x64_c, av1_fwd_txfm2d_4x8_c,   av1_fwd_txfm2d_8x4_c,   av1_fwd_txfm2d_8x16_c,
    av1_fwd_txfm2d_16x8_c,  av1_fwd_txfm2d_16x32_c, av1_fwd_txfm2d_32x16_c, av1_fwd_txfm2d_32x64_c,
    av1_fwd_txfm2d_64x32_c, av1_fwd_txfm2d_4x16_c,  av1_fwd_txfm2d_16x4_c,  av1_fwd_txfm2d_8x32_c,
    av1_fwd_txfm2d_32x8_c,  av1_fwd_txfm2d_16x64_c, av1_fwd_txfm2d_64x16_c,
};

static const inv_txfm_fn inv_txfm_fns[TX_SIZES_ALL] = {
    av1_inv_txfm2d_add_4x4_c,   av1_inv_txfm2d_add_8x8_c,   av1_inv_txfm2d_add_16x16_c, av1_inv_txfm2d_add_32x32_c,
    av1_inv_txfm2d_add_64x64_c, av1_inv_txfm2d_add_4x8_c,   av1_inv_txfm2d_add_8x4_c,   av1_inv_txfm2d_add_8x16_c,
    av1_inv_txfm2d_add_16x8_c,  av1_inv_txfm2d_add_16x32_c, av1_inv_txfm2d_add_32x16_c, av1_inv_txfm2d_add_32x64_c,
    av1_inv_txfm2d_add_64x32_c, av1_inv_txfm2d_add_4x16_c,  av1_inv_txfm2d_add_16x4_c,  av1_inv_txfm2d_add_8x32_c,
    av1_inv_txfm2d_add_32x8_c,  av1_inv_txfm2d_add_16x64_c, av1_inv_txfm2d_add_64x16_c,
};

/* Patterns 0 to 3 are extremes (all +max, all -max, a +-max checkerboard, random signs of max), 4 to 7 uniform. */
static void residual_block(int16_t * residual, int w, int h, int stride, int bd, int pattern)
{
    const int max = (1 << bd) - 1;
    for (int r = 0; r < h; ++r) {
        for (int c = 0; c < w; ++c) {
            int v;
            switch (pattern) {
                case 0: v = max; break;
                case 1: v = -max; break;
                case 2: v = (r + c) & 1 ? max : -max; break;
                case 3: v = next(2) ? max : -max; break;
                default: v = (int)next(2u * max + 1) - max; break;
            }
            residual[r * stride + c] = (int16_t)v;
        }
    }
}

/* Pattern 0: all 0, 1: all max, else uniform. */
static void prediction_block(uint16_t * prediction, int w, int h, int stride, int bd, int pattern)
{
    const int max = (1 << bd) - 1;
    for (int r = 0; r < h; ++r) {
        for (int c = 0; c < w; ++c) {
            prediction[r * stride + c] = (uint16_t)(pattern == 0 ? 0 : pattern == 1 ? max : (int)next((uint32_t)max + 1));
        }
    }
}

static uint64_t fnv_bytes(uint64_t hash, uint32_t value, int bytes)
{
    for (int i = 0; i < bytes; ++i) {
        hash ^= (value >> (8 * i)) & 0xff;
        hash *= 0x100000001b3ull;
    }
    return hash;
}

#define TXFM_MAX_STRIDE 72

struct txfm_case {
    int size, type, wht, depth, pattern;
};

static int txfm_cases(struct txfm_case * cases)
{
    int count = 0;
    for (int s = 0; s < TX_SIZES_ALL; ++s) {
        for (int t = 0; t < TX_TYPES; ++t) {
            if (!av1_ext_tx_used[av1_get_ext_tx_set_type(s, 0, 0)][t]) continue;
            for (int d = 8; d <= 12; d += 2) {
                for (int k = 0; k < 8; ++k) cases[count++] = (struct txfm_case){ s, t, 0, d, k };
            }
        }
    }
    for (int d = 8; d <= 12; d += 2) {
        for (int k = 0; k < 8; ++k) cases[count++] = (struct txfm_case){ TX_4X4, DCT_DCT, 1, d, k };
    }
    return count;
}

static void txfm_forward(const struct txfm_case * c, const int16_t * residual, int stride, int32_t * coeffs)
{
    memset(coeffs, 0, 64 * 64 * sizeof(*coeffs));
    if (c->wht)
        av1_fwht4x4_c(residual, coeffs, stride);
    else
        fwd_txfm_fns[c->size](residual, coeffs, stride, c->type, c->depth);
}

static void fwd_txfm(void)
{
    static struct txfm_case cases[4096];
    static int16_t residual[64 * TXFM_MAX_STRIDE];
    static int32_t coeffs[64 * 64];
    const int count = txfm_cases(cases);
    for (int i = 0; i < count; ++i) {
        const struct txfm_case * c = &cases[i];
        const int w = tx_size_wide[c->size], h = tx_size_high[c->size], stride = w + 3;
        const uint64_t case_seed = 20000 + (uint64_t)i;
        seed(case_seed);
        residual_block(residual, w, h, stride, c->depth, c->pattern);
        txfm_forward(c, residual, stride, coeffs);
        const int n = coded_wide(c->size) * coded_high(c->size);
        uint64_t hash = 0xcbf29ce484222325ull;
        for (int j = 0; j < n; ++j) hash = fnv_bytes(hash, (uint32_t)coeffs[j], 4);
        printf("%s\n{\"in\": {\"size\": %d, \"type\": %d, \"wht\": %d, \"depth\": %d, \"pattern\": %d, \"seed\": %" PRIu64
               ", \"stride\": %d}, \"out\": {\"fnv\": \"%016" PRIx64 "\", \"head\": [",
               i ? "," : "", c->size, c->type, c->wht, c->depth, c->pattern, case_seed, stride, hash);
        for (int j = 0; j < 8; ++j) printf(j ? ", %d" : "%d", coeffs[j]);
        printf("]}}");
    }
}

static void inv_txfm(void)
{
    static struct txfm_case cases[4096];
    static int16_t residual[64 * TXFM_MAX_STRIDE];
    static int32_t coeffs[64 * 64];
    static int32_t dqcoeffs[64 * 64];
    static int levels[32 * 32];
    static uint16_t dest[64 * TXFM_MAX_STRIDE];
    const int count = txfm_cases(cases);
    for (int i = 0; i < count; ++i) {
        const struct txfm_case * c = &cases[i];
        const int w = tx_size_wide[c->size], h = tx_size_high[c->size], bd = c->depth;
        seed(40000 + (uint64_t)i);
        residual_block(residual, w, h, w, bd, c->pattern);
        txfm_forward(c, residual, w, coeffs);
        const int qindex = c->wht ? 0 : 1 + (int)next(255);
        const int dc_q = av1_dc_quant_QTX(qindex, 0, bd);
        const int ac_q = av1_ac_quant_QTX(qindex, 0, bd);
        const int shift = c->wht ? 0 : av1_get_tx_scale(c->size);
        const int16_t * scan_order = av1_scan_orders[c->size][c->type].scan;
        const int n = coded_wide(c->size) * coded_high(c->size);
        const int limit = 1 + (int)next((uint32_t)n);
        int eob = 0;
        for (int j = 0; j < limit; ++j) {
            const int pos = scan_order[j];
            const int step = pos == 0 ? dc_q : ac_q;
            const int magnitude = abs(coeffs[pos]);
            const int level = c->wht ? magnitude / step : ((magnitude << shift) + step / 2) / step;
            levels[j] = coeffs[pos] < 0 ? -level : level;
            if (level) eob = j + 1;
        }
        if (eob == 0) {
            levels[0] = 1;
            eob = 1;
        }
        memset(dqcoeffs, 0, sizeof(dqcoeffs));
        const int32_t max_value = (1 << (7 + bd)) - 1;
        const int32_t min_value = -(1 << (7 + bd));
        for (int j = 0; j < eob; ++j) {
            const int pos = scan_order[j];
            const int level = abs(levels[j]) & 0xfffff;
            int32_t dq = (int32_t)((int64_t)level * (pos == 0 ? dc_q : ac_q) & 0xffffff) >> shift;
            if (levels[j] < 0) dq = -dq;
            dqcoeffs[pos] = dq < min_value ? min_value : dq > max_value ? max_value : dq;
        }
        const int stride = w + 5;
        const uint64_t dest_seed = 60000 + (uint64_t)i;
        seed(dest_seed);
        prediction_block(dest, w, h, stride, bd, c->pattern);
        if (c->wht)
            av1_highbd_iwht4x4_add(dqcoeffs, CONVERT_TO_BYTEPTR(dest), stride, eob, bd);
        else
            inv_txfm_fns[c->size](dqcoeffs, dest, stride, c->type, bd);
        uint64_t hash = 0xcbf29ce484222325ull;
        for (int r = 0; r < h; ++r) {
            for (int col = 0; col < w; ++col) hash = fnv_bytes(hash, dest[r * stride + col], 2);
        }
        printf("%s\n{\"in\": {\"size\": %d, \"type\": %d, \"wht\": %d, \"depth\": %d, \"pattern\": %d, \"qindex\": %d, "
               "\"dc_q\": %d, \"ac_q\": %d, \"shift\": %d, \"eob\": %d, \"levels\": [",
               i ? "," : "", c->size, c->type, c->wht, bd, c->pattern, qindex, dc_q, ac_q, shift, eob);
        for (int j = 0; j < eob; ++j) printf(j ? ", %d" : "%d", levels[j]);
        printf("], \"dest_seed\": %" PRIu64 ", \"stride\": %d}, \"out\": {\"fnv\": \"%016" PRIx64 "\", \"head\": [",
               dest_seed, stride, hash);
        for (int j = 0; j < 8 && j < w; ++j) printf(j ? ", %d" : "%d", dest[j]);
        printf("]}}");
    }
}

/* ---- quant, optimize-b ---- */

static QUANTS quant_tables[3];
static Dequants dequant_tables[3];

static void build_quant_tables(void)
{
    static int built;
    if (built) return;
    for (int d = 0; d < 3; ++d) {
        av1_build_quantizer((aom_bit_depth_t)(8 + 2 * d), 0, 0, 0, 0, 0, &quant_tables[d], &dequant_tables[d], 0);
    }
    built = 1;
}

static void set_quant_plane(MACROBLOCK_PLANE * p, int depth, int qindex)
{
    const QUANTS * q = &quant_tables[(depth - 8) / 2];
    p->quant_fp_QTX = q->y_quant_fp[qindex];
    p->round_fp_QTX = q->y_round_fp[qindex];
    p->quant_QTX = q->y_quant[qindex];
    p->round_QTX = q->y_round[qindex];
    p->quant_shift_QTX = q->y_quant_shift[qindex];
    p->zbin_QTX = q->y_zbin[qindex];
    p->dequant_QTX = dequant_tables[(depth - 8) / 2].y_dequant_QTX[qindex];
}

/* The facade av1_xform_quant calls: the lowbd functions at 8 bits (libavif codes 8-bit input in lowbd buffers). */
static int quantize(const int32_t * coeffs, int32_t * qcoeffs, int32_t * dqcoeffs, TX_SIZE size, TX_TYPE type, int depth,
                    int qindex, int fp)
{
    MACROBLOCK_PLANE p;
    memset(&p, 0, sizeof(p));
    set_quant_plane(&p, depth, qindex);
    QUANT_PARAM qparam;
    av1_setup_quant(size, 0, fp ? AV1_XFORM_QUANT_FP : AV1_XFORM_QUANT_B, 0, &qparam);
    const SCAN_ORDER * sc = get_scan(size, type);
    const intptr_t n = av1_get_max_eob(size);
    uint16_t eob = 0;
    if (depth > 8) {
        if (fp)
            av1_highbd_quantize_fp_facade(coeffs, n, &p, qcoeffs, dqcoeffs, &eob, sc, &qparam);
        else
            av1_highbd_quantize_b_facade(coeffs, n, &p, qcoeffs, dqcoeffs, &eob, sc, &qparam);
    } else if (fp) {
        av1_quantize_fp_facade(coeffs, n, &p, qcoeffs, dqcoeffs, &eob, sc, &qparam);
    } else {
        av1_quantize_b_facade(coeffs, n, &p, qcoeffs, dqcoeffs, &eob, sc, &qparam);
    }
    return eob;
}

static void print_ints(const char * name, const int * values, int count)
{
    printf("\"%s\": [", name);
    for (int i = 0; i < count; ++i) printf(i ? ", %d" : "%d", values[i]);
    printf("]");
}

static void print_coefficients(const int32_t * qcoeffs, const int32_t * dqcoeffs, int n)
{
    uint64_t qhash = 0xcbf29ce484222325ull, dqhash = 0xcbf29ce484222325ull;
    for (int j = 0; j < n; ++j) {
        qhash = fnv_bytes(qhash, (uint32_t)qcoeffs[j], 4);
        dqhash = fnv_bytes(dqhash, (uint32_t)dqcoeffs[j], 4);
    }
    printf("\"qfnv\": \"%016" PRIx64 "\", \"dqfnv\": \"%016" PRIx64 "\", ", qhash, dqhash);
    print_ints("qhead", qcoeffs, 8);
    printf(", ");
    print_ints("dqhead", dqcoeffs, 8);
}

static int intra_types(TX_SIZE size, int * types)
{
    int count = 0;
    for (int t = 0; t < TX_TYPES; ++t) {
        if (av1_ext_tx_used[av1_get_ext_tx_set_type(size, 0, 0)][t]) types[count++] = t;
    }
    return count;
}

static void quant_case(int index, const struct txfm_case * c, int qindex, int fp)
{
    static int16_t residual[64 * TXFM_MAX_STRIDE];
    static int32_t coeffs[64 * 64], qcoeffs[64 * 64], dqcoeffs[64 * 64];
    const int w = tx_size_wide[c->size], h = tx_size_high[c->size], stride = w + 3;
    const uint64_t case_seed = 70000 + (uint64_t)index;
    seed(case_seed);
    residual_block(residual, w, h, stride, c->depth, c->pattern);
    txfm_forward(c, residual, stride, coeffs);
    const int eob = quantize(coeffs, qcoeffs, dqcoeffs, c->size, c->type, c->depth, qindex, fp);
    printf("%s\n{\"in\": {\"size\": %d, \"type\": %d, \"wht\": %d, \"depth\": %d, \"pattern\": %d, \"seed\": %" PRIu64
           ", \"stride\": %d, \"qindex\": %d, \"kind\": \"%s\"}, \"out\": {\"eob\": %d, ",
           index ? "," : "", c->size, c->type, c->wht, c->depth, c->pattern, case_seed, stride, qindex, fp ? "fp" : "b",
           eob);
    print_coefficients(qcoeffs, dqcoeffs, av1_get_max_eob(c->size));
    printf("}}");
}

static void quant(void)
{
    static const int qindexes[5] = { 0, 1, 60, 128, 255 };
    build_quant_tables();
    int index = 0;
    for (int s = 0; s < TX_SIZES_ALL; ++s) {
        int types[TX_TYPES];
        const int count = intra_types(s, types);
        for (int q = 0; q < 5; ++q) {
            for (int d = 8; d <= 12; d += 2) {
                for (int fp = 0; fp < 2; ++fp, ++index) {
                    const struct txfm_case c = { s, types[index % count], 0, d, index % 8 };
                    quant_case(index, &c, qindexes[q], fp);
                }
            }
        }
    }
    for (int d = 8; d <= 12; d += 2) {
        for (int fp = 0; fp < 2; ++fp) {
            for (int k = 0; k < 2; ++k, ++index) {
                const struct txfm_case c = { TX_4X4, DCT_DCT, 1, d, 3 + k };
                quant_case(index, &c, 0, fp);
            }
        }
    }
}

static void optimize_b_case(int index, TX_SIZE size)
{
    static AV1_COMP cpi;
    static AV1_COMMON cm;
    static FRAME_CONTEXT fc;
    static MACROBLOCK x;
    static int16_t residual[64 * TXFM_MAX_STRIDE];
    static int32_t coeffs[64 * 64], qcoeffs[64 * 64], dqcoeffs[64 * 64];
    memset(&cpi, 0, sizeof(cpi));
    memset(&cm, 0, sizeof(cm));
    memset(&fc, 0, sizeof(fc));
    memset(&x, 0, sizeof(x));

    seed(80000 + (uint64_t)index);
    int types[TX_TYPES];
    const int type_count = intra_types(size, types);
    const int type = types[next((uint32_t)type_count)];
    const int depth = 8 + 2 * (int)next(3);
    const int plane = (int)next(2);
    const int qindex = 1 + (int)next(255);
    const int sharpness = index % 8 == 7 ? 1 + (int)next(7) : 0;
    const int chroma_rd_mult = (int)next(2);
    const int txb_skip_ctx = plane == 0 ? (int)next(7) : 7 + (int)next(6);
    const int dc_sign_ctx = (int)next(3);
    const int rdmult = av1_compute_rd_mult(qindex, depth, KF_UPDATE, 0, 0, KEY_FRAME, 0, 0, AOM_TUNE_PSNR, ALLINTRA);
    const int w = tx_size_wide[size], h = tx_size_high[size], stride = w + 3;
    const TxSetType set_type = av1_get_ext_tx_set_type(size, 0, 0);
    int tx_type_cost = 0;
    if (plane == 0 && av1_num_ext_tx_set[set_type] > 1 && ext_tx_set_index[0][set_type] > 0) {
        tx_type_cost = 1 + (int)next(3000);
        x.mode_costs.intra_tx_type_costs[ext_tx_set_index[0][set_type]][txsize_sqr_map[size]][DC_PRED][type] =
            tx_type_cost;
    }

    int pattern = 0, eob = 0;
    uint64_t case_seed = 0;
    for (int attempt = 0; eob == 0; ++attempt) {
        pattern = attempt < 4 ? 4 + (index + attempt) % 4 : 3;
        case_seed = 90000 + (uint64_t)index * 16 + (uint64_t)attempt;
        seed(case_seed);
        residual_block(residual, w, h, stride, depth, pattern);
        const struct txfm_case c = { size, type, 0, depth, pattern };
        txfm_forward(&c, residual, stride, coeffs);
        eob = quantize(coeffs, qcoeffs, dqcoeffs, size, type, depth, qindex, 1);
    }

    cm.fc = &fc;
    cm.quant_params.base_qindex = qindex;
    av1_init_mode_probs(&fc);
    av1_default_coef_probs(&cm);
    av1_fill_coeff_costs(&x.coeff_costs, &fc, 3);

    MB_MODE_INFO mbmi;
    memset(&mbmi, 0, sizeof(mbmi));
    mbmi.mode = DC_PRED;
    mbmi.ref_frame[0] = INTRA_FRAME;
    mbmi.ref_frame[1] = NONE_FRAME;
    MB_MODE_INFO * mi = &mbmi;
    uint16_t eobs[1] = { (uint16_t)eob };
    uint8_t entropy[1] = { 0 };
    x.e_mbd.mi = &mi;
    x.e_mbd.bd = depth;
    x.rdmult = rdmult;
    x.plane[plane].coeff = coeffs;
    x.plane[plane].qcoeff = qcoeffs;
    x.plane[plane].dqcoeff = dqcoeffs;
    x.plane[plane].eobs = eobs;
    x.plane[plane].txb_entropy_ctx = entropy;
    x.plane[plane].dequant_QTX = dequant_tables[(depth - 8) / 2].y_dequant_QTX[qindex];
    cpi.oxcf.tune_cfg.dist_metric = AOM_DIST_METRIC_PSNR;
    cpi.oxcf.tune_cfg.tuning = AOM_TUNE_PSNR;
    cpi.sf.tx_sf.use_chroma_trellis_rd_mult = chroma_rd_mult;

    const TXB_CTX txb_ctx = { txb_skip_ctx, dc_sign_ctx };
    int rate = 0;
    const int optimized = av1_optimize_txb(&cpi, &x, plane, 0, size, type, &txb_ctx, &rate, sharpness);

    const LV_MAP_COEFF_COST * costs = &x.coeff_costs.coeff_costs[get_txsize_entropy_ctx(size)][plane > 0];
    const LV_MAP_EOB_COST * eob_costs = &x.coeff_costs.eob_costs[txsize_log2_minus4[size]][plane > 0];
    printf("%s\n{\"in\": {\"size\": %d, \"type\": %d, \"depth\": %d, \"pattern\": %d, \"seed\": %" PRIu64
           ", \"stride\": %d, \"qindex\": %d, \"plane\": %d, \"sharpness\": %d, \"chroma_rd_mult\": %d, \"rdmult\": %d, "
           "\"txb_skip_ctx\": %d, \"dc_sign_ctx\": %d, \"tx_type_cost\": %d, \"quant_eob\": %d, \"costs\": {",
           index ? "," : "", size, type, depth, pattern, case_seed, stride, qindex, plane, sharpness, chroma_rd_mult,
           rdmult, txb_skip_ctx, dc_sign_ctx, tx_type_cost, eob);
    print_ints("txb_skip", &costs->txb_skip_cost[0][0], TXB_SKIP_CONTEXTS * 2);
    printf(", ");
    print_ints("base_eob", &costs->base_eob_cost[0][0], SIG_COEF_CONTEXTS_EOB * 3);
    printf(", ");
    print_ints("base", &costs->base_cost[0][0], SIG_COEF_CONTEXTS * 8);
    printf(", ");
    print_ints("eob_extra", &costs->eob_extra_cost[0][0], EOB_COEF_CONTEXTS * 2);
    printf(", ");
    print_ints("dc_sign", &costs->dc_sign_cost[0][0], DC_SIGN_CONTEXTS * 2);
    printf(", ");
    print_ints("lps", &costs->lps_cost[0][0], LEVEL_CONTEXTS * (COEFF_BASE_RANGE + 1 + COEFF_BASE_RANGE + 1));
    printf(", ");
    print_ints("eob", &eob_costs->eob_cost[0][0], 2 * 11);
    printf("}}, \"out\": {\"eob\": %d, \"rate\": %d, \"entropy_ctx\": %d, ", optimized, rate, entropy[0]);
    print_coefficients(qcoeffs, dqcoeffs, av1_get_max_eob(size));
    printf("}}");
}

static void optimize_b(void)
{
    build_quant_tables();
    int index = 0;
    for (int s = 0; s < TX_SIZES_ALL; ++s) {
        for (int k = 0; k < 8; ++k) optimize_b_case(index++, s);
    }
}

#define INTRA_STRIDE 160
#define INTRA_ORIGIN 16

static int plane_fits(BLOCK_SIZE bsize, int ss_x, int ss_y, TX_SIZE size)
{
    const int pw = AOMMAX(block_size_wide[bsize] >> ss_x, 4);
    const int ph = AOMMAX(block_size_high[bsize] >> ss_y, 4);
    return block_size_wide[bsize] <= 64 && block_size_high[bsize] <= 64 && pw >= tx_size_wide[size] &&
           ph >= tx_size_high[size];
}

static int vert_ab_allowed(BLOCK_SIZE bsize)
{
    return bsize == BLOCK_8X8 || bsize == BLOCK_16X16 || bsize == BLOCK_32X32 || bsize == BLOCK_8X16 ||
           bsize == BLOCK_16X32 || bsize == BLOCK_32X64;
}

static void intra_pred_case(int index, TX_SIZE size, int mode, int delta, int filter, int depth)
{
    const uint64_t case_seed = (uint64_t)index * 7919u + 17u;
    seed(case_seed);
    const int luma = next(3) != 0 || filter != FILTER_INTRA_MODES;
    int ss_x = 0, ss_y = 0;
    if (!luma) {
        const int layout = next(3);
        ss_x = layout != 2;
        ss_y = layout == 0;
        if (!plane_fits(BLOCK_64X64, ss_x, ss_y, size)) ss_x = ss_y = 0;
    }
    BLOCK_SIZE bsize;
    do {
        bsize = (BLOCK_SIZE)next(BLOCK_SIZES_ALL);
    } while (bsize == BLOCK_64X128 || bsize == BLOCK_128X64 || bsize == BLOCK_128X128 ||
             !plane_fits(bsize, ss_x, ss_y, size));
    const PARTITION_TYPE partition =
        vert_ab_allowed(bsize) && next(3) == 0 ? (next(2) ? PARTITION_VERT_A : PARTITION_VERT_B) : PARTITION_NONE;
    const int bw = mi_size_wide[bsize], bh = mi_size_high[bsize];
    const int mi_row = bh * (int)next(64 / bh * 2), mi_col = bw * (int)next(64 / bw * 2);
    const int mi_rows = mi_row + 1 + (int)next(2 * bh + 16), mi_cols = mi_col + 1 + (int)next(2 * bw + 16);
    const int wpx = AOMMAX(block_size_wide[bsize] >> ss_x, 4), hpx = AOMMAX(block_size_high[bsize] >> ss_y, 4);
    const int txw = tx_size_wide_unit[size], txh = tx_size_high_unit[size];
    const int col_off = txw * (int)next((wpx >> 2) / txw), row_off = txh * (int)next((hpx >> 2) / txh);
    const int have_top = (!luma && ss_y && bh < 2) ? mi_row - 1 > 0 : mi_row > 0;
    const int have_left = (!luma && ss_x && bw < 2) ? mi_col - 1 > 0 : mi_col > 0;
    const int edge_filter = next(4) != 0;
    const int above_smooth = next(3) == 0, left_smooth = next(3) == 0;
    const int edge_type = (have_top && above_smooth) || (have_left && left_smooth);

    MB_MODE_INFO mbmi, above_mbmi, left_mbmi;
    memset(&mbmi, 0, sizeof(mbmi));
    mbmi.bsize = bsize;
    mbmi.partition = partition;
    mbmi.ref_frame[0] = INTRA_FRAME;
    mbmi.ref_frame[1] = NONE_FRAME;
    above_mbmi = mbmi;
    left_mbmi = mbmi;
    above_mbmi.mode = above_smooth ? SMOOTH_PRED : DC_PRED;
    above_mbmi.uv_mode = above_smooth ? UV_SMOOTH_PRED : UV_DC_PRED;
    left_mbmi.mode = left_smooth ? SMOOTH_PRED : DC_PRED;
    left_mbmi.uv_mode = left_smooth ? UV_SMOOTH_PRED : UV_DC_PRED;
    MB_MODE_INFO * mi = &mbmi;
    MACROBLOCKD xd;
    memset(&xd, 0, sizeof(xd));
    YV12_BUFFER_CONFIG buffer;
    memset(&buffer, 0, sizeof(buffer));
    buffer.flags = depth > 8 ? YV12_FLAG_HIGHBITDEPTH : 0;
    xd.cur_buf = &buffer;
    xd.bd = depth;
    xd.mi = &mi;
    const int plane = luma ? 0 : 1;
    xd.plane[plane].subsampling_x = ss_x;
    xd.plane[plane].subsampling_y = ss_y;
    xd.up_available = xd.chroma_up_available = have_top;
    xd.left_available = xd.chroma_left_available = have_left;
    xd.above_mbmi = xd.chroma_above_mbmi = have_top ? &above_mbmi : NULL;
    xd.left_mbmi = xd.chroma_left_mbmi = have_left ? &left_mbmi : NULL;
    xd.mb_to_top_edge = -(mi_row * 4 * 8);
    xd.mb_to_left_edge = -(mi_col * 4 * 8);
    xd.mb_to_bottom_edge = (mi_rows - bh - mi_row) * 4 * 8;
    xd.mb_to_right_edge = (mi_cols - bw - mi_col) * 4 * 8;
    xd.tile.mi_row_end = mi_rows;
    xd.tile.mi_col_end = mi_cols;

    static uint16_t samples[INTRA_STRIDE * INTRA_STRIDE];
    static uint8_t samples8[INTRA_STRIDE * INTRA_STRIDE];
    seed(case_seed);
    for (int i = 0; i < INTRA_STRIDE * INTRA_STRIDE; ++i) {
        samples[i] = (uint16_t)next((1u << depth));
        samples8[i] = (uint8_t)samples[i];
    }
    const int origin = INTRA_ORIGIN * INTRA_STRIDE + INTRA_ORIGIN;
    uint8_t * dst = depth > 8 ? CONVERT_TO_BYTEPTR(samples + origin) : samples8 + origin;
    av1_predict_intra_block(&xd, BLOCK_64X64, edge_filter, wpx, hpx, size, (PREDICTION_MODE)mode, delta * ANGLE_STEP, 0,
                            (FILTER_INTRA_MODE)filter, dst, INTRA_STRIDE, dst, INTRA_STRIDE, col_off, row_off, plane);
    uint64_t hash = 0xcbf29ce484222325ull;
    for (int r = 0; r < tx_size_high[size]; ++r) {
        for (int c = 0; c < tx_size_wide[size]; ++c) {
            const int at = origin + r * INTRA_STRIDE + c;
            hash = fnv_bytes(hash, depth > 8 ? samples[at] : samples8[at], 2);
        }
    }
    printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"depth\": %d, \"size\": %d, \"mode\": %d, \"delta\": %d, \"filter\": %d, "
           "\"bsize\": %d, \"partition\": %d, \"mi_row\": %d, \"mi_col\": %d, \"mi_rows\": %d, \"mi_cols\": %d, "
           "\"ss_x\": %d, \"ss_y\": %d, \"have_top\": %d, \"have_left\": %d, \"wpx\": %d, \"hpx\": %d, \"row_off\": %d, "
           "\"col_off\": %d, \"edge_filter\": %d, \"edge_type\": %d}, \"out\": {\"fnv\": \"%016" PRIx64 "\"}}",
           index ? "," : "", case_seed, depth, size, mode, delta, filter, bsize, partition, mi_row, mi_col, mi_rows,
           mi_cols, ss_x, ss_y, have_top, have_left, wpx, hpx, row_off, col_off, edge_filter, edge_type, hash);
}

static void intra_pred(void)
{
    av1_init_intra_predictors();
    int index = 0;
    for (int s = 0; s < TX_SIZES_ALL; ++s) {
        for (int mode = 0; mode < INTRA_MODES; ++mode) {
            const int directional = av1_is_directional_mode((PREDICTION_MODE)mode);
            for (int delta = directional ? -MAX_ANGLE_DELTA : 0; delta <= (directional ? MAX_ANGLE_DELTA : 0); ++delta) {
                for (int k = 0; k < 2; ++k) {
                    intra_pred_case(index, (TX_SIZE)s, mode, delta, FILTER_INTRA_MODES, 8 + 2 * ((index + k) % 3));
                    ++index;
                }
            }
        }
        if (tx_size_wide[s] > 32 || tx_size_high[s] > 32) continue;
        for (int filter = 0; filter < FILTER_INTRA_MODES; ++filter) {
            for (int depth = 8; depth <= 12; depth += 2) {
                intra_pred_case(index, (TX_SIZE)s, DC_PRED, 0, filter, depth);
                ++index;
            }
        }
    }
}

static void intra_edge(void)
{
    int index = 0;
    static const int sizes[] = { 1, 2, 5, 9, 16, 17, 24, 33, 40, 49, 64, 65, 80, 96, 113, 128, 129 };
    for (size_t i = 0; i < sizeof(sizes) / sizeof(sizes[0]); ++i) {
        for (int strength = 0; strength <= 3; ++strength) {
            for (int depth = 8; depth <= 12; depth += 2, ++index) {
                const uint64_t case_seed = (uint64_t)index * 104729u + 3u;
                const int sz = sizes[i];
                uint16_t p[129];
                uint8_t p8[129];
                seed(case_seed);
                for (int j = 0; j < sz; ++j) p8[j] = (uint8_t)(p[j] = (uint16_t)next(1u << depth));
                uint64_t hash = 0xcbf29ce484222325ull;
                if (depth == 8) {
                    av1_filter_intra_edge_c(p8, sz, strength);
                    for (int j = 0; j < sz; ++j) hash = fnv_bytes(hash, p8[j], 2);
                } else {
                    av1_highbd_filter_intra_edge_c(p, sz, strength);
                    for (int j = 0; j < sz; ++j) hash = fnv_bytes(hash, p[j], 2);
                }
                printf("%s\n{\"in\": {\"op\": \"filter\", \"sz\": %d, \"strength\": %d, \"depth\": %d, \"seed\": %" PRIu64
                       "}, \"out\": {\"fnv\": \"%016" PRIx64 "\"}}",
                       index ? "," : "", sz, strength, depth, case_seed, hash);
            }
        }
    }
    for (int sz = 1; sz <= 16; ++sz) {
        for (int depth = 8; depth <= 12; depth += 2, ++index) {
            const uint64_t case_seed = (uint64_t)index * 104729u + 3u;
            uint16_t buffer[2 + 2 * 16 + 4];
            uint8_t buffer8[2 + 2 * 16 + 4];
            seed(case_seed);
            for (int j = 1; j <= sz + 1; ++j) buffer8[j] = (uint8_t)(buffer[j] = (uint16_t)next(1u << depth));
            uint64_t hash = 0xcbf29ce484222325ull;
            if (depth == 8) {
                av1_upsample_intra_edge_c(buffer8 + 2, sz);
                for (int j = 0; j <= 2 * sz; ++j) hash = fnv_bytes(hash, buffer8[j], 2);
            } else {
                av1_highbd_upsample_intra_edge_c(buffer + 2, sz, depth);
                for (int j = 0; j <= 2 * sz; ++j) hash = fnv_bytes(hash, buffer[j], 2);
            }
            printf(",\n{\"in\": {\"op\": \"upsample\", \"sz\": %d, \"depth\": %d, \"seed\": %" PRIu64
                   "}, \"out\": {\"fnv\": \"%016" PRIx64 "\"}}",
                   sz, depth, case_seed, hash);
        }
    }
    static const int bases[] = { 45, 67, 90, 113, 135, 157, 180, 203 };
    static const int sides[] = { 4, 8, 16, 32, 64 };
    for (int a = 0; a < 5; ++a) {
        for (int b = 0; b < 5; ++b) {
            for (int base = 0; base < 8; ++base) {
                for (int d = -MAX_ANGLE_DELTA; d <= MAX_ANGLE_DELTA; ++d) {
                    for (int side = 0; side < 2; ++side) {
                        const int delta = bases[base] + d * ANGLE_STEP - (side ? 180 : 90);
                        for (int type = 0; type < 2; ++type) {
                            printf(",\n{\"in\": {\"op\": \"choice\", \"bs0\": %d, \"bs1\": %d, \"delta\": %d, \"type\": %d}, "
                                   "\"out\": {\"strength\": %d, \"upsample\": %d}}",
                                   sides[a], sides[b], delta, type,
                                   intra_edge_filter_strength(sides[a], sides[b], delta, type),
                                   av1_use_intra_edge_upsample(sides[a], sides[b], delta, type));
                        }
                    }
                }
            }
        }
    }
}

// One cfl case: the luma block's transforms stored in raster order (only the first stored_rows x stored_cols of them),
// then av1_cfl_predict_block on a "dc" prediction for each alpha_q3 from -16 to 16 (U, with V's sign positive so the
// joint sign is a coded one).
static void cfl_case(int index, int ss_x, int ss_y, BLOCK_SIZE bsize, int tx_depth, int depth)
{
    const uint64_t case_seed = (uint64_t)index * 6151u + 29u;
    seed(case_seed);
    TX_SIZE luma_tx = max_txsize_rect_lookup[bsize];
    for (int d = 0; d < tx_depth; ++d) luma_tx = sub_tx_size_map[luma_tx];
    const int rows = block_size_high[bsize] / tx_size_high[luma_tx];
    const int cols = block_size_wide[bsize] / tx_size_wide[luma_tx];
    const int partial = index % 2 == 1 && rows * cols > 1;
    const int stored_rows = partial ? 1 + (int)next(rows) : rows;
    const int stored_cols = partial ? 1 + (int)next(cols) : cols;
    const int dc = (int)next(1u << depth);
    static uint16_t luma[32 * 32];
    static uint8_t luma8[32 * 32];
    for (int i = 0; i < 32 * 32; ++i) luma8[i] = (uint8_t)(luma[i] = (uint16_t)next(1u << depth));

    MB_MODE_INFO mbmi;
    memset(&mbmi, 0, sizeof(mbmi));
    mbmi.bsize = bsize;
    mbmi.uv_mode = UV_CFL_PRED;
    MB_MODE_INFO * mi = &mbmi;
    static MACROBLOCKD xd;
    memset(&xd, 0, sizeof(xd));
    YV12_BUFFER_CONFIG buffer;
    memset(&buffer, 0, sizeof(buffer));
    buffer.flags = depth > 8 ? YV12_FLAG_HIGHBITDEPTH : 0;
    xd.cur_buf = &buffer;
    xd.bd = depth;
    xd.mi = &mi;
    xd.is_chroma_ref = 1;
    xd.plane[1].subsampling_x = xd.plane[2].subsampling_x = ss_x;
    xd.plane[1].subsampling_y = xd.plane[2].subsampling_y = ss_y;
    xd.cfl.subsampling_x = ss_x;
    xd.cfl.subsampling_y = ss_y;
    xd.plane[0].dst.buf = depth > 8 ? CONVERT_TO_BYTEPTR(luma) : luma8;
    xd.plane[0].dst.stride = 32;
    for (int r = 0; r < stored_rows; ++r) {
        for (int c = 0; c < stored_cols; ++c) {
            cfl_store_tx(&xd, r * tx_size_high_unit[luma_tx], c * tx_size_wide_unit[luma_tx], luma_tx, bsize);
        }
    }
    const TX_SIZE chroma_tx = av1_get_max_uv_txsize(bsize, ss_x, ss_y);
    const int w = tx_size_wide[chroma_tx], h = tx_size_high[chroma_tx];
    uint64_t preds[33];
    for (int alpha = -16; alpha <= 16; ++alpha) {
        const int sign_u = alpha == 0 ? CFL_SIGN_ZERO : alpha > 0 ? CFL_SIGN_POS : CFL_SIGN_NEG;
        mbmi.cfl_alpha_signs = (int8_t)(sign_u * CFL_SIGNS + CFL_SIGN_POS - 1);
        mbmi.cfl_alpha_idx = (uint8_t)(alpha == 0 ? 0 : (abs(alpha) - 1) << CFL_ALPHABET_SIZE_LOG2);
        static uint16_t dst[32 * 32];
        static uint8_t dst8[32 * 32];
        for (int i = 0; i < 32 * 32; ++i) dst8[i] = (uint8_t)(dst[i] = (uint16_t)dc);
        av1_cfl_predict_block(&xd, depth > 8 ? CONVERT_TO_BYTEPTR(dst) : dst8, 32, chroma_tx, 1);
        uint64_t hash = 0xcbf29ce484222325ull;
        for (int r = 0; r < h; ++r) {
            for (int c = 0; c < w; ++c) hash = fnv_bytes(hash, depth > 8 ? dst[r * 32 + c] : dst8[r * 32 + c], 2);
        }
        preds[alpha + 16] = hash;
    }
    uint64_t q3 = 0xcbf29ce484222325ull, ac = 0xcbf29ce484222325ull;
    for (int r = 0; r < h; ++r) {
        for (int c = 0; c < w; ++c) {
            q3 = fnv_bytes(q3, xd.cfl.recon_buf_q3[r * CFL_BUF_LINE + c], 2);
            ac = fnv_bytes(ac, (uint16_t)xd.cfl.ac_buf_q3[r * CFL_BUF_LINE + c], 2);
        }
    }
    printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"depth\": %d, \"ss_x\": %d, \"ss_y\": %d, \"bsize\": %d, \"luma_tx\": %d, "
           "\"stored_rows\": %d, \"stored_cols\": %d, \"chroma_tx\": %d, \"dc\": %d}, \"out\": {\"q3\": \"%016" PRIx64
           "\", \"ac\": \"%016" PRIx64 "\", \"pred\": [",
           index ? "," : "", case_seed, depth, ss_x, ss_y, bsize, luma_tx, stored_rows, stored_cols, chroma_tx, dc, q3,
           ac);
    for (int i = 0; i < 33; ++i) printf(i ? ", \"%016" PRIx64 "\"" : "\"%016" PRIx64 "\"", preds[i]);
    printf("]}}");
}

static void cfl_kernel(void)
{
    static const int layouts[3][2] = { { 1, 1 }, { 1, 0 }, { 0, 0 } };
    int index = 0;
    for (int l = 0; l < 3; ++l) {
        const int ss_x = layouts[l][0], ss_y = layouts[l][1];
        for (int b = 0; b < BLOCK_SIZES_ALL; ++b) {
            const BLOCK_SIZE bsize = (BLOCK_SIZE)b;
            if (block_size_wide[bsize] > 32 || block_size_high[bsize] > 32) continue;
            if (get_plane_block_size(bsize, ss_x, ss_y) == BLOCK_INVALID) continue;
            if ((ss_x || ss_y) && (block_size_wide[bsize] == 4 || block_size_high[bsize] == 4)) continue;
            for (int d = 0; d <= bsize_to_max_depth(bsize); ++d) {
                for (int k = 0; k < 3; ++k, ++index) cfl_case(index, ss_x, ss_y, bsize, d, 8 + 2 * ((index + k) % 3));
            }
        }
    }
}

/* ---- costs ---- */

static void costs_kernel(void)
{
    static const int qindexes[] = { 10, 40, 100, 200 };
    for (int q = 0; q < 4; ++q) {
        static AV1_COMMON cm;
        static SequenceHeader seq;
        static FRAME_CONTEXT fc;
        static ModeCosts mode;
        static CoeffCosts coeff;
        memset(&cm, 0, sizeof(cm));
        memset(&seq, 0, sizeof(seq));
        memset(&fc, 0, sizeof(fc));
        memset(&mode, 0, sizeof(mode));
        memset(&coeff, 0, sizeof(coeff));
        seq.enable_filter_intra = 1;
        cm.seq_params = &seq;
        cm.fc = &fc;
        cm.current_frame.frame_type = KEY_FRAME;
        cm.quant_params.base_qindex = qindexes[q];
        av1_init_mode_probs(&fc);
        av1_default_coef_probs(&cm);
        av1_fill_mode_rates(&cm, &mode, &fc);
        av1_fill_coeff_costs(&coeff, &fc, 3);
        printf("%s\n{\"in\": {\"qindex\": %d}, \"out\": {", q ? "," : "", qindexes[q]);
        print_ints("partition", &mode.partition_cost[0][0], PARTITION_CONTEXTS * EXT_PARTITION_TYPES);
        printf(", ");
        print_ints("skip_txfm", &mode.skip_txfm_cost[0][0], SKIP_CONTEXTS * 2);
        printf(", ");
        {
            static int y_mode[KF_MODE_CONTEXTS * KF_MODE_CONTEXTS * INTRA_MODES];
            for (int a = 0; a < KF_MODE_CONTEXTS; ++a)
                for (int l = 0; l < KF_MODE_CONTEXTS; ++l)
                    memcpy(&y_mode[(a * KF_MODE_CONTEXTS + l) * INTRA_MODES], mode.y_mode_costs[a][l],
                           sizeof(int) * INTRA_MODES);
            print_ints("y_mode", y_mode, KF_MODE_CONTEXTS * KF_MODE_CONTEXTS * INTRA_MODES);
        }
        printf(", ");
        print_ints("uv_mode", &mode.intra_uv_mode_cost[0][0][0], CFL_ALLOWED_TYPES * INTRA_MODES * UV_INTRA_MODES);
        printf(", ");
        print_ints("filter_intra_mode", mode.filter_intra_mode_cost, FILTER_INTRA_MODES);
        printf(", ");
        print_ints("filter_intra", &mode.filter_intra_cost[0][0], BLOCK_SIZES_ALL * 2);
        printf(", ");
        print_ints("cfl", &mode.cfl_cost[0][0][0], CFL_JOINT_SIGNS * CFL_PRED_PLANES * CFL_ALPHABET_SIZE);
        printf(", ");
        {
            static int tx_size[MAX_TX_CATS * TX_SIZE_CONTEXTS * (MAX_TX_DEPTH + 1)];
            for (int c = 0; c < MAX_TX_CATS; ++c)
                for (int x = 0; x < TX_SIZE_CONTEXTS; ++x)
                    memcpy(&tx_size[(c * TX_SIZE_CONTEXTS + x) * (MAX_TX_DEPTH + 1)], mode.tx_size_cost[c][x],
                           sizeof(int) * (MAX_TX_DEPTH + 1));
            print_ints("tx_size", tx_size, MAX_TX_CATS * TX_SIZE_CONTEXTS * (MAX_TX_DEPTH + 1));
        }
        printf(", ");
        print_ints("intra_tx_type", &mode.intra_tx_type_costs[0][0][0][0],
                   EXT_TX_SETS_INTRA * EXT_TX_SIZES * INTRA_MODES * TX_TYPES);
        printf(", ");
        print_ints("angle_delta", &mode.angle_delta_cost[0][0], DIRECTIONAL_MODES * (2 * MAX_ANGLE_DELTA + 1));
        printf(", \"coeff\": [");
        for (int t = 0; t < TX_SIZES; ++t) {
            for (int p = 0; p < PLANE_TYPES; ++p) {
                const LV_MAP_COEFF_COST * c = &coeff.coeff_costs[t][p];
                printf("%s{", t || p ? ", " : "");
                print_ints("txb_skip", &c->txb_skip_cost[0][0], TXB_SKIP_CONTEXTS * 2);
                printf(", ");
                print_ints("base_eob", &c->base_eob_cost[0][0], SIG_COEF_CONTEXTS_EOB * 3);
                printf(", ");
                print_ints("base", &c->base_cost[0][0], SIG_COEF_CONTEXTS * 8);
                printf(", ");
                print_ints("eob_extra", &c->eob_extra_cost[0][0], EOB_COEF_CONTEXTS * 2);
                printf(", ");
                print_ints("dc_sign", &c->dc_sign_cost[0][0], DC_SIGN_CONTEXTS * 2);
                printf(", ");
                print_ints("lps", &c->lps_cost[0][0], LEVEL_CONTEXTS * (COEFF_BASE_RANGE + 1 + COEFF_BASE_RANGE + 1));
                printf("}");
            }
        }
        printf("], \"eob\": [");
        for (int e = 0; e < 7; ++e) {
            for (int p = 0; p < PLANE_TYPES; ++p) {
                printf("%s{", e || p ? ", " : "");
                print_ints("eob", &coeff.eob_costs[e][p].eob_cost[0][0], 2 * 11);
                printf("}");
            }
        }
        printf("]}}");
    }
}

/* ---- dist ---- */

typedef unsigned int (*variance_fn)(const uint8_t *, int, const uint8_t *, int, unsigned int *);

#define DIST_SIZES(X)                                                                                                    \
    X(4, 4) X(4, 8) X(8, 4) X(8, 8) X(8, 16) X(16, 8) X(16, 16) X(16, 32) X(32, 16) X(32, 32) X(32, 64) X(64, 32)      \
    X(64, 64) X(4, 16) X(16, 4) X(8, 32) X(32, 8) X(16, 64) X(64, 16)

static const struct {
    int w, h;
    variance_fn lowbd, hbd10, hbd12;
} dist_sizes[] = {
#define DIST_ROW(W, H) { W, H, aom_variance##W##x##H##_c, aom_highbd_10_variance##W##x##H##_c,                          \
                         aom_highbd_12_variance##W##x##H##_c },
    DIST_SIZES(DIST_ROW)
#undef DIST_ROW
};

static void dist_kernel(void)
{
    static uint16_t a16[64 * 72], b16[64 * 72];
    static uint8_t a8[64 * 72], b8[64 * 72];
    static int16_t diff[32 * 40];
    static tran_low_t coeff[1024], dqcoeff[1024];
    static int16_t lp[256];
    int index = 0;
    for (int depth = 8; depth <= 12; depth += 2) {
        const int maximum = (1 << depth) - 1;
        for (size_t s = 0; s < sizeof(dist_sizes) / sizeof(dist_sizes[0]); ++s) {
            const int w = dist_sizes[s].w, h = dist_sizes[s].h, stride = 72;
            for (int k = 0; k < 2; ++k, ++index) {
                const uint64_t case_seed = 110000 + (uint64_t)index;
                seed(case_seed);
                const int spread = k == 0 ? maximum : 1 + (int)next(64);
                const int centre = (int)next((uint32_t)maximum + 1);
                for (int i = 0; i < h * stride; ++i) {
                    a16[i] = (uint16_t)next((uint32_t)maximum + 1);
                    int v = centre + (int)next((uint32_t)(2 * spread + 1)) - spread;
                    b16[i] = (uint16_t)(v < 0 ? 0 : v > maximum ? maximum : v);
                    a8[i] = (uint8_t)a16[i];
                    b8[i] = (uint8_t)b16[i];
                }
                unsigned int sse = 0, variance;
                int64_t sse64;
                if (depth == 8) {
                    variance = dist_sizes[s].lowbd(a8, stride, b8, stride, &sse);
                    sse64 = aom_sse_c(a8, stride, b8, stride, w, h);
                } else {
                    variance = (depth == 10 ? dist_sizes[s].hbd10 : dist_sizes[s].hbd12)(
                        CONVERT_TO_BYTEPTR(a16), stride, CONVERT_TO_BYTEPTR(b16), stride, &sse);
                    sse64 = aom_highbd_sse_c(CONVERT_TO_BYTEPTR(a16), stride, CONVERT_TO_BYTEPTR(b16), stride, w, h);
                }
                printf("%s\n{\"in\": {\"op\": \"pixels\", \"seed\": %" PRIu64 ", \"depth\": %d, \"w\": %d, \"h\": %d, "
                       "\"stride\": %d, \"spread\": %d, \"centre\": %d}, \"out\": {\"sse\": %" PRId64
                       ", \"variance\": %u, \"variance_sse\": %u}}",
                       index ? "," : "", case_seed, depth, w, h, stride, spread, centre, sse64, variance, sse);
            }
        }
        for (int t = 0; t <= TX_32X32; ++t) {
            const int n = tx_size_wide[t], stride = n + 5;
            for (int k = 0; k < 3; ++k, ++index) {
                const uint64_t case_seed = 120000 + (uint64_t)index;
                seed(case_seed);
                const int range = k == 2 ? maximum : 1 + (int)next((uint32_t)maximum);
                for (int i = 0; i < n * stride; ++i) diff[i] = (int16_t)((int)next((uint32_t)(2 * range + 1)) - range);
                BitDepthInfo bd_info = { depth, depth > 8 };
                av1_quick_txfm(1, (TX_SIZE)t, bd_info, diff, stride, coeff);
                uint64_t hash = 0xcbf29ce484222325ull;
                for (int i = 0; i < n * n; ++i) hash = fnv_bytes(hash, (uint32_t)coeff[i], 4);
                printf(",\n{\"in\": {\"op\": \"hadamard\", \"seed\": %" PRIu64 ", \"depth\": %d, \"size\": %d, "
                       "\"stride\": %d, \"k\": %d, \"range\": %d}, \"out\": {\"fnv\": \"%016" PRIx64 "\", \"satd\": %d",
                       case_seed, depth, t, stride, k, range, hash, aom_satd_c(coeff, n * n));
                if (depth == 8 && (t == TX_8X8 || t == TX_16X16)) {
                    if (t == TX_8X8) {
                        aom_hadamard_lp_8x8_c(diff, stride, lp);
                    } else {
                        aom_hadamard_lp_16x16_c(diff, stride, lp);
                    }
                    uint64_t lp_hash = 0xcbf29ce484222325ull;
                    for (int i = 0; i < n * n; ++i) lp_hash = fnv_bytes(lp_hash, (uint16_t)lp[i], 2);
                    printf(", \"lp_fnv\": \"%016" PRIx64 "\", \"lp_satd\": %d", lp_hash, aom_satd_lp_c(lp, n * n));
                }
                printf("}}");
            }
        }
        for (int k = 0; k < 6; ++k, ++index) {
            const uint64_t case_seed = 130000 + (uint64_t)index;
            seed(case_seed);
            const int count = 16 << (2 * (k % 3));
            const int range = 1 << (depth + 6 - (int)next(6));
            for (int i = 0; i < count; ++i) {
                coeff[i] = (int)next((uint32_t)(2 * range + 1)) - range;
                dqcoeff[i] = coeff[i] + (int)next(129) - 64;
            }
            int64_t ssz = 0;
            const int64_t error = depth == 8 ? av1_block_error_c(coeff, dqcoeff, count, &ssz)
                                             : av1_highbd_block_error_c(coeff, dqcoeff, count, &ssz, depth);
            printf(",\n{\"in\": {\"op\": \"block-error\", \"seed\": %" PRIu64 ", \"depth\": %d, \"count\": %d, "
                   "\"range\": %d}, \"out\": {\"error\": %" PRId64 ", \"ssz\": %" PRId64 "}}",
                   case_seed, depth, count, range, error, ssz);
        }
    }
}

/* ---- intra-search ---- */

extern void (*av1_vectors_intra_hook)(const struct AV1_COMP *, struct macroblock *, const struct RD_STATS *, int, int);
extern int64_t av1_vectors_luma[4];

static struct {
    int target, found;
    char out[8192];
} intra_seen;

#define INTRA_SEARCH_FIELDS(X)                                                                                           \
    X(intra_sf, intra_pruning_with_hog) X(intra_sf, chroma_intra_pruning_with_hog) X(intra_sf, disable_smooth_intra)     \
    X(intra_sf, prune_smooth_intra_mode_for_chroma) X(intra_sf, prune_filter_intra_level)                               \
    X(intra_sf, prune_chroma_modes_using_luma_winner) X(intra_sf, cfl_search_range)                                     \
    X(intra_sf, top_intra_model_count_allowed) X(intra_sf, adapt_top_model_rd_count_using_neighbors)                    \
    X(intra_sf, prune_luma_odd_delta_angles_in_intra) X(tx_sf, intra_tx_size_search_init_depth_sqr)                     \
    X(tx_sf, intra_tx_size_search_init_depth_rect) X(tx_sf, tx_size_search_lgr_block) X(tx_sf, txb_split_cap)           \
    X(tx_sf, adaptive_txb_search_level) X(tx_sf, model_based_prune_tx_search_level)                                     \
    X(tx_sf, refine_fast_tx_search_results) X(tx_sf, prune_tx_size_level) X(tx_sf, prune_intra_tx_depths_using_nn)      \
    X(tx_sf, use_rd_based_breakout_for_intra_tx_search) X(tx_sf, use_chroma_trellis_rd_mult)                            \
    X(tx_sf, tx_type_search.prune_2d_txfm_mode) X(tx_sf, tx_type_search.fast_intra_tx_type_search)                      \
    X(tx_sf, tx_type_search.use_reduced_intra_txset) X(tx_sf, tx_type_search.use_skip_flag_prediction)                  \
    X(tx_sf, tx_type_search.ml_tx_split_thresh) X(tx_sf, tx_type_search.skip_tx_search)                                 \
    X(tx_sf, tx_type_search.prune_tx_type_using_stats) X(tx_sf, tx_type_search.prune_tx_type_est_rd)                    \
    X(tx_sf, tx_type_search.winner_mode_tx_type_pruning) X(rd_sf, simple_model_rd_from_var)                             \
    X(rd_sf, tx_domain_dist_level) X(rd_sf, tx_domain_dist_thres_level) X(rd_sf, optimize_coefficients)                 \
    X(rd_sf, use_mb_rd_hash) X(rd_sf, perform_coeff_opt) X(winner_mode_sf, enable_winner_mode_for_coeff_opt)            \
    X(winner_mode_sf, enable_winner_mode_for_tx_size_srch) X(winner_mode_sf, tx_size_search_level)                      \
    X(winner_mode_sf, enable_winner_mode_for_use_tx_domain_dist) X(winner_mode_sf, multi_winner_mode_type)              \
    X(winner_mode_sf, dc_blk_pred_level) X(winner_mode_sf, prune_winner_mode_eval_level)                                \
    X(rt_sf, prune_intra_mode_using_best_sad_so_far) X(rt_sf, prune_h_pred_using_best_mode_so_far)                      \
    X(rt_sf, enable_intra_mode_pruning_using_neighbors) X(rt_sf, prune_palette_search_nonrd)                            \
    X(rt_sf, hybrid_intra_pickmode) X(rt_sf, use_nonrd_pick_mode)

static void intra_hook(const struct AV1_COMP * cpi, struct macroblock * x, const struct RD_STATS * rd, int bsize,
                       int nonrd)
{
    const MACROBLOCKD * xd = &x->e_mbd;
    if (intra_seen.found || xd->mi_row == 0 || xd->mi_col == 0 || bsize != intra_seen.target) {
        return;
    }
    intra_seen.found = 1;
    const MB_MODE_INFO * mbmi = xd->mi[0];
    const SPEED_FEATURES * sf = &cpi->sf;
    char * o = intra_seen.out;
    size_t room = sizeof(intra_seen.out);
    int n = snprintf(o, room,
                     "\"nonrd\": %d, \"bsize\": %d, \"base_qindex\": %d, \"rdmult\": %d, \"source_variance\": %u, "
                     "\"mode\": %d, \"angle_y\": %d, \"filter_intra\": %d, \"filter_mode\": %d, \"uv_mode\": %d, "
                     "\"angle_uv\": %d, \"cfl_signs\": %d, \"cfl_idx\": %d, \"tx_size\": %d, \"tx_type\": %d, "
                     "\"rate\": %d, \"dist\": %" PRId64 ", \"rdcost\": %" PRId64,
                     nonrd, bsize, cpi->common.quant_params.base_qindex, x->rdmult, x->source_variance, mbmi->mode,
                     mbmi->angle_delta[0], mbmi->filter_intra_mode_info.use_filter_intra,
                     mbmi->filter_intra_mode_info.filter_intra_mode, mbmi->uv_mode, mbmi->angle_delta[1],
                     mbmi->cfl_alpha_signs, mbmi->cfl_alpha_idx, mbmi->tx_size, xd->tx_type_map[0], rd->rate, rd->dist,
                     rd->rdcost);
#define INTRA_FIELD(group, name) n += snprintf(o + n, room - (size_t)n, ", \"" #group "." #name "\": %d", (int)sf->group.name);
    INTRA_SEARCH_FIELDS(INTRA_FIELD)
#undef INTRA_FIELD
    n += snprintf(o + n, room - (size_t)n, ", \"intra_y_mode_mask\": [%d, %d, %d, %d, %d], \"intra_uv_mode_mask\": [%d, %d, %d, %d, %d]",
                  sf->intra_sf.intra_y_mode_mask[0], sf->intra_sf.intra_y_mode_mask[1], sf->intra_sf.intra_y_mode_mask[2],
                  sf->intra_sf.intra_y_mode_mask[3], sf->intra_sf.intra_y_mode_mask[4],
                  sf->intra_sf.intra_uv_mode_mask[0], sf->intra_sf.intra_uv_mode_mask[1],
                  sf->intra_sf.intra_uv_mode_mask[2], sf->intra_sf.intra_uv_mode_mask[3],
                  sf->intra_sf.intra_uv_mode_mask[4]);
    if (!nonrd) {
        n += snprintf(o + n, room - (size_t)n,
                      ", \"rate_y\": %" PRId64 ", \"rate_y_tokenonly\": %" PRId64 ", \"dist_y\": %" PRId64
                      ", \"best_rd_in\": %" PRId64,
                      av1_vectors_luma[0], av1_vectors_luma[1], av1_vectors_luma[2], av1_vectors_luma[3]);
    }
    n += snprintf(o + n, room - (size_t)n, ", \"tx_mode_search_type\": %d",
                  (int)x->txfm_search_params.tx_mode_search_type);
    n += snprintf(o + n, room - (size_t)n,
                  ", \"mi_row\": %d, \"mi_col\": %d, \"partition\": %d, \"above_mode\": %d, \"left_mode\": %d, "
                  "\"above_skip\": %d, \"left_skip\": %d, \"above_tx\": %d, \"left_tx\": %d",
                  xd->mi_row, xd->mi_col, mbmi->partition, xd->above_mbmi->mode, xd->left_mbmi->mode,
                  xd->above_mbmi->skip_txfm, xd->left_mbmi->skip_txfm, xd->above_mbmi->tx_size, xd->left_mbmi->tx_size);
    const int bw4 = mi_size_wide[bsize], bh4 = mi_size_high[bsize];
    n += snprintf(o + n, room - (size_t)n, ", \"above_txfm\": [");
    for (int i = 0; i < bw4; ++i) n += snprintf(o + n, room - (size_t)n, i ? ", %d" : "%d", xd->above_txfm_context[i]);
    n += snprintf(o + n, room - (size_t)n, "], \"left_txfm\": [");
    for (int i = 0; i < bh4; ++i) n += snprintf(o + n, room - (size_t)n, i ? ", %d" : "%d", xd->left_txfm_context[i]);
    n += snprintf(o + n, room - (size_t)n, "], \"planes\": [");
    for (int p = 0; p < 3; ++p) {
        const struct macroblockd_plane * pd = &xd->plane[p];
        const int ssx = pd->subsampling_x, ssy = pd->subsampling_y;
        const int pw = 64 >> ssx, ph = 64 >> ssy, w = (bw4 * 4) >> ssx, h = (bh4 * 4) >> ssy;
        const int col = (xd->mi_col * 4) >> ssx, row = (xd->mi_row * 4) >> ssy;
        n += snprintf(o + n, room - (size_t)n, "%s{\"above_ctx\": [", p ? ", " : "");
        for (int i = 0; i < w / 4; ++i) n += snprintf(o + n, room - (size_t)n, i ? ", %d" : "%d", pd->above_entropy_context[i]);
        n += snprintf(o + n, room - (size_t)n, "], \"left_ctx\": [");
        for (int i = 0; i < h / 4; ++i) n += snprintf(o + n, room - (size_t)n, i ? ", %d" : "%d", pd->left_entropy_context[i]);
        /* The reconstruction above (from the corner, at most 2w + 1 samples inside the frame) and to the left (at most
         * 2h samples). */
        n += snprintf(o + n, room - (size_t)n, "], \"above\": \"");
        const uint8_t * dst = pd->dst.buf;
        for (int i = -1; i < 2 * w && col + i < pw; ++i) n += snprintf(o + n, room - (size_t)n, "%02x", dst[-pd->dst.stride + i]);
        n += snprintf(o + n, room - (size_t)n, "\", \"left\": \"");
        for (int i = 0; i < 2 * h && row + i < ph; ++i) n += snprintf(o + n, room - (size_t)n, "%02x", dst[i * pd->dst.stride - 1]);
        n += snprintf(o + n, room - (size_t)n, "\"}");
    }
    n += snprintf(o + n, room - (size_t)n, "]");
    if (n >= (int)room) {
        fprintf(stderr, "av1_vectors: intra-search output overflow\n");
        exit(1);
    }
}

/* One seeded 8-bit plane: 0 a gradient with noise, 1 stripes at a seeded angle, 2 uniform noise, 3 flat with +-2 noise,
 * 4 two flat regions split at a seeded position with noise. */
static void intra_search_plane(uint8_t * plane, int w, int h, int pattern)
{
    const int a = (int)next(9) - 4, b = (int)next(9) - 4, lo = (int)next(256), hi = (int)next(256);
    const int period = 2 + (int)next(6), split = 1 + (int)next((uint32_t)w - 1), vertical = (int)next(2);
    for (int y = 0; y < h; ++y) {
        for (int x = 0; x < w; ++x) {
            int v;
            switch (pattern) {
            case 0: v = lo + (x * a + y * b) * 3 + (int)next(9) - 4; break;
            case 1: v = (((x * a + y * b) / period) & 1 ? hi : lo) + (int)next(7) - 3; break;
            case 2: v = (int)next(256); break;
            case 3: v = lo + (int)next(5) - 2; break;
            default: v = ((vertical ? x : y) < split ? lo : hi) + (int)next(11) - 5; break;
            }
            plane[y * w + x] = (uint8_t)(v < 0 ? 0 : v > 255 ? 255 : v);
        }
    }
}

static void intra_search(void)
{
    static const int cqs[] = { 8, 20, 32, 44, 56 };
    static uint8_t planes[3][64 * 64], quadrant[32 * 32];
    int index = 0, attempt = 0;
    av1_vectors_intra_hook = intra_hook;
    for (int group = 0; group < 4; ++group) {
        const int speed = group < 2 ? 6 : 9, side = group % 2 ? 32 : 16;
        for (int found = 0; found < 16; ++attempt) {
            if (attempt >= 4000) {
                fprintf(stderr, "av1_vectors: intra-search found too few %dx%d blocks at speed %d\n", side, side, speed);
                exit(1);
            }
            const int cq = cqs[attempt % 5];
            const uint64_t case_seed = 140000 + (uint64_t)attempt;
            seed(case_seed);
            for (int p = 0; p < 3; ++p) {
                const int w = p ? 32 : 64, q = w / 2;
                for (int quad = 0; quad < 4; ++quad) {
                    intra_search_plane(quadrant, q, q, (int)next(5));
                    for (int y = 0; y < q; ++y) {
                        memcpy(&planes[p][(y + (quad / 2) * q) * w + (quad % 2) * q], &quadrant[y * q], (size_t)q);
                    }
                }
                custom_planes[p] = planes[p];
            }
            intra_seen.found = 0;
            intra_seen.target = side == 16 ? BLOCK_16X16 : BLOCK_32X32;
            struct settings s = { 64, 64, 8, Y420, 1, 6, 1, 13, 1, speed, cq };
            aom_codec_ctx_t codec;
            encode_one(&codec, &s);
            aom_codec_destroy(&codec);
            if (!intra_seen.found) {
                continue;
            }
            ++found;
            printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"speed\": %d, \"side\": %d, \"cq\": %d, \"y\": ",
                   index++ ? "," : "", case_seed, speed, side, cq);
            print_hex(planes[0], 64 * 64);
            printf(", \"u\": ");
            print_hex(planes[1], 32 * 32);
            printf(", \"v\": ");
            print_hex(planes[2], 32 * 32);
            printf("}, \"out\": {%s}}", intra_seen.out);
        }
    }
    custom_planes[0] = custom_planes[1] = custom_planes[2] = NULL;
    av1_vectors_intra_hook = NULL;
}

/* ---- partition ---- */

/* The size in bytes of the OBU_FRAME (header included) in the captured temporal unit. */
static size_t frame_obu_bytes(void)
{
    size_t pos = 0;
    while (pos < captured_size) {
        const size_t start = pos;
        const int type = (captured[pos] >> 3) & 15, extension = (captured[pos] >> 2) & 1;
        pos += 1 + (size_t)extension;
        uint64_t size = 0;
        for (int shift = 0; pos < captured_size; shift += 7) {
            const uint8_t byte = captured[pos++];
            size |= (uint64_t)(byte & 0x7f) << shift;
            if (!(byte & 0x80)) break;
        }
        pos += (size_t)size;
        if (type == OBU_FRAME) return pos - start;
    }
    fprintf(stderr, "av1_vectors: partition found no frame OBU\n");
    exit(1);
}

/* The squared error of libaom's decoded frame against one source plane. */
static uint64_t plane_sse(const aom_image_t * image, int plane, const uint8_t * source, int w, int h)
{
    uint64_t sse = 0;
    for (int y = 0; y < h; ++y) {
        const uint8_t * row = image->planes[plane] + (size_t)y * (size_t)image->stride[plane];
        for (int x = 0; x < w; ++x) {
            const int d = (int)row[x] - (int)source[y * w + x];
            sse += (uint64_t)(d * d);
        }
    }
    return sse;
}

/* libaom's partition and luma mode decisions on 8 seeded 128x128 4:2:0 frames per speed (6 and 9), with every loop
   filter and delta q off at a fixed cq: per 8x8 position the block size and luma mode, the frame OBU's size and the
   squared error of the decoded frame per plane. Each frame tiles 32x32 luma (16x16 chroma) patterns. */
static void partition(void)
{
    static const int cqs[] = { 12, 24, 36, 48 };
    static uint8_t planes[3][128 * 128], tile[32 * 32];
    int index = 0;
    filters_off = 1;
    for (int speed = 6; speed <= 9; speed += 3) {
        for (int frame = 0; frame < 8; ++frame) {
            const uint64_t case_seed = 160000 + (uint64_t)frame;
            const int cq = cqs[frame % 4];
            seed(case_seed);
            for (int p = 0; p < 3; ++p) {
                const int w = p ? 64 : 128, t = w / 4;
                for (int i = 0; i < 16; ++i) {
                    intra_search_plane(tile, t, t, (int)next(5));
                    for (int y = 0; y < t; ++y) {
                        memcpy(&planes[p][(y + (i / 4) * t) * w + (i % 4) * t], &tile[y * t], (size_t)t);
                    }
                }
                custom_planes[p] = planes[p];
            }
            struct settings s = { 128, 128, 8, Y420, 1, 6, 1, 13, 1, speed, cq };
            aom_codec_ctx_t codec;
            encode_one(&codec, &s);
            const struct AV1_COMP * cpi = av1_vectors_compressor(&codec);
            const CommonModeInfoParams * mi = &cpi->common.mi_params;
            printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"speed\": %d, \"cq\": %d, \"y\": ", index++ ? "," : "",
                   case_seed, speed, cq);
            print_hex(planes[0], 128 * 128);
            printf(", \"u\": ");
            print_hex(planes[1], 64 * 64);
            printf(", \"v\": ");
            print_hex(planes[2], 64 * 64);
            printf("}, \"out\": {\"base_qindex\": %d, \"frame_bytes\": %zu, \"bsize\": [",
                   cpi->common.quant_params.base_qindex, frame_obu_bytes());
            for (int i = 0; i < 16 * 16; ++i) {
                const MB_MODE_INFO * m = mi->mi_grid_base[(i / 16) * 2 * mi->mi_stride + (i % 16) * 2];
                printf(i ? ", %d" : "%d", (int)m->bsize);
            }
            printf("], \"y_mode\": [");
            for (int i = 0; i < 16 * 16; ++i) {
                const MB_MODE_INFO * m = mi->mi_grid_base[(i / 16) * 2 * mi->mi_stride + (i % 16) * 2];
                printf(i ? ", %d" : "%d", (int)m->mode);
            }
            aom_codec_destroy(&codec);

            aom_codec_ctx_t decoder;
            if (aom_codec_dec_init(&decoder, aom_codec_av1_dx(), NULL, 0) != AOM_CODEC_OK ||
                aom_codec_decode(&decoder, captured, captured_size, NULL) != AOM_CODEC_OK) {
                fail_codec(&decoder, "aom_codec_decode");
            }
            aom_codec_iter_t iter = NULL;
            const aom_image_t * image = aom_codec_get_frame(&decoder, &iter);
            if (!image || image->bit_depth != 8 || (image->fmt & AOM_IMG_FMT_HIGHBITDEPTH)) {
                fprintf(stderr, "av1_vectors: partition decoded no 8-bit frame\n");
                exit(1);
            }
            printf("], \"sse\": [%" PRIu64 ", %" PRIu64 ", %" PRIu64 "]}}", plane_sse(image, 0, planes[0], 128, 128),
                   plane_sse(image, 1, planes[1], 64, 64), plane_sse(image, 2, planes[2], 64, 64));
            aom_codec_destroy(&decoder);
        }
    }
    custom_planes[0] = custom_planes[1] = custom_planes[2] = NULL;
    filters_off = 0;
}

/* ---- loopfilter ---- */

typedef void (*lpf_fn)(uint8_t * s, int pitch, const uint8_t * blimit, const uint8_t * limit, const uint8_t * thresh);
typedef void (*highbd_lpf_fn)(uint16_t * s, int pitch, const uint8_t * blimit, const uint8_t * limit,
                              const uint8_t * thresh, int bd);

/* Each filter on seeded blocks at every level: lowbd at depth 8 (the path libaom's 8-bit encoder takes), highbd above. */
static void loopfilter(void)
{
    static const int lengths[] = { 4, 6, 8, 14 };
    static const lpf_fn lowbd[2][4] = {
        { aom_lpf_vertical_4_c, aom_lpf_vertical_6_c, aom_lpf_vertical_8_c, aom_lpf_vertical_14_c },
        { aom_lpf_horizontal_4_c, aom_lpf_horizontal_6_c, aom_lpf_horizontal_8_c, aom_lpf_horizontal_14_c },
    };
    static const highbd_lpf_fn highbd[2][4] = {
        { aom_highbd_lpf_vertical_4_c, aom_highbd_lpf_vertical_6_c, aom_highbd_lpf_vertical_8_c,
          aom_highbd_lpf_vertical_14_c },
        { aom_highbd_lpf_horizontal_4_c, aom_highbd_lpf_horizontal_6_c, aom_highbd_lpf_horizontal_8_c,
          aom_highbd_lpf_horizontal_14_c },
    };
    static AV1_COMMON cm;
    int index = 0;
    for (int depth = 8; depth <= 12; depth += 2) {
        const int shift = depth - 8, maximum = (1 << depth) - 1;
        for (int l = 0; l < 4; ++l) {
            for (int dir = 0; dir < 2; ++dir) {
                for (int level = 0; level <= MAX_LOOP_FILTER; ++level) {
                    const int sharpness = (level + lengths[l] + depth) % 8;
                    seed(180000 + (uint64_t)index);
                    cm.lf.sharpness_level = sharpness;
                    av1_loop_filter_init(&cm);
                    const loop_filter_thresh * t = &cm.lf_info.lfthr[level];
                    /* across: 16 samples, the edge between 7 and 8; along: 4 lines. */
                    static const int noises[] = { 0, 1, 3, 12 }, steps[] = { 2, 8, 40 };
                    const int noise = noises[next(4)] << shift, step_range = steps[next(3)];
                    uint16_t px[64];
                    for (int line = 0; line < 4; ++line) {
                        const int base = (int)next((uint32_t)maximum + 1);
                        const int step = ((int)next((uint32_t)(2 * step_range + 1)) - step_range) << shift;
                        for (int i = 0; i < 16; ++i) {
                            int v = base + (i >= 8 ? step : 0) + (int)next((uint32_t)(2 * noise + 1)) - noise;
                            v = v < 0 ? 0 : v > maximum ? maximum : v;
                            px[dir == 0 ? line * 16 + i : i * 4 + line] = (uint16_t)v;
                        }
                    }
                    printf("%s\n{\"in\": {\"depth\": %d, \"length\": %d, \"dir\": %d, \"level\": %d, \"sharpness\": %d, "
                           "\"px\": [",
                           index++ ? "," : "", depth, lengths[l], dir, level, sharpness);
                    for (int i = 0; i < 64; ++i) printf(i ? ", %d" : "%d", px[i]);
                    const int pitch = dir == 0 ? 16 : 4, at = dir == 0 ? 8 : 8 * 4;
                    if (depth == 8) {
                        uint8_t px8[64];
                        for (int i = 0; i < 64; ++i) px8[i] = (uint8_t)px[i];
                        lowbd[dir][l](px8 + at, pitch, t->mblim, t->lim, t->hev_thr);
                        for (int i = 0; i < 64; ++i) px[i] = px8[i];
                    } else {
                        highbd[dir][l](px + at, pitch, t->mblim, t->lim, t->hev_thr, depth);
                    }
                    printf("]}, \"out\": {\"mblim\": %d, \"lim\": %d, \"hev_thr\": %d, \"px\": [", t->mblim[0], t->lim[0],
                           t->hev_thr[0]);
                    for (int i = 0; i < 64; ++i) printf(i ? ", %d" : "%d", px[i]);
                    printf("]}}");
                }
            }
        }
    }
}

/* ---- lpf-search ---- */

static void print_levels(const struct AV1_COMP * cpi)
{
    const struct loopfilter * lf = &cpi->common.lf;
    printf("\"base_qindex\": %d, \"filter_level\": [%d, %d, %d, %d], \"sharpness\": %d",
           cpi->common.quant_params.base_qindex, lf->filter_level[0], lf->filter_level[1], lf->filter_level_u,
           lf->filter_level_v, lf->sharpness_level);
}

/* The levels av1_pick_filter_level chose for frames encoded with the loop filter on and CDEF and restoration off. */
static void lpf_search(void)
{
    static const int cqs[] = { 12, 24, 36, 48 };
    static uint8_t planes[3][128 * 128], tile[32 * 32];
    int index = 0;
    cdef_lr_off = 1;
    for (int speed = 6; speed <= 9; speed += 3) {
        for (int frame = 0; frame < 4; ++frame) {
            const uint64_t case_seed = 160000 + (uint64_t)frame;
            const int cq = cqs[frame];
            seed(case_seed);
            for (int p = 0; p < 3; ++p) {
                const int w = p ? 64 : 128, t = w / 4;
                for (int i = 0; i < 16; ++i) {
                    intra_search_plane(tile, t, t, (int)next(5));
                    for (int y = 0; y < t; ++y) {
                        memcpy(&planes[p][(y + (i / 4) * t) * w + (i % 4) * t], &tile[y * t], (size_t)t);
                    }
                }
                custom_planes[p] = planes[p];
            }
            struct settings s = { 128, 128, 8, Y420, 1, 6, 1, 13, 1, speed, cq };
            aom_codec_ctx_t codec;
            encode_one(&codec, &s);
            printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"speed\": %d, \"cq\": %d, \"depth\": 8, \"y\": ",
                   index++ ? "," : "", case_seed, speed, cq);
            print_hex(planes[0], 128 * 128);
            printf(", \"u\": ");
            print_hex(planes[1], 64 * 64);
            printf(", \"v\": ");
            print_hex(planes[2], 64 * 64);
            printf("}, \"out\": {");
            print_levels(av1_vectors_compressor(&codec));
            printf(", \"frame_bytes\": %zu", frame_obu_bytes());
            aom_codec_destroy(&codec);

            aom_codec_ctx_t decoder;
            if (aom_codec_dec_init(&decoder, aom_codec_av1_dx(), NULL, 0) != AOM_CODEC_OK ||
                aom_codec_decode(&decoder, captured, captured_size, NULL) != AOM_CODEC_OK) {
                fail_codec(&decoder, "aom_codec_decode");
            }
            aom_codec_iter_t iter = NULL;
            const aom_image_t * image = aom_codec_get_frame(&decoder, &iter);
            if (!image || image->bit_depth != 8 || (image->fmt & AOM_IMG_FMT_HIGHBITDEPTH)) {
                fprintf(stderr, "av1_vectors: lpf-search decoded no 8-bit frame\n");
                exit(1);
            }
            printf(", \"sse\": [%" PRIu64 ", %" PRIu64 ", %" PRIu64 "]}}", plane_sse(image, 0, planes[0], 128, 128),
                   plane_sse(image, 1, planes[1], 64, 64), plane_sse(image, 2, planes[2], 64, 64));
            aom_codec_destroy(&decoder);
        }
        custom_planes[0] = custom_planes[1] = custom_planes[2] = NULL;
        for (int depth = 8; depth <= 12; depth += 2) {
            const int cq = depth == 8 ? 63 : depth == 10 ? 40 : 30;
            struct settings s = { 64, 64, depth, Y420, 1, 6, 1, 13, 1, speed, cq };
            aom_codec_ctx_t codec;
            encode_one(&codec, &s);
            printf(",\n{\"in\": {\"speed\": %d, \"cq\": %d, \"depth\": %d}, \"out\": {", speed, cq, depth);
            print_levels(av1_vectors_compressor(&codec));
            printf("}}");
            aom_codec_destroy(&codec);
        }
    }
    cdef_lr_off = 0;
}

/* ---- cdef ---- */

static void print_hex16(const uint16_t * data, size_t size)
{
    putchar('"');
    for (size_t i = 0; i < size; ++i) {
        printf("%04x", data[i]);
    }
    putchar('"');
}

static void cdef_kernel(void)
{
    /* pli, xdec, ydec */
    static const int layouts[][3] = { { 0, 0, 0 }, { 1, 1, 1 }, { 1, 1, 0 }, { 1, 0, 0 }, { 2, 1, 1 }, { 2, 1, 0 } };
    static uint16_t inbuf[CDEF_INBUF_SIZE], dst[CDEF_INBUF_SIZE], window[64 * 64];
    static int dir[CDEF_NBLOCKS][CDEF_NBLOCKS], var[CDEF_NBLOCKS][CDEF_NBLOCKS];
    cdef_list dlist[16];
    for (int index = 0; index < 384; ++index) {
        seed(170000 + (uint64_t)index);
        const int * l = layouts[index % 6];
        const int pli = l[0], xdec = l[1], ydec = l[2];
        const int level = (index / 6) % 16, signalled = index / 96, sec = signalled + (signalled == 3);
        const int depth = 8 + 2 * (int)next(3), coeff_shift = depth - 8, maximum = (1 << depth) - 1;
        const int damping = 3 + (int)next(4), nb = 1 + (int)next(3);
        const int bw = 8 >> xdec, bh = 8 >> ydec, w = nb * bw, h = nb * bh;
        const int top = (int)next(2), left = (int)next(2), bottom = (int)next(2), right = (int)next(2);
        const int pattern = (int)next(4), a = (int)next(9) - 4, b = (int)next(9) - 4, period = 2 + (int)next(6);
        const int lo = (int)next((uint32_t)maximum + 1), hi = (int)next((uint32_t)maximum + 1), split = (int)next((uint32_t)w);
        const int noise = 1 << coeff_shift;
        uint16_t * in = inbuf + CDEF_VBORDER * CDEF_BSTRIDE + CDEF_HBORDER;
        const int ww = w + 2 * CDEF_HBORDER, wh = h + 2 * CDEF_VBORDER;
        for (int y = -CDEF_VBORDER; y < h + CDEF_VBORDER; ++y) {
            for (int x = -CDEF_HBORDER; x < w + CDEF_HBORDER; ++x) {
                int v;
                switch (pattern) {
                case 0: v = (int)next((uint32_t)maximum + 1); break;
                case 1: v = (((x * a + y * b + 64) / period) & 1 ? hi : lo) + (int)next(7 * noise) - 3 * noise; break;
                case 2: v = lo + (x * a + y * b) * 3 * noise + (int)next(9 * noise) - 4 * noise; break;
                default: v = (x < split ? lo : hi) + (int)next(11 * noise) - 5 * noise; break;
                }
                v = v < 0 ? 0 : v > maximum ? maximum : v;
                if ((top && y < 0) || (bottom && y >= h) || (left && x < 0) || (right && x >= w)) v = CDEF_VERY_LARGE;
                in[y * CDEF_BSTRIDE + x] = (uint16_t)v;
                window[(y + CDEF_VBORDER) * ww + x + CDEF_HBORDER] = (uint16_t)v;
            }
        }
        int count = 0;
        for (int by = 0; by < nb; ++by) {
            for (int bx = 0; bx < nb; ++bx) {
                if (next(4) || (count == 0 && by == nb - 1 && bx == nb - 1)) {
                    dlist[count].by = (uint8_t)by;
                    dlist[count].bx = (uint8_t)bx;
                    count++;
                }
            }
        }
        memset(dir, 0, sizeof(dir));
        memset(var, 0, sizeof(var));
        memset(dst, 0, sizeof(dst));
        printf("%s\n{\"in\": {\"depth\": %d, \"pli\": %d, \"xdec\": %d, \"ydec\": %d, \"level\": %d, \"sec\": %d, "
               "\"damping\": %d, \"blocks\": [",
               index ? "," : "", depth, pli, xdec, ydec, level, sec, damping);
        for (int i = 0; i < count; ++i) printf("%s[%d, %d]", i ? ", " : "", dlist[i].by, dlist[i].bx);
        printf("]");
        if (pli) {
            printf(", \"dir\": [");
            for (int i = 0; i < count; ++i) {
                dir[dlist[i].by][dlist[i].bx] = (int)next(8);
                printf("%s%d", i ? ", " : "", dir[dlist[i].by][dlist[i].bx]);
            }
            printf("]");
        }
        printf(", \"width\": %d, \"height\": %d, \"window\": ", w, h);
        print_hex16(window, (size_t)(ww * wh));
        av1_cdef_filter_fb(NULL, dst, CDEF_BSTRIDE, in, xdec, ydec, dir, NULL, var, pli, dlist, count, level, sec,
                           damping, coeff_shift);
        for (int y = 0; y < h; ++y) memcpy(&window[y * w], &dst[y * CDEF_BSTRIDE], (size_t)w * sizeof(uint16_t));
        printf("}, \"out\": {\"dst\": ");
        print_hex16(window, (size_t)(w * h));
        printf(", \"dir\": [");
        for (int i = 0; i < count; ++i) printf("%s%d", i ? ", " : "", dir[dlist[i].by][dlist[i].bx]);
        printf("], \"var\": [");
        for (int i = 0; i < count; ++i) printf("%s%d", i ? ", " : "", pli ? 0 : var[dlist[i].by][dlist[i].bx]);
        printf("]}}");
    }
}

/* ---- cdef-search ---- */

static int plane_width_of(int width, int layout, int plane)
{
    return plane && layout != Y444 ? (width + 1) >> 1 : width;
}

static int plane_height_of(int height, int layout, int plane)
{
    return plane && layout == Y420 ? (height + 1) >> 1 : height;
}

/* Decodes the captured temporal unit and copies its planes (16-bit samples) into out. */
static void decode_planes(uint16_t * out[3], int width, int height, int layout, int depth)
{
    aom_codec_ctx_t decoder;
    if (aom_codec_dec_init(&decoder, aom_codec_av1_dx(), NULL, 0) != AOM_CODEC_OK ||
        aom_codec_decode(&decoder, captured, captured_size, NULL) != AOM_CODEC_OK) {
        fail_codec(&decoder, "aom_codec_decode");
    }
    aom_codec_iter_t iter = NULL;
    const aom_image_t * image = aom_codec_get_frame(&decoder, &iter);
    if (!image || (int)image->bit_depth != depth) {
        fprintf(stderr, "av1_vectors: cdef-search decoded no %d-bit frame\n", depth);
        exit(1);
    }
    const int wide = (image->fmt & AOM_IMG_FMT_HIGHBITDEPTH) != 0;
    for (int p = 0; p < (layout == MONO ? 1 : 3); ++p) {
        const int pw = plane_width_of(width, layout, p), ph = plane_height_of(height, layout, p);
        for (int y = 0; y < ph; ++y) {
            const uint8_t * row = image->planes[p] + (size_t)y * (size_t)image->stride[p];
            for (int x = 0; x < pw; ++x) out[p][y * pw + x] = wide ? ((const uint16_t *)row)[x] : row[x];
        }
    }
    aom_codec_destroy(&decoder);
}

static void print_planes(uint16_t * planes[3], int width, int height, int layout, int depth)
{
    static const char * names[3] = { "y", "u", "v" };
    static uint8_t bytes[2 * 128 * 128];
    for (int p = 0; p < (layout == MONO ? 1 : 3); ++p) {
        const int n = plane_width_of(width, layout, p) * plane_height_of(height, layout, p);
        for (int i = 0; i < n; ++i) {
            if (depth > 8) {
                bytes[2 * i] = (uint8_t)(planes[p][i] >> 8);
                bytes[2 * i + 1] = (uint8_t)planes[p][i];
            } else {
                bytes[i] = (uint8_t)planes[p][i];
            }
        }
        printf("%s\"%s\": ", p ? ", " : "", names[p]);
        print_hex(bytes, (size_t)(depth > 8 ? 2 * n : n));
    }
}

/* skip_txfm per 4x4 unit, CDEF info and cdef_strength per 64x64 of the encoder's last frame. */
static void read_cdef_state(const struct AV1_COMP * cpi, char * skip, int * sb, int * nsb)
{
    const CommonModeInfoParams * mi = &cpi->common.mi_params;
    for (int r = 0; r < mi->mi_rows; ++r) {
        for (int c = 0; c < mi->mi_cols; ++c) skip[r * mi->mi_cols + c] = mi->mi_grid_base[r * mi->mi_stride + c]->skip_txfm ? '1' : '0';
    }
    skip[mi->mi_rows * mi->mi_cols] = 0;
    *nsb = 0;
    for (int r = 0; r < mi->mi_rows; r += 16) {
        for (int c = 0; c < mi->mi_cols; c += 16) {
            int all_skip = 1;
            for (int y = r; y < mi->mi_rows && y < r + 16; ++y) {
                for (int x = c; x < mi->mi_cols && x < c + 16; ++x) all_skip &= skip[y * mi->mi_cols + x] == '1';
            }
            sb[(*nsb)++] = all_skip ? -1 : mi->mi_grid_base[r * mi->mi_stride + c]->cdef_strength;
        }
    }
}

static void print_cdef_info(const struct AV1_COMP * cpi)
{
    const CdefInfo * info = &cpi->common.cdef_info;
    printf("\"base_qindex\": %d, \"rdmult\": %d, \"damping\": %d, \"bits\": %d, \"strengths\": [",
           cpi->common.quant_params.base_qindex, cpi->rd.RDMULT, info->cdef_damping, info->cdef_bits);
    for (int i = 0; i < info->nb_cdef_strengths; ++i) printf("%s%d", i ? ", " : "", info->cdef_strengths[i]);
    printf("], \"uv_strengths\": [");
    for (int i = 0; i < info->nb_cdef_strengths; ++i) printf("%s%d", i ? ", " : "", info->cdef_uv_strengths[i]);
    printf("]");
}

static void cdef_search_kernel(void)
{
    static const int cqs[] = { 12, 24, 36, 48 };
    /* speed, width, height, depth, layout, cq (0: the cqs above by frame) */
    static const int frames[][6] = {
        { 6, 128, 128, 8, Y420, 0 }, { 6, 128, 128, 8, Y420, 0 }, { 6, 128, 128, 8, Y420, 0 },
        { 6, 128, 128, 8, Y420, 0 }, { 6, 104, 80, 8, Y420, 30 }, { 6, 64, 64, 8, MONO, 30 },
        { 6, 64, 64, 8, Y444, 30 },  { 6, 64, 64, 8, Y422, 30 },  { 6, 64, 64, 10, Y420, 30 },
        { 6, 64, 64, 12, Y420, 30 }, { 9, 128, 128, 8, Y420, 0 }, { 9, 128, 128, 8, Y420, 0 },
        { 9, 128, 128, 8, Y420, 0 }, { 9, 128, 128, 8, Y420, 0 }, { 9, 104, 80, 8, Y420, 30 },
        { 9, 64, 64, 10, Y420, 30 }, { 9, 64, 64, 8, MONO, 30 },
    };
    static uint8_t planes8[3][128 * 128], tile[32 * 32];
    static uint16_t source[3][128 * 128], recon[3][128 * 128], after[3][128 * 128];
    static char skip_off[32 * 32 + 1], skip_on[32 * 32 + 1];
    int sb_off[4], sb_on[4], nsb;
    int index = 0;
    for (int f = 0; f < (int)(sizeof(frames) / sizeof(frames[0])); ++f) {
        const int speed = frames[f][0], width = frames[f][1], height = frames[f][2], depth = frames[f][3];
        const int layout = frames[f][4], cq = frames[f][5] ? frames[f][5] : cqs[f % 4];
        const uint64_t case_seed = 180000 + (uint64_t)f;
        seed(case_seed);
        for (int p = 0; p < 3; ++p) {
            const int pw = plane_width_of(width, layout, p), ph = plane_height_of(height, layout, p);
            const int t = p && layout != Y444 ? 16 : 32;
            for (int ty = 0; ty < ph; ty += t) {
                for (int tx = 0; tx < pw; tx += t) {
                    intra_search_plane(tile, t, t, (int)next(5));
                    for (int y = ty; y < ph && y < ty + t; ++y) {
                        for (int x = tx; x < pw && x < tx + t; ++x) {
                            const int v8 = tile[(y - ty) * t + x - tx];
                            planes8[p][y * pw + x] = (uint8_t)v8;
                            source[p][y * pw + x] =
                                (uint16_t)(depth > 8 ? (v8 << (depth - 8)) | (int)next(1u << (depth - 8)) : v8);
                        }
                    }
                }
            }
            if (depth > 8) {
                custom_planes16[p] = source[p];
            } else {
                custom_planes[p] = planes8[p];
            }
        }
        struct settings s = { width, height, depth, layout, 1, 6, 1, 13, 1, speed, cq };
        uint16_t * recon_planes[3] = { recon[0], recon[1], recon[2] };
        uint16_t * after_planes[3] = { after[0], after[1], after[2] };
        uint16_t * source_planes[3] = { source[0], source[1], source[2] };
        aom_codec_ctx_t codec;
        cdef_lr_off = 1;
        encode_one(&codec, &s);
        read_cdef_state(av1_vectors_compressor(&codec), skip_off, sb_off, &nsb);
        aom_codec_destroy(&codec);
        decode_planes(recon_planes, width, height, layout, depth);
        cdef_lr_off = 0;
        encode_one(&codec, &s);
        const struct AV1_COMP * cpi = av1_vectors_compressor(&codec);
        read_cdef_state(cpi, skip_on, sb_on, &nsb);
        if (strcmp(skip_off, skip_on) != 0) {
            fprintf(stderr, "av1_vectors: cdef-search frame %d codes other blocks with CDEF on\n", f);
            exit(1);
        }
        printf("%s\n{\"in\": {\"seed\": %" PRIu64 ", \"speed\": %d, \"cq\": %d, \"width\": %d, \"height\": %d, "
               "\"depth\": %d, \"layout\": \"%s\", ",
               index++ ? "," : "", case_seed, speed, cq, width, height, depth, layout_names[layout]);
        print_planes(source_planes, width, height, layout, depth);
        printf(", \"recon\": {");
        print_planes(recon_planes, width, height, layout, depth);
        printf("}, \"skip\": \"%s\"}, \"out\": {", skip_on);
        print_cdef_info(cpi);
        printf(", \"sb\": [");
        for (int i = 0; i < nsb; ++i) printf("%s%d", i ? ", " : "", sb_on[i]);
        printf("]");
        aom_codec_destroy(&codec);
        decode_planes(after_planes, width, height, layout, depth);
        uint64_t hash = 0xcbf29ce484222325ull;
        for (int p = 0; p < (layout == MONO ? 1 : 3); ++p) {
            const int n = plane_width_of(width, layout, p) * plane_height_of(height, layout, p);
            for (int i = 0; i < n; ++i) {
                hash = (hash ^ (after[p][i] & 0xff)) * 0x100000001b3ull;
                hash = (hash ^ (after[p][i] >> 8)) * 0x100000001b3ull;
            }
        }
        printf(", \"hash\": \"%016" PRIx64 "\"}}", hash);
        custom_planes[0] = custom_planes[1] = custom_planes[2] = NULL;
        custom_planes16[0] = custom_planes16[1] = custom_planes16[2] = NULL;
    }
    for (int depth = 8; depth <= 12; depth += 2) {
        for (int cq = 1; cq <= 63; cq += depth == 8 ? 2 : 6) {
            struct settings s = { 64, 64, depth, Y420, 1, 6, 1, 13, 1, 9, cq };
            aom_codec_ctx_t codec;
            encode_one(&codec, &s);
            printf(",\n{\"in\": {\"speed\": 9, \"cq\": %d, \"depth\": %d}, \"out\": {", cq, depth);
            print_cdef_info(av1_vectors_compressor(&codec));
            printf("}}");
            aom_codec_destroy(&codec);
        }
    }
}

/* ---- quality-map ---- */

static void quality_map(void)
{
    enum { side = 64 };
    seed(0x51);
    for (int quality = 0; quality <= 100; ++quality) {
        avifImage * image = avifImageCreate(side, side, 8, AVIF_PIXEL_FORMAT_YUV420);
        avifEncoder * encoder = avifEncoderCreate();
        avifRWData output = AVIF_DATA_EMPTY;
        if (!image || !encoder || avifImageAllocatePlanes(image, AVIF_PLANES_YUV) != AVIF_RESULT_OK) {
            fprintf(stderr, "av1_vectors: out of memory in quality-map\n");
            exit(1);
        }
        image->colorPrimaries = AVIF_COLOR_PRIMARIES_BT709;
        image->transferCharacteristics = AVIF_TRANSFER_CHARACTERISTICS_SRGB;
        image->matrixCoefficients = AVIF_MATRIX_COEFFICIENTS_BT601;
        image->yuvRange = AVIF_RANGE_FULL;
        for (int plane = 0; plane < 3; ++plane) {
            int h = plane ? side / 2 : side;
            int w = plane ? side / 2 : side;
            for (int y = 0; y < h; ++y) {
                uint8_t * row = image->yuvPlanes[plane] + (size_t)y * image->yuvRowBytes[plane];
                for (int x = 0; x < w; ++x) {
                    row[x] = (uint8_t)(plane ? 128 + (int)next(32) - 16 : (x * 3 + y * 2 + (int)next(24)) & 0xff);
                }
            }
        }
        encoder->codecChoice = AVIF_CODEC_CHOICE_AOM;
        encoder->maxThreads = 1;
        encoder->speed = 6;
        encoder->quality = quality;
        encoder->qualityAlpha = quality;
        static const char * options[][2] = { { "tune", "psnr" }, { "enable-palette", "0" }, { "enable-intrabc", "0" } };
        for (size_t i = 0; i < sizeof(options) / sizeof(options[0]); ++i) {
            if (avifEncoderSetCodecSpecificOption(encoder, options[i][0], options[i][1]) != AVIF_RESULT_OK) {
                fprintf(stderr, "av1_vectors: cannot set %s in quality-map\n", options[i][0]);
                exit(1);
            }
        }
        if (avifEncoderWrite(encoder, image, &output) != AVIF_RESULT_OK) {
            fprintf(stderr, "av1_vectors: avifEncoderWrite failed in quality-map: %s\n", encoder->diag.error);
            exit(1);
        }

        /* The still's only item is the colour item, all of mdat's payload. */
        size_t at = 0;
        size_t payload = 0;
        size_t length = 0;
        while (at + 8 <= output.size) {
            size_t box = ((size_t)output.data[at] << 24) | ((size_t)output.data[at + 1] << 16) |
                         ((size_t)output.data[at + 2] << 8) | output.data[at + 3];
            if (box < 8 || at + box > output.size) {
                break;
            }
            if (memcmp(output.data + at + 4, "mdat", 4) == 0) {
                payload = at + 8;
                length = box - 8;
                break;
            }
            at += box;
        }
        if (!length) {
            fprintf(stderr, "av1_vectors: no mdat in quality-map's file\n");
            exit(1);
        }
        aom_codec_ctx_t decoder;
        int qindex = -1;
        if (aom_codec_dec_init(&decoder, aom_codec_av1_dx(), NULL, 0) != AOM_CODEC_OK ||
            aom_codec_decode(&decoder, output.data + payload, length, NULL) != AOM_CODEC_OK ||
            aom_codec_control(&decoder, AOMD_GET_LAST_QUANTIZER, &qindex) != AOM_CODEC_OK) {
            fprintf(stderr, "av1_vectors: libaom could not decode quality-map's frame\n");
            exit(1);
        }
        aom_codec_destroy(&decoder);
        printf(quality ? ",\n{\"in\": {\"quality\": %d}, \"out\": {\"base_qindex\": %d}}"
                       : "\n{\"in\": {\"quality\": %d}, \"out\": {\"base_qindex\": %d}}",
               quality, qindex);
        avifRWDataFree(&output);
        avifEncoderDestroy(encoder);
        avifImageDestroy(image);
    }
}

/* ---- film-grain ---- */

static int grain_points(int (*points)[2], int max)
{
    int count = (int)next((uint32_t)max + 1);
    int values[256] = { 0 };
    for (int i = 0; i < count; ++i) values[next(256)] = 1;
    int n = 0;
    for (int v = 0; v < 256; ++v) {
        if (values[v]) {
            points[n][0] = v;
            points[n][1] = (int)next(256);
            ++n;
        }
    }
    return n;
}

static void print_grain_points(const char * name, const int (*points)[2], int count)
{
    printf(", \"%s\": [", name);
    for (int i = 0; i < count; ++i) printf("%s[%d, %d]", i ? ", " : "", points[i][0], points[i][1]);
    printf("]");
}

static void print_ar_coefficients(const char * name, const int * values, int count)
{
    printf(", \"%s\": [", name);
    for (int i = 0; i < count; ++i) printf("%s%d", i ? ", " : "", values[i]);
    printf("]");
}

static int grain_coefficient(void)
{
    return next(4) == 0 ? (int)next(256) - 128 : (int)next(33) - 16;
}

static void film_grain_kernel(void)
{
    /* layout: 0 mono, 1 420, 2 422, 3 444 */
    static const int widths[] = { 1, 2, 3, 17, 32, 33, 63, 64, 65, 97, 130, 149 };
    static const int heights[] = { 1, 2, 5, 31, 32, 34, 64, 66, 97, 128 };
    for (int index = 0; index < 240; ++index) {
        seed(190000 + (uint64_t)index);
        const int layout = index % 4, depth = 8 + 2 * ((index / 4) % 3), maximum = (1 << depth) - 1;
        const int ssx = layout == 1 || layout == 2, ssy = layout == 1, mono = layout == 0;
        const int width = widths[next(sizeof(widths) / sizeof(widths[0]))];
        const int height = heights[next(sizeof(heights) / sizeof(heights[0]))];
        const int identity = layout == 3 && next(2), pattern = (int)next(3), picture = (int)next(1u << 30);
        aom_film_grain_t g;
        memset(&g, 0, sizeof(g));
        g.apply_grain = 1;
        g.update_parameters = 1;
        g.bit_depth = (unsigned)depth;
        g.random_seed = (uint16_t)next(65536);
        g.num_y_points = next(4) == 0 ? 0 : grain_points(g.scaling_points_y, 14);
        g.chroma_scaling_from_luma = !mono && next(4) == 0;
        if (!(mono || g.chroma_scaling_from_luma || (ssx && ssy && g.num_y_points == 0))) {
            g.num_cb_points = grain_points(g.scaling_points_cb, 10);
            g.num_cr_points = grain_points(g.scaling_points_cr, 10);
            if (ssx && ssy && (g.num_cb_points == 0) != (g.num_cr_points == 0)) {
                g.num_cb_points = g.num_cr_points = 0;
            }
        }
        g.scaling_shift = 8 + (int)next(4);
        g.ar_coeff_lag = (int)next(4);
        const int positions_luma = 2 * g.ar_coeff_lag * (g.ar_coeff_lag + 1);
        const int positions_chroma = positions_luma + (g.num_y_points > 0);
        for (int i = 0; i < positions_luma; ++i) g.ar_coeffs_y[i] = grain_coefficient();
        for (int i = 0; i < positions_chroma; ++i) g.ar_coeffs_cb[i] = grain_coefficient();
        for (int i = 0; i < positions_chroma; ++i) g.ar_coeffs_cr[i] = grain_coefficient();
        g.ar_coeff_shift = 6 + (int)next(4);
        g.grain_scale_shift = (int)next(4);
        g.cb_mult = (int)next(256);
        g.cb_luma_mult = (int)next(256);
        g.cb_offset = (int)next(512);
        g.cr_mult = (int)next(256);
        g.cr_luma_mult = (int)next(256);
        g.cr_offset = (int)next(512);
        g.overlap_flag = (int)next(2);
        g.clip_to_restricted_range = (int)next(2);

        const int hbd = depth > 8;
        aom_img_fmt_t fmt = layout == 3 ? AOM_IMG_FMT_I444 : layout == 2 ? AOM_IMG_FMT_I422 : AOM_IMG_FMT_I420;
        if (hbd) fmt |= AOM_IMG_FMT_HIGHBITDEPTH;
        aom_image_t * src = aom_img_alloc(NULL, fmt, (unsigned)width, (unsigned)height, 16);
        aom_image_t * dst = aom_img_alloc(NULL, fmt, (unsigned)(width + (width & 1)), (unsigned)(height + (height & 1)), 16);
        if (!src || !dst) {
            fprintf(stderr, "av1_vectors: film-grain could not allocate its images\n");
            exit(1);
        }
        src->bit_depth = (unsigned)depth;
        src->monochrome = mono;
        src->mc = identity ? AOM_CICP_MC_IDENTITY : AOM_CICP_MC_BT_709;
        seed((uint64_t)picture);
        for (int plane = 0; plane < (mono ? 1 : 3); ++plane) {
            const int pw = plane ? (width + ssx) >> ssx : width, ph = plane ? (height + ssy) >> ssy : height;
            const int level = (int)next((uint32_t)maximum + 1);
            for (int y = 0; y < ph; ++y) {
                for (int x = 0; x < pw; ++x) {
                    int v;
                    switch (pattern) {
                    case 0: v = (int)next((uint32_t)maximum + 1); break;
                    case 1: v = next(2) ? maximum : 0; break;
                    default: v = level + (int)next(17) - 8; break;
                    }
                    v = v < 0 ? 0 : v > maximum ? maximum : v;
                    if (hbd) {
                        ((uint16_t *)(src->planes[plane] + y * src->stride[plane]))[x] = (uint16_t)v;
                    } else {
                        src->planes[plane][y * src->stride[plane] + x] = (uint8_t)v;
                    }
                }
            }
        }
        if (av1_add_film_grain(&g, src, dst) != 0) {
            fprintf(stderr, "av1_vectors: av1_add_film_grain failed on case %d\n", index);
            exit(1);
        }

        printf("%s\n{\"in\": {\"layout\": \"%s\", \"depth\": %d, \"width\": %d, \"height\": %d, \"identity\": %d, "
               "\"pattern\": %d, \"picture\": %d, \"grain\": {\"seed\": %d",
               index ? "," : "", layout_names[layout], depth, width, height, identity, pattern, picture,
               g.random_seed);
        print_grain_points("y", (const int (*)[2])g.scaling_points_y, g.num_y_points);
        print_grain_points("cb", (const int (*)[2])g.scaling_points_cb, g.num_cb_points);
        print_grain_points("cr", (const int (*)[2])g.scaling_points_cr, g.num_cr_points);
        printf(", \"csfl\": %d, \"scaling_shift\": %d, \"lag\": %d", g.chroma_scaling_from_luma, g.scaling_shift,
               g.ar_coeff_lag);
        print_ar_coefficients("ar_y", g.ar_coeffs_y, g.num_y_points ? positions_luma : 0);
        print_ar_coefficients("ar_cb", g.ar_coeffs_cb, g.num_cb_points || g.chroma_scaling_from_luma ? positions_chroma : 0);
        print_ar_coefficients("ar_cr", g.ar_coeffs_cr, g.num_cr_points || g.chroma_scaling_from_luma ? positions_chroma : 0);
        printf(", \"ar_shift\": %d, \"grain_scale_shift\": %d, \"cb_mult\": %d, \"cb_luma_mult\": %d, \"cb_offset\": %d, "
               "\"cr_mult\": %d, \"cr_luma_mult\": %d, \"cr_offset\": %d, \"overlap\": %d, \"clip\": %d}}, \"out\": {",
               g.ar_coeff_shift, g.grain_scale_shift, g.cb_mult, g.cb_luma_mult, g.cb_offset, g.cr_mult,
               g.cr_luma_mult, g.cr_offset, g.overlap_flag, g.clip_to_restricted_range);
        static const char * names[] = { "y", "u", "v" };
        for (int plane = 0; plane < 3; ++plane) {
            if (mono && plane) {
                printf(", \"%s\": null", names[plane]);
                continue;
            }
            const int pw = plane ? (width + ssx) >> ssx : width, ph = plane ? (height + ssy) >> ssy : height;
            uint64_t hash = 0xcbf29ce484222325ull;
            for (int y = 0; y < ph; ++y) {
                for (int x = 0; x < pw; ++x) {
                    const uint32_t v = hbd ? ((const uint16_t *)(dst->planes[plane] + y * dst->stride[plane]))[x]
                                           : dst->planes[plane][y * dst->stride[plane] + x];
                    hash = fnv_bytes(hash, v, 2);
                }
            }
            printf("%s\"%s\": \"%016" PRIx64 "\"", plane ? ", " : "", names[plane], hash);
        }
        printf("}}");
        aom_img_free(src);
        aom_img_free(dst);
    }
}

int main(int argc, char ** argv)
{
    static const struct {
        const char * name;
        void (*run)(void);
    } kernels[] = { { "entenc", entenc }, { "obu-header", obu_header }, { "speed-features", speed_features },
                    { "txb", txb }, { "rgb2yuv", rgb2yuv }, { "yuv-to-rgb", yuv_to_rgb }, { "rd-math", rd_math },
                    { "scan", scan_kernel }, { "fwd-txfm", fwd_txfm }, { "inv-txfm", inv_txfm },
                    { "quant", quant }, { "optimize-b", optimize_b },
                    { "intra-pred", intra_pred }, { "intra-edge", intra_edge }, { "cfl", cfl_kernel },
                    { "costs", costs_kernel }, { "dist", dist_kernel },
                    { "intra-search", intra_search }, { "partition", partition },
                    { "loopfilter", loopfilter }, { "lpf-search", lpf_search },
                    { "cdef", cdef_kernel }, { "cdef-search", cdef_search_kernel },
                    { "quality-map", quality_map }, { "film-grain", film_grain_kernel } };
    for (size_t i = 0; argc == 2 && i < sizeof(kernels) / sizeof(kernels[0]); ++i) {
        if (strcmp(argv[1], kernels[i].name) == 0) {
            int version = aom_codec_version();
            printf("{\"kernel\": \"%s\", \"libaom\": \"%d.%d.%d\", \"cases\": [", kernels[i].name, (version >> 16) & 0xff,
                   (version >> 8) & 0xff, version & 0xff);
            kernels[i].run();
            printf("\n]}\n");
            return 0;
        }
    }
    fprintf(stderr, "usage: av1_vectors entenc|obu-header|speed-features|txb|rgb2yuv|yuv-to-rgb|rd-math|scan|fwd-txfm|inv-txfm|quant|optimize-b|intra-pred|intra-edge|cfl|costs|dist|intra-search|partition|loopfilter|lpf-search|cdef|cdef-search|quality-map|film-grain\n");
    return 2;
}
