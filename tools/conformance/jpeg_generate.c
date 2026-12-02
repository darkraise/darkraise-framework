/* Writes the JPEG conformance matrix with libjpeg-turbo's compressor, deterministically.
 *
 *   jpeg_generate --set commit|full <sources-dir> <out-dir>
 *
 * <sources-dir> holds photo.pam, synthetic.pam and grayphoto.pam (binary PNM or PAM, MAXVAL 255). Each output is
 * <out-dir>/<source>-<mode>.jpg. The commit set crops the sources to 48x40 (the restart rows to 64x64) and writes one
 * row per value of each matrix axis; the full set crops to at most 256x256 and adds the pairs entropy coding x
 * sampling and mode x precision. Exit 0 when every file is written; 64 on bad usage; 66 when a source cannot be read; 70 when
 * libjpeg refuses a case. */
#include <errno.h>
#include <fcntl.h>
#include <setjmp.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include "jpeglib.h"

enum { C_YCC, C_GRAY, C_RGB, C_CMYK, C_YCCK };
enum { M_NONE, M_ICC, M_EXIF, M_XMP, M_IPTC };

typedef struct {
    int width, height, channels;
    unsigned char *px;
} image;

typedef struct {
    const char *source;
    int arith, progressive, ext, lossless, predictor, pt;
    int quality, precision;
    int samp[3][2]; /* h, v per component; samp[0][0] == 0 keeps libjpeg's default (2x2, 1x1, 1x1) */
    int color, adobe, restart, meta, dac;
    int width, height; /* 0 keeps the set's crop */
    int large;
} gcase;

static const char *out_dir;
static const image *sources[3];
static const char *const source_names[3] = {"photo", "synthetic", "grayphoto"};
static int crop_w, crop_h;

static void fail(int code, const char *message, const char *detail)
{
    fprintf(stderr, "%s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    exit(code);
}

static int read_token(FILE *in, char *token, size_t size)
{
    int c;
    size_t used = 0;
    do {
        c = fgetc(in);
        if (c == '#')
            while (c != '\n' && c != EOF)
                c = fgetc(in);
    } while (c == ' ' || c == '\t' || c == '\n' || c == '\r');
    while (c != EOF && c != ' ' && c != '\t' && c != '\n' && c != '\r') {
        if (used + 1 < size)
            token[used++] = (char)c;
        c = fgetc(in);
    }
    token[used] = 0;
    return used > 0;
}

/* Reads P5, P6 or P7 with MAXVAL 255; a P7 alpha channel is dropped. */
static image *read_image(const char *path)
{
    FILE *in = fopen(path, "rb");
    if (in == NULL)
        fail(66, "cannot open", path);
    char token[64];
    int width = 0, height = 0, depth = 0, maxval = 0;
    if (!read_token(in, token, sizeof token))
        fail(66, "empty image", path);
    if (strcmp(token, "P5") == 0 || strcmp(token, "P6") == 0) {
        depth = token[1] == '5' ? 1 : 3;
        char w[16], h[16], m[16];
        if (!read_token(in, w, sizeof w) || !read_token(in, h, sizeof h) || !read_token(in, m, sizeof m))
            fail(66, "bad PNM header", path);
        width = atoi(w);
        height = atoi(h);
        maxval = atoi(m);
    } else if (strcmp(token, "P7") == 0) {
        while (read_token(in, token, sizeof token) && strcmp(token, "ENDHDR") != 0) {
            char value[64];
            if (!read_token(in, value, sizeof value))
                fail(66, "bad PAM header", path);
            if (strcmp(token, "WIDTH") == 0)
                width = atoi(value);
            else if (strcmp(token, "HEIGHT") == 0)
                height = atoi(value);
            else if (strcmp(token, "DEPTH") == 0)
                depth = atoi(value);
            else if (strcmp(token, "MAXVAL") == 0)
                maxval = atoi(value);
        }
    } else
        fail(66, "not a PNM or PAM file", path);
    if (width < 1 || height < 1 || depth < 1 || depth > 4 || maxval != 255)
        fail(66, "unsupported image (8-bit, 1 to 4 channels)", path);
    size_t count = (size_t)width * height * depth;
    unsigned char *raw = malloc(count);
    if (raw == NULL || fread(raw, 1, count, in) != count)
        fail(66, "short image data", path);
    fclose(in);
    image *img = malloc(sizeof *img);
    img->width = width;
    img->height = height;
    img->channels = depth >= 3 ? 3 : 1;
    img->px = malloc((size_t)width * height * img->channels);
    for (size_t i = 0; i < (size_t)width * height; i++)
        for (int c = 0; c < img->channels; c++)
            img->px[i * img->channels + c] = raw[i * depth + c];
    free(raw);
    return img;
}

/* One channel of the source pixel at (x, y), mirroring past the edges so a crop or a tiling never runs out. */
static int sample(const image *img, int x, int y, int c)
{
    int period_x = 2 * img->width, period_y = 2 * img->height;
    x %= period_x;
    y %= period_y;
    if (x >= img->width)
        x = period_x - 1 - x;
    if (y >= img->height)
        y = period_y - 1 - y;
    const unsigned char *p = img->px + ((size_t)y * img->width + x) * img->channels;
    if (img->channels == 1)
        return p[0];
    if (c < 0)
        return (p[0] * 299 + p[1] * 587 + p[2] * 114 + 500) / 1000;
    return p[c];
}

static unsigned widen(unsigned v, int precision)
{
    if (precision <= 8)
        return v >> (8 - precision);
    unsigned long long pattern = 0;
    int bits = 0;
    while (bits < precision) {
        pattern = (pattern << 8) | v;
        bits += 8;
    }
    return (unsigned)(pattern >> (bits - precision));
}

static const unsigned char exif_block[] = {
    'E', 'x', 'i', 'f', 0, 0, 'M', 'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0,
};
static const char xmp_block[] = "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF "
                                "xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>";
static const unsigned char iptc_block[] = {
    'P', 'h', 'o', 't', 'o', 's', 'h', 'o', 'p', ' ', '3', '.', '0', 0, '8', 'B', 'I', 'M', 0x04, 0x04, 0, 0,
    0, 0, 0, 10, 0x1C, 0x02, 0x05, 0x00, 0x05, 't', 'i', 't', 'l', 'e',
};

/* A 132-byte ICC v2.1 display profile header with no tags: enough for every reader to keep it as a block. */
static void icc_block(unsigned char *icc)
{
    memset(icc, 0, 132);
    icc[3] = 132;
    icc[8] = 0x02;
    icc[9] = 0x10;
    memcpy(icc + 12, "mntrRGB XYZ ", 12);
    memcpy(icc + 36, "acsp", 4);
    icc[68] = 0x00;
    icc[69] = 0x00;
    icc[70] = 0xF6;
    icc[71] = 0xD6;
    icc[73] = 0x01;
    icc[78] = 0xD3;
    icc[79] = 0x2D;
}

struct error_manager {
    struct jpeg_error_mgr pub;
    jmp_buf jump;
};

static char error_text[JMSG_LENGTH_MAX];

static void on_error(j_common_ptr cinfo)
{
    (*cinfo->err->format_message)(cinfo, error_text);
    longjmp(((struct error_manager *)cinfo->err)->jump, 1);
}

static void copy_huffman(j_compress_ptr cinfo, JHUFF_TBL **tables)
{
    tables[2] = jpeg_alloc_huff_table((j_common_ptr)cinfo);
    memcpy(tables[2]->bits, tables[1]->bits, sizeof tables[1]->bits);
    memcpy(tables[2]->huffval, tables[1]->huffval, sizeof tables[1]->huffval);
}

static void encode(const gcase *k, const char *id)
{
    char path[4096];
    snprintf(path, sizeof path, "%s/%s.jpg", out_dir, id);
    int fd = open(path, O_WRONLY | O_CREAT | O_EXCL, 0644);
    if (fd < 0)
        fail(70, errno == EEXIST ? "two cases share an id" : "cannot create", path);
    FILE *out = fdopen(fd, "wb");

    const image *src = NULL;
    for (int i = 0; i < 3; i++)
        if (strcmp(k->source, source_names[i]) == 0)
            src = sources[i];
    int width = k->large ? 2000 : k->width ? k->width : crop_w;
    int height = k->large ? 2000 : k->height ? k->height : crop_h;
    if (!k->large) {
        if (width > src->width)
            width = src->width;
        if (height > src->height)
            height = src->height;
    }
    int x0 = k->large ? 0 : (src->width - width) / 2, y0 = k->large ? 0 : (src->height - height) / 2;
    int components = k->color == C_GRAY ? 1 : k->color == C_CMYK || k->color == C_YCCK ? 4 : 3;

    struct jpeg_compress_struct cinfo;
    struct error_manager err;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    unsigned short *volatile samples = NULL;
    void *volatile row = NULL;
    if (setjmp(err.jump)) {
        fprintf(stderr, "%s: %s\n", id, error_text);
        exit(70);
    }
    jpeg_create_compress(&cinfo);
    jpeg_stdio_dest(&cinfo, out);
    cinfo.image_width = (JDIMENSION)width;
    cinfo.image_height = (JDIMENSION)height;
    cinfo.input_components = components;
    cinfo.in_color_space = components == 1 ? JCS_GRAYSCALE : components == 4 ? JCS_CMYK : JCS_RGB;
    cinfo.data_precision = k->precision;
    jpeg_set_defaults(&cinfo);
    if (k->color == C_RGB)
        jpeg_set_colorspace(&cinfo, JCS_RGB);
    else if (k->color == C_YCCK)
        jpeg_set_colorspace(&cinfo, JCS_YCCK);
    if (components == 4)
        cinfo.write_Adobe_marker = k->adobe ? TRUE : FALSE;
    if (!k->lossless)
        jpeg_set_quality(&cinfo, k->quality, k->precision == 8 && !k->ext);
    if (k->samp[0][0] != 0)
        for (int c = 0; c < 3 && c < cinfo.num_components; c++) {
            cinfo.comp_info[c].h_samp_factor = k->samp[c][0];
            cinfo.comp_info[c].v_samp_factor = k->samp[c][1];
        }
    if (k->ext) {
        copy_huffman(&cinfo, cinfo.dc_huff_tbl_ptrs);
        copy_huffman(&cinfo, cinfo.ac_huff_tbl_ptrs);
        jpeg_component_info *last = &cinfo.comp_info[cinfo.num_components - 1];
        last->dc_tbl_no = 2;
        last->ac_tbl_no = 2;
    }
    if (k->arith) {
        cinfo.arith_code = TRUE;
        if (k->dac) {
            cinfo.arith_dc_L[0] = 2;
            cinfo.arith_dc_U[0] = 5;
            cinfo.arith_ac_K[0] = 10;
        }
    }
    cinfo.restart_interval = (unsigned)k->restart;
    if (k->progressive)
        jpeg_simple_progression(&cinfo);
    if (k->lossless) {
        if (components == 3)
            jpeg_set_colorspace(&cinfo, JCS_RGB);
        for (int c = 0; c < cinfo.num_components; c++)
            cinfo.comp_info[c].h_samp_factor = cinfo.comp_info[c].v_samp_factor = 1;
        jpeg_enable_lossless(&cinfo, k->predictor, k->pt);
    }

    samples = malloc((size_t)width * height * components * sizeof(unsigned short));
    for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++) {
            unsigned short *p = samples + ((size_t)y * width + x) * components;
            int sx = x0 + x, sy = y0 + y;
            if (components == 1)
                p[0] = (unsigned short)sample(src, sx, sy, -1);
            else {
                int r = sample(src, sx, sy, 0), g = sample(src, sx, sy, 1), b = sample(src, sx, sy, 2);
                if (components == 3) {
                    p[0] = (unsigned short)r;
                    p[1] = (unsigned short)g;
                    p[2] = (unsigned short)b;
                } else {
                    int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
                    int black = (255 - max) / 2;
                    p[0] = (unsigned short)(255 - r - black);
                    p[1] = (unsigned short)(255 - g - black);
                    p[2] = (unsigned short)(255 - b - black);
                    p[3] = (unsigned short)black;
                }
            }
            for (int c = 0; c < components; c++)
                p[c] = (unsigned short)widen(p[c], k->precision);
        }

    jpeg_start_compress(&cinfo, TRUE);
    unsigned char icc[132];
    switch (k->meta) {
    case M_ICC:
        icc_block(icc);
        jpeg_write_icc_profile(&cinfo, icc, sizeof icc);
        break;
    case M_EXIF:
        jpeg_write_marker(&cinfo, JPEG_APP0 + 1, exif_block, sizeof exif_block);
        break;
    case M_XMP:
        jpeg_write_marker(&cinfo, JPEG_APP0 + 1, (const JOCTET *)xmp_block, sizeof xmp_block - 1);
        break;
    case M_IPTC:
        jpeg_write_marker(&cinfo, JPEG_APP0 + 13, iptc_block, sizeof iptc_block);
        break;
    }
    size_t row_samples = (size_t)width * components;
    row = malloc(row_samples * (k->precision <= 8 ? sizeof(JSAMPLE) : sizeof(J16SAMPLE)));
    for (int y = 0; y < height; y++) {
        const unsigned short *in = samples + (size_t)y * row_samples;
        if (k->precision <= 8) {
            for (size_t i = 0; i < row_samples; i++)
                ((JSAMPLE *)row)[i] = (JSAMPLE)in[i];
            JSAMPROW rows[1] = {(JSAMPROW)row};
            jpeg_write_scanlines(&cinfo, rows, 1);
        } else if (k->precision <= 12) {
            for (size_t i = 0; i < row_samples; i++)
                ((J12SAMPLE *)row)[i] = (J12SAMPLE)in[i];
            J12SAMPROW rows[1] = {(J12SAMPROW)row};
            jpeg12_write_scanlines(&cinfo, rows, 1);
        } else {
            for (size_t i = 0; i < row_samples; i++)
                ((J16SAMPLE *)row)[i] = (J16SAMPLE)in[i];
            J16SAMPROW rows[1] = {(J16SAMPROW)row};
            jpeg16_write_scanlines(&cinfo, rows, 1);
        }
    }
    jpeg_finish_compress(&cinfo);
    jpeg_destroy_compress(&cinfo);
    if (fclose(out) != 0)
        fail(70, "cannot write", path);
    free(row);
    free(samples);
}

static gcase base(const char *source)
{
    gcase k;
    memset(&k, 0, sizeof k);
    k.source = source;
    k.quality = 90;
    k.precision = 8;
    k.color = strcmp(source, "grayphoto") == 0 ? C_GRAY : C_YCC;
    return k;
}

static void emit(const gcase *k, const char *format, ...) __attribute__((format(printf, 2, 3)));

static void emit(const gcase *k, const char *format, ...)
{
    char mode[128], id[160];
    va_list args;
    va_start(args, format);
    vsnprintf(mode, sizeof mode, format, args);
    va_end(args);
    snprintf(id, sizeof id, "%s-%s", k->source, mode);
    encode(k, id);
}

static const struct {
    const char *name;
    int f[3][2];
} samplings[] = {
    {"444", {{1, 1}, {1, 1}, {1, 1}}},       {"422", {{2, 1}, {1, 1}, {1, 1}}},
    {"420", {{2, 2}, {1, 1}, {1, 1}}},       {"440", {{1, 2}, {1, 1}, {1, 1}}},
    {"411", {{4, 1}, {1, 1}, {1, 1}}},       {"1x2-2x1-1x1", {{1, 2}, {2, 1}, {1, 1}}},
    {"3x1-1x1-1x1", {{3, 1}, {1, 1}, {1, 1}}},
};

static void set_sampling(gcase *k, int index)
{
    memcpy(k->samp, samplings[index].f, sizeof k->samp);
}

static const char *const color_names[] = {"420", "gray", "rgb", "cmyk", "ycck"};

/* Every value of every axis once, on the 48x40 crops; the two arithmetic rows Task 16 tests by name. */
static void commit_set(void)
{
    static const int qualities[] = {10, 50, 90, 100};
    gcase k;
    for (int i = 0; i < 4; i++) {
        k = base("photo");
        k.quality = qualities[i];
        emit(&k, "huff-base-420-q%d", qualities[i]);
    }
    k = base("photo");
    k.ext = 1;
    emit(&k, "huff-ext-420-q90");
    k = base("synthetic");
    k.progressive = 1;
    emit(&k, "huff-prog-420-q90");
    k = base("synthetic");
    k.arith = 1;
    emit(&k, "arith-seq-420-q90");
    k.progressive = 1;
    emit(&k, "arith-prog-420-q90");
    k = base("synthetic");
    k.precision = 12;
    emit(&k, "huff-seq-420-q90-p12");
    for (int s = 0; s < (int)(sizeof samplings / sizeof samplings[0]); s++) {
        if (strcmp(samplings[s].name, "420") == 0)
            continue;
        k = base("synthetic");
        set_sampling(&k, s);
        emit(&k, "huff-base-%s-q90", samplings[s].name);
    }
    k = base("grayphoto");
    emit(&k, "huff-base-gray-q90");
    k = base("synthetic");
    k.color = C_RGB;
    emit(&k, "huff-base-rgb-q90");
    for (int color = C_CMYK; color <= C_YCCK; color++)
        for (int adobe = 1; adobe >= 0; adobe--) {
            k = base("synthetic");
            k.color = color;
            k.adobe = adobe;
            emit(&k, "huff-base-%s-%s-q90", color_names[color], adobe ? "app14" : "noapp14");
        }
    /* The photograph at the commit limit, so that the half-file truncation derived from rst1 cuts entropy data. */
    for (int restart = 1; restart <= 7; restart += 6) {
        k = base("photo");
        k.restart = restart;
        k.width = k.height = 64;
        emit(&k, "huff-base-420-q90-rst%d", restart);
    }
    static const int sizes[][2] = {{1, 1}, {7, 3}, {17, 9}};
    for (int i = 0; i < 3; i++) {
        k = base("synthetic");
        k.width = sizes[i][0];
        k.height = sizes[i][1];
        emit(&k, "huff-base-420-q90-%dx%d", sizes[i][0], sizes[i][1]);
    }
    for (int predictor = 1; predictor <= 7; predictor++) {
        k = base("synthetic");
        k.lossless = 1;
        k.predictor = predictor;
        emit(&k, "lossless-sel%d-pt0-8bit", predictor);
    }
    k = base("synthetic");
    k.lossless = 1;
    k.predictor = 1;
    k.pt = 2;
    emit(&k, "lossless-sel1-pt2-8bit");
    static const int precisions[] = {2, 12, 16};
    for (int i = 0; i < 3; i++) {
        k = base("synthetic");
        k.lossless = 1;
        k.predictor = 1;
        k.precision = precisions[i];
        emit(&k, "lossless-sel1-pt0-%dbit", precisions[i]);
    }
    static const char *const meta_names[] = {"", "icc", "exif", "xmp", "iptc"};
    for (int meta = M_ICC; meta <= M_IPTC; meta++) {
        k = base("photo");
        k.meta = meta;
        emit(&k, "huff-base-420-q90-%s", meta_names[meta]);
    }
    k = base("synthetic");
    k.arith = 1;
    k.restart = 1;
    emit(&k, "arith-seq-rst1");
    k = base("synthetic");
    k.arith = 1;
    k.dac = 1;
    emit(&k, "arith-dac");
}

/* The covering set on the full-size sources, with the pairs entropy coding x sampling and mode x precision. */
static void full_set(void)
{
    static const int qualities[] = {10, 50, 90, 100};
    static const int sizes[][2] = {{1, 1}, {7, 3}, {17, 9}};
    static const int precisions[] = {2, 8, 12, 16};
    static const char *const meta_names[] = {"", "icc", "exif", "xmp", "iptc"};
    for (int s = 0; s < 3; s++) {
        const char *source = source_names[s];
        int gray = strcmp(source, "grayphoto") == 0;
        const char *layout = gray ? "gray" : "420";
        gcase k;
        for (int i = 0; i < 4; i++) {
            k = base(source);
            k.quality = qualities[i];
            emit(&k, "huff-base-%s-q%d", layout, qualities[i]);
            k.ext = 1;
            emit(&k, "huff-ext-%s-q%d", layout, qualities[i]);
        }
        for (int precision = 8; precision <= 12; precision += 4)
            for (int arith = 0; arith <= 1; arith++)
                for (int progressive = 0; progressive <= 1; progressive++) {
                    if (precision == 8 && !arith && !progressive)
                        continue;
                    k = base(source);
                    k.precision = precision;
                    k.arith = arith;
                    k.progressive = progressive;
                    emit(&k, "%s-%s-%s-q90%s", arith ? "arith" : "huff", progressive ? "prog" : "seq", layout,
                         precision == 12 ? "-p12" : "");
                }
        if (!gray) {
            for (int i = 0; i < (int)(sizeof samplings / sizeof samplings[0]); i++)
                for (int arith = 0; arith <= 1; arith++) {
                    if (strcmp(samplings[i].name, "420") == 0)
                        continue;
                    k = base(source);
                    set_sampling(&k, i);
                    k.arith = arith;
                    emit(&k, "%s-%s-q90", arith ? "arith-seq" : "huff-base", samplings[i].name);
                }
            k = base(source);
            k.color = C_RGB;
            emit(&k, "huff-base-rgb-q90");
            for (int color = C_CMYK; color <= C_YCCK; color++)
                for (int adobe = 1; adobe >= 0; adobe--) {
                    k = base(source);
                    k.color = color;
                    k.adobe = adobe;
                    emit(&k, "huff-base-%s-%s-q90", color_names[color], adobe ? "app14" : "noapp14");
                }
        }
        for (int arith = 0; arith <= 1; arith++)
            for (int restart = 1; restart <= 7; restart += 6) {
                k = base(source);
                k.arith = arith;
                k.restart = restart;
                emit(&k, "%s-%s-q90-rst%d", arith ? "arith-seq" : "huff-base", layout, restart);
            }
        for (int i = 0; i < 3; i++) {
            k = base(source);
            k.width = sizes[i][0];
            k.height = sizes[i][1];
            emit(&k, "huff-base-%s-q90-%dx%d", layout, sizes[i][0], sizes[i][1]);
        }
        for (int p = 0; p < 4; p++)
            for (int predictor = 1; predictor <= 7; predictor++)
                for (int pt = 0; pt <= 2; pt += 2) {
                    if (pt >= precisions[p])
                        continue;
                    k = base(source);
                    k.lossless = 1;
                    k.predictor = predictor;
                    k.pt = pt;
                    k.precision = precisions[p];
                    emit(&k, "lossless-sel%d-pt%d-%dbit", predictor, pt, precisions[p]);
                }
        if (strcmp(source, "photo") == 0) {
            for (int meta = M_ICC; meta <= M_IPTC; meta++) {
                k = base(source);
                k.meta = meta;
                emit(&k, "huff-base-420-q90-%s", meta_names[meta]);
            }
            k = base(source);
            k.large = 1;
            emit(&k, "huff-base-420-q90-large");
            k.progressive = 1;
            emit(&k, "huff-prog-420-q90-large");
        }
    }
}

int main(int argc, char **argv)
{
    if (argc != 5 || strcmp(argv[1], "--set") != 0 || (strcmp(argv[2], "commit") != 0 && strcmp(argv[2], "full") != 0)) {
        fprintf(stderr, "usage: jpeg_generate --set commit|full <sources-dir> <out-dir>\n");
        return 64;
    }
    int commit = strcmp(argv[2], "commit") == 0;
    out_dir = argv[4];
    for (int i = 0; i < 3; i++) {
        char path[4096];
        snprintf(path, sizeof path, "%s/%s.pam", argv[3], source_names[i]);
        sources[i] = read_image(path);
    }
    crop_w = commit ? 48 : 256;
    crop_h = commit ? 40 : 256;
    if (commit)
        commit_set();
    else
        full_set();
    return 0;
}
