/* Decodes one TGA with stb_image (its TGA loader only) into canonical RGBA16 PAM.
 *
 * tga_reference <in.tga> <out.pam> | --version
 *
 * Exit 0: the PAM is written (TUPLTYPE RGB_ALPHA, MAXVAL 65535, each sample v * 257), from stbi_load_from_memory
 *   with four requested components. stb_image reads a byte past the end of its input as 0, so a cut file decodes.
 * Exit 3: stb_image refused the file; stbi_failure_reason() on stderr, no output file.
 * Exit 2: usage. Any other status is a tool failure, never a verdict on the file.
 */
#define STB_IMAGE_IMPLEMENTATION
#define STBI_ONLY_TGA
#define STBI_NO_STDIO
#include "stb_image.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef REFERENCE_VERSION
#define REFERENCE_VERSION "stb_image"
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

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("%s\n", REFERENCE_VERSION);
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: tga_reference <in.tga> <out.pam> | --version\n");
        return 2;
    }
    size_t size = 0;
    unsigned char *data = read_file(argv[1], &size);
    if (data == NULL) {
        perror(argv[1]);
        return 66;
    }
    if (size > 0x7fffffff) {
        fprintf(stderr, "the file is larger than stb_image's int length\n");
        return 70;
    }
    int width = 0, height = 0, channels = 0;
    unsigned char *pixels = stbi_load_from_memory(data, (int)size, &width, &height, &channels, 4);
    free(data);
    if (pixels == NULL) {
        fprintf(stderr, "stb_image: %s\n", stbi_failure_reason());
        return 3;
    }

    FILE *out = fopen(argv[2], "wb");
    if (out == NULL) {
        perror(argv[2]);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", width, height);
    size_t count = (size_t)width * (size_t)height * 4;
    int failed = 0;
    for (size_t i = 0; i < count && !failed; i++) {
        /* v * 257 widens 8 bits to 16 exactly; PAM samples are big-endian. */
        unsigned char sample[2] = {pixels[i], pixels[i]};
        failed = fwrite(sample, 1, 2, out) != 2;
    }
    stbi_image_free(pixels);
    if (fclose(out) != 0 || failed) {
        perror(argv[2]);
        return 74;
    }
    return 0;
}
