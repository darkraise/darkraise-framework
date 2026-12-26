/* The native side of the heic.* bench rows: Kvazaar's library at the pin of tools/conformance/heic_encode_tools.json,
   as shipped, with the vector kernels it picks for the processor.

   heic_bench <encode.slow|encode.fast> --warmup <w> --passes <p> --options <json> <file>...

   Each operation reads the first `photos` PNG inputs (RGB 8-bit, in the order given) with stb_image before the timing;
   each pass encodes every one of them as one picture: the conversion to 8-bit 4:2:0 with BT.601 coefficients, full
   range and averaged chroma that libavif and the managed encoder make, then one intra picture at the row's QP on one
   thread with the options of heic_encode_generate.py, whose slice the managed encoder writes byte for byte. bytesOut is
   the size of each picture's stream (its parameter sets and slice; the managed side's file adds the HEIF boxes) and the
   checksum FNV-1a 64 over the last pass's streams, in order. x265 is not the reference: it is GPL. --options must be the
   exact text rows.json gives the row. The build line defines LIBRARIES from the pin. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "kvazaar.h"
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

#define MESSAGE_SIZE 256

/* Quality 60 of HeicEncoderOptions is QP (100 - 60) / 2. */
typedef struct {
    const char *operation;
    const char *options;
    const char *qp;
    const char *rd;
    int quality;
    int photos;
} row_t;

static const row_t rows[] = {
    {"encode.slow", "{\"quality\":60,\"photos\":8}", "20", "2", 60, 8},
    {"encode.fast", "{\"quality\":60,\"photos\":8}", "20", "1", 60, 8},
};

static const char *const fixed_options[][2] = {
    {"period", "1"},      {"gop", "0"},     {"info", "0"},     {"hash", "none"}, {"psnr", "0"}, {"intra-qp-offset", "0"},
    {"owf", "0"},         {"wpp", "0"},     {"threads", "0"},  {"signhide", "1"}, {"rdoq", "1"}, {"sao", "full"},
    {"pu-depth-intra", "1-4"}, {"enable-logging", "0"},
};

typedef struct {
    const char *file;
    unsigned char *pixels;
    int width, height;
    unsigned char *output;
    size_t size;
} photo_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "heic_bench: %s\n", reason);
    fprintf(stderr, "heic_bench: usage: heic_bench <encode.slow|encode.fast> --warmup <w> --passes <p> --options <json> "
                    "<file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "heic_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static kvz_pixel sample(float value, float bias) {
    float rounded = floorf(value * 255.0f + bias + 0.5f);
    return (kvz_pixel)(rounded < 0.0f ? 0.0f : rounded > 255.0f ? 255.0f : rounded);
}

/* libavif's avifImageRGBToYUV without its fast paths, for an even width and height. */
static void convert(const photo_t *photo, kvz_picture *picture) {
    const float kr = 0.299f, kb = 0.114f, kg = 1.0f - kr - kb;
    int stride = photo->width * 3;
    for (int j = 0; j < photo->height; j += 2) {
        for (int i = 0; i < photo->width; i += 2) {
            float u = 0.0f, v = 0.0f;
            for (int b = 0; b < 4; b++) {
                int x = i + (b & 1), y = j + (b >> 1);
                const unsigned char *pixel = photo->pixels + (size_t)y * (size_t)stride + (size_t)x * 3;
                float r = pixel[0] / 255.0f, g = pixel[1] / 255.0f, blue = pixel[2] / 255.0f;
                float luma = (kr * r) + (kg * g) + (kb * blue);
                picture->y[(size_t)y * (size_t)picture->stride + (size_t)x] = sample(luma, 0.0f);
                u += (blue - luma) / (2 * (1 - kb));
                v += (r - luma) / (2 * (1 - kr));
            }
            size_t chroma = (size_t)(j / 2) * (size_t)(picture->stride / 2) + (size_t)(i / 2);
            picture->u[chroma] = sample(u / 4.0f, 128.0f);
            picture->v[chroma] = sample(v / 4.0f, 128.0f);
        }
    }
}

static void encode(const kvz_api *api, const row_t *row, photo_t *photo) {
    kvz_config *config = api->config_alloc();
    if (config == NULL || !api->config_init(config)) fail(photo->file, "cannot create a configuration");
    for (size_t i = 0; i < sizeof fixed_options / sizeof fixed_options[0]; i++) {
        if (!api->config_parse(config, fixed_options[i][0], fixed_options[i][1])) fail(photo->file, fixed_options[i][0]);
    }
    if (!api->config_parse(config, "rd", row->rd) || !api->config_parse(config, "qp", row->qp)) {
        fail(photo->file, "cannot set the row's options");
    }
    config->width = photo->width;
    config->height = photo->height;
    kvz_encoder *encoder = api->encoder_open(config);
    if (encoder == NULL) fail(photo->file, "cannot open the encoder");
    kvz_picture *picture = api->picture_alloc(photo->width, photo->height);
    if (picture == NULL) fail(photo->file, "out of memory");
    convert(photo, picture);

    kvz_data_chunk *chunks = NULL;
    uint32_t size = 0;
    if (!api->encoder_encode(encoder, picture, &chunks, &size, NULL, NULL, NULL)) fail(photo->file, "the encoder failed");
    if (chunks == NULL && !api->encoder_encode(encoder, NULL, &chunks, &size, NULL, NULL, NULL)) {
        fail(photo->file, "the encoder failed");
    }
    if (chunks == NULL) fail(photo->file, "the encoder gave no picture");
    photo->output = allocate(photo->file, size);
    photo->size = 0;
    for (const kvz_data_chunk *chunk = chunks; chunk != NULL; chunk = chunk->next) {
        memcpy(photo->output + photo->size, chunk->data, chunk->len);
        photo->size += chunk->len;
    }
    api->chunk_free(chunks);
    api->picture_free(picture);
    api->encoder_close(encoder);
    api->config_destroy(config);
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
    const kvz_api *api = kvz_api_get(8);
    if (api == NULL) fail(row->operation, "the library is not built for 8 bits");

    photo_t *photos = allocate(row->operation, sizeof(photo_t) * (size_t)row->photos);
    for (int i = 0; i < row->photos; i++) {
        photo_t *photo = &photos[i];
        int channels;
        photo->file = argv[index + i];
        photo->pixels = stbi_load(photo->file, &photo->width, &photo->height, &channels, 3);
        if (photo->pixels == NULL) fail(photo->file, stbi_failure_reason());
        if (channels != 3 || stbi_is_16_bit(photo->file)) fail(photo->file, "not an RGB 8-bit PNG");
        /* The library does not pad its input to whole coding units; its program does. */
        if (photo->width % 8 != 0 || photo->height % 8 != 0) fail(photo->file, "a side is not a multiple of 8");
        photo->output = NULL;
    }

    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < row->photos; i++) {
            free(photos[i].output);
            encode(api, row, &photos[i]);
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < row->photos; i++) hash = fnv_mix(hash, photos[i].output, photos[i].size);
    printf("{\"row\":\"heic.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":[", (unsigned long long)hash);
    for (int i = 0; i < row->photos; i++) printf("%s%zu", i == 0 ? "" : ",", photos[i].size);
    printf("],\"library\":\"" LIBRARIES "\",\"settings\":{\"quality\":%d,\"qp\":%s,\"rd\":%s,\"threads\":1}}\n", row->quality,
           row->qp, row->rd);
    return 0;
}
