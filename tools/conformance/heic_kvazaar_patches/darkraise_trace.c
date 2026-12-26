#include "darkraise_trace.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "cu.h"
#include "sao.h"
#include "videoframe.h"

static FILE *trace;
static int opened;
static long seen[256][65];
static long written[256][65];
static long cap;
static long step = 1;

static int is_open(void)
{
  if (!opened) {
    opened = 1;
    const char *path = getenv("DARKRAISE_TRACE");
    if (path) {
      trace = fopen(path, "wb");
      if (!trace) {
        perror(path);
        exit(1);
      }
      cap = getenv("DARKRAISE_TRACE_MAX") ? atol(getenv("DARKRAISE_TRACE_MAX")) : 0;
      step = getenv("DARKRAISE_TRACE_STEP") ? atol(getenv("DARKRAISE_TRACE_STEP")) : 1;
    }
  }
  return trace != NULL;
}

int dr_trace_wants(int kind, int width)
{
  if (!is_open()) return 0;
  long n = seen[kind][width]++;
  if (n % step != 0 || (cap && written[kind][width] >= cap)) return 0;
  written[kind][width]++;
  return 1;
}

void dr_trace_bytes(const void *data, size_t size)
{
  if (fwrite(data, 1, size, trace) != size) {
    perror("DARKRAISE_TRACE");
    exit(1);
  }
}

void dr_trace_begin(int kind, int width)
{
  uint8_t head[2] = { (uint8_t)kind, (uint8_t)width };
  dr_trace_bytes(head, 2);
}

void dr_trace_i32(int32_t value) { dr_trace_bytes(&value, 4); }

void dr_trace_f64(double value) { dr_trace_bytes(&value, 8); }

void dr_trace_block(const kvz_pixel *samples, int stride, int width, int height)
{
  for (int y = 0; y < height; ++y) {
    for (int x = 0; x < width; ++x) {
      uint16_t v = samples[y * stride + x];
      dr_trace_bytes(&v, 2);
    }
  }
}

/* The 169 context states in HM's order (HevcContexts of the C# decoder); entries an intra slice of Kvazaar does not
 * hold are 0xff. */
void dr_trace_contexts(const cabac_data_t *cabac)
{
  uint8_t s[169];
  memset(s, 0xff, sizeof(s));
#define PUT(at, field, count) memcpy(&s[at], &cabac->ctx.field, (count))
  PUT(0, sao_merge_flag_model, 1);
  PUT(1, sao_type_idx_model, 1);
  PUT(2, split_flag_model, 3);
  PUT(5, cu_transquant_bypass, 1);
  PUT(6, part_size_model, 4);
  PUT(10, intra_mode_model, 1);
  PUT(11, chroma_pred_model, 2);
  PUT(13, trans_subdiv_model, 3);
  PUT(16, qt_cbf_model_luma, 4);
  PUT(21, qt_cbf_model_chroma, 4);
  PUT(29, transform_skip_model_luma, 1);
  PUT(30, transform_skip_model_chroma, 1);
  PUT(31, cu_ctx_last_x_luma, 15);
  PUT(46, cu_ctx_last_x_chroma, 15);
  PUT(61, cu_ctx_last_y_luma, 15);
  PUT(76, cu_ctx_last_y_chroma, 15);
  PUT(91, cu_sig_coeff_group_model, 4);
  PUT(95, cu_sig_model_luma, 27);
  PUT(122, cu_sig_model_chroma, 15);
  PUT(139, cu_one_model_luma, 16);
  PUT(155, cu_one_model_chroma, 8);
  PUT(163, cu_abs_model_luma, 4);
  PUT(167, cu_abs_model_chroma, 2);
#undef PUT
  dr_trace_bytes(s, sizeof(s));
}

/* The search leaves what its choice does not use as the stack held it, and each compiler lays the stack out in its own
 * way: such a field is written as 0. Offsets 0 and 5 are those of edge category 0, which has none. */
static void put_sao(const sao_info_t *sao, int planes)
{
  const int band = sao->type == SAO_TYPE_BAND;
  const int edge = sao->type == SAO_TYPE_EDGE;
  dr_trace_i32(sao->type);
  dr_trace_i32(edge ? sao->eo_class : 0);
  dr_trace_i32(sao->merge_left_flag);
  dr_trace_i32(sao->merge_up_flag);
  for (int i = 0; i < 2; ++i) dr_trace_i32(band && i < planes ? sao->band_position[i] : 0);
  for (int i = 0; i < 2 * NUM_SAO_EDGE_CATEGORIES; ++i) {
    const int used = (band || edge) && i % NUM_SAO_EDGE_CATEGORIES != 0 && i / NUM_SAO_EDGE_CATEGORIES < planes;
    dr_trace_i32(used ? sao->offsets[i] : 0);
  }
}

/* stage 0: the CTU's decisions, levels and unfiltered reconstruction after the search, with the contexts it started
 * from; stage 1: its samples as the SAO search reads them, and the SAO parameters; stage 2: the contexts after it is
 * coded. */
void dr_trace_lcu(encoder_state_t *state, int x, int y, int stage)
{
  if (!is_open() || getenv("DARKRAISE_TRACE_LCU") == NULL) return;
  const videoframe_t *frame = state->tile->frame;
  const int width = MIN(LCU_WIDTH, frame->width - x);
  const int height = MIN(LCU_WIDTH, frame->height - y);
  const int chroma = state->encoder_control->chroma_format != KVZ_CSP_400;
  dr_trace_begin('L', stage);
  dr_trace_i32(x);
  dr_trace_i32(y);
  dr_trace_i32(width);
  dr_trace_i32(height);
  dr_trace_i32(chroma);
  if (stage == 2) {
    dr_trace_contexts(&state->cabac);
    return;
  }
  dr_trace_block(&frame->rec->y[y * frame->rec->stride + x], frame->rec->stride, width, height);
  if (chroma) {
    const int stride = frame->rec->stride / 2;
    dr_trace_block(&frame->rec->u[y / 2 * stride + x / 2], stride, width / 2, height / 2);
    dr_trace_block(&frame->rec->v[y / 2 * stride + x / 2], stride, width / 2, height / 2);
  }
  if (stage == 1) {
    const int at = y / LCU_WIDTH * frame->width_in_lcu + x / LCU_WIDTH;
    if (state->encoder_control->cfg.sao_type) {
      put_sao(&frame->sao_luma[at], 1);
      if (chroma) put_sao(&frame->sao_chroma[at], 2);
    }
    return;
  }
  dr_trace_contexts(&state->cabac);
  for (int cy = 0; cy < height; cy += 4) {
    for (int cx = 0; cx < width; cx += 4) {
      const cu_info_t *cu = kvz_cu_array_at_const(frame->cu_array, x + cx, y + cy);
      uint8_t cell[8] = { cu->depth, cu->tr_depth, cu->part_size, cu->tr_skip, (uint8_t)cu->intra.mode,
                          (uint8_t)cu->intra.mode_chroma, (uint8_t)(cu->cbf & 0xff), (uint8_t)(cu->cbf >> 8) };
      dr_trace_bytes(cell, 8);
    }
  }
  dr_trace_bytes(state->coeff->y, sizeof(coeff_t) * LCU_WIDTH * LCU_WIDTH);
  if (chroma) {
    dr_trace_bytes(state->coeff->u, sizeof(coeff_t) * LCU_WIDTH * LCU_WIDTH / 4);
    dr_trace_bytes(state->coeff->v, sizeof(coeff_t) * LCU_WIDTH * LCU_WIDTH / 4);
  }
}
