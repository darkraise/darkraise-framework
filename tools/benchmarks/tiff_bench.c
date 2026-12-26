/* The native side of the tiff.* bench rows: libtiff at the pin of tests/assets/verification/conformance/tiff/source.json,
   built by its own cmake in Release without the other codecs' libraries.

   tiff_bench <decode.lzw|decode.onebit> --warmup <w> --passes <p> --options <json> <file>...

   Reads the first `photos` PNG inputs (RGB 8-bit, in the order given) with stb_image and writes each as a TIFF file in memory
   before the timing: with LZW and the horizontal predictor in strips of 64 rows, or as one uncompressed strip of one-bit
   rows, a pixel white where its green is at least 128. Each pass decodes every one of them to RGBA 8-bit with
   TIFFReadRGBAImageOriented. The checksum is FNV-1a 64 over each decoded picture's width and height (32-bit big-endian) and
   pixels, in order. --options must be the exact text rows.json gives the row. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include <tiffio.h>
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

#define MESSAGE_SIZE 256
#define STRIP_ROWS 64

typedef struct {
    const char *operation;
    const char *options;
    int onebit;
    int photos;
} row_t;

static const row_t rows[] = {{"decode.lzw", "{\"photos\":8}", 0, 8}, {"decode.onebit", "{\"photos\":8}", 1, 8}};

typedef struct {
    const char *file;
    unsigned char *pixels;
    int width, height;
    unsigned char *data;
    size_t size, capacity, position;
    uint32_t *decoded;
} photo_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "tiff_bench: %s\n", reason);
    fprintf(stderr, "tiff_bench: usage: tiff_bench <decode.lzw|decode.onebit> --warmup <w> --passes <p> --options <json> "
                    "<file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "tiff_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static tmsize_t read_memory(thandle_t handle, void *buffer, tmsize_t count) {
    photo_t *photo = handle;
    size_t left = photo->position < photo->size ? photo->size - photo->position : 0;
    size_t taken = (size_t)count < left ? (size_t)count : left;
    memcpy(buffer, photo->data + photo->position, taken);
    photo->position += taken;
    return (tmsize_t)taken;
}

static tmsize_t write_memory(thandle_t handle, void *buffer, tmsize_t count) {
    photo_t *photo = handle;
    size_t end = photo->position + (size_t)count;
    if (end > photo->capacity) {
        photo->capacity = end * 2;
        photo->data = realloc(photo->data, photo->capacity);
        if (photo->data == NULL) fail(photo->file, "out of memory");
    }
    if (photo->position > photo->size) memset(photo->data + photo->size, 0, photo->position - photo->size);
    memcpy(photo->data + photo->position, buffer, (size_t)count);
    photo->position = end;
    if (end > photo->size) photo->size = end;
    return count;
}

static toff_t seek_memory(thandle_t handle, toff_t offset, int whence) {
    photo_t *photo = handle;
    photo->position = (size_t)offset + (whence == SEEK_CUR ? photo->position : whence == SEEK_END ? photo->size : 0);
    return photo->position;
}

static int close_memory(thandle_t handle) {
    (void)handle;
    return 0;
}

static toff_t size_memory(thandle_t handle) { return ((photo_t *)handle)->size; }

static int map_memory(thandle_t handle, void **base, toff_t *size) {
    photo_t *photo = handle;
    *base = photo->data;
    *size = photo->size;
    return 1;
}

static void unmap_memory(thandle_t handle, void *base, toff_t size) {
    (void)handle;
    (void)base;
    (void)size;
}

static TIFF *open_memory(photo_t *photo, const char *mode) {
    photo->position = 0;
    TIFF *tiff = TIFFClientOpen(photo->file, mode, photo, read_memory, write_memory, seek_memory, close_memory, size_memory,
                                map_memory, unmap_memory);
    if (tiff == NULL) fail(photo->file, "cannot open the TIFF file");
    return tiff;
}

static void encode(const row_t *row, photo_t *photo) {
    TIFF *tiff = open_memory(photo, "wm");
    const size_t stride = row->onebit ? ((size_t)photo->width + 7) / 8 : (size_t)photo->width * 3;
    TIFFSetField(tiff, TIFFTAG_IMAGEWIDTH, (uint32_t)photo->width);
    TIFFSetField(tiff, TIFFTAG_IMAGELENGTH, (uint32_t)photo->height);
    TIFFSetField(tiff, TIFFTAG_BITSPERSAMPLE, row->onebit ? 1 : 8);
    TIFFSetField(tiff, TIFFTAG_SAMPLESPERPIXEL, row->onebit ? 1 : 3);
    TIFFSetField(tiff, TIFFTAG_PLANARCONFIG, PLANARCONFIG_CONTIG);
    TIFFSetField(tiff, TIFFTAG_PHOTOMETRIC, row->onebit ? PHOTOMETRIC_MINISBLACK : PHOTOMETRIC_RGB);
    TIFFSetField(tiff, TIFFTAG_COMPRESSION, row->onebit ? COMPRESSION_NONE : COMPRESSION_LZW);
    if (!row->onebit) TIFFSetField(tiff, TIFFTAG_PREDICTOR, PREDICTOR_HORIZONTAL);
    TIFFSetField(tiff, TIFFTAG_ROWSPERSTRIP, (uint32_t)(row->onebit ? photo->height : STRIP_ROWS));
    unsigned char *line = allocate(photo->file, stride);
    for (int y = 0; y < photo->height; y++) {
        const unsigned char *source = photo->pixels + (size_t)y * (size_t)photo->width * 3;
        if (row->onebit) {
            memset(line, 0, stride);
            for (int x = 0; x < photo->width; x++) {
                if (source[x * 3 + 1] >= 128) line[x / 8] |= (unsigned char)(0x80 >> (x % 8));
            }
        } else {
            memcpy(line, source, stride);
        }
        if (TIFFWriteScanline(tiff, line, (uint32_t)y, 0) != 1) fail(photo->file, "the encode failed");
    }
    free(line);
    TIFFClose(tiff);
}

static void decode(photo_t *photo) {
    TIFF *tiff = open_memory(photo, "r");
    free(photo->decoded);
    photo->decoded = allocate(photo->file, (size_t)photo->width * (size_t)photo->height * sizeof(uint32_t));
    if (!TIFFReadRGBAImageOriented(tiff, (uint32_t)photo->width, (uint32_t)photo->height, photo->decoded,
                                   ORIENTATION_TOPLEFT, 1)) {
        fail(photo->file, "the decode failed");
    }
    TIFFClose(tiff);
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
        memset(photo, 0, sizeof *photo);
        photo->file = argv[index + i];
        photo->pixels = stbi_load(photo->file, &photo->width, &photo->height, &channels, 3);
        if (photo->pixels == NULL) fail(photo->file, stbi_failure_reason());
        if (channels != 3 || stbi_is_16_bit(photo->file)) fail(photo->file, "not an RGB 8-bit PNG");
        encode(row, photo);
    }

    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < row->photos; i++) decode(&photos[i]);
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < row->photos; i++) {
        const photo_t *photo = &photos[i];
        unsigned char size[8];
        for (int k = 0; k < 4; k++) {
            size[k] = (unsigned char)((uint32_t)photo->width >> (24 - 8 * k));
            size[4 + k] = (unsigned char)((uint32_t)photo->height >> (24 - 8 * k));
        }
        hash = fnv_mix(hash, size, sizeof size);
        hash = fnv_mix(hash, (const unsigned char *)photo->decoded, (size_t)photo->width * (size_t)photo->height * 4);
    }
    printf("{\"row\":\"tiff.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":null,\"library\":\"libtiff 4.7.1\",\"settings\":{\"threads\":1}}\n",
           (unsigned long long)hash);
    return 0;
}
