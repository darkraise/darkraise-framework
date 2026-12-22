/* The native side of the serve.jpeg.tiers bench row: the composition ImageServer.Serve replaces, from four libraries.

   serve_bench tiers --warmup <w> --passes <p> --options <json> <file>

   Each pass serves the one JPEG input to the row's tiers as Serving plans them: each tier the Fit of the stored size
   into its square box (rounded half up, never upscaled), the decode at the largest 1/d scale (d = 8, 4, 2) whose
   rounded-up size still holds every tier. libjpeg-turbo decodes it to RGB 8-bit (djpeg's defaults) and reads the
   embedded profile; Little CMS builds one transform from it to its built-in sRGB (relative colorimetric with black
   point compensation, Serving's defaults); then per tier stb_image_resize2 resizes the decoded image (Lanczos3 through
   its filter callbacks, edges clamped, Serving's default filter, not in linear light), the transform converts the
   tier, and libwebp encodes it lossy at the row's quality and effort (WebPConfigInit defaults otherwise, the picture
   imported with WebPPictureImportRGB into use_argb = 1). Everything from the JPEG bytes to the WebP files is timed.
   The checksum is FNV-1a 64 over the tiers' files of the last pass, in order. --options must be the exact text
   rows.json gives the row. The build line defines LIBRARIES from the pins it fetches. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include <jpeglib.h>

#include "lcms2.h"
#define STB_IMAGE_RESIZE_IMPLEMENTATION
#include "stb_image_resize2.h"
#include "webp/encode.h"

#define MESSAGE_SIZE 256
#define PI 3.14159265358979323846
#define OPTIONS "{\"tiers\":[2048,1024,320],\"quality\":75,\"effort\":4}"
#define TIER_COUNT 3
#define QUALITY 75
#define EFFORT 4

static const int tier_boxes[TIER_COUNT] = {2048, 1024, 320};

typedef struct {
    unsigned char *data;
    size_t size;
} buffer_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "serve_bench: %s\n", reason);
    fprintf(stderr, "serve_bench: usage: serve_bench tiers --warmup <w> --passes <p> --options <json> <file>\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "serve_bench: %s: %s\n", file, message);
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

static long round_divide(long numerator, long denominator) { return (2 * numerator + denominator) / (2 * denominator); }

/* ServePlanner's Fit of the stored size into a square box, never upscaled. */
static void fit(long width, long height, int box, int *out_width, int *out_height) {
    if ((long)box * height <= (long)box * width) {
        if (box >= width) {
            *out_width = (int)width;
            *out_height = (int)height;
            return;
        }
        long h = round_divide((long)box * height, width);
        *out_width = box;
        *out_height = (int)(h < 1 ? 1 : h);
        return;
    }
    if (box >= height) {
        *out_width = (int)width;
        *out_height = (int)height;
        return;
    }
    long w = round_divide((long)box * width, height);
    *out_width = (int)(w < 1 ? 1 : w);
    *out_height = box;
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

typedef struct {
    struct jpeg_error_mgr base;
    const char *file;
} jpeg_error_t;

static void jpeg_fail(j_common_ptr info) {
    char message[JMSG_LENGTH_MAX];
    info->err->format_message(info, message);
    fail(((jpeg_error_t *)info->err)->file, message);
}

typedef struct {
    int width, height;
    WebPMemoryWriter file;
} tier_t;

static void serve(const char *file, const buffer_t *jpeg, tier_t *tiers) {
    struct jpeg_decompress_struct info;
    jpeg_error_t error;
    info.err = jpeg_std_error(&error.base);
    error.base.error_exit = jpeg_fail;
    error.file = file;
    jpeg_create_decompress(&info);
    jpeg_mem_src(&info, jpeg->data, (unsigned long)jpeg->size);
    jpeg_save_markers(&info, JPEG_APP0 + 2, 0xFFFF);
    jpeg_read_header(&info, TRUE);
    JOCTET *icc = NULL;
    unsigned int icc_size = 0;
    if (!jpeg_read_icc_profile(&info, &icc, &icc_size)) fail(file, "the JPEG has no ICC profile");

    long stored_width = (long)info.image_width, stored_height = (long)info.image_height;
    int target_width = 0, target_height = 0;
    for (int i = 0; i < TIER_COUNT; i++) {
        fit(stored_width, stored_height, tier_boxes[i], &tiers[i].width, &tiers[i].height);
        if (tiers[i].width > target_width) target_width = tiers[i].width;
        if (tiers[i].height > target_height) target_height = tiers[i].height;
    }
    unsigned int denominator = 1;
    for (unsigned int d = 8; d >= 2; d /= 2) {
        if ((stored_width + d - 1) / d >= target_width && (stored_height + d - 1) / d >= target_height) {
            denominator = d;
            break;
        }
    }
    info.scale_num = 1;
    info.scale_denom = denominator;
    info.out_color_space = JCS_RGB;
    jpeg_start_decompress(&info);
    int width = (int)info.output_width, height = (int)info.output_height;
    size_t stride = (size_t)width * 3;
    unsigned char *decoded = allocate(file, stride * (size_t)height);
    while (info.output_scanline < info.output_height) {
        JSAMPROW row = decoded + (size_t)info.output_scanline * stride;
        jpeg_read_scanlines(&info, &row, 1);
    }
    jpeg_finish_decompress(&info);
    jpeg_destroy_decompress(&info);

    cmsHPROFILE source = cmsOpenProfileFromMem(icc, icc_size);
    cmsHPROFILE srgb = cmsCreate_sRGBProfile();
    if (source == NULL || srgb == NULL) fail(file, "Little CMS cannot open the profiles");
    cmsHTRANSFORM transform = cmsCreateTransform(source, TYPE_RGB_8, srgb, TYPE_RGB_8, INTENT_RELATIVE_COLORIMETRIC,
                                                 cmsFLAGS_BLACKPOINTCOMPENSATION);
    if (transform == NULL) fail(file, "Little CMS cannot build the transform");
    cmsCloseProfile(source);
    cmsCloseProfile(srgb);
    free(icc);

    for (int i = 0; i < TIER_COUNT; i++) {
        tier_t *tier = &tiers[i];
        size_t tier_stride = (size_t)tier->width * 3;
        unsigned char *resized = allocate(file, tier_stride * (size_t)tier->height);
        STBIR_RESIZE job;
        stbir_resize_init(&job, decoded, width, height, 0, resized, tier->width, tier->height, 0, STBIR_RGB,
                          STBIR_TYPE_UINT8);
        stbir_set_edgemodes(&job, STBIR_EDGE_CLAMP, STBIR_EDGE_CLAMP);
        stbir_set_filter_callbacks(&job, lanczos3_kernel, lanczos3_support, lanczos3_kernel, lanczos3_support);
        if (!stbir_resize_extended(&job)) fail(file, "stbir_resize_extended failed");
        cmsDoTransform(transform, resized, resized, (cmsUInt32Number)((size_t)tier->width * (size_t)tier->height));

        WebPConfig config;
        if (!WebPConfigInit(&config)) fail(file, "WebPConfigInit failed");
        config.quality = (float)QUALITY;
        config.method = EFFORT;
        WebPPicture picture;
        if (!WebPPictureInit(&picture)) fail(file, "WebPPictureInit failed");
        picture.use_argb = 1;
        picture.width = tier->width;
        picture.height = tier->height;
        if (!WebPPictureImportRGB(&picture, resized, (int)tier_stride)) fail(file, "picture import failed");
        WebPMemoryWriterInit(&tier->file);
        picture.writer = WebPMemoryWrite;
        picture.custom_ptr = &tier->file;
        if (!WebPEncode(&config, &picture)) fail(file, "WebPEncode failed");
        WebPPictureFree(&picture);
        free(resized);
    }
    cmsDeleteTransform(transform);
    free(decoded);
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
    if (strcmp(argv[1], "tiers") != 0) usage("unknown operation");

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
    if (strcmp(options, OPTIONS) != 0) usage("tiers takes the options " OPTIONS);
    if (index == argc) usage("no input file");
    if (index + 1 != argc) usage("tiers takes one JPEG input");

    const char *file = argv[index];
    buffer_t jpeg;
    read_file(file, &jpeg);
    tier_t tiers[TIER_COUNT];
    double *times = allocate(file, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        serve(file, &jpeg, tiers);
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
        if (pass + 1 < passes) {
            for (int i = 0; i < TIER_COUNT; i++) WebPMemoryWriterClear(&tiers[i].file);
        }
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < TIER_COUNT; i++) hash = fnv_mix(hash, tiers[i].file.mem, tiers[i].file.size);
    printf("{\"row\":\"serve.tiers\",\"side\":\"native\",\"passesMs\":[");
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":null,\"library\":\"" LIBRARIES "\",\"settings\":{\"tiers\":[",
           (unsigned long long)hash);
    for (int i = 0; i < TIER_COUNT; i++) printf("%s\"%dx%d\"", i == 0 ? "" : ",", tiers[i].width, tiers[i].height);
    printf("]}}\n");
    return 0;
}
