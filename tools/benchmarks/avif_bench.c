/* The native side of the avif.* bench rows: libavif with libaom and dav1d at the pins of
   tools/conformance/avif_tools.json.

   avif_bench <encode.s6|encode.s9|decode> --warmup <w> --passes <p> --options <json> <file>...

   Each operation reads the first `photos` PNG inputs (RGB 8-bit, in the order given) with stb_image before the timing;
   each pass encodes every one of them as one still: avifImageRGBToYUV into 8-bit 4:2:0 with BT.601 coefficients,
   full range, BT.709 primaries and the sRGB transfer (AvifEncoderOptions' defaults, chroma downsampled by averaging),
   then avifEncoderWrite with libaom at the row's speed and quality on one thread, with the codec options the managed
   encoder follows: tune=psnr, palette and intra block copy off (spec section 6.3), CDEF on and delta-q off (the
   cdef-lr-deltaq ruling). bytesOut is each file's size and the checksum FNV-1a 64 over the last pass's files, in
   order. decode encodes the photographs so at speed 6 before the timing; each pass decodes every file with
   avifDecoderReadMemory through dav1d on one thread and converts it with avifImageYUVToRGB to RGBA 8-bit (libavif's
   defaults otherwise), and the checksum is FNV-1a 64 over each image's width and height (big-endian) and RGBA rows from
   the last pass, as the managed Checksum.Of reads them. --options must be the exact text rows.json gives the row. The
   build line defines LIBRARIES from the pins. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "avif/avif.h"
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

#define MESSAGE_SIZE 256

typedef struct {
    const char *operation;
    const char *options;
    int speed;
    int quality;
    int photos;
    int decode;
} row_t;

static const row_t rows[] = {
    {"encode.s6", "{\"quality\":60,\"speed\":6,\"photos\":8}", 6, 60, 8, 0},
    {"encode.s9", "{\"quality\":60,\"speed\":9,\"photos\":8}", 9, 60, 8, 0},
    {"decode", "{\"quality\":60,\"speed\":6,\"photos\":8}", 6, 60, 8, 1},
};

static const char *const codec_options[][2] = {
    {"tune", "psnr"}, {"enable-palette", "0"}, {"enable-intrabc", "0"}, {"enable-cdef", "1"}, {"deltaq-mode", "0"},
};

typedef struct {
    const char *file;
    unsigned char *pixels;
    int width, height;
    avifRWData output;
    avifRGBImage decoded;
} photo_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "avif_bench: %s\n", reason);
    fprintf(stderr, "avif_bench: usage: avif_bench <encode.s6|encode.s9|decode> --warmup <w> --passes <p> --options "
                    "<json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "avif_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static void encode(const row_t *row, photo_t *photo) {
    avifImage *image = avifImageCreate((uint32_t)photo->width, (uint32_t)photo->height, 8, AVIF_PIXEL_FORMAT_YUV420);
    avifEncoder *encoder = avifEncoderCreate();
    if (image == NULL || encoder == NULL) fail(photo->file, "out of memory");
    image->colorPrimaries = AVIF_COLOR_PRIMARIES_BT709;
    image->transferCharacteristics = AVIF_TRANSFER_CHARACTERISTICS_SRGB;
    image->matrixCoefficients = AVIF_MATRIX_COEFFICIENTS_BT601;
    image->yuvRange = AVIF_RANGE_FULL;
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, image);
    rgb.format = AVIF_RGB_FORMAT_RGB;
    rgb.depth = 8;
    rgb.chromaDownsampling = AVIF_CHROMA_DOWNSAMPLING_AVERAGE;
    rgb.pixels = photo->pixels;
    rgb.rowBytes = (uint32_t)photo->width * 3u;
    if (avifImageRGBToYUV(image, &rgb) != AVIF_RESULT_OK) fail(photo->file, "avifImageRGBToYUV failed");

    encoder->codecChoice = AVIF_CODEC_CHOICE_AOM;
    encoder->maxThreads = 1;
    encoder->speed = row->speed;
    encoder->quality = row->quality;
    encoder->qualityAlpha = row->quality;
    for (size_t i = 0; i < sizeof codec_options / sizeof codec_options[0]; i++) {
        if (avifEncoderSetCodecSpecificOption(encoder, codec_options[i][0], codec_options[i][1]) != AVIF_RESULT_OK) {
            fail(photo->file, "cannot set a codec option");
        }
    }
    avifResult result = avifEncoderWrite(encoder, image, &photo->output);
    if (result != AVIF_RESULT_OK) fail(photo->file, avifResultToString(result));
    avifEncoderDestroy(encoder);
    avifImageDestroy(image);
}

static void decode(photo_t *photo) {
    avifDecoder *decoder = avifDecoderCreate();
    if (decoder == NULL) fail(photo->file, "out of memory");
    decoder->codecChoice = AVIF_CODEC_CHOICE_DAV1D;
    decoder->maxThreads = 1;
    avifImage *image = avifImageCreateEmpty();
    if (image == NULL) fail(photo->file, "out of memory");
    avifResult result = avifDecoderReadMemory(decoder, image, photo->output.data, photo->output.size);
    if (result != AVIF_RESULT_OK) fail(photo->file, avifResultToString(result));
    avifRGBImageFreePixels(&photo->decoded);
    avifRGBImageSetDefaults(&photo->decoded, image);
    photo->decoded.format = AVIF_RGB_FORMAT_RGBA;
    photo->decoded.depth = 8;
    if (avifRGBImageAllocatePixels(&photo->decoded) != AVIF_RESULT_OK) fail(photo->file, "out of memory");
    if (avifImageYUVToRGB(image, &photo->decoded) != AVIF_RESULT_OK) fail(photo->file, "avifImageYUVToRGB failed");
    avifImageDestroy(image);
    avifDecoderDestroy(decoder);
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

static double now_ms(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (double)t.tv_sec * 1000.0 + (double)t.tv_nsec / 1e6;
}

static long parse_count(const char *name, const char *value) {
    char *end = NULL;
    errno = 0;
    long number = strtol(value, &end, 10);
    if (errno != 0 || end == value || *end != '\0') {
        char reason[MESSAGE_SIZE];
        snprintf(reason, sizeof reason, "%s takes an integer, not %s", name, value);
        usage(reason);
    }
    return number;
}

int main(int argc, char **argv) {
    if (argc < 2) usage("no operation");
    const row_t *row = NULL;
    for (size_t i = 0; i < sizeof rows / sizeof rows[0]; i++) {
        if (strcmp(argv[1], rows[i].operation) == 0) row = &rows[i];
    }
    if (row == NULL) usage("unknown operation");

    long warmup = -1, passes = -1;
    const char *options = NULL;
    int index = 2;
    while (index < argc && strncmp(argv[index], "--", 2) == 0) {
        const char *name = argv[index];
        if (index + 1 >= argc) usage("an option is missing its value");
        const char *value = argv[index + 1];
        int repeated;
        if (strcmp(name, "--warmup") == 0) {
            repeated = warmup != -1;
            warmup = parse_count(name, value);
            if (warmup < 0) usage("--warmup must be at least 0");
        } else if (strcmp(name, "--passes") == 0) {
            repeated = passes != -1;
            passes = parse_count(name, value);
            if (passes < 1) usage("--passes must be at least 1");
            if ((unsigned long)passes > SIZE_MAX / sizeof(double)) usage("--passes is too large to hold its times");
        } else if (strcmp(name, "--options") == 0) {
            repeated = options != NULL;
            options = value;
        } else {
            char reason[MESSAGE_SIZE];
            snprintf(reason, sizeof reason, "unknown option %s", name);
            usage(reason);
        }
        if (repeated) {
            char reason[MESSAGE_SIZE];
            snprintf(reason, sizeof reason, "repeated option %s", name);
            usage(reason);
        }
        index += 2;
    }
    if (warmup < 0 || passes < 1 || options == NULL) usage("--warmup, --passes and --options are required");
    if (strcmp(options, row->options) != 0) {
        char reason[MESSAGE_SIZE * 2];
        snprintf(reason, sizeof reason, "%s takes the options %s", row->operation, row->options);
        usage(reason);
    }
    if (argc - index < row->photos) usage("fewer input files than the row's photos");

    photo_t *photos = allocate(row->operation, sizeof(photo_t) * (size_t)row->photos);
    for (int i = 0; i < row->photos; i++) {
        photo_t *photo = &photos[i];
        int channels;
        photo->file = argv[index + i];
        photo->pixels = stbi_load(photo->file, &photo->width, &photo->height, &channels, 3);
        if (photo->pixels == NULL) fail(photo->file, stbi_failure_reason());
        if (channels != 3 || stbi_is_16_bit(photo->file)) fail(photo->file, "not an RGB 8-bit PNG");
        photo->output = (avifRWData)AVIF_DATA_EMPTY;
        memset(&photo->decoded, 0, sizeof photo->decoded);
        if (row->decode) encode(row, photo);
    }

    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < row->photos; i++) {
            if (row->decode) {
                decode(&photos[i]);
            } else {
                avifRWDataFree(&photos[i].output);
                encode(row, &photos[i]);
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < row->photos; i++) {
        if (row->decode) {
            const avifRGBImage *rgb = &photos[i].decoded;
            unsigned char size[8];
            for (int k = 0; k < 4; k++) {
                size[k] = (unsigned char)(rgb->width >> (24 - 8 * k));
                size[4 + k] = (unsigned char)(rgb->height >> (24 - 8 * k));
            }
            hash = fnv_mix(hash, size, sizeof size);
            for (uint32_t y = 0; y < rgb->height; y++) hash = fnv_mix(hash, rgb->pixels + (size_t)y * rgb->rowBytes, (size_t)rgb->width * 4u);
        } else {
            hash = fnv_mix(hash, photos[i].output.data, photos[i].output.size);
        }
    }
    printf("{\"row\":\"avif.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (row->decode) {
        printf("null");
    } else {
        for (int i = 0; i < row->photos; i++) printf("%s%zu", i == 0 ? "[" : ",", photos[i].output.size);
        printf("]");
    }
    printf(",\"library\":\"" LIBRARIES "\",\"settings\":{\"speed\":%d,\"quality\":%d,\"threads\":1%s}}\n",
           row->speed, row->quality, row->decode ? ",\"decoder\":\"dav1d\"" : "");
    return 0;
}
