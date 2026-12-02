#define _POSIX_C_SOURCE 199309L

#include <errno.h>
#include <png.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <zlib.h>

#define MESSAGE_SIZE 256
#define BUFFER_SIZE 1048576

typedef struct {
    unsigned char *data;
    size_t size;
    size_t capacity;
} buffer_t;

typedef struct {
    const unsigned char *data;
    size_t size;
    size_t position;
} reader_t;

typedef struct {
    png_uint_32 width;
    png_uint_32 height;
    int channels;
    unsigned char *pixels;
} image_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "png_bench: %s\n", reason);
    fprintf(stderr, "png_bench: usage: png_bench <decode|encode> --warmup <w> --passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "png_bench: %s: %s\n", file, message);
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

static void on_error(png_structp png, png_const_charp message) {
    char *destination = png_get_error_ptr(png);
    snprintf(destination, MESSAGE_SIZE, "%s", message);
    png_longjmp(png, 1);
}

/* Set during the timed passes, where a stderr write would be timed: their warnings are counted and the last one is
   printed after the loop. */
static int quiet_warnings = 0;
static long quiet_count = 0;
static char quiet_last[MESSAGE_SIZE];

static void on_warning(png_structp png, png_const_charp message) {
    (void)png;
    if (quiet_warnings) {
        quiet_count++;
        snprintf(quiet_last, MESSAGE_SIZE, "%s", message);
        return;
    }
    fprintf(stderr, "libpng warning: %s\n", message);
}

static void on_read(png_structp png, png_bytep out, size_t count) {
    reader_t *reader = png_get_io_ptr(png);
    if (count > reader->size - reader->position) png_error(png, "unexpected end of data");
    memcpy(out, reader->data + reader->position, count);
    reader->position += count;
}

static void on_write(png_structp png, png_bytep data, size_t count) {
    buffer_t *out = png_get_io_ptr(png);
    if (count > out->capacity - out->size) {
        size_t capacity = out->capacity == 0 ? BUFFER_SIZE : out->capacity;
        while (count > capacity - out->size) capacity *= 2;
        unsigned char *grown = realloc(out->data, capacity);
        if (grown == NULL) png_error(png, "out of memory");
        out->data = grown;
        out->capacity = capacity;
    }
    memcpy(out->data + out->size, data, count);
    out->size += count;
}

static void on_flush(png_structp png) {
    (void)png;
}

/* Runs after setjmp, so the caller keeps no local that changes between setjmp and a longjmp. */
static void decode_body(png_structp png, png_infop info, reader_t *reader, int rgba, int refuse, image_t *image,
                        const char *file) {
    png_set_read_fn(png, reader, on_read);
    png_read_info(png, info);
    int depth = png_get_bit_depth(png, info);
    int type = png_get_color_type(png, info);
    if (depth > 8) fail(file, "only 8-bit samples are supported");
    /* The timed decode applies no transforms while the managed decode expands, so the two would time unequal work. */
    if (refuse) {
        if (type == PNG_COLOR_TYPE_PALETTE) fail(file, "a palette input needs an expansion the timed decode skips");
        if (depth < 8) fail(file, "a bit depth below 8 needs an expansion the timed decode skips");
        if (png_get_valid(png, info, PNG_INFO_tRNS) != 0) fail(file, "a tRNS chunk needs an expansion the timed decode skips");
    }
    if (rgba) {
        int has_trns = png_get_valid(png, info, PNG_INFO_tRNS) != 0;
        png_set_expand(png);
        if ((type & PNG_COLOR_MASK_COLOR) == 0) png_set_gray_to_rgb(png);
        if ((type & PNG_COLOR_MASK_ALPHA) == 0 && !has_trns) png_set_add_alpha(png, 0xFF, PNG_FILLER_AFTER);
    }
    png_set_interlace_handling(png);
    png_read_update_info(png, info);
    png_uint_32 width = png_get_image_width(png, info);
    png_uint_32 height = png_get_image_height(png, info);
    size_t row_bytes = png_get_rowbytes(png, info);
    int channels = png_get_channels(png, info);
    if (rgba && (channels != 4 || row_bytes != (size_t)width * 4)) fail(file, "the RGBA decode did not produce RGBA 8-bit");
    if (row_bytes != (size_t)width * (size_t)channels) fail(file, "the decode did not produce 8-bit samples");
    unsigned char *pixels = allocate(file, row_bytes * height);
    png_bytep *rows = allocate(file, sizeof(png_bytep) * height);
    for (png_uint_32 y = 0; y < height; y++) rows[y] = pixels + (size_t)y * row_bytes;
    png_read_image(png, rows);
    png_read_end(png, NULL);
    free(rows);
    image->width = width;
    image->height = height;
    image->channels = channels;
    image->pixels = pixels;
}

/* rgba 0: libpng's own output, no transforms (the timed decode); rgba 1: RGBA 8-bit (the encode row's input and the
   decode of its output).
   refuse 1: fail on an input whose timed decode would skip an expansion the managed decode does. */
static void decode(const char *file, const unsigned char *data, size_t size, int rgba, int refuse, image_t *image) {
    /* Static, not a local: on_error writes it after setjmp, and a changed non-volatile local is indeterminate after
       the longjmp. */
    static char message[MESSAGE_SIZE];
    snprintf(message, sizeof message, "libpng error");
    reader_t reader = {data, size, 0};
    png_structp png = png_create_read_struct(PNG_LIBPNG_VER_STRING, message, on_error, on_warning);
    if (png == NULL) fail(file, "cannot create the libpng read struct");
    png_infop info = png_create_info_struct(png);
    if (info == NULL) fail(file, "cannot create the libpng info struct");
    if (setjmp(png_jmpbuf(png))) fail(file, message);
    decode_body(png, info, &reader, rgba, refuse, image, file);
    png_destroy_read_struct(&png, &info, NULL);
}

static void encode_body(png_structp png, png_infop info, const image_t *image, buffer_t *out) {
    png_set_write_fn(png, out, on_write, on_flush);
    png_set_compression_level(png, Z_DEFAULT_COMPRESSION);
    png_set_compression_strategy(png, Z_DEFAULT_STRATEGY);
    png_set_compression_window_bits(png, 15);
    png_set_compression_mem_level(png, 8);
    png_set_compression_buffer_size(png, 1048576);
    png_set_filter(png, 0, PNG_ALL_FILTERS);
    png_set_IHDR(png, info, image->width, image->height, 8, PNG_COLOR_TYPE_RGB_ALPHA, PNG_INTERLACE_NONE,
                 PNG_COMPRESSION_TYPE_DEFAULT, PNG_FILTER_TYPE_DEFAULT);
    png_write_info(png, info);
    size_t row_bytes = (size_t)image->width * 4;
    png_uint_32 y = 0;
#ifdef PNG_BENCH_CORRUPT_ENCODE
    /* Test-only: an encode whose output differs from its input must change the checksum. */
    if (image->height > 0 && row_bytes > 0) {
        unsigned char *altered = allocate("png_bench", row_bytes);
        memcpy(altered, image->pixels, row_bytes);
        altered[0] ^= 0xFF;
        png_write_row(png, altered);
        free(altered);
        y = 1;
    }
#endif
    for (; y < image->height; y++) png_write_row(png, image->pixels + (size_t)y * row_bytes);
    png_write_end(png, NULL);
}

static void encode(const char *file, const image_t *image, buffer_t *out) {
    static char message[MESSAGE_SIZE];
    snprintf(message, sizeof message, "libpng error");
    out->size = 0;
    png_structp png = png_create_write_struct(PNG_LIBPNG_VER_STRING, message, on_error, on_warning);
    if (png == NULL) fail(file, "cannot create the libpng write struct");
    png_infop info = png_create_info_struct(png);
    if (info == NULL) fail(file, "cannot create the libpng info struct");
    if (setjmp(png_jmpbuf(png))) fail(file, message);
    encode_body(png, info, image, out);
    png_destroy_write_struct(&png, &info);
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

/* The same FNV-1a 64 as the managed Checksum: width and height as 4-byte big-endian, then the rows as RGBA 8-bit.
   Grey and grey-alpha pixels expand as png_set_gray_to_rgb does and a missing alpha is 0xFF, as png_set_add_alpha
   gives; the decode refuses the palette, sub-8-bit and tRNS inputs that would need more. */
static uint64_t checksum_add(uint64_t hash, const image_t *image) {
    unsigned char size[8];
    for (int i = 0; i < 4; i++) {
        size[i] = (unsigned char)(image->width >> (24 - 8 * i));
        size[4 + i] = (unsigned char)(image->height >> (24 - 8 * i));
    }
    hash = fnv_mix(hash, size, sizeof size);
    size_t count = (size_t)image->width * image->height;
    for (size_t i = 0; i < count; i++) {
        const unsigned char *p = image->pixels + i * (size_t)image->channels;
        unsigned char rgba[4];
        switch (image->channels) {
        case 1: rgba[0] = rgba[1] = rgba[2] = p[0]; rgba[3] = 0xFF; break;
        case 2: rgba[0] = rgba[1] = rgba[2] = p[0]; rgba[3] = p[1]; break;
        case 3: rgba[0] = p[0]; rgba[1] = p[1]; rgba[2] = p[2]; rgba[3] = 0xFF; break;
        default: memcpy(rgba, p, 4); break;
        }
        hash = fnv_mix(hash, rgba, sizeof rgba);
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

    buffer_t *inputs = allocate("png_bench", sizeof(buffer_t) * (size_t)count);
    for (int i = 0; i < count; i++) read_file(files[i], &inputs[i]);

    image_t *images = NULL;
    buffer_t *outputs = NULL;
    image_t *decoded = NULL;
    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    if (encoding) {
        images = allocate("png_bench", sizeof(image_t) * (size_t)count);
        outputs = allocate("png_bench", sizeof(buffer_t) * (size_t)count);
        for (int i = 0; i < count; i++) {
            decode(files[i], inputs[i].data, inputs[i].size, 1, 0, &images[i]);
            outputs[i] = (buffer_t){NULL, 0, 0};
        }
    } else {
        decoded = allocate("png_bench", sizeof(image_t) * (size_t)count);
        for (int i = 0; i < count; i++) {
            decode(files[i], inputs[i].data, inputs[i].size, 0, 1, &decoded[i]);
            free(decoded[i].pixels);
            decoded[i].pixels = NULL;
        }
    }

    double *times = allocate("png_bench", sizeof(double) * (size_t)passes);
    quiet_warnings = 1;
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < count; i++) {
            if (encoding) {
                encode(files[i], &images[i], &outputs[i]);
            } else {
                /* The previous pass's image is freed here, so after the last pass each slot holds that pass's own
                   output, which the checksum covers. */
                image_t image;
                decode(files[i], inputs[i].data, inputs[i].size, 0, 0, &image);
                free(decoded[i].pixels);
                decoded[i] = image;
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }
    quiet_warnings = 0;
    if (quiet_count > 0) fprintf(stderr, "libpng warning: %s (%ld during the timed passes)\n", quiet_last, quiet_count);

    for (int i = 0; i < count; i++) {
        if (encoding) {
            image_t image;
            decode(files[i], outputs[i].data, outputs[i].size, 1, 0, &image);
            hash = checksum_add(hash, &image);
            free(image.pixels);
        } else {
            hash = checksum_add(hash, &decoded[i]);
            free(decoded[i].pixels);
        }
    }

    printf("{\"row\":\"png.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (encoding) {
        printf("[");
        for (int i = 0; i < count; i++) printf("%s%zu", i == 0 ? "" : ",", outputs[i].size);
        printf("]");
    } else {
        printf("null");
    }
    printf(",\"library\":\"libpng %s\",\"zlib\":\"%s\"", png_get_libpng_ver(NULL), zlibVersion());
    if (encoding) {
        printf(",\"settings\":{\"deflate\":{\"level\":%d,\"strategy\":%d,\"windowBits\":15,\"memLevel\":8,\"bufferSize\":%d}}",
               Z_DEFAULT_COMPRESSION, Z_DEFAULT_STRATEGY, BUFFER_SIZE);
    }
    printf("}\n");
    return 0;
}
