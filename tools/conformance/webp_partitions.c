/* Encodes one RGBA image with libwebp's lossy encoder into a chosen number of VP8 token partitions, which no libwebp
 * example tool exposes (cwebp has no option for WebPConfig.partitions).
 *
 *   webp_partitions <in.pam> <out.webp> <partitions>
 *
 * <in.pam> is the 8-bit RGB_ALPHA PAM webp_generate.py writes; <partitions> is 1, 2, 4 or 8. The configuration is
 * WebPConfigInit's (quality 75, method 4) with partitions set and low_memory on: at method 3 and above the encoder's
 * token buffer forces one partition (src/enc/webp_enc.c:MapConfigToTools) unless low_memory is set. Run-time CPU
 * dispatch is switched off as in webp_reference. Exit 0 on success, 1 on any failure with a message on stderr. */
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "src/webp/encode.h"

extern void *VP8GetCPUInfo;

static int fail(const char *message)
{
    fprintf(stderr, "webp_partitions: %s\n", message);
    return 1;
}

static int read_pam(const char *path, int *width, int *height, uint8_t **rgba)
{
    FILE *file = fopen(path, "rb");
    char line[128];
    int maxval = 0, depth = 0;
    size_t size;
    if (file == NULL)
        return 0;
    *width = *height = 0;
    while (fgets(line, sizeof line, file) != NULL && strcmp(line, "ENDHDR\n") != 0) {
        sscanf(line, "WIDTH %d", width);
        sscanf(line, "HEIGHT %d", height);
        sscanf(line, "DEPTH %d", &depth);
        sscanf(line, "MAXVAL %d", &maxval);
    }
    if (*width <= 0 || *height <= 0 || depth != 4 || maxval != 255) {
        fclose(file);
        return 0;
    }
    size = (size_t)*width * (size_t)*height * 4;
    *rgba = malloc(size);
    if (*rgba == NULL || fread(*rgba, 1, size, file) != size) {
        fclose(file);
        return 0;
    }
    fclose(file);
    return 1;
}

int main(int argc, char **argv)
{
    WebPConfig config;
    WebPPicture picture;
    WebPMemoryWriter writer;
    int width, height, partitions, log2 = 0;
    uint8_t *rgba = NULL;
    FILE *out;
    if (argc != 4)
        return fail("usage: webp_partitions <in.pam> <out.webp> <partitions>");
    partitions = atoi(argv[3]);
    while ((1 << log2) < partitions)
        ++log2;
    if ((1 << log2) != partitions || log2 > 3)
        return fail("partitions must be 1, 2, 4 or 8");
    VP8GetCPUInfo = NULL;
    if (!read_pam(argv[1], &width, &height, &rgba))
        return fail("cannot read the input PAM");
    if (!WebPConfigInit(&config) || !WebPPictureInit(&picture))
        return fail("libwebp version mismatch");
    config.partitions = log2;
    config.low_memory = 1;
    if (!WebPValidateConfig(&config))
        return fail("invalid configuration");
    picture.width = width;
    picture.height = height;
    picture.use_argb = 1;
    if (!WebPPictureImportRGBA(&picture, rgba, width * 4))
        return fail("WebPPictureImportRGBA failed");
    WebPMemoryWriterInit(&writer);
    picture.writer = WebPMemoryWrite;
    picture.custom_ptr = &writer;
    if (!WebPEncode(&config, &picture))
        return fail("WebPEncode failed");
    out = fopen(argv[2], "wb");
    if (out == NULL || fwrite(writer.mem, 1, writer.size, out) != writer.size || fclose(out) != 0)
        return fail("cannot write the output");
    WebPMemoryWriterClear(&writer);
    WebPPictureFree(&picture);
    free(rgba);
    return 0;
}
