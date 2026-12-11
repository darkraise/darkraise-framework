#define _POSIX_C_SOURCE 199309L

/* nsgif.h uses size_t without including <stddef.h>. */
#include <stddef.h>
#include <errno.h>
#include <gif_lib.h>
#include <nsgif.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#define MESSAGE_SIZE 256
#define LIBNSGIF_VERSION "1.0.0"

typedef struct {
    unsigned char *data;
    size_t size;
    size_t capacity;
} buffer_t;

/* One composited frame, RGBA 8-bit. */
typedef struct {
    uint32_t width;
    uint32_t height;
    unsigned char *pixels;
} image_t;

/* Every frame of one file, with its delays in centiseconds. */
typedef struct {
    int count;
    image_t *frames;
    uint32_t *delays;
} animation_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "gif_bench: %s\n", reason);
    fprintf(stderr, "gif_bench: usage: gif_bench <decode|encode> --warmup <w> --passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "gif_bench: %s: %s\n", file, message);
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

/* libnsgif's canvas: one bitmap per gif, every frame composited into it. */
typedef struct {
    uint32_t width;
    uint32_t height;
    unsigned char *pixels;
} bitmap_t;

static nsgif_bitmap_t *bitmap_create(int width, int height) {
    bitmap_t *b = calloc(1, sizeof *b);
    if (b == NULL) return NULL;
    b->pixels = calloc((size_t)width * (size_t)height, 4);
    if (b->pixels == NULL) {
        free(b);
        return NULL;
    }
    b->width = (uint32_t)width;
    b->height = (uint32_t)height;
    return b;
}

static void bitmap_destroy(nsgif_bitmap_t *handle) {
    bitmap_t *b = handle;
    free(b->pixels);
    free(b);
}

static uint8_t *bitmap_buffer(nsgif_bitmap_t *handle) {
    return ((bitmap_t *)handle)->pixels;
}

static void free_animation(animation_t *animation) {
    for (int k = 0; k < animation->count; k++) free(animation->frames[k].pixels);
    free(animation->frames);
    free(animation->delays);
    animation->count = 0;
    animation->frames = NULL;
    animation->delays = NULL;
}

/* Decodes every frame with libnsgif, each copied out of the canvas after it is composited (the managed row delivers
   one buffer per frame too). A file libnsgif refuses, or a frame it fails to decode, fails the run. */
static void decode(const char *file, const unsigned char *data, size_t size, animation_t *out) {
    static const nsgif_bitmap_cb_vt vt = {
        .create = bitmap_create,
        .destroy = bitmap_destroy,
        .get_buffer = bitmap_buffer,
    };
    nsgif_t *gif;
    nsgif_error error = nsgif_create(&vt, NSGIF_BITMAP_FMT_R8G8B8A8, &gif);
    if (error != NSGIF_OK) fail(file, nsgif_strerror(error));
    nsgif_error scanned = nsgif_data_scan(gif, size, data);
    nsgif_data_complete(gif);
    if (scanned != NSGIF_OK) fail(file, nsgif_strerror(scanned));
    const nsgif_info_t *info = nsgif_get_info(gif);
    if (info->frame_count == 0) fail(file, "the file holds no frame");
    out->count = (int)info->frame_count;
    out->frames = allocate(file, sizeof(image_t) * info->frame_count);
    out->delays = allocate(file, sizeof(uint32_t) * info->frame_count);
    for (uint32_t k = 0; k < info->frame_count; k++) {
        nsgif_bitmap_t *canvas = NULL;
        error = nsgif_frame_decode(gif, k, &canvas);
        if (error != NSGIF_OK) fail(file, nsgif_strerror(error));
        const bitmap_t *b = canvas;
        size_t bytes = (size_t)b->width * b->height * 4;
        out->frames[k] = (image_t){b->width, b->height, allocate(file, bytes)};
        memcpy(out->frames[k].pixels, b->pixels, bytes);
        out->delays[k] = nsgif_get_frame_info(gif, k)->delay;
    }
    nsgif_destroy(gif);
}

static int on_write(GifFileType *gif, const GifByteType *bytes, int count) {
    buffer_t *out = gif->UserData;
    size_t needed = (size_t)count;
    if (needed > out->capacity - out->size) {
        size_t capacity = out->capacity == 0 ? 1048576 : out->capacity;
        while (needed > capacity - out->size) capacity *= 2;
        unsigned char *grown = realloc(out->data, capacity);
        if (grown == NULL) return 0;
        out->data = grown;
        out->capacity = capacity;
    }
    memcpy(out->data + out->size, bytes, needed);
    out->size += needed;
    return count;
}

/* An open-addressed map from 0xRRGGBB to a table index; 512 slots for at most 256 colours. */
#define SLOTS 512

static int lookup(uint32_t *keys, int *values, uint32_t key) {
    uint32_t slot = (key * UINT32_C(2654435761)) >> 23;
    while (keys[slot] != 0 && keys[slot] != key + 1) slot = (slot + 1) & (SLOTS - 1);
    return keys[slot] == 0 ? -(int)slot - 1 : values[slot];
}

/* Builds one frame's exact table and indices; a pixel with alpha below 128 is the transparent index, which every
   frame of an animation with a transparent pixel reserves, so each frame clears to transparent under disposal 2. */
static void index_frame(const char *file, const image_t *image, int transparent, SavedImage *saved, int *transparent_index) {
    uint32_t keys[SLOTS];
    int values[SLOTS];
    GifColorType colours[256];
    memset(keys, 0, sizeof keys);
    int count = 0;
    size_t pixels = (size_t)image->width * image->height;
    GifByteType *raster = allocate(file, pixels);
    *transparent_index = -1;
    for (size_t i = 0; i < pixels; i++) {
        const unsigned char *p = image->pixels + i * 4;
        if (p[3] < 128) {
            if (*transparent_index < 0) {
                if (count == 256) fail(file, "a frame has more than 255 colours and a transparent pixel");
                *transparent_index = count++;
            }
            raster[i] = (GifByteType)*transparent_index;
            continue;
        }
        uint32_t key = (uint32_t)p[0] << 16 | (uint32_t)p[1] << 8 | p[2];
        int found = lookup(keys, values, key);
        if (found < 0) {
            if (count == 256) fail(file, "a frame has more than 256 colours");
            int slot = -found - 1;
            keys[slot] = key + 1;
            values[slot] = count;
            colours[count] = (GifColorType){p[0], p[1], p[2]};
            found = count++;
        }
        raster[i] = (GifByteType)found;
    }
    if (transparent && *transparent_index < 0) {
        if (count == 256) fail(file, "a frame has 256 colours and its animation a transparent pixel");
        *transparent_index = count++;
    }
    int size = 2;
    while (size < count) size *= 2;
    for (int i = count; i < size; i++) colours[i] = (GifColorType){0, 0, 0};
    saved->ImageDesc = (GifImageDesc){0, 0, (GifWord)image->width, (GifWord)image->height, false, NULL};
    saved->ImageDesc.ColorMap = GifMakeMapObject(size, colours);
    if (saved->ImageDesc.ColorMap == NULL) fail(file, "out of memory");
    saved->RasterBits = raster;
}

/* giflib's EGifSpew of every frame, full screen with its exact table: disposal 2 and a transparent index on every
   frame when any frame has a transparent pixel, otherwise no disposal. */
static void encode(const char *file, const animation_t *animation, buffer_t *out) {
    out->size = 0;
    int error = 0;
    GifFileType *gif = EGifOpen(out, on_write, &error);
    if (gif == NULL) fail(file, GifErrorString(error));
    const image_t *first = &animation->frames[0];
    gif->SWidth = (GifWord)first->width;
    gif->SHeight = (GifWord)first->height;
    gif->SColorResolution = 8;
    gif->SBackGroundColor = 0;
    gif->SColorMap = NULL;
    int transparent = 0;
    for (int k = 0; k < animation->count && !transparent; k++) {
        const image_t *image = &animation->frames[k];
        for (size_t i = 0; i < (size_t)image->width * image->height; i++) {
            if (image->pixels[i * 4 + 3] < 128) {
                transparent = 1;
                break;
            }
        }
    }
    for (int k = 0; k < animation->count; k++) {
        SavedImage *saved = GifMakeSavedImage(gif, NULL);
        if (saved == NULL) fail(file, "out of memory");
        int transparent_index;
        index_frame(file, &animation->frames[k], transparent, saved, &transparent_index);
        if (animation->count > 1 || transparent_index >= 0) {
            GraphicsControlBlock control = {transparent ? DISPOSE_BACKGROUND : DISPOSAL_UNSPECIFIED, false,
                                            (int)animation->delays[k], transparent_index};
            if (EGifGCBToSavedExtension(&control, gif, k) == GIF_ERROR) fail(file, "cannot add a graphic control block");
        }
    }
    if (EGifSpew(gif) == GIF_ERROR) fail(file, GifErrorString(gif->Error));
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
    const char *operation = argv[1];
    int encoding;
    if (strcmp(operation, "decode") == 0)
        encoding = 0;
    else if (strcmp(operation, "encode") == 0)
        encoding = 1;
    else
        usage("unknown operation");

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
    if (strcmp(options, "{}") != 0) usage("this row takes no options");
    int count = argc - index;
    if (count == 0) usage("no input files");
    char **files = argv + index;

    buffer_t *inputs = allocate("gif_bench", sizeof(buffer_t) * (size_t)count);
    for (int i = 0; i < count; i++) read_file(files[i], &inputs[i]);

    animation_t *animations = allocate("gif_bench", sizeof(animation_t) * (size_t)count);
    buffer_t *outputs = NULL;
    for (int i = 0; i < count; i++) animations[i] = (animation_t){0, NULL, NULL};
    if (encoding) {
        outputs = allocate("gif_bench", sizeof(buffer_t) * (size_t)count);
        for (int i = 0; i < count; i++) {
            decode(files[i], inputs[i].data, inputs[i].size, &animations[i]);
            outputs[i] = (buffer_t){NULL, 0, 0};
        }
    }

    double *times = allocate("gif_bench", sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < count; i++) {
            if (encoding) {
                encode(files[i], &animations[i], &outputs[i]);
            } else {
                /* The previous pass's frames are freed here, so after the last pass each slot holds that pass's own
                   output, which the checksum covers. */
                animation_t animation;
                decode(files[i], inputs[i].data, inputs[i].size, &animation);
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
            decode(files[i], outputs[i].data, outputs[i].size, &written);
            hash = checksum_add(hash, &written);
            free_animation(&written);
        } else {
            hash = checksum_add(hash, &animations[i]);
        }
        free_animation(&animations[i]);
    }

    printf("{\"row\":\"gif.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (encoding) {
        printf("[");
        for (int i = 0; i < count; i++) printf("%s%zu", i == 0 ? "" : ",", outputs[i].size);
        printf("]");
    } else {
        printf("null");
    }
    printf(",\"library\":\"libnsgif " LIBNSGIF_VERSION "; giflib %d.%d.%d\"}\n", GIFLIB_MAJOR, GIFLIB_MINOR, GIFLIB_RELEASE);
    return 0;
}
