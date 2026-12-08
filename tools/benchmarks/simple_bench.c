#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include <libnsbmp.h>
#include <pam.h>

#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_TGA
#define STBI_NO_STDIO
#include "stb_image.h"

#define STB_IMAGE_WRITE_IMPLEMENTATION
#define STBI_WRITE_NO_STDIO
#include "stb_image_write.h"

#define QOI_IMPLEMENTATION
#define QOI_NO_STDIO
#include "qoi.h"

/* The build line of rows.json gives the four versions from the pins it fetches. */
#define LIBRARY "libnsbmp " LIBNSBMP_VERSION "; stb " STB_COMMIT "; netpbm " NETPBM_RELEASE "; qoi " QOI_COMMIT

#define MESSAGE_SIZE 256
#define BYTES_OPTION "{\"checksum\":\"bytes\"}"

typedef enum { FORMAT_BMP, FORMAT_TGA, FORMAT_PNM, FORMAT_QOI } format_t;

typedef struct {
    unsigned char *data;
    size_t size;
    size_t capacity;
} buffer_t;

/* RGBA 8-bit, top row first. */
typedef struct {
    int width;
    int height;
    unsigned char *pixels;
} image_t;

static const char *const operations[2][4] = {
    {"decode.bmp", "decode.tga", "decode.pnm", "decode.qoi"},
    {"encode.bmp", "encode.tga", "encode.pnm", "encode.qoi"},
};
static const char *const format_names[4] = {"bmp", "tga", "pnm", "qoi"};

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "simple_bench: %s\n", reason);
    fprintf(stderr, "simple_bench: usage: simple_bench <decode|encode>.<bmp|tga|pnm|qoi> --warmup <w> --passes <p> "
                    "--options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "simple_bench: %s: %s\n", file, message);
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
            out->data = realloc(out->data, out->capacity);
            if (out->data == NULL) fail(file, "out of memory");
        }
        size_t got = fread(out->data + out->size, 1, out->capacity - out->size, f);
        out->size += got;
        if (got == 0) break;
    }
    if (ferror(f)) fail(file, "read error");
    fclose(f);
}

/* The managed SimpleInputs.FormatOf: a BMP starts with BM, a QOI with qoif, a raw PPM with P6; a TGA has no signature,
   so it is every other file. */
static format_t format_of(const buffer_t *input) {
    if (input->size >= 4 && memcmp(input->data, "qoif", 4) == 0) return FORMAT_QOI;
    if (input->size >= 2 && memcmp(input->data, "BM", 2) == 0) return FORMAT_BMP;
    if (input->size >= 2 && memcmp(input->data, "P6", 2) == 0) return FORMAT_PNM;
    return FORMAT_TGA;
}

static void append(buffer_t *out, const void *bytes, size_t count) {
    if (out->size + count > out->capacity) {
        size_t capacity = out->capacity == 0 ? 65536 : out->capacity;
        while (capacity < out->size + count) capacity *= 2;
        out->data = realloc(out->data, capacity);
        if (out->data == NULL) fail("simple_bench", "out of memory");
        out->capacity = capacity;
    }
    memcpy(out->data + out->size, bytes, count);
    out->size += count;
}

/* libnsbmp decodes into a bitmap it asks the caller for; the image takes that bitmap's RGBA buffer. */
typedef struct {
    int width;
    int height;
    unsigned char *pixels;
} bitmap_t;

static void *bitmap_create(int width, int height, unsigned int state) {
    (void)state;
    if (width <= 0 || height <= 0) return NULL;
    bitmap_t *bitmap = calloc(1, sizeof *bitmap);
    if (bitmap == NULL) return NULL;
    bitmap->pixels = calloc((size_t)width * (size_t)height, 4);
    if (bitmap->pixels == NULL) {
        free(bitmap);
        return NULL;
    }
    bitmap->width = width;
    bitmap->height = height;
    return bitmap;
}

static void bitmap_destroy(void *handle) {
    bitmap_t *bitmap = handle;
    if (bitmap != NULL) free(bitmap->pixels);
    free(bitmap);
}

static unsigned char *bitmap_buffer(void *handle) {
    return ((bitmap_t *)handle)->pixels;
}

static void decode_bmp(const char *file, const unsigned char *data, size_t size, image_t *out) {
    bmp_bitmap_callback_vt callbacks = {bitmap_create, bitmap_destroy, bitmap_buffer};
    bmp_image bmp;
    bmp_create(&bmp, &callbacks);
    if (bmp_analyse(&bmp, size, (uint8_t *)data) != BMP_OK || bmp.bitmap == NULL) fail(file, "libnsbmp refused the file");
    if (bmp_decode(&bmp) != BMP_OK) fail(file, "libnsbmp stopped inside the pixel data");
    bitmap_t *bitmap = bmp.bitmap;
    out->width = bitmap->width;
    out->height = bitmap->height;
    out->pixels = bitmap->pixels;
    bitmap->pixels = NULL;
    bmp_finalise(&bmp);
}

static void decode_tga(const char *file, const unsigned char *data, size_t size, image_t *out) {
    int channels;
    if (size > INT32_MAX) fail(file, "too large for stb_image");
    out->pixels = stbi_load_from_memory(data, (int)size, &out->width, &out->height, &channels, 4);
    if (out->pixels == NULL) fail(file, stbi_failure_reason());
}

/* libnetpbm reports an error through pm_error, which jumps here once pm_setjmpbuf is set. */
static jmp_buf netpbm_jump;

static void decode_pnm(const char *file, const unsigned char *data, size_t size, image_t *out) {
    FILE *in = fmemopen((void *)data, size, "rb");
    if (in == NULL) fail(file, strerror(errno));
    if (setjmp(netpbm_jump) != 0) fail(file, "libnetpbm refused the file");
    pm_setjmpbuf(&netpbm_jump);
    struct pam pam;
    pnm_readpaminit(in, &pam, PAM_STRUCT_SIZE(tuple_type));
    if (pam.depth != 3 || pam.maxval != 255) fail(file, "not an 8-bit PPM");
    out->width = pam.width;
    out->height = pam.height;
    out->pixels = allocate(file, (size_t)pam.width * (size_t)pam.height * 4);
    tuple *row = pnm_allocpamrow(&pam);
    unsigned char *pixel = out->pixels;
    for (int y = 0; y < pam.height; y++) {
        pnm_readpamrow(&pam, row);
        for (int x = 0; x < pam.width; x++, pixel += 4) {
            pixel[0] = (unsigned char)row[x][0];
            pixel[1] = (unsigned char)row[x][1];
            pixel[2] = (unsigned char)row[x][2];
            pixel[3] = 255;
        }
    }
    pnm_freepamrow(row);
    pm_setjmpbuf(NULL);
    fclose(in);
}

static void decode_qoi(const char *file, const unsigned char *data, size_t size, image_t *out) {
    qoi_desc desc;
    if (size > INT32_MAX) fail(file, "too large for qoi.h");
    out->pixels = qoi_decode(data, (int)size, &desc, 4);
    if (out->pixels == NULL) fail(file, "qoi_decode refused the file");
    out->width = (int)desc.width;
    out->height = (int)desc.height;
}

static void decode(format_t format, const char *file, const unsigned char *data, size_t size, image_t *out) {
    switch (format) {
    case FORMAT_BMP:
        decode_bmp(file, data, size, out);
        break;
    case FORMAT_TGA:
        decode_tga(file, data, size, out);
        break;
    case FORMAT_PNM:
        decode_pnm(file, data, size, out);
        break;
    default:
        decode_qoi(file, data, size, out);
        break;
    }
}

static void stb_append(void *context, void *data, int size) {
    append(context, data, (size_t)size);
}

/* Encodes RGB 8-bit rows, top row first, into out, which keeps its allocation between passes. */
static void encode(format_t format, const char *file, const unsigned char *rgb, int width, int height, buffer_t *out) {
    out->size = 0;
    switch (format) {
    case FORMAT_BMP:
        if (!stbi_write_bmp_to_func(stb_append, out, width, height, 3, rgb)) fail(file, "stb_image_write failed");
        break;
    case FORMAT_TGA:
        stbi_write_tga_with_rle = 1;
        if (!stbi_write_tga_to_func(stb_append, out, width, height, 3, rgb)) fail(file, "stb_image_write failed");
        break;
    case FORMAT_PNM: {
        char *written = NULL;
        size_t size = 0;
        FILE *stream = open_memstream(&written, &size);
        if (stream == NULL) fail(file, strerror(errno));
        if (setjmp(netpbm_jump) != 0) fail(file, "libnetpbm failed to write");
        pm_setjmpbuf(&netpbm_jump);
        struct pam pam;
        memset(&pam, 0, sizeof pam);
        pam.size = sizeof pam;
        pam.len = PAM_STRUCT_SIZE(tuple_type);
        pam.file = stream;
        pam.format = RPPM_FORMAT;
        pam.plainformat = 0;
        pam.width = width;
        pam.height = height;
        pam.depth = 3;
        pam.maxval = 255;
        strcpy(pam.tuple_type, PAM_PPM_TUPLETYPE);
        pnm_writepaminit(&pam);
        tuple *row = pnm_allocpamrow(&pam);
        const unsigned char *pixel = rgb;
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++, pixel += 3) {
                row[x][0] = pixel[0];
                row[x][1] = pixel[1];
                row[x][2] = pixel[2];
            }
            pnm_writepamrow(&pam, row);
        }
        pnm_freepamrow(row);
        pm_setjmpbuf(NULL);
        if (fclose(stream) != 0) fail(file, "libnetpbm failed to write");
        append(out, written, size);
        free(written);
        break;
    }
    default: {
        qoi_desc desc = {(unsigned int)width, (unsigned int)height, 3, QOI_SRGB};
        int size = 0;
        void *written = qoi_encode(rgb, &desc, &size);
        if (written == NULL) fail(file, "qoi_encode failed");
        append(out, written, (size_t)size);
        free(written);
        break;
    }
    }
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

/* The same FNV-1a 64 as the managed Checksum: width and height as 4-byte big-endian, then the rows as RGBA 8-bit. */
static uint64_t checksum_add(uint64_t hash, const image_t *image) {
    unsigned char size[8];
    for (int i = 0; i < 4; i++) {
        size[i] = (unsigned char)((uint32_t)image->width >> (24 - 8 * i));
        size[4 + i] = (unsigned char)((uint32_t)image->height >> (24 - 8 * i));
    }
    hash = fnv_mix(hash, size, sizeof size);
    return fnv_mix(hash, image->pixels, (size_t)image->width * (size_t)image->height * 4);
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
    pm_init("simple_bench", 0);
    if (argc < 2) usage("no operation");
    const char *operation = argv[1];
    int encoding = -1;
    format_t format = FORMAT_BMP;
    for (int e = 0; e < 2; e++) {
        for (int f = 0; f < 4; f++) {
            if (strcmp(operation, operations[e][f]) == 0) {
                encoding = e;
                format = (format_t)f;
            }
        }
    }
    if (encoding < 0) usage("unknown operation");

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
    /* Only encode.qoi compares bytes, so only it takes the option that asks for the byte checksum. */
    int checksum_bytes = encoding && format == FORMAT_QOI && strcmp(options, BYTES_OPTION) == 0;
    if (!checksum_bytes && strcmp(options, "{}") != 0) {
        usage(encoding && format == FORMAT_QOI ? "encode.qoi takes the options {} or " BYTES_OPTION : "this row takes no options");
    }
    int listed = argc - index;
    if (listed == 0) usage("no input files");

    /* The row's own files, in the order given. */
    char **files = allocate("simple_bench", sizeof(char *) * (size_t)listed);
    buffer_t *inputs = allocate("simple_bench", sizeof(buffer_t) * (size_t)listed);
    int count = 0;
    for (int i = 0; i < listed; i++) {
        buffer_t input;
        read_file(argv[index + i], &input);
        if (format_of(&input) != format) {
            free(input.data);
            continue;
        }
        files[count] = argv[index + i];
        inputs[count++] = input;
    }
    if (count == 0) {
        char reason[MESSAGE_SIZE];
        snprintf(reason, sizeof reason, "no %s input", format_names[format]);
        fail("simple_bench", reason);
    }

    image_t *images = allocate("simple_bench", sizeof(image_t) * (size_t)count);
    unsigned char **rgb = NULL;
    buffer_t *outputs = NULL;
    for (int i = 0; i < count; i++) images[i] = (image_t){0, 0, NULL};
    if (encoding) {
        rgb = allocate("simple_bench", sizeof(unsigned char *) * (size_t)count);
        outputs = allocate("simple_bench", sizeof(buffer_t) * (size_t)count);
        for (int i = 0; i < count; i++) {
            decode(format, files[i], inputs[i].data, inputs[i].size, &images[i]);
            size_t pixels = (size_t)images[i].width * (size_t)images[i].height;
            rgb[i] = allocate(files[i], pixels * 3);
            for (size_t p = 0; p < pixels; p++) memcpy(rgb[i] + p * 3, images[i].pixels + p * 4, 3);
            outputs[i] = (buffer_t){NULL, 0, 0};
        }
    }

    double *times = allocate("simple_bench", sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < count; i++) {
            if (encoding) {
                encode(format, files[i], rgb[i], images[i].width, images[i].height, &outputs[i]);
            } else {
                /* The previous pass's pixels are freed here, so after the last pass each slot holds that pass's own
                   output, which the checksum covers. */
                image_t image;
                decode(format, files[i], inputs[i].data, inputs[i].size, &image);
                free(images[i].pixels);
                images[i] = image;
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < count; i++) {
        if (checksum_bytes) {
            hash = fnv_mix(hash, outputs[i].data, outputs[i].size);
        } else if (encoding) {
            image_t written;
            decode(format, files[i], outputs[i].data, outputs[i].size, &written);
            hash = checksum_add(hash, &written);
            free(written.pixels);
        } else {
            hash = checksum_add(hash, &images[i]);
        }
    }

    printf("{\"row\":\"simple.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (encoding) {
        printf("[");
        for (int i = 0; i < count; i++) printf("%s%zu", i == 0 ? "" : ",", outputs[i].size);
        printf("]");
    } else {
        printf("null");
    }
    printf(",\"library\":\"" LIBRARY "\"}\n");
    return 0;
}
