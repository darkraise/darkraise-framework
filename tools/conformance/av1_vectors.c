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
 *   rd-math         the RD arithmetic the all-intra speed-6 and speed-9 paths reach, one "site" per case (av1_vectors.py
 *                   holds the site table, every libaom transcendental call with why it is or is not reached):
 *                   "rd-mult" av1_compute_rd_mult for a key frame at tune=psnr ("in" qindex, depth and dc_q, the
 *                   av1_dc_quant_QTX step; "out" value), "log-dc-q-square" log1pf((float)(dc_q * dc_q) / 256.0f) with
 *                   dc_q shifted to 8 bits, "log-source-variance" log1pf((float)variance) ("out" bits, the float's IEEE
 *                   bits), "lapndz" av1_model_rd_from_var_lapndz ("in" var, n_log2, qstep; "out" rate, dist)
 *
 * Every encoder is all-intra, one thread, end usage Q, tune=psnr, palette and intra block copy off, as
 * avif_reference drives libaom through libavif. av1_vectors_compressor is the accessor avif_build.py adds to
 * av1_cx_iface.c, because the codec's private context is defined only there.
 */
#include <inttypes.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "aom/aom_encoder.h"
#include "avif/avif.h"
#include "aom/aomcx.h"
#include "aom_dsp/bitwriter.h"
#include "av1/common/entropy.h"
#include "av1/common/entropymode.h"
#include "av1/common/scan.h"
#include "av1/encoder/encoder.h"
#include "av1/encoder/encodetxb.h"
#include "av1/encoder/rd.h"
#include "av1/common/quant_common.h"
#include "config/aom_config.h"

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
                int value = plane && s->layout == MONO
                                ? (maximum + 1) / 2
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
    while (aom_codec_get_cx_data(codec, &iter) != NULL) {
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
    X(part_sf, partition_search_breakout_rate_thr) X(part_sf, ml_partition_search_breakout_model_index)                 \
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
#undef PRINT_FIELD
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

int main(int argc, char ** argv)
{
    static const struct {
        const char * name;
        void (*run)(void);
    } kernels[] = { { "entenc", entenc }, { "obu-header", obu_header }, { "speed-features", speed_features },
                    { "txb", txb }, { "rgb2yuv", rgb2yuv }, { "rd-math", rd_math } };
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
    fprintf(stderr, "usage: av1_vectors entenc|obu-header|speed-features|txb|rgb2yuv|rd-math\n");
    return 2;
}
