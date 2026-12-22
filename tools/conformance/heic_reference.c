/*
 * heic_reference: the libheif reference of the HEIC corpus (conformance/heic), built by hevc_build.py against the
 * libheif, libde265 and x265 of metadata_tools.json's pins.
 *
 *   heic_reference facts FILE OUTDIR
 *       read FILE with libheif, decode its primary image and every auxiliary image of it, and print one JSON object:
 *       {"primary": id, "image": IMAGE, "auxiliary": [IMAGE + {"urn": text}, ...], "depth": [{"id": id,
 *       "representation": {...} | null}, ...], "metadata": [{"type": "Exif"|"mime", "content_type": text,
 *       "bytes": n}, ...], "icc": n}
 *       where IMAGE is {"id": id, "width": ispe w, "height": ispe h, "alpha": bool, "premultiplied": bool,
 *       "luma_bits": n, "chroma_bits": n, "tiling": {"columns", "rows", "tile_width", "tile_height", "image_width",
 *       "image_height", "tiles": [id, ...] row by row} | null, "colour": {"handle": NCLX | null, "image": NCLX | null,
 *       "profile": "nclx"|"prof"|"rICC"|null}, "chroma": "400"|"420"|"422"|"444", "planes": [{"channel":
 *       "y"|"u"|"v"|"a", "width", "height", "depth", "file": name}, ...]}
 *       and NCLX is {"primaries", "transfer", "matrix", "full_range"}. The image is decoded in its own colour space and
 *       chroma (no conversion) with transformations ignored, so the planes are the coded ones, grids and iden
 *       assembled; each plane is written to OUTDIR/<image id>-<channel>.raw as 16-bit little-endian samples, row by
 *       row. "handle" is libheif's nclx of the item (from colr), "image" the nclx libheif resolves for the decoded
 *       image (decoded with output_image_nclx_profile_passthrough, so no conversion changes the samples). A refusal
 *       prints {"error": text, "stage": "read"|"decode"} and exits 3.
 *
 *   heic_reference encode RGBA WIDTH HEIGHT QUALITY OUT [--premultiplied]
 *       encode RGBA (interleaved 8-bit R, G, B, A rows, no padding) as libheif drives x265 (one thread, lossy QUALITY)
 *       and write OUT, as heif-enc does for a PNG with alpha: the alpha plane as a 4:0:0 auxiliary item.
 */
#define _POSIX_C_SOURCE 200809L
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "libheif/heif.h"

/* The process's stdout while facts() prints into a memory stream, so a refusal prints only its error object. */
static FILE * real_stdout;

static void fail(const char * stage, const char * message)
{
    FILE * out = real_stdout ? real_stdout : stdout;
    fprintf(out, "{\"error\": \"");
    for (const char * c = message; *c; ++c) {
        if (*c == '"' || *c == '\\')
            fputc('\\', out);
        fputc(*c >= 32 ? *c : ' ', out);
    }
    fprintf(out, "\", \"stage\": \"%s\"}\n", stage);
    exit(3);
}

static void check(struct heif_error error, const char * stage)
{
    if (error.code != heif_error_Ok)
        fail(stage, error.message);
}

static void print_string(const char * text)
{
    putchar('"');
    for (const char * c = text; *c; ++c) {
        if (*c == '"' || *c == '\\')
            putchar('\\');
        putchar(*c >= 32 ? *c : ' ');
    }
    putchar('"');
}

static void print_nclx(const struct heif_color_profile_nclx * nclx)
{
    if (!nclx) {
        printf("null");
        return;
    }
    printf("{\"primaries\": %d, \"transfer\": %d, \"matrix\": %d, \"full_range\": %s}", (int)nclx->color_primaries,
           (int)nclx->transfer_characteristics, (int)nclx->matrix_coefficients, nclx->full_range_flag ? "true" : "false");
}

static const char * chroma_name(enum heif_chroma chroma)
{
    switch (chroma) {
    case heif_chroma_monochrome:
        return "400";
    case heif_chroma_420:
        return "420";
    case heif_chroma_422:
        return "422";
    case heif_chroma_444:
        return "444";
    default:
        return "other";
    }
}

static void write_plane(const struct heif_image * image, enum heif_channel channel, const char * path, int * width,
                        int * height, int * depth)
{
    size_t stride = 0;
    const uint8_t * data = heif_image_get_plane_readonly2(image, channel, &stride);
    *width = heif_image_get_width(image, channel);
    *height = heif_image_get_height(image, channel);
    *depth = heif_image_get_bits_per_pixel_range(image, channel);
    if (!data || *width <= 0 || *height <= 0)
        fail("decode", "a plane without samples");
    FILE * f = fopen(path, "wb");
    if (!f)
        fail("decode", "cannot write a plane file");
    uint8_t * row = malloc((size_t)*width * 2);
    for (int y = 0; y < *height; ++y) {
        const uint8_t * line = data + (size_t)y * stride;
        for (int x = 0; x < *width; ++x) {
            uint16_t value = *depth > 8 ? (uint16_t)(line[2 * x] | (line[2 * x + 1] << 8)) : line[x];
            row[2 * x] = (uint8_t)(value & 0xFF);
            row[2 * x + 1] = (uint8_t)(value >> 8);
        }
        fwrite(row, 1, (size_t)*width * 2, f);
    }
    free(row);
    fclose(f);
}

static void print_image(struct heif_context * context, const struct heif_image_handle * handle, const char * outdir)
{
    (void)context;
    heif_item_id id = heif_image_handle_get_item_id(handle);
    printf("{\"id\": %u, \"width\": %d, \"height\": %d, \"alpha\": %s, \"premultiplied\": %s, \"luma_bits\": %d, "
           "\"chroma_bits\": %d, ",
           id, heif_image_handle_get_ispe_width(handle), heif_image_handle_get_ispe_height(handle),
           heif_image_handle_has_alpha_channel(handle) ? "true" : "false",
           heif_image_handle_is_premultiplied_alpha(handle) ? "true" : "false",
           heif_image_handle_get_luma_bits_per_pixel(handle), heif_image_handle_get_chroma_bits_per_pixel(handle));

    struct heif_image_tiling tiling;
    memset(&tiling, 0, sizeof tiling);
    tiling.version = 1;
    struct heif_error error = heif_image_handle_get_image_tiling(handle, 0, &tiling);
    if (error.code == heif_error_Ok && (tiling.num_columns > 1 || tiling.num_rows > 1)) {
        printf("\"tiling\": {\"columns\": %u, \"rows\": %u, \"tile_width\": %u, \"tile_height\": %u, "
               "\"image_width\": %u, \"image_height\": %u, \"tiles\": [",
               tiling.num_columns, tiling.num_rows, tiling.tile_width, tiling.tile_height, tiling.image_width,
               tiling.image_height);
        for (uint32_t y = 0; y < tiling.num_rows; ++y)
            for (uint32_t x = 0; x < tiling.num_columns; ++x) {
                heif_item_id tile = 0;
                check(heif_image_handle_get_grid_image_tile_id(handle, 0, x, y, &tile), "read");
                printf("%s%u", x == 0 && y == 0 ? "" : ", ", tile);
            }
        printf("]}, ");
    }
    else {
        printf("\"tiling\": null, ");
    }

    struct heif_color_profile_nclx * handle_nclx = NULL;
    if (heif_image_handle_get_nclx_color_profile(handle, &handle_nclx).code != heif_error_Ok)
        handle_nclx = NULL;
    enum heif_color_profile_type profile = heif_image_handle_get_color_profile_type(handle);

    struct heif_decoding_options * options = heif_decoding_options_alloc();
    options->ignore_transformations = 1;
    options->convert_hdr_to_8bit = 0;
    /* Without passthrough libheif converts the samples to full-range sRGB's nclx; with it the image keeps (and
     * reports) the nclx libheif resolves for the item, and the planes are the coded ones. */
    options->output_image_nclx_profile_passthrough = 1;
    struct heif_image * image = NULL;
    check(heif_decode_image(handle, &image, heif_colorspace_undefined, heif_chroma_undefined, options), "decode");
    heif_decoding_options_free(options);

    struct heif_color_profile_nclx * image_nclx = NULL;
    if (heif_image_get_nclx_color_profile(image, &image_nclx).code != heif_error_Ok)
        image_nclx = NULL;
    printf("\"colour\": {\"handle\": ");
    print_nclx(handle_nclx);
    printf(", \"image\": ");
    print_nclx(image_nclx);
    printf(", \"profile\": %s}, ",
           profile == heif_color_profile_type_nclx   ? "\"nclx\""
           : profile == heif_color_profile_type_prof ? "\"prof\""
           : profile == heif_color_profile_type_rICC ? "\"rICC\""
                                                     : "null");
    heif_nclx_color_profile_free(handle_nclx);
    heif_nclx_color_profile_free(image_nclx);

    printf("\"chroma\": \"%s\", \"planes\": [", chroma_name(heif_image_get_chroma_format(image)));
    static const struct
    {
        enum heif_channel channel;
        const char * name;
    } channels[] = {{heif_channel_Y, "y"}, {heif_channel_Cb, "u"}, {heif_channel_Cr, "v"}, {heif_channel_Alpha, "a"}};
    int first = 1;
    for (size_t c = 0; c < sizeof channels / sizeof channels[0]; ++c) {
        if (!heif_image_has_channel(image, channels[c].channel))
            continue;
        char name[64], path[4096];
        snprintf(name, sizeof name, "%u-%s.raw", id, channels[c].name);
        snprintf(path, sizeof path, "%s/%s", outdir, name);
        int width, height, depth;
        write_plane(image, channels[c].channel, path, &width, &height, &depth);
        printf("%s{\"channel\": \"%s\", \"width\": %d, \"height\": %d, \"depth\": %d, \"file\": \"%s\"}",
               first ? "" : ", ", channels[c].name, width, height, depth, name);
        first = 0;
    }
    printf("]}");
    heif_image_release(image);
}

static int facts(const char * file, const char * outdir)
{
    struct heif_context * context = heif_context_alloc();
    check(heif_context_read_from_file(context, file, NULL), "read");
    struct heif_image_handle * primary = NULL;
    check(heif_context_get_primary_image_handle(context, &primary), "read");

    /* Decode everything before printing, so a refusal prints only the error object. */
    char * buffer = NULL;
    size_t size = 0;
    real_stdout = stdout;
    stdout = open_memstream(&buffer, &size);

    printf("{\"primary\": %u, \"image\": ", heif_image_handle_get_item_id(primary));
    print_image(context, primary, outdir);

    int count = heif_image_handle_get_number_of_auxiliary_images(primary, 0);
    heif_item_id * ids = calloc((size_t)(count > 0 ? count : 1), sizeof(heif_item_id));
    heif_image_handle_get_list_of_auxiliary_image_IDs(primary, 0, ids, count);
    printf(", \"auxiliary\": [");
    for (int i = 0; i < count; ++i) {
        struct heif_image_handle * aux = NULL;
        check(heif_image_handle_get_auxiliary_image_handle(primary, ids[i], &aux), "read");
        const char * urn = NULL;
        check(heif_image_handle_get_auxiliary_type(aux, &urn), "read");
        printf("%s{\"urn\": ", i ? ", " : "");
        print_string(urn ? urn : "");
        heif_image_handle_release_auxiliary_type(aux, &urn);
        printf(", \"image\": ");
        print_image(context, aux, outdir);
        printf("}");
        heif_image_handle_release(aux);
    }
    free(ids);

    count = heif_image_handle_get_number_of_depth_images(primary);
    ids = calloc((size_t)(count > 0 ? count : 1), sizeof(heif_item_id));
    heif_image_handle_get_list_of_depth_image_IDs(primary, ids, count);
    printf("], \"depth\": [");
    for (int i = 0; i < count; ++i) {
        const struct heif_depth_representation_info * info = NULL;
        printf("%s{\"id\": %u, \"representation\": ", i ? ", " : "", ids[i]);
        if (heif_image_handle_get_depth_image_representation_info(primary, ids[i], &info) && info) {
            printf("{\"type\": %d, \"disparity_reference_view\": %u", (int)info->depth_representation_type,
                   info->disparity_reference_view);
            if (info->has_z_near)
                printf(", \"z_near\": %.17g", info->z_near);
            if (info->has_z_far)
                printf(", \"z_far\": %.17g", info->z_far);
            if (info->has_d_min)
                printf(", \"d_min\": %.17g", info->d_min);
            if (info->has_d_max)
                printf(", \"d_max\": %.17g", info->d_max);
            printf("}");
            heif_depth_representation_info_free(info);
        }
        else {
            printf("null");
        }
        printf("}");
    }
    free(ids);

    count = heif_image_handle_get_number_of_metadata_blocks(primary, NULL);
    ids = calloc((size_t)(count > 0 ? count : 1), sizeof(heif_item_id));
    heif_image_handle_get_list_of_metadata_block_IDs(primary, NULL, ids, count);
    printf("], \"metadata\": [");
    for (int i = 0; i < count; ++i) {
        printf("%s{\"type\": ", i ? ", " : "");
        print_string(heif_image_handle_get_metadata_type(primary, ids[i]));
        printf(", \"content_type\": ");
        print_string(heif_image_handle_get_metadata_content_type(primary, ids[i]));
        printf(", \"bytes\": %zu}", heif_image_handle_get_metadata_size(primary, ids[i]));
    }
    free(ids);
    printf("], \"icc\": %zu}\n", heif_image_handle_get_raw_color_profile_size(primary));

    fclose(stdout);
    stdout = real_stdout;
    real_stdout = NULL;
    fwrite(buffer, 1, size, stdout);
    free(buffer);
    heif_image_handle_release(primary);
    heif_context_free(context);
    return 0;
}

static int encode(const char * input, int width, int height, int quality, const char * output, int premultiplied)
{
    FILE * f = fopen(input, "rb");
    if (!f)
        fail("read", "cannot open the RGBA file");
    size_t bytes = (size_t)width * height * 4;
    uint8_t * rgba = malloc(bytes);
    if (fread(rgba, 1, bytes, f) != bytes)
        fail("read", "the RGBA file is shorter than WIDTH x HEIGHT x 4");
    fclose(f);

    struct heif_image * image = NULL;
    check(heif_image_create(width, height, heif_colorspace_RGB, heif_chroma_interleaved_RGBA, &image), "encode");
    check(heif_image_add_plane(image, heif_channel_interleaved, width, height, 8), "encode");
    size_t stride = 0;
    uint8_t * plane = heif_image_get_plane2(image, heif_channel_interleaved, &stride);
    for (int y = 0; y < height; ++y)
        memcpy(plane + (size_t)y * stride, rgba + (size_t)y * width * 4, (size_t)width * 4);
    free(rgba);
    heif_image_set_premultiplied_alpha(image, premultiplied);

    struct heif_context * context = heif_context_alloc();
    struct heif_encoder * encoder = NULL;
    check(heif_context_get_encoder_for_format(context, heif_compression_HEVC, &encoder), "encode");
    check(heif_encoder_set_lossy_quality(encoder, quality), "encode");
    check(heif_encoder_set_parameter_string(encoder, "x265:pools", "none"), "encode");
    check(heif_encoder_set_parameter_string(encoder, "x265:frame-threads", "1"), "encode");
    struct heif_image_handle * handle = NULL;
    check(heif_context_encode_image(context, image, encoder, NULL, &handle), "encode");
    check(heif_context_write_to_file(context, output), "encode");
    heif_image_handle_release(handle);
    heif_encoder_release(encoder);
    heif_image_release(image);
    heif_context_free(context);
    printf("{\"written\": true}\n");
    return 0;
}

int main(int argc, char ** argv)
{
    if (argc == 4 && strcmp(argv[1], "facts") == 0)
        return facts(argv[2], argv[3]);
    if ((argc == 7 || (argc == 8 && strcmp(argv[7], "--premultiplied") == 0)) && strcmp(argv[1], "encode") == 0)
        return encode(argv[2], atoi(argv[3]), atoi(argv[4]), atoi(argv[5]), argv[6], argc == 8);
    fprintf(stderr, "usage: heic_reference facts FILE OUTDIR | encode RGBA WIDTH HEIGHT QUALITY OUT [--premultiplied]\n");
    return 2;
}
