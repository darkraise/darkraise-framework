/* Decodes one PNG with libpng into canonical RGBA16 PAM.
 * Exit 0: the PAM is complete. Exit 2: libpng refused the file (its message on stderr).
 * Any other status is a tool failure, never a verdict on the file. */
#include <png.h>
#include <setjmp.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static char error_text[1024];

static void on_error(png_structp png, png_const_charp message)
{
    snprintf(error_text, sizeof error_text, "%s", message);
    png_longjmp(png, 1);
}

static void on_warning(png_structp png, png_const_charp message)
{
    (void)png;
    (void)message;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("%s\n", png_get_libpng_ver(NULL));
        return 0;
    }
    if (argc != 3) {
        fprintf(stderr, "usage: png_reference <in.png> <out.pam> | --version\n");
        return 64;
    }

    FILE *in = fopen(argv[1], "rb");
    if (in == NULL) {
        perror(argv[1]);
        return 66;
    }
    png_structp png = png_create_read_struct(PNG_LIBPNG_VER_STRING, NULL, on_error, on_warning);
    png_infop info = png == NULL ? NULL : png_create_info_struct(png);
    if (info == NULL) {
        fprintf(stderr, "cannot allocate the libpng structures\n");
        return 70;
    }

    /* Assigned after setjmp and freed on the error path, so they must survive the longjmp. */
    png_bytep volatile pixels = NULL;
    png_bytepp volatile rows = NULL;
    if (setjmp(png_jmpbuf(png))) {
        fprintf(stderr, "%s\n", error_text);
        free(rows);
        free(pixels);
        png_destroy_read_struct(&png, &info, NULL);
        fclose(in);
        return 2;
    }

    png_init_io(png, in);
    png_read_info(png, info);
    png_set_expand(png);
    png_set_expand_16(png);
    png_set_gray_to_rgb(png);
    png_set_add_alpha(png, 0xFFFF, PNG_FILLER_AFTER);
    png_set_interlace_handling(png);
    png_read_update_info(png, info);

    png_uint_32 width = png_get_image_width(png, info);
    png_uint_32 height = png_get_image_height(png, info);
    size_t row_bytes = png_get_rowbytes(png, info);
    if (row_bytes != (size_t)width * 8) {
        fprintf(stderr, "row of %zu bytes for width %u is not RGBA16\n", row_bytes, (unsigned)width);
        return 70;
    }
    pixels = malloc(row_bytes * height);
    rows = malloc(sizeof(png_bytep) * height);
    if (pixels == NULL || rows == NULL) {
        fprintf(stderr, "cannot allocate %ux%u pixels\n", (unsigned)width, (unsigned)height);
        return 70;
    }
    for (png_uint_32 y = 0; y < height; y++)
        rows[y] = pixels + y * row_bytes;
    png_read_image(png, rows);
    png_read_end(png, NULL);

    /* libpng writes 16-bit samples big-endian, which is PAM's byte order. */
    FILE *out = fopen(argv[2], "wb");
    if (out == NULL) {
        perror(argv[2]);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", (unsigned)width,
            (unsigned)height);
    size_t total = row_bytes * height;
    if (fwrite(pixels, 1, total, out) != total || fclose(out) != 0) {
        perror(argv[2]);
        return 74;
    }

    free(rows);
    free(pixels);
    png_destroy_read_struct(&png, &info, NULL);
    fclose(in);
    return 0;
}
