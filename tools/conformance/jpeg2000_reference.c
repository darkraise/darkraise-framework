/*
 * The JPEG 2000 conformance reference: OpenJPEG 2.5.4 built with strict IEEE arithmetic (jpeg2000_build.py).
 *
 *   jpeg2000_reference --version
 *   jpeg2000_reference components <in> <out.i32> [--reduce N] [--area x0,y0,x1,y1] [--stored]
 *   jpeg2000_reference deliver <in> <out.pam> [--reduce N] [--channels c,c,...[,aN]]
 *
 * components decodes with strict mode off and writes every component's samples, one component after another, as
 * little-endian 32-bit integers, and prints one JSON object: the image area, OpenJPEG's colour space and ICC length,
 * each component's dx, dy, x0, y0, w, h, prec, sgnd and alpha (the cdef type), and the number of warnings and errors
 * OpenJPEG reported. --stored leaves the pclr, cmap and cdef boxes out (OPJ_DPARAMETERS_IGNORE_PCLR_CMAP_CDEF_FLAG).
 *
 * deliver maps the decoded components to the samples the portable codec delivers (gray, RGB, CMYK or Lab with an optional
 * alpha channel) and writes them as a rgba16, CMYK or LAB PAM; it prints the pixel format's name and
 * the counts of warnings and errors. --channels gives the stored components of the colour channels in order, and aN the
 * straight alpha: opj_jp2_apply_cdef forgets a channel's type when it moves the component away. Exit 2: OpenJPEG refuses the
 * file, its message on stderr.
 */

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <openjpeg.h>

static int warnings, errors;
static char last_error[1024];

static void die(int code, const char *text)
{
    fprintf(stderr, "%s\n", text);
    exit(code);
}

static void on_warning(const char *text, void *data)
{
    (void)text;
    (void)data;
    warnings++;
}

static void on_error(const char *text, void *data)
{
    (void)data;
    errors++;
    snprintf(last_error, sizeof last_error, "%s", text);
}

static void on_info(const char *text, void *data)
{
    (void)text;
    (void)data;
}

static opj_image_t *decode(const char *path, int reduce, const char *area, int stored)
{
    unsigned char head[12] = {0};
    FILE *f = fopen(path, "rb");
    if (!f)
        die(1, "cannot open the input");
    size_t got = fread(head, 1, sizeof head, f);
    fclose(f);
    int raw = got >= 4 && head[0] == 0xFF && head[1] == 0x4F && head[2] == 0xFF && head[3] == 0x51;

    opj_codec_t *codec = opj_create_decompress(raw ? OPJ_CODEC_J2K : OPJ_CODEC_JP2);
    opj_set_info_handler(codec, on_info, NULL);
    opj_set_warning_handler(codec, on_warning, NULL);
    opj_set_error_handler(codec, on_error, NULL);
    opj_dparameters_t parameters;
    opj_set_default_decoder_parameters(&parameters);
    parameters.cp_reduce = (OPJ_UINT32)reduce;
    if (stored)
        parameters.flags |= OPJ_DPARAMETERS_IGNORE_PCLR_CMAP_CDEF_FLAG;
    opj_stream_t *stream = opj_stream_create_default_file_stream(path, OPJ_TRUE);
    opj_image_t *image = NULL;
    if (!stream || !opj_setup_decoder(codec, &parameters) || !opj_decoder_set_strict_mode(codec, OPJ_FALSE)
        || !opj_read_header(stream, codec, &image))
        die(2, last_error);
    if (area)
    {
        int x0, y0, x1, y1;
        if (sscanf(area, "%d,%d,%d,%d", &x0, &y0, &x1, &y1) != 4)
            die(1, "bad --area");
        if (!opj_set_decode_area(codec, image, x0, y0, x1, y1))
            die(2, last_error);
    }
    /* A failure in the end marker follows complete pixels, as opj_decompress' non-strict mode treats it. */
    if (!opj_decode(codec, stream, image))
        die(2, last_error);
    opj_end_decompress(codec, stream);
    opj_stream_destroy(stream);
    opj_destroy_codec(codec);
    for (OPJ_UINT32 c = 0; c < image->numcomps; c++)
        if (!image->comps[c].data && image->comps[c].w && image->comps[c].h)
            die(2, "a component has no samples");
    return image;
}

static int components(const char *in, const char *out, int reduce, const char *area, int stored)
{
    opj_image_t *image = decode(in, reduce, area, stored);
    FILE *f = fopen(out, "wb");
    if (!f)
        die(1, "cannot create the output");
    printf("{\"area\":[%u,%u,%u,%u],\"colourSpace\":%d,\"icc\":%u,\"components\":[", image->x0, image->y0, image->x1,
           image->y1, (int)image->color_space, image->icc_profile_len);
    for (OPJ_UINT32 c = 0; c < image->numcomps; c++)
    {
        const opj_image_comp_t *p = &image->comps[c];
        printf("%s{\"dx\":%u,\"dy\":%u,\"x0\":%u,\"y0\":%u,\"w\":%u,\"h\":%u,\"prec\":%u,\"sgnd\":%u,\"alpha\":%u}",
               c ? "," : "", p->dx, p->dy, p->x0, p->y0, p->w, p->h, p->prec, p->sgnd, p->alpha);
        size_t n = (size_t)p->w * p->h;
        if (n && fwrite(p->data, 4, n, f) != n)
            die(1, "short write");
    }
    printf("],\"warnings\":%d,\"errors\":%d}\n", warnings, errors);
    return fclose(f) ? 1 : 0;
}

/* The delivered grid: every step-th column and row of the reference grid, the smallest separations of a delivered
 * component, reduced by 2^r. */
typedef struct
{
    uint32_t dx, dy, x0, y0, w, h;
    int reduce;
} Grid;

static uint32_t up(uint32_t v, uint32_t d) { return (uint32_t)(((uint64_t)v + d - 1) / d); }

static Grid grid_of(const opj_image_t *image, const int *channel, int n, int reduce)
{
    Grid g = {UINT32_MAX, UINT32_MAX, 0, 0, 0, 0, reduce};
    for (int c = 0; c < n; c++)
    {
        const opj_image_comp_t *p = &image->comps[channel[c]];
        if (p->dx < g.dx)
            g.dx = p->dx;
        if (p->dy < g.dy)
            g.dy = p->dy;
    }
    uint32_t step = 1u << reduce;
    g.x0 = up(up(image->x0, g.dx), step);
    g.y0 = up(up(image->y0, g.dy), step);
    g.w = up(up(image->x1, g.dx), step) - g.x0;
    g.h = up(up(image->y1, g.dy), step) - g.y0;
    return g;
}

/* The sample of component p at or before pixel (x, y) of the grid, clamped into the component, as an unsigned value
 * of p->prec bits. */
static int64_t at(const opj_image_t *image, const opj_image_comp_t *p, const Grid *g, uint32_t x, uint32_t y)
{
    uint32_t step = 1u << g->reduce;
    int64_t cx = (int64_t)((uint64_t)(g->x0 + x) * g->dx / p->dx) - up(up(image->x0, p->dx), step);
    int64_t cy = (int64_t)((uint64_t)(g->y0 + y) * g->dy / p->dy) - up(up(image->y0, p->dy), step);
    cx = cx < 0 ? 0 : cx >= p->w ? p->w - 1 : cx;
    cy = cy < 0 ? 0 : cy >= p->h ? p->h - 1 : cy;
    return p->data[(size_t)cy * p->w + (size_t)cx] + (p->sgnd ? (int64_t)1 << (p->prec - 1) : 0);
}

static uint32_t scale(int64_t v, unsigned prec, uint32_t out)
{
    uint64_t top = (1ull << prec) - 1;
    return (uint32_t)(((uint64_t)v * out + top / 2) / top);
}

static uint32_t unpremultiply16(uint32_t c, uint32_t a)
{
    if (a == 0)
        return 0;
    uint64_t v = ((uint64_t)c * 65535u + a / 2) / a;
    return v > 65535 ? 65535u : (uint32_t)v;
}

static int clamp(int v, int top)
{
    return v < 0 ? 0 : v > top ? top : v;
}

/* openjpeg/src/bin/common/color.c, sycc_to_rgb. */
static void sycc(int64_t *v, int prec)
{
    int offset = 1 << (prec - 1), top = (1 << prec) - 1;
    int y = (int)v[0], cb = (int)v[1] - offset, cr = (int)v[2] - offset;
    v[0] = clamp(y + (int)(1.402 * (float)cr), top);
    v[1] = clamp(y - (int)(0.344 * (float)cb + 0.714 * (float)cr), top);
    v[2] = clamp(y + (int)(1.772 * (float)cb), top);
}

/* openjpeg/src/bin/common/color.c, color_esycc_to_rgb. */
static void esycc(int64_t *v, int prec)
{
    int flip = 1 << (prec - 1), top = (1 << prec) - 1;
    int y = (int)v[0], cb = (int)v[1] - flip, cr = (int)v[2] - flip;
    v[0] = clamp((int)((float)y - (float)0.0000368 * (float)cb + (float)1.40199 * (float)cr + (float)0.5), top);
    v[1] = clamp((int)((float)1.0003 * (float)y - (float)0.344125 * (float)cb - (float)0.7141128 * (float)cr + (float)0.5),
                 top);
    v[2] = clamp((int)((float)0.999823 * (float)y + (float)1.77204 * (float)cb - (float)0.000008 * (float)cr + (float)0.5),
                 top);
}

static void put16(FILE *f, uint32_t v)
{
    fputc((int)(v >> 8), f);
    fputc((int)(v & 255), f);
}

static void order(opj_image_t *image, const char *channels)
{
    opj_image_comp_t moved[8];
    OPJ_UINT32 n = 0;
    for (const char *c = channels; *c && n < 8; n++)
    {
        int alpha = *c == 'a';
        long from = strtol(c + alpha, (char **)&c, 10);
        if (from < 0 || from >= (long)image->numcomps)
            die(1, "bad --channels");
        moved[n] = image->comps[from];
        moved[n].alpha = (OPJ_UINT16)alpha;
        c += *c == ',';
    }
    if (n != image->numcomps)
        die(1, "--channels must name every component");
    memcpy(image->comps, moved, n * sizeof *moved);
}

static int deliver(const char *in, const char *out, int reduce, const char *channels)
{
    opj_image_t *image = decode(in, reduce, NULL, channels != NULL);
    if (channels)
        order(image, channels);
    /* The colour channels in cdef order, then the first alpha channel; every other channel is dropped. */
    int colour[5], colours = 0, alpha = -1;
    for (OPJ_UINT32 c = 0; c < image->numcomps; c++)
    {
        int type = image->comps[c].alpha;
        if (type == 0 && colours < 4)
            colour[colours++] = (int)c;
        else if ((type == 1 || type == 2) && alpha < 0)
            alpha = (int)c;
    }
    if (colours == 0)
        die(2, "no colour channel");
    const opj_image_comp_t *p = image->comps;
    int cmyk = image->color_space == OPJ_CLRSPC_CMYK && colours >= 4;
    int gray = colours < 3 || image->color_space == OPJ_CLRSPC_GRAY;
    const int32_t *lab =
        image->icc_profile_buf && image->icc_profile_len == 0 ? (const int32_t *)image->icc_profile_buf : NULL;
    if (lab && (lab[0] != 14 || gray))
        lab = NULL;
    if (image->icc_profile_len >= 20)
    {
        const unsigned char *space = image->icc_profile_buf + 16;
        cmyk = !memcmp(space, "CMYK", 4) && colours >= 4;
        gray = gray || !memcmp(space, "GRAY", 4);
    }
    /* A file that names no colour space and stores the second and third component more coarsely is YCbCr. */
    int unnamed = image->color_space <= OPJ_CLRSPC_UNSPECIFIED && image->icc_profile_len == 0 && !lab;
    int ycc = !gray
        && (image->color_space == OPJ_CLRSPC_SYCC
            || (unnamed && colours == 3 && (p[colour[1]].dx > p[colour[0]].dx || p[colour[1]].dy > p[colour[0]].dy)));
    int eycc = !gray && image->color_space == OPJ_CLRSPC_EYCC;
    int n = gray ? 1 : cmyk ? 4 : 3;
    if (cmyk || lab)
        alpha = -1;
    int luma = (int)p[colour[0]].prec;
    if ((ycc || eycc) && (luma > 16 || (int)p[colour[1]].prec != luma || (int)p[colour[2]].prec != luma))
        die(2, "YCbCr components of different or more than 16 bits");
    if (alpha >= 0)
        colour[n] = alpha;
    unsigned prec = 0;
    for (int c = 0; c < n + (alpha >= 0); c++)
        if (p[colour[c]].prec > prec)
            prec = p[colour[c]].prec;
    int deep = prec > 8 || lab;
    uint32_t top = deep ? 65535 : 255;
    Grid g = grid_of(image, colour, n + (alpha >= 0), reduce);
    uint32_t w = g.w, h = g.h;
    int premultiplied = alpha >= 0 && p[alpha].alpha == 2;

    FILE *f = fopen(out, "wb");
    if (!f)
        die(1, "cannot create the output");
    fprintf(f, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH %d\nMAXVAL %d\nTUPLTYPE %s\nENDHDR\n", w, h, lab ? 3 : 4,
            cmyk && !deep ? 255 : 65535, cmyk ? "CMYK" : lab ? "LAB" : "RGB_ALPHA");
    for (uint32_t y = 0; y < h; y++)
        for (uint32_t x = 0; x < w; x++)
        {
            int64_t v[4] = {0};
            uint32_t o[4];
            for (int c = 0; c < n; c++)
                v[c] = at(image, &p[colour[c]], &g, x, y);
            if (ycc)
                sycc(v, luma);
            else if (eycc)
                esycc(v, luma);
            if (lab)
            {
                static const double whole[3] = {100, 170, 200};
                double t[3];
                for (int c = 0; c < 3; c++)
                {
                    unsigned bits = p[colour[c]].prec;
                    double range = lab[1] == 0x44454600 ? whole[c] : lab[2 + 2 * c];
                    double offset = lab[1] != 0x44454600 ? lab[3 + 2 * c]
                        : c == 0                         ? 0
                        : c == 1                         ? pow(2, bits - 1.0)
                                                         : pow(2, bits - 2.0) + pow(2, bits - 3.0);
                    t[c] = range * ((double)v[c] - offset) / (pow(2, bits) - 1);
                }
                double e[3] = {t[0] * 655.35, (t[1] + 128) * 257, (t[2] + 128) * 257};
                for (int c = 0; c < 3; c++)
                    put16(f, (uint32_t)floor(fmin(fmax(e[c], 0), 65535) + 0.5));
                continue;
            }
            for (int c = 0; c < n; c++)
                o[c] = scale(v[c], p[colour[c]].prec, top);
            if (cmyk)
            {
                for (int c = 0; c < 4; c++)
                    if (deep)
                        put16(f, o[c]);
                    else
                        fputc((int)o[c], f);
                continue;
            }
            uint32_t a = alpha < 0 ? top : scale(at(image, &p[alpha], &g, x, y), p[alpha].prec, top);
            uint32_t wide = deep ? 1 : 257;
            for (int c = 0; c < 3; c++)
            {
                uint32_t s = o[gray ? 0 : c] * wide;
                put16(f, premultiplied ? unpremultiply16(s, a * wide) : s);
            }
            put16(f, a * wide);
        }
    const char *model = cmyk ? "Cmyk" : lab ? "Lab" : gray ? alpha < 0 ? "Gray" : "GrayAlpha" : alpha < 0 ? "Rgb" : "Rgba";
    printf("%s%d%s %d %d\n", model, deep ? 16 : 8, premultiplied ? "Premultiplied" : "", warnings, errors);
    return fclose(f) ? 1 : 0;
}

int main(int count, char **args)
{
    if (count == 2 && !strcmp(args[1], "--version"))
    {
        printf("OpenJPEG %s\n", opj_version());
        return 0;
    }
    if (count < 4)
        die(1, "usage: jpeg2000_reference components|deliver <in> <out> [--reduce N] [--area a,b,c,d] [--stored]");
    int reduce = 0, stored = 0;
    const char *area = NULL, *channels = NULL;
    for (int i = 4; i < count; i++)
        if (!strcmp(args[i], "--stored"))
            stored = 1;
        else if (!strcmp(args[i], "--reduce") && i + 1 < count)
            reduce = atoi(args[++i]);
        else if (!strcmp(args[i], "--area") && i + 1 < count)
            area = args[++i];
        else if (!strcmp(args[i], "--channels") && i + 1 < count)
            channels = args[++i];
        else
            die(1, "unknown option");
    return !strcmp(args[1], "deliver") ? deliver(args[2], args[3], reduce, channels)
                                       : components(args[2], args[3], reduce, area, stored);
}
