/* The native side of the jpeg2000.* bench rows: OpenJPEG 2.5.4 from the pin of conformance/jpeg2000/source.json, built
   by its own CMake in Release.

   jpeg2000_bench <decode.lossless|decode.lossy|encode.lossless> --warmup <w> --passes <p> --options <json> <file>...

   Each operation reads the first `photos` PNG inputs (RGB 8-bit, in the order given) with stb_image before the timing.
   encode.lossless encodes every one of them in each pass as one JP2 file with opj_set_default_encoder_parameters'
   settings, which are Jpeg2000EncoderOptions' too: the reversible 5/3 wavelet and component transform, six resolutions,
   64x64 code-blocks, one layer, one tile. bytesOut is each file's size and the checksum FNV-1a 64 over the last pass's
   files, in order. A decode operation encodes the photographs before the timing, so or with the irreversible 9/7
   wavelet to a tenth of their size; each pass decodes every file with opj_decode and interleaves its three components
   as RGBA 8-bit, and the checksum is FNV-1a 64 over each image's width and height (big-endian) and RGBA rows from the
   last pass, as the managed Checksum.Of reads them. One thread. --options must be the exact text rows.json gives the
   row. */
#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "openjpeg.h"
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_PNG
#include "stb_image.h"

#define MESSAGE_SIZE 256

typedef struct {
    const char *operation;
    const char *options;
    int photos;
    int ratio;
    int decode;
} row_t;

static const row_t rows[] = {
    {"decode.lossless", "{\"photos\":8}", 8, 0, 1},
    {"decode.lossy", "{\"photos\":8,\"ratio\":10}", 8, 10, 1},
    {"encode.lossless", "{\"photos\":8}", 8, 0, 0},
};

/* A stream over memory: a file being read, or one that grows as it is written. */
typedef struct {
    const char *file;
    unsigned char *data;
    size_t size;
    size_t capacity;
    size_t position;
} memory_t;

typedef struct {
    const char *file;
    unsigned char *pixels;
    int width, height;
    memory_t output;
    unsigned char *decoded;
} photo_t;

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "jpeg2000_bench: %s\n", reason);
    fprintf(stderr, "jpeg2000_bench: usage: jpeg2000_bench <decode.lossless|decode.lossy|encode.lossless> --warmup <w> "
                    "--passes <p> --options <json> <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "jpeg2000_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *memory = malloc(size == 0 ? 1 : size);
    if (memory == NULL) fail(file, "out of memory");
    return memory;
}

static OPJ_SIZE_T read_memory(void *buffer, OPJ_SIZE_T count, void *user) {
    memory_t *memory = user;
    size_t left = memory->size - memory->position;
    if (left == 0) return (OPJ_SIZE_T)-1;
    if (count > left) count = left;
    memcpy(buffer, memory->data + memory->position, count);
    memory->position += count;
    return count;
}

static OPJ_SIZE_T write_memory(void *buffer, OPJ_SIZE_T count, void *user) {
    memory_t *memory = user;
    size_t end = memory->position + count;
    if (end > memory->capacity) {
        size_t capacity = memory->capacity == 0 ? 65536 : memory->capacity;
        while (capacity < end) capacity *= 2;
        unsigned char *grown = realloc(memory->data, capacity);
        if (grown == NULL) fail(memory->file, "out of memory");
        memory->data = grown;
        memory->capacity = capacity;
    }
    memcpy(memory->data + memory->position, buffer, count);
    memory->position = end;
    if (end > memory->size) memory->size = end;
    return count;
}

static OPJ_OFF_T skip_memory(OPJ_OFF_T count, void *user) {
    memory_t *memory = user;
    memory->position += (size_t)count;
    return count;
}

static OPJ_BOOL seek_memory(OPJ_OFF_T position, void *user) {
    memory_t *memory = user;
    memory->position = (size_t)position;
    return OPJ_TRUE;
}

static opj_stream_t *open_stream(memory_t *memory, OPJ_BOOL reading) {
    opj_stream_t *stream = opj_stream_default_create(reading);
    if (stream == NULL) fail(memory->file, "out of memory");
    memory->position = 0;
    opj_stream_set_user_data(stream, memory, NULL);
    if (reading) opj_stream_set_user_data_length(stream, memory->size);
    opj_stream_set_read_function(stream, read_memory);
    opj_stream_set_write_function(stream, write_memory);
    opj_stream_set_skip_function(stream, skip_memory);
    opj_stream_set_seek_function(stream, seek_memory);
    return stream;
}

static void encode(const row_t *row, photo_t *photo) {
    opj_cparameters_t parameters;
    opj_set_default_encoder_parameters(&parameters);
    parameters.tcp_numlayers = 1;
    parameters.cp_disto_alloc = 1;
    parameters.tcp_mct = 1;
    if (row->ratio > 0) {
        parameters.tcp_rates[0] = (float)row->ratio;
        parameters.irreversible = 1;
    }

    opj_image_cmptparm_t components[3];
    memset(components, 0, sizeof components);
    for (int c = 0; c < 3; c++) {
        components[c].dx = components[c].dy = 1;
        components[c].w = (OPJ_UINT32)photo->width;
        components[c].h = (OPJ_UINT32)photo->height;
        components[c].prec = 8;
    }
    opj_image_t *image = opj_image_create(3, components, OPJ_CLRSPC_SRGB);
    if (image == NULL) fail(photo->file, "out of memory");
    image->x1 = (OPJ_UINT32)photo->width;
    image->y1 = (OPJ_UINT32)photo->height;
    size_t count = (size_t)photo->width * (size_t)photo->height;
    for (size_t i = 0; i < count; i++) {
        for (int c = 0; c < 3; c++) image->comps[c].data[i] = photo->pixels[i * 3 + (size_t)c];
    }

    photo->output.size = 0;
    opj_codec_t *codec = opj_create_compress(OPJ_CODEC_JP2);
    opj_stream_t *stream = open_stream(&photo->output, OPJ_FALSE);
    if (codec == NULL) fail(photo->file, "out of memory");
    if (!opj_setup_encoder(codec, &parameters, image) || !opj_start_compress(codec, image, stream) ||
        !opj_encode(codec, stream) || !opj_end_compress(codec, stream)) {
        fail(photo->file, "the encode failed");
    }
    opj_stream_destroy(stream);
    opj_destroy_codec(codec);
    opj_image_destroy(image);
}

static void decode(photo_t *photo) {
    opj_dparameters_t parameters;
    opj_set_default_decoder_parameters(&parameters);
    opj_codec_t *codec = opj_create_decompress(OPJ_CODEC_JP2);
    opj_stream_t *stream = open_stream(&photo->output, OPJ_TRUE);
    opj_image_t *image = NULL;
    if (codec == NULL) fail(photo->file, "out of memory");
    if (!opj_setup_decoder(codec, &parameters) || !opj_read_header(stream, codec, &image) ||
        !opj_decode(codec, stream, image) || !opj_end_decompress(codec, stream)) {
        fail(photo->file, "the decode failed");
    }
    if (image->numcomps != 3 || image->comps[0].w != (OPJ_UINT32)photo->width) fail(photo->file, "not the picture encoded");
    size_t count = (size_t)photo->width * (size_t)photo->height;
    free(photo->decoded);
    photo->decoded = allocate(photo->file, count * 4);
    for (size_t i = 0; i < count; i++) {
        for (int c = 0; c < 3; c++) {
            OPJ_INT32 sample = image->comps[c].data[i];
            photo->decoded[i * 4 + (size_t)c] = (unsigned char)(sample < 0 ? 0 : sample > 255 ? 255 : sample);
        }
        photo->decoded[i * 4 + 3] = 255;
    }
    opj_image_destroy(image);
    opj_stream_destroy(stream);
    opj_destroy_codec(codec);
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
        photo->file = photo->output.file = argv[index + i];
        photo->pixels = stbi_load(photo->file, &photo->width, &photo->height, &channels, 3);
        if (photo->pixels == NULL) fail(photo->file, stbi_failure_reason());
        if (channels != 3 || stbi_is_16_bit(photo->file)) fail(photo->file, "not an RGB 8-bit PNG");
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
            hash = fnv_mix(hash, photo->output.data, photo->output.size);
        }
    }
    printf("{\"row\":\"jpeg2000.%s\",\"side\":\"native\",\"passesMs\":[", row->operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":", (unsigned long long)hash);
    if (row->decode) {
        printf("null");
    } else {
        for (int i = 0; i < row->photos; i++) printf("%s%zu", i == 0 ? "[" : ",", photos[i].output.size);
        printf("]");
    }
    printf(",\"library\":\"OpenJPEG %s\",\"settings\":{\"threads\":1,\"ratio\":%d}}\n", opj_version(), row->ratio);
    return 0;
}
