/* Encodes one 8-bit PAM (TUPLTYPE GRAYSCALE or RGB) with libjpeg-turbo through the calls the managed encoder ports:
 * jpeg_set_defaults, jpeg_set_quality(q, TRUE), the luma sampling factors of the subsampling, optimize_coding for
 * "optimized" and jpeg_simple_progression for "progressive", then the metadata markers after jpeg_start_compress in
 * the order EXIF (APP1 "Exif\0\0"), XMP (APP1 "http://ns.adobe.com/xap/1.0/\0"), ICC (jpeg_write_icc_profile) and
 * IPTC (APP13: "Photoshop 3.0\0", "8BIM", resource 0x0404, an empty name, a 4-byte big-endian length, the datasets
 * and one zero pad byte when the length is odd).
 * Exit 0: the JPEG is complete. Exit 2: libjpeg refused the input (the message on stderr). Exit 65: the PAM is not
 * 8-bit GRAYSCALE or RGB. Any other status is a tool failure. */
#include <setjmp.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "jpeglib.h"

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

/* Parses the PAM header; returns the offset of the samples, or 0 when the file is not 8-bit GRAYSCALE or RGB. */
static size_t read_pam_header(const unsigned char *data, size_t size, unsigned *width, unsigned *height, int *depth)
{
    unsigned maxval = 0;
    char tuple[32] = "";
    size_t at = 3;
    *width = *height = 0;
    *depth = 0;
    if (size < 3 || memcmp(data, "P7\n", 3) != 0)
        return 0;
    while (at < size) {
        size_t end = at;
        while (end < size && data[end] != '\n')
            end++;
        if (end >= size)
            return 0;
        char line[128];
        size_t length = end - at < sizeof line - 1 ? end - at : sizeof line - 1;
        memcpy(line, data + at, length);
        line[length] = '\0';
        at = end + 1;
        if (strcmp(line, "ENDHDR") == 0)
            break;
        if (sscanf(line, "WIDTH %u", width) == 1 || sscanf(line, "HEIGHT %u", height) == 1 ||
            sscanf(line, "DEPTH %d", depth) == 1 || sscanf(line, "MAXVAL %u", &maxval) == 1 ||
            sscanf(line, "TUPLTYPE %31s", tuple) == 1 || line[0] == '#')
            continue;
        return 0;
    }
    if (maxval != 255 || *width == 0 || *height == 0)
        return 0;
    if (!((*depth == 1 && strcmp(tuple, "GRAYSCALE") == 0) || (*depth == 3 && strcmp(tuple, "RGB") == 0)))
        return 0;
    if ((size - at) / (size_t)*depth / *width < *height)
        return 0;
    return at;
}

static void write_block(j_compress_ptr cinfo, int marker, const char *prefix, size_t prefix_length, const char *path)
{
    size_t size;
    unsigned char *data = read_file(path, &size);
    unsigned char *payload = malloc(prefix_length + size);
    if (payload == NULL) {
        fprintf(stderr, "cannot allocate %zu bytes\n", prefix_length + size);
        exit(70);
    }
    memcpy(payload, prefix, prefix_length);
    memcpy(payload + prefix_length, data, size);
    /* Past 65,533 bytes libjpeg refuses the marker (JERR_BAD_LENGTH), which is exit 2. */
    jpeg_write_marker(cinfo, marker, payload, (unsigned int)(prefix_length + size));
    free(payload);
    free(data);
}

static void write_iptc(j_compress_ptr cinfo, const char *path)
{
    static const unsigned char header[] = { 'P', 'h', 'o', 't', 'o', 's', 'h', 'o', 'p', ' ', '3', '.', '0', 0,
                                            '8', 'B', 'I', 'M', 0x04, 0x04, 0, 0 };
    size_t size;
    unsigned char *data = read_file(path, &size);
    size_t total = sizeof header + 4 + size + (size & 1);
    unsigned char *payload = calloc(total, 1);
    if (payload == NULL) {
        fprintf(stderr, "cannot allocate %zu bytes\n", total);
        exit(70);
    }
    memcpy(payload, header, sizeof header);
    payload[sizeof header] = (unsigned char)(size >> 24);
    payload[sizeof header + 1] = (unsigned char)(size >> 16);
    payload[sizeof header + 2] = (unsigned char)(size >> 8);
    payload[sizeof header + 3] = (unsigned char)size;
    memcpy(payload + sizeof header + 4, data, size);
    jpeg_write_marker(cinfo, JPEG_APP0 + 13, payload, (unsigned int)total);
    free(payload);
    free(data);
}

struct options {
    int quality;
    const char *mode;
    const char *subsampling;
    const char *exif, *xmp, *icc, *iptc;
    const char *in, *out;
};

static int encode(const struct options *o)
{
    size_t size;
    unsigned char *data = read_file(o->in, &size);
    unsigned width, height;
    int depth;
    size_t at = read_pam_header(data, size, &width, &height, &depth);
    if (at == 0) {
        fprintf(stderr, "%s is not an 8-bit GRAYSCALE or RGB PAM\n", o->in);
        free(data);
        return 65;
    }
    FILE *out = fopen(o->out, "wb");
    if (out == NULL) {
        perror(o->out);
        free(data);
        return 73;
    }

    struct jpeg_compress_struct cinfo;
    struct error_manager err;
    cinfo.err = jpeg_std_error(&err.pub);
    err.pub.error_exit = on_error;
    err.pub.emit_message = on_message;
    if (setjmp(err.jump)) {
        jpeg_destroy_compress(&cinfo);
        fclose(out);
        remove(o->out);
        free(data);
        fprintf(stderr, "%s\n", error_text);
        return 2;
    }
    jpeg_create_compress(&cinfo);
    jpeg_stdio_dest(&cinfo, out);
    cinfo.image_width = width;
    cinfo.image_height = height;
    cinfo.input_components = depth;
    cinfo.in_color_space = depth == 3 ? JCS_RGB : JCS_GRAYSCALE;
    jpeg_set_defaults(&cinfo);
    jpeg_set_quality(&cinfo, o->quality, TRUE);
    if (depth == 3) {
        int h = 2, v = 2;
        if (strcmp(o->subsampling, "4:4:4") == 0)
            h = v = 1;
        else if (strcmp(o->subsampling, "4:2:2") == 0)
            v = 1;
        cinfo.comp_info[0].h_samp_factor = h;
        cinfo.comp_info[0].v_samp_factor = v;
    }
    if (strcmp(o->mode, "optimized") == 0)
        cinfo.optimize_coding = TRUE;
    else if (strcmp(o->mode, "progressive") == 0)
        jpeg_simple_progression(&cinfo);

    jpeg_start_compress(&cinfo, TRUE);
    if (o->exif)
        write_block(&cinfo, JPEG_APP0 + 1, "Exif\0", 6, o->exif);
    if (o->xmp)
        write_block(&cinfo, JPEG_APP0 + 1, "http://ns.adobe.com/xap/1.0/", 29, o->xmp);
    if (o->icc) {
        size_t icc_size;
        unsigned char *icc = read_file(o->icc, &icc_size);
        jpeg_write_icc_profile(&cinfo, icc, (unsigned int)icc_size);
        free(icc);
    }
    if (o->iptc)
        write_iptc(&cinfo, o->iptc);
    size_t stride = (size_t)width * depth;
    while (cinfo.next_scanline < cinfo.image_height) {
        JSAMPROW row = data + at + (size_t)cinfo.next_scanline * stride;
        jpeg_write_scanlines(&cinfo, &row, 1);
    }
    jpeg_finish_compress(&cinfo);
    jpeg_destroy_compress(&cinfo);
    free(data);
    if (fclose(out) != 0) {
        perror(o->out);
        return 74;
    }
    return 0;
}

static int usage(void)
{
    fprintf(stderr, "usage: jpeg_encode_reference --quality <1-100> --mode baseline|optimized|progressive "
                    "[--subsampling 4:4:4|4:2:2|4:2:0] [--exif f] [--xmp f] [--icc f] [--iptc f] <in.pam> <out.jpg> "
                    "| --version\n");
    return 64;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("libjpeg-turbo %s\n", STRINGIFY(LIBJPEG_TURBO_VERSION));
        return 0;
    }
    struct options o = { 0, NULL, "4:2:0", NULL, NULL, NULL, NULL, NULL, NULL };
    int i = 1;
    for (; i + 1 < argc && strncmp(argv[i], "--", 2) == 0; i += 2) {
        const char *name = argv[i], *value = argv[i + 1];
        if (strcmp(name, "--quality") == 0)
            o.quality = atoi(value);
        else if (strcmp(name, "--mode") == 0)
            o.mode = value;
        else if (strcmp(name, "--subsampling") == 0)
            o.subsampling = value;
        else if (strcmp(name, "--exif") == 0)
            o.exif = value;
        else if (strcmp(name, "--xmp") == 0)
            o.xmp = value;
        else if (strcmp(name, "--icc") == 0)
            o.icc = value;
        else if (strcmp(name, "--iptc") == 0)
            o.iptc = value;
        else
            return usage();
    }
    if (argc - i != 2 || o.quality < 1 || o.quality > 100 || o.mode == NULL ||
        (strcmp(o.mode, "baseline") != 0 && strcmp(o.mode, "optimized") != 0 && strcmp(o.mode, "progressive") != 0) ||
        (strcmp(o.subsampling, "4:4:4") != 0 && strcmp(o.subsampling, "4:2:2") != 0 &&
         strcmp(o.subsampling, "4:2:0") != 0))
        return usage();
    o.in = argv[i];
    o.out = argv[i + 1];
    return encode(&o);
}
