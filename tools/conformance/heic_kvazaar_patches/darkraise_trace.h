#ifndef DARKRAISE_TRACE_H_
#define DARKRAISE_TRACE_H_

#include "cabac.h"
#include "encoderstate.h"

/* The file named by DARKRAISE_TRACE receives the records heic_encode_generate.py documents; unset, nothing is written.
 * DARKRAISE_TRACE_MAX caps the records of one kind and block width (0, the default, caps nothing) and
 * DARKRAISE_TRACE_STEP keeps one call in that many. One thread only. */
int dr_trace_wants(int kind, int width);
void dr_trace_begin(int kind, int width);
void dr_trace_bytes(const void *data, size_t size);
void dr_trace_i32(int32_t value);
void dr_trace_f64(double value);
void dr_trace_block(const kvz_pixel *samples, int stride, int width, int height);
void dr_trace_contexts(const cabac_data_t *cabac);
void dr_trace_lcu(encoder_state_t *state, int x, int y, int stage);

#endif
