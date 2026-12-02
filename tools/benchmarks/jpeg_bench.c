/* libjpeg-turbo's side of the JPEG bench rows:
 *   jpeg_bench <operation> --warmup <w> --passes <p> --options {} <file>...
 * Operations: decode, decode.progressive, decode.scaled8 (scale 1/8), encode and encode.progressive (quality 90,
 * 4:2:0). decode.progressive takes the progressive inputs and every other operation the sequential ones, so the rows
 * can share one corpus; the managed rows pick the same files. Decoding uses djpeg's defaults (JDCT_ISLOW, fancy
 * upsampling, block smoothing); encoding makes the calls the managed encoder ports (jpeg_set_defaults,
 * jpeg_set_quality(90, TRUE), 2x2 luma sampling, jpeg_simple_progression), from the pixels of the sequential inputs.
 * The checksum covers the last timed pass's own output: its decoded pixels, or what its encoded files decode to. */
#define _POSIX_C_SOURCE 199309L

#include <errno.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "jpeglib.h"

#define STRINGIFY_(x) #x
#define STRINGIFY(x) STRINGIFY_(x)
#define MESSAGE_SIZE 256
#define QUALITY 90

typedef struct {
    unsigned char *data;
    size_t size;
} buffer_t;

typedef struct {
    JDIMENSION width;
    JDIMENSION height;
    int channels;
    unsigned char *pixels;
} image_t;

struct error_manager {
    struct jpeg_error_mgr pub;
    jmp_buf jump;
};

/* Static, not a local: on_error writes it after setjmp, and a changed non-volatile local is indeterminate after the
   longjmp. */
static char error_text[JMSG_LENGTH_MAX];

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "jpeg_bench: %s\n", reason);
    fprintf(stderr, "usage: jpeg_bench <decode|decode.progressive|decode.scaled8|encode|encode.progressive> "
                    "--warmup <w> --passes <p> --options {} <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "jpeg_bench: %s: %s\n", file, message);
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
    if (fseek(f, 0, SEEK_END) != 0) fail(file, strerror(errno));
    long size = ftell(f);
    if (size < 0) fail(file, strerror(errno));
    if (fseek(f, 0, SEEK_SET) != 0) fail(file, strerror(errno));
    out->data = allocate(file, (size_t)size);
    out->size = (size_t)size;
    if (size > 0 && fread(out->data, 1, (size_t)size, f) != (size_t)size) fail(file, "short read");
    fclose(f);
}

static void on_error(j_common_ptr cinfo) {
    (*cinfo->err->format_message)(cinfo, error_text);
    longjmp(((struct error_manager *)cinfo->err)->jump, 1);
}

/* The input's frame type, read from its headers: 1 progressive, 0 sequential. */
static int is_progressive(const char *file, const buffer_t *input) {
    struct jpeg_decompress_struct cinfo;
    struct error_manager err;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    if (setjmp(err.jump)) fail(file, error_text);
    jpeg_create_decompress(&cinfo);
    jpeg_mem_src(&cinfo, input->data, (unsigned long)input->size);
    jpeg_read_header(&cinfo, TRUE);
    int progressive = cinfo.progressive_mode ? 1 : 0;
    jpeg_destroy_decompress(&cinfo);
    return progressive;
}

/* Runs after setjmp, so the caller keeps no local that changes between setjmp and a longjmp. */
static void decode_body(struct jpeg_decompress_struct *cinfo, const char *file, const buffer_t *input,
                        unsigned int denominator, image_t *image) {
    jpeg_mem_src(cinfo, input->data, (unsigned long)input->size);
    jpeg_read_header(cinfo, TRUE);
    if (cinfo->data_precision != 8) fail(file, "only 8-bit samples are supported");
    if (cinfo->jpeg_color_space != JCS_GRAYSCALE && cinfo->jpeg_color_space != JCS_YCbCr &&
        cinfo->jpeg_color_space != JCS_RGB)
        fail(file, "only grayscale, YCbCr and RGB inputs are supported");
    cinfo->scale_num = 1;
    cinfo->scale_denom = denominator;
    jpeg_start_decompress(cinfo);
    size_t stride = (size_t)cinfo->output_width * (size_t)cinfo->output_components;
    unsigned char *pixels = allocate(file, stride * cinfo->output_height);
    while (cinfo->output_scanline < cinfo->output_height) {
        JSAMPROW row = pixels + (size_t)cinfo->output_scanline * stride;
        jpeg_read_scanlines(cinfo, &row, 1);
    }
    jpeg_finish_decompress(cinfo);
    image->width = cinfo->output_width;
    image->height = cinfo->output_height;
    image->channels = cinfo->output_components;
    image->pixels = pixels;
}

static void decode(const char *file, const buffer_t *input, unsigned int denominator, image_t *image) {
    struct jpeg_decompress_struct cinfo;
    struct error_manager err;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    if (setjmp(err.jump)) fail(file, error_text);
    jpeg_create_decompress(&cinfo);
    decode_body(&cinfo, file, input, denominator, image);
    jpeg_destroy_decompress(&cinfo);
}

static void encode_body(struct jpeg_compress_struct *cinfo, const image_t *image, int progressive,
                        unsigned char **data, unsigned long *size) {
    jpeg_mem_dest(cinfo, data, size);
    cinfo->image_width = image->width;
    cinfo->image_height = image->height;
    cinfo->input_components = image->channels;
    cinfo->in_color_space = image->channels == 3 ? JCS_RGB : JCS_GRAYSCALE;
    jpeg_set_defaults(cinfo);
    jpeg_set_quality(cinfo, QUALITY, TRUE);
    if (image->channels == 3) {
        cinfo->comp_info[0].h_samp_factor = 2;
        cinfo->comp_info[0].v_samp_factor = 2;
    }
    if (progressive) jpeg_simple_progression(cinfo);
    jpeg_start_compress(cinfo, TRUE);
    size_t stride = (size_t)image->width * (size_t)image->channels;
    while (cinfo->next_scanline < cinfo->image_height) {
        JSAMPROW row = image->pixels + (size_t)cinfo->next_scanline * stride;
        jpeg_write_scanlines(cinfo, &row, 1);
    }
    jpeg_finish_compress(cinfo);
}

/* Encodes into a buffer libjpeg allocates; the caller frees it. */
static void encode(const char *file, const image_t *image, int progressive, buffer_t *out) {
    struct jpeg_compress_struct cinfo;
    struct error_manager err;
    unsigned char *data = NULL;
    unsigned long size = 0;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    if (setjmp(err.jump)) fail(file, error_text);
    jpeg_create_compress(&cinfo);
    encode_body(&cinfo, image, progressive, &data, &size);
    jpeg_destroy_compress(&cinfo);
    out->data = data;
    out->size = size;
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

/* The same FNV-1a 64 as the managed Checksum: width and height as 4-byte big-endian, then the rows as RGBA 8-bit,
   grey replicated into red, green and blue and every alpha 0xFF. */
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
        unsigned char rgba[4] = {p[0], p[0], p[0], 0xFF};
        if (image->channels == 3) {
            rgba[1] = p[1];
            rgba[2] = p[2];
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
    int encoding = 0, progressive = 0;
    unsigned int denominator = 1;
    if (strcmp(operation, "decode") == 0) {
    } else if (strcmp(operation, "decode.progressive") == 0) {
        progressive = 1;
    } else if (strcmp(operation, "decode.scaled8") == 0) {
        denominator = 8;
    } else if (strcmp(operation, "encode") == 0) {
        encoding = 1;
    } else if (strcmp(operation, "encode.progressive") == 0) {
        encoding = 1;
        progressive = 1;
    } else {
        usage("unknown operation");
    }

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
    if (index == argc) usage("no input files");

    /* Only decode.progressive reads the progressive inputs; the encode rows encode the sequential ones' pixels. */
    int want_progressive = progressive && !encoding;
    int count = 0;
    const char **files = allocate("jpeg_bench", sizeof(char *) * (size_t)(argc - index));
    buffer_t *inputs = allocate("jpeg_bench", sizeof(buffer_t) * (size_t)(argc - index));
    for (int i = index; i < argc; i++) {
        buffer_t input;
        read_file(argv[i], &input);
        if (is_progressive(argv[i], &input) == want_progressive) {
            files[count] = argv[i];
            inputs[count++] = input;
        } else {
            free(input.data);
        }
    }
    if (count == 0) fail("inputs", want_progressive ? "no progressive input" : "no sequential input");

    image_t *images = allocate("jpeg_bench", sizeof(image_t) * (size_t)count);
    buffer_t *outputs = allocate("jpeg_bench", sizeof(buffer_t) * (size_t)count);
    for (int i = 0; i < count; i++) {
        images[i] = (image_t){0, 0, 0, NULL};
        outputs[i] = (buffer_t){NULL, 0};
        if (encoding) decode(files[i], &inputs[i], 1, &images[i]);
    }

    double *times = allocate("jpeg_bench", sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        /* The previous pass's output is freed here, so after the last pass each slot holds that pass's own output,
           which the checksum covers. */
        for (int i = 0; i < count; i++) {
            if (encoding) {
                buffer_t out;
                encode(files[i], &images[i], progressive, &out);
                free(outputs[i].data);
                outputs[i] = out;
            } else {
                image_t image;
                decode(files[i], &inputs[i], denominator, &image);
                free(images[i].pixels);
                images[i] = image;
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < count; i++) {
        if (encoding) {
            image_t image;
            decode(files[i], &outputs[i], 1, &image);
            hash = checksum_add(hash, &image);
            free(image.pixels);
        } else {
            hash = checksum_add(hash, &images[i]);
        }
    }

    printf("{\"row\":\"jpeg.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (encoding) {
        printf("[");
        for (int i = 0; i < count; i++) printf("%s%zu", i == 0 ? "" : ",", outputs[i].size);
        printf("]");
    } else {
        printf("null");
    }
    printf(",\"library\":\"libjpeg-turbo %s\"", STRINGIFY(LIBJPEG_TURBO_VERSION));
    if (encoding)
        printf(",\"settings\":{\"quality\":%d,\"subsampling\":\"4:2:0\",\"progressive\":%s}", QUALITY,
               progressive ? "true" : "false");
    printf("}\n");
    return 0;
}
