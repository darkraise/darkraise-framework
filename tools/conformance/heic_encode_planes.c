/*
 * heic_encode_planes: a PNG turned into the raw planar Y'CbCr the HEIC encoder's reference codes, by libavif 1.4.2
 * (avifImageRGBToYUV without libyuv or libsharpyuv, averaging chroma downsampling), built by heic_encode_build.py
 * against the libraries avif_build.py keeps.
 *
 *   heic_encode_planes SOURCE.png --depth 8|10 --yuv 420|400 --out OUT.yuv [--alpha OUT.alpha.yuv]
 *       write Y, Cb and Cr row by row without padding (one byte a sample at 8 bits, two little-endian at 10), BT.601 and
 *       full range, extended to an even width and height by repeating the last column and row of each plane's source;
 *       with --alpha, the straight alpha plane the same way; print {"width": w, "height": h, "coded_width": ew,
 *       "coded_height": eh, "alpha": true|false}
 */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "avif/avif.h"

#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

static const char * arg_value(int argc, char ** argv, const char * name)
{
    for (int i = 0; i + 1 < argc; ++i) {
        if (strcmp(argv[i], name) == 0) {
            return argv[i + 1];
        }
    }
    return NULL;
}

static int fail(const char * message, const char * detail)
{
    fprintf(stderr, "heic_encode_planes: %s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    return 1;
}

/* A plane of width x height samples, written at outWidth x outHeight with its last column and row repeated. */
static int write_plane(FILE * f, const uint8_t * plane, uint32_t rowBytes, int wide, uint32_t width, uint32_t height,
                       uint32_t outWidth, uint32_t outHeight)
{
    size_t size = wide ? 2 : 1;
    for (uint32_t y = 0; y < outHeight; ++y) {
        const uint8_t * row = plane + (size_t)(y < height ? y : height - 1) * rowBytes;
        if (fwrite(row, size, width, f) != width) {
            return 1;
        }
        for (uint32_t x = width; x < outWidth; ++x) {
            if (fwrite(row + (size_t)(width - 1) * size, size, 1, f) != 1) {
                return 1;
            }
        }
    }
    return 0;
}

int main(int argc, char ** argv)
{
    const char * source = argc > 1 ? argv[1] : NULL;
    const char * depth = arg_value(argc, argv, "--depth");
    const char * yuv = arg_value(argc, argv, "--yuv");
    const char * out = arg_value(argc, argv, "--out");
    const char * alphaOut = arg_value(argc, argv, "--alpha");
    if (!source || !depth || !yuv || !out || (strcmp(yuv, "420") != 0 && strcmp(yuv, "400") != 0) ||
        (atoi(depth) != 8 && atoi(depth) != 10)) {
        return fail("SOURCE.png --depth 8|10 --yuv 420|400 --out OUT.yuv [--alpha OUT.alpha.yuv]", NULL);
    }
    int width, height, channels;
    if (!stbi_info(source, &width, &height, &channels)) {
        return fail("cannot read", source);
    }
    int hasAlpha = channels == 2 || channels == 4;
    int wideSource = stbi_is_16_bit(source);
    int wanted = hasAlpha ? 4 : 3;
    void * pixels = wideSource ? (void *)stbi_load_16(source, &width, &height, &channels, wanted)
                               : (void *)stbi_load(source, &width, &height, &channels, wanted);
    if (!pixels) {
        return fail("cannot decode", stbi_failure_reason());
    }
    int mono = strcmp(yuv, "400") == 0;
    avifImage * image = avifImageCreate((uint32_t)width, (uint32_t)height, (uint32_t)atoi(depth),
                                        mono ? AVIF_PIXEL_FORMAT_YUV400 : AVIF_PIXEL_FORMAT_YUV420);
    if (!image) {
        return fail("out of memory", NULL);
    }
    image->colorPrimaries = AVIF_COLOR_PRIMARIES_BT709;
    image->transferCharacteristics = AVIF_TRANSFER_CHARACTERISTICS_SRGB;
    image->matrixCoefficients = AVIF_MATRIX_COEFFICIENTS_BT601;
    image->yuvRange = AVIF_RANGE_FULL;
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.format = hasAlpha ? AVIF_RGB_FORMAT_RGBA : AVIF_RGB_FORMAT_RGB;
    rgb.depth = wideSource ? 16 : 8;
    rgb.chromaDownsampling = AVIF_CHROMA_DOWNSAMPLING_AVERAGE;
    rgb.pixels = pixels;
    rgb.rowBytes = (uint32_t)width * (uint32_t)wanted * (wideSource ? 2u : 1u);
    avifResult result = avifImageRGBToYUV(image, &rgb);
    if (result != AVIF_RESULT_OK) {
        return fail("cannot convert to Y'CbCr", avifResultToString(result));
    }

    uint32_t w = (uint32_t)width, h = (uint32_t)height;
    uint32_t ew = (w + 1) & ~1u, eh = (h + 1) & ~1u;
    int wide = atoi(depth) > 8;
    FILE * f = fopen(out, "wb");
    int bad = !f || write_plane(f, image->yuvPlanes[0], image->yuvRowBytes[0], wide, w, h, ew, eh);
    for (int c = 1; c < 3 && !bad && !mono; ++c) {
        bad = write_plane(f, image->yuvPlanes[c], image->yuvRowBytes[c], wide, ew / 2, eh / 2, ew / 2, eh / 2);
    }
    if (bad || fclose(f) != 0) {
        return fail("cannot write", out);
    }
    if (alphaOut) {
        if (!hasAlpha) {
            return fail("the source has no alpha", source);
        }
        f = fopen(alphaOut, "wb");
        if (!f || write_plane(f, image->alphaPlane, image->alphaRowBytes, wide, w, h, ew, eh) || fclose(f) != 0) {
            return fail("cannot write", alphaOut);
        }
    }
    printf("{\"width\": %u, \"height\": %u, \"coded_width\": %u, \"coded_height\": %u, \"alpha\": %s}\n", w, h, ew, eh,
           hasAlpha ? "true" : "false");
    avifImageDestroy(image);
    stbi_image_free(pixels);
    return 0;
}
