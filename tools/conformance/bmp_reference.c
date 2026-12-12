/* Decodes one BMP with libnsbmp into canonical RGBA16 PAM.
 *
 * bmp_reference <in.bmp> <out.pam> | --version
 *
 * Exit 0: the PAM is written (TUPLTYPE RGB_ALPHA, MAXVAL 65535, each sample v * 257). When libnsbmp stops inside the
 *   pixel data (BMP_INSUFFICIENT_DATA or BMP_DATA_ERROR from bmp_decode), the image it left is written and one line
 *   "partial: <result>" goes to stderr: libnsbmp's buffer is cleared at creation, so every pixel it did not reach is
 *   (0, 0, 0, 0).
 * Exit 3: libnsbmp refused the file (bmp_analyse failed); its result on stderr, no output file.
 * Exit 2: usage. Any other status is a tool failure, never a verdict on the file.
 */
#include <libnsbmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef REFERENCE_VERSION
#define REFERENCE_VERSION "libnsbmp"
#endif

/* The largest image the tool allocates; a larger declared size is refused as the tool's own limit. */
#define MAX_PIXELS (1u << 26)

typedef struct {
    int width;
    int height;
    unsigned char *pixels;
} bitmap;

static void *bitmap_create(int width, int height, unsigned int state)
{
    (void)state;
    if (width <= 0 || height <= 0 || (uint64_t)width * (uint64_t)height > MAX_PIXELS)
        return NULL;
    bitmap *b = calloc(1, sizeof *b);
    if (b == NULL)
        return NULL;
    b->pixels = calloc((size_t)width * (size_t)height, 4);
    if (b->pixels == NULL) {
        free(b);
        return NULL;
    }
    b->width = width;
    b->height = height;
    return b;
}

static void bitmap_destroy(void *opaque)
{
    bitmap *b = opaque;
    if (b != NULL)
        free(b->pixels);
    free(b);
}

static unsigned char *bitmap_get_buffer(void *opaque)
{
    return ((bitmap *)opaque)->pixels;
}

static const char *result_name(bmp_result result)
{
    switch (result) {
    case BMP_OK:
        return "BMP_OK";
    case BMP_INSUFFICIENT_MEMORY:
        return "BMP_INSUFFICIENT_MEMORY";
    case BMP_INSUFFICIENT_DATA:
        return "BMP_INSUFFICIENT_DATA";
    case BMP_DATA_ERROR:
        return "BMP_DATA_ERROR";
    }
    return "unknown result";
}

static unsigned char *read_file(const char *path, size_t *size)
{
    FILE *in = fopen(path, "rb");
    if (in == NULL)
        return NULL;
    unsigned char *data = NULL;
    size_t length = 0, capacity = 0;
    for (;;) {
        if (length == capacity) {
            capacity = capacity ? capacity * 2 : 65536;
            unsigned char *grown = realloc(data, capacity);
            if (grown == NULL) {
                free(data);
                fclose(in);
                return NULL;
            }
            data = grown;
        }
        size_t got = fread(data + length, 1, capacity - length, in);
        length += got;
        if (got == 0)
            break;
    }
    if (ferror(in)) {
        free(data);
        fclose(in);
        return NULL;
    }
    fclose(in);
    *size = length;
    return data;
}

/* libnsbmp's buffer holds R, G, B, A bytes per pixel, top row first. */
static int write_pam(const char *path, const bitmap *b)
{
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", b->width, b->height);
    size_t count = (size_t)b->width * (size_t)b->height * 4;
    for (size_t i = 0; i < count; i++) {
        /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. */
        unsigned char sample[2] = {b->pixels[i], b->pixels[i]};
        if (fwrite(sample, 1, 2, out) != 2) {
            perror(path);
            fclose(out);
            return 74;
        }
    }
    if (fclose(out) != 0) {
        perror(path);
        return 74;
    }
    return 0;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("%s\n", REFERENCE_VERSION);
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: bmp_reference <in.bmp> <out.pam> | --version\n");
        return 2;
    }
    size_t size = 0;
    unsigned char *data = read_file(argv[1], &size);
    if (data == NULL) {
        perror(argv[1]);
        return 66;
    }

    bmp_bitmap_callback_vt callbacks = {bitmap_create, bitmap_destroy, bitmap_get_buffer};
    bmp_image bmp;
    bmp_create(&bmp, &callbacks);
    bmp_result result = bmp_analyse(&bmp, size, data);
    if (result != BMP_OK || bmp.bitmap == NULL) {
        fprintf(stderr, "bmp_analyse: %s\n",
                result == BMP_INSUFFICIENT_MEMORY ? "BMP_INSUFFICIENT_MEMORY (beyond the tool's pixel limit)"
                                                  : result_name(result));
        bmp_finalise(&bmp);
        free(data);
        return 3;
    }
    result = bmp_decode(&bmp);
    if (result == BMP_INSUFFICIENT_MEMORY) {
        fprintf(stderr, "bmp_decode: %s\n", result_name(result));
        bmp_finalise(&bmp);
        free(data);
        return 70;
    }
    if (result != BMP_OK)
        fprintf(stderr, "partial: %s\n", result_name(result));
    int status = write_pam(argv[2], bmp.bitmap);
    bmp_finalise(&bmp);
    free(data);
    return status;
}
