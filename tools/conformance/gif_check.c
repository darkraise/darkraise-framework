/* Reads one GIF with giflib's DGifSlurp and writes each frame's own region as giflib's raw indices name it, an
 * independent check of the decoder's index and table handling, uncomposited.
 *
 *   gif_check <in.gif> <out-prefix>
 *   gif_check --version
 *
 * Exit 0: <out-prefix>-<k>.pam per saved image, its own region (TUPLTYPE RGB_ALPHA, MAXVAL 65535): the colour its index
 *   names, each sample v * 257, with alpha 65535; all zero where the index is the frame's transparent index, lies past
 *   the frame's table, or the frame has no table. One JSON line on stdout:
 *   {"frames": n, "regions": [[x, y, w, h], ...], "xmpSha256": s|null, "iccSha256": s|null}
 *   XMP is the first "XMP DataXMP" application block's sub-blocks with their length bytes, as XMP part 3 stores it,
 *   the magic trailer removed when present; ICC is the first "ICCRGBG1012" block's payloads concatenated.
 * Exit 2: DGifSlurp failed: "giflib: <GifErrorString>" on stderr.
 *
 * Any other status is a tool failure, never a verdict on the file. */
#include <gif_lib.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* FIPS 180-4 SHA-256, for the metadata blocks. */
static const uint32_t sha_k[64] = {
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01,
    0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc,
    0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
    0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116, 0x1e376c08,
    0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
    0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2};

static uint32_t rotr(uint32_t x, int n)
{
    return x >> n | x << (32 - n);
}

static uint32_t be32(const uint8_t *p)
{
    return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3];
}

static void sha_block(uint32_t h[8], const uint8_t *p)
{
    uint32_t w[64], v[8];
    for (int i = 0; i < 16; i++)
        w[i] = be32(p + 4 * i);
    for (int i = 16; i < 64; i++) {
        uint32_t s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ w[i - 15] >> 3;
        uint32_t s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ w[i - 2] >> 10;
        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
    }
    memcpy(v, h, sizeof v);
    for (int i = 0; i < 64; i++) {
        uint32_t t1 = v[7] + (rotr(v[4], 6) ^ rotr(v[4], 11) ^ rotr(v[4], 25)) + ((v[4] & v[5]) ^ (~v[4] & v[6])) +
                      sha_k[i] + w[i];
        uint32_t t2 = (rotr(v[0], 2) ^ rotr(v[0], 13) ^ rotr(v[0], 22)) + ((v[0] & v[1]) ^ (v[0] & v[2]) ^ (v[1] & v[2]));
        memmove(v + 1, v, 7 * sizeof v[0]);
        v[4] += t1;
        v[0] = t1 + t2;
    }
    for (int i = 0; i < 8; i++)
        h[i] += v[i];
}

static void sha256_hex(const uint8_t *data, size_t size, char out[65])
{
    uint32_t h[8] = {0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19};
    size_t at = 0;
    for (; size - at >= 64; at += 64)
        sha_block(h, data + at);
    uint8_t tail[128] = {0};
    size_t rest = size - at, blocks = rest < 56 ? 1 : 2;
    if (rest > 0)
        memcpy(tail, data + at, rest);
    tail[rest] = 0x80;
    uint64_t bits = (uint64_t)size * 8;
    for (int i = 0; i < 8; i++)
        tail[blocks * 64 - 1 - i] = (uint8_t)(bits >> (8 * i));
    for (size_t b = 0; b < blocks; b++)
        sha_block(h, tail + 64 * b);
    for (int i = 0; i < 8; i++)
        snprintf(out + 8 * i, 9, "%08x", h[i]);
}

typedef struct {
    uint8_t *data;
    size_t size;
    int found;
} block_bytes;

static int append(block_bytes *b, const uint8_t *data, size_t size)
{
    uint8_t *grown = realloc(b->data, b->size + size + 1);
    if (grown == NULL)
        return -1;
    b->data = grown;
    if (size > 0)
        memcpy(b->data + b->size, data, size);
    b->size += size;
    return 0;
}

/* Collects the first application block named id from one extension list: the blocks after the identifier, each
 * with its length byte when with_lengths is set. */
static int collect(const ExtensionBlock *blocks, int count, const char *id, int with_lengths, block_bytes *out)
{
    for (int i = 0; i < count && !out->found; i++) {
        if (blocks[i].Function != APPLICATION_EXT_FUNC_CODE || blocks[i].ByteCount != 11 ||
            memcmp(blocks[i].Bytes, id, 11) != 0)
            continue;
        out->found = 1;
        for (int j = i + 1; j < count && blocks[j].Function == CONTINUE_EXT_FUNC_CODE; j++) {
            uint8_t length = (uint8_t)blocks[j].ByteCount;
            if ((with_lengths && append(out, &length, 1) != 0) ||
                append(out, blocks[j].Bytes, (size_t)blocks[j].ByteCount) != 0)
                return -1;
        }
    }
    return 0;
}

static int collect_all(const GifFileType *gif, const char *id, int with_lengths, block_bytes *out)
{
    for (int k = 0; k < gif->ImageCount; k++)
        if (collect(gif->SavedImages[k].ExtensionBlocks, gif->SavedImages[k].ExtensionBlockCount, id, with_lengths,
                    out) != 0)
            return -1;
    return collect(gif->ExtensionBlocks, gif->ExtensionBlockCount, id, with_lengths, out);
}

/* XMP part 3's magic trailer: 0x01, then 0xFF down to 0x00. */
static void strip_xmp_trailer(block_bytes *xmp)
{
    if (xmp->size < 257)
        return;
    const uint8_t *t = xmp->data + xmp->size - 257;
    if (t[0] != 0x01)
        return;
    for (int i = 0; i < 256; i++)
        if (t[1 + i] != (uint8_t)(255 - i))
            return;
    xmp->size -= 257;
}

static int write_region(const char *prefix, int index, const GifFileType *gif, const SavedImage *image)
{
    char path[4096];
    snprintf(path, sizeof path, "%s-%d.pam", prefix, index);
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 74;
    }
    int width = image->ImageDesc.Width, height = image->ImageDesc.Height;
    const ColorMapObject *table = image->ImageDesc.ColorMap != NULL ? image->ImageDesc.ColorMap : gif->SColorMap;
    GraphicsControlBlock gcb = {.TransparentColor = NO_TRANSPARENT_COLOR};
    DGifSavedExtensionToGCB((GifFileType *)gif, index, &gcb);
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", width, height);
    for (long i = 0; i < (long)width * height; i++) {
        int value = image->RasterBits[i];
        uint8_t sample[4] = {0, 0, 0, 0};
        if (value != gcb.TransparentColor && table != NULL && value < table->ColorCount) {
            sample[0] = table->Colors[value].Red;
            sample[1] = table->Colors[value].Green;
            sample[2] = table->Colors[value].Blue;
            sample[3] = 255;
        }
        for (int c = 0; c < 4; c++) {
            putc(sample[c], out);
            putc(sample[c], out);
        }
    }
    if (fclose(out) != 0) {
        perror(path);
        return 74;
    }
    return 0;
}

static void print_hash(const char *name, const block_bytes *b)
{
    if (!b->found) {
        printf(", \"%s\": null", name);
        return;
    }
    char hex[65];
    sha256_hex(b->data, b->size, hex);
    printf(", \"%s\": \"%s\"", name, hex);
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("giflib %d.%d.%d\n", GIFLIB_MAJOR, GIFLIB_MINOR, GIFLIB_RELEASE);
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: gif_check <in.gif> <out-prefix> | --version\n");
        return 64;
    }

    int error = 0;
    GifFileType *gif = DGifOpenFileName(argv[1], &error);
    if (gif == NULL) {
        fprintf(stderr, "giflib: %s\n", GifErrorString(error));
        return 2;
    }
    if (DGifSlurp(gif) != GIF_OK) {
        fprintf(stderr, "giflib: %s\n", GifErrorString(gif->Error));
        DGifCloseFile(gif, &error);
        return 2;
    }

    int status = 0;
    for (int k = 0; k < gif->ImageCount && status == 0; k++)
        status = write_region(argv[2], k, gif, &gif->SavedImages[k]);

    block_bytes xmp = {0}, icc = {0};
    if (status == 0 && (collect_all(gif, "XMP DataXMP", 1, &xmp) != 0 || collect_all(gif, "ICCRGBG1012", 0, &icc) != 0)) {
        fprintf(stderr, "out of memory\n");
        status = 70;
    }
    if (status == 0) {
        strip_xmp_trailer(&xmp);
        printf("{\"frames\": %d, \"regions\": [", gif->ImageCount);
        for (int k = 0; k < gif->ImageCount; k++) {
            const GifImageDesc *d = &gif->SavedImages[k].ImageDesc;
            printf("%s[%d, %d, %d, %d]", k == 0 ? "" : ", ", d->Left, d->Top, d->Width, d->Height);
        }
        printf("]");
        print_hash("xmpSha256", &xmp);
        print_hash("iccSha256", &icc);
        printf("}\n");
    }
    free(xmp.data);
    free(icc.data);
    DGifCloseFile(gif, &error);
    return status;
}
