#define _POSIX_C_SOURCE 199309L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "webp/decode.h"
#include "webp/demux.h"
#include "webp/encode.h"

#define MESSAGE_SIZE 256

typedef struct {
    unsigned char *data;
    size_t size;
    size_t capacity;
} buffer_t;

/* One frame, RGBA 8-bit, not premultiplied. */
typedef struct {
    uint32_t width;
    uint32_t height;
    unsigned char *pixels;
} image_t;

/* Every frame of one file: a still has one, an animation its composited canvases. */
typedef struct {
    int count;
    image_t *frames;
} animation_t;

/* The kinds a row selects from benchmark.webp, read from the RIFF header as WebPInputs reads them. */
enum kind { KIND_LOSSY, KIND_LOSSLESS, KIND_ALPHA, KIND_ANIM, KIND_OTHER };

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "webp_bench: %s\n", reason);
    fprintf(stderr,
            "webp_bench: usage: webp_bench <decode.lossy|decode.lossless|decode.alpha|decode.anim|encode.lossy|"
            "encode.lossless> --warmup <w> --passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "webp_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static void read_file(const char *file, buffer_t *out) {
    FILE *f = fopen(file, "rb");
    if (f == NULL) fail(file, strerror(errno));
    out->capacity = 65536;
    out->size = 0;
    out->data = allocate(file, out->capacity);
    for (;;) {
        if (out->size == out->capacity) {
            out->capacity *= 2;
            unsigned char *grown = realloc(out->data, out->capacity);
            if (grown == NULL) fail(file, "out of memory");
            out->data = grown;
        }
        size_t n = fread(out->data + out->size, 1, out->capacity - out->size, f);
        out->size += n;
        if (n == 0) break;
    }
    if (ferror(f)) fail(file, strerror(errno));
    fclose(f);
}

/* The first chunk names the kind: VP8 lossy, VP8L lossless; under VP8X the animation flag (0x02) makes it an
   animation, otherwise the alpha flag (0x10) a still with alpha. */
static enum kind kind_of(const char *file, const buffer_t *input) {
    const unsigned char *d = input->data;
    if (input->size < 21 || memcmp(d, "RIFF", 4) != 0 || memcmp(d + 8, "WEBP", 4) != 0) fail(file, "not a WebP file");
    if (memcmp(d + 12, "VP8 ", 4) == 0) return KIND_LOSSY;
    if (memcmp(d + 12, "VP8L", 4) == 0) return KIND_LOSSLESS;
    if (memcmp(d + 12, "VP8X", 4) == 0) {
        if (d[20] & 0x02) return KIND_ANIM;
        if (d[20] & 0x10) return KIND_ALPHA;
    }
    return KIND_OTHER;
}

static void free_animation(animation_t *animation) {
    for (int k = 0; k < animation->count; k++) WebPFree(animation->frames[k].pixels);
    free(animation->frames);
    animation->count = 0;
    animation->frames = NULL;
}

/* WebPDecodeRGBA for a still; WebPAnimDecoder (MODE_RGBA, no threads) for an animation, each composited canvas
   copied out. A file libwebp refuses fails the run. */
static void decode(const char *file, const unsigned char *data, size_t size, int animated, animation_t *out) {
    if (!animated) {
        int width, height;
        uint8_t *pixels = WebPDecodeRGBA(data, size, &width, &height);
        if (pixels == NULL) fail(file, "WebPDecodeRGBA failed");
        out->count = 1;
        out->frames = allocate(file, sizeof(image_t));
        out->frames[0] = (image_t){(uint32_t)width, (uint32_t)height, pixels};
        return;
    }
    WebPAnimDecoderOptions options;
    if (!WebPAnimDecoderOptionsInit(&options)) fail(file, "WebPAnimDecoderOptionsInit failed");
    options.color_mode = MODE_RGBA;
    options.use_threads = 0;
    WebPData webp = {data, size};
    WebPAnimDecoder *decoder = WebPAnimDecoderNew(&webp, &options);
    if (decoder == NULL) fail(file, "WebPAnimDecoderNew failed");
    WebPAnimInfo info;
    if (!WebPAnimDecoderGetInfo(decoder, &info)) fail(file, "WebPAnimDecoderGetInfo failed");
    out->count = 0;
    out->frames = allocate(file, sizeof(image_t) * info.frame_count);
    size_t bytes = (size_t)info.canvas_width * info.canvas_height * 4;
    while (WebPAnimDecoderHasMoreFrames(decoder)) {
        uint8_t *canvas;
        int timestamp;
        if (!WebPAnimDecoderGetNext(decoder, &canvas, &timestamp)) fail(file, "WebPAnimDecoderGetNext failed");
        if ((uint32_t)out->count == info.frame_count) fail(file, "more frames than the header counts");
        uint8_t *copy = WebPMalloc(bytes);
        if (copy == NULL) fail(file, "out of memory");
        memcpy(copy, canvas, bytes);
        out->frames[out->count++] = (image_t){info.canvas_width, info.canvas_height, copy};
    }
    WebPAnimDecoderDelete(decoder);
    if (out->count == 0) fail(file, "the file holds no frame");
}

/* WebPEncode with spec Ruling 12's configuration: WebPConfigInit defaults except quality, method and lossless; the
   picture imported with WebPPictureImportRGBA into use_argb = 1. */
static void encode(const char *file, const image_t *image, const WebPConfig *config, WebPMemoryWriter *out) {
    WebPMemoryWriterClear(out);
    WebPPicture picture;
    if (!WebPPictureInit(&picture)) fail(file, "WebPPictureInit failed");
    picture.use_argb = 1;
    picture.width = (int)image->width;
    picture.height = (int)image->height;
    if (!WebPPictureImportRGBA(&picture, image->pixels, (int)image->width * 4)) fail(file, "picture import failed");
    picture.writer = WebPMemoryWrite;
    picture.custom_ptr = out;
    if (!WebPEncode(config, &picture)) fail(file, "WebPEncode failed");
    WebPPictureFree(&picture);
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

/* The same FNV-1a 64 as the managed Checksum, over every frame in order: width and height as 4-byte big-endian, then
   the rows as RGBA 8-bit. */
static uint64_t checksum_add(uint64_t hash, const animation_t *animation) {
    for (int k = 0; k < animation->count; k++) {
        const image_t *image = &animation->frames[k];
        unsigned char size[8];
        for (int i = 0; i < 4; i++) {
            size[i] = (unsigned char)(image->width >> (24 - 8 * i));
            size[4 + i] = (unsigned char)(image->height >> (24 - 8 * i));
        }
        hash = fnv_mix(hash, size, sizeof size);
        hash = fnv_mix(hash, image->pixels, (size_t)image->width * image->height * 4);
    }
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
    static const char *const operations[] = {"decode.lossy", "decode.lossless", "decode.alpha", "decode.anim",
                                             "encode.lossy", "encode.lossless"};
    static const enum kind selects[] = {KIND_LOSSY, KIND_LOSSLESS, KIND_ALPHA, KIND_ANIM, KIND_LOSSLESS, KIND_LOSSLESS};
    const char *operation = argv[1];
    int which = -1;
    for (int i = 0; i < 6; i++)
        if (strcmp(operation, operations[i]) == 0) which = i;
    if (which < 0) usage("unknown operation");
    int encoding = which >= 4;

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

    WebPConfig config;
    if (encoding) {
        int quality, effort, consumed = -1;
        if (sscanf(options, "{\"quality\":%d,\"effort\":%d}%n", &quality, &effort, &consumed) != 2 ||
            consumed != (int)strlen(options))
            usage("an encode row takes the options {\"quality\":<q>,\"effort\":<e>}");
        if (!WebPConfigInit(&config)) fail("webp_bench", "WebPConfigInit failed");
        config.quality = (float)quality;
        config.method = effort;
        config.lossless = which == 5;
        config.exact = 0;
        if (!WebPValidateConfig(&config)) usage("quality must be 0 to 100 and effort 0 to 6");
    } else if (strcmp(options, "{}") != 0) {
        usage("a decode row takes no options");
    }

    int listed = argc - index;
    if (listed == 0) usage("no input files");
    char **files = allocate("webp_bench", sizeof(char *) * (size_t)listed);
    buffer_t *inputs = allocate("webp_bench", sizeof(buffer_t) * (size_t)listed);
    int count = 0;
    for (int i = 0; i < listed; i++) {
        buffer_t input;
        read_file(argv[index + i], &input);
        if (kind_of(argv[index + i], &input) != selects[which]) {
            free(input.data);
            continue;
        }
        files[count] = argv[index + i];
        inputs[count++] = input;
    }
    if (count == 0) usage("no input file of the kind this row reads");
    int animated = selects[which] == KIND_ANIM;

    animation_t *animations = allocate("webp_bench", sizeof(animation_t) * (size_t)count);
    WebPMemoryWriter *outputs = NULL;
    for (int i = 0; i < count; i++) animations[i] = (animation_t){0, NULL};
    if (encoding) {
        outputs = allocate("webp_bench", sizeof(WebPMemoryWriter) * (size_t)count);
        for (int i = 0; i < count; i++) {
            decode(files[i], inputs[i].data, inputs[i].size, 0, &animations[i]);
            WebPMemoryWriterInit(&outputs[i]);
        }
    }

    double *times = allocate("webp_bench", sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < count; i++) {
            if (encoding) {
                encode(files[i], &animations[i].frames[0], &config, &outputs[i]);
            } else {
                /* The previous pass's frames are freed here, so after the last pass each slot holds that pass's own
                   output, which the checksum covers. */
                animation_t animation;
                decode(files[i], inputs[i].data, inputs[i].size, animated, &animation);
                free_animation(&animations[i]);
                animations[i] = animation;
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < count; i++) {
        if (encoding) {
            animation_t written;
            decode(files[i], outputs[i].mem, outputs[i].size, 0, &written);
            hash = checksum_add(hash, &written);
            free_animation(&written);
        } else {
            hash = checksum_add(hash, &animations[i]);
        }
        free_animation(&animations[i]);
    }

    printf("{\"row\":\"webp.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (encoding) {
        printf("[");
        for (int i = 0; i < count; i++) printf("%s%zu", i == 0 ? "" : ",", outputs[i].size);
        printf("]");
    } else {
        printf("null");
    }
    int version = WebPGetDecoderVersion();
    printf(",\"library\":\"libwebp %d.%d.%d (SIMD on); optimized-routines v26.07\"}\n", version >> 16,
           (version >> 8) & 0xff, version & 0xff);
    return 0;
}
