/*
 * The TIFF conformance reference: libtiff 4.7.1 with the pinned zlib and libjpeg-turbo.
 *
 *   tiff_reference --version
 *   tiff_reference --write <spec> <out.tif>
 *   tiff_reference --rgba <in.tif> <out.pam>
 *   tiff_reference <in.tif> <out-prefix>
 *
 * The decode form reads every directory of the main chain through TIFFReadEncodedStrip or TIFFReadEncodedTile, one
 * call per segment into a zeroed buffer (chunky YCbCr JPEG with JPEGCOLORMODE_RGB), and maps the stored samples to
 * the samples the portable codec delivers (decision D3 of the TIFF codec plan). Page i goes to <out-prefix>-<i>.pam
 * (rgba16, or CMYK or LAB in the codec's native form) or <out-prefix>-<i>.f32 (raw little-endian floats). It prints
 * one line per page, "page <i> <width> <height> <pixel format> <file> <channels>", "diag <i> <error|warning>
 * <message>" for each libtiff message of that page (those of the read that ends the chain carry the next page's
 * number), and "end <chain|loop|damaged> <message>" for how the chain ended. Exit 2: the first page is refused
 * (libtiff's error, or a D3/D15 refusal), its message on stderr. Exit 3: a later page is refused. A failed fax
 * segment keeps what libtiff wrote before the damage; any other failed segment refuses the page.
 *
 * --write writes a file from a spec of "key value" lines (see tiff_generate.py); --rgba writes page 0 through
 * TIFFReadRGBAImageOriented as an 8-bit RGB_ALPHA PAM.
 */

#include <math.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <tiffio.h>
#include <jpeglib.h>
#include <zlib.h>

static char last_error[2048];
static struct
{
    int error;
    char text[512];
} *diags;
static int diag_count, diag_room;

static void fail(int code, const char *fmt, ...);

static void on_message(int error, const char *module, const char *fmt, va_list ap)
{
    char text[1536];
    vsnprintf(text, sizeof text, fmt, ap);
    for (char *c = text; *c; c++)
        if (*c == '\n' || *c == '\t' || *c == '\r')
            *c = ' ';
    if (error)
        snprintf(last_error, sizeof last_error, "%s: %s", module ? module : "libtiff", text);
    if (diag_count == diag_room)
    {
        diag_room = diag_room ? diag_room * 2 : 64;
        diags = realloc(diags, (size_t)diag_room * sizeof *diags);
        if (!diags)
            fail(1, "out of memory (%d messages)", diag_room);
    }
    snprintf(diags[diag_count].text, sizeof diags->text, "%s: %s", module ? module : "libtiff", text);
    diags[diag_count++].error = error;
}

static void on_error(const char *module, const char *fmt, va_list ap) { on_message(1, module, fmt, ap); }

static void on_warning(const char *module, const char *fmt, va_list ap) { on_message(0, module, fmt, ap); }

static void fail(int code, const char *fmt, ...)
{
    va_list ap;
    va_start(ap, fmt);
    vfprintf(stderr, fmt, ap);
    va_end(ap);
    fputc('\n', stderr);
    exit(code);
}

static void *zalloc(size_t n)
{
    void *p = calloc(n ? n : 1, 1);
    if (!p)
        fail(1, "out of memory (%zu bytes)", n);
    return p;
}

/* ---------------------------------------------------------------- samples */

/* A sample of a stored row: 16, 24 and 32-bit samples are in the host's order (libtiff swaps them, and the
   floating-point predictor returns them so); every other depth is packed most significant bit first. */
static uint32_t sample_at(const uint8_t *row, uint64_t index, int bps)
{
    if (bps == 8)
        return row[index];
    if (bps == 16)
        return (uint32_t)row[2 * index] | (uint32_t)row[2 * index + 1] << 8;
    if (bps == 24)
        return (uint32_t)row[3 * index] | (uint32_t)row[3 * index + 1] << 8 | (uint32_t)row[3 * index + 2] << 16;
    if (bps == 32)
        return (uint32_t)row[4 * index] | (uint32_t)row[4 * index + 1] << 8 | (uint32_t)row[4 * index + 2] << 16 |
               (uint32_t)row[4 * index + 3] << 24;
    uint64_t bit = index * (uint64_t)bps;
    uint32_t v = 0;
    for (int b = 0; b < bps; b++)
    {
        uint64_t k = bit + (uint64_t)b;
        v = (v << 1) | ((row[k >> 3] >> (7 - (k & 7))) & 1u);
    }
    return v;
}

static uint32_t half_to_fp32(uint32_t h)
{
    uint32_t sign = (h >> 15) & 1u, exp = (h >> 10) & 0x1Fu, man = h & 0x3FFu;
    if (exp == 0)
    {
        if (man == 0)
            return sign << 31;
        int e = 1;
        while (!(man & 0x400u))
        {
            man <<= 1;
            e--;
        }
        man &= 0x3FFu;
        return sign << 31 | (uint32_t)(e - 15 + 127) << 23 | man << 13;
    }
    if (exp == 31)
        return sign << 31 | 0x7F800000u | man << 13;
    return sign << 31 | (exp - 15 + 127) << 23 | man << 13;
}

/* The 24-bit float of TIFF Technical Note 3 and DNG: a sign, a 7-bit exponent of bias 63 and a 16-bit mantissa. */
static uint32_t fp24_to_fp32(uint32_t v)
{
    uint32_t sign = (v >> 23) & 1u, exp = (v >> 16) & 0x7Fu, man = v & 0xFFFFu;
    if (exp == 0)
    {
        if (man == 0)
            return sign << 31;
        int e = 1;
        while (!(man & 0x10000u))
        {
            man <<= 1;
            e--;
        }
        man &= 0xFFFFu;
        return sign << 31 | (uint32_t)(e - 63 + 127) << 23 | man << 7;
    }
    if (exp == 127)
        return sign << 31 | 0x7F800000u | man << 7;
    return sign << 31 | (exp - 63 + 127) << 23 | man << 7;
}

static float bits_float(uint32_t bits)
{
    float f;
    memcpy(&f, &bits, 4);
    return f;
}

static uint32_t float_bits(float f)
{
    uint32_t bits;
    memcpy(&bits, &f, 4);
    return bits;
}

/* Rounds a float to the nearest half, ties to even. */
static uint32_t fp32_to_half(float f)
{
    uint32_t x = float_bits(f);
    uint32_t sign = (x >> 16) & 0x8000u;
    int32_t biased = (int32_t)((x >> 23) & 0xFFu);
    uint32_t man = x & 0x7FFFFFu;
    if (biased == 0xFF)
        return sign | 0x7C00u | (man ? 0x200u : 0u);
    int32_t exp = biased - 127 + 15;
    if (exp >= 31)
        return sign | 0x7C00u;
    if (exp <= 0)
    {
        if (exp < -10)
            return sign;
        man |= 0x800000u;
        int shift = 14 - exp;
        uint32_t half = man >> shift;
        uint32_t rem = man & ((1u << shift) - 1u), mid = 1u << (shift - 1);
        if (rem > mid || (rem == mid && (half & 1u)))
            half++;
        return sign | half;
    }
    uint32_t half = sign | (uint32_t)exp << 10 | man >> 13;
    uint32_t rem = man & 0x1FFFu;
    if (rem > 0x1000u || (rem == 0x1000u && (half & 1u)))
        half++;
    return half;
}

/* --------------------------------------------------------------- the page */

enum model
{
    GRAY,
    RGB,
    PALETTE,
    CMYK,
    YCBCR,
    LAB
};

typedef struct
{
    uint32_t width, height;
    uint16_t bps, spp, sf, photometric, planar, compression, inkset, predictor;
    uint16_t nextra;
    uint16_t *extra;
    int tiled;
    uint32_t tw, th, rps;
    uint16_t hsub, vsub;
    enum model model;
    int colours;     /* colour samples of a pixel, before extra samples */
    int alpha;       /* the pixel's sample index of the alpha that counts, or -1 */
    int premultiplied;
    int jpeg_rgb;    /* chunky YCbCr JPEG, read as RGB */
    int units;       /* chunky subsampled YCbCr, read as data units */
    int out_bits;    /* 8, 16, or 32 for float */
    int out_half;    /* the float output is Float16 */
} Page;

static const char *compression_name(uint16_t c)
{
    switch (c)
    {
        case 6: return "old-style JPEG";
        case 32771: return "CCITT RLE with word alignment";
        case 32809: return "ThunderScan";
        case 32766: return "NeXT";
        case 32908:
        case 32909: return "PixarLog";
        case 34676:
        case 34677: return "SGILog";
        case 9:
        case 10:
        case 34661: return "JBIG";
        case 33003:
        case 33005:
        case 34712:
        case 34713: return "JPEG 2000";
        case 34925: return "LZMA";
        case 50000: return "Zstandard";
        case 50001: return "WebP";
        case 34887: return "LERC";
        case 50002:
        case 52546: return "JPEG XL";
        default: return "unknown";
    }
}

static const char *photometric_name(uint16_t p)
{
    switch (p)
    {
        case 4: return "transparency mask";
        case 10: return "ITULab";
        case 32803: return "CFA";
        case 32844: return "LogL";
        case 32845: return "LogLuv";
        case 34892: return "LinearRaw";
        default: return "unknown";
    }
}

static int fax(uint16_t compression) { return compression == 2 || compression == 3 || compression == 4; }

/* Reads a page's tags and applies the refusals of D3 and D15; returns NULL with the message in why. */
static int read_page(TIFF *tif, Page *p, char *why, size_t whylen)
{
    memset(p, 0, sizeof *p);
    TIFFGetField(tif, TIFFTAG_IMAGEWIDTH, &p->width);
    TIFFGetField(tif, TIFFTAG_IMAGELENGTH, &p->height);
    TIFFGetFieldDefaulted(tif, TIFFTAG_BITSPERSAMPLE, &p->bps);
    TIFFGetFieldDefaulted(tif, TIFFTAG_SAMPLESPERPIXEL, &p->spp);
    TIFFGetFieldDefaulted(tif, TIFFTAG_SAMPLEFORMAT, &p->sf);
    TIFFGetFieldDefaulted(tif, TIFFTAG_PLANARCONFIG, &p->planar);
    TIFFGetFieldDefaulted(tif, TIFFTAG_COMPRESSION, &p->compression);
    if (!TIFFGetField(tif, TIFFTAG_PHOTOMETRIC, &p->photometric))
        return snprintf(why, whylen, "PhotometricInterpretation is missing"), 0;
    uint16_t *extra = NULL;
    TIFFGetFieldDefaulted(tif, TIFFTAG_EXTRASAMPLES, &p->nextra, &extra);
    p->extra = extra;
    p->tiled = TIFFIsTiled(tif);
    if (p->tiled)
    {
        TIFFGetField(tif, TIFFTAG_TILEWIDTH, &p->tw);
        TIFFGetField(tif, TIFFTAG_TILELENGTH, &p->th);
    }
    else
        TIFFGetFieldDefaulted(tif, TIFFTAG_ROWSPERSTRIP, &p->rps);
    if (p->planar == PLANARCONFIG_SEPARATE && p->spp == 1)
        p->planar = PLANARCONFIG_CONTIG;

    uint16_t c = p->compression;
    if (!(c == 1 || c == 2 || c == 3 || c == 4 || c == 5 || c == 7 || c == 8 || c == 32773 || c == 32946))
        return snprintf(why, whylen, "Compression %u (%s) is not supported", c, compression_name(c)), 0;
    /* SampleFormat 4, "undefined", is read as unsigned integers, as libtiff's RGBA reader reads it. */
    if (p->sf == 4)
        p->sf = 1;
    if (p->sf == 5 || p->sf == 6 || p->sf == 0 || p->sf > 6)
        return snprintf(why, whylen, "SampleFormat %u is not supported", p->sf), 0;
    if (p->bps == 64)
        return snprintf(why, whylen, "BitsPerSample 64 is not supported"), 0;
    if (p->bps == 0 || p->bps > 32)
        return snprintf(why, whylen, "BitsPerSample %u is not supported", p->bps), 0;
    if (p->sf == 3 && p->bps != 16 && p->bps != 24 && p->bps != 32)
        return snprintf(why, whylen, "BitsPerSample %u is not supported for floating-point samples", p->bps), 0;
    if (fax(c) && (p->bps != 1 || p->spp != 1))
        return snprintf(why, whylen, "Compression %u needs one 1-bit sample", c), 0;
    if (c == 7 && ((p->bps != 8 && p->bps != 12) || p->sf != 1))
        return snprintf(why, whylen, "BitsPerSample %u is not supported for JPEG", p->bps), 0;

    p->predictor = 1;
    if (c == 5 || c == 8 || c == 32946)
        TIFFGetFieldDefaulted(tif, TIFFTAG_PREDICTOR, &p->predictor);
    if (p->predictor == 2 && !(p->bps == 8 || p->bps == 16 || p->bps == 32))
        return snprintf(why, whylen, "Predictor 2 is not supported with %u-bit samples", p->bps), 0;
    if (p->predictor == 3 && p->sf != 3)
        return snprintf(why, whylen, "Predictor 3 needs floating-point samples"), 0;
    if (p->predictor != 1 && p->predictor != 2 && p->predictor != 3)
        return snprintf(why, whylen, "Predictor %u is not supported", p->predictor), 0;

    switch (p->photometric)
    {
        case PHOTOMETRIC_MINISWHITE:
        case PHOTOMETRIC_MINISBLACK:
            p->model = GRAY;
            p->colours = 1;
            break;
        case PHOTOMETRIC_RGB:
            p->model = RGB;
            p->colours = 3;
            break;
        case PHOTOMETRIC_PALETTE:
            p->model = PALETTE;
            p->colours = 1;
            if (p->sf != 1 || p->bps > 16)
                return snprintf(why, whylen, "a palette needs unsigned indices of 1 to 16 bits"), 0;
            break;
        case PHOTOMETRIC_SEPARATED:
            TIFFGetFieldDefaulted(tif, TIFFTAG_INKSET, &p->inkset);
            if (p->inkset != INKSET_CMYK)
                return snprintf(why, whylen, "InkSet %u is not supported", p->inkset), 0;
            p->model = CMYK;
            p->colours = 4;
            if (p->sf == 3 || p->bps > 16)
                return snprintf(why, whylen, "CMYK is supported with integer samples of 1 to 16 bits"), 0;
            break;
        case PHOTOMETRIC_YCBCR:
            p->model = YCBCR;
            p->colours = 3;
            if (p->bps != 8 && !(c == 7 && p->bps == 12 && p->planar == PLANARCONFIG_CONTIG))
                return snprintf(why, whylen, "YCbCr is supported with 8-bit samples"), 0;
            if (p->sf != 1)
                return snprintf(why, whylen, "YCbCr is supported with unsigned samples"), 0;
            TIFFGetFieldDefaulted(tif, TIFFTAG_YCBCRSUBSAMPLING, &p->hsub, &p->vsub);
            if ((p->hsub != 1 && p->hsub != 2 && p->hsub != 4) || (p->vsub != 1 && p->vsub != 2 && p->vsub != 4))
                return snprintf(why, whylen, "YCbCrSubsampling %ux%u is not supported", p->hsub, p->vsub), 0;
            if (c == 7 && p->planar == PLANARCONFIG_CONTIG)
                p->jpeg_rgb = 1;
            else if (p->planar == PLANARCONFIG_SEPARATE && (p->hsub != 1 || p->vsub != 1))
                return snprintf(why, whylen, "subsampled planar YCbCr is not supported"), 0;
            else if (p->hsub != 1 || p->vsub != 1)
            {
                if (p->spp != 3)
                    return snprintf(why, whylen, "subsampled YCbCr needs three samples"), 0;
                p->units = 1;
            }
            break;
        case PHOTOMETRIC_CIELAB:
        case PHOTOMETRIC_ICCLAB:
            p->model = LAB;
            p->colours = 3;
            if (p->sf == 3 || (p->bps != 8 && p->bps != 16))
                return snprintf(why, whylen, "Lab is supported with integer samples of 8 or 16 bits"), 0;
            break;
        default:
            return snprintf(why, whylen, "PhotometricInterpretation %u (%s) is not supported", p->photometric,
                            photometric_name(p->photometric)),
                   0;
    }
    if (p->spp < p->colours)
        return snprintf(why, whylen, "SamplesPerPixel %u is too few for PhotometricInterpretation %u", p->spp,
                        p->photometric),
               0;

    p->alpha = -1;
    if (p->model == GRAY || p->model == RGB)
        for (int j = 0; j < p->spp - p->colours; j++)
        {
            uint16_t type = j < p->nextra ? p->extra[j] : 0;
            if (type == EXTRASAMPLE_ASSOCALPHA || type == EXTRASAMPLE_UNASSALPHA)
            {
                p->alpha = p->colours + j;
                p->premultiplied = type == EXTRASAMPLE_ASSOCALPHA;
                break;
            }
        }

    if (p->sf == 3)
    {
        p->out_bits = 32;
        p->out_half = p->bps == 16;
    }
    else if (p->compression == 7 && p->bps == 12)
        p->out_bits = 16;
    else if (p->bps > 16)
        p->out_bits = 32;
    else
        p->out_bits = p->model == PALETTE || p->model == YCBCR || p->bps <= 8 ? 8 : 16;
    if (p->model == YCBCR && !p->jpeg_rgb)
        p->out_bits = 8;
    return 1;
}

static const char *format_name(const Page *p)
{
    static char name[64];
    const char *pm = p->premultiplied ? "Premultiplied" : "";
    if (p->model == CMYK)
        return p->out_bits == 8 ? "Cmyk8" : "Cmyk16";
    if (p->model == LAB)
        return p->out_bits == 8 ? "Lab8" : "Lab16";
    if (p->model == PALETTE || p->model == YCBCR)
        return p->out_bits == 16 ? "Rgb16" : "Rgb8";
    int rgb = p->model == RGB;
    int alpha = p->alpha >= 0;
    if (p->out_bits == 32)
    {
        const char *width = p->out_half ? "Float16" : "Float32";
        snprintf(name, sizeof name, "%s%s%s", rgb ? (alpha ? "Rgba" : "Rgb") : (alpha ? "GrayAlpha" : "Gray"), width,
                 alpha ? pm : "");
        return name;
    }
    snprintf(name, sizeof name, "%s%d%s", rgb ? (alpha ? "Rgba" : "Rgb") : (alpha ? "GrayAlpha" : "Gray"), p->out_bits,
             alpha ? pm : "");
    return name;
}

/* ----------------------------------------------------- reading the segments */

typedef struct
{
    uint8_t *data[16]; /* one buffer for chunky data, one per plane for planar data */
    size_t rowbytes;   /* a row of one buffer; for data units, a row of units */
    int planes;
    int damaged;       /* a fax segment failed or libtiff reported its damage */
} Stored;

static size_t unit_bytes(const Page *p) { return (size_t)p->hsub * p->vsub + 2; }

static int read_segments(TIFF *tif, const Page *p, Stored *s, char *why, size_t whylen)
{
    memset(s, 0, sizeof *s);
    int planar = p->planar == PLANARCONFIG_SEPARATE;
    int samples = p->jpeg_rgb ? 3 : p->spp;
    s->planes = planar ? p->spp : 1;
    uint32_t unit_rows = p->units ? (p->height + p->vsub - 1) / p->vsub : p->height;
    if (p->units)
        s->rowbytes = (size_t)((p->width + p->hsub - 1) / p->hsub) * unit_bytes(p);
    else
        s->rowbytes = ((uint64_t)p->width * (planar ? 1 : samples) * p->bps + 7) / 8;
    for (int i = 0; i < s->planes; i++)
        s->data[i] = zalloc(s->rowbytes * unit_rows);

    if (p->jpeg_rgb && !TIFFSetField(tif, TIFFTAG_JPEGCOLORMODE, JPEGCOLORMODE_RGB))
        return snprintf(why, whylen, "JPEGCOLORMODE_RGB refused: %s", last_error), 0;

    int count = p->tiled ? (int)TIFFNumberOfTiles(tif) : (int)TIFFNumberOfStrips(tif);
    tmsize_t size = p->tiled ? TIFFTileSize(tif) : TIFFStripSize(tif);
    if (size <= 0)
        return snprintf(why, whylen, "segment size: %s", last_error), 0;
    uint8_t *segment = zalloc((size_t)size);
    uint32_t across = p->tiled ? (p->width + p->tw - 1) / p->tw : 1;
    /* RowsPerStrip 2^32-1 is one strip a plane: rounding up from it would wrap to none. */
    uint32_t down = p->tiled           ? (p->height + p->th - 1) / p->th
                    : p->rps >= p->height ? 1
                                          : (p->height + p->rps - 1) / p->rps;
    int per_plane = (int)(across * down);
    for (int n = 0; n < count; n++)
    {
        int plane = planar ? n / per_plane : 0;
        int k = planar ? n % per_plane : n;
        if (plane >= s->planes)
            break;
        memset(segment, 0, (size_t)size);
        int before = diag_count;
        tmsize_t got = p->tiled ? TIFFReadEncodedTile(tif, (uint32_t)n, segment, size)
                                : TIFFReadEncodedStrip(tif, (uint32_t)n, segment, size);
        if (got < 0)
        {
            if (!fax(p->compression))
            {
                free(segment);
                return snprintf(why, whylen, "%s %d: %s", p->tiled ? "tile" : "strip", n, last_error), 0;
            }
            s->damaged = 1;
        }
        if (fax(p->compression))
            for (int d = before; d < diag_count; d++)
                if (diags[d].error || strstr(diags[d].text, "Premature") || strstr(diags[d].text, "mismatch"))
                    s->damaged = 1;

        uint8_t *dst = s->data[plane];
        if (!p->tiled)
        {
            uint32_t y0 = (uint32_t)k * p->rps;
            uint32_t rows = p->height - y0 < p->rps ? p->height - y0 : p->rps;
            if (p->units)
            {
                if (p->rps % p->vsub && y0 + rows < p->height)
                    return snprintf(why, whylen, "RowsPerStrip is not a multiple of the vertical subsampling"), 0;
                uint32_t u0 = y0 / p->vsub, urows = (rows + p->vsub - 1) / p->vsub;
                memcpy(dst + (size_t)u0 * s->rowbytes, segment, (size_t)urows * s->rowbytes);
            }
            else
                memcpy(dst + (size_t)y0 * s->rowbytes, segment, (size_t)rows * s->rowbytes);
            continue;
        }
        uint32_t tx = (uint32_t)k % across, ty = (uint32_t)k / across;
        if (p->units)
        {
            uint32_t ucols = p->tw / p->hsub, urows = p->th / p->vsub;
            uint32_t ux0 = tx * ucols, uy0 = ty * urows;
            uint32_t image_ucols = (uint32_t)(s->rowbytes / unit_bytes(p));
            uint32_t image_urows = (p->height + p->vsub - 1) / p->vsub;
            for (uint32_t r = 0; r < urows && uy0 + r < image_urows; r++)
            {
                uint32_t n_units = ux0 + ucols <= image_ucols ? ucols : image_ucols - ux0;
                memcpy(dst + (size_t)(uy0 + r) * s->rowbytes + (size_t)ux0 * unit_bytes(p),
                       segment + (size_t)r * ucols * unit_bytes(p), (size_t)n_units * unit_bytes(p));
            }
            continue;
        }
        size_t tile_row = ((uint64_t)p->tw * (planar ? 1 : samples) * p->bps + 7) / 8;
        size_t offset = ((uint64_t)tx * p->tw * (planar ? 1 : samples) * p->bps) / 8;
        for (uint32_t r = 0; r < p->th && ty * p->th + r < p->height; r++)
        {
            size_t n_bytes = offset + tile_row <= s->rowbytes ? tile_row : s->rowbytes - offset;
            memcpy(dst + (size_t)(ty * p->th + r) * s->rowbytes + offset, segment + (size_t)r * tile_row, n_bytes);
        }
    }
    free(segment);
    return 1;
}

/* --------------------------------------------------------------- the mapping */

static uint32_t scale(uint64_t v, uint64_t in_max, uint64_t out_max) { return (uint32_t)((v * out_max + in_max / 2) / in_max); }

/* The stored sample n of pixel (x, y), after the sign flip of signed integers. */
static uint32_t stored_sample(const Page *p, const Stored *s, uint32_t x, uint32_t y, int n)
{
    int planar = p->planar == PLANARCONFIG_SEPARATE;
    int samples = p->jpeg_rgb ? 3 : p->spp;
    const uint8_t *row = s->data[planar ? n : 0] + (size_t)y * s->rowbytes;
    uint64_t index = planar ? x : (uint64_t)x * samples + (uint64_t)n;
    uint32_t v = sample_at(row, index, p->bps);
    if (p->sf == 2)
        v ^= 1u << (p->bps - 1);
    return v;
}

/* An integer sample delivered at out_bits (8 or 16), WhiteIsZero inverted on the stored value. */
static uint32_t integer_sample(const Page *p, uint32_t v, int invert)
{
    uint64_t in_max = p->bps == 32 ? 0xFFFFFFFFull : (1ull << p->bps) - 1;
    if (invert)
        v = (uint32_t)(in_max - v);
    if (p->compression == 7 && p->bps == 12)
        return v << 4 | v >> 8;
    return scale(v, in_max, p->out_bits == 8 ? 255 : 65535);
}

/* A float sample's bits as delivered: Float16 widened to Float32 (exactly), Float24 to Float32, an integer of more
   than 16 bits to v / max; WhiteIsZero gives 1 - v. */
static uint32_t float_sample(const Page *p, uint32_t v, int invert)
{
    if (p->sf != 3)
    {
        uint64_t in_max = p->bps == 32 ? 0xFFFFFFFFull : (1ull << p->bps) - 1;
        if (invert)
            v = (uint32_t)(in_max - v);
        return float_bits((float)((double)v / (double)in_max));
    }
    if (p->bps == 16)
    {
        if (invert)
            v = fp32_to_half(1.0f - bits_float(half_to_fp32(v)));
        return half_to_fp32(v);
    }
    uint32_t bits = p->bps == 24 ? fp24_to_fp32(v) : v;
    return invert ? float_bits(1.0f - bits_float(bits)) : bits;
}

static void put16(uint8_t *out, uint32_t v)
{
    out[0] = (uint8_t)(v >> 8);
    out[1] = (uint8_t)v;
}

static void write_pam(const char *path, uint32_t w, uint32_t h, int depth, int maxval, const char *tuple,
                      const uint8_t *body, size_t bytes)
{
    FILE *f = fopen(path, "wb");
    if (!f)
        fail(1, "cannot write %s", path);
    fprintf(f, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH %d\nMAXVAL %d\nTUPLTYPE %s\nENDHDR\n", w, h, depth, maxval, tuple);
    if (fwrite(body, 1, bytes, f) != bytes || fclose(f) != 0)
        fail(1, "cannot write %s", path);
}

/* PixelConverter's step from premultiplied to straight colour, at 16 bits. */
static uint32_t unpremultiply16(uint32_t c, uint32_t a)
{
    if (a == 0)
        return 0;
    uint64_t v = ((uint64_t)c * 65535u + a / 2) / a;
    return v > 65535 ? 65535u : (uint32_t)v;
}

static TIFFYCbCrToRGB *ycbcr_tables(TIFF *tif, char *why, size_t whylen)
{
    float *luma, *refbw;
    TIFFGetFieldDefaulted(tif, TIFFTAG_YCBCRCOEFFICIENTS, &luma);
    TIFFGetFieldDefaulted(tif, TIFFTAG_REFERENCEBLACKWHITE, &refbw);
    if (isnan(luma[0]) || isnan(luma[1]) || luma[1] == 0.0f || isnan(luma[2]))
        return snprintf(why, whylen, "YCbCrCoefficients are invalid"), NULL;
    for (int i = 0; i < 6; i++)
        if (!(refbw[i] > (float)(-0x7FFFFFFF + 128) && refbw[i] < (float)0x7FFFFFFF))
            return snprintf(why, whylen, "ReferenceBlackWhite is invalid"), NULL;
    size_t head = (sizeof(TIFFYCbCrToRGB) + sizeof(long) - 1) / sizeof(long) * sizeof(long);
    TIFFYCbCrToRGB *t =
        zalloc(head + 4 * 256 * sizeof(TIFFRGBValue) + 2 * 256 * sizeof(int) + 3 * 256 * sizeof(int32_t));
    if (TIFFYCbCrToRGBInit(t, luma, refbw) < 0)
        return snprintf(why, whylen, "TIFFYCbCrToRGBInit failed"), NULL;
    return t;
}

/* Writes the page's reference; returns the channel count, or 0 with the reason in why. */
static int write_reference(TIFF *tif, const Page *p, const Stored *s, const char *path, char *why, size_t whylen)
{
    uint32_t w = p->width, h = p->height;
    int invert = p->photometric == PHOTOMETRIC_MINISWHITE;
    if (p->model == GRAY || p->model == RGB)
    {
        int colours = p->colours, alpha = p->alpha >= 0;
        if (p->out_bits == 32)
        {
            int channels = colours + alpha;
            size_t n = (size_t)w * h * channels;
            uint8_t *body = zalloc(n * 4);
            for (uint32_t y = 0; y < h; y++)
                for (uint32_t x = 0; x < w; x++)
                    for (int c = 0; c < channels; c++)
                    {
                        int sample = c < colours ? c : p->alpha;
                        uint32_t bits = float_sample(p, stored_sample(p, s, x, y, sample), invert && c < colours);
                        size_t at = (((size_t)y * w + x) * channels + c) * 4;
                        body[at] = (uint8_t)bits;
                        body[at + 1] = (uint8_t)(bits >> 8);
                        body[at + 2] = (uint8_t)(bits >> 16);
                        body[at + 3] = (uint8_t)(bits >> 24);
                    }
            FILE *f = fopen(path, "wb");
            if (!f || fwrite(body, 1, n * 4, f) != n * 4 || fclose(f) != 0)
                fail(1, "cannot write %s", path);
            free(body);
            return channels;
        }
        uint8_t *body = zalloc((size_t)w * h * 8);
        for (uint32_t y = 0; y < h; y++)
            for (uint32_t x = 0; x < w; x++)
            {
                uint32_t v[4];
                for (int c = 0; c < colours; c++)
                    v[c] = integer_sample(p, stored_sample(p, s, x, y, c), invert);
                uint32_t a = alpha ? integer_sample(p, stored_sample(p, s, x, y, p->alpha), 0) : 0xFFFFu;
                if (p->out_bits == 8)
                {
                    for (int c = 0; c < colours; c++)
                        v[c] *= 257u;
                    if (alpha)
                        a *= 257u;
                }
                if (alpha && p->premultiplied)
                    for (int c = 0; c < colours; c++)
                        v[c] = unpremultiply16(v[c], a);
                uint8_t *out = body + ((size_t)y * w + x) * 8;
                put16(out, v[0]);
                put16(out + 2, colours == 3 ? v[1] : v[0]);
                put16(out + 4, colours == 3 ? v[2] : v[0]);
                put16(out + 6, a);
            }
        write_pam(path, w, h, 4, 65535, "RGB_ALPHA", body, (size_t)w * h * 8);
        free(body);
        return 4;
    }
    if (p->model == PALETTE)
    {
        uint16_t *r, *g, *b;
        if (!TIFFGetField(tif, TIFFTAG_COLORMAP, &r, &g, &b))
            return snprintf(why, whylen, "ColorMap is missing"), 0;
        uint32_t entries = 1u << p->bps;
        int wide = 0;
        for (uint32_t i = 0; i < entries; i++)
            if (r[i] >= 256 || g[i] >= 256 || b[i] >= 256)
                wide = 1;
        uint8_t *body = zalloc((size_t)w * h * 8);
        for (uint32_t y = 0; y < h; y++)
            for (uint32_t x = 0; x < w; x++)
            {
                uint32_t i = stored_sample(p, s, x, y, 0);
                uint32_t rgb[3] = {r[i], g[i], b[i]};
                uint8_t *out = body + ((size_t)y * w + x) * 8;
                for (int c = 0; c < 3; c++)
                    put16(out + 2 * c, (wide ? rgb[c] >> 8 : rgb[c] & 0xFF) * 257u);
                put16(out + 6, 0xFFFFu);
            }
        write_pam(path, w, h, 4, 65535, "RGB_ALPHA", body, (size_t)w * h * 8);
        free(body);
        return 4;
    }
    if (p->model == CMYK)
    {
        uint8_t *body = zalloc((size_t)w * h * 8);
        for (uint32_t y = 0; y < h; y++)
            for (uint32_t x = 0; x < w; x++)
                for (int c = 0; c < 4; c++)
                {
                    uint32_t v = integer_sample(p, stored_sample(p, s, x, y, c), 0);
                    put16(body + ((size_t)y * w + x) * 8 + 2 * c, p->out_bits == 8 ? v * 257u : v);
                }
        write_pam(path, w, h, 4, 65535, "CMYK", body, (size_t)w * h * 8);
        free(body);
        return 4;
    }
    if (p->model == LAB)
    {
        int wide = p->bps == 16, icc = p->photometric == PHOTOMETRIC_ICCLAB;
        size_t bytes = (size_t)w * h * 3 * (wide ? 2 : 1);
        uint8_t *body = zalloc(bytes);
        for (uint32_t y = 0; y < h; y++)
            for (uint32_t x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    int planar = p->planar == PLANARCONFIG_SEPARATE;
                    const uint8_t *row = s->data[planar ? c : 0] + (size_t)y * s->rowbytes;
                    uint32_t v = sample_at(row, planar ? x : (uint64_t)x * p->spp + (uint64_t)c, p->bps);
                    size_t at = ((size_t)y * w + x) * 3 + (size_t)c;
                    if (!wide)
                    {
                        body[at] = (uint8_t)(c > 0 && !icc ? v ^ 0x80u : v);
                        continue;
                    }
                    uint32_t out;
                    if (icc)
                        out = (v * 257u + 128u) / 256u;
                    else if (c == 0)
                        out = v;
                    else
                    {
                        int32_t signed_v = (int16_t)(uint16_t)v;
                        out = (uint32_t)(((int64_t)signed_v + 32768) * 257 + 128) / 256u;
                    }
                    put16(body + 2 * at, out > 65535 ? 65535u : out);
                }
        write_pam(path, w, h, 3, wide ? 65535 : 255, "LAB", body, bytes);
        free(body);
        return 3;
    }
    /* YCbCr: the JPEG decoder's RGB, or libtiff's integer tables with chroma replicated. */
    uint8_t *body = zalloc((size_t)w * h * 8);
    if (p->jpeg_rgb)
    {
        for (uint32_t y = 0; y < h; y++)
            for (uint32_t x = 0; x < w; x++)
            {
                uint8_t *out = body + ((size_t)y * w + x) * 8;
                for (int c = 0; c < 3; c++)
                {
                    uint32_t v = integer_sample(p, stored_sample(p, s, x, y, c), 0);
                    put16(out + 2 * c, p->out_bits == 8 ? v * 257u : v);
                }
                put16(out + 6, 0xFFFFu);
            }
        write_pam(path, w, h, 4, 65535, "RGB_ALPHA", body, (size_t)w * h * 8);
        free(body);
        return 4;
    }
    TIFFYCbCrToRGB *tables = ycbcr_tables(tif, why, whylen);
    if (!tables)
        return 0;
    for (uint32_t y = 0; y < h; y++)
        for (uint32_t x = 0; x < w; x++)
        {
            uint32_t yv, cb, cr;
            if (p->units)
            {
                const uint8_t *unit = s->data[0] + (size_t)(y / p->vsub) * s->rowbytes + (size_t)(x / p->hsub) * unit_bytes(p);
                yv = unit[(y % p->vsub) * p->hsub + x % p->hsub];
                cb = unit[p->hsub * p->vsub];
                cr = unit[p->hsub * p->vsub + 1];
            }
            else
            {
                yv = stored_sample(p, s, x, y, 0);
                cb = stored_sample(p, s, x, y, 1);
                cr = stored_sample(p, s, x, y, 2);
            }
            uint32_t r, g, b;
            TIFFYCbCrtoRGB(tables, yv, (int32_t)cb, (int32_t)cr, &r, &g, &b);
            uint8_t *out = body + ((size_t)y * w + x) * 8;
            put16(out, r * 257u);
            put16(out + 2, g * 257u);
            put16(out + 4, b * 257u);
            put16(out + 6, 0xFFFFu);
        }
    free(tables);
    write_pam(path, w, h, 4, 65535, "RGB_ALPHA", body, (size_t)w * h * 8);
    free(body);
    return 4;
}

static void print_diags(int page, int from)
{
    for (int d = from; d < diag_count; d++)
        printf("diag\t%d\t%s\t%s\n", page, diags[d].error ? "error" : "warning", diags[d].text);
}

static int decode(const char *input, const char *prefix)
{
    TIFF *tif = TIFFOpen(input, "r");
    if (!tif)
        fail(2, "%s", last_error[0] ? last_error : "TIFFOpen failed");
    int page = 0;
    for (;;)
    {
        Page p;
        Stored s;
        char why[1024] = "";
        int from = 0;
        if (!read_page(tif, &p, why, sizeof why) || !read_segments(tif, &p, &s, why, sizeof why))
            fail(page == 0 ? 2 : 3, "page %d: %s", page, why);
        const char *kind = p.out_bits == 32 && (p.model == GRAY || p.model == RGB) ? "f32" : "pam";
        char path[4096];
        snprintf(path, sizeof path, "%s-%d.%s", prefix, page, kind);
        int channels = write_reference(tif, &p, &s, path, why, sizeof why);
        if (!channels)
            fail(page == 0 ? 2 : 3, "page %d: %s", page, why);
        printf("page\t%d\t%u\t%u\t%s\t%s\t%d\t%s\n", page, p.width, p.height, format_name(&p), path, channels,
               s.damaged ? "damaged" : "whole");
        print_diags(page, from);
        for (int i = 0; i < s.planes; i++)
            free(s.data[i]);
        diag_count = 0;
        last_error[0] = 0;
        int more = TIFFReadDirectory(tif);
        print_diags(page + 1, 0);
        if (!more)
        {
            const char *how = last_error[0] ? "damaged" : "chain", *message = last_error;
            /* libtiff ends a looped chain with a warning and no error. */
            for (int d = 0; !last_error[0] && d < diag_count; d++)
                if (strstr(diags[d].text, "looping"))
                    how = "loop", message = diags[d].text;
            printf("end\t%s\t%s\n", how, message);
            break;
        }
        diag_count = 0;
        page++;
    }
    TIFFClose(tif);
    return 0;
}

static int rgba(const char *input, const char *output)
{
    TIFF *tif = TIFFOpen(input, "r");
    if (!tif)
        fail(2, "%s", last_error[0] ? last_error : "TIFFOpen failed");
    uint32_t w = 0, h = 0;
    TIFFGetField(tif, TIFFTAG_IMAGEWIDTH, &w);
    TIFFGetField(tif, TIFFTAG_IMAGELENGTH, &h);
    uint32_t *raster = zalloc((size_t)w * h * 4);
    if (!TIFFReadRGBAImageOriented(tif, w, h, raster, ORIENTATION_TOPLEFT, 1))
        fail(2, "%s", last_error[0] ? last_error : "TIFFReadRGBAImageOriented failed");
    uint8_t *body = zalloc((size_t)w * h * 4);
    for (size_t i = 0; i < (size_t)w * h; i++)
    {
        body[4 * i] = (uint8_t)TIFFGetR(raster[i]);
        body[4 * i + 1] = (uint8_t)TIFFGetG(raster[i]);
        body[4 * i + 2] = (uint8_t)TIFFGetB(raster[i]);
        body[4 * i + 3] = (uint8_t)TIFFGetA(raster[i]);
    }
    write_pam(output, w, h, 4, 255, "RGB_ALPHA", body, (size_t)w * h * 4);
    TIFFClose(tif);
    return 0;
}

/* ------------------------------------------------------------------ writing */

typedef struct
{
    uint32_t width, height, rows, tw, th;
    uint16_t bps, spp, sf, photometric, planar, compression, predictor, fill, inkset, orientation;
    uint16_t nextra, extra[16], hsub, vsub, units;
    int quality, colormode, tablesmode, t4, t6, faxmode, has_coeff, has_refbw;
    float coeff[3], refbw[6];
    char data[4096], colormap[4096];
} WritePage;

static uint8_t *read_file(const char *path, size_t *size)
{
    FILE *f = fopen(path, "rb");
    if (!f)
        fail(1, "cannot read %s", path);
    fseek(f, 0, SEEK_END);
    long n = ftell(f);
    fseek(f, 0, SEEK_SET);
    uint8_t *bytes = zalloc((size_t)n);
    if (fread(bytes, 1, (size_t)n, f) != (size_t)n)
        fail(1, "cannot read %s", path);
    fclose(f);
    *size = (size_t)n;
    return bytes;
}

static void write_page(TIFF *tif, const WritePage *w)
{
    TIFFSetField(tif, TIFFTAG_IMAGEWIDTH, w->width);
    TIFFSetField(tif, TIFFTAG_IMAGELENGTH, w->height);
    TIFFSetField(tif, TIFFTAG_BITSPERSAMPLE, w->bps);
    TIFFSetField(tif, TIFFTAG_SAMPLESPERPIXEL, w->spp);
    TIFFSetField(tif, TIFFTAG_SAMPLEFORMAT, w->sf);
    TIFFSetField(tif, TIFFTAG_PHOTOMETRIC, w->photometric);
    TIFFSetField(tif, TIFFTAG_PLANARCONFIG, w->planar);
    if (!TIFFSetField(tif, TIFFTAG_COMPRESSION, w->compression))
        fail(1, "compression %u: %s", w->compression, last_error);
    if (w->fill)
        TIFFSetField(tif, TIFFTAG_FILLORDER, w->fill);
    if (w->orientation)
        TIFFSetField(tif, TIFFTAG_ORIENTATION, w->orientation);
    if (w->nextra)
        TIFFSetField(tif, TIFFTAG_EXTRASAMPLES, w->nextra, w->extra);
    if (w->predictor && !TIFFSetField(tif, TIFFTAG_PREDICTOR, w->predictor))
        fail(1, "predictor %u: %s", w->predictor, last_error);
    if (w->inkset)
        TIFFSetField(tif, TIFFTAG_INKSET, w->inkset);
    if (w->hsub)
        TIFFSetField(tif, TIFFTAG_YCBCRSUBSAMPLING, w->hsub, w->vsub);
    if (w->has_coeff)
        TIFFSetField(tif, TIFFTAG_YCBCRCOEFFICIENTS, w->coeff);
    if (w->has_refbw)
        TIFFSetField(tif, TIFFTAG_REFERENCEBLACKWHITE, w->refbw);
    if (w->compression == 7)
    {
        if (w->quality)
            TIFFSetField(tif, TIFFTAG_JPEGQUALITY, w->quality);
        if (w->tablesmode >= 0)
            TIFFSetField(tif, TIFFTAG_JPEGTABLESMODE, w->tablesmode);
        if (w->colormode)
            TIFFSetField(tif, TIFFTAG_JPEGCOLORMODE, JPEGCOLORMODE_RGB);
    }
    if (w->compression == 3 && w->t4 >= 0)
        TIFFSetField(tif, TIFFTAG_GROUP3OPTIONS, (uint32_t)w->t4);
    if (w->compression == 4 && w->t6 >= 0)
        TIFFSetField(tif, TIFFTAG_GROUP4OPTIONS, (uint32_t)w->t6);
    if (fax(w->compression) && w->faxmode >= 0)
        TIFFSetField(tif, TIFFTAG_FAXMODE, w->faxmode);
    if (w->colormap[0])
    {
        size_t n;
        uint8_t *map = read_file(w->colormap, &n);
        size_t entries = (size_t)1 << w->bps;
        if (n != entries * 6)
            fail(1, "colormap %s holds %zu bytes, not %zu", w->colormap, n, entries * 6);
        uint16_t *rgb = (uint16_t *)map;
        TIFFSetField(tif, TIFFTAG_COLORMAP, rgb, rgb + entries, rgb + 2 * entries);
        free(map);
    }
    int planar = w->planar == PLANARCONFIG_SEPARATE;
    if (w->tw)
    {
        TIFFSetField(tif, TIFFTAG_TILEWIDTH, w->tw);
        TIFFSetField(tif, TIFFTAG_TILELENGTH, w->th);
    }
    else
        TIFFSetField(tif, TIFFTAG_ROWSPERSTRIP, w->rows);

    size_t size;
    uint8_t *data = read_file(w->data, &size);
    int samples = planar ? 1 : w->spp;
    /* Data units of subsampled YCbCr, else rows of samples; in RGB colour mode the rows are RGB. */
    size_t unit = (size_t)w->hsub * w->vsub + 2;
    size_t rowbytes = w->units ? (size_t)((w->width + w->hsub - 1) / w->hsub) * unit
                               : ((uint64_t)w->width * samples * w->bps + 7) / 8;
    uint32_t data_rows = w->units ? (w->height + w->vsub - 1) / w->vsub : w->height;
    int planes = planar ? w->spp : 1;
    if (size != rowbytes * data_rows * planes)
        fail(1, "data %s holds %zu bytes, not %zu", w->data, size, rowbytes * data_rows * planes);
    if (!w->tw)
    {
        uint32_t strip_rows = w->units ? w->rows / w->vsub : w->rows;
        uint32_t per_plane = (data_rows + strip_rows - 1) / strip_rows;
        for (int pl = 0; pl < planes; pl++)
            for (uint32_t k = 0; k < per_plane; k++)
            {
                uint32_t r0 = k * strip_rows, n = data_rows - r0 < strip_rows ? data_rows - r0 : strip_rows;
                uint8_t *copy = zalloc(rowbytes * n);
                memcpy(copy, data + (size_t)pl * rowbytes * data_rows + (size_t)r0 * rowbytes, rowbytes * n);
                if (TIFFWriteEncodedStrip(tif, (uint32_t)pl * per_plane + k, copy, (tmsize_t)(rowbytes * n)) < 0)
                    fail(1, "strip %u: %s", k, last_error);
                free(copy);
            }
    }
    else
    {
        uint32_t across = (w->width + w->tw - 1) / w->tw, down = (w->height + w->th - 1) / w->th;
        size_t tile_row = w->units ? (size_t)(w->tw / w->hsub) * unit : ((uint64_t)w->tw * samples * w->bps + 7) / 8;
        uint32_t tile_rows = w->units ? w->th / w->vsub : w->th;
        for (int pl = 0; pl < planes; pl++)
            for (uint32_t ty = 0; ty < down; ty++)
                for (uint32_t tx = 0; tx < across; tx++)
                {
                    uint8_t *tile = zalloc(tile_row * tile_rows);
                    size_t offset = w->units ? (size_t)tx * (w->tw / w->hsub) * unit
                                             : ((uint64_t)tx * w->tw * samples * w->bps) / 8;
                    for (uint32_t r = 0; r < tile_rows; r++)
                    {
                        uint32_t y = ty * tile_rows + r;
                        if (y >= data_rows || offset >= rowbytes)
                            continue;
                        size_t n = offset + tile_row <= rowbytes ? tile_row : rowbytes - offset;
                        memcpy(tile + (size_t)r * tile_row,
                               data + (size_t)pl * rowbytes * data_rows + (size_t)y * rowbytes + offset, n);
                    }
                    uint32_t index = (uint32_t)pl * across * down + ty * across + tx;
                    if (TIFFWriteEncodedTile(tif, index, tile, (tmsize_t)(tile_row * tile_rows)) < 0)
                        fail(1, "tile %u: %s", index, last_error);
                    free(tile);
                }
    }
    free(data);
}

static void parse_list(const char *text, float *out, int n)
{
    for (int i = 0; i < n; i++)
    {
        char *end;
        out[i] = strtof(text, &end);
        text = end;
    }
}

static int write_file(const char *spec, const char *output)
{
    FILE *f = fopen(spec, "r");
    if (!f)
        fail(1, "cannot read %s", spec);
    char mode[8] = "w", line[8192];
    int big_endian = 0, bigtiff = 0;
    WritePage pages[64];
    int count = -1;
    while (fgets(line, sizeof line, f))
    {
        line[strcspn(line, "\r\n")] = 0;
        char *value = strchr(line, ' ');
        if (value)
            *value++ = 0;
        else
            value = line + strlen(line);
        if (!strcmp(line, "order"))
            big_endian = !strcmp(value, "be");
        else if (!strcmp(line, "bigtiff"))
            bigtiff = atoi(value);
        else if (!strcmp(line, "page"))
        {
            if (++count >= 64)
                fail(1, "too many pages");
            WritePage *w = &pages[count];
            memset(w, 0, sizeof *w);
            w->spp = 1;
            w->sf = 1;
            w->planar = 1;
            w->compression = 1;
            w->tablesmode = -1;
            w->t4 = w->t6 = w->faxmode = -1;
        }
        else if (count < 0)
            fail(1, "%s before the first page", line);
        else
        {
            WritePage *w = &pages[count];
            unsigned a = 0, b = 0;
            if (!strcmp(line, "width")) w->width = (uint32_t)strtoul(value, NULL, 10);
            else if (!strcmp(line, "height")) w->height = (uint32_t)strtoul(value, NULL, 10);
            else if (!strcmp(line, "bits")) w->bps = (uint16_t)atoi(value);
            else if (!strcmp(line, "samples")) w->spp = (uint16_t)atoi(value);
            else if (!strcmp(line, "format")) w->sf = (uint16_t)atoi(value);
            else if (!strcmp(line, "photometric")) w->photometric = (uint16_t)atoi(value);
            else if (!strcmp(line, "planar")) w->planar = (uint16_t)atoi(value);
            else if (!strcmp(line, "compression")) w->compression = (uint16_t)atoi(value);
            else if (!strcmp(line, "predictor")) w->predictor = (uint16_t)atoi(value);
            else if (!strcmp(line, "fill")) w->fill = (uint16_t)atoi(value);
            else if (!strcmp(line, "inkset")) w->inkset = (uint16_t)atoi(value);
            else if (!strcmp(line, "orientation")) w->orientation = (uint16_t)atoi(value);
            else if (!strcmp(line, "rows")) w->rows = (uint32_t)strtoul(value, NULL, 10);
            else if (!strcmp(line, "tile") && sscanf(value, "%u %u", &a, &b) == 2) w->tw = a, w->th = b;
            else if (!strcmp(line, "subsampling") && sscanf(value, "%u %u", &a, &b) == 2) w->hsub = (uint16_t)a, w->vsub = (uint16_t)b;
            else if (!strcmp(line, "units")) w->units = (uint16_t)atoi(value);
            else if (!strcmp(line, "quality")) w->quality = atoi(value);
            else if (!strcmp(line, "colormode")) w->colormode = atoi(value);
            else if (!strcmp(line, "tablesmode")) w->tablesmode = atoi(value);
            else if (!strcmp(line, "t4options")) w->t4 = atoi(value);
            else if (!strcmp(line, "t6options")) w->t6 = atoi(value);
            else if (!strcmp(line, "faxmode")) w->faxmode = atoi(value);
            else if (!strcmp(line, "coefficients")) w->has_coeff = 1, parse_list(value, w->coeff, 3);
            else if (!strcmp(line, "refbw")) w->has_refbw = 1, parse_list(value, w->refbw, 6);
            else if (!strcmp(line, "data")) snprintf(w->data, sizeof w->data, "%s", value);
            else if (!strcmp(line, "colormap")) snprintf(w->colormap, sizeof w->colormap, "%s", value);
            else if (!strcmp(line, "extra"))
            {
                char *end = value;
                while (*end && w->nextra < 16)
                {
                    w->extra[w->nextra++] = (uint16_t)strtoul(end, &end, 10);
                    while (*end == ',')
                        end++;
                }
            }
            else
                fail(1, "unknown spec key %s", line);
        }
    }
    fclose(f);
    if (count < 0)
        fail(1, "%s has no page", spec);
    snprintf(mode, sizeof mode, "w%s%s", big_endian ? "b" : "l", bigtiff ? "8" : "");
    TIFF *tif = TIFFOpen(output, mode);
    if (!tif)
        fail(1, "cannot create %s: %s", output, last_error);
    for (int i = 0; i <= count; i++)
    {
        write_page(tif, &pages[i]);
        if (!TIFFWriteDirectory(tif))
            fail(1, "directory %d: %s", i, last_error);
    }
    TIFFClose(tif);
    return 0;
}

int main(int argc, char **argv)
{
    uint16_t probe = 1;
    if (*(uint8_t *)&probe != 1)
        fail(1, "tiff_reference reads samples in a little-endian host's order");
    TIFFSetErrorHandler(on_error);
    TIFFSetWarningHandler(on_warning);
    if (argc == 2 && !strcmp(argv[1], "--version"))
    {
        const char *version = TIFFGetVersion();
        char first[256];
        snprintf(first, sizeof first, "%s", version);
        first[strcspn(first, "\n")] = 0;
        printf("%s; libjpeg-turbo %s; zlib %s\n", first, REFERENCE_JPEG_VERSION, zlibVersion());
        return 0;
    }
    if (argc == 4 && !strcmp(argv[1], "--write"))
        return write_file(argv[2], argv[3]);
    if (argc == 4 && !strcmp(argv[1], "--rgba"))
        return rgba(argv[2], argv[3]);
    if (argc == 3)
        return decode(argv[1], argv[2]);
    fail(1, "usage: tiff_reference --version | --write <spec> <out.tif> | --rgba <in.tif> <out.pam> | <in.tif> <out-prefix>");
    return 1;
}
