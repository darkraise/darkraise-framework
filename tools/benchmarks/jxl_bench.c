/* The native side of the jxl.* bench rows: libjxl's own encoder and decoder at the pin of tools/conformance/jxl_encode_tools.json, built
   as shipped: without the corpus's patches and flags, with the vector code it picks for the processor.

   jxl_bench <encode.lossless.e3|encode.lossless.e7|encode.d1.e3|encode.d1.e5|encode.d1.e7|recompress|decode.lossless|
              decode.d1>
       --warmup <w> --passes <p> --options <json> <file>...

   An encode operation reads the first `photos` PNG inputs (RGB 8-bit, in the order given) with stb_image before the timing;
   each pass encodes every one of them as one sRGB still at the row's effort, lossless or at distance 1, with the library's
   other settings at their defaults. recompress reads the first `photos` JPEG inputs and stores each as a JPEG XL file that
   gives the JPEG back, at effort 7. A decode operation encodes the photographs at effort 7 before the timing and times
   decoding those files to RGBA 8-bit. One thread: no runner is set. bytesOut is the size of each file, null for a decode, and
   the checksum FNV-1a 64 over the last pass's files, or over each decoded picture's width and height (32-bit big-endian) and
   pixels, in order. --options must be the exact text rows.json gives the row. The build line defines
   LIBRARIES from the pin. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include <jxl/decode.h>
#include <jxl/encode.h>
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

#define MESSAGE_SIZE 256
#define OUTPUT_SIZE ((size_t)1 << 20)

typedef enum { LOSSLESS, LOSSY, RECOMPRESS } kind_t;

typedef struct {
    const char *operation;
    const char *options;
    kind_t kind;
    int effort;
    int photos;
    int decode;
} row_t;

static const row_t rows[] = {
    {"encode.lossless.e3", "{\"photos\":8}", LOSSLESS, 3, 8, 0}, {"encode.lossless.e7", "{\"photos\":2}", LOSSLESS, 7, 2, 0},
    {"recompress", "{\"photos\":8}", RECOMPRESS, 7, 8, 0},       {"encode.d1.e3", "{\"photos\":8}", LOSSY, 3, 8, 0},
    {"encode.d1.e5", "{\"photos\":8}", LOSSY, 5, 8, 0},          {"encode.d1.e7", "{\"photos\":4}", LOSSY, 7, 4, 0},
    {"decode.lossless", "{\"photos\":8}", LOSSLESS, 7, 8, 1},    {"decode.d1", "{\"photos\":8}", LOSSY, 7, 8, 1},
};

/* pixels is the picture, or for recompress the JPEG's size bytes. */
typedef struct {
    const char *file;
    unsigned char *pixels;
    size_t size;
    int width, height;
    unsigned char *output;
    size_t capacity, written;
    unsigned char *decoded;
} photo_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "jxl_bench: %s\n", reason);
    fprintf(stderr, "jxl_bench: usage: jxl_bench <encode.lossless.e3|encode.lossless.e7|encode.d1.e3|encode.d1.e5|encode.d1.e7|"
                    "recompress|decode.lossless|decode.d1> --warmup <w> --passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "jxl_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static void check(const photo_t *photo, JxlEncoderStatus status, const char *call) {
    if (status != JXL_ENC_SUCCESS) fail(photo->file, call);
}

static void read_jpeg(photo_t *photo) {
    FILE *stream = fopen(photo->file, "rb");
    if (stream == NULL) fail(photo->file, strerror(errno));
    if (fseek(stream, 0, SEEK_END) != 0) fail(photo->file, strerror(errno));
    long size = ftell(stream);
    if (size < 0 || fseek(stream, 0, SEEK_SET) != 0) fail(photo->file, strerror(errno));
    photo->size = (size_t)size;
    photo->pixels = allocate(photo->file, photo->size);
    if (fread(photo->pixels, 1, photo->size, stream) != photo->size) fail(photo->file, "cannot read the file");
    fclose(stream);
}

static void read_png(photo_t *photo) {
    int channels;
    photo->pixels = stbi_load(photo->file, &photo->width, &photo->height, &channels, 3);
    if (photo->pixels == NULL) fail(photo->file, stbi_failure_reason());
    if (channels != 3 || stbi_is_16_bit(photo->file)) fail(photo->file, "not an RGB 8-bit PNG");
    photo->size = (size_t)photo->width * (size_t)photo->height * 3;
}

static void add_picture(const row_t *row, const photo_t *photo, JxlEncoder *encoder, JxlEncoderFrameSettings *frame) {
    JxlBasicInfo info;
    JxlEncoderInitBasicInfo(&info);
    info.xsize = (uint32_t)photo->width;
    info.ysize = (uint32_t)photo->height;
    info.bits_per_sample = 8;
    info.num_color_channels = 3;
    info.uses_original_profile = row->kind == LOSSLESS ? JXL_TRUE : JXL_FALSE;
    check(photo, JxlEncoderSetBasicInfo(encoder, &info), "cannot set the basic info");
    JxlColorEncoding color;
    JxlColorEncodingSetToSRGB(&color, JXL_FALSE);
    check(photo, JxlEncoderSetColorEncoding(encoder, &color), "cannot set the colour encoding");
    if (row->kind == LOSSLESS) {
        check(photo, JxlEncoderSetFrameLossless(frame, JXL_TRUE), "cannot ask for a lossless frame");
    } else {
        check(photo, JxlEncoderSetFrameDistance(frame, 1.0f), "cannot set the distance");
    }
    const JxlPixelFormat format = {3, JXL_TYPE_UINT8, JXL_NATIVE_ENDIAN, 0};
    check(photo, JxlEncoderAddImageFrame(frame, &format, photo->pixels, photo->size), "cannot add the picture");
}

static void encode(const row_t *row, photo_t *photo) {
    JxlEncoder *encoder = JxlEncoderCreate(NULL);
    if (encoder == NULL) fail(photo->file, "cannot create an encoder");
    JxlEncoderFrameSettings *frame = JxlEncoderFrameSettingsCreate(encoder, NULL);
    check(photo, JxlEncoderFrameSettingsSetOption(frame, JXL_ENC_FRAME_SETTING_EFFORT, row->effort), "cannot set the effort");
    if (row->kind == RECOMPRESS) {
        check(photo, JxlEncoderStoreJPEGMetadata(encoder, JXL_TRUE), "cannot ask for the JPEG's data");
        check(photo, JxlEncoderAddJPEGFrame(frame, photo->pixels, photo->size), "cannot add the JPEG");
    } else {
        add_picture(row, photo, encoder, frame);
    }
    JxlEncoderCloseInput(encoder);

    photo->written = 0;
    for (;;) {
        unsigned char *next = photo->output + photo->written;
        size_t available = photo->capacity - photo->written;
        JxlEncoderStatus status = JxlEncoderProcessOutput(encoder, &next, &available);
        photo->written = (size_t)(next - photo->output);
        if (status == JXL_ENC_SUCCESS) break;
        if (status != JXL_ENC_NEED_MORE_OUTPUT) fail(photo->file, "the encoder failed");
        photo->capacity *= 2;
        photo->output = realloc(photo->output, photo->capacity);
        if (photo->output == NULL) fail(photo->file, "out of memory");
    }
    JxlEncoderDestroy(encoder);
}

static void decode(photo_t *photo) {
    const JxlPixelFormat format = {4, JXL_TYPE_UINT8, JXL_NATIVE_ENDIAN, 0};
    const size_t size = (size_t)photo->width * (size_t)photo->height * 4;
    JxlDecoder *decoder = JxlDecoderCreate(NULL);
    if (decoder == NULL) fail(photo->file, "cannot create a decoder");
    if (JxlDecoderSubscribeEvents(decoder, JXL_DEC_FULL_IMAGE) != JXL_DEC_SUCCESS ||
        JxlDecoderSetInput(decoder, photo->output, photo->written) != JXL_DEC_SUCCESS) {
        fail(photo->file, "cannot set the decoder up");
    }
    JxlDecoderCloseInput(decoder);
    free(photo->decoded);
    photo->decoded = allocate(photo->file, size);
    for (;;) {
        JxlDecoderStatus status = JxlDecoderProcessInput(decoder);
        if (status == JXL_DEC_FULL_IMAGE) break;
        if (status != JXL_DEC_NEED_IMAGE_OUT_BUFFER ||
            JxlDecoderSetImageOutBuffer(decoder, &format, photo->decoded, size) != JXL_DEC_SUCCESS) {
            fail(photo->file, "the decoder failed");
        }
    }
    JxlDecoderDestroy(decoder);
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
        photo->file = argv[index + i];
        if (row->kind == RECOMPRESS) {
            read_jpeg(photo);
        } else {
            read_png(photo);
        }
        photo->capacity = OUTPUT_SIZE;
        photo->output = allocate(photo->file, photo->capacity);
        photo->written = 0;
        photo->decoded = NULL;
        if (row->decode) encode(row, photo);
    }

    double *times = allocate(row->operation, sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < row->photos; i++) {
            if (row->decode) {
                decode(&photos[i]);
            } else {
                encode(row, &photos[i]);
            }
        }
        double elapsed = now_ms() - start;
        if (pass >= 0) times[pass] = elapsed;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < row->photos; i++) {
        const photo_t *photo = &photos[i];
        if (row->decode) {
            unsigned char size[8];
            for (int k = 0; k < 4; k++) {
                size[k] = (unsigned char)((uint32_t)photo->width >> (24 - 8 * k));
                size[4 + k] = (unsigned char)((uint32_t)photo->height >> (24 - 8 * k));
            }
            hash = fnv_mix(hash, size, sizeof size);
            hash = fnv_mix(hash, photo->decoded, (size_t)photo->width * (size_t)photo->height * 4);
        } else {
            hash = fnv_mix(hash, photo->output, photo->written);
        }
    }
    printf("{\"row\":\"jxl.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (row->decode) {
        printf("null");
    } else {
        for (int i = 0; i < row->photos; i++) printf("%s%zu", i == 0 ? "[" : ",", photos[i].written);
        printf("]");
    }
    printf(",\"library\":\"" LIBRARIES "\",\"settings\":{\"effort\":%d,\"threads\":1}}\n", row->effort);
    return 0;
}
