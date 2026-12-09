/* The native side of the colour.* bench rows: Little CMS at the pin of conformance/icc's source.json.

   colour_bench <operation> --warmup <w> --passes <p> --options <json> <file>...

   Each operation converts the one 4000x3000 PAM input of its source layout through the one ICC input of that colour
   space that is (rgb.matrix) or is not (the table rows) a matrix-shaper profile to Little CMS's built-in sRGB, with
   relative colorimetric and black point compensation, the managed defaults, and no other flag. The transform is
   created before the timing; each pass is one cmsDoTransform over the whole image into one output buffer. 16-bit
   samples are read from the PAM's big-endian order into host order first, as the managed row reads them. The checksum
   is FNV-1a 64 over the output buffer's bytes after the last pass. --options must be the exact text rows.json gives
   the row. The build line defines LCMS_RELEASE from the pin it unpacks. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "lcms2.h"

#define MESSAGE_SIZE 256
#define WIDTH 4000
#define HEIGHT 3000

typedef struct {
    const char *operation;
    const char *options;
    int matrix;
    const char *tupltype;
    long depth;
    long maxval;
    cmsColorSpaceSignature space;
    cmsUInt32Number input_format;
    cmsUInt32Number output_format;
    size_t output_pixel_bytes;
} row_t;

static const row_t rows[] = {
    {"rgb.matrix", "{\"profile\":\"matrix\",\"source\":\"Rgb8\",\"target\":\"Rgb8\",\"size\":\"4000x3000\"}", 1, "RGB",
     3, 255, cmsSigRgbData, TYPE_RGB_8, TYPE_RGB_8, 3},
    {"cmyk.table", "{\"profile\":\"table\",\"source\":\"Cmyk8\",\"target\":\"Rgb8\",\"size\":\"4000x3000\"}", 0, "CMYK",
     4, 255, cmsSigCmykData, TYPE_CMYK_8, TYPE_RGB_8, 3},
    {"rgb.table16", "{\"profile\":\"table\",\"source\":\"Rgb16\",\"target\":\"Rgb16\",\"size\":\"4000x3000\"}", 0, "RGB",
     3, 65535, cmsSigRgbData, TYPE_RGB_16, TYPE_RGB_16, 6},
};

typedef struct {
    unsigned char *data;
    size_t size;
} buffer_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "colour_bench: %s\n", reason);
    fprintf(stderr, "colour_bench: usage: colour_bench <rgb.matrix|cmyk.table|rgb.table16> --warmup <w> --passes <p> "
                    "--options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "colour_bench: %s: %s\n", file, message);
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

static int is_icc(const buffer_t *input) { return input->size >= 40 && memcmp(input->data + 36, "acsp", 4) == 0; }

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

static void report_error(cmsContext context, cmsUInt32Number code, const char *text) {
    (void)context;
    fprintf(stderr, "colour_bench: Little CMS error %u: %s\n", code, text);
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
    cmsSetLogErrorHandler(report_error);

    size_t pixels = (size_t)WIDTH * HEIGHT;
    size_t sample_bytes = row->maxval > 255 ? 2 : 1;
    size_t source_bytes = pixels * (size_t)row->depth * sample_bytes;
    unsigned char *source = NULL;
    cmsHPROFILE profile = NULL;
    for (int i = index; i < argc; i++) {
        buffer_t input;
        read_file(argv[i], &input);
        if (is_icc(&input)) {
            cmsHPROFILE candidate = cmsOpenProfileFromMem(input.data, (cmsUInt32Number)input.size);
            if (candidate == NULL) fail(argv[i], "Little CMS cannot open the profile");
            if (cmsGetColorSpace(candidate) != row->space || (cmsIsMatrixShaper(candidate) != 0) != row->matrix) {
                cmsCloseProfile(candidate);
                free(input.data);
                continue;
            }
            if (profile != NULL) fail(argv[i], "more than one profile input of the row's kind");
            profile = candidate;
            free(input.data);
            continue;
        }
        long width, height, depth, maxval;
        char tupltype[32];
        size_t start = pam_header(argv[i], &input, &width, &height, &depth, &maxval, tupltype, sizeof tupltype);
        if (start == 0 || strcmp(tupltype, row->tupltype) != 0 || depth != row->depth || maxval != row->maxval ||
            width != WIDTH || height != HEIGHT) {
            free(input.data);
            continue;
        }
        if (source != NULL) fail(argv[i], "more than one input of the row's layout");
        if (input.size - start != source_bytes) fail(argv[i], "the samples are not the layout's size");
        source = input.data + start;
    }
    if (source == NULL) fail(row->operation, "no PAM input of the row's layout");
    if (profile == NULL) fail(row->operation, "no profile input of the row's kind");
    if (sample_bytes == 2) {
        for (size_t i = 0; i < source_bytes; i += 2) {
            uint16_t value = (uint16_t)((source[i] << 8) | source[i + 1]);
            memcpy(source + i, &value, 2);
        }
    }

    cmsHPROFILE srgb = cmsCreate_sRGBProfile();
    cmsHTRANSFORM transform = cmsCreateTransform(profile, row->input_format, srgb, row->output_format,
                                                 INTENT_RELATIVE_COLORIMETRIC, cmsFLAGS_BLACKPOINTCOMPENSATION);
    if (transform == NULL) fail(row->operation, "Little CMS cannot create the transform");

    size_t output_bytes = pixels * row->output_pixel_bytes;
    unsigned char *output = allocate(row->operation, output_bytes);
    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        cmsDoTransform(transform, source, output, (cmsUInt32Number)pixels);
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = fnv_mix(UINT64_C(0xcbf29ce484222325), output, output_bytes);
    printf("{\"row\":\"lcms2.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":null,\"library\":\"Little CMS " LCMS_RELEASE "\"}\n",
           (unsigned long long)hash);
    return 0;
}
