/*
 * avif_reference: the libavif 1.4.2 reference of the AVIF encoder (libaom 3.14.1 encoding and decoding, dav1d 1.5.3
 * decoding), built by avif_build.py from the pins of avif_tools.json.
 *
 *   avif_reference decode FILE --decoder dav1d|aom --out OUT.y4m [--alpha OUT.alpha.y4m]
 *       decode every frame of FILE with the chosen AV1 decoder and write the colour planes as y4m; with --alpha,
 *       write the alpha planes as a second, 4:0:0 y4m (an error when FILE has no alpha)
 *   avif_reference info FILE
 *       print {"frames": n, "repetition_count": r, "timescale": t, "durations": [d, ...], "alpha": true|false}: the
 *       image count, repetition count (-1 when infinite) and per-frame durations in media timescale units libavif
 *       reads
 *   avif_reference avifenc SOURCE.(png|y4m) --speed S (--quality Q | --lossless) --depth D --yuv 400|420|422|444
 *                  --matrix bt601|bt709|bt2020ncl|identity --range full|limited [--quality-alpha QA] --out FILE.avif
 *                  [--psnr]
 *       encode SOURCE as libavif drives libaom (all-intra, one thread, cpu-used S, tune=psnr, palette and intra
 *       block copy off, CDEF on, delta q off; avif_build.py's libaom edit turns screen-content detection off) and
 *       print
 *       {"bytes": n} or, with --psnr, {"bytes": n, "psnr_y": .., "psnr_cb": .., "psnr_cr": ..}: the PSNR of each
 *       plane of FILE as dav1d decodes it against SOURCE converted to Y'CbCr with the same depth, layout, matrix
 *       and range (100 when equal, null for the chroma of 4:0:0). A PNG source (8 or 16 bits, gray expanded to RGB)
 *       is converted by libavif with averaging chroma downsampling; a y4m source's first frame is used as it is,
 *       and its depth, layout and range must be the ones asked for. Primaries 1 and transfer 13.
 *
 * The y4m files are libavif's own (apps/shared/y4m.c): "YUV4MPEG2 W<w> H<h> F25:1 Ip A0:0 <C...> <XYSCSS=...>
 * XCOLORRANGE=FULL|LIMITED", then for each frame "FRAME\n" and the Y, Cb and Cr planes row by row with no padding,
 * samples above 8 bits as 16-bit little-endian. The alpha file is the same with the 4:0:0 tags of the alpha depth
 * and XCOLORRANGE=FULL.
 */
#define _POSIX_C_SOURCE 200809L
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "avif/avif.h"

#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#define STBI_NO_STDIO_WRITE
#include "stb_image.h"

static int fail(const char * message, const char * detail)
{
    fprintf(stderr, "avif_reference: %s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    return 1;
}

static const char * arg_value(int argc, char ** argv, const char * name)
{
    for (int i = 0; i + 1 < argc; ++i) {
        if (strcmp(argv[i], name) == 0) {
            return argv[i + 1];
        }
    }
    return NULL;
}

static int has_flag(int argc, char ** argv, const char * name)
{
    for (int i = 0; i < argc; ++i) {
        if (strcmp(argv[i], name) == 0) {
            return 1;
        }
    }
    return 0;
}

static const char * colour_tags(uint32_t depth, avifPixelFormat format)
{
    static const char * tags[3][4] = {
        { "Cmono XYSCSS=400", "C420jpeg XYSCSS=420JPEG", "C422 XYSCSS=422", "C444 XYSCSS=444" },
        { "Cmono10 XYSCSS=400", "C420p10 XYSCSS=420P10", "C422p10 XYSCSS=422P10", "C444p10 XYSCSS=444P10" },
        { "Cmono12 XYSCSS=400", "C420p12 XYSCSS=420P12", "C422p12 XYSCSS=422P12", "C444p12 XYSCSS=444P12" },
    };
    int row = depth == 8 ? 0 : depth == 10 ? 1 : depth == 12 ? 2 : -1;
    int column = format == AVIF_PIXEL_FORMAT_YUV400   ? 0
                 : format == AVIF_PIXEL_FORMAT_YUV420 ? 1
                 : format == AVIF_PIXEL_FORMAT_YUV422 ? 2
                 : format == AVIF_PIXEL_FORMAT_YUV444 ? 3
                                                      : -1;
    return row < 0 || column < 0 ? NULL : tags[row][column];
}

static int write_plane(FILE * f, const avifImage * image, int channel)
{
    uint32_t height = avifImagePlaneHeight(image, channel);
    uint32_t width_bytes = avifImagePlaneWidth(image, channel) << (image->depth > 8);
    const uint8_t * row = avifImagePlane(image, channel);
    uint32_t stride = avifImagePlaneRowBytes(image, channel);
    for (uint32_t y = 0; y < height; ++y, row += stride) {
        if (fwrite(row, 1, width_bytes, f) != width_bytes) {
            return 0;
        }
    }
    return 1;
}

static int decode(int argc, char ** argv)
{
    const char * input = argc > 0 ? argv[0] : NULL;
    const char * decoder_name = arg_value(argc, argv, "--decoder");
    const char * out_path = arg_value(argc, argv, "--out");
    const char * alpha_path = arg_value(argc, argv, "--alpha");
    if (!input || !decoder_name || !out_path) {
        return fail("usage: decode FILE --decoder dav1d|aom --out OUT.y4m [--alpha OUT.alpha.y4m]", NULL);
    }
    avifCodecChoice choice;
    if (strcmp(decoder_name, "dav1d") == 0) {
        choice = AVIF_CODEC_CHOICE_DAV1D;
    } else if (strcmp(decoder_name, "aom") == 0) {
        choice = AVIF_CODEC_CHOICE_AOM;
    } else {
        return fail("unknown decoder", decoder_name);
    }

    avifDecoder * decoder = avifDecoderCreate();
    decoder->codecChoice = choice;
    decoder->maxThreads = 1;
    decoder->ignoreExif = AVIF_TRUE;
    decoder->ignoreXMP = AVIF_TRUE;
    int status = 1;
    FILE * out = NULL;
    FILE * alpha_out = NULL;
    avifResult result = avifDecoderSetIOFile(decoder, input);
    if (result == AVIF_RESULT_OK) {
        result = avifDecoderParse(decoder);
    }
    if (result != AVIF_RESULT_OK) {
        fail("cannot parse", avifResultToString(result));
        goto cleanup;
    }
    const avifImage * image = decoder->image;
    const char * tags = colour_tags(image->depth, image->yuvFormat);
    if (!tags) {
        fail("unsupported depth or layout", input);
        goto cleanup;
    }
    if (alpha_path && !decoder->alphaPresent) {
        fail("the file has no alpha", input);
        goto cleanup;
    }
    out = fopen(out_path, "wb");
    if (!out || fprintf(out, "YUV4MPEG2 W%u H%u F25:1 Ip A0:0 %s %s\n", image->width, image->height, tags,
                        image->yuvRange == AVIF_RANGE_LIMITED ? "XCOLORRANGE=LIMITED" : "XCOLORRANGE=FULL") < 0) {
        fail("cannot write", out_path);
        goto cleanup;
    }
    if (alpha_path) {
        alpha_out = fopen(alpha_path, "wb");
        if (!alpha_out || fprintf(alpha_out, "YUV4MPEG2 W%u H%u F25:1 Ip A0:0 %s XCOLORRANGE=FULL\n", image->width,
                                  image->height, colour_tags(image->depth, AVIF_PIXEL_FORMAT_YUV400)) < 0) {
            fail("cannot write", alpha_path);
            goto cleanup;
        }
    }
    while ((result = avifDecoderNextImage(decoder)) == AVIF_RESULT_OK) {
        if (fputs("FRAME\n", out) < 0 || !write_plane(out, image, AVIF_CHAN_Y) || !write_plane(out, image, AVIF_CHAN_U) ||
            !write_plane(out, image, AVIF_CHAN_V)) {
            fail("cannot write", out_path);
            goto cleanup;
        }
        if (alpha_out && (fputs("FRAME\n", alpha_out) < 0 || !write_plane(alpha_out, image, AVIF_CHAN_A))) {
            fail("cannot write", alpha_path);
            goto cleanup;
        }
    }
    if (result != AVIF_RESULT_NO_IMAGES_REMAINING) {
        fail("cannot decode", avifResultToString(result));
        goto cleanup;
    }
    status = 0;

cleanup:
    if (out && fclose(out) != 0 && status == 0) {
        status = fail("cannot write", out_path);
    }
    if (alpha_out && fclose(alpha_out) != 0 && status == 0) {
        status = fail("cannot write", alpha_path);
    }
    avifDecoderDestroy(decoder);
    return status;
}

static int parse_layout(const char * text, avifPixelFormat * format)
{
    if (!text) {
        return 0;
    }
    if (strcmp(text, "400") == 0) {
        *format = AVIF_PIXEL_FORMAT_YUV400;
    } else if (strcmp(text, "420") == 0) {
        *format = AVIF_PIXEL_FORMAT_YUV420;
    } else if (strcmp(text, "422") == 0) {
        *format = AVIF_PIXEL_FORMAT_YUV422;
    } else if (strcmp(text, "444") == 0) {
        *format = AVIF_PIXEL_FORMAT_YUV444;
    } else {
        return 0;
    }
    return 1;
}

static int parse_matrix(const char * text, avifMatrixCoefficients * matrix)
{
    if (!text) {
        return 0;
    }
    if (strcmp(text, "bt601") == 0) {
        *matrix = AVIF_MATRIX_COEFFICIENTS_BT601;
    } else if (strcmp(text, "bt709") == 0) {
        *matrix = AVIF_MATRIX_COEFFICIENTS_BT709;
    } else if (strcmp(text, "bt2020ncl") == 0) {
        *matrix = AVIF_MATRIX_COEFFICIENTS_BT2020_NCL;
    } else if (strcmp(text, "identity") == 0) {
        *matrix = AVIF_MATRIX_COEFFICIENTS_IDENTITY;
    } else {
        return 0;
    }
    return 1;
}

static int ends_with(const char * text, const char * suffix)
{
    size_t length = strlen(text), suffix_length = strlen(suffix);
    return length >= suffix_length && strcmp(text + length - suffix_length, suffix) == 0;
}

/* Reads the first frame of a y4m file into image, whose depth, layout and range it must match. */
static int read_y4m(const char * path, avifImage * image)
{
    FILE * f = fopen(path, "rb");
    if (!f) {
        return fail("cannot open", path);
    }
    char header[512];
    if (!fgets(header, sizeof(header), f) || strncmp(header, "YUV4MPEG2 ", 10) != 0) {
        fclose(f);
        return fail("not a y4m file", path);
    }
    uint32_t width = 0, height = 0, depth = 8;
    avifPixelFormat format = AVIF_PIXEL_FORMAT_YUV420;
    avifRange range = AVIF_RANGE_FULL;
    int range_given = 0;
    for (char * token = strtok(header + 10, " \n"); token; token = strtok(NULL, " \n")) {
        if (token[0] == 'W') {
            width = (uint32_t)strtoul(token + 1, NULL, 10);
        } else if (token[0] == 'H') {
            height = (uint32_t)strtoul(token + 1, NULL, 10);
        } else if (token[0] == 'C') {
            const char * c = token + 1;
            format = strncmp(c, "mono", 4) == 0  ? AVIF_PIXEL_FORMAT_YUV400
                     : strncmp(c, "420", 3) == 0 ? AVIF_PIXEL_FORMAT_YUV420
                     : strncmp(c, "422", 3) == 0 ? AVIF_PIXEL_FORMAT_YUV422
                     : strncmp(c, "444", 3) == 0 ? AVIF_PIXEL_FORMAT_YUV444
                                                 : AVIF_PIXEL_FORMAT_NONE;
            depth = strstr(c, "10") ? 10 : strstr(c, "12") ? 12 : 8;
            if (format == AVIF_PIXEL_FORMAT_NONE || strstr(c, "alpha")) {
                fclose(f);
                return fail("unsupported y4m colour space", token);
            }
        } else if (strcmp(token, "XCOLORRANGE=LIMITED") == 0) {
            range = AVIF_RANGE_LIMITED;
            range_given = 1;
        } else if (strcmp(token, "XCOLORRANGE=FULL") == 0) {
            range_given = 1;
        }
    }
    if (width != image->width || height != image->height || depth != image->depth || format != image->yuvFormat ||
        (range_given && range != image->yuvRange)) {
        fclose(f);
        return fail("the y4m source's size, depth, layout or range differs from the request", path);
    }
    char frame[256];
    if (!fgets(frame, sizeof(frame), f) || strncmp(frame, "FRAME", 5) != 0 ||
        avifImageAllocatePlanes(image, AVIF_PLANES_YUV) != AVIF_RESULT_OK) {
        fclose(f);
        return fail("the y4m source has no frame", path);
    }
    for (int channel = AVIF_CHAN_Y; channel <= AVIF_CHAN_V; ++channel) {
        uint32_t plane_height = avifImagePlaneHeight(image, channel);
        uint32_t width_bytes = avifImagePlaneWidth(image, channel) << (depth > 8);
        uint8_t * row = avifImagePlane(image, channel);
        for (uint32_t y = 0; y < plane_height; ++y, row += avifImagePlaneRowBytes(image, channel)) {
            if (fread(row, 1, width_bytes, f) != width_bytes) {
                fclose(f);
                return fail("the y4m frame is short", path);
            }
        }
    }
    fclose(f);
    return 0;
}

static int read_png(const char * path, avifImage * image)
{
    int width, height, channels;
    if (!stbi_info(path, &width, &height, &channels)) {
        return fail("cannot read", path);
    }
    if ((uint32_t)width != image->width || (uint32_t)height != image->height) {
        return fail("the PNG's size changed while reading", path);
    }
    int alpha = channels == 2 || channels == 4;
    int wide = stbi_is_16_bit(path);
    int wanted = alpha ? 4 : 3;
    void * pixels = wide ? (void *)stbi_load_16(path, &width, &height, &channels, wanted)
                         : (void *)stbi_load(path, &width, &height, &channels, wanted);
    if (!pixels) {
        return fail("cannot decode", stbi_failure_reason());
    }
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.format = alpha ? AVIF_RGB_FORMAT_RGBA : AVIF_RGB_FORMAT_RGB;
    rgb.depth = wide ? 16 : 8;
    rgb.chromaDownsampling = AVIF_CHROMA_DOWNSAMPLING_AVERAGE;
    rgb.pixels = pixels;
    rgb.rowBytes = (uint32_t)width * (uint32_t)wanted * (wide ? 2u : 1u);
    avifResult result = avifImageRGBToYUV(image, &rgb);
    stbi_image_free(pixels);
    return result == AVIF_RESULT_OK ? 0 : fail("cannot convert to Y'CbCr", avifResultToString(result));
}

static double plane_psnr(const avifImage * a, const avifImage * b, int channel)
{
    uint32_t width = avifImagePlaneWidth(a, channel), height = avifImagePlaneHeight(a, channel);
    double sum = 0;
    for (uint32_t y = 0; y < height; ++y) {
        const uint8_t * row_a = avifImagePlane(a, channel) + (size_t)y * avifImagePlaneRowBytes(a, channel);
        const uint8_t * row_b = avifImagePlane(b, channel) + (size_t)y * avifImagePlaneRowBytes(b, channel);
        for (uint32_t x = 0; x < width; ++x) {
            double d = a->depth > 8 ? (double)((const uint16_t *)row_a)[x] - ((const uint16_t *)row_b)[x]
                                    : (double)row_a[x] - row_b[x];
            sum += d * d;
        }
    }
    if (sum == 0) {
        return 100.0;
    }
    double peak = (double)((1u << a->depth) - 1u);
    double psnr = 10.0 * log10(peak * peak * width * height / sum);
    return psnr > 100.0 ? 100.0 : psnr;
}

static int avifenc(int argc, char ** argv)
{
    const char * source = argc > 0 ? argv[0] : NULL;
    const char * speed = arg_value(argc, argv, "--speed");
    const char * quality = arg_value(argc, argv, "--quality");
    const char * quality_alpha = arg_value(argc, argv, "--quality-alpha");
    const char * depth = arg_value(argc, argv, "--depth");
    const char * range = arg_value(argc, argv, "--range");
    const char * out_path = arg_value(argc, argv, "--out");
    int lossless = has_flag(argc, argv, "--lossless");
    avifPixelFormat format;
    avifMatrixCoefficients matrix;
    if (!source || !speed || !(quality || lossless) || !depth || !range || !out_path ||
        !parse_layout(arg_value(argc, argv, "--yuv"), &format) || !parse_matrix(arg_value(argc, argv, "--matrix"), &matrix) ||
        (strcmp(range, "full") != 0 && strcmp(range, "limited") != 0)) {
        return fail("usage: avifenc SOURCE --speed S (--quality Q | --lossless) --depth D --yuv 400|420|422|444 "
                    "--matrix bt601|bt709|bt2020ncl|identity --range full|limited [--quality-alpha QA] --out FILE [--psnr]",
                    NULL);
    }

    uint32_t width, height;
    if (ends_with(source, ".y4m")) {
        FILE * f = fopen(source, "rb");
        char header[512];
        if (!f || !fgets(header, sizeof(header), f)) {
            if (f) {
                fclose(f);
            }
            return fail("cannot read", source);
        }
        fclose(f);
        const char * w = strstr(header, " W");
        const char * h = strstr(header, " H");
        if (!w || !h) {
            return fail("the y4m header has no size", source);
        }
        width = (uint32_t)strtoul(w + 2, NULL, 10);
        height = (uint32_t)strtoul(h + 2, NULL, 10);
    } else {
        int w, h, channels;
        if (!stbi_info(source, &w, &h, &channels)) {
            return fail("cannot read", source);
        }
        width = (uint32_t)w;
        height = (uint32_t)h;
    }

    avifImage * image = avifImageCreate(width, height, (uint32_t)atoi(depth), format);
    avifImage * decoded = avifImageCreateEmpty();
    avifEncoder * encoder = avifEncoderCreate();
    avifDecoder * decoder = avifDecoderCreate();
    avifRWData output = AVIF_DATA_EMPTY;
    int status = 1;
    if (!image || !decoded || !encoder || !decoder) {
        fail("out of memory", NULL);
        goto cleanup;
    }
    image->colorPrimaries = AVIF_COLOR_PRIMARIES_BT709;
    image->transferCharacteristics = AVIF_TRANSFER_CHARACTERISTICS_SRGB;
    image->matrixCoefficients = matrix;
    image->yuvRange = strcmp(range, "limited") == 0 ? AVIF_RANGE_LIMITED : AVIF_RANGE_FULL;
    if ((ends_with(source, ".y4m") ? read_y4m(source, image) : read_png(source, image)) != 0) {
        goto cleanup;
    }

    encoder->codecChoice = AVIF_CODEC_CHOICE_AOM;
    encoder->maxThreads = 1;
    encoder->speed = atoi(speed);
    encoder->quality = lossless ? AVIF_QUALITY_LOSSLESS : atoi(quality);
    encoder->qualityAlpha = lossless ? AVIF_QUALITY_LOSSLESS : quality_alpha ? atoi(quality_alpha) : encoder->quality;
    static const char * options[][2] = { { "tune", "psnr" },      { "enable-palette", "0" }, { "enable-intrabc", "0" },
                                          { "enable-cdef", "1" }, { "deltaq-mode", "0" } };
    for (size_t i = 0; i < sizeof(options) / sizeof(options[0]); ++i) {
        avifResult result = avifEncoderSetCodecSpecificOption(encoder, options[i][0], options[i][1]);
        if (result != AVIF_RESULT_OK) {
            fail("cannot set the codec option", options[i][0]);
            goto cleanup;
        }
    }
    avifResult result = avifEncoderWrite(encoder, image, &output);
    if (result != AVIF_RESULT_OK) {
        fprintf(stderr, "avif_reference: %s\n", encoder->diag.error);
        fail("cannot encode", avifResultToString(result));
        goto cleanup;
    }
    FILE * out = fopen(out_path, "wb");
    if (!out || fwrite(output.data, 1, output.size, out) != output.size || fclose(out) != 0) {
        fail("cannot write", out_path);
        goto cleanup;
    }

    if (!has_flag(argc, argv, "--psnr")) {
        printf("{\"bytes\": %zu}\n", output.size);
        status = 0;
        goto cleanup;
    }
    decoder->codecChoice = AVIF_CODEC_CHOICE_DAV1D;
    decoder->maxThreads = 1;
    result = avifDecoderReadMemory(decoder, decoded, output.data, output.size);
    if (result != AVIF_RESULT_OK) {
        fail("cannot decode the encoded file", avifResultToString(result));
        goto cleanup;
    }
    if (decoded->width != width || decoded->height != height || decoded->depth != image->depth ||
        decoded->yuvFormat != format) {
        fail("the decoded file's size, depth or layout differs from the source's", out_path);
        goto cleanup;
    }
    printf("{\"bytes\": %zu, \"psnr_y\": %.6f", output.size, plane_psnr(image, decoded, AVIF_CHAN_Y));
    if (format == AVIF_PIXEL_FORMAT_YUV400) {
        printf(", \"psnr_cb\": null, \"psnr_cr\": null}\n");
    } else {
        printf(", \"psnr_cb\": %.6f, \"psnr_cr\": %.6f}\n", plane_psnr(image, decoded, AVIF_CHAN_U),
               plane_psnr(image, decoded, AVIF_CHAN_V));
    }
    status = 0;

cleanup:
    avifRWDataFree(&output);
    if (decoder) {
        avifDecoderDestroy(decoder);
    }
    if (encoder) {
        avifEncoderDestroy(encoder);
    }
    if (decoded) {
        avifImageDestroy(decoded);
    }
    if (image) {
        avifImageDestroy(image);
    }
    return status;
}

static int info(int argc, char ** argv)
{
    if (argc < 1) {
        return fail("usage: info FILE", NULL);
    }
    avifDecoder * decoder = avifDecoderCreate();
    decoder->maxThreads = 1;
    int status = 1;
    avifResult result = avifDecoderSetIOFile(decoder, argv[0]);
    if (result == AVIF_RESULT_OK) {
        result = avifDecoderParse(decoder);
    }
    if (result != AVIF_RESULT_OK) {
        fail("cannot parse", avifResultToString(result));
        goto cleanup;
    }
    printf("{\"frames\": %d, \"repetition_count\": %d, \"timescale\": %llu, \"durations\": [", decoder->imageCount,
           decoder->repetitionCount, (unsigned long long)decoder->timescale);
    for (int i = 0; i < decoder->imageCount; ++i) {
        avifImageTiming timing;
        if (avifDecoderNthImageTiming(decoder, (uint32_t)i, &timing) != AVIF_RESULT_OK) {
            fail("cannot read timing", argv[0]);
            goto cleanup;
        }
        printf("%s%llu", i ? ", " : "", (unsigned long long)timing.durationInTimescales);
    }
    printf("], \"alpha\": %s}\n", decoder->alphaPresent ? "true" : "false");
    status = 0;

cleanup:
    avifDecoderDestroy(decoder);
    return status;
}

int main(int argc, char ** argv)
{
    if (argc >= 2 && strcmp(argv[1], "info") == 0) {
        return info(argc - 2, argv + 2);
    }
    if (argc >= 2 && strcmp(argv[1], "decode") == 0) {
        return decode(argc - 2, argv + 2);
    }
    if (argc >= 2 && strcmp(argv[1], "avifenc") == 0) {
        return avifenc(argc - 2, argv + 2);
    }
    return fail("usage: avif_reference decode|info|avifenc ...", NULL);
}
