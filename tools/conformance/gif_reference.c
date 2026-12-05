/* Decodes one GIF with libnsgif into composited canonical RGBA16 PAM frames, as a browser shows them.
 *
 *   gif_reference <in.gif> <out-prefix>
 *   gif_reference --version
 *
 * Exit 0: <out-prefix>-<k>.pam per frame libnsgif lists, each the canvas after frame k is composited (TUPLTYPE
 *   RGB_ALPHA, MAXVAL 65535, each sample v * 257), and one JSON line on stdout with libnsgif's own fields, unmapped:
 *   {"frames": n, "width": w, "height": h, "loopMax": m, "delaysCs": [...]}.
 *   A frame libnsgif fails to decode is still written as the canvas libnsgif holds, and its error is reported on
 *   stderr as "libnsgif: frame <k>: <message>".
 * Exit 2: libnsgif refused the file: "libnsgif: <message>" on stderr.
 *
 * Any other status is a tool failure, never a verdict on the file. */
/* nsgif.h uses size_t without including <stddef.h>. */
#include <stddef.h>
#include <nsgif.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define LIBNSGIF_VERSION "1.0.0"

typedef struct {
    int width;
    int height;
    uint8_t *pixels;
} bitmap;

/* libnsgif creates one bitmap per gif and composites every frame into it; it is kept here so a frame that fails to
 * decode can still be written as the canvas libnsgif left behind. */
static bitmap *canvas;

static nsgif_bitmap_t *bitmap_create(int width, int height)
{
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
    canvas = b;
    return b;
}

static void bitmap_destroy(nsgif_bitmap_t *handle)
{
    bitmap *b = handle;
    if (b == canvas)
        canvas = NULL;
    free(b->pixels);
    free(b);
}

static uint8_t *bitmap_buffer(nsgif_bitmap_t *handle)
{
    return ((bitmap *)handle)->pixels;
}

static int write_pam(const char *prefix, uint32_t index, const bitmap *b)
{
    char path[4096];
    snprintf(path, sizeof path, "%s-%u.pam", prefix, (unsigned)index);
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 74;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", b->width, b->height);
    size_t count = (size_t)b->width * (size_t)b->height * 4;
    for (size_t i = 0; i < count; i++) {
        /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. */
        putc(b->pixels[i], out);
        putc(b->pixels[i], out);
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
    size_t capacity = 1 << 16, length = 0;
    uint8_t *data = malloc(capacity);
    while (data != NULL) {
        length += fread(data + length, 1, capacity - length, in);
        if (length < capacity)
            break;
        capacity *= 2;
        uint8_t *grown = realloc(data, capacity);
        if (grown == NULL)
            free(data);
        data = grown;
    }
    if (ferror(in) || data == NULL) {
        fprintf(stderr, "%s: read failed\n", path);
        free(data);
        data = NULL;
    }
    fclose(in);
    *size = length;
    return data;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("libnsgif " LIBNSGIF_VERSION "\n");
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: gif_reference <in.gif> <out-prefix> | --version\n");
        return 64;
    }

    size_t size;
    uint8_t *data = read_file(argv[1], &size);
    if (data == NULL)
        return 66;

    const nsgif_bitmap_cb_vt vt = {
        .create = bitmap_create,
        .destroy = bitmap_destroy,
        .get_buffer = bitmap_buffer,
    };
    nsgif_t *gif;
    nsgif_error error = nsgif_create(&vt, NSGIF_BITMAP_FMT_R8G8B8A8, &gif);
    if (error != NSGIF_OK) {
        fprintf(stderr, "nsgif_create: %s\n", nsgif_strerror(error));
        free(data);
        return 70;
    }

    nsgif_error scanned = nsgif_data_scan(gif, size, data);
    nsgif_data_complete(gif);
    const nsgif_info_t *info = nsgif_get_info(gif);
    if (info->frame_count == 0) {
        fprintf(stderr, "libnsgif: %s\n", scanned != NSGIF_OK ? nsgif_strerror(scanned) : "the file holds no frame");
        nsgif_destroy(gif);
        free(data);
        return 2;
    }

    /* The frames libnsgif fails to decode: their canvas is still the reference, and generate.py checks each against
       the generator's warnings. */
    uint8_t *failed = calloc(info->frame_count, 1);
    int status = failed == NULL ? 70 : 0;
    for (uint32_t k = 0; k < info->frame_count && status == 0; k++) {
        nsgif_bitmap_t *decoded = NULL;
        error = nsgif_frame_decode(gif, k, &decoded);
        if (error != NSGIF_OK) {
            fprintf(stderr, "libnsgif: frame %u: %s\n", (unsigned)k, nsgif_strerror(error));
            failed[k] = 1;
        }
        if (canvas == NULL && bitmap_create((int)info->width, (int)info->height) == NULL) {
            fprintf(stderr, "out of memory\n");
            status = 70;
            break;
        }
        status = write_pam(argv[2], k, canvas);
    }

    if (status == 0) {
        printf("{\"frames\": %u, \"width\": %u, \"height\": %u, \"loopMax\": %d, \"delaysCs\": [", (unsigned)info->frame_count,
               (unsigned)info->width, (unsigned)info->height, info->loop_max);
        for (uint32_t k = 0; k < info->frame_count; k++)
            printf("%s%u", k == 0 ? "" : ", ", (unsigned)nsgif_get_frame_info(gif, k)->delay);
        printf("], \"frameErrors\": [");
        const char *separator = "";
        for (uint32_t k = 0; k < info->frame_count; k++) {
            if (failed[k]) {
                printf("%s%u", separator, (unsigned)k);
                separator = ", ";
            }
        }
        printf("]}\n");
    }
    free(failed);
    /* A canvas created here, not by libnsgif, is not libnsgif's to free. */
    bitmap *own = canvas;
    nsgif_destroy(gif);
    if (canvas == own && own != NULL)
        bitmap_destroy(own);
    free(data);
    return status;
}
