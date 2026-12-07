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
 *   webp_encode_reference --dump-vp8l <case.json> <out-prefix>
 *                                                   encode a lossless still case and write <out-prefix>.json, the
 *                                                   entropy stage of the crunch configuration libwebp keeps, and
 *                                                   <out-prefix>.argb, the image EncodeImageInternal receives
 *                                                   (little-endian ARGB words); see dump_vp8l below
 *   webp_encode_reference --dump-vp8 <case.json> <out-prefix>
 *                                                   encode a lossy still case and write <out-prefix>.json: the
 *                                                   picture, analysis, first coding pass and final state of the VP8
 *                                                   encoder; see dump_vp8 below
 *   webp_encode_reference --dump-alpha <case.json> <out-prefix>
 *                                                   encode a lossy still case with alpha and write <out-prefix>.json:
 *                                                   its ALPH chunk's method, filter and payload hash; see dump_alpha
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

/* A case option the generator always writes: a missing or misspelled key must not encode at a default. */
static double json_required_number(const Json *object, const char *key)
{
    const Json *value = json_get(object, key);
    if (value == NULL || value->kind == J_NULL)
        fail("case file: options lacks", key);
    return json_number(object, key, 0);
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
    config.quality = (float)json_required_number(options, "quality");
    config.method = (int)json_required_number(options, "effort");
    config.lossless = (int)json_required_number(options, "lossless");
    config.exact = (int)json_required_number(options, "exact");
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
        animation.anim_params.loop_count = (int)json_required_number(options, "loopCount");
        int distance = (int)json_required_number(options, "maxKeyframeDistance");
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

/* --dump-vp8l -------------------------------------------------------------------------------------------------------
 * A second copy of vp8l_enc.c is compiled into this file with its two public functions renamed, so WebPEncode keeps
 * the library's copy (and the link map its member). Inside the copy, macros route the external calls of the entropy
 * stage through recorders:
 *   - VP8LHashChainInit after the first (EncoderInit's) starts an EncodeImageInternal call, and the next
 *     VP8LHashChainFill passes that call's image;
 *   - VP8LGetBackwardReferences on the call's refs_array[0] gives one sub-configuration (lz77 types, do_no_cache,
 *     and the maximum cache bits, MAX_COLOR_CACHE_BITS when the call received 0);
 *   - VP8LGetHistoImageSymbols starts one iteration: its refs, cache bits and histogram count, and the next 5 x count
 *     VP8LCreateHuffmanTree calls at limit 15 are that iteration's GetHuffBitLengthsAndCodes;
 *   - VP8LBitWriterSwap marks the crunch configuration (outside a call) or the iteration (inside one) that became
 *     the best so far, except the closing swap of each loop, which keeps nothing new.
 * The whole encode runs once through the copy (phase 1) to find the configuration EncodeStreamHook keeps, and its
 * output must equal WebPEncode's. EncodeImageInternal then runs alone on that configuration's image and parameters
 * into a fresh VP8LBitWriter (phase 2), which gives the kept iteration and entropySha256.
 *
 * <out-prefix>.json: {"width", "height", "quality", "method", "transforms": ["color-indexing", "subtract-green",
 * "predictor", "cross-color" in the order they are applied], "paletteSize", "cacheBits" (the value
 * EncodeImageInternal receives: 0 searches up to MAX_COLOR_CACHE_BITS, a palette sets it), "cacheBitsKept",
 * "histoBits", "subConfigs": [[lz77 types, do_no_cache], ...], "groups", "transformBits" (predictor),
 * "crossColorTransformBits", "refsSha256" ((kind, length, value) little-endian int32 triples of the kept refs),
 * "codeLengthsSha256" (the kept iteration's five code lengths per group as GetHuffBitLengthsAndCodes builds them, a
 * byte each), "entropySha256" (the bytes of the fresh writer after VP8LBitWriterFinish), "outputSha256" (WebPEncode's
 * VP8L chunk payload)}.
 */
#include "src/dsp/lossless.h"
#include "src/dsp/lossless_common.h"
#include "src/enc/backward_references_enc.h"
#include "src/enc/histogram_enc.h"
#include "src/enc/vp8i_enc.h"
#include "src/enc/vp8li_enc.h"
#include "src/utils/palette.h"
#include "src/utils/thread_utils.h"
#include "src/utils/utils.h"
#include "src/webp/format_constants.h"

typedef struct {
    uint32_t h[8];
    uint8_t block[64];
    size_t used;
    uint64_t length;
} Sha256;

static const uint32_t sha256_k[64] = {
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98,
    0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786,
    0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8,
    0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
    0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819,
    0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a,
    0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7,
    0xc67178f2};

static void sha256_init(Sha256 *s)
{
    static const uint32_t initial[8] = {0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
                                        0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
    memcpy(s->h, initial, sizeof(initial));
    s->used = 0;
    s->length = 0;
}

#define SHA256_ROTR(x, n) (((x) >> (n)) | ((x) << (32 - (n))))

static void sha256_compress(Sha256 *s)
{
    uint32_t w[64], v[8];
    for (int i = 0; i < 16; i++)
        w[i] = (uint32_t)s->block[4 * i] << 24 | (uint32_t)s->block[4 * i + 1] << 16 |
               (uint32_t)s->block[4 * i + 2] << 8 | s->block[4 * i + 3];
    for (int i = 16; i < 64; i++) {
        uint32_t s0 = SHA256_ROTR(w[i - 15], 7) ^ SHA256_ROTR(w[i - 15], 18) ^ (w[i - 15] >> 3);
        uint32_t s1 = SHA256_ROTR(w[i - 2], 17) ^ SHA256_ROTR(w[i - 2], 19) ^ (w[i - 2] >> 10);
        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
    }
    memcpy(v, s->h, sizeof(v));
    for (int i = 0; i < 64; i++) {
        uint32_t t1 = v[7] + (SHA256_ROTR(v[4], 6) ^ SHA256_ROTR(v[4], 11) ^ SHA256_ROTR(v[4], 25)) +
                      ((v[4] & v[5]) ^ (~v[4] & v[6])) + sha256_k[i] + w[i];
        uint32_t t2 = (SHA256_ROTR(v[0], 2) ^ SHA256_ROTR(v[0], 13) ^ SHA256_ROTR(v[0], 22)) +
                      ((v[0] & v[1]) ^ (v[0] & v[2]) ^ (v[1] & v[2]));
        memmove(v + 1, v, 7 * sizeof(uint32_t));
        v[4] += t1;
        v[0] = t1 + t2;
    }
    for (int i = 0; i < 8; i++)
        s->h[i] += v[i];
}

static void sha256_update(Sha256 *s, const void *data, size_t size)
{
    const uint8_t *bytes = data;
    s->length += size;
    while (size-- > 0) {
        s->block[s->used++] = *bytes++;
        if (s->used == 64) {
            sha256_compress(s);
            s->used = 0;
        }
    }
}

static void sha256_hex(Sha256 *s, char out[65])
{
    uint64_t bits = s->length * 8;
    uint8_t pad = 0x80, zero = 0, length[8];
    sha256_update(s, &pad, 1);
    while (s->used != 56)
        sha256_update(s, &zero, 1);
    for (int i = 0; i < 8; i++)
        length[i] = (uint8_t)(bits >> (56 - 8 * i));
    sha256_update(s, length, 8);
    for (int i = 0; i < 8; i++)
        sprintf(out + 8 * i, "%08x", s->h[i]);
}

static void sha256_hex_of(const void *data, size_t size, char out[65])
{
    Sha256 s;
    sha256_init(&s);
    sha256_update(&s, data, size);
    sha256_hex(&s, out);
}

#define DUMP_MAX_CALLS 16
#define DUMP_MAX_ITERATIONS 8
#define DUMP_MAX_SWAPS 64

typedef struct {
    uint32_t *argb;
    int width, height, quality, low_effort, cache_bits_max, histo_bits, sub_configs;
    int lz77[2], do_no_cache[2];
    const VP8LBackwardRefs *main_refs;
} DumpCall;

typedef struct {
    int cache_bits, groups, lengths_left;
    char refs[65];
    Sha256 lengths;
} DumpIteration;

static struct {
    int phase; /* 0 off, 1 the copy's whole encode, 2 EncodeImageInternal alone */
    int hash_inits, in_call, await_fill;
    int calls;
    DumpCall call[DUMP_MAX_CALLS];
    int iterations;
    DumpIteration iteration[DUMP_MAX_ITERATIONS];
    int swaps;
    int swap_at[DUMP_MAX_SWAPS];
} dump;

static int dump_hash_chain_init(VP8LHashChain *const p, int size);
static int dump_hash_chain_fill(VP8LHashChain *const p, int quality, const uint32_t *const argb, int xsize, int ysize,
                                int low_effort, const WebPPicture *const pic, int percent_range, int *const percent);
static void dump_hash_chain_clear(VP8LHashChain *const p);
static int dump_get_backward_references(int width, int height, const uint32_t *const argb, int quality,
                                        int low_effort, int lz77_types_to_try, int cache_bits_max, int do_no_cache,
                                        const VP8LHashChain *const hash_chain, VP8LBackwardRefs *const refs,
                                        int *const cache_bits_best, const WebPPicture *const pic, int percent_range,
                                        int *const percent);
static int dump_get_histo_image_symbols(int xsize, int ysize, const VP8LBackwardRefs *const refs, int quality,
                                        int low_effort, int histogram_bits, int cache_bits,
                                        VP8LHistogramSet *const image_histo, VP8LHistogram *const tmp_histo,
                                        uint32_t *const histogram_symbols, const WebPPicture *const pic,
                                        int percent_range, int *const percent);
static void dump_create_huffman_tree(uint32_t *const histogram, int tree_depth_limit, uint8_t *const buf_rle,
                                     HuffmanTree *const huff_tree, HuffmanTreeCode *const huff_code);
static void dump_bit_writer_swap(VP8LBitWriter *const src, VP8LBitWriter *const dst);

#define VP8LEncodeStream dump_VP8LEncodeStream
#define VP8LEncodeImage dump_VP8LEncodeImage
#define VP8LHashChainInit dump_hash_chain_init
#define VP8LHashChainFill dump_hash_chain_fill
#define VP8LHashChainClear dump_hash_chain_clear
#define VP8LGetBackwardReferences dump_get_backward_references
#define VP8LGetHistoImageSymbols dump_get_histo_image_symbols
#define VP8LCreateHuffmanTree dump_create_huffman_tree
#define VP8LBitWriterSwap dump_bit_writer_swap
#include "src/enc/vp8l_enc.c"
#undef VP8LEncodeStream
#undef VP8LEncodeImage
#undef VP8LHashChainInit
#undef VP8LHashChainFill
#undef VP8LHashChainClear
#undef VP8LGetBackwardReferences
#undef VP8LGetHistoImageSymbols
#undef VP8LCreateHuffmanTree
#undef VP8LBitWriterSwap

static void dump_swap(void)
{
    if (dump.swaps == DUMP_MAX_SWAPS)
        fail("--dump-vp8l: too many bit writer swaps", NULL);
    dump.swap_at[dump.swaps++] = dump.phase == 1 ? dump.calls - 1 : dump.iterations - 1;
}

/* The last swap of a loop is its closing swap; the swap before it marks what the loop kept. */
static int dump_kept(void)
{
    if (dump.swaps < 2)
        fail("--dump-vp8l: no candidate was kept", NULL);
    return dump.swap_at[dump.swaps - 2];
}

static int dump_hash_chain_init(VP8LHashChain *const p, int size)
{
    if (dump.phase == 1 && ++dump.hash_inits > 1) {
        if (dump.calls == DUMP_MAX_CALLS)
            fail("--dump-vp8l: too many crunch configurations", NULL);
        memset(&dump.call[dump.calls++], 0, sizeof(DumpCall));
        dump.in_call = 1;
        dump.await_fill = 1;
    }
    return VP8LHashChainInit(p, size);
}

static int dump_hash_chain_fill(VP8LHashChain *const p, int quality, const uint32_t *const argb, int xsize, int ysize,
                                int low_effort, const WebPPicture *const pic, int percent_range, int *const percent)
{
    if (dump.phase == 1 && dump.await_fill) {
        DumpCall *call = &dump.call[dump.calls - 1];
        call->argb = malloc((size_t)xsize * ysize * sizeof(uint32_t));
        memcpy(call->argb, argb, (size_t)xsize * ysize * sizeof(uint32_t));
        call->width = xsize;
        call->height = ysize;
        call->quality = quality;
        call->low_effort = low_effort;
        dump.await_fill = 0;
    }
    return VP8LHashChainFill(p, quality, argb, xsize, ysize, low_effort, pic, percent_range, percent);
}

static void dump_hash_chain_clear(VP8LHashChain *const p)
{
    if (dump.phase == 1)
        dump.in_call = 0;
    VP8LHashChainClear(p);
}

static int dump_get_backward_references(int width, int height, const uint32_t *const argb, int quality,
                                        int low_effort, int lz77_types_to_try, int cache_bits_max, int do_no_cache,
                                        const VP8LHashChain *const hash_chain, VP8LBackwardRefs *const refs,
                                        int *const cache_bits_best, const WebPPicture *const pic, int percent_range,
                                        int *const percent)
{
    if (dump.phase == 1 && dump.in_call) {
        DumpCall *call = &dump.call[dump.calls - 1];
        if (call->main_refs == NULL)
            call->main_refs = refs;
        if (refs == call->main_refs) {
            if (call->sub_configs == 2)
                fail("--dump-vp8l: more than two sub-configurations", NULL);
            call->lz77[call->sub_configs] = lz77_types_to_try;
            call->do_no_cache[call->sub_configs++] = do_no_cache;
            call->cache_bits_max = cache_bits_max;
        }
    }
    return VP8LGetBackwardReferences(width, height, argb, quality, low_effort, lz77_types_to_try, cache_bits_max,
                                     do_no_cache, hash_chain, refs, cache_bits_best, pic, percent_range, percent);
}

static int dump_get_histo_image_symbols(int xsize, int ysize, const VP8LBackwardRefs *const refs, int quality,
                                        int low_effort, int histogram_bits, int cache_bits,
                                        VP8LHistogramSet *const image_histo, VP8LHistogram *const tmp_histo,
                                        uint32_t *const histogram_symbols, const WebPPicture *const pic,
                                        int percent_range, int *const percent)
{
    int ok = VP8LGetHistoImageSymbols(xsize, ysize, refs, quality, low_effort, histogram_bits, cache_bits,
                                      image_histo, tmp_histo, histogram_symbols, pic, percent_range, percent);
    if (dump.phase == 1 && dump.in_call)
        dump.call[dump.calls - 1].histo_bits = histogram_bits;
    if (dump.phase == 2) {
        if (dump.iterations == DUMP_MAX_ITERATIONS)
            fail("--dump-vp8l: too many iterations", NULL);
        DumpIteration *iteration = &dump.iteration[dump.iterations++];
        iteration->cache_bits = cache_bits;
        iteration->groups = image_histo->size;
        iteration->lengths_left = 5 * image_histo->size;
        sha256_init(&iteration->lengths);
        Sha256 hash;
        sha256_init(&hash);
        for (VP8LRefsCursor c = VP8LRefsCursorInit(refs); VP8LRefsCursorOk(&c); VP8LRefsCursorNext(&c)) {
            const int32_t triple[3] = {c.cur_pos->mode, c.cur_pos->len, (int32_t)c.cur_pos->argb_or_distance};
            uint8_t bytes[12];
            for (int i = 0; i < 12; i++)
                bytes[i] = (uint8_t)((uint32_t)triple[i / 4] >> (8 * (i % 4)));
            sha256_update(&hash, bytes, sizeof(bytes));
        }
        sha256_hex(&hash, iteration->refs);
    }
    return ok;
}

static void dump_create_huffman_tree(uint32_t *const histogram, int tree_depth_limit, uint8_t *const buf_rle,
                                     HuffmanTree *const huff_tree, HuffmanTreeCode *const huff_code)
{
    VP8LCreateHuffmanTree(histogram, tree_depth_limit, buf_rle, huff_tree, huff_code);
    if (dump.phase == 2 && dump.iterations > 0 && tree_depth_limit == 15) {
        DumpIteration *iteration = &dump.iteration[dump.iterations - 1];
        if (iteration->lengths_left > 0) {
            sha256_update(&iteration->lengths, huff_code->code_lengths, (size_t)huff_code->num_symbols);
            iteration->lengths_left--;
        }
    }
}

static void dump_bit_writer_swap(VP8LBitWriter *const src, VP8LBitWriter *const dst)
{
    if (dump.phase == 2 || (dump.phase == 1 && !dump.in_call))
        dump_swap();
    VP8LBitWriterSwap(src, dst);
}

static int dump_vp8l(const char *case_file, const char *prefix)
{
    size_t size;
    char *text = (char *)read_file(case_file, &size);
    Json root;
    json_text = text;
    json_value(&root);
    const Json *options = json_get(&root, "options");
    const Json *source = json_get(&root, "source");
    const Json *format = json_get(&root, "format");
    int bgra = format != NULL && format->kind == J_STRING && strcmp(format->string, "Bgra8") == 0;
    if (root.kind != J_OBJECT || source == NULL || source->kind != J_STRING || !json_number(options, "lossless", 0))
        fail("--dump-vp8l needs a lossless still case", case_file);

    WebPConfig config;
    if (!WebPConfigInit(&config))
        fail("WebPConfigInit failed", NULL);
    config.quality = (float)json_number(options, "quality", 75);
    config.method = (int)json_number(options, "effort", 4);
    config.lossless = 1;
    config.exact = (int)json_number(options, "exact", 0);
    if (!WebPValidateConfig(&config))
        fail("the case's options give an invalid WebPConfig", NULL);
    int width, height;
    uint8_t *pixels = read_pam(case_path(case_file, source->string), bgra, &width, &height);

    WebPAuxStats stats;
    WebPPicture library;
    import_picture(&library, pixels, width, height, bgra);
    WebPMemoryWriter expected;
    WebPMemoryWriterInit(&expected);
    library.writer = WebPMemoryWrite;
    library.custom_ptr = &expected;
    library.stats = &stats;
    if (!WebPEncode(&config, &library))
        fail("WebPEncode failed", NULL);
    WebPPictureFree(&library);
    if (expected.size < 20 || memcmp(expected.mem + 12, "VP8L", 4) != 0)
        fail("--dump-vp8l: WebPEncode did not write a simple VP8L file", NULL);
    size_t payload = (size_t)expected.mem[16] | (size_t)expected.mem[17] << 8 | (size_t)expected.mem[18] << 16 |
                     (size_t)expected.mem[19] << 24;

    WebPPicture copy;
    import_picture(&copy, pixels, width, height, bgra);
    if (!config.exact)
        WebPReplaceTransparentPixels(&copy, 0x000000);
    WebPMemoryWriter actual;
    WebPMemoryWriterInit(&actual);
    copy.writer = WebPMemoryWrite;
    copy.custom_ptr = &actual;
    memset(&dump, 0, sizeof(dump));
    dump.phase = 1;
    if (!dump_VP8LEncodeImage(&config, &copy))
        fail("--dump-vp8l: the copy of vp8l_enc.c failed", NULL);
    dump.phase = 0;
    WebPPictureFree(&copy);
    if (actual.size != expected.size || memcmp(actual.mem, expected.mem, actual.size) != 0)
        fail("--dump-vp8l: the copy of vp8l_enc.c does not write WebPEncode's bytes", NULL);
    const DumpCall *call = &dump.call[dump_kept()];

    const int pixel_count = call->width * call->height;
    VP8LHashChain chain;
    VP8LBackwardRefs refs[4];
    if (!VP8LHashChainInit(&chain, pixel_count))
        fail("VP8LHashChainInit failed", NULL);
    for (int i = 0; i < 4; i++)
        VP8LBackwardRefsInit(&refs[i], (pixel_count - 1) / MAX_REFS_BLOCK_PER_IMAGE + 1);
    CrunchConfig crunch;
    memset(&crunch, 0, sizeof(crunch));
    crunch.sub_configs_size = call->sub_configs;
    for (int j = 0; j < call->sub_configs; j++) {
        crunch.sub_configs[j].lz77 = call->lz77[j];
        crunch.sub_configs[j].do_no_cache = call->do_no_cache[j];
    }
    const int cache_bits_in = call->cache_bits_max == MAX_COLOR_CACHE_BITS ? 0 : call->cache_bits_max;
    int cache_bits = cache_bits_in, hdr_size = 0, data_size = 0, percent = 0;
    VP8LBitWriter writer;
    WebPPicture progress;
    if (!VP8LBitWriterInit(&writer, 0) || !WebPPictureInit(&progress))
        fail("--dump-vp8l: out of memory", NULL);
    dump.phase = 2;
    dump.swaps = 0;
    if (!EncodeImageInternal(&writer, call->argb, &chain, refs, call->width, call->height, call->quality,
                             call->low_effort, &crunch, &cache_bits, call->histo_bits, 0, &hdr_size, &data_size,
                             &progress, 100, &percent))
        fail("--dump-vp8l: EncodeImageInternal failed", NULL);
    dump.phase = 0;
    const DumpIteration *kept = &dump.iteration[dump_kept()];
    if (kept->cache_bits != cache_bits || kept->lengths_left != 0)
        fail("--dump-vp8l: the kept iteration does not match EncodeImageInternal's result", NULL);
    uint8_t *entropy = VP8LBitWriterFinish(&writer);
    char entropy_sha[65], output_sha[65], lengths_sha[65];
    sha256_hex_of(entropy, VP8LBitWriterNumBytes(&writer), entropy_sha);
    sha256_hex_of(expected.mem + 20, payload, output_sha);
    Sha256 lengths = kept->lengths;
    sha256_hex(&lengths, lengths_sha);

    size_t prefix_length = strlen(prefix);
    char *path = malloc(prefix_length + 6);
    sprintf(path, "%s.argb", prefix);
    FILE *out = fopen(path, "wb");
    for (int i = 0; out != NULL && i < pixel_count; i++) {
        const uint8_t word[4] = {(uint8_t)call->argb[i], (uint8_t)(call->argb[i] >> 8),
                                 (uint8_t)(call->argb[i] >> 16), (uint8_t)(call->argb[i] >> 24)};
        fwrite(word, 1, 4, out);
    }
    if (out == NULL || fclose(out) != 0)
        fail("cannot write", path);
    sprintf(path, "%s.json", prefix);
    out = fopen(path, "w");
    if (out == NULL)
        fail("cannot write", path);
    static const char *const names[] = {"color-indexing", "subtract-green", "predictor", "cross-color"};
    static const int bits[] = {8, 4, 1, 2};
    fprintf(out, "{\"width\": %d, \"height\": %d, \"quality\": %d, \"method\": %d, \"transforms\": [", call->width,
            call->height, call->quality, config.method);
    for (int i = 0, first = 1; i < 4; i++) {
        if (stats.lossless_features & bits[i]) {
            fprintf(out, "%s\"%s\"", first ? "" : ", ", names[i]);
            first = 0;
        }
    }
    fprintf(out, "], \"paletteSize\": %d, \"cacheBits\": %d, \"cacheBitsKept\": %d, \"histoBits\": %d, \"subConfigs\": [",
            stats.palette_size, cache_bits_in, cache_bits, call->histo_bits);
    for (int j = 0; j < call->sub_configs; j++)
        fprintf(out, "%s[%d, %d]", j ? ", " : "", call->lz77[j], call->do_no_cache[j]);
    fprintf(out,
            "], \"groups\": %d, \"transformBits\": %d, \"crossColorTransformBits\": %d, \"refsSha256\": \"%s\", "
            "\"codeLengthsSha256\": \"%s\", \"entropySha256\": \"%s\", \"outputSha256\": \"%s\"}\n",
            kept->groups, stats.transform_bits, stats.cross_color_transform_bits, kept->refs, lengths_sha,
            entropy_sha, output_sha);
    if (fclose(out) != 0)
        fail("cannot write", path);

    VP8LBitWriterWipeOut(&writer);
    VP8LHashChainClear(&chain);
    for (int i = 0; i < 4; i++)
        VP8LBackwardRefsClear(&refs[i]);
    for (int i = 0; i < dump.calls; i++)
        free(dump.call[i].argb);
    WebPMemoryWriterClear(&expected);
    WebPMemoryWriterClear(&actual);
    free(path);
    free(pixels);
    free(text);
    return 0;
}

/* --dump-vp8 --------------------------------------------------------------------------------------------------------
 * Second copies of webp_enc.c and frame_enc.c are compiled into this file with their public functions renamed, so
 * WebPEncode keeps the library's copies. Inside the copies, macros route these calls through recorders:
 *   - VP8EncAnalyze hashes the YUVA planes the encoder starts from (after the conversion and, with exact off,
 *     WebPCleanupTransparentArea);
 *   - the first VP8SetSegmentParams opens the first coding pass, and the VP8CalculateLevelCosts of its ResetStats
 *     records the segments, the segment map, the segment parameters and the coefficient probabilities;
 *   - from there VP8Decimate hashes each macroblock's decision until the next VP8CalculateLevelCosts or
 *     VP8SetSegmentParams: the token loop's first probability refresh, the end of StatLoop's first pass, or the
 *     next pass, whichever comes first;
 *   - VP8EncWrite records the final decisions, probabilities, filter levels and token partition sizes.
 * The copy's output must equal WebPEncode's.
 *
 * <out-prefix>.json: {"width", "height", "quality", "method", "yuvaSha256" (the Y, U and V rows packed, then A
 * when the picture has an alpha plane), "segments", "segmentMapSha256" (one byte per macroblock in raster order),
 * "baseQuant", "dq": [y1 dc, y2 dc, y2 ac, uv dc, uv ac], "segmentParams": [{"quant", "fstrength", "maxEdge",
 * "minDisto", "alpha", "beta", "lambdaI16", "lambdaI4", "lambdaUv", "lambdaMode", "lambdaTrellis", "tlambda",
 * "lambdaTrellisI16", "lambdaTrellisI4", "lambdaTrellisUv", "i4Penalty", "matricesSha256"} per segment] (matrices
 * y1, y2 and uv, each q, iq, bias, zthresh and sharpen, as little-endian int32), "probas": [the 1056 coefficient
 * probabilities in type, band, context, probability order], "firstPassMacroblocks", "firstPassModesSha256",
 * "final": {"modesSha256", "probasSha256", "filterLevels": [per segment], "filterLevel", "simple", "sharpness",
 * "skipProba" (-1 when unused), "partitionSizes": [partition 0, then each token partition]}}. A macroblock's
 * decision hashes as 20 bytes: type (0 i4x4, 1 i16x16), uv mode, skip, segment, then its 16 intra modes row by row.
 */
#include "src/enc/cost_enc.h"

static struct {
    int state; /* 0 before the first pass, 1 awaiting its ResetStats, 2 recording decisions, 3 done */
    char yuva[65], segment_map[65], first_modes_sha[65], final_modes[65], final_probas[65];
    int segments, base_quant, dq[5];
    VP8SegmentInfo dqm[NUM_MB_SEGMENTS];
    uint8_t probas[NUM_TYPES * NUM_BANDS * NUM_CTX * NUM_PROBAS];
    int first_count;
    Sha256 first_modes;
    VP8Encoder *enc;
    int filter_levels[NUM_MB_SEGMENTS], filter_level, simple, sharpness, skip_proba, parts;
    size_t part_sizes[MAX_NUM_PARTITIONS];
} vp8dump;

static void dump_vp8_mb(Sha256 *hash, const VP8Encoder *enc, int x, int y)
{
    const VP8MBInfo *mb = &enc->mb_info[y * enc->mb_w + x];
    const uint8_t *preds = enc->preds + 4 * y * enc->preds_w + 4 * x;
    uint8_t bytes[20] = {(uint8_t)mb->type, (uint8_t)mb->uv_mode, (uint8_t)mb->skip, (uint8_t)mb->segment};
    for (int r = 0; r < 4; r++)
        memcpy(bytes + 4 + 4 * r, preds + r * enc->preds_w, 4);
    sha256_update(hash, bytes, sizeof(bytes));
}

static void dump_vp8_int32(Sha256 *hash, uint32_t value)
{
    const uint8_t bytes[4] = {(uint8_t)value, (uint8_t)(value >> 8), (uint8_t)(value >> 16), (uint8_t)(value >> 24)};
    sha256_update(hash, bytes, 4);
}

static int dump_vp8_analyze(VP8Encoder *const enc)
{
    const WebPPicture *pic = enc->pic;
    const int uv_width = (pic->width + 1) >> 1, uv_height = (pic->height + 1) >> 1;
    Sha256 hash;
    sha256_init(&hash);
    for (int y = 0; y < pic->height; y++)
        sha256_update(&hash, pic->y + y * pic->y_stride, pic->width);
    for (int y = 0; y < uv_height; y++)
        sha256_update(&hash, pic->u + y * pic->uv_stride, uv_width);
    for (int y = 0; y < uv_height; y++)
        sha256_update(&hash, pic->v + y * pic->uv_stride, uv_width);
    for (int y = 0; pic->a != NULL && y < pic->height; y++)
        sha256_update(&hash, pic->a + y * pic->a_stride, pic->width);
    sha256_hex(&hash, vp8dump.yuva);
    return VP8EncAnalyze(enc);
}

static void dump_vp8_set_segment_params(VP8Encoder *const enc, float quality)
{
    VP8SetSegmentParams(enc, quality);
    if (vp8dump.state == 0) {
        vp8dump.state = 1;
        vp8dump.enc = enc;
    } else if (vp8dump.state == 2) {
        vp8dump.state = 3;
    }
}

static void dump_vp8_level_costs(VP8EncProba *const proba)
{
    VP8CalculateLevelCosts(proba);
    if (vp8dump.state == 2) {
        vp8dump.state = 3;
    } else if (vp8dump.state == 1) {
        const VP8Encoder *enc = vp8dump.enc;
        const int mbs = enc->mb_w * enc->mb_h;
        uint8_t *map = malloc((size_t)mbs);
        for (int i = 0; i < mbs; i++)
            map[i] = (uint8_t)enc->mb_info[i].segment;
        sha256_hex_of(map, (size_t)mbs, vp8dump.segment_map);
        free(map);
        vp8dump.segments = enc->segment_hdr.num_segments;
        vp8dump.base_quant = enc->base_quant;
        vp8dump.dq[0] = enc->dq_y1_dc;
        vp8dump.dq[1] = enc->dq_y2_dc;
        vp8dump.dq[2] = enc->dq_y2_ac;
        vp8dump.dq[3] = enc->dq_uv_dc;
        vp8dump.dq[4] = enc->dq_uv_ac;
        memcpy(vp8dump.dqm, enc->dqm, sizeof(vp8dump.dqm));
        memcpy(vp8dump.probas, proba->coeffs, sizeof(vp8dump.probas));
        sha256_init(&vp8dump.first_modes);
        vp8dump.state = 2;
    }
}

static int dump_vp8_decimate(VP8EncIterator *WEBP_RESTRICT const it, VP8ModeScore *WEBP_RESTRICT const rd,
                             VP8RDLevel rd_opt)
{
    const int skipped = VP8Decimate(it, rd, rd_opt);
    if (vp8dump.state == 2) {
        dump_vp8_mb(&vp8dump.first_modes, it->enc, it->x, it->y);
        vp8dump.first_count++;
    }
    return skipped;
}

static int dump_vp8_enc_write(VP8Encoder *const enc)
{
    Sha256 hash;
    sha256_init(&hash);
    for (int y = 0; y < enc->mb_h; y++)
        for (int x = 0; x < enc->mb_w; x++)
            dump_vp8_mb(&hash, enc, x, y);
    sha256_hex(&hash, vp8dump.final_modes);
    sha256_hex_of(enc->proba.coeffs, sizeof(enc->proba.coeffs), vp8dump.final_probas);
    for (int s = 0; s < NUM_MB_SEGMENTS; s++)
        vp8dump.filter_levels[s] = enc->dqm[s].fstrength;
    vp8dump.filter_level = enc->filter_hdr.level;
    vp8dump.simple = enc->filter_hdr.simple;
    vp8dump.sharpness = enc->filter_hdr.sharpness;
    vp8dump.skip_proba = enc->proba.use_skip_proba ? enc->proba.skip_proba : -1;
    vp8dump.parts = enc->num_parts;
    for (int p = 0; p < enc->num_parts; p++)
        vp8dump.part_sizes[p] = VP8BitWriterSize(enc->parts + p);
    return VP8EncWrite(enc);
}

#define VP8EncLoop dump_VP8EncLoop
#define VP8EncTokenLoop dump_VP8EncTokenLoop
#define VP8EncAnalyze dump_vp8_analyze
#define VP8EncWrite dump_vp8_enc_write
#define VP8SetSegmentParams dump_vp8_set_segment_params
#define VP8CalculateLevelCosts dump_vp8_level_costs
#define VP8Decimate dump_vp8_decimate
#define GetPSNR dump_frame_GetPSNR
#define VP8Cat3 dump_VP8Cat3
#define VP8Cat4 dump_VP8Cat4
#define VP8Cat5 dump_VP8Cat5
#define VP8Cat6 dump_VP8Cat6
#include "src/enc/frame_enc.c"
#undef GetPSNR
#undef VP8Cat3
#undef VP8Cat4
#undef VP8Cat5
#undef VP8Cat6
int dump_WebPEncodingSetError(const WebPPicture *const pic, WebPEncodingError error);
int dump_WebPReportProgress(const WebPPicture *const pic, int percent, int *const percent_store);
#define WebPEncode dump_WebPEncode
#define WebPGetEncoderVersion dump_WebPGetEncoderVersion
#define WebPEncodingSetError dump_WebPEncodingSetError
#define WebPReportProgress dump_WebPReportProgress
#include "src/enc/webp_enc.c"
#undef WebPEncode
#undef WebPGetEncoderVersion
#undef WebPEncodingSetError
#undef WebPReportProgress
#undef VP8EncLoop
#undef VP8EncTokenLoop
#undef VP8EncAnalyze
#undef VP8EncWrite
#undef VP8SetSegmentParams
#undef VP8CalculateLevelCosts
#undef VP8Decimate

static int dump_vp8(const char *case_file, const char *prefix)
{
    size_t size;
    char *text = (char *)read_file(case_file, &size);
    Json root;
    json_text = text;
    json_value(&root);
    const Json *options = json_get(&root, "options");
    const Json *source = json_get(&root, "source");
    const Json *format = json_get(&root, "format");
    int bgra = format != NULL && format->kind == J_STRING && strcmp(format->string, "Bgra8") == 0;
    if (root.kind != J_OBJECT || source == NULL || source->kind != J_STRING || json_number(options, "lossless", 0))
        fail("--dump-vp8 needs a lossy still case", case_file);

    WebPConfig config;
    if (!WebPConfigInit(&config))
        fail("WebPConfigInit failed", NULL);
    config.quality = (float)json_number(options, "quality", 75);
    config.method = (int)json_number(options, "effort", 4);
    config.lossless = 0;
    config.exact = (int)json_number(options, "exact", 0);
    if (!WebPValidateConfig(&config))
        fail("the case's options give an invalid WebPConfig", NULL);
    int width, height;
    uint8_t *pixels = read_pam(case_path(case_file, source->string), bgra, &width, &height);

    WebPPicture library;
    import_picture(&library, pixels, width, height, bgra);
    WebPMemoryWriter expected;
    WebPMemoryWriterInit(&expected);
    library.writer = WebPMemoryWrite;
    library.custom_ptr = &expected;
    if (!WebPEncode(&config, &library))
        fail("WebPEncode failed", NULL);
    WebPPictureFree(&library);

    WebPPicture copy;
    import_picture(&copy, pixels, width, height, bgra);
    WebPMemoryWriter actual;
    WebPMemoryWriterInit(&actual);
    copy.writer = WebPMemoryWrite;
    copy.custom_ptr = &actual;
    memset(&vp8dump, 0, sizeof(vp8dump));
    if (!dump_WebPEncode(&config, &copy))
        fail("--dump-vp8: the copy of webp_enc.c failed", NULL);
    WebPPictureFree(&copy);
    if (actual.size != expected.size || memcmp(actual.mem, expected.mem, actual.size) != 0)
        fail("--dump-vp8: the copy of webp_enc.c does not write WebPEncode's bytes", NULL);
    if (vp8dump.state < 2)
        fail("--dump-vp8: no coding pass was recorded", NULL);
    sha256_hex(&vp8dump.first_modes, vp8dump.first_modes_sha);

    size_t offset = 12;
    while (offset + 8 <= expected.size && memcmp(expected.mem + offset, "VP8 ", 4) != 0) {
        const size_t chunk = (size_t)expected.mem[offset + 4] | (size_t)expected.mem[offset + 5] << 8 |
                             (size_t)expected.mem[offset + 6] << 16 | (size_t)expected.mem[offset + 7] << 24;
        offset += 8 + chunk + (chunk & 1);
    }
    if (offset + 11 > expected.size)
        fail("--dump-vp8: WebPEncode wrote no VP8 chunk", NULL);
    const uint32_t tag = (uint32_t)expected.mem[offset + 8] | (uint32_t)expected.mem[offset + 9] << 8 |
                         (uint32_t)expected.mem[offset + 10] << 16;
    const unsigned partition0 = (tag >> 5) & 0x7ffff;

    size_t prefix_length = strlen(prefix);
    char *path = malloc(prefix_length + 6);
    sprintf(path, "%s.json", prefix);
    FILE *out = fopen(path, "w");
    if (out == NULL)
        fail("cannot write", path);
    fprintf(out,
            "{\"width\": %d, \"height\": %d, \"quality\": %d, \"method\": %d, \"yuvaSha256\": \"%s\", \"segments\": %d, "
            "\"segmentMapSha256\": \"%s\", \"baseQuant\": %d, \"dq\": [%d, %d, %d, %d, %d], \"segmentParams\": [",
            width, height, (int)config.quality, config.method, vp8dump.yuva, vp8dump.segments, vp8dump.segment_map,
            vp8dump.base_quant, vp8dump.dq[0], vp8dump.dq[1], vp8dump.dq[2], vp8dump.dq[3], vp8dump.dq[4]);
    for (int s = 0; s < vp8dump.segments; s++) {
        const VP8SegmentInfo *m = &vp8dump.dqm[s];
        Sha256 hash;
        char matrices[65];
        sha256_init(&hash);
        const VP8Matrix *const matrix[3] = {&m->y1, &m->y2, &m->uv};
        for (int k = 0; k < 3; k++) {
            for (int i = 0; i < 16; i++)
                dump_vp8_int32(&hash, matrix[k]->q[i]);
            for (int i = 0; i < 16; i++)
                dump_vp8_int32(&hash, matrix[k]->iq[i]);
            for (int i = 0; i < 16; i++)
                dump_vp8_int32(&hash, matrix[k]->bias[i]);
            for (int i = 0; i < 16; i++)
                dump_vp8_int32(&hash, matrix[k]->zthresh[i]);
            for (int i = 0; i < 16; i++)
                dump_vp8_int32(&hash, matrix[k]->sharpen[i]);
        }
        sha256_hex(&hash, matrices);
        fprintf(out,
                "%s{\"quant\": %d, \"fstrength\": %d, \"maxEdge\": %d, \"minDisto\": %d, \"alpha\": %d, \"beta\": %d, "
                "\"lambdaI16\": %d, \"lambdaI4\": %d, \"lambdaUv\": %d, \"lambdaMode\": %d, \"lambdaTrellis\": %d, "
                "\"tlambda\": %d, \"lambdaTrellisI16\": %d, \"lambdaTrellisI4\": %d, \"lambdaTrellisUv\": %d, "
                "\"i4Penalty\": %lld, \"matricesSha256\": \"%s\"}",
                s ? ", " : "", m->quant, m->fstrength, m->max_edge, m->min_disto, m->alpha, m->beta, m->lambda_i16,
                m->lambda_i4, m->lambda_uv, m->lambda_mode, m->lambda_trellis, m->tlambda, m->lambda_trellis_i16,
                m->lambda_trellis_i4, m->lambda_trellis_uv, (long long)m->i4_penalty, matrices);
    }
    fprintf(out, "], \"probas\": [");
    for (size_t i = 0; i < sizeof(vp8dump.probas); i++)
        fprintf(out, "%s%d", i ? ", " : "", vp8dump.probas[i]);
    fprintf(out,
            "], \"firstPassMacroblocks\": %d, \"firstPassModesSha256\": \"%s\", \"final\": {\"modesSha256\": \"%s\", "
            "\"probasSha256\": \"%s\", \"filterLevels\": [",
            vp8dump.first_count, vp8dump.first_modes_sha, vp8dump.final_modes, vp8dump.final_probas);
    for (int s = 0; s < vp8dump.segments; s++)
        fprintf(out, "%s%d", s ? ", " : "", vp8dump.filter_levels[s]);
    fprintf(out, "], \"filterLevel\": %d, \"simple\": %d, \"sharpness\": %d, \"skipProba\": %d, \"partitionSizes\": [%u",
            vp8dump.filter_level, vp8dump.simple, vp8dump.sharpness, vp8dump.skip_proba, partition0);
    for (int p = 0; p < vp8dump.parts; p++)
        fprintf(out, ", %zu", vp8dump.part_sizes[p]);
    fprintf(out, "]}}\n");
    if (fclose(out) != 0)
        fail("cannot write", path);

    WebPMemoryWriterClear(&expected);
    WebPMemoryWriterClear(&actual);
    free(path);
    free(pixels);
    free(text);
    return 0;
}

/* --dump-alpha ------------------------------------------------------------------------------------------------------
 * Encodes a lossy still case with WebPEncode and writes <out-prefix>.json: {"method", "filter", "payloadSha256"},
 * the compression method and filter of the ALPH chunk WebPEncode wrote (its header byte's bits 0-1 and 2-3: the
 * method after alpha_enc.c's fallback to no compression, the filter ApplyFiltersAndEncode kept) and the SHA-256 of the
 * chunk's payload, header byte included.
 */
static int dump_alpha(const char *case_file, const char *prefix)
{
    size_t size;
    char *text = (char *)read_file(case_file, &size);
    Json root;
    json_text = text;
    json_value(&root);
    const Json *options = json_get(&root, "options");
    const Json *source = json_get(&root, "source");
    const Json *format = json_get(&root, "format");
    int bgra = format != NULL && format->kind == J_STRING && strcmp(format->string, "Bgra8") == 0;
    if (root.kind != J_OBJECT || source == NULL || source->kind != J_STRING || json_number(options, "lossless", 0))
        fail("--dump-alpha needs a lossy still case", case_file);

    WebPConfig config;
    if (!WebPConfigInit(&config))
        fail("WebPConfigInit failed", NULL);
    config.quality = (float)json_number(options, "quality", 75);
    config.method = (int)json_number(options, "effort", 4);
    config.lossless = 0;
    config.exact = (int)json_number(options, "exact", 0);
    if (!WebPValidateConfig(&config))
        fail("the case's options give an invalid WebPConfig", NULL);
    int width, height;
    uint8_t *pixels = read_pam(case_path(case_file, source->string), bgra, &width, &height);

    WebPPicture picture;
    import_picture(&picture, pixels, width, height, bgra);
    WebPMemoryWriter written;
    WebPMemoryWriterInit(&written);
    picture.writer = WebPMemoryWrite;
    picture.custom_ptr = &written;
    if (!WebPEncode(&config, &picture))
        fail("WebPEncode failed", NULL);
    WebPPictureFree(&picture);

    size_t offset = 12, chunk = 0;
    while (offset + 8 <= written.size) {
        chunk = (size_t)written.mem[offset + 4] | (size_t)written.mem[offset + 5] << 8 |
                (size_t)written.mem[offset + 6] << 16 | (size_t)written.mem[offset + 7] << 24;
        if (memcmp(written.mem + offset, "ALPH", 4) == 0)
            break;
        offset += 8 + chunk + (chunk & 1);
    }
    if (offset + 8 > written.size || chunk == 0 || offset + 8 + chunk > written.size)
        fail("--dump-alpha: WebPEncode wrote no ALPH chunk", case_file);
    const uint8_t *payload = written.mem + offset + 8;
    char sha[65];
    sha256_hex_of(payload, chunk, sha);

    size_t prefix_length = strlen(prefix);
    char *path = malloc(prefix_length + 6);
    sprintf(path, "%s.json", prefix);
    FILE *out = fopen(path, "w");
    if (out == NULL)
        fail("cannot write", path);
    fprintf(out, "{\"method\": %d, \"filter\": %d, \"payloadSha256\": \"%s\"}\n", payload[0] & 3, (payload[0] >> 2) & 3,
            sha);
    if (fclose(out) != 0)
        fail("cannot write", path);

    WebPMemoryWriterClear(&written);
    free(path);
    free(pixels);
    free(text);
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
    if (argc == 4 && strcmp(argv[1], "--dump-vp8l") == 0)
        return dump_vp8l(argv[2], argv[3]);
    if (argc == 4 && strcmp(argv[1], "--dump-vp8") == 0)
        return dump_vp8(argv[2], argv[3]);
    if (argc == 4 && strcmp(argv[1], "--dump-alpha") == 0)
        return dump_alpha(argv[2], argv[3]);
    if (argc == 3)
        return encode(argv[1], argv[2]);
    fprintf(stderr, "usage: webp_encode_reference [--log-maths <file>] <case.json> <out.webp> | --version"
                    " | --selftest-bitwriter <seed> | --selftest-huffman <seed>"
                    " | --dump-vp8l <case.json> <out-prefix> | --dump-vp8 <case.json> <out-prefix>"
                    " | --dump-alpha <case.json> <out-prefix>\n");
    return 2;
}
