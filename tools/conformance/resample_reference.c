/* The resampling reference of conformance/resample: stb_image_resize2.h at the commit source.json pins.

       resample_reference resize <source> <W> <H> <channels> <format> <w> <h> <filter> <linear 0|1> <out>

   <source> and <out> hold raw rows, interleaved, little-endian. <format> is gray8, rgb8, rgba8, rgba8p, rgb16 or
   rgbaf32 (a colour model, a depth, p for premultiplied alpha); <filter> is nearest, box, bilinear, bicubic, mitchell
   or lanczos3. Edges clamp. Lanczos3 goes through the header's filter callbacks, the others are its own filters.

   With <linear> 0 the header resizes the stored samples at their own data type. With <linear> 1 the tool, not the
   header's 8-bit sRGB type, does the conversion, so every depth has a route: the colour channels go through the sRGB
   inverse transfer function into floats, the header resizes floats, and the result goes back through the forward
   function, rounded half to even for the integer formats.

   Built without SIMD and without contraction, so the output does not depend on the host's instruction set. */
#include <errno.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define STBIR_NO_SIMD
#define STB_IMAGE_RESIZE_IMPLEMENTATION
#include "stb_image_resize2.h"

#define PI 3.14159265358979323846

static void fail(const char *message, const char *detail)
{
    fprintf(stderr, "resample_reference: %s%s%s\n", message, detail ? ": " : "", detail ? detail : "");
    exit(1);
}

static int positive(const char *text, const char *name)
{
    char *end;
    errno = 0;
    long value = strtol(text, &end, 10);
    if (errno != 0 || *end != '\0' || value < 1 || value > 65535)
        fail("not a size between 1 and 65535", name);
    return (int)value;
}

static double srgb_decode(double e)
{
    return e <= 0.04045 ? e / 12.92 : pow((e + 0.055) / 1.055, 2.4);
}

static double srgb_encode(double l)
{
    return l <= 0.0031308 ? l * 12.92 : 1.055 * pow(l, 1.0 / 2.4) - 0.055;
}

static double sinc(double x)
{
    return x == 0.0 ? 1.0 : sin(PI * x) / (PI * x);
}

static float lanczos3_kernel(float x, float scale, void *user_data)
{
    (void)scale;
    (void)user_data;
    double t = fabs((double)x);
    return t >= 3.0 ? 0.0f : (float)(sinc(t) * sinc(t / 3.0));
}

static float lanczos3_support(float scale, void *user_data)
{
    (void)scale;
    (void)user_data;
    return 3.0f;
}

struct format
{
    int channels;
    int bytes;
    int premultiplied;
    stbir_datatype type;
    stbir_pixel_layout layout;
};

static struct format parse_format(const char *token)
{
    static const struct
    {
        const char *token;
        struct format format;
    } known[] = {
        {"gray8", {1, 1, 0, STBIR_TYPE_UINT8, STBIR_1CHANNEL}},
        {"rgb8", {3, 1, 0, STBIR_TYPE_UINT8, STBIR_RGB}},
        {"rgba8", {4, 1, 0, STBIR_TYPE_UINT8, STBIR_RGBA}},
        {"rgba8p", {4, 1, 1, STBIR_TYPE_UINT8, STBIR_RGBA_PM}},
        {"rgb16", {3, 2, 0, STBIR_TYPE_UINT16, STBIR_RGB}},
        {"rgbaf32", {4, 4, 0, STBIR_TYPE_FLOAT, STBIR_RGBA}},
    };
    for (size_t i = 0; i < sizeof known / sizeof known[0]; i++)
        if (strcmp(token, known[i].token) == 0)
            return known[i].format;
    fail("unknown format", token);
    return known[0].format;
}

static void *read_file(const char *path, size_t size)
{
    FILE *f = fopen(path, "rb");
    if (!f)
        fail("cannot open", path);
    void *data = malloc(size + 1);
    if (!data)
        fail("out of memory", NULL);
    size_t got = fread(data, 1, size + 1, f);
    fclose(f);
    if (got != size)
        fail("the source does not hold width x height x channels samples", path);
    return data;
}

static void write_file(const char *path, const void *data, size_t size)
{
    FILE *f = fopen(path, "wb");
    if (!f)
        fail("cannot create", path);
    if (fwrite(data, 1, size, f) != size || fclose(f) != 0)
        fail("cannot write", path);
}

static void resize(const void *in, int in_w, int in_h, void *out, int out_w, int out_h, stbir_pixel_layout layout,
                   stbir_datatype type, const char *filter)
{
    static const struct
    {
        const char *token;
        stbir_filter filter;
    } built_in[] = {
        {"nearest", STBIR_FILTER_POINT_SAMPLE}, {"box", STBIR_FILTER_BOX},
        {"bilinear", STBIR_FILTER_TRIANGLE},    {"bicubic", STBIR_FILTER_CATMULLROM},
        {"mitchell", STBIR_FILTER_MITCHELL},
    };
    STBIR_RESIZE job;
    stbir_resize_init(&job, in, in_w, in_h, 0, out, out_w, out_h, 0, layout, type);
    stbir_set_edgemodes(&job, STBIR_EDGE_CLAMP, STBIR_EDGE_CLAMP);
    if (strcmp(filter, "lanczos3") == 0)
        stbir_set_filter_callbacks(&job, lanczos3_kernel, lanczos3_support, lanczos3_kernel, lanczos3_support);
    else
    {
        size_t i = 0;
        while (i < sizeof built_in / sizeof built_in[0] && strcmp(filter, built_in[i].token) != 0)
            i++;
        if (i == sizeof built_in / sizeof built_in[0])
            fail("unknown filter", filter);
        stbir_set_filters(&job, built_in[i].filter, built_in[i].filter);
    }
    if (!stbir_resize_extended(&job))
        fail("stbir_resize_extended failed", NULL);
}

static double sample(const unsigned char *data, size_t index, int bytes)
{
    if (bytes == 1)
        return data[index] / 255.0;
    if (bytes == 2)
    {
        uint16_t value;
        memcpy(&value, data + index * 2, 2);
        return value / 65535.0;
    }
    float value;
    memcpy(&value, data + index * 4, 4);
    return value;
}

static void store(unsigned char *data, size_t index, int bytes, double value)
{
    if (bytes == 4)
    {
        float narrow = (float)value;
        memcpy(data + index * 4, &narrow, 4);
        return;
    }
    double maximum = bytes == 1 ? 255.0 : 65535.0;
    double scaled = value < 0.0 ? 0.0 : value > 1.0 ? maximum : value * maximum;
    /* nearbyint rounds half to even in the default rounding mode. */
    uint16_t level = (uint16_t)nearbyint(scaled);
    if (bytes == 1)
        data[index] = (unsigned char)level;
    else
        memcpy(data + index * 2, &level, 2);
}

int main(int argc, char **argv)
{
    const uint16_t probe = 1;
    if (*(const unsigned char *)&probe != 1)
        fail("this tool reads and writes little-endian samples and needs a little-endian host", NULL);
    if (argc != 12 || strcmp(argv[1], "resize") != 0)
        fail("usage: resize <source> <W> <H> <channels> <format> <w> <h> <filter> <linear 0|1> <out>", NULL);

    int in_w = positive(argv[3], "W"), in_h = positive(argv[4], "H");
    struct format format = parse_format(argv[6]);
    if (positive(argv[5], "channels") != format.channels)
        fail("the channel count is not the format's", argv[6]);
    int out_w = positive(argv[7], "w"), out_h = positive(argv[8], "h");
    const char *filter = argv[9];
    if (strcmp(argv[10], "0") != 0 && strcmp(argv[10], "1") != 0)
        fail("linear is 0 or 1", argv[10]);
    int linear = argv[10][0] == '1';

    size_t in_samples = (size_t)in_w * in_h * format.channels, out_samples = (size_t)out_w * out_h * format.channels;
    unsigned char *in = read_file(argv[2], in_samples * format.bytes);
    unsigned char *out = malloc(out_samples * format.bytes);
    if (!out)
        fail("out of memory", NULL);

    if (!linear)
        resize(in, in_w, in_h, out, out_w, out_h, format.layout, format.type, filter);
    else
    {
        int colours = format.channels == 4 ? 3 : format.channels;
        float *linear_in = malloc(in_samples * sizeof(float)), *linear_out = malloc(out_samples * sizeof(float));
        if (!linear_in || !linear_out)
            fail("out of memory", NULL);
        for (size_t i = 0; i < in_samples; i++)
        {
            double value = sample(in, i, format.bytes);
            linear_in[i] = (float)((int)(i % format.channels) < colours ? srgb_decode(value) : value);
        }
        resize(linear_in, in_w, in_h, linear_out, out_w, out_h, format.layout, STBIR_TYPE_FLOAT, filter);
        for (size_t i = 0; i < out_samples; i++)
        {
            double value = linear_out[i];
            store(out, i, format.bytes, (int)(i % format.channels) < colours ? srgb_encode(value) : value);
        }
        free(linear_in);
        free(linear_out);
    }

    write_file(argv[11], out, out_samples * format.bytes);
    free(in);
    free(out);
    return 0;
}
