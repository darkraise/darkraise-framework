/* Decodes every entry of one ICO or CUR into canonical RGBA16 PAM: BMP entries with libnsbmp's icon reader, PNG
 * entries (a payload starting with the PNG signature) with libpng.
 *
 * ico_reference <in> <out-prefix> | --version
 *
 * The tool reads the 6-byte header and the 16-byte directory itself, because libnsbmp's ico_analyse refuses a cursor
 * (type 2) and any directory holding a PNG entry. Each BMP entry goes to ico_analyse as a one-entry icon whose header
 * says type 1 and whose directory entry is the file's own entry with its offset moved to 22, followed by the bytes of
 * the entry's payload that the file holds; so libnsbmp sees the entry exactly as in a one-entry icon file.
 *
 * Exit 0: for each entry in directory order that decodes, <out-prefix>-<k>.pam (TUPLTYPE RGB_ALPHA, MAXVAL 65535,
 *   each sample v * 257) and one stdout line "<k> <width> <height> <bits> <png|bmp> <hotspot-x> <hotspot-y>" (the
 *   hotspot is the directory's planes and bit-count fields of a cursor, 0 0 for an icon; width, height and bits are
 *   the decoder's: libnsbmp's parsed header, or the PNG's IHDR with bits = bit depth x channels). An entry libnsbmp
 *   stops inside its pixel data is written as the image it left, with "partial: entry <k>: <result>" on stderr. An
 *   entry its decoder refuses gets "entry <k>: <message>" on stderr and neither a line nor a file.
 * Exit 3: the header or directory is refused, or no entry decodes; the reasons on stderr.
 * Exit 2: usage. Any other status is a tool failure, never a verdict on the file.
 */
#include <libnsbmp.h>
#include <png.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef REFERENCE_VERSION
#define REFERENCE_VERSION "libnsbmp"
#endif

#define MAX_PIXELS (1u << 26)
#define HEADER_SIZE 6
#define ENTRY_SIZE 16

typedef struct {
    int width;
    int height;
    unsigned char *pixels; /* R, G, B, A bytes per pixel for libnsbmp; big-endian RGBA16 for libpng */
    int sixteen;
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

static unsigned read_u16(const unsigned char *p)
{
    return (unsigned)p[0] | (unsigned)p[1] << 8;
}

static uint32_t read_u32(const unsigned char *p)
{
    return (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24;
}

static int write_pam(const char *prefix, unsigned index, const bitmap *b)
{
    char path[4096];
    snprintf(path, sizeof path, "%s-%u.pam", prefix, index);
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", b->width, b->height);
    size_t count = (size_t)b->width * (size_t)b->height * 4;
    int failed = 0;
    if (b->sixteen) {
        failed = fwrite(b->pixels, 1, count * 2, out) != count * 2;
    } else {
        for (size_t i = 0; i < count && !failed; i++) {
            /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. */
            unsigned char sample[2] = {b->pixels[i], b->pixels[i]};
            failed = fwrite(sample, 1, 2, out) != 2;
        }
    }
    if (fclose(out) != 0 || failed) {
        perror(path);
        return 74;
    }
    return 0;
}

typedef struct {
    const unsigned char *data;
    size_t size;
    size_t offset;
} png_memory;

static char png_error_text[1024];

static void on_png_error(png_structp png, png_const_charp message)
{
    snprintf(png_error_text, sizeof png_error_text, "%s", message);
    png_longjmp(png, 1);
}

static void on_png_warning(png_structp png, png_const_charp message)
{
    (void)png;
    (void)message;
}

static void on_png_read(png_structp png, png_bytep out, png_size_t length)
{
    png_memory *memory = png_get_io_ptr(png);
    if (length > memory->size - memory->offset)
        png_error(png, "read past the end of the entry");
    memcpy(out, memory->data + memory->offset, length);
    memory->offset += length;
}

/* Decodes one PNG payload as png_reference does; returns 0 and fills b, or 3 with the message on stderr. */
static int decode_png(unsigned index, const unsigned char *data, size_t size, bitmap *b, unsigned *bits)
{
    png_memory memory = {data, size, 0};
    png_structp png = png_create_read_struct(PNG_LIBPNG_VER_STRING, NULL, on_png_error, on_png_warning);
    png_infop info = png == NULL ? NULL : png_create_info_struct(png);
    if (info == NULL) {
        fprintf(stderr, "cannot allocate the libpng structures\n");
        exit(70);
    }
    unsigned char *volatile pixels = NULL;
    png_bytepp volatile rows = NULL;
    if (setjmp(png_jmpbuf(png))) {
        fprintf(stderr, "entry %u: libpng: %s\n", index, png_error_text);
        free(rows);
        free(pixels);
        png_destroy_read_struct(&png, &info, NULL);
        return 3;
    }
    png_set_read_fn(png, &memory, on_png_read);
    png_read_info(png, info);
    png_uint_32 width = png_get_image_width(png, info);
    png_uint_32 height = png_get_image_height(png, info);
    *bits = (unsigned)png_get_bit_depth(png, info) * (unsigned)png_get_channels(png, info);
    if ((uint64_t)width * height > MAX_PIXELS)
        png_error(png, "beyond the tool's pixel limit");
    png_set_expand(png);
    png_set_expand_16(png);
    png_set_gray_to_rgb(png);
    png_set_add_alpha(png, 0xFFFF, PNG_FILLER_AFTER);
    png_set_interlace_handling(png);
    png_read_update_info(png, info);
    size_t row_bytes = png_get_rowbytes(png, info);
    if (row_bytes != (size_t)width * 8)
        png_error(png, "the expanded row is not RGBA16");
    pixels = malloc(row_bytes * height);
    rows = malloc(sizeof(png_bytep) * height);
    if (pixels == NULL || rows == NULL)
        png_error(png, "cannot allocate the pixels");
    for (png_uint_32 y = 0; y < height; y++)
        rows[y] = pixels + y * row_bytes;
    png_read_image(png, rows);
    png_read_end(png, NULL);
    free(rows);
    png_destroy_read_struct(&png, &info, NULL);
    b->width = (int)width;
    b->height = (int)height;
    b->pixels = pixels;
    b->sixteen = 1;
    return 0;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("%s, libpng %s\n", REFERENCE_VERSION, png_get_libpng_ver(NULL));
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: ico_reference <in> <out-prefix> | --version\n");
        return 2;
    }
    size_t size = 0;
    unsigned char *data = read_file(argv[1], &size);
    if (data == NULL) {
        perror(argv[1]);
        return 66;
    }
    if (size < HEADER_SIZE) {
        fprintf(stderr, "the file is shorter than the 6-byte header\n");
        free(data);
        return 3;
    }
    unsigned type = read_u16(data + 2);
    unsigned count = read_u16(data + 4);
    if (type != 1 && type != 2) {
        fprintf(stderr, "header type %u is neither 1 (icon) nor 2 (cursor)\n", type);
        free(data);
        return 3;
    }
    if (count == 0) {
        fprintf(stderr, "the directory holds no entry\n");
        free(data);
        return 3;
    }
    if (size < HEADER_SIZE + (size_t)ENTRY_SIZE * count) {
        fprintf(stderr, "the file is shorter than its %u-entry directory\n", count);
        free(data);
        return 3;
    }

    static const unsigned char png_signature[8] = {0x89, 'P', 'N', 'G', '\r', '\n', 0x1a, '\n'};
    bmp_bitmap_callback_vt callbacks = {bitmap_create, bitmap_destroy, bitmap_get_buffer};
    unsigned decoded = 0;
    for (unsigned k = 0; k < count; k++) {
        const unsigned char *entry = data + HEADER_SIZE + (size_t)ENTRY_SIZE * k;
        unsigned hotspot_x = type == 2 ? read_u16(entry + 4) : 0;
        unsigned hotspot_y = type == 2 ? read_u16(entry + 6) : 0;
        uint32_t entry_size = read_u32(entry + 8);
        uint32_t entry_offset = read_u32(entry + 12);
        size_t held = entry_offset >= size ? 0 : size - entry_offset;
        if (held > entry_size)
            held = entry_size;
        const unsigned char *payload = data + (entry_offset >= size ? size : entry_offset);

        if (held >= sizeof png_signature && memcmp(payload, png_signature, sizeof png_signature) == 0) {
            bitmap b = {0};
            unsigned bits = 0;
            if (decode_png(k, payload, held, &b, &bits) != 0)
                continue;
            int status = write_pam(argv[2], k, &b);
            free(b.pixels);
            if (status != 0)
                return status;
            printf("%u %d %d %u png %u %u\n", k, b.width, b.height, bits, hotspot_x, hotspot_y);
            decoded++;
            continue;
        }

        size_t single_size = HEADER_SIZE + ENTRY_SIZE + held;
        unsigned char *single = calloc(1, single_size);
        if (single == NULL) {
            fprintf(stderr, "cannot allocate entry %u\n", k);
            return 70;
        }
        single[2] = 1;
        single[4] = 1;
        memcpy(single + HEADER_SIZE, entry, ENTRY_SIZE);
        single[HEADER_SIZE + 12] = HEADER_SIZE + ENTRY_SIZE;
        single[HEADER_SIZE + 13] = single[HEADER_SIZE + 14] = single[HEADER_SIZE + 15] = 0;
        memcpy(single + HEADER_SIZE + ENTRY_SIZE, payload, held);

        ico_collection ico;
        ico_collection_create(&ico, &callbacks);
        bmp_result result = ico_analyse(&ico, single_size, single);
        if (result != BMP_OK || ico.first == NULL || ico.first->bmp.bitmap == NULL) {
            fprintf(stderr, "entry %u: ico_analyse: %s\n", k, result_name(result != BMP_OK ? result : BMP_DATA_ERROR));
            ico_finalise(&ico);
            free(single);
            continue;
        }
        bmp_image *bmp = &ico.first->bmp;
        result = bmp_decode(bmp);
        if (result == BMP_INSUFFICIENT_MEMORY) {
            fprintf(stderr, "entry %u: bmp_decode: %s\n", k, result_name(result));
            return 70;
        }
        if (result != BMP_OK)
            fprintf(stderr, "partial: entry %u: %s\n", k, result_name(result));
        int status = write_pam(argv[2], k, bmp->bitmap);
        if (status != 0)
            return status;
        printf("%u %u %u %u bmp %u %u\n", k, (unsigned)bmp->width, (unsigned)bmp->height, (unsigned)bmp->bpp,
               hotspot_x, hotspot_y);
        decoded++;
        ico_finalise(&ico);
        free(single);
    }
    free(data);
    if (decoded == 0) {
        fprintf(stderr, "no entry decodes\n");
        return 3;
    }
    return 0;
}
