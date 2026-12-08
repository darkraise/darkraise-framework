/* Decodes one WebP with libwebp into composited canonical RGBA16 PAM frames, as libwebp's own tools show them.
 *
 *   webp_reference <in.webp> <out-prefix> [--incremental]
 *   webp_reference --dump-mb0 <in.webp>
 *   webp_reference --dump-yuv <in.webp> <out-prefix>
 *   webp_reference --version
 *
 * Exit 0: <out-prefix>-<k>.pam per frame (TUPLTYPE RGB_ALPHA, MAXVAL 65535, each sample v * 257) and one JSON line on
 *   stdout: {"frames": n, "width": w, "height": h, "loopCount": l|null, "durationsMs": [...], "lastY": y|null,
 *   "iccSha256": s|null, "exifSha256": s|null, "xmpSha256": s|null}.
 *   A file without the VP8X animation flag is a still, decoded with WebPDecode into MODE_RGBA (WebPDecodeRGBA's
 *   path); loopCount is null and its one duration 0. A file with the flag goes through WebPAnimDecoder, each PAM the
 *   canvas after frame k. With --incremental a still goes through WebPIDecode: the whole input is appended once, rows
 *   below last_y are written and the rest are zero, and lastY is last_y.
 * Exit 2: libwebp refused the file: "libwebp: <VP8StatusCode name>" or "libwebp: demux failed" on stderr.
 *
 * --dump-mb0 parses a VP8 still's headers and its first macroblock row as VP8Decode does (VP8GetHeaders,
 *   VP8EnterCritical, VP8InitFrame, VP8ParseIntraModeRow, VP8DecodeMB over row 0) and prints one JSON line:
 *   {"macroblocks": [{"ySegment", "isI4x4", "ymode", "imodes": [16]|null, "uvmode", "skip", "coeffs": [384]}]}, one
 *   entry per macroblock of row 0 in order. ymode is B_PRED (10) for an intra-4x4 macroblock, whose sixteen modes are
 *   imodes; skip is the parsed skip flag (0 without the skip probability); coeffs is VP8MBData.coeffs after
 *   ParseResiduals (dequantised, the Y2 transform applied), in libwebp's storage order.
 *
 * --dump-yuv decodes a VP8 still with WebPDecodeYUV and writes <out-prefix>.y (width x height bytes), <out-prefix>.u
 *   and <out-prefix>.v ((width + 1) / 2 x (height + 1) / 2 bytes each), rows packed without padding.
 *
 * Run-time CPU dispatch is switched off before any decode (VP8GetCPUInfo = NULL, cwebp -noasm's mechanism), and the
 * library is built with no SIMD path, so the reference runs one deterministic scalar path.
 *
 * Any other status is a tool failure, never a verdict on the file. */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "src/dec/vp8i_dec.h"
#include "src/dec/webpi_dec.h"
#include "src/webp/decode.h"
#include "src/webp/demux.h"

/* An opaque forward declaration, as cwebp and dwebp make it: the library's hook for run-time CPU dispatch. */
extern void *VP8GetCPUInfo;

#define LIBWEBP_VERSION "1.6.0"

static const char *status_name(VP8StatusCode status)
{
    switch (status) {
    case VP8_STATUS_OK:
        return "VP8_STATUS_OK";
    case VP8_STATUS_OUT_OF_MEMORY:
        return "VP8_STATUS_OUT_OF_MEMORY";
    case VP8_STATUS_INVALID_PARAM:
        return "VP8_STATUS_INVALID_PARAM";
    case VP8_STATUS_BITSTREAM_ERROR:
        return "VP8_STATUS_BITSTREAM_ERROR";
    case VP8_STATUS_UNSUPPORTED_FEATURE:
        return "VP8_STATUS_UNSUPPORTED_FEATURE";
    case VP8_STATUS_SUSPENDED:
        return "VP8_STATUS_SUSPENDED";
    case VP8_STATUS_USER_ABORT:
        return "VP8_STATUS_USER_ABORT";
    case VP8_STATUS_NOT_ENOUGH_DATA:
        return "VP8_STATUS_NOT_ENOUGH_DATA";
    }
    return "VP8_STATUS_UNKNOWN";
}

/* SHA-256 (FIPS 180-4), for the metadata digests of the JSON line. */
typedef struct {
    uint32_t state[8];
    uint64_t length;
    uint8_t block[64];
    size_t used;
} sha256_ctx;

static const uint32_t K256[64] = {
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01,
    0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc,
    0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
    0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116, 0x1e376c08,
    0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
    0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
};

#define ROTR(x, n) (((x) >> (n)) | ((x) << (32 - (n))))

static void sha256_block(sha256_ctx *c, const uint8_t *p)
{
    uint32_t w[64];
    for (int i = 0; i < 16; i++)
        w[i] = (uint32_t)p[4 * i] << 24 | (uint32_t)p[4 * i + 1] << 16 | (uint32_t)p[4 * i + 2] << 8 | p[4 * i + 3];
    for (int i = 16; i < 64; i++) {
        uint32_t s0 = ROTR(w[i - 15], 7) ^ ROTR(w[i - 15], 18) ^ (w[i - 15] >> 3);
        uint32_t s1 = ROTR(w[i - 2], 17) ^ ROTR(w[i - 2], 19) ^ (w[i - 2] >> 10);
        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
    }
    uint32_t a = c->state[0], b = c->state[1], cc = c->state[2], d = c->state[3];
    uint32_t e = c->state[4], f = c->state[5], g = c->state[6], h = c->state[7];
    for (int i = 0; i < 64; i++) {
        uint32_t t1 = h + (ROTR(e, 6) ^ ROTR(e, 11) ^ ROTR(e, 25)) + ((e & f) ^ (~e & g)) + K256[i] + w[i];
        uint32_t t2 = (ROTR(a, 2) ^ ROTR(a, 13) ^ ROTR(a, 22)) + ((a & b) ^ (a & cc) ^ (b & cc));
        h = g;
        g = f;
        f = e;
        e = d + t1;
        d = cc;
        cc = b;
        b = a;
        a = t1 + t2;
    }
    c->state[0] += a;
    c->state[1] += b;
    c->state[2] += cc;
    c->state[3] += d;
    c->state[4] += e;
    c->state[5] += f;
    c->state[6] += g;
    c->state[7] += h;
}

static void sha256_hex(const uint8_t *data, size_t size, char out[65])
{
    static const uint32_t init[8] = {0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
                                     0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
    sha256_ctx c;
    memcpy(c.state, init, sizeof init);
    c.length = (uint64_t)size * 8;
    c.used = 0;
    size_t i = 0;
    for (; i + 64 <= size; i += 64)
        sha256_block(&c, data + i);
    uint8_t tail[128] = {0};
    size_t rest = size - i;
    memcpy(tail, data + i, rest);
    tail[rest] = 0x80;
    size_t padded = rest + 9 <= 64 ? 64 : 128;
    for (int k = 0; k < 8; k++)
        tail[padded - 1 - k] = (uint8_t)(c.length >> (8 * k));
    sha256_block(&c, tail);
    if (padded == 128)
        sha256_block(&c, tail + 64);
    for (int k = 0; k < 8; k++)
        snprintf(out + 8 * k, 9, "%08x", c.state[k]);
}

static int write_pam(const char *prefix, int index, const uint8_t *rgba, int width, int height, int stride, int rows)
{
    char path[4096];
    snprintf(path, sizeof path, "%s-%d.pam", prefix, index);
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 74;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", width, height);
    for (int y = 0; y < height; y++) {
        for (int x = 0; x < width * 4; x++) {
            /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. Rows at or past `rows` are zero. */
            int v = y < rows ? rgba[(size_t)y * (size_t)stride + (size_t)x] : 0;
            putc(v, out);
            putc(v, out);
        }
    }
    if (fclose(out) != 0) {
        perror(path);
        return 74;
    }
    return 0;
}

static uint8_t *read_file(const char *path, size_t *size)
{
    FILE *in = fopen(path, "rb");
    if (in == NULL) {
        perror(path);
        return NULL;
    }
    size_t capacity = 1 << 16, used = 0;
    uint8_t *data = malloc(capacity);
    while (data != NULL) {
        used += fread(data + used, 1, capacity - used, in);
        if (used < capacity)
            break;
        uint8_t *grown = realloc(data, capacity *= 2);
        if (grown == NULL)
            free(data);
        data = grown;
    }
    int failed = ferror(in);
    fclose(in);
    if (data == NULL || failed) {
        fprintf(stderr, "%s: read failed\n", path);
        free(data);
        return NULL;
    }
    *size = used;
    return data;
}

static void print_digest(const char *name, const WebPDemuxer *demux, const char *fourcc, int last)
{
    WebPChunkIterator chunk;
    if (demux != NULL && WebPDemuxGetChunk(demux, fourcc, 1, &chunk)) {
        char hex[65];
        sha256_hex(chunk.chunk.bytes, chunk.chunk.size, hex);
        printf("\"%s\": \"%s\"%s", name, hex, last ? "" : ", ");
        WebPDemuxReleaseChunkIterator(&chunk);
    } else {
        printf("\"%s\": null%s", name, last ? "" : ", ");
    }
}

static void print_line(int frames, int width, int height, int loop_count, const int *durations, int last_y,
                       const WebPDemuxer *demux)
{
    printf("{\"frames\": %d, \"width\": %d, \"height\": %d, ", frames, width, height);
    if (loop_count < 0)
        printf("\"loopCount\": null, ");
    else
        printf("\"loopCount\": %d, ", loop_count);
    printf("\"durationsMs\": [");
    for (int k = 0; k < frames; k++)
        printf("%s%d", k == 0 ? "" : ", ", durations[k]);
    printf("], ");
    if (last_y < 0)
        printf("\"lastY\": null, ");
    else
        printf("\"lastY\": %d, ", last_y);
    print_digest("iccSha256", demux, "ICCP", 0);
    print_digest("exifSha256", demux, "EXIF", 0);
    print_digest("xmpSha256", demux, "XMP ", 1);
    printf("}\n");
}

static int decode_still(const uint8_t *data, size_t size, const char *prefix, const WebPDemuxer *demux)
{
    WebPDecoderConfig config;
    if (!WebPInitDecoderConfig(&config)) {
        fprintf(stderr, "WebPInitDecoderConfig failed\n");
        return 70;
    }
    config.output.colorspace = MODE_RGBA;
    VP8StatusCode status = WebPDecode(data, size, &config);
    if (status != VP8_STATUS_OK) {
        fprintf(stderr, "libwebp: %s\n", status_name(status));
        WebPFreeDecBuffer(&config.output);
        return 2;
    }
    const WebPRGBABuffer *rgba = &config.output.u.RGBA;
    int width = config.output.width, height = config.output.height;
    int result = write_pam(prefix, 0, rgba->rgba, width, height, rgba->stride, height);
    if (result == 0) {
        int duration = 0;
        print_line(1, width, height, -1, &duration, -1, demux);
    }
    WebPFreeDecBuffer(&config.output);
    return result;
}

static int decode_incremental(const uint8_t *data, size_t size, const char *prefix, const WebPDemuxer *demux)
{
    WebPIDecoder *idec = WebPINewRGB(MODE_RGBA, NULL, 0, 0);
    if (idec == NULL) {
        fprintf(stderr, "WebPINewRGB failed\n");
        return 70;
    }
    VP8StatusCode status = WebPIAppend(idec, data, size);
    if (status != VP8_STATUS_OK && status != VP8_STATUS_SUSPENDED) {
        fprintf(stderr, "libwebp: %s\n", status_name(status));
        WebPIDelete(idec);
        return 2;
    }
    int last_y = 0, width = 0, height = 0, stride = 0;
    const uint8_t *rgba = WebPIDecGetRGB(idec, &last_y, &width, &height, &stride);
    if (rgba == NULL) {
        /* The headers were not complete: libwebp has no output to show. */
        fprintf(stderr, "libwebp: %s\n", status_name(status));
        WebPIDelete(idec);
        return 2;
    }
    int result = write_pam(prefix, 0, rgba, width, height, stride, last_y);
    if (result == 0) {
        int duration = 0;
        print_line(1, width, height, -1, &duration, last_y, demux);
    }
    WebPIDelete(idec);
    return result;
}

/* WebPAnimDecoder reports only false when a frame fails; the status of that frame comes from decoding its fragment
 * as WebPAnimDecoderGetNext does (anim_decode.c: WebPDecode of iter.fragment into the canvas mode). */
static VP8StatusCode frame_status(const WebPDemuxer *demux, int frame_number)
{
    WebPIterator iter;
    if (!WebPDemuxGetFrame(demux, frame_number, &iter))
        return VP8_STATUS_BITSTREAM_ERROR;
    WebPDecoderConfig config;
    VP8StatusCode status = VP8_STATUS_INVALID_PARAM;
    if (WebPInitDecoderConfig(&config)) {
        config.output.colorspace = MODE_RGBA;
        status = WebPDecode(iter.fragment.bytes, iter.fragment.size, &config);
        WebPFreeDecBuffer(&config.output);
    }
    WebPDemuxReleaseIterator(&iter);
    return status;
}

static int decode_animation(const uint8_t *data, size_t size, const char *prefix, const WebPDemuxer *demux)
{
    WebPAnimDecoderOptions options;
    if (!WebPAnimDecoderOptionsInit(&options)) {
        fprintf(stderr, "WebPAnimDecoderOptionsInit failed\n");
        return 70;
    }
    options.color_mode = MODE_RGBA;
    options.use_threads = 0;
    WebPData input = {data, size};
    WebPAnimDecoder *decoder = WebPAnimDecoderNew(&input, &options);
    if (decoder == NULL) {
        fprintf(stderr, "libwebp: demux failed\n");
        return 2;
    }
    WebPAnimInfo info;
    if (!WebPAnimDecoderGetInfo(decoder, &info)) {
        fprintf(stderr, "WebPAnimDecoderGetInfo failed\n");
        WebPAnimDecoderDelete(decoder);
        return 70;
    }
    int frames = (int)info.frame_count;
    int *durations = calloc(frames > 0 ? (size_t)frames : 1, sizeof *durations);
    if (durations == NULL) {
        fprintf(stderr, "out of memory\n");
        WebPAnimDecoderDelete(decoder);
        return 70;
    }
    int result = 0, previous = 0;
    for (int k = 0; k < frames && result == 0; k++) {
        uint8_t *canvas;
        int timestamp;
        if (!WebPAnimDecoderGetNext(decoder, &canvas, &timestamp)) {
            fprintf(stderr, "libwebp: %s\n", status_name(frame_status(demux, k + 1)));
            result = 2;
            break;
        }
        /* GetNext returns the timestamp at the end of the frame: the running sum of the stored durations. */
        durations[k] = timestamp - previous;
        previous = timestamp;
        result = write_pam(prefix, k, canvas, (int)info.canvas_width, (int)info.canvas_height,
                           (int)info.canvas_width * 4, (int)info.canvas_height);
    }
    if (result == 0)
        print_line(frames, (int)info.canvas_width, (int)info.canvas_height, (int)info.loop_count, durations, -1, demux);
    free(durations);
    WebPAnimDecoderDelete(decoder);
    return result;
}

static int dump_mb0(const char *path)
{
    size_t size = 0;
    uint8_t *data = read_file(path, &size);
    if (data == NULL)
        return 66;
    WebPHeaderStructure headers;
    memset(&headers, 0, sizeof headers);
    headers.data = data;
    headers.data_size = size;
    headers.have_all_data = 1;
    VP8StatusCode status = WebPParseHeaders(&headers);
    if (status != VP8_STATUS_OK) {
        fprintf(stderr, "libwebp: %s\n", status_name(status));
        free(data);
        return 2;
    }
    if (headers.is_lossless) {
        fprintf(stderr, "--dump-mb0 needs a VP8 still\n");
        free(data);
        return 64;
    }
    VP8Io io;
    VP8InitIo(&io);
    /* As DecodeInto: the VP8 data runs from the payload to the end of the input. */
    io.data = headers.data + headers.offset;
    io.data_size = headers.data_size - headers.offset;
    VP8Decoder *dec = VP8New();
    if (dec == NULL) {
        fprintf(stderr, "out of memory\n");
        free(data);
        return 70;
    }
    int ok = VP8GetHeaders(dec, &io) && VP8EnterCritical(dec, &io) == VP8_STATUS_OK;
    ok = ok && VP8InitFrame(dec, &io) && VP8ParseIntraModeRow(&dec->br, dec);
    for (dec->mb_y = 0, dec->mb_x = 0; ok && dec->mb_x < dec->mb_w; ++dec->mb_x)
        ok = VP8DecodeMB(dec, &dec->parts[0]);
    if (!ok) {
        fprintf(stderr, "libwebp: %s\n", status_name(dec->status == VP8_STATUS_OK ? VP8_STATUS_NOT_ENOUGH_DATA : dec->status));
        VP8Delete(dec);
        free(data);
        return 2;
    }
    printf("{\"macroblocks\": [");
    for (int x = 0; x < dec->mb_w; x++) {
        const VP8MBData *block = dec->mb_data + x;
        printf("%s{\"ySegment\": %d, \"isI4x4\": %s, \"ymode\": %d, \"imodes\": ", x == 0 ? "" : ", ", block->segment,
               block->is_i4x4 ? "true" : "false", block->is_i4x4 ? B_PRED : block->imodes[0]);
        if (block->is_i4x4) {
            printf("[");
            for (int i = 0; i < 16; i++)
                printf("%s%d", i == 0 ? "" : ", ", block->imodes[i]);
            printf("]");
        } else {
            printf("null");
        }
        printf(", \"uvmode\": %d, \"skip\": %s, \"coeffs\": [", block->uvmode,
               dec->use_skip_proba && block->skip ? "true" : "false");
        for (int i = 0; i < 384; i++)
            printf("%s%d", i == 0 ? "" : ", ", block->coeffs[i]);
        printf("]}");
    }
    printf("]}\n");
    VP8ExitCritical(dec, &io);
    VP8Delete(dec);
    free(data);
    return 0;
}

static int write_plane(const char *prefix, const char *suffix, const uint8_t *plane, int stride, int width, int height)
{
    char path[4096];
    snprintf(path, sizeof path, "%s.%s", prefix, suffix);
    FILE *f = fopen(path, "wb");
    if (f == NULL) {
        fprintf(stderr, "cannot write %s\n", path);
        return 73;
    }
    for (int y = 0; y < height; y++)
        if (fwrite(plane + (size_t)y * stride, 1, (size_t)width, f) != (size_t)width) {
            fclose(f);
            fprintf(stderr, "cannot write %s\n", path);
            return 74;
        }
    if (fclose(f) != 0) {
        fprintf(stderr, "cannot write %s\n", path);
        return 74;
    }
    return 0;
}

static int dump_yuv(const char *path, const char *prefix)
{
    size_t size = 0;
    uint8_t *data = read_file(path, &size);
    if (data == NULL)
        return 66;
    WebPBitstreamFeatures features;
    VP8StatusCode status = WebPGetFeatures(data, size, &features);
    if (status == VP8_STATUS_OK && (features.format != 1 || features.has_animation)) {
        fprintf(stderr, "--dump-yuv needs a VP8 still\n");
        free(data);
        return 64;
    }
    int width = 0, height = 0, stride = 0, uv_stride = 0;
    uint8_t *u = NULL, *v = NULL;
    uint8_t *y = status == VP8_STATUS_OK ? WebPDecodeYUV(data, size, &width, &height, &u, &v, &stride, &uv_stride) : NULL;
    if (y == NULL) {
        fprintf(stderr, "libwebp: %s\n", status_name(status == VP8_STATUS_OK ? VP8_STATUS_BITSTREAM_ERROR : status));
        free(data);
        return 2;
    }
    int result = write_plane(prefix, "y", y, stride, width, height);
    if (result == 0)
        result = write_plane(prefix, "u", u, uv_stride, (width + 1) / 2, (height + 1) / 2);
    if (result == 0)
        result = write_plane(prefix, "v", v, uv_stride, (width + 1) / 2, (height + 1) / 2);
    WebPFree(y);
    free(data);
    return result;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("libwebp " LIBWEBP_VERSION "\n");
        return 0;
    }
    if (argc == 3 && strcmp(argv[1], "--dump-mb0") == 0) {
        VP8GetCPUInfo = NULL;
        return dump_mb0(argv[2]);
    }
    if (argc == 4 && strcmp(argv[1], "--dump-yuv") == 0) {
        VP8GetCPUInfo = NULL;
        return dump_yuv(argv[2], argv[3]);
    }
    int incremental = argc == 4 && strcmp(argv[3], "--incremental") == 0;
    if (argc != 3 && !incremental) {
        fprintf(stderr, "usage: webp_reference <in.webp> <out-prefix> [--incremental] | --dump-mb0 <in.webp> | --dump-yuv <in.webp> <out-prefix> | --version\n");
        return 64;
    }
    VP8GetCPUInfo = NULL;

    size_t size = 0;
    uint8_t *data = read_file(argv[1], &size);
    if (data == NULL)
        return 66;
    WebPData input = {data, size};
    /* The partial demuxer reads what a cut file holds, for its flags and metadata; a refusal is decided by the
     * decoders below, not here. */
    WebPDemuxState state;
    WebPDemuxer *demux = WebPDemuxPartial(&input, &state);
    /* The animation flag is read from the VP8X bytes, so a file the demuxer refuses still takes the animation path
     * and reports the demuxer's verdict. */
    int animated = size >= 21 && memcmp(data + 12, "VP8X", 4) == 0 && (data[20] & ANIMATION_FLAG) != 0;

    int result;
    if (animated && !incremental)
        result = decode_animation(data, size, argv[2], demux);
    else if (incremental)
        result = decode_incremental(data, size, argv[2], demux);
    else
        result = decode_still(data, size, argv[2], demux);
    WebPDemuxDelete(demux);
    free(data);
    return result;
}
