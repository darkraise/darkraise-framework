/* The colour reference of conformance/icc: Little CMS, built from the release archive source.json pins.
 *
 *   icc_reference describe <profile>
 *   icc_reference make <cmyk-lut16|srgb|lab2|lab4|xyz> <out.icc>
 *   icc_reference transform <source.icc> <target.icc> <intent 0-3> <bpc 0|1> <sourceFormat> <targetFormat>
 *                           <samples> <expected>
 *
 * Sample and expected files are raw interleaved samples in little-endian order. A transform runs with
 * cmsFLAGS_NOOPTIMIZE, so the answer is the linked pipeline's and not a precomputed table's. */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "lcms2.h"

/* A profile's creation date is the time it was made and its platform depends on the host; both are fixed here so
 * that a generated profile has the same bytes everywhere. */
static const unsigned char FixedDate[12] = {0x07, 0xEA, 0, 12, 0, 8, 0, 0, 0, 0, 0, 0};

typedef struct {
    double ink;
    double black;
} InkModel;

/* One model per table pair, so that the three intents of the profile give three different answers. */
static const InkModel Models[3] = {{0.85, 0.70}, {0.80, 0.60}, {0.90, 0.65}};

typedef struct {
    InkModel model;
    cmsHTRANSFORM rgbToLab;
    cmsHTRANSFORM labToRgb;
} Sampling;

static void Fail(const char* message) {
    fprintf(stderr, "icc_reference: %s\n", message);
    exit(1);
}

static void LogError(cmsContext context, cmsUInt32Number code, const char* text) {
    (void)context;
    fprintf(stderr, "icc_reference: lcms2 error %u: %s\n", (unsigned)code, text);
}

static double Clamp01(double value) { return value < 0 ? 0 : value > 1 ? 1 : value; }

/* Each ink subtracts from its complement and black scales all three; the result is an sRGB colour. */
static cmsInt32Number SampleDeviceToLab(const cmsUInt16Number in[], cmsUInt16Number out[], void* cargo) {
    const Sampling* sampling = (const Sampling*)cargo;
    double black = 1.0 - sampling->model.black * (in[3] / 65535.0);
    double rgb[3];
    cmsCIELab lab;
    for (int i = 0; i < 3; i++) rgb[i] = (1.0 - sampling->model.ink * (in[i] / 65535.0)) * black;
    cmsDoTransform(sampling->rgbToLab, rgb, &lab, 1);
    cmsFloat2LabEncodedV2(out, &lab);
    return 1;
}

/* The inverse with all of the neutral part taken by black, as far as black alone reaches. */
static cmsInt32Number SampleLabToDevice(const cmsUInt16Number in[], cmsUInt16Number out[], void* cargo) {
    const Sampling* sampling = (const Sampling*)cargo;
    cmsCIELab lab;
    double rgb[3];
    cmsLabEncoded2FloatV2(&lab, in);
    cmsDoTransform(sampling->labToRgb, &lab, rgb, 1);
    for (int i = 0; i < 3; i++) rgb[i] = Clamp01(rgb[i]);
    double lightest = rgb[0] > rgb[1] ? rgb[0] : rgb[1];
    if (rgb[2] > lightest) lightest = rgb[2];
    double reach = 1.0 - sampling->model.black;
    double factor = lightest > reach ? lightest : reach;
    for (int i = 0; i < 3; i++)
        out[i] = (cmsUInt16Number)floor(Clamp01((1.0 - rgb[i] / factor) / sampling->model.ink) * 65535.0 + 0.5);
    out[3] = (cmsUInt16Number)floor(Clamp01((1.0 - factor) / sampling->model.black) * 65535.0 + 0.5);
    return 1;
}

static void WriteTable(cmsHPROFILE profile, cmsTagSignature tag, cmsUInt32Number grid, cmsUInt32Number inputs,
                       cmsUInt32Number outputs, cmsSAMPLER16 sampler, Sampling* sampling) {
    cmsPipeline* pipeline = cmsPipelineAlloc(NULL, inputs, outputs);
    cmsStage* table = cmsStageAllocCLut16bit(NULL, grid, inputs, outputs, NULL);
    if (pipeline == NULL || table == NULL) Fail("out of memory");
    if (!cmsStageSampleCLut16bit(table, sampler, sampling, 0)) Fail("sampling a table failed");
    if (!cmsPipelineInsertStage(pipeline, cmsAT_BEGIN, table)) Fail("building a table failed");
    if (!cmsWriteTag(profile, tag, pipeline)) Fail("writing a table failed");
    cmsPipelineFree(pipeline);
}

static void WriteText(cmsHPROFILE profile, cmsTagSignature tag, const char* text) {
    cmsMLU* mlu = cmsMLUalloc(NULL, 1);
    if (mlu == NULL || !cmsMLUsetASCII(mlu, "en", "US", text) || !cmsWriteTag(profile, tag, mlu))
        Fail("writing a text tag failed");
    cmsMLUfree(mlu);
}

static cmsHPROFILE MakeCmykLut16(void) {
    static const cmsTagSignature deviceToLab[3] = {cmsSigAToB0Tag, cmsSigAToB1Tag, cmsSigAToB2Tag};
    static const cmsTagSignature labToDevice[3] = {cmsSigBToA0Tag, cmsSigBToA1Tag, cmsSigBToA2Tag};
    cmsHPROFILE srgb = cmsCreate_sRGBProfile();
    cmsHPROFILE lab = cmsCreateLab4Profile(NULL);
    cmsHPROFILE profile = cmsCreateProfilePlaceholder(NULL);
    cmsUInt32Number flags = cmsFLAGS_NOOPTIMIZE | cmsFLAGS_NOCACHE;
    Sampling sampling;
    cmsCIELab paperLab = {95.0, 0.5, -2.0};
    cmsCIEXYZ paper;

    if (srgb == NULL || lab == NULL || profile == NULL) Fail("creating a profile failed");
    sampling.rgbToLab = cmsCreateTransform(srgb, TYPE_RGB_DBL, lab, TYPE_Lab_DBL, INTENT_RELATIVE_COLORIMETRIC, flags);
    sampling.labToRgb = cmsCreateTransform(lab, TYPE_Lab_DBL, srgb, TYPE_RGB_DBL, INTENT_RELATIVE_COLORIMETRIC, flags);
    if (sampling.rgbToLab == NULL || sampling.labToRgb == NULL) Fail("creating the model's transforms failed");

    cmsSetProfileVersion(profile, 2.4);
    cmsSetDeviceClass(profile, cmsSigOutputClass);
    cmsSetColorSpace(profile, cmsSigCmykData);
    cmsSetPCS(profile, cmsSigLabData);
    cmsSetHeaderRenderingIntent(profile, INTENT_PERCEPTUAL);
    WriteText(profile, cmsSigProfileDescriptionTag, "Darkraise conformance CMYK (lut16, analytic ink model)");
    WriteText(profile, cmsSigCopyrightTag, "No copyright, use freely");
    cmsLab2XYZ(NULL, &paper, &paperLab);
    if (!cmsWriteTag(profile, cmsSigMediaWhitePointTag, &paper)) Fail("writing the white point failed");
    for (int i = 0; i < 3; i++) {
        sampling.model = Models[i];
        WriteTable(profile, deviceToLab[i], 17, 4, 3, SampleDeviceToLab, &sampling);
        WriteTable(profile, labToDevice[i], 33, 3, 4, SampleLabToDevice, &sampling);
    }

    cmsDeleteTransform(sampling.rgbToLab);
    cmsDeleteTransform(sampling.labToRgb);
    cmsCloseProfile(srgb);
    cmsCloseProfile(lab);
    return profile;
}

static void SaveProfile(cmsHPROFILE profile, const char* path) {
    cmsUInt32Number size = 0;
    unsigned char* bytes;
    FILE* file;
    if (!cmsSaveProfileToMem(profile, NULL, &size) || size < 128) Fail("sizing the profile failed");
    bytes = (unsigned char*)malloc(size);
    if (bytes == NULL || !cmsSaveProfileToMem(profile, bytes, &size)) Fail("serialising the profile failed");
    memcpy(bytes + 24, FixedDate, sizeof FixedDate);
    memset(bytes + 40, 0, 4);
    file = fopen(path, "wb");
    if (file == NULL || fwrite(bytes, 1, size, file) != size || fclose(file) != 0) Fail("writing the profile failed");
    free(bytes);
}

static int Make(const char* kind, const char* path) {
    cmsHPROFILE profile;
    if (strcmp(kind, "cmyk-lut16") == 0) profile = MakeCmykLut16();
    else if (strcmp(kind, "srgb") == 0) profile = cmsCreate_sRGBProfile();
    else if (strcmp(kind, "lab2") == 0) profile = cmsCreateLab2Profile(NULL);
    else if (strcmp(kind, "lab4") == 0) profile = cmsCreateLab4Profile(NULL);
    else if (strcmp(kind, "xyz") == 0) profile = cmsCreateXYZProfile();
    else {
        fprintf(stderr, "icc_reference: unknown profile kind %s\n", kind);
        return 2;
    }
    if (profile == NULL) Fail("creating the profile failed");
    SaveProfile(profile, path);
    cmsCloseProfile(profile);
    return 0;
}

static void PrintSignature(const char* key, cmsUInt32Number signature) {
    printf("%s=%c%c%c%c\n", key, (int)(signature >> 24 & 0xFF), (int)(signature >> 16 & 0xFF),
           (int)(signature >> 8 & 0xFF), (int)(signature & 0xFF));
}

/* A value that prints as zero is printed without a sign. */
static double Tidy(double value) { return fabs(value) < 5e-7 ? 0.0 : value; }

static int Describe(const char* path) {
    cmsHPROFILE profile = cmsOpenProfileFromFile(path, "r");
    if (profile == NULL) Fail("the profile cannot be opened");
    printf("version=%.2f\n", cmsGetProfileVersion(profile));
    PrintSignature("class", cmsGetDeviceClass(profile));
    PrintSignature("colorSpace", cmsGetColorSpace(profile));
    PrintSignature("pcs", cmsGetPCS(profile));
    printf("renderingIntent=%u\n", (unsigned)cmsGetHeaderRenderingIntent(profile));
    for (cmsUInt32Number intent = 0; intent < 4; intent++) {
        cmsCIEXYZ black = {0, 0, 0};
        cmsBool found = cmsDetectBlackPoint(&black, profile, intent, 0);
        printf("blackPoint.%u=%.6f %.6f %.6f\n", (unsigned)intent, Tidy(black.X), Tidy(black.Y), Tidy(black.Z));
        printf("blackPointDetected.%u=%d\n", (unsigned)intent, found ? 1 : 0);
    }
    cmsCloseProfile(profile);
    return 0;
}

static cmsUInt32Number FormatOf(const char* token) {
    static const struct {
        const char* token;
        cmsUInt32Number format;
    } formats[] = {
        {"gray8", TYPE_GRAY_8}, {"gray16", TYPE_GRAY_16}, {"rgb8", TYPE_RGB_8},   {"rgb16", TYPE_RGB_16},
        {"cmyk8", TYPE_CMYK_8}, {"cmyk16", TYPE_CMYK_16}, {"lab16", TYPE_Lab_16},
    };
    for (size_t i = 0; i < sizeof formats / sizeof formats[0]; i++)
        if (strcmp(token, formats[i].token) == 0) return formats[i].format;
    fprintf(stderr, "icc_reference: unknown format %s\n", token);
    exit(2);
}

static unsigned char* ReadAll(const char* path, size_t* length) {
    FILE* file = fopen(path, "rb");
    unsigned char* bytes;
    long size;
    if (file == NULL || fseek(file, 0, SEEK_END) != 0 || (size = ftell(file)) < 0 || fseek(file, 0, SEEK_SET) != 0)
        Fail("the sample file cannot be read");
    bytes = (unsigned char*)malloc(size > 0 ? (size_t)size : 1);
    if (bytes == NULL || fread(bytes, 1, (size_t)size, file) != (size_t)size) Fail("the sample file cannot be read");
    fclose(file);
    *length = (size_t)size;
    return bytes;
}

static int Transform(char** argv) {
    cmsHPROFILE source = cmsOpenProfileFromFile(argv[0], "r");
    cmsHPROFILE target = cmsOpenProfileFromFile(argv[1], "r");
    cmsUInt32Number intent = (cmsUInt32Number)strtoul(argv[2], NULL, 10);
    cmsUInt32Number flags = cmsFLAGS_NOOPTIMIZE | (strcmp(argv[3], "1") == 0 ? cmsFLAGS_BLACKPOINTCOMPENSATION : 0);
    cmsUInt32Number sourceFormat = FormatOf(argv[4]);
    cmsUInt32Number targetFormat = FormatOf(argv[5]);
    size_t sourcePixel = T_CHANNELS(sourceFormat) * T_BYTES(sourceFormat);
    size_t targetPixel = T_CHANNELS(targetFormat) * T_BYTES(targetFormat);
    size_t length;
    unsigned char* samples;
    unsigned char* expected;
    cmsHTRANSFORM transform;
    FILE* file;

    if (source == NULL || target == NULL) Fail("a profile cannot be opened");
    if (intent > 3 || (strcmp(argv[3], "0") != 0 && strcmp(argv[3], "1") != 0))
        Fail("the intent is 0-3 and bpc 0 or 1");
    samples = ReadAll(argv[6], &length);
    if (length == 0 || length % sourcePixel != 0) Fail("the sample file does not hold whole pixels");
    transform = cmsCreateTransform(source, sourceFormat, target, targetFormat, intent, flags);
    if (transform == NULL) Fail("the transform cannot be created");
    expected = (unsigned char*)malloc(length / sourcePixel * targetPixel);
    if (expected == NULL) Fail("out of memory");
    cmsDoTransform(transform, samples, expected, (cmsUInt32Number)(length / sourcePixel));
    file = fopen(argv[7], "wb");
    if (file == NULL || fwrite(expected, targetPixel, length / sourcePixel, file) != length / sourcePixel ||
        fclose(file) != 0)
        Fail("the expected file cannot be written");

    free(samples);
    free(expected);
    cmsDeleteTransform(transform);
    cmsCloseProfile(source);
    cmsCloseProfile(target);
    return 0;
}

int main(int argc, char** argv) {
    cmsSetLogErrorHandler(LogError);
    if (argc == 3 && strcmp(argv[1], "describe") == 0) return Describe(argv[2]);
    if (argc == 4 && strcmp(argv[1], "make") == 0) return Make(argv[2], argv[3]);
    if (argc == 10 && strcmp(argv[1], "transform") == 0) return Transform(argv + 2);
    fprintf(stderr,
            "usage: icc_reference describe <profile>\n"
            "       icc_reference make <cmyk-lut16|srgb|lab2|lab4|xyz> <out.icc>\n"
            "       icc_reference transform <source.icc> <target.icc> <intent 0-3> <bpc 0|1> <sourceFormat> "
            "<targetFormat> <samples> <expected>\n");
    return 2;
}
