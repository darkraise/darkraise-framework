/* Decodes one QOI with the reference qoi.h into canonical RGBA16 PAM, or encodes a canonical PAM with it.
 *
 * qoi_reference <in.qoi> <out.pam>
 * qoi_reference --encode <in.pam> <channels> <out.qoi>
 * qoi_reference --version
 *
 * Decode, exit 0: the PAM is written (TUPLTYPE RGB_ALPHA, MAXVAL 65535, each sample v * 257) from qoi_decode with the
 *   file's own channel count. A 3-channel file is written opaque: asked for four channels, qoi_decode would deliver
 *   the alpha its QOI_OP_RGBA chunks set, which a 3-channel image does not have.
 *   Exit 3: qoi_decode refused the file (it returns NULL without a reason), no output file.
 * Encode, exit 0: <out.qoi> holds qoi_encode's bytes for the PAM's pixels with <channels> (3 or 4) and the sRGB
 *   colorspace. The PAM must be the canonical RGBA16 form, every sample a multiple of 257. Exit 3: the PAM is not that
 *   form, or qoi_encode refused it.
 * Exit 2: usage. Any other status is a tool failure, never a verdict on the file.
 */
#define QOI_IMPLEMENTATION
#define QOI_NO_STDIO
#include "qoi.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef REFERENCE_VERSION
#define REFERENCE_VERSION "qoi.h"
#endif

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

/* Reads the canonical PAM header "P7\nWIDTH w\nHEIGHT h\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n" and
 * returns the 8-bit RGBA pixels, or NULL with a message on stderr. */
static unsigned char *read_canonical_pam(const unsigned char *data, size_t size, unsigned *width, unsigned *height)
{
    char header[256];
    size_t length = size < sizeof header - 1 ? size : sizeof header - 1;
    memcpy(header, data, length);
    header[length] = '\0';
    /* The format stops at ENDHDR: a newline in it would also take the first samples whose bytes are white space. */
    int consumed = 0;
    if (sscanf(header, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR%n", width, height,
               &consumed) != 2 ||
        consumed == 0 || header[consumed] != '\n') {
        fprintf(stderr, "the input is not a canonical RGBA16 PAM\n");
        return NULL;
    }
    consumed++;
    /* Past qoi.h's own pixel limit the byte counts below wrap. */
    if ((unsigned long long)*width * *height > 400000000ULL) {
        fprintf(stderr, "the PAM holds more pixels than qoi.h encodes\n");
        return NULL;
    }
    size_t count = (size_t)*width * (size_t)*height * 4;
    if (*width == 0 || *height == 0 || size - (size_t)consumed != count * 2) {
        fprintf(stderr, "the PAM holds %zu sample bytes, not %zu\n", size - (size_t)consumed, count * 2);
        return NULL;
    }
    unsigned char *pixels = malloc(count);
    if (pixels == NULL) {
        fprintf(stderr, "cannot allocate the pixels\n");
        exit(70);
    }
    const unsigned char *samples = data + consumed;
    for (size_t i = 0; i < count; i++) {
        if (samples[2 * i] != samples[2 * i + 1]) {
            fprintf(stderr, "sample %zu is not a multiple of 257\n", i);
            free(pixels);
            return NULL;
        }
        pixels[i] = samples[2 * i];
    }
    return pixels;
}

static int encode(const char *in_path, const char *channels_text, const char *out_path)
{
    int channels = atoi(channels_text);
    if (channels != 3 && channels != 4) {
        fprintf(stderr, "channels must be 3 or 4\n");
        return 2;
    }
    size_t size = 0;
    unsigned char *data = read_file(in_path, &size);
    if (data == NULL) {
        perror(in_path);
        return 66;
    }
    unsigned width = 0, height = 0;
    unsigned char *rgba = read_canonical_pam(data, size, &width, &height);
    free(data);
    if (rgba == NULL)
        return 3;
    size_t count = (size_t)width * height;
    if (channels == 3) {
        for (size_t i = 0; i < count; i++)
            memmove(rgba + 3 * i, rgba + 4 * i, 3);
    }
    qoi_desc desc = {width, height, (unsigned char)channels, QOI_SRGB};
    int length = 0;
    void *bytes = qoi_encode(rgba, &desc, &length);
    free(rgba);
    if (bytes == NULL) {
        fprintf(stderr, "qoi_encode refused the image\n");
        return 3;
    }
    FILE *out = fopen(out_path, "wb");
    if (out == NULL) {
        perror(out_path);
        return 73;
    }
    int failed = fwrite(bytes, 1, (size_t)length, out) != (size_t)length;
    free(bytes);
    if (fclose(out) != 0 || failed) {
        perror(out_path);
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
    if (argc == 5 && strcmp(argv[1], "--encode") == 0)
        return encode(argv[2], argv[3], argv[4]);
    if (argc != 3 || argv[1][0] == '-') {
        fprintf(stderr, "usage: qoi_reference <in.qoi> <out.pam> | --encode <in.pam> <channels> <out.qoi> | --version\n");
        return 2;
    }
    size_t size = 0;
    unsigned char *data = read_file(argv[1], &size);
    if (data == NULL) {
        perror(argv[1]);
        return 66;
    }
    if (size > 0x7fffffff) {
        fprintf(stderr, "the file is larger than qoi_decode's int length\n");
        return 70;
    }
    qoi_desc desc;
    unsigned char *pixels = qoi_decode(data, (int)size, &desc, 0);
    free(data);
    if (pixels == NULL) {
        fprintf(stderr, "qoi_decode refused the file\n");
        return 3;
    }

    FILE *out = fopen(argv[2], "wb");
    if (out == NULL) {
        perror(argv[2]);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", desc.width,
            desc.height);
    size_t count = (size_t)desc.width * desc.height;
    int failed = 0;
    for (size_t i = 0; i < count && !failed; i++) {
        const unsigned char *pixel = pixels + i * desc.channels;
        unsigned char alpha = desc.channels == 4 ? pixel[3] : 255;
        /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. */
        unsigned char samples[8] = {pixel[0], pixel[0], pixel[1], pixel[1], pixel[2], pixel[2], alpha, alpha};
        failed = fwrite(samples, 1, 8, out) != 8;
    }
    free(pixels);
    if (fclose(out) != 0 || failed) {
        perror(argv[2]);
        return 74;
    }
    return 0;
}
