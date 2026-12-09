/* The native side of the resample.* bench rows: stb_image_resize2.h at the pin of conformance/resample's source.json.

   resample_bench <operation> --warmup <w> --passes <p> --options <json> <file>...

   Each operation resizes the one PAM input of its source size (RGB_ALPHA, MAXVAL 255) to its target size, once per
   pass, into one output buffer, edges clamped as in the conformance tool. Straight alpha goes through STBIR_RGBA,
   which premultiplies internally as the managed resampler does; linear light is the header's own 8-bit sRGB type
   with linear alpha. Lanczos3 goes through the filter callbacks (the header has no Lanczos filter), Bicubic is
   Catmull-Rom and Mitchell the header's Mitchell, the conformance tool's mapping. The checksum is FNV-1a 64 over the
   output buffer's bytes after the last pass. --options must be the exact text rows.json gives the row. The build
   line defines STB_VERSION and STB_COMMIT from the pin it fetches. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#define STB_IMAGE_RESIZE_IMPLEMENTATION
#include "stb_image_resize2.h"

#define MESSAGE_SIZE 256
#define PI 3.14159265358979323846

typedef struct {
    const char *operation;
    const char *options;
    const char *filter;
    int linear;
    int source_width, source_height, target_width, target_height;
} row_t;

static const row_t rows[] = {
    {"lanczos3.down",
     "{\"filter\":\"Lanczos3\",\"format\":\"Rgba8\",\"source\":\"4000x3000\",\"target\":\"800x600\",\"linearLight\":false}",
     "lanczos3", 0, 4000, 3000, 800, 600},
    {"bicubic.down.linear",
     "{\"filter\":\"Bicubic\",\"format\":\"Rgba8\",\"source\":\"4000x3000\",\"target\":\"800x600\",\"linearLight\":true}",
     "bicubic", 1, 4000, 3000, 800, 600},
    {"mitchell.up",
     "{\"filter\":\"Mitchell\",\"format\":\"Rgba8\",\"source\":\"800x600\",\"target\":\"2000x1500\",\"linearLight\":false}",
     "mitchell", 0, 800, 600, 2000, 1500},
};

typedef struct {
    unsigned char *data;
    size_t size;
} buffer_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "resample_bench: %s\n", reason);
    fprintf(stderr, "resample_bench: usage: resample_bench <lanczos3.down|bicubic.down.linear|mitchell.up> --warmup <w> "
                    "--passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "resample_bench: %s: %s\n", file, message);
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
    size_t capacity = 65536;
    out->size = 0;
    out->data = allocate(file, capacity);
    for (;;) {
        if (out->size == capacity) {
            capacity *= 2;
            out->data = realloc(out->data, capacity);
            if (out->data == NULL) fail(file, "out of memory");
        }
        size_t got = fread(out->data + out->size, 1, capacity - out->size, f);
        out->size += got;
        if (got == 0) break;
    }
    if (ferror(f)) fail(file, "read error");
    fclose(f);
}

/* The PAM header's fields; returns the offset of the samples, or 0 when the file is not a PAM. */
static size_t pam_header(const char *file, const buffer_t *input, long *width, long *height, long *depth, long *maxval,
                         char *tupltype, size_t tupltype_size) {
    static const char end[] = "ENDHDR\n";
    if (input->size < 3 || memcmp(input->data, "P7\n", 3) != 0) return 0;
    *width = *height = *depth = *maxval = -1;
    tupltype[0] = '\0';
    size_t at = 3;
    while (at < input->size) {
        const unsigned char *line = input->data + at;
        const unsigned char *newline = memchr(line, '\n', input->size - at);
        if (newline == NULL) fail(file, "a PAM header line has no end");
        size_t length = (size_t)(newline - line);
        at += length + 1;
        if (length + 1 == sizeof end - 1 && memcmp(line, end, sizeof end - 1) == 0) return at;
        char text[MESSAGE_SIZE];
        if (length >= sizeof text) fail(file, "a PAM header line is too long");
        memcpy(text, line, length);
        text[length] = '\0';
        char *space = strchr(text, ' ');
        if (space == NULL) continue;
        *space = '\0';
        const char *value = space + 1;
        if (strcmp(text, "TUPLTYPE") == 0) {
            snprintf(tupltype, tupltype_size, "%s", value);
            continue;
        }
        long *field = strcmp(text, "WIDTH") == 0    ? width
                      : strcmp(text, "HEIGHT") == 0 ? height
                      : strcmp(text, "DEPTH") == 0  ? depth
                      : strcmp(text, "MAXVAL") == 0 ? maxval
                                                    : NULL;
        if (field != NULL) *field = strtol(value, NULL, 10);
    }
    fail(file, "a PAM input has no ENDHDR line");
}

static float lanczos3_kernel(float x, float scale, void *user_data) {
    (void)scale;
    (void)user_data;
    double t = fabs((double)x);
    if (t >= 3.0) return 0.0f;
    double a = t == 0.0 ? 1.0 : sin(PI * t) / (PI * t);
    double b = t == 0.0 ? 1.0 : sin(PI * t / 3.0) / (PI * t / 3.0);
    return (float)(a * b);
}

static float lanczos3_support(float scale, void *user_data) {
    (void)scale;
    (void)user_data;
    return 3.0f;
}

static void resize(const row_t *row, const unsigned char *in, unsigned char *out) {
    STBIR_RESIZE job;
    stbir_resize_init(&job, in, row->source_width, row->source_height, 0, out, row->target_width, row->target_height, 0,
                      STBIR_RGBA, row->linear ? STBIR_TYPE_UINT8_SRGB_ALPHA : STBIR_TYPE_UINT8);
    stbir_set_edgemodes(&job, STBIR_EDGE_CLAMP, STBIR_EDGE_CLAMP);
    if (strcmp(row->filter, "lanczos3") == 0) {
        stbir_set_filter_callbacks(&job, lanczos3_kernel, lanczos3_support, lanczos3_kernel, lanczos3_support);
    } else {
        stbir_filter filter = strcmp(row->filter, "bicubic") == 0 ? STBIR_FILTER_CATMULLROM : STBIR_FILTER_MITCHELL;
        stbir_set_filters(&job, filter, filter);
    }
    if (!stbir_resize_extended(&job)) fail(row->operation, "stbir_resize_extended failed");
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
    if (index == argc) usage("no input files");

    size_t source_bytes = (size_t)row->source_width * (size_t)row->source_height * 4;
    const unsigned char *source = NULL;
    for (int i = index; i < argc; i++) {
        buffer_t input;
        read_file(argv[i], &input);
        long width, height, depth, maxval;
        char tupltype[32];
        size_t start = pam_header(argv[i], &input, &width, &height, &depth, &maxval, tupltype, sizeof tupltype);
        if (start == 0 || strcmp(tupltype, "RGB_ALPHA") != 0 || depth != 4 || maxval != 255 ||
            width != row->source_width || height != row->source_height) {
            free(input.data);
            continue;
        }
        if (source != NULL) fail(argv[i], "more than one input of the row's source size");
        if (input.size - start != source_bytes) fail(argv[i], "the samples are not width x height x 4 bytes");
        source = input.data + start;
    }
    if (source == NULL) fail(row->operation, "no RGB_ALPHA input of the row's source size");

    size_t target_bytes = (size_t)row->target_width * (size_t)row->target_height * 4;
    unsigned char *output = allocate(row->operation, target_bytes);
    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        resize(row, source, output);
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = fnv_mix(UINT64_C(0xcbf29ce484222325), output, target_bytes);
    printf("{\"row\":\"stb-resize.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":null,\"library\":\"stb_image_resize2.h " STB_VERSION " at " STB_COMMIT
           "\"}\n",
           (unsigned long long)hash);
    return 0;
}
