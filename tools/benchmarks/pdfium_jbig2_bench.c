#define _POSIX_C_SOURCE 200809L

#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

/* The functions of PDFium's public/fpdfview.h and public/fpdf_edit.h this uses; the wheel holds the library alone. */
typedef void *document_t;
typedef void *page_t;
typedef void *object_t;
typedef void *bitmap_t;
void FPDF_InitLibrary(void);
document_t FPDF_LoadMemDocument(const void *data, int size, const char *password);
void FPDF_CloseDocument(document_t document);
page_t FPDF_LoadPage(document_t document, int index);
void FPDF_ClosePage(page_t page);
object_t FPDFPage_GetObject(page_t page, int index);
bitmap_t FPDFImageObj_GetBitmap(object_t image);
int FPDFBitmap_GetFormat(bitmap_t bitmap);
void *FPDFBitmap_GetBuffer(bitmap_t bitmap);
int FPDFBitmap_GetWidth(bitmap_t bitmap);
int FPDFBitmap_GetHeight(bitmap_t bitmap);
int FPDFBitmap_GetStride(bitmap_t bitmap);
void FPDFBitmap_Destroy(bitmap_t bitmap);
#define BITMAP_GRAY 1

/* The build line of rows.json gives the version from the pin it fetches. */
#define LIBRARY "PDFium " PDFIUM_VERSION

#define MESSAGE_SIZE 256
#define FILE_HEADER 13
/* Immediate regions; the type one higher says lossless. */
#define SEGMENT_TEXT 6
#define SEGMENT_GENERIC 38
#define SEGMENT_PAGE 48
#define REGION_HEADER 17

typedef enum { KIND_GENERIC, KIND_SYMBOL, KIND_MMR, KIND_OTHER } kind_t;

typedef struct {
    unsigned char *data;
    size_t size;
} buffer_t;

/* A page's file as the PDF it is timed in. */
typedef struct {
    const char *file;
    buffer_t pdf;
    int width;
    int height;
    bitmap_t bitmap;
} input_t;

static const char *const kinds[3] = {"generic", "symbol", "mmr"};

_Noreturn static void usage(const char *reason) {
    fprintf(stderr, "pdfium_jbig2_bench: %s\n", reason);
    fprintf(stderr, "pdfium_jbig2_bench: usage: pdfium_jbig2_bench decode.<generic|symbol|mmr> --warmup <w> "
                    "--passes <p> --options {} <file>...\n");
    exit(2);
}

_Noreturn static void fail(const char *file, const char *message) {
    fprintf(stderr, "pdfium_jbig2_bench: %s: %s\n", file, message);
    exit(1);
}

static void *allocate(const char *file, size_t size) {
    void *block = malloc(size == 0 ? 1 : size);
    if (block == NULL) fail(file, "out of memory");
    return block;
}

static void read_file(const char *file, buffer_t *out) {
    FILE *f = fopen(file, "rb");
    if (f == NULL) fail(file, strerror(errno));
    if (fseek(f, 0, SEEK_END) != 0) fail(file, "cannot seek");
    long size = ftell(f);
    if (size < 0 || fseek(f, 0, SEEK_SET) != 0) fail(file, "cannot seek");
    out->size = (size_t)size;
    out->data = allocate(file, out->size);
    if (fread(out->data, 1, out->size, f) != out->size) fail(file, "cannot read");
    fclose(f);
}

static uint32_t big_endian(const unsigned char *p) {
    return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3];
}

/* Walks the segments of a sequential file of one page: its size, and its coding by the first region segment. */
static kind_t inspect(const char *file, const buffer_t *input, int *width, int *height) {
    static const unsigned char signature[9] = {0x97, 'J', 'B', '2', 13, 10, 26, 10, 1};
    if (input->size < FILE_HEADER || memcmp(input->data, signature, sizeof signature) != 0) {
        fail(file, "not a sequential JBIG2 file with a page count");
    }
    kind_t kind = KIND_OTHER;
    size_t pos = FILE_HEADER;
    *width = *height = 0;
    while (kind == KIND_OTHER || *width == 0) {
        if (input->size - pos < 11) fail(file, "no page or no region of a known coding");
        const unsigned char *header = input->data + pos;
        int type = header[4] & 0x3F, references = header[5] >> 5;
        if (big_endian(header) > 256 || header[4] & 0x40 || references > 4) fail(file, "a segment header is not supported");
        size_t start = 7 + (size_t)references;
        if (input->size - pos < start + 4) fail(file, "a segment header is cut short");
        size_t length = big_endian(header + start);
        pos += start + 4;
        if (length > input->size - pos) fail(file, "a segment is cut short");
        const unsigned char *data = input->data + pos;
        if (type == SEGMENT_PAGE && length >= 8) {
            *width = (int)big_endian(data);
            *height = (int)big_endian(data + 4);
        } else if ((type & ~1) == SEGMENT_TEXT) {
            kind = KIND_SYMBOL;
        } else if ((type & ~1) == SEGMENT_GENERIC && length > REGION_HEADER) {
            kind = data[REGION_HEADER] & 1 ? KIND_MMR : KIND_GENERIC;
        }
        pos += length;
    }
    return kind;
}

/* A one-page PDF whose image is the file without its file header. */
static void wrap(input_t *input, const buffer_t *file) {
    size_t body = file->size - FILE_HEADER;
    size_t capacity = body + 2048;
    unsigned char *out = allocate(input->file, capacity);
    size_t offsets[6];
    char content[64];
    int content_size = snprintf(content, sizeof content, "%d 0 0 %d 0 0 cm /I Do", input->width, input->height);
    size_t size = (size_t)snprintf((char *)out, capacity, "%%PDF-1.7\n");
#define ADD(...) size += (size_t)snprintf((char *)out + size, capacity - size, __VA_ARGS__)
    offsets[1] = size;
    ADD("1 0 obj\n<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
    offsets[2] = size;
    ADD("2 0 obj\n<</Type/Pages/Kids[3 0 R]/Count 1>>\nendobj\n");
    offsets[3] = size;
    ADD("3 0 obj\n<</Type/Page/Parent 2 0 R/MediaBox[0 0 %d %d]/Contents 4 0 R/Resources<</XObject<</I 5 0 R>>>>>>\nendobj\n",
        input->width, input->height);
    offsets[4] = size;
    ADD("4 0 obj\n<</Length %d>>stream\n%s\nendstream\nendobj\n", content_size, content);
    offsets[5] = size;
    ADD("5 0 obj\n<</Type/XObject/Subtype/Image/Width %d/Height %d/ColorSpace/DeviceGray/BitsPerComponent 1"
        "/Filter/JBIG2Decode/Length %zu>>stream\n", input->width, input->height, body);
    memcpy(out + size, file->data + FILE_HEADER, body);
    size += body;
    ADD("\nendstream\nendobj\n");
    size_t table = size;
    ADD("xref\n0 6\n0000000000 65535 f \n");
    for (int i = 1; i < 6; i++) ADD("%010zu 00000 n \n", offsets[i]);
    ADD("trailer<</Size 6/Root 1 0 R>>\nstartxref\n%zu\n%%%%EOF\n", table);
#undef ADD
    input->pdf.data = out;
    input->pdf.size = size;
}

/* Opens the PDF and decodes its image to 8-bit gray, as a viewer does for a page it has not seen. */
static void decode(input_t *input) {
    if (input->bitmap != NULL) FPDFBitmap_Destroy(input->bitmap);
    document_t document = FPDF_LoadMemDocument(input->pdf.data, (int)input->pdf.size, NULL);
    page_t page = document == NULL ? NULL : FPDF_LoadPage(document, 0);
    object_t object = page == NULL ? NULL : FPDFPage_GetObject(page, 0);
    input->bitmap = object == NULL ? NULL : FPDFImageObj_GetBitmap(object);
    if (input->bitmap == NULL) fail(input->file, "PDFium does not decode the page");
    FPDF_ClosePage(page);
    FPDF_CloseDocument(document);
}

static uint64_t fnv_mix(uint64_t hash, const unsigned char *bytes, size_t count) {
    for (size_t i = 0; i < count; i++) hash = (hash ^ bytes[i]) * UINT64_C(0x100000001b3);
    return hash;
}

/* The same FNV-1a 64 as the managed Checksum: width and height as 4-byte big-endian, then the rows as RGBA 8-bit. */
static uint64_t checksum_add(uint64_t hash, const input_t *input) {
    int width = FPDFBitmap_GetWidth(input->bitmap), height = FPDFBitmap_GetHeight(input->bitmap);
    if (FPDFBitmap_GetFormat(input->bitmap) != BITMAP_GRAY || width != input->width || height != input->height) {
        fail(input->file, "PDFium gave another format or size");
    }
    unsigned char size[8];
    for (int i = 0; i < 4; i++) {
        size[i] = (unsigned char)((uint32_t)width >> (24 - 8 * i));
        size[4 + i] = (unsigned char)((uint32_t)height >> (24 - 8 * i));
    }
    hash = fnv_mix(hash, size, sizeof size);
    const unsigned char *samples = FPDFBitmap_GetBuffer(input->bitmap);
    int stride = FPDFBitmap_GetStride(input->bitmap);
    for (int y = 0; y < height; y++) {
        for (int x = 0; x < width; x++) {
            unsigned char gray = samples[(size_t)y * (size_t)stride + (size_t)x];
            unsigned char pixel[4] = {gray, gray, gray, 255};
            hash = fnv_mix(hash, pixel, sizeof pixel);
        }
    }
    return hash;
}

static double now_ms(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (double)t.tv_sec * 1000.0 + (double)t.tv_nsec / 1e6;
}

static long parse_count(const char *name, const char *value) {
    char *end = NULL;
    errno = 0;
    long number = strtol(value, &end, 10);
    if (errno != 0 || end == value || *end != '\0') {
        char reason[MESSAGE_SIZE];
        snprintf(reason, sizeof reason, "%s takes an integer, not %s", name, value);
        usage(reason);
    }
    return number;
}

int main(int argc, char **argv) {
    if (argc < 2) usage("no operation");
    const char *operation = argv[1];
    kind_t kind = KIND_OTHER;
    for (int k = 0; k < 3; k++) {
        if (strncmp(operation, "decode.", 7) == 0 && strcmp(operation + 7, kinds[k]) == 0) kind = (kind_t)k;
    }
    if (kind == KIND_OTHER) usage("unknown operation");

    long warmup = -1, passes = -1;
    const char *options = NULL;
    int index = 2;
    while (index < argc && strncmp(argv[index], "--", 2) == 0) {
        const char *name = argv[index];
        if (index + 1 >= argc) usage("an option is missing its value");
        const char *value = argv[index + 1];
        if (strcmp(name, "--warmup") == 0 && warmup == -1) {
            warmup = parse_count(name, value);
            if (warmup < 0) usage("--warmup must be at least 0");
        } else if (strcmp(name, "--passes") == 0 && passes == -1) {
            passes = parse_count(name, value);
            if (passes < 1) usage("--passes must be at least 1");
            if ((unsigned long)passes > SIZE_MAX / sizeof(double)) usage("--passes is too large to hold its times");
        } else if (strcmp(name, "--options") == 0 && options == NULL) {
            options = value;
        } else {
            char reason[MESSAGE_SIZE];
            snprintf(reason, sizeof reason, "unknown or repeated option %s", name);
            usage(reason);
        }
        index += 2;
    }
    if (warmup < 0 || passes < 1 || options == NULL) usage("--warmup, --passes and --options are required");
    if (strcmp(options, "{}") != 0) usage("this row takes no options");
    int listed = argc - index;
    if (listed == 0) usage("no input files");

    /* The row's own files, in the order given. */
    input_t *inputs = allocate("inputs", sizeof(input_t) * (size_t)listed);
    int count = 0;
    for (int i = 0; i < listed; i++) {
        buffer_t file;
        input_t input = {.file = argv[index + i]};
        read_file(input.file, &file);
        if (inspect(input.file, &file, &input.width, &input.height) == kind) {
            wrap(&input, &file);
            inputs[count++] = input;
        }
        free(file.data);
    }
    if (count == 0) {
        fprintf(stderr, "pdfium_jbig2_bench: no %s input\n", kinds[kind]);
        return 1;
    }

    FPDF_InitLibrary();
    double *times = allocate("times", sizeof(double) * (size_t)passes);
    for (long pass = -warmup; pass < passes; pass++) {
        double start = now_ms();
        for (int i = 0; i < count; i++) decode(&inputs[i]);
        if (pass >= 0) times[pass] = now_ms() - start;
    }

    uint64_t hash = UINT64_C(0xcbf29ce484222325);
    for (int i = 0; i < count; i++) hash = checksum_add(hash, &inputs[i]);
    printf("{\"row\":\"pdfium.%s\",\"side\":\"native\",\"passesMs\":[", operation);
    for (long pass = 0; pass < passes; pass++) printf("%s%.17g", pass == 0 ? "" : ",", times[pass]);
    printf("],\"checksum\":\"%016llx\",\"bytesOut\":null,\"library\":\"" LIBRARY "\"}\n", (unsigned long long)hash);
    return 0;
}
