/*
 * avif_decode_encode: writes the generated cases of the AVIF decode corpus with libavif 1.4.2 over the libaom-screen
 * build of avif_tools.json (libaom 3.14.1 without the screen-content edit, so palette and intra block copy can be
 * forced), built by avif_build.py.
 *
 *   avif_decode_encode --out FILE.avif --depth 8|10|12 --yuv 400|420|422|444 [--matrix bt601|bt709|bt2020ncl|identity]
 *                      [--range full|limited] [--speed S] (--quality Q | --lossless) [--quality-alpha QA]
 *                      [--aom NAME=VALUE]... [--no-alpha] [--premultiply] [--grid COLUMNSxROWS]
 *                      [--sequence --timescale T --duration D [--keyframe-interval K] [--repetition N]]
 *                      [--clap WN,WD,HN,HD,HON,HOD,VON,VOD] [--irot 0-3] [--imir 0|1] [--superres D] SOURCE.png...
 *
 * Each SOURCE is a PNG of 8 or 16 bits (gray expanded to RGB) converted by libavif with averaging chroma downsampling;
 * a source with alpha gives the image alpha unless --no-alpha. One source is a still; with --grid the sources are the
 * cells in row-major order; with --sequence they are the frames, every K-th a key frame (K 1: all intra). --aom passes
 * an option to libaom by its aomenc name through aom_codec_set_option (enable-palette=1, enable-intrabc=1,
 * tune-content=screen, aq-mode=1, deltaq-mode=3, delta-lf-mode=1, enable-restoration=1, superres-mode=1,
 * film-grain-test=1, enable-qm=1, sb-size=128, tile-columns=1, ...); the driver's own defaults are one thread, all
 * intra unless --sequence, tune=psnr. --superres D codes every frame at 8/D of its width and upscales it (libaom's
 * fixed superres mode, denominator D in 9-16), which no libaom option reaches: the driver sets
 * DARKRAISE_AOM_SUPERRES and avif_tools.json's libavif edit copies it into the encoder configuration. Primaries 1 and
 * transfer 13. Prints {"bytes": n}.
 */
#define _POSIX_C_SOURCE 200809L
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "avif/avif.h"

#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#define STBI_NO_STDIO_WRITE
#include "stb_image.h"

#define MAX_SOURCES 256

static int fail(const char * message, const char * detail)
{
    fprintf(stderr, "avif_decode_encode: %s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    return 1;
}

static const char * arg_value(int argc, char ** argv, const char * name)
{
    for (int i = 1; i + 1 < argc; ++i) {
        if (strcmp(argv[i], name) == 0) {
            return argv[i + 1];
        }
    }
    return NULL;
}

static int has_flag(int argc, char ** argv, const char * name)
{
    for (int i = 1; i < argc; ++i) {
        if (strcmp(argv[i], name) == 0) {
            return 1;
        }
    }
    return 0;
}

static int takes_value(const char * name)
{
    static const char * flags[] = { "--no-alpha", "--premultiply", "--sequence", "--lossless" };
    for (size_t i = 0; i < sizeof(flags) / sizeof(flags[0]); ++i) {
        if (strcmp(name, flags[i]) == 0) {
            return 0;
        }
    }
    return 1;
}

static avifImage * read_png(const char * path, uint32_t depth, avifPixelFormat format, avifMatrixCoefficients matrix,
                            avifRange range, int keep_alpha, int premultiply)
{
    int width, height, channels;
    if (!stbi_info(path, &width, &height, &channels)) {
        fail("cannot read", path);
        return NULL;
    }
    int alpha = keep_alpha && (channels == 2 || channels == 4);
    int wide = stbi_is_16_bit(path);
    void * pixels = wide ? (void *)stbi_load_16(path, &width, &height, &channels, 4)
                         : (void *)stbi_load(path, &width, &height, &channels, 4);
    if (!pixels) {
        fail("cannot decode", stbi_failure_reason());
        return NULL;
    }
    avifImage * image = avifImageCreate((uint32_t)width, (uint32_t)height, depth, format);
    image->colorPrimaries = AVIF_COLOR_PRIMARIES_BT709;
    image->transferCharacteristics = AVIF_TRANSFER_CHARACTERISTICS_SRGB;
    image->matrixCoefficients = matrix;
    image->yuvRange = range;
    image->alphaPremultiplied = premultiply && alpha ? AVIF_TRUE : AVIF_FALSE;
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.format = AVIF_RGB_FORMAT_RGBA;
    rgb.depth = wide ? 16 : 8;
    rgb.chromaDownsampling = AVIF_CHROMA_DOWNSAMPLING_AVERAGE;
    rgb.ignoreAlpha = alpha ? AVIF_FALSE : AVIF_TRUE;
    rgb.alphaPremultiplied = AVIF_FALSE;
    rgb.pixels = pixels;
    rgb.rowBytes = (uint32_t)width * 4u * (wide ? 2u : 1u);
    avifResult result = avifImageAllocatePlanes(image, alpha ? AVIF_PLANES_ALL : AVIF_PLANES_YUV);
    if (result == AVIF_RESULT_OK) {
        result = avifImageRGBToYUV(image, &rgb);
    }
    stbi_image_free(pixels);
    if (result != AVIF_RESULT_OK) {
        fail("cannot convert to Y'CbCr", avifResultToString(result));
        avifImageDestroy(image);
        return NULL;
    }
    return image;
}

static int parse_u32_list(const char * text, uint32_t * values, int count)
{
    for (int i = 0; i < count; ++i) {
        char * end;
        values[i] = (uint32_t)strtoul(text, &end, 10);
        if (end == text || (i + 1 < count && *end != ',') || (i + 1 == count && *end)) {
            return 0;
        }
        text = end + 1;
    }
    return 1;
}

int main(int argc, char ** argv)
{
    const char * out_path = arg_value(argc, argv, "--out");
    const char * depth = arg_value(argc, argv, "--depth");
    const char * layout = arg_value(argc, argv, "--yuv");
    const char * matrix_name = arg_value(argc, argv, "--matrix");
    const char * range_name = arg_value(argc, argv, "--range");
    const char * speed = arg_value(argc, argv, "--speed");
    const char * quality = arg_value(argc, argv, "--quality");
    const char * quality_alpha = arg_value(argc, argv, "--quality-alpha");
    const char * grid = arg_value(argc, argv, "--grid");
    const char * clap = arg_value(argc, argv, "--clap");
    const char * irot = arg_value(argc, argv, "--irot");
    const char * imir = arg_value(argc, argv, "--imir");
    int lossless = has_flag(argc, argv, "--lossless");
    int sequence = has_flag(argc, argv, "--sequence");
    const char * superres = arg_value(argc, argv, "--superres");
    if (superres) {
        const int denominator = atoi(superres);
        if (denominator < 9 || denominator > 16) {
            return fail("--superres takes a denominator of 9 to 16", superres);
        }
        setenv("DARKRAISE_AOM_SUPERRES", superres, 1);
    }

    avifPixelFormat format = !layout                      ? AVIF_PIXEL_FORMAT_NONE
                             : strcmp(layout, "400") == 0 ? AVIF_PIXEL_FORMAT_YUV400
                             : strcmp(layout, "420") == 0 ? AVIF_PIXEL_FORMAT_YUV420
                             : strcmp(layout, "422") == 0 ? AVIF_PIXEL_FORMAT_YUV422
                             : strcmp(layout, "444") == 0 ? AVIF_PIXEL_FORMAT_YUV444
                                                          : AVIF_PIXEL_FORMAT_NONE;
    avifMatrixCoefficients matrix = !matrix_name                             ? AVIF_MATRIX_COEFFICIENTS_BT601
                                    : strcmp(matrix_name, "bt601") == 0     ? AVIF_MATRIX_COEFFICIENTS_BT601
                                    : strcmp(matrix_name, "bt709") == 0     ? AVIF_MATRIX_COEFFICIENTS_BT709
                                    : strcmp(matrix_name, "bt2020ncl") == 0 ? AVIF_MATRIX_COEFFICIENTS_BT2020_NCL
                                    : strcmp(matrix_name, "identity") == 0  ? AVIF_MATRIX_COEFFICIENTS_IDENTITY
                                                                            : (avifMatrixCoefficients)-1;
    const char * sources[MAX_SOURCES];
    int source_count = 0;
    for (int i = 1; i < argc; ++i) {
        if (strncmp(argv[i], "--", 2) == 0) {
            i += takes_value(argv[i]);
        } else if (source_count < MAX_SOURCES) {
            sources[source_count++] = argv[i];
        } else {
            return fail("too many sources", NULL);
        }
    }
    unsigned columns = 0, rows = 0;
    if (!out_path || !depth || format == AVIF_PIXEL_FORMAT_NONE || matrix == (avifMatrixCoefficients)-1 ||
        !(quality || lossless) || source_count == 0 || (grid && sscanf(grid, "%ux%u", &columns, &rows) != 2) ||
        (grid && columns * rows != (unsigned)source_count) || (grid && sequence) || (!grid && !sequence && source_count != 1) ||
        (range_name && strcmp(range_name, "full") != 0 && strcmp(range_name, "limited") != 0)) {
        return fail("usage: avif_decode_encode --out FILE --depth D --yuv L (--quality Q | --lossless) [options] SOURCE.png...",
                    NULL);
    }
    avifRange range = range_name && strcmp(range_name, "limited") == 0 ? AVIF_RANGE_LIMITED : AVIF_RANGE_FULL;

    avifImage * images[MAX_SOURCES] = { 0 };
    avifEncoder * encoder = avifEncoderCreate();
    avifRWData output = AVIF_DATA_EMPTY;
    int status = 1;
    for (int i = 0; i < source_count; ++i) {
        images[i] = read_png(sources[i], (uint32_t)atoi(depth), format, matrix, range, !has_flag(argc, argv, "--no-alpha"),
                             has_flag(argc, argv, "--premultiply"));
        if (!images[i]) {
            goto cleanup;
        }
        if (clap) {
            uint32_t v[8];
            if (!parse_u32_list(clap, v, 8)) {
                fail("--clap takes eight comma-separated numbers", clap);
                goto cleanup;
            }
            images[i]->transformFlags |= AVIF_TRANSFORM_CLAP;
            images[i]->clap = (avifCleanApertureBox) { v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7] };
        }
        if (irot) {
            images[i]->transformFlags |= AVIF_TRANSFORM_IROT;
            images[i]->irot.angle = (uint8_t)atoi(irot);
        }
        if (imir) {
            images[i]->transformFlags |= AVIF_TRANSFORM_IMIR;
            images[i]->imir.axis = (uint8_t)atoi(imir);
        }
    }

    encoder->codecChoice = AVIF_CODEC_CHOICE_AOM;
    encoder->maxThreads = 1;
    encoder->speed = speed ? atoi(speed) : 6;
    encoder->quality = lossless ? AVIF_QUALITY_LOSSLESS : atoi(quality);
    encoder->qualityAlpha = lossless ? AVIF_QUALITY_LOSSLESS : quality_alpha ? atoi(quality_alpha) : encoder->quality;
    if (sequence) {
        const char * timescale = arg_value(argc, argv, "--timescale");
        const char * interval = arg_value(argc, argv, "--keyframe-interval");
        const char * repetition = arg_value(argc, argv, "--repetition");
        encoder->timescale = timescale ? (uint64_t)strtoull(timescale, NULL, 10) : 30;
        encoder->keyframeInterval = interval ? atoi(interval) : 0;
        encoder->repetitionCount = repetition ? atoi(repetition) : AVIF_REPETITION_COUNT_INFINITE;
        // libavif stamps the current time into mvhd, tkhd and mdhd unless these are set; fixed values keep the
        // corpus's sequence files the same on every regeneration.
        encoder->creationTime = 1765843200;
        encoder->modificationTime = 1765843200;
    }
    if (avifEncoderSetCodecSpecificOption(encoder, "tune", "psnr") != AVIF_RESULT_OK) {
        fail("cannot set the codec option", "tune");
        goto cleanup;
    }
    for (int i = 1; i + 1 < argc; ++i) {
        if (strcmp(argv[i], "--aom") != 0) {
            continue;
        }
        char option[256];
        snprintf(option, sizeof(option), "%s", argv[i + 1]);
        char * equals = strchr(option, '=');
        if (!equals) {
            fail("--aom takes NAME=VALUE", argv[i + 1]);
            goto cleanup;
        }
        *equals = '\0';
        if (avifEncoderSetCodecSpecificOption(encoder, option, equals + 1) != AVIF_RESULT_OK) {
            fail("cannot set the codec option", argv[i + 1]);
            goto cleanup;
        }
    }

    avifResult result = AVIF_RESULT_OK;
    if (grid) {
        result = avifEncoderAddImageGrid(encoder, columns, rows, (const avifImage * const *)images, AVIF_ADD_IMAGE_FLAG_SINGLE);
    } else if (sequence) {
        const char * duration = arg_value(argc, argv, "--duration");
        uint64_t frame_duration = duration ? (uint64_t)strtoull(duration, NULL, 10) : 1;
        for (int i = 0; i < source_count && result == AVIF_RESULT_OK; ++i) {
            result = avifEncoderAddImage(encoder, images[i], frame_duration, AVIF_ADD_IMAGE_FLAG_NONE);
        }
    } else {
        result = avifEncoderAddImage(encoder, images[0], 1, AVIF_ADD_IMAGE_FLAG_SINGLE);
    }
    if (result == AVIF_RESULT_OK) {
        result = avifEncoderFinish(encoder, &output);
    }
    if (result != AVIF_RESULT_OK) {
        fprintf(stderr, "avif_decode_encode: %s\n", encoder->diag.error);
        fail("cannot encode", avifResultToString(result));
        goto cleanup;
    }
    FILE * out = fopen(out_path, "wb");
    if (!out || fwrite(output.data, 1, output.size, out) != output.size || fclose(out) != 0) {
        fail("cannot write", out_path);
        goto cleanup;
    }
    printf("{\"bytes\": %zu}\n", output.size);
    status = 0;

cleanup:
    avifRWDataFree(&output);
    avifEncoderDestroy(encoder);
    for (int i = 0; i < source_count; ++i) {
        if (images[i]) {
            avifImageDestroy(images[i]);
        }
    }
    return status;
}
