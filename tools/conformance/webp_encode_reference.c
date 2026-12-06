/*
 * webp_encode_reference: the libwebp 1.6.0 encode reference of conformance/webp-encode (spec Rulings 12 and 13).
 *
 *   webp_encode_reference <case.json> <out.webp>   encode one case, exit 0
 *   webp_encode_reference --log-maths <file> <case.json> <out.webp>
 *                                                   the same, appending one line per wrapped libm call to <file>
 *   webp_encode_reference --version                 print "libwebp 1.6.0 optimized-routines <tag>"
 *   webp_encode_reference --selftest-bitwriter <seed>
 *                                                   print {"seed", "ops", "bytes"}: a seeded random sequence of
 *                                                   VP8PutBit ([0, bit, prob]), VP8PutBits ([1, value, bits]) and
 *                                                   VP8PutSignedBits ([2, value, bits]) calls, and the bytes of the
 *                                                   writer after VP8BitWriterFinish (lowercase hex); seeds 1, 2
 *                                                   and 3 make 0, 1500 and 3000 calls, a larger seed that many
 *   webp_encode_reference --selftest-huffman <seed>
 *                                                   print {"seed", "cases": [{"limit", "histogram", "lengths",
 *                                                   "codes"}]}: VP8LCreateHuffmanTree over seeded histograms (an
 *                                                   all-zero one, a single symbol, one whose optimal code passes the
 *                                                   limit, then random ones) at limits 15 and 7; "histogram" is the
 *                                                   input before the call, which rewrites it
 *
 * The case file is a JSON object; every path in it is relative to the case file's directory:
 *
 *   "source"      "<name>.pam" for a still, or ["<name>-0.pam", ...] for an animation (8-bit PAM, DEPTH 3 or 4)
 *   "durationsMs" the frame durations of an animation, or null
 *   "options"     {"lossless", "quality", "effort", "exact", "loopCount", "maxKeyframeDistance"}
 *   "metadata"    {"icc", "exif", "xmp"}: each a file path or null; "exif" is the EXIF the encode host stamped with
 *                 the case's orientation (ExifOrientation.Stamp). null or absent: no metadata
 *   "format"      "Rgba8" (default) or "Bgra8": the import call, WebPPictureImportRGBA or WebPPictureImportBGRA
 *
 * Configuration (spec Ruling 12): WebPConfigInit defaults except quality, method (= effort), lossless and exact;
 * every picture is imported with use_argb = 1. A source of two or more frames goes through WebPAnimEncoder with
 * WebPAnimEncoderOptionsInit defaults except loop_count, kmin/kmax from maxKeyframeDistance (0 keeps the defaults,
 * 1 gives kmax = 1, n >= 2 gives kmax = n and kmin = n - 1), allow_mixed 0 and minimize_size 0; frame k is added at
 * the sum of the durations before it and the end at the sum of all of them. A still is WebPEncode's output. When
 * any metadata is given, the file is reassembled by libwebpmux (WebPMuxSetChunk ICCP, EXIF, XMP; WebPMuxAssemble).
 *
 * Run-time CPU dispatch is switched off before any encode (VP8GetCPUInfo = NULL, cwebp -noasm's mechanism); the
 * recipe builds libwebp without SIMD and links the pinned optimized-routines exp, log and pow ahead of libm.
 * The SIMD-on build of generate.py's check (spec section 8) defines WEBP_DISPATCH_ON and keeps the dispatch.
 */
#include <ctype.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "webp/encode.h"
#include "webp/mux.h"
#include "src/utils/bit_writer_utils.h"
#include "src/utils/huffman_encode_utils.h"

#ifndef WEBP_OPTROUTINES_TAG
#error "the recipe defines WEBP_OPTROUTINES_TAG as the pinned optimized-routines tag"
#endif

extern void *VP8GetCPUInfo;
FILE *webp_maths_log_file = NULL;

static void fail(const char *message, const char *detail)
{
    fprintf(stderr, "webp_encode_reference: %s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    exit(1);
}

static unsigned char *read_file(const char *path, size_t *size)
{
    FILE *f = fopen(path, "rb");
    if (f == NULL)
        fail("cannot open", path);
    size_t capacity = 1 << 16, length = 0;
    unsigned char *data = malloc(capacity + 1);
    for (;;) {
        if (data == NULL)
            fail("out of memory reading", path);
        length += fread(data + length, 1, capacity - length, f);
        if (length < capacity)
            break;
        capacity *= 2;
        data = realloc(data, capacity + 1);
    }
    if (ferror(f))
        fail("cannot read", path);
    fclose(f);
    data[length] = 0;
    *size = length;
    return data;
}

/* ---- JSON: the subset a case file uses (objects, arrays, strings without \u escapes, numbers, literals) ---- */

typedef enum { J_NULL, J_BOOL, J_NUMBER, J_STRING, J_ARRAY, J_OBJECT } JsonKind;

typedef struct Json {
    JsonKind kind;
    double number;
    char *string;
    struct Json *items; /* array elements or object values */
    char **keys;        /* object keys */
    int count;
} Json;

static const char *json_text;

static void json_space(void)
{
    while (isspace((unsigned char)*json_text))
        json_text++;
}

static char *json_string(void)
{
    if (*json_text != '"')
        fail("case file: expected a string", json_text);
    json_text++;
    size_t length = 0, capacity = 16;
    char *out = malloc(capacity);
    while (*json_text != '"') {
        char c = *json_text++;
        if (c == 0)
            fail("case file: unterminated string", NULL);
        if (c == '\\') {
            c = *json_text++;
            c = c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c;
            if (c == 'u')
                fail("case file: \\u escapes are not supported", NULL);
        }
        if (length + 1 >= capacity)
            out = realloc(out, capacity *= 2);
        out[length++] = c;
    }
    json_text++;
    out[length] = 0;
    return out;
}

static void json_value(Json *value)
{
    memset(value, 0, sizeof *value);
    json_space();
    if (*json_text == '{' || *json_text == '[') {
        int object = *json_text == '{';
        char close = object ? '}' : ']';
        value->kind = object ? J_OBJECT : J_ARRAY;
        json_text++;
        json_space();
        int capacity = 0;
        while (*json_text != close) {
            if (value->count == capacity) {
                capacity = capacity ? capacity * 2 : 8;
                value->items = realloc(value->items, capacity * sizeof *value->items);
                if (object)
                    value->keys = realloc(value->keys, capacity * sizeof *value->keys);
            }
            if (object) {
                json_space();
                value->keys[value->count] = json_string();
                json_space();
                if (*json_text++ != ':')
                    fail("case file: expected ':'", NULL);
            }
            json_value(&value->items[value->count++]);
            json_space();
            if (*json_text == ',') {
                json_text++;
                json_space();
            } else if (*json_text != close) {
                fail("case file: expected ',' or a closing bracket", json_text);
            }
        }
        json_text++;
    } else if (*json_text == '"') {
        value->kind = J_STRING;
        value->string = json_string();
    } else if (strncmp(json_text, "true", 4) == 0 || strncmp(json_text, "false", 5) == 0) {
        value->kind = J_BOOL;
        value->number = *json_text == 't';
        json_text += *json_text == 't' ? 4 : 5;
    } else if (strncmp(json_text, "null", 4) == 0) {
        value->kind = J_NULL;
        json_text += 4;
    } else {
        char *end;
        value->kind = J_NUMBER;
        value->number = strtod(json_text, &end);
        if (end == json_text)
            fail("case file: unexpected text", json_text);
        json_text = end;
    }
}

static const Json *json_get(const Json *object, const char *key)
{
    if (object == NULL || object->kind != J_OBJECT)
        return NULL;
    for (int i = 0; i < object->count; i++)
        if (strcmp(object->keys[i], key) == 0)
            return &object->items[i];
    return NULL;
}

static double json_number(const Json *object, const char *key, double fallback)
{
    const Json *value = json_get(object, key);
    if (value == NULL || value->kind == J_NULL)
        return fallback;
    if (value->kind != J_NUMBER && value->kind != J_BOOL)
        fail("case file: expected a number or a boolean for", key);
    return value->number;
}

/* ---- inputs ---- */

static char *case_path(const char *case_file, const char *relative)
{
    const char *slash = strrchr(case_file, '/');
    size_t directory = slash ? (size_t)(slash - case_file + 1) : 0;
    char *path = malloc(directory + strlen(relative) + 1);
    memcpy(path, case_file, directory);
    strcpy(path + directory, relative);
    return path;
}

/* An 8-bit PAM (P7) as packed RGBA or BGRA rows; DEPTH 3 gets alpha 255. */
static uint8_t *read_pam(const char *path, int bgra, int *width, int *height)
{
    size_t size;
    unsigned char *data = read_file(path, &size);
    if (size < 3 || memcmp(data, "P7\n", 3) != 0)
        fail("not a PAM file", path);
    int w = 0, h = 0, depth = 0, maxval = 0;
    char *cursor = (char *)data + 3, *end = NULL;
    for (;;) {
        char *line_end = strchr(cursor, '\n');
        if (line_end == NULL)
            fail("PAM header has no ENDHDR", path);
        *line_end = 0;
        if (strcmp(cursor, "ENDHDR") == 0) {
            end = line_end + 1;
            break;
        }
        sscanf(cursor, "WIDTH %d", &w);
        sscanf(cursor, "HEIGHT %d", &h);
        sscanf(cursor, "DEPTH %d", &depth);
        sscanf(cursor, "MAXVAL %d", &maxval);
        cursor = line_end + 1;
    }
    if (w <= 0 || h <= 0 || (depth != 3 && depth != 4) || maxval != 255)
        fail("PAM must be 8-bit with DEPTH 3 or 4", path);
    size_t pixels = (size_t)w * h;
    if ((size_t)((unsigned char *)end - data) + pixels * depth > size)
        fail("PAM is shorter than its header says", path);
    uint8_t *out = malloc(pixels * 4);
    for (size_t i = 0; i < pixels; i++) {
        const unsigned char *in = (const unsigned char *)end + i * depth;
        out[4 * i + 0] = bgra ? in[2] : in[0];
        out[4 * i + 1] = in[1];
        out[4 * i + 2] = bgra ? in[0] : in[2];
        out[4 * i + 3] = depth == 4 ? in[3] : 255;
    }
    free(data);
    *width = w;
    *height = h;
    return out;
}

static void import_picture(WebPPicture *picture, const uint8_t *pixels, int width, int height, int bgra)
{
    if (!WebPPictureInit(picture))
        fail("WebPPictureInit failed", NULL);
    picture->use_argb = 1;
    picture->width = width;
    picture->height = height;
    int ok = bgra ? WebPPictureImportBGRA(picture, pixels, width * 4) : WebPPictureImportRGBA(picture, pixels, width * 4);
    if (!ok)
        fail("picture import failed", NULL);
}

static void set_chunk(WebPMux *mux, const char *fourcc, const char *case_file, const Json *metadata, const char *key)
{
    const Json *value = json_get(metadata, key);
    if (value == NULL || value->kind == J_NULL)
        return;
    if (value->kind != J_STRING)
        fail("case file: a metadata entry must be a path or null", key);
    size_t size;
    unsigned char *bytes = read_file(case_path(case_file, value->string), &size);
    WebPData chunk = {bytes, size};
    if (WebPMuxSetChunk(mux, fourcc, &chunk, 1) != WEBP_MUX_OK)
        fail("WebPMuxSetChunk failed for", fourcc);
    free(bytes);
}

static int has_metadata(const Json *metadata)
{
    static const char *const keys[] = {"icc", "exif", "xmp"};
    for (int i = 0; i < 3; i++) {
        const Json *value = json_get(metadata, keys[i]);
        if (value != NULL && value->kind != J_NULL)
            return 1;
    }
    return 0;
}

static int encode(const char *case_file, const char *output)
{
    size_t size;
    char *text = (char *)read_file(case_file, &size);
    Json root;
    json_text = text;
    json_value(&root);
    if (root.kind != J_OBJECT)
        fail("case file: the top level must be an object", NULL);

    const Json *options = json_get(&root, "options");
    const Json *metadata = json_get(&root, "metadata");
    const Json *format = json_get(&root, "format");
    int bgra = format != NULL && format->kind == J_STRING && strcmp(format->string, "Bgra8") == 0;
    if (format != NULL && format->kind == J_STRING && !bgra && strcmp(format->string, "Rgba8") != 0)
        fail("case file: format must be Rgba8 or Bgra8", format->string);

    WebPConfig config;
    if (!WebPConfigInit(&config))
        fail("WebPConfigInit failed", NULL);
    config.quality = (float)json_number(options, "quality", 75);
    config.method = (int)json_number(options, "effort", 4);
    config.lossless = (int)json_number(options, "lossless", 0);
    config.exact = (int)json_number(options, "exact", 0);
    if (!WebPValidateConfig(&config))
        fail("the case's options give an invalid WebPConfig", NULL);

    const Json *source = json_get(&root, "source");
    int frames = source == NULL ? 0 : source->kind == J_STRING ? 1 : source->kind == J_ARRAY ? source->count : 0;
    if (frames == 0)
        fail("case file: source must be a path or a non-empty array of paths", NULL);
    const Json *durations = json_get(&root, "durationsMs");

    WebPData file = {NULL, 0};
    if (frames == 1) {
        const char *path = source->kind == J_STRING ? source->string : source->items[0].string;
        int width, height;
        uint8_t *pixels = read_pam(case_path(case_file, path), bgra, &width, &height);
        WebPPicture picture;
        import_picture(&picture, pixels, width, height, bgra);
        WebPMemoryWriter writer;
        WebPMemoryWriterInit(&writer);
        picture.writer = WebPMemoryWrite;
        picture.custom_ptr = &writer;
        if (!WebPEncode(&config, &picture))
            fail("WebPEncode failed", NULL);
        WebPPictureFree(&picture);
        free(pixels);
        file.bytes = writer.mem;
        file.size = writer.size;
    } else {
        if (durations == NULL || durations->kind != J_ARRAY || durations->count != frames)
            fail("case file: an animation needs one duration per frame", NULL);
        WebPAnimEncoderOptions animation;
        if (!WebPAnimEncoderOptionsInit(&animation))
            fail("WebPAnimEncoderOptionsInit failed", NULL);
        animation.anim_params.loop_count = (int)json_number(options, "loopCount", 0);
        int distance = (int)json_number(options, "maxKeyframeDistance", 0);
        if (distance == 1) {
            animation.kmax = 1;
        } else if (distance >= 2) {
            animation.kmax = distance;
            animation.kmin = distance - 1;
        }
        animation.allow_mixed = 0;
        animation.minimize_size = 0;
        WebPAnimEncoder *encoder = NULL;
        int timestamp = 0;
        for (int k = 0; k < frames; k++) {
            if (source->items[k].kind != J_STRING)
                fail("case file: source entries must be paths", NULL);
            int width, height;
            uint8_t *pixels = read_pam(case_path(case_file, source->items[k].string), bgra, &width, &height);
            if (encoder == NULL && (encoder = WebPAnimEncoderNew(width, height, &animation)) == NULL)
                fail("WebPAnimEncoderNew failed", NULL);
            WebPPicture picture;
            import_picture(&picture, pixels, width, height, bgra);
            if (!WebPAnimEncoderAdd(encoder, &picture, timestamp, &config))
                fail("WebPAnimEncoderAdd failed", WebPAnimEncoderGetError(encoder));
            WebPPictureFree(&picture);
            free(pixels);
            timestamp += (int)durations->items[k].number;
        }
        if (!WebPAnimEncoderAdd(encoder, NULL, timestamp, NULL) || !WebPAnimEncoderAssemble(encoder, &file))
            fail("WebPAnimEncoderAssemble failed", WebPAnimEncoderGetError(encoder));
        WebPAnimEncoderDelete(encoder);
    }

    if (has_metadata(metadata)) {
        WebPMux *mux = frames == 1 ? WebPMuxNew() : WebPMuxCreate(&file, 1);
        if (mux == NULL)
            fail("libwebpmux could not take the encoded file", NULL);
        if (frames == 1 && WebPMuxSetImage(mux, &file, 1) != WEBP_MUX_OK)
            fail("WebPMuxSetImage failed", NULL);
        set_chunk(mux, "ICCP", case_file, metadata, "icc");
        set_chunk(mux, "EXIF", case_file, metadata, "exif");
        set_chunk(mux, "XMP ", case_file, metadata, "xmp");
        WebPData assembled;
        if (WebPMuxAssemble(mux, &assembled) != WEBP_MUX_OK)
            fail("WebPMuxAssemble failed", NULL);
        WebPMuxDelete(mux);
        WebPDataClear(&file);
        file = assembled;
    }

    FILE *out = fopen(output, "wb");
    if (out == NULL || fwrite(file.bytes, 1, file.size, out) != file.size || fclose(out) != 0)
        fail("cannot write", output);
    WebPDataClear(&file);
    free(text);
    return 0;
}

/* xorshift32 over a seed-derived non-zero state: the self-tests print every value they draw, so no reader needs it. */
static uint32_t selftest_state;

static uint32_t selftest_next(void)
{
    uint32_t x = selftest_state;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    return selftest_state = x;
}

static uint32_t selftest_below(uint32_t n) { return selftest_next() % n; }

static void selftest_seed(const char *text)
{
    char *end = NULL;
    unsigned long seed = strtoul(text, &end, 10);
    if (end == text || *end != '\0')
        fail("the seed is not a number", text);
    selftest_state = (uint32_t)seed * 2654435761u + 1u;
    if (selftest_state == 0)
        selftest_state = 1;
    printf("{\"seed\": %lu", seed);
}

/* Probabilities lean to the ends of the range so runs of 0xff bytes and carries into them occur. */
static int selftest_probability(void)
{
    switch (selftest_below(4)) {
    case 0: return (int)selftest_below(8);
    case 1: return 248 + (int)selftest_below(8);
    default: return (int)selftest_below(256);
    }
}

static int selftest_bitwriter(const char *seed_text)
{
    selftest_seed(seed_text);
    uint32_t count = (uint32_t)strtoul(seed_text, NULL, 10);
    count = count == 0 ? 0 : count <= 3 ? (count - 1) * 1500 : count;
    VP8BitWriter writer;
    if (!VP8BitWriterInit(&writer, 0))
        fail("VP8BitWriterInit failed", NULL);
    printf(", \"ops\": [");
    for (uint32_t i = 0; i < count; i++) {
        uint32_t kind = selftest_below(8);
        if (kind < 5) {
            int prob = selftest_probability();
            int bit = (int)selftest_below(2);
            VP8PutBit(&writer, bit, prob);
            printf("%s[0, %d, %d]", i ? ", " : "", bit, prob);
        } else if (kind < 7) {
            int bits = 1 + (int)selftest_below(24);
            uint32_t value = selftest_next() & ((1u << bits) - 1u);
            VP8PutBits(&writer, value, bits);
            printf("%s[1, %u, %d]", i ? ", " : "", value, bits);
        } else {
            int bits = 1 + (int)selftest_below(8);
            int magnitude = (int)selftest_below(1u << bits);
            int value = selftest_below(2) ? -magnitude : magnitude;
            VP8PutSignedBits(&writer, value, bits);
            printf("%s[2, %d, %d]", i ? ", " : "", value, bits);
        }
    }
    const uint8_t *bytes = VP8BitWriterFinish(&writer);
    if (writer.error)
        fail("the bit writer failed", NULL);
    printf("], \"bytes\": \"");
    for (size_t i = 0; i < VP8BitWriterSize(&writer); i++)
        printf("%02x", bytes[i]);
    printf("\"}\n");
    VP8BitWriterWipeOut(&writer);
    return 0;
}

static void selftest_print_array(const char *name, const uint32_t *values, int count)
{
    printf(", \"%s\": [", name);
    for (int i = 0; i < count; i++)
        printf("%s%u", i ? ", " : "", values[i]);
    printf("]");
}

/* Case 0 is all zeros, 1 a single symbol, 2 and 3 a code past the limit (Fibonacci counts at 15, powers of two at 7);
   later cases mix runs of zeros, runs of one value and random counts, which OptimizeHuffmanForRle rewrites. */
static void selftest_histogram(int index, uint32_t *histogram, int size, int limit)
{
    memset(histogram, 0, (size_t)size * sizeof(*histogram));
    if (index == 0)
        return;
    if (index == 1) {
        histogram[selftest_below((uint32_t)size)] = 1 + selftest_below(1000);
        return;
    }
    if (index == 2 || index == 3) {
        uint32_t a = 1, b = 1;
        int symbols = limit == 7 ? size : 30;
        for (int i = 0; i < symbols; i++) {
            histogram[i] = limit == 7 ? 1u << i : a;
            uint32_t next = a + b;
            a = b;
            b = next;
        }
        return;
    }
    int i = 0;
    while (i < size) {
        int run = 1 + (int)selftest_below(12);
        uint32_t kind = selftest_below(4);
        uint32_t value = kind == 0 ? 0 : kind == 1 ? 1 + selftest_below(8) : 1 + selftest_below(5000);
        for (; run > 0 && i < size; run--, i++)
            histogram[i] = kind == 3 ? selftest_below(2) ? 0 : 1 + selftest_below(300) : value;
    }
}

static int selftest_huffman(const char *seed_text)
{
    static const int sizes[] = { 19, 40, 256, 280 };
    selftest_seed(seed_text);
    printf(", \"cases\": [");
    for (int index = 0; index < 12; index++) {
        int limit = index % 2 == 0 ? 15 : 7;
        int size = limit == 7 ? 19 : sizes[1 + selftest_below(3)];
        uint32_t histogram[280], input[280], symbols[280];
        uint8_t lengths[280] = { 0 }, rle[280];
        uint16_t codes[280] = { 0 };
        HuffmanTree tree[3 * 280];
        HuffmanTreeCode code = { size, lengths, codes };
        selftest_histogram(index, histogram, size, limit);
        memcpy(input, histogram, sizeof(input));
        VP8LCreateHuffmanTree(histogram, limit, rle, tree, &code);
        printf("%s{\"limit\": %d", index ? ", " : "", limit);
        selftest_print_array("histogram", input, size);
        for (int i = 0; i < size; i++)
            symbols[i] = lengths[i];
        selftest_print_array("lengths", symbols, size);
        for (int i = 0; i < size; i++)
            symbols[i] = codes[i];
        selftest_print_array("codes", symbols, size);
        printf("}");
    }
    printf("]}\n");
    return 0;
}

int main(int argc, char **argv)
{
#ifndef WEBP_DISPATCH_ON
    VP8GetCPUInfo = NULL;
#endif
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        int version = WebPGetEncoderVersion();
        printf("libwebp %d.%d.%d optimized-routines %s\n", version >> 16, (version >> 8) & 0xff, version & 0xff,
               WEBP_OPTROUTINES_TAG);
        return 0;
    }
    if (argc == 5 && strcmp(argv[1], "--log-maths") == 0) {
        webp_maths_log_file = fopen(argv[2], "a");
        if (webp_maths_log_file == NULL)
            fail("cannot open the maths log", argv[2]);
        int status = encode(argv[3], argv[4]);
        if (fclose(webp_maths_log_file) != 0)
            fail("cannot write the maths log", argv[2]);
        return status;
    }
    if (argc == 3 && strcmp(argv[1], "--selftest-bitwriter") == 0)
        return selftest_bitwriter(argv[2]);
    if (argc == 3 && strcmp(argv[1], "--selftest-huffman") == 0)
        return selftest_huffman(argv[2]);
    if (argc == 3)
        return encode(argv[1], argv[2]);
    fprintf(stderr, "usage: webp_encode_reference [--log-maths <file>] <case.json> <out.webp> | --version"
                    " | --selftest-bitwriter <seed> | --selftest-huffman <seed>\n");
    return 2;
}
