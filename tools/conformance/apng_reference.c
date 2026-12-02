/* Decodes one PNG or APNG with libpng and the APNG patch into composited canonical RGBA16 PAM frames.
 *
 *   apng_reference [--still] <in.png> <out-prefix>
 *   apng_reference --version
 *
 * Exit 0: <out-prefix>-<i>.pam per composited frame and one JSON line on stdout,
 *   {"frames": n, "loopCount": p, "delayTicks": [...]} for an animation,
 *   {"frames": 1, "fallback": true} for the default image of a file whose animation is broken (or with --still),
 *   {"frames": 1} for a file with no acTL.
 * Exit 2: libpng refused the file (its message on stderr).
 * Any other status is a tool failure, never a verdict on the file. */
#include <png.h>
#include <setjmp.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef PNG_READ_APNG_SUPPORTED
#error "apng_reference needs libpng built with the APNG patch"
#endif

/* Warnings that do not make an animation broken: an ancillary chunk between two frames, OVER on an opaque image (both
 * allowed), and a second acTL or an acTL after IDAT (ignored, as the APNG rules say). */
static const char *const harmless_warnings[] = {
    "Skipped (ignored) a chunk between APNG chunks",
    "PNG_BLEND_OP_OVER is meaningless and wasteful for opaque images, ignored",
    "Duplicate acTL skipped",
    "Invalid acTL after IDAT skipped",
};

static char error_text[1024];
static int warnings_fail;

typedef struct {
    const png_byte *data;
    size_t size;
    size_t at;
} memory_reader;

static void on_error(png_structp png, png_const_charp message)
{
    snprintf(error_text, sizeof error_text, "%s", message);
    png_longjmp(png, 1);
}

/* While the animation is read, any other warning means the patch skipped or distrusted an animation chunk, so the
 * animation is broken and the file falls back to its default image. */
static void on_warning(png_structp png, png_const_charp message)
{
    if (!warnings_fail)
        return;
    for (size_t i = 0; i < sizeof harmless_warnings / sizeof harmless_warnings[0]; i++)
        if (strcmp(message, harmless_warnings[i]) == 0)
            return;
    snprintf(error_text, sizeof error_text, "%s", message);
    png_longjmp(png, 1);
}

static void read_memory(png_structp png, png_bytep out, size_t length)
{
    memory_reader *reader = (memory_reader *)png_get_io_ptr(png);
    if (length > reader->size - reader->at)
        png_error(png, "Read Error");
    memcpy(out, reader->data + reader->at, length);
    reader->at += length;
}

static int read_file(const char *path, png_byte **data, size_t *size)
{
    FILE *in = fopen(path, "rb");
    if (in == NULL) {
        perror(path);
        return 66;
    }
    size_t capacity = 1 << 16, used = 0;
    png_byte *buffer = malloc(capacity);
    for (;;) {
        if (buffer == NULL) {
            fprintf(stderr, "cannot allocate the input buffer\n");
            fclose(in);
            return 70;
        }
        used += fread(buffer + used, 1, capacity - used, in);
        if (used < capacity)
            break;
        capacity *= 2;
        png_byte *grown = realloc(buffer, capacity);
        if (grown == NULL)
            free(buffer);
        buffer = grown;
    }
    if (ferror(in)) {
        perror(path);
        free(buffer);
        fclose(in);
        return 66;
    }
    fclose(in);
    *data = buffer;
    *size = used;
    return 0;
}

static uint32_t be32(const png_byte *p)
{
    return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3];
}

/* The number of chunks of the type in a walk of the file, which stops where a length runs off the end. */
static png_uint_32 count_chunks(const png_byte *data, size_t size, const char *type)
{
    png_uint_32 count = 0;
    for (size_t at = 8; at + 12 <= size;) {
        uint32_t length = be32(data + at);
        if (length > size - at - 12)
            break;
        if (memcmp(data + at + 4, type, 4) == 0)
            count++;
        at += (size_t)length + 12;
    }
    return count;
}

/* The file without its acTL, fcTL and fdAT chunks: the still image a decoder that ignores the animation sees.
 * A chunk walk that runs off the end keeps the rest unchanged for libpng to judge. */
static size_t strip_animation(const png_byte *data, size_t size, png_byte *out)
{
    size_t at = 8, written = size < 8 ? size : 8;
    memcpy(out, data, written);
    while (at + 12 <= size) {
        uint32_t length = be32(data + at);
        if (length > size - at - 12) {
            break;
        }
        size_t chunk = (size_t)length + 12;
        const png_byte *type = data + at + 4;
        int animation = memcmp(type, "acTL", 4) == 0 || memcmp(type, "fcTL", 4) == 0 || memcmp(type, "fdAT", 4) == 0;
        if (!animation) {
            memcpy(out + written, data + at, chunk);
            written += chunk;
        }
        at += chunk;
    }
    memcpy(out + written, data + at, size - at);
    return written + (size - at);
}

static void set_transforms(png_structp png)
{
    png_set_expand(png);
    png_set_gray_to_rgb(png);
    png_set_add_alpha(png, 0xFFFF, PNG_FILLER_AFTER);
    (void)png_set_interlace_handling(png);
}

static int write_pam(const char *prefix, int index, const png_byte *canvas, png_uint_32 width, png_uint_32 height,
                     int wide)
{
    char path[4096];
    snprintf(path, sizeof path, "%s-%d.pam", prefix, index);
    FILE *out = fopen(path, "wb");
    if (out == NULL) {
        perror(path);
        return 73;
    }
    fprintf(out, "P7\nWIDTH %u\nHEIGHT %u\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n", (unsigned)width,
            (unsigned)height);
    size_t samples = (size_t)width * height * 4;
    if (wide) {
        /* libpng writes 16-bit samples big-endian, which is PAM's byte order. */
        if (fwrite(canvas, 2, samples, out) != samples) {
            perror(path);
            fclose(out);
            return 74;
        }
    } else {
        for (size_t i = 0; i < samples; i++) {
            png_byte pair[2] = {canvas[i], canvas[i]};
            if (fwrite(pair, 1, 2, out) != 2) {
                perror(path);
                fclose(out);
                return 74;
            }
        }
    }
    if (fclose(out) != 0) {
        perror(path);
        return 74;
    }
    return 0;
}

static void remove_frames(const char *prefix, int from, int to)
{
    char path[4096];
    for (int i = from; i < to; i++) {
        snprintf(path, sizeof path, "%s-%d.pam", prefix, i);
        remove(path);
    }
}

static uint32_t sample(const png_byte *p, int wide)
{
    return wide ? (uint32_t)p[0] << 8 | p[1] : p[0];
}

static void put(png_byte *p, uint64_t value, int wide)
{
    if (wide) {
        p[0] = (png_byte)(value >> 8);
        p[1] = (png_byte)value;
    } else {
        p[0] = (png_byte)value;
    }
}

/* apngdis 2.9's OVER at canvas maximum m, in 64-bit integers, truncating. */
static void blend_over(png_byte *dst, const png_byte *src, int wide)
{
    uint64_t m = wide ? 65535 : 255;
    int step = wide ? 2 : 1;
    uint64_t sa = sample(src + 3 * step, wide), da = sample(dst + 3 * step, wide);
    if (sa == m || (sa != 0 && da == 0)) {
        memcpy(dst, src, 4 * (size_t)step);
        return;
    }
    if (sa == 0)
        return;
    uint64_t u = sa * m, v = (m - sa) * da, al = u + v;
    for (int c = 0; c < 3; c++)
        put(dst + c * step, (sample(src + c * step, wide) * u + sample(dst + c * step, wide) * v) / al, wide);
    put(dst + 3 * step, al / m, wide);
}

static long long delay_ticks(png_uint_16 num, png_uint_16 den)
{
    long long d = den == 0 ? 100 : den;
    return ((long long)num * 10000000LL + d / 2) / d;
}

typedef struct {
    png_structp png;
    png_infop info;
    png_byte *canvas;
    png_byte *saved;
    png_byte *frame;
    png_bytep *rows;
    long long *delays;
} decode_state;

/* Static, so what is assigned after setjmp survives the longjmp. */
static decode_state shared_state;

static void release(decode_state *state)
{
    png_destroy_read_struct(&state->png, &state->info, NULL);
    free(state->canvas);
    free(state->saved);
    free(state->frame);
    free(state->rows);
    free(state->delays);
    memset(state, 0, sizeof *state);
}

/* Reads the animation; returns 0 with the frames written, 1 when the animation is broken (error_text says why), 3 when
 * the file has no acTL, or a tool failure status. */
static int decode_animation(memory_reader *reader, const char *prefix, int *written)
{
    decode_state *state = &shared_state;
    memset(state, 0, sizeof *state);
    *written = 0;
    state->png = png_create_read_struct(PNG_LIBPNG_VER_STRING, NULL, on_error, on_warning);
    state->info = state->png == NULL ? NULL : png_create_info_struct(state->png);
    if (state->info == NULL) {
        fprintf(stderr, "cannot allocate the libpng structures\n");
        return 70;
    }
    if (setjmp(png_jmpbuf(state->png))) {
        warnings_fail = 0;
        release(state);
        return 1;
    }
    warnings_fail = 1;
    png_set_read_fn(state->png, reader, read_memory);
    png_read_info(state->png, state->info);

    png_uint_32 num_frames = 0, num_plays = 0;
    if (!png_get_acTL(state->png, state->info, &num_frames, &num_plays)) {
        warnings_fail = 0;
        release(state);
        return 3;
    }
    int hidden = png_get_first_frame_is_hidden(state->png, state->info) != 0;
    /* libpng passes fcTL chunks past acTL's count to its unknown-chunk handler without a word; they are a defect. */
    if (count_chunks(reader->data, reader->size, "fcTL") > num_frames - (png_uint_32)hidden)
        png_error(state->png, "an fcTL past num_frames");
    int wide = png_get_bit_depth(state->png, state->info) == 16;
    png_uint_32 width = png_get_image_width(state->png, state->info);
    png_uint_32 height = png_get_image_height(state->png, state->info);
    set_transforms(state->png);
    png_read_update_info(state->png, state->info);

    size_t pixel = wide ? 8 : 4, stride = (size_t)width * pixel, bytes = stride * height;
    int frames = (int)num_frames - hidden;
    state->canvas = calloc(bytes, 1);
    state->saved = malloc(bytes);
    state->frame = malloc(bytes);
    state->rows = malloc(sizeof(png_bytep) * height);
    state->delays = malloc(sizeof(long long) * (frames > 0 ? (size_t)frames : 1));
    if (state->canvas == NULL || state->saved == NULL || state->frame == NULL || state->rows == NULL ||
        state->delays == NULL) {
        fprintf(stderr, "cannot allocate a %ux%u canvas\n", (unsigned)width, (unsigned)height);
        release(state);
        return 70;
    }

    for (png_uint_32 image = 0; image < num_frames; image++) {
        png_read_frame_head(state->png, state->info);
        png_uint_32 w = width, h = height, x = 0, y = 0;
        png_uint_16 delay_num = 0, delay_den = 0;
        png_byte dispose = PNG_DISPOSE_OP_NONE, blend = PNG_BLEND_OP_SOURCE;
        int animated = !(hidden && image == 0);
        if (animated && !png_get_next_frame_fcTL(state->png, state->info, &w, &h, &x, &y, &delay_num, &delay_den,
                                                 &dispose, &blend))
            png_error(state->png, "a frame has no fcTL");
        size_t frame_stride = (size_t)w * pixel;
        for (png_uint_32 row = 0; row < h; row++)
            state->rows[row] = state->frame + row * frame_stride;
        png_read_image(state->png, state->rows);
        if (!animated)
            continue;

        int index = (int)image - hidden;
        if (index == 0) {
            blend = PNG_BLEND_OP_SOURCE;
            if (dispose == PNG_DISPOSE_OP_PREVIOUS)
                dispose = PNG_DISPOSE_OP_BACKGROUND;
        }
        if (dispose == PNG_DISPOSE_OP_PREVIOUS)
            memcpy(state->saved, state->canvas, bytes);
        for (png_uint_32 row = 0; row < h; row++) {
            png_byte *dst = state->canvas + (y + row) * stride + x * pixel;
            const png_byte *src = state->rows[row];
            if (blend == PNG_BLEND_OP_SOURCE) {
                memcpy(dst, src, frame_stride);
                continue;
            }
            for (png_uint_32 i = 0; i < w; i++)
                blend_over(dst + i * pixel, src + i * pixel, wide);
        }
        int status = write_pam(prefix, index, state->canvas, width, height, wide);
        if (status != 0) {
            release(state);
            return status;
        }
        *written = index + 1;
        state->delays[index] = delay_ticks(delay_num, delay_den);
        if (dispose == PNG_DISPOSE_OP_BACKGROUND) {
            for (png_uint_32 row = 0; row < h; row++)
                memset(state->canvas + (y + row) * stride + x * pixel, 0, frame_stride);
        } else if (dispose == PNG_DISPOSE_OP_PREVIOUS) {
            memcpy(state->canvas, state->saved, bytes);
        }
    }
    png_read_end(state->png, NULL);
    warnings_fail = 0;

    printf("{\"frames\": %d, \"loopCount\": %u, \"delayTicks\": [", frames, (unsigned)num_plays);
    for (int i = 0; i < frames; i++)
        printf(i == 0 ? "%lld" : ", %lld", state->delays[i]);
    printf("]}\n");
    release(state);
    return 0;
}

/* Reads the default image of the file with its animation chunks removed; exit 0 or 2 as main documents. */
static int decode_still(memory_reader *reader, const char *prefix)
{
    decode_state *state = &shared_state;
    memset(state, 0, sizeof *state);
    state->png = png_create_read_struct(PNG_LIBPNG_VER_STRING, NULL, on_error, on_warning);
    state->info = state->png == NULL ? NULL : png_create_info_struct(state->png);
    if (state->info == NULL) {
        fprintf(stderr, "cannot allocate the libpng structures\n");
        return 70;
    }
    if (setjmp(png_jmpbuf(state->png))) {
        fprintf(stderr, "%s\n", error_text);
        release(state);
        return 2;
    }
    png_set_read_fn(state->png, reader, read_memory);
    png_read_info(state->png, state->info);
    int wide = png_get_bit_depth(state->png, state->info) == 16;
    png_uint_32 width = png_get_image_width(state->png, state->info);
    png_uint_32 height = png_get_image_height(state->png, state->info);
    set_transforms(state->png);
    png_read_update_info(state->png, state->info);
    size_t stride = (size_t)width * (wide ? 8 : 4);
    if (png_get_rowbytes(state->png, state->info) != stride) {
        fprintf(stderr, "row of %zu bytes for width %u is not RGBA\n", png_get_rowbytes(state->png, state->info),
                (unsigned)width);
        release(state);
        return 70;
    }
    state->canvas = malloc(stride * height);
    state->rows = malloc(sizeof(png_bytep) * height);
    if (state->canvas == NULL || state->rows == NULL) {
        fprintf(stderr, "cannot allocate %ux%u pixels\n", (unsigned)width, (unsigned)height);
        release(state);
        return 70;
    }
    for (png_uint_32 y = 0; y < height; y++)
        state->rows[y] = state->canvas + y * stride;
    png_read_image(state->png, state->rows);
    int status = write_pam(prefix, 0, state->canvas, width, height, wide);
    release(state);
    return status;
}

int main(int argc, char **argv)
{
    if (argc == 2 && strcmp(argv[1], "--version") == 0) {
        printf("libpng %s\n", png_get_libpng_ver(NULL));
        return 0;
    }
    int still = argc == 4 && strcmp(argv[1], "--still") == 0;
    if (argc != 3 && !still) {
        fprintf(stderr, "usage: apng_reference [--still] <in.png> <out-prefix> | --version\n");
        return 64;
    }
    const char *input = argv[argc - 2], *prefix = argv[argc - 1];
    png_byte *data = NULL;
    size_t size = 0;
    int status = read_file(input, &data, &size);
    if (status != 0)
        return status;

    int fallback = still;
    if (!still) {
        memory_reader reader = {data, size, 0};
        int written = 0;
        status = decode_animation(&reader, prefix, &written);
        if (status == 0) {
            free(data);
            return 0;
        }
        remove_frames(prefix, 0, written);
        if (status == 1) {
            fallback = 1;
            fprintf(stderr, "animation ignored: %s\n", error_text);
        } else if (status != 3) {
            free(data);
            return status;
        }
    }

    png_byte *stripped = malloc(size > 8 ? size : 8);
    if (stripped == NULL) {
        fprintf(stderr, "cannot allocate the input buffer\n");
        free(data);
        return 70;
    }
    memory_reader reader = {stripped, strip_animation(data, size, stripped), 0};
    status = decode_still(&reader, prefix);
    free(stripped);
    free(data);
    if (status == 0)
        printf(fallback ? "{\"frames\": 1, \"fallback\": true}\n" : "{\"frames\": 1}\n");
    return status;
}
