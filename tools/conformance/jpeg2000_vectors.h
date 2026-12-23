/*
 * Records what OpenJPEG's code-block coder and wavelet transforms take and give, one JSON object a line, in the file
 * JPEG2000_VECTORS names. jpeg2000_build.py includes this in copies of t1.c and tcd.c and points their calls at the
 * vector_ functions; jpeg2000_generate.py writes vectors.json from the lines.
 */

#include <stdio.h>
#include <stdlib.h>

static FILE *vector_file(void)
{
    static FILE *file;
    if (!file && getenv("JPEG2000_VECTORS"))
        file = fopen(getenv("JPEG2000_VECTORS"), "a");
    return file;
}

static void vector_hex(FILE *f, const char *name, const void *data, size_t size)
{
    fprintf(f, ",\"%s\":\"", name);
    for (size_t i = 0; i < size; i++)
        fprintf(f, "%02x", ((const unsigned char *)data)[i]);
    fputc('"', f);
}

/* Flushed, because t1.c and tcd.c each have the file open. */
static void vector_end(FILE *f)
{
    fputs("}\n", f);
    fflush(f);
}

#ifdef VECTORS_T1

static void vector_block(FILE *f, const char *kind, opj_tcd_cblk_dec_t *b, OPJ_UINT32 orient, OPJ_UINT32 roi,
                         OPJ_UINT32 style)
{
    fprintf(f, "{\"kind\":\"%s\",\"width\":%d,\"height\":%d,\"orientation\":%u,\"bitPlanes\":%u,\"roiShift\":%u,\"bandBitPlanes\":%u,"
               "\"style\":%u,\"segments\":[", kind, b->x1 - b->x0, b->y1 - b->y0, orient, b->numbps, roi, b->Mb, style);
    for (OPJ_UINT32 i = 0; i < b->real_num_segs; i++)
        fprintf(f, "%s[%u,%u]", i ? "," : "", b->segs[i].len, b->segs[i].real_num_passes);
    fprintf(f, "],\"data\":\"");
    for (OPJ_UINT32 i = 0; i < b->numchunks; i++)
        for (OPJ_UINT32 j = 0; j < b->chunks[i].len; j++)
            fprintf(f, "%02x", b->chunks[i].data[j]);
    fputc('"', f);
}

static OPJ_BOOL vector_decode_cblk(opj_t1_t *t1, opj_tcd_cblk_dec_t *b, OPJ_UINT32 orient, OPJ_UINT32 roi,
                                   OPJ_UINT32 style, opj_event_mgr_t *manager, opj_mutex_t *mutex, OPJ_BOOL pterm)
{
    OPJ_BOOL result = opj_t1_decode_cblk(t1, b, orient, roi, style, manager, mutex, pterm);
    FILE *f = vector_file();
    if (f && result && !b->decoded_data)
    {
        vector_block(f, "decode", b, orient, roi, style);
        vector_hex(f, "result", t1->data, 4 * (size_t)t1->w * t1->h);
        vector_end(f);
    }
    return result;
}

static OPJ_BOOL vector_ht_decode_cblk(opj_t1_t *t1, opj_tcd_cblk_dec_t *b, OPJ_UINT32 orient, OPJ_UINT32 roi,
                                      OPJ_UINT32 style, opj_event_mgr_t *manager, opj_mutex_t *mutex, OPJ_BOOL pterm)
{
    OPJ_BOOL result = opj_t1_ht_decode_cblk(t1, b, orient, roi, style, manager, mutex, pterm);
    FILE *f = vector_file();
    if (f && result && !b->decoded_data)
    {
        vector_block(f, "ht-decode", b, orient, roi, style);
        vector_hex(f, "result", t1->data, 4 * (size_t)t1->w * t1->h);
        vector_end(f);
    }
    return result;
}

static const OPJ_INT32 *vector_plane;
static OPJ_UINT32 vector_stride;

static OPJ_FLOAT64 vector_encode_cblk(opj_t1_t *t1, opj_tcd_cblk_enc_t *b, OPJ_UINT32 orient, OPJ_UINT32 compno,
                                      OPJ_UINT32 level, OPJ_UINT32 reversible, OPJ_FLOAT64 step, OPJ_UINT32 style,
                                      OPJ_UINT32 comps, const OPJ_FLOAT64 *norms, OPJ_UINT32 norm_comps)
{
    OPJ_FLOAT64 result = opj_t1_encode_cblk(t1, b, orient, compno, level, reversible, step, style, comps, norms, norm_comps);
    FILE *f = vector_file();
    if (!f)
        return result;
    fprintf(f, "{\"kind\":\"encode\",\"width\":%u,\"height\":%u,\"orientation\":%u,\"level\":%u,\"reversible\":%s,"
               "\"stepSize\":%.17g,\"componentNorm\":%.17g,\"style\":%u,\"bitPlanes\":%u,\"distortion\":%.17g,\"passes\":[",
            t1->w, t1->h, orient, level, reversible ? "true" : "false", step,
            norms && compno < norm_comps ? norms[compno] : 1.0, style, b->numbps, result);
    for (OPJ_UINT32 i = 0; i < b->totalpasses; i++)
        fprintf(f, "%s[%u,%.17g,%u,%u]", i ? "," : "", b->passes[i].rate, b->passes[i].distortiondec, b->passes[i].len,
                b->passes[i].term);
    fputc(']', f);
    vector_hex(f, "result", b->data, b->totalpasses ? b->passes[b->totalpasses - 1].rate : 0);
    fprintf(f, ",\"input\":\"");
    for (OPJ_UINT32 y = 0; y < t1->h; y++)
        for (OPJ_UINT32 x = 0; x < 4 * t1->w; x++)
            fprintf(f, "%02x", ((const unsigned char *)(vector_plane + (size_t)y * vector_stride))[x]);
    fputc('"', f);
    vector_end(f);
    return result;
}

#else

typedef OPJ_BOOL (*vector_inverse)(opj_tcd_t *, opj_tcd_tilecomp_t *, OPJ_UINT32);
typedef OPJ_BOOL (*vector_forward)(opj_tcd_t *, opj_tcd_tilecomp_t *);

static OPJ_BOOL vector_dwt(const char *kind, vector_inverse inverse, vector_forward forward, opj_tcd_t *tcd,
                           opj_tcd_tilecomp_t *tilec, OPJ_UINT32 levels)
{
    FILE *f = vector_file();
    size_t size = 4 * (size_t)(tilec->x1 - tilec->x0) * (size_t)(tilec->y1 - tilec->y0);
    int record = f && size <= 6000 && size > 0;
    if (record)
    {
        fprintf(f, "{\"kind\":\"%s\",\"resolutions\":[", kind);
        for (OPJ_UINT32 r = 0; r < tilec->numresolutions; r++)
            fprintf(f, "%s[%d,%d,%d,%d]", r ? "," : "", tilec->resolutions[r].x0, tilec->resolutions[r].y0,
                    tilec->resolutions[r].x1, tilec->resolutions[r].y1);
        fputc(']', f);
        vector_hex(f, "input", tilec->data, size);
    }
    OPJ_BOOL result = inverse ? inverse(tcd, tilec, levels) : forward(tcd, tilec);
    if (record)
    {
        vector_hex(f, "result", tilec->data, size);
        vector_end(f);
    }
    return result;
}

#define vector_dwt_decode(tcd, tilec, levels) vector_dwt("inverse53", opj_dwt_decode, NULL, tcd, tilec, levels)
#define vector_dwt_decode_real(tcd, tilec, levels) vector_dwt("inverse97", opj_dwt_decode_real, NULL, tcd, tilec, levels)
#define vector_dwt_encode(tcd, tilec) vector_dwt("forward53", NULL, opj_dwt_encode, tcd, tilec, 0)
#define vector_dwt_encode_real(tcd, tilec) vector_dwt("forward97", NULL, opj_dwt_encode_real, tcd, tilec, 0)

#endif
