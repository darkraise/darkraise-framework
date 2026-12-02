/* Decodes one JPEG with libjpeg-turbo, using djpeg's default options, into a canonical 16-bit PAM:
 * RGB_ALPHA for one- and three-component files, CMYK (depth 4) for four-component files.
 * Exit 0: the PAM is complete. Exit 2: libjpeg refused the file, or it has 2 or more than 4 components
 * (the message on stderr). Exit 3: an 8-bit DCT file holds a dequantized coefficient whose magnitude exceeds
 * bound B, the largest for which the managed 8-bit jpeg_idct_islow port is exact.
 * Any other status is a tool failure, never a verdict on the file. */
#include <setjmp.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "jpeglib.h"

#define BOUND_B 1173
#define STRINGIFY_(x) #x
#define STRINGIFY(x) STRINGIFY_(x)

struct error_manager {
    struct jpeg_error_mgr pub;
    jmp_buf jump;
};

static char error_text[JMSG_LENGTH_MAX];

static void on_error(j_common_ptr cinfo)
{
    (*cinfo->err->format_message)(cinfo, error_text);
    longjmp(((struct error_manager *)cinfo->err)->jump, 1);
}

static void on_message(j_common_ptr cinfo, int level)
{
    (void)cinfo;
    (void)level;
}

/* Repeats the from-bit pattern of v until it fills to bits, as PNG's sBIT scaling does. */
static unsigned replicate(unsigned v, int from, int to)
{
    unsigned long long pattern = 0;
    int bits = 0;
    if (from == to)
        return v;
    while (bits < to) {
        pattern = (pattern << from) | v;
        bits += from;
    }
    return (unsigned)(pattern >> (bits - to));
}

/* Samples of 8 bits or less reach 16 bits through 8 (v * 257); wider samples are replicated to 16 directly. */
static unsigned widen(unsigned v, int precision)
{
    if (precision <= 8)
        return replicate(v, precision, 8) * 257u;
    return replicate(v, precision, 16);
}

static void put16(unsigned char *out, unsigned v)
{
    out[0] = (unsigned char)(v >> 8);
    out[1] = (unsigned char)v;
}

/* The first SOFn marker of the stream, or 0 when none precedes the data's end. */
static int sof_marker(const unsigned char *data, size_t size)
{
    size_t at = 2;
    while (at + 1 < size) {
        if (data[at] != 0xFF) {
            at++;
            continue;
        }
        while (at < size && data[at] == 0xFF)
            at++;
        if (at >= size)
            return 0;
        int marker = data[at++];
        if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            return marker;
        if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8))
            continue;
        if (marker == 0xD9 || at + 1 >= size)
            return 0;
        at += ((size_t)data[at] << 8) | data[at + 1];
    }
    return 0;
}

static int is_lossless(int sof)
{
    return sof == 0xC3 || sof == 0xC7 || sof == 0xCB || sof == 0xCF;
}

/* Reads the coefficients on a second decompressor; returns the first magnitude over B, or 0. */
static long coefficient_over_bound(const unsigned char *data, size_t size)
{
    struct jpeg_decompress_struct cinfo;
    struct error_manager err;
    long volatile found = 0;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    err.pub.emit_message = on_message;
    if (setjmp(err.jump)) {
        jpeg_destroy_decompress(&cinfo);
        fprintf(stderr, "coefficient read failed after a successful decode: %s\n", error_text);
        exit(70);
    }
    jpeg_create_decompress(&cinfo);
    jpeg_mem_src(&cinfo, data, (unsigned long)size);
    jpeg_read_header(&cinfo, TRUE);
    jvirt_barray_ptr *arrays = jpeg_read_coefficients(&cinfo);
    for (int ci = 0; ci < cinfo.num_components && found == 0; ci++) {
        jpeg_component_info *component = &cinfo.comp_info[ci];
        const UINT16 *quant = component->quant_table->quantval;
        for (JDIMENSION row = 0; row < component->height_in_blocks && found == 0; row++) {
            JBLOCKARRAY blocks =
                (*cinfo.mem->access_virt_barray)((j_common_ptr)&cinfo, arrays[ci], row, 1, FALSE);
            for (JDIMENSION column = 0; column < component->width_in_blocks && found == 0; column++) {
                for (int k = 0; k < DCTSIZE2; k++) {
                    long value = labs((long)blocks[0][column][k] * quant[k]);
                    if (value > BOUND_B) {
                        found = value;
                        break;
                    }
                }
            }
        }
    }
    jpeg_finish_decompress(&cinfo);
    jpeg_destroy_decompress(&cinfo);
    return found;
}

static unsigned char *read_file(const char *path, size_t *size)
{
    FILE *in = fopen(path, "rb");
    if (in == NULL) {
        perror(path);
        exit(66);
    }
    size_t capacity = 1 << 16, used = 0;
    unsigned char *data = malloc(capacity);
    for (;;) {
        if (data == NULL) {
            fprintf(stderr, "cannot allocate %zu bytes for %s\n", capacity, path);
            exit(70);
        }
        used += fread(data + used, 1, capacity - used, in);
        if (used < capacity)
            break;
        capacity *= 2;
        data = realloc(data, capacity);
    }
    if (ferror(in)) {
        perror(path);
        exit(66);
    }
    fclose(in);
    *size = used;
    return data;
}

static int decode(const unsigned char *data, size_t size, int denominator, const char *out_path)
{
    struct jpeg_decompress_struct cinfo;
    struct error_manager err;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    err.pub.emit_message = on_message;
    /* Assigned after setjmp and freed on the error path, so they must survive the longjmp. */
    unsigned char *volatile pixels = NULL;
    void *volatile row = NULL;
    if (setjmp(err.jump)) {
        fprintf(stderr, "%s\n", error_text);
        free(row);
        free(pixels);
        jpeg_destroy_decompress(&cinfo);
        return 2;
    }

    jpeg_create_decompress(&cinfo);
    jpeg_mem_src(&cinfo, data, (unsigned long)size);
    jpeg_read_header(&cinfo, TRUE);
    if (cinfo.num_components != 1 && cinfo.num_components != 3 && cinfo.num_components != 4) {
        fprintf(stderr, "%d components are not supported\n", cinfo.num_components);
        jpeg_destroy_decompress(&cinfo);
        return 2;
    }
    cinfo.scale_num = 1;
    cinfo.scale_denom = (unsigned)denominator;
    jpeg_start_decompress(&cinfo);

    int precision = cinfo.data_precision;
    int components = cinfo.output_components;
    JDIMENSION width = cinfo.output_width, height = cinfo.output_height;
    if (components != 1 && components != 3 && components != 4) {
        fprintf(stderr, "%d output components for %d file components\n", components, cinfo.num_components);
        return 70;
    }
    size_t out_row = (size_t)width * 8;
    pixels = malloc(out_row * height);
    row = malloc((size_t)width * components * (precision <= 8 ? sizeof(JSAMPLE) : sizeof(J16SAMPLE)));
    if (pixels == NULL || row == NULL) {
        fprintf(stderr, "cannot allocate %ux%u pixels\n", (unsigned)width, (unsigned)height);
        return 70;
    }

    while (cinfo.output_scanline < height) {
        JDIMENSION y = cinfo.output_scanline;
        JDIMENSION read;
        if (precision <= 8) {
            JSAMPROW rows[1] = {(JSAMPROW)row};
            read = jpeg_read_scanlines(&cinfo, rows, 1);
        } else if (precision <= 12) {
            J12SAMPROW rows[1] = {(J12SAMPROW)row};
            read = jpeg12_read_scanlines(&cinfo, rows, 1);
        } else {
            J16SAMPROW rows[1] = {(J16SAMPROW)row};
            read = jpeg16_read_scanlines(&cinfo, rows, 1);
        }
        if (read != 1) {
            fprintf(stderr, "scanline %u was not read\n", (unsigned)y);
            return 70;
        }
        unsigned char *out = pixels + (size_t)y * out_row;
        for (JDIMENSION x = 0; x < width; x++) {
            unsigned samples[4];
            for (int c = 0; c < components; c++) {
                size_t index = (size_t)x * components + c;
                unsigned v = precision <= 8    ? ((JSAMPLE *)row)[index]
                             : precision <= 12 ? (unsigned)((J12SAMPLE *)row)[index]
                                               : ((J16SAMPLE *)row)[index];
                samples[c] = widen(v, precision);
            }
            if (components == 1)
                samples[1] = samples[2] = samples[0];
            if (components != 4)
                samples[3] = 65535;
            for (int c = 0; c < 4; c++)
                put16(out + x * 8 + c * 2, samples[c]);
        }
    }
    jpeg_finish_decompress(&cinfo);
    jpeg_destroy_decompress(&cinfo);

    if (precision == 8 && !is_lossless(sof_marker(data, size))) {
        long over = coefficient_over_bound(data, size);
        if (over != 0) {
            fprintf(stderr, "coefficient %ld exceeds B\n", over);
            return 3;
        }
    }

    FILE *out = fopen(out_path, "wb");
    if (out == NULL) {
        perror(out_path);
        return 73;
    }
    if (components == 4)
        fprintf(out, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE CMYK\nENDHDR\n", (unsigned)width,
                (unsigned)height);
    else
        fprintf(out, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", (unsigned)width,
                (unsigned)height);
    size_t total = out_row * height;
    if (fwrite(pixels, 1, total, out) != total || fclose(out) != 0) {
        perror(out_path);
        return 74;
    }
    free(row);
    free(pixels);
    return 0;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("libjpeg-turbo %s\n", STRINGIFY(LIBJPEG_TURBO_VERSION));
        return 0;
    }
    int denominator = 1;
    int first = 1;
    if (argc == 5 && strcmp(argv[1], "--scale") == 0) {
        if (strcmp(argv[2], "1/2") == 0)
            denominator = 2;
        else if (strcmp(argv[2], "1/4") == 0)
            denominator = 4;
        else if (strcmp(argv[2], "1/8") == 0)
            denominator = 8;
        else {
            fprintf(stderr, "--scale takes 1/2, 1/4 or 1/8, not %s\n", argv[2]);
            return 64;
        }
        first = 3;
    } else if (argc != 3) {
        fprintf(stderr, "usage: jpeg_reference [--scale 1/2|1/4|1/8] <in.jpg> <out.pam> | --version\n");
        return 64;
    }
    size_t size;
    unsigned char *data = read_file(argv[first], &size);
    int status = decode(data, size, denominator, argv[first + 1]);
    free(data);
    return status;
}
