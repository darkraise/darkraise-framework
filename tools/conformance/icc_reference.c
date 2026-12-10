/* The colour reference of conformance/icc: Little CMS, built from the release archive source.json pins.
 *
 *   icc_reference describe <profile>
 *   icc_reference make <kind> <out.icc>
 *   icc_reference transform <source.icc> <target.icc> <intent 0-3> <bpc 0|1> <sourceFormat> <targetFormat>
 *                           <samples> <expected>
 *
 * Kinds: the table profiles of TableKinds, the matrix profiles of MatrixKinds, gray-v2, gray-v4, srgb, the profiles
 * as Little CMS creates them (lab2, lab4, xyz) and the same with the colour-space class (lab-v2, lab-v4, xyz-space).
 *
 * Sample and expected files are raw interleaved samples in little-endian order: 16-bit words, or 32-bit floats for a
 * format ending in f32. A float CMYK sample is 0 to 1 in the file and 0 to 100 inside Little CMS. An rgb format on an
 * XYZ profile holds X, Y and Z. A transform runs with cmsFLAGS_NOOPTIMIZE, so the answer is the linked pipeline's and
 * not a precomputed table's. */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "lcms2.h"

/* Not in the public header: the media white point as the linker reads it (D50 for a v2 display profile). */
cmsBool _cmsReadMediaWhitePoint(cmsCIEXYZ* Dest, cmsHPROFILE hProfile);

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
    const char* kind;
    double version;
    cmsProfileClassSignature deviceClass;
    cmsColorSpaceSignature space; /* RGB or CMYK */
    cmsColorSpaceSignature pcs;   /* Lab or XYZ */
    int encoding;                 /* 8: lut8Type; 16: lut16Type; 0: lutAToBType and lutBToAType */
    cmsUInt32Number deviceGrid;
    cmsUInt32Number pcsGrid;
    double shaper; /* the gamma of the curves on the device side of each table; 1 for none */
    const char* description;
} TableKind;

static const TableKind TableKinds[] = {
    {"cmyk-lut16", 2.4, cmsSigOutputClass, cmsSigCmykData, cmsSigLabData, 16, 17, 33, 1.0,
     "Darkraise conformance CMYK (lut16, analytic ink model)"},
    {"cmyk-lut8", 2.4, cmsSigOutputClass, cmsSigCmykData, cmsSigLabData, 8, 9, 17, 1.0,
     "Darkraise conformance CMYK (lut8, analytic ink model)"},
    {"cmyk-lutab", 4.4, cmsSigOutputClass, cmsSigCmykData, cmsSigLabData, 0, 9, 17, 1.4,
     "Darkraise conformance CMYK (lutAToB, analytic ink model)"},
    {"rgb-lut8", 2.4, cmsSigOutputClass, cmsSigRgbData, cmsSigLabData, 8, 17, 17, 1.5,
     "Darkraise conformance RGB (lut8, analytic model)"},
    {"rgb-lut16", 2.4, cmsSigInputClass, cmsSigRgbData, cmsSigXYZData, 16, 17, 17, 1.0,
     "Darkraise conformance RGB (lut16, XYZ, analytic model)"},
    {"rgb-lutab", 4.4, cmsSigDisplayClass, cmsSigRgbData, cmsSigLabData, 0, 17, 17, 1.2,
     "Darkraise conformance RGB (lutAToB, analytic model)"},
};

typedef struct {
    const char* kind;
    double version;
    int primaries; /* an index into Primaries */
    cmsBool d50;   /* the white point of the primaries: D50, else D65 */
    int curve;     /* 0: three tables; 1 to 5: Little CMS's parametric type */
    double parameters[7];
    const char* description;
} MatrixKind;

static const cmsCIExyYTRIPLE Primaries[] = {
    {{0.64, 0.33, 1}, {0.30, 0.60, 1}, {0.15, 0.06, 1}},             /* sRGB */
    {{0.64, 0.33, 1}, {0.21, 0.71, 1}, {0.15, 0.06, 1}},             /* Adobe RGB */
    {{0.68, 0.32, 1}, {0.265, 0.69, 1}, {0.15, 0.06, 1}},            /* P3 */
    {{0.708, 0.292, 1}, {0.170, 0.797, 1}, {0.131, 0.046, 1}},       /* Rec. 2020 */
    {{0.7347, 0.2653, 1}, {0.1596, 0.8404, 1}, {0.0366, 0.0001, 1}}, /* ProPhoto */
};

/* rgb-v4-para1 does not map zero to zero, so its black point is not black; rgb-v4-para2's offsets are filled in by
 * MakeMatrix so that it does. rgb-v2-white is an input profile whose media white point is not D50. */
static const MatrixKind MatrixKinds[] = {
    {"rgb-v2-gamma", 2.4, 1, FALSE, 1, {2.2}, "Darkraise conformance RGB (v2, gamma)"},
    {"rgb-v2-sampled", 2.4, 0, FALSE, 0, {0}, "Darkraise conformance RGB (v2, sampled curves)"},
    {"rgb-v2-white", 2.4, 0, FALSE, 1, {2.2}, "Darkraise conformance RGB (v2, input, media white)"},
    {"rgb-v4-para0", 4.4, 4, TRUE, 1, {1.8}, "Darkraise conformance RGB (v4, parametric type 0)"},
    {"rgb-v4-para1", 4.4, 0, FALSE, 2, {2.4, 1 / 1.055, 0.055 / 1.055}, "Darkraise conformance RGB (v4, parametric type 1)"},
    {"rgb-v4-para2", 4.4, 2, FALSE, 3, {2.2, 0, 0.05, 0}, "Darkraise conformance RGB (v4, parametric type 2)"},
    {"rgb-v4-para3", 4.4, 3, FALSE, 4, {2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045},
     "Darkraise conformance RGB (v4, parametric type 3)"},
    {"rgb-v4-para4", 4.4, 0, FALSE, 5, {1 / 0.45, 1 / 1.099, 0.099 / 1.099, 1 / 4.5, 0.081, 0, 0},
     "Darkraise conformance RGB (v4, parametric type 4)"},
};

typedef struct {
    InkModel model;
    const TableKind* kind;
    cmsHTRANSFORM rgbToPcs;
    cmsHTRANSFORM pcsToRgb;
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

static cmsUInt16Number ToWord(double value) { return (cmsUInt16Number)floor(Clamp01(value) * 65535.0 + 0.5); }

static int DeviceChannels(const TableKind* kind) { return kind->space == cmsSigCmykData ? 4 : 3; }

/* A table's device-side curve raises a device value to the shaper, so the table itself is sampled at the root. */
static double Unshape(const Sampling* sampling, double value) {
    return sampling->kind->shaper == 1.0 ? value : pow(value, 1.0 / sampling->kind->shaper);
}

/* The lowest value an RGB device reaches, different for each intent's table. */
static double RgbFloor(const Sampling* sampling) { return (1.0 - sampling->model.ink) * 0.2; }

/* CMYK: each ink subtracts from its complement and black scales all three. RGB: the device's range starts above
 * black. The result is an sRGB colour. */
static cmsInt32Number SampleDeviceToPcs(const cmsUInt16Number in[], cmsUInt16Number out[], void* cargo) {
    const Sampling* sampling = (const Sampling*)cargo;
    double rgb[3];
    double pcs[3];
    if (sampling->kind->space == cmsSigCmykData) {
        double black = 1.0 - sampling->model.black * Unshape(sampling, in[3] / 65535.0);
        for (int i = 0; i < 3; i++) rgb[i] = (1.0 - sampling->model.ink * Unshape(sampling, in[i] / 65535.0)) * black;
    } else {
        double lowest = RgbFloor(sampling);
        for (int i = 0; i < 3; i++) rgb[i] = lowest + (1.0 - lowest) * Unshape(sampling, in[i] / 65535.0);
    }
    cmsDoTransform(sampling->rgbToPcs, rgb, pcs, 1);
    if (sampling->kind->pcs == cmsSigXYZData) {
        cmsCIEXYZ xyz = {pcs[0], pcs[1], pcs[2]};
        cmsFloat2XYZEncoded(out, &xyz);
    } else {
        cmsCIELab lab = {pcs[0], pcs[1], pcs[2]};
        /* Only a lut16Type table holds the v2 encoding of Lab. */
        if (sampling->kind->encoding == 16) cmsFloat2LabEncodedV2(out, &lab);
        else cmsFloat2LabEncoded(out, &lab);
    }
    return 1;
}

/* The inverse; for CMYK all of the neutral part is taken by black, as far as black alone reaches. */
static cmsInt32Number SamplePcsToDevice(const cmsUInt16Number in[], cmsUInt16Number out[], void* cargo) {
    const Sampling* sampling = (const Sampling*)cargo;
    double pcs[3];
    double rgb[3];
    if (sampling->kind->pcs == cmsSigXYZData) {
        cmsCIEXYZ xyz;
        cmsXYZEncoded2Float(&xyz, in);
        pcs[0] = xyz.X, pcs[1] = xyz.Y, pcs[2] = xyz.Z;
    } else {
        cmsCIELab lab;
        if (sampling->kind->encoding == 16) cmsLabEncoded2FloatV2(&lab, in);
        else cmsLabEncoded2Float(&lab, in);
        pcs[0] = lab.L, pcs[1] = lab.a, pcs[2] = lab.b;
    }
    cmsDoTransform(sampling->pcsToRgb, pcs, rgb, 1);
    for (int i = 0; i < 3; i++) rgb[i] = Clamp01(rgb[i]);
    if (sampling->kind->space == cmsSigCmykData) {
        double lightest = rgb[0] > rgb[1] ? rgb[0] : rgb[1];
        if (rgb[2] > lightest) lightest = rgb[2];
        double reach = 1.0 - sampling->model.black;
        double factor = lightest > reach ? lightest : reach;
        for (int i = 0; i < 3; i++)
            out[i] = ToWord(Unshape(sampling, Clamp01((1.0 - rgb[i] / factor) / sampling->model.ink)));
        out[3] = ToWord(Unshape(sampling, Clamp01((1.0 - factor) / sampling->model.black)));
    } else {
        double lowest = RgbFloor(sampling);
        for (int i = 0; i < 3; i++) out[i] = ToWord(Unshape(sampling, Clamp01((rgb[i] - lowest) / (1.0 - lowest))));
    }
    return 1;
}

static cmsToneCurve* Tabulated(cmsUInt32Number entries, double gamma) {
    cmsUInt16Number* values = (cmsUInt16Number*)malloc(entries * sizeof(cmsUInt16Number));
    cmsToneCurve* curve;
    if (values == NULL) Fail("out of memory");
    for (cmsUInt32Number i = 0; i < entries; i++) values[i] = ToWord(pow(i / (entries - 1.0), gamma));
    curve = cmsBuildTabulatedToneCurve16(NULL, entries, values);
    free(values);
    return curve;
}

static void Insert(cmsPipeline* pipeline, cmsStageLoc where, cmsStage* stage) {
    if (stage == NULL || !cmsPipelineInsertStage(pipeline, where, stage)) Fail("building a table failed");
}

static void WriteTable(cmsHPROFILE profile, cmsTagSignature tag, cmsBool toPcs, Sampling* sampling) {
    const TableKind* kind = sampling->kind;
    cmsUInt32Number device = (cmsUInt32Number)DeviceChannels(kind);
    cmsUInt32Number inputs = toPcs ? device : 3;
    cmsUInt32Number outputs = toPcs ? 3 : device;
    cmsPipeline* pipeline = cmsPipelineAlloc(NULL, inputs, outputs);
    cmsStage* table = cmsStageAllocCLut16bit(NULL, toPcs ? kind->deviceGrid : kind->pcsGrid, inputs, outputs, NULL);
    if (pipeline == NULL || table == NULL) Fail("out of memory");
    if (!cmsStageSampleCLut16bit(table, toPcs ? SampleDeviceToPcs : SamplePcsToDevice, sampling, 0))
        Fail("sampling a table failed");
    Insert(pipeline, cmsAT_BEGIN, table);
    /* lutAToBType and lutBToAType hold a curve set on each side of the grid, and Little CMS writes a lut8Type tag
     * without its tables unless the pipeline has both. */
    if (kind->shaper != 1.0 || kind->encoding != 16) {
        cmsToneCurve* shape = NULL;
        cmsToneCurve* curves[4];
        /* lut8Type holds each curve as 256 entries. */
        if (kind->shaper != 1.0) shape = kind->encoding == 8 ? Tabulated(256, kind->shaper) : cmsBuildGamma(NULL, kind->shaper);
        for (int i = 0; i < 4; i++) curves[i] = shape;
        Insert(pipeline, toPcs ? cmsAT_BEGIN : cmsAT_END, cmsStageAllocToneCurves(NULL, device, shape == NULL ? NULL : curves));
        if (kind->encoding != 16) Insert(pipeline, toPcs ? cmsAT_END : cmsAT_BEGIN, cmsStageAllocToneCurves(NULL, 3, NULL));
        if (shape != NULL) cmsFreeToneCurve(shape);
    }
    if (kind->encoding == 8) cmsPipelineSetSaveAs8bitsFlag(pipeline, TRUE);
    if (!cmsWriteTag(profile, tag, pipeline)) Fail("writing a table failed");
    cmsPipelineFree(pipeline);
}

static void WriteText(cmsHPROFILE profile, cmsTagSignature tag, const char* text) {
    cmsMLU* mlu = cmsMLUalloc(NULL, 1);
    if (mlu == NULL || !cmsMLUsetASCII(mlu, "en", "US", text) || !cmsWriteTag(profile, tag, mlu))
        Fail("writing a text tag failed");
    cmsMLUfree(mlu);
}

static cmsHPROFILE MakeTable(const TableKind* kind) {
    static const cmsTagSignature deviceToPcs[3] = {cmsSigAToB0Tag, cmsSigAToB1Tag, cmsSigAToB2Tag};
    static const cmsTagSignature pcsToDevice[3] = {cmsSigBToA0Tag, cmsSigBToA1Tag, cmsSigBToA2Tag};
    cmsBool xyz = kind->pcs == cmsSigXYZData;
    cmsHPROFILE srgb = cmsCreate_sRGBProfile();
    cmsHPROFILE pcs = xyz ? cmsCreateXYZProfile() : cmsCreateLab4Profile(NULL);
    cmsUInt32Number pcsFormat = xyz ? TYPE_XYZ_DBL : TYPE_Lab_DBL;
    cmsHPROFILE profile = cmsCreateProfilePlaceholder(NULL);
    cmsUInt32Number flags = cmsFLAGS_NOOPTIMIZE | cmsFLAGS_NOCACHE;
    Sampling sampling;
    cmsCIELab paperLab = {95.0, 0.5, -2.0};
    cmsCIEXYZ paper;

    if (srgb == NULL || pcs == NULL || profile == NULL) Fail("creating a profile failed");
    sampling.kind = kind;
    sampling.rgbToPcs = cmsCreateTransform(srgb, TYPE_RGB_DBL, pcs, pcsFormat, INTENT_RELATIVE_COLORIMETRIC, flags);
    sampling.pcsToRgb = cmsCreateTransform(pcs, pcsFormat, srgb, TYPE_RGB_DBL, INTENT_RELATIVE_COLORIMETRIC, flags);
    if (sampling.rgbToPcs == NULL || sampling.pcsToRgb == NULL) Fail("creating the model's transforms failed");

    cmsSetProfileVersion(profile, kind->version);
    cmsSetDeviceClass(profile, kind->deviceClass);
    cmsSetColorSpace(profile, kind->space);
    cmsSetPCS(profile, kind->pcs);
    cmsSetHeaderRenderingIntent(profile, INTENT_PERCEPTUAL);
    WriteText(profile, cmsSigProfileDescriptionTag, kind->description);
    WriteText(profile, cmsSigCopyrightTag, "No copyright, use freely");
    if (kind->space == cmsSigCmykData) cmsLab2XYZ(NULL, &paper, &paperLab);
    else paper = *cmsD50_XYZ();
    if (!cmsWriteTag(profile, cmsSigMediaWhitePointTag, &paper)) Fail("writing the white point failed");
    for (int i = 0; i < 3; i++) {
        sampling.model = Models[i];
        WriteTable(profile, deviceToPcs[i], TRUE, &sampling);
        WriteTable(profile, pcsToDevice[i], FALSE, &sampling);
    }

    cmsDeleteTransform(sampling.rgbToPcs);
    cmsDeleteTransform(sampling.pcsToRgb);
    cmsCloseProfile(srgb);
    cmsCloseProfile(pcs);
    return profile;
}

static void Label(cmsHPROFILE profile, double version, const char* description) {
    cmsSetProfileVersion(profile, version);
    WriteText(profile, cmsSigProfileDescriptionTag, description);
    WriteText(profile, cmsSigCopyrightTag, "No copyright, use freely");
}

static cmsHPROFILE MakeMatrix(const MatrixKind* kind) {
    static const cmsCIExyY d65 = {0.3127, 0.3290, 1.0};
    cmsCIExyYTRIPLE primaries = Primaries[kind->primaries];
    cmsToneCurve* curves[3];
    cmsHPROFILE profile;
    if (kind->curve == 0) {
        curves[0] = Tabulated(1024, 2.0);
        curves[1] = Tabulated(256, 2.4);
        curves[2] = Tabulated(4096, 1.8);
    } else {
        double parameters[7];
        memcpy(parameters, kind->parameters, sizeof parameters);
        if (kind->curve == 3) {
            /* (aX + b)^g + c is 0 at 0 and 1 at 1. */
            parameters[3] = -pow(parameters[2], parameters[0]);
            parameters[1] = pow(1.0 - parameters[3], 1.0 / parameters[0]) - parameters[2];
        }
        curves[0] = curves[1] = curves[2] = cmsBuildParametricToneCurve(NULL, kind->curve, parameters);
    }
    if (curves[0] == NULL || curves[1] == NULL || curves[2] == NULL) Fail("building a curve failed");
    profile = cmsCreateRGBProfile(kind->d50 ? cmsD50_xyY() : &d65, &primaries, curves);
    if (profile == NULL) Fail("creating the profile failed");
    Label(profile, kind->version, kind->description);
    if (strcmp(kind->kind, "rgb-v2-white") == 0) {
        cmsCIEXYZ white = {0.91, 0.96, 0.78};
        cmsSetDeviceClass(profile, cmsSigInputClass);
        if (!cmsWriteTag(profile, cmsSigMediaWhitePointTag, &white)) Fail("writing the white point failed");
    }
    cmsFreeToneCurve(curves[0]);
    if (kind->curve == 0) {
        cmsFreeToneCurve(curves[1]);
        cmsFreeToneCurve(curves[2]);
    }
    return profile;
}

static cmsHPROFILE MakeGray(cmsBool v4) {
    double srgb[5] = {2.4, 1 / 1.055, 0.055 / 1.055, 1 / 12.92, 0.04045};
    cmsToneCurve* curve = v4 ? cmsBuildParametricToneCurve(NULL, 4, srgb) : cmsBuildGamma(NULL, 2.2);
    cmsHPROFILE profile = curve == NULL ? NULL : cmsCreateGrayProfile(cmsD50_xyY(), curve);
    if (profile == NULL) Fail("creating the profile failed");
    Label(profile, v4 ? 4.4 : 2.4, v4 ? "Darkraise conformance gray (v4, sRGB curve)" : "Darkraise conformance gray (v2, gamma)");
    cmsFreeToneCurve(curve);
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

static cmsHPROFILE AsColorSpace(cmsHPROFILE profile) {
    if (profile != NULL) cmsSetDeviceClass(profile, cmsSigColorSpaceClass);
    return profile;
}

static int Make(const char* kind, const char* path) {
    cmsHPROFILE profile = NULL;
    cmsBool known = TRUE;
    for (size_t i = 0; i < sizeof TableKinds / sizeof TableKinds[0]; i++)
        if (strcmp(kind, TableKinds[i].kind) == 0) profile = MakeTable(&TableKinds[i]);
    for (size_t i = 0; i < sizeof MatrixKinds / sizeof MatrixKinds[0]; i++)
        if (strcmp(kind, MatrixKinds[i].kind) == 0) profile = MakeMatrix(&MatrixKinds[i]);
    if (profile != NULL) known = TRUE;
    else if (strcmp(kind, "srgb") == 0) profile = cmsCreate_sRGBProfile();
    else if (strcmp(kind, "gray-v2") == 0) profile = MakeGray(FALSE);
    else if (strcmp(kind, "gray-v4") == 0) profile = MakeGray(TRUE);
    else if (strcmp(kind, "lab2") == 0) profile = cmsCreateLab2Profile(NULL);
    else if (strcmp(kind, "lab4") == 0) profile = cmsCreateLab4Profile(NULL);
    else if (strcmp(kind, "xyz") == 0) profile = cmsCreateXYZProfile();
    else if (strcmp(kind, "lab-v2") == 0) profile = AsColorSpace(cmsCreateLab2Profile(NULL));
    else if (strcmp(kind, "lab-v4") == 0) profile = AsColorSpace(cmsCreateLab4Profile(NULL));
    else if (strcmp(kind, "xyz-space") == 0) profile = AsColorSpace(cmsCreateXYZProfile());
    else known = FALSE;
    if (!known) {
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
    cmsCIEXYZ white = {0, 0, 0};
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
    for (cmsUInt32Number intent = 0; intent < 4; intent++) {
        cmsCIEXYZ black = {0, 0, 0};
        cmsDetectDestinationBlackPoint(&black, profile, intent, 0);
        printf("destinationBlackPoint.%u=%.6f %.6f %.6f\n", (unsigned)intent, Tidy(black.X), Tidy(black.Y),
               Tidy(black.Z));
    }
    _cmsReadMediaWhitePoint(&white, profile);
    printf("whitePoint=%.6f %.6f %.6f\n", white.X, white.Y, white.Z);
    printf("matrixShaper=%d\n", cmsIsMatrixShaper(profile) ? 1 : 0);
    cmsCloseProfile(profile);
    return 0;
}

static cmsUInt32Number FormatOf(const char* token, cmsHPROFILE profile) {
    static const struct {
        const char* token;
        cmsUInt32Number format;
        cmsUInt32Number xyz;
    } formats[] = {
        {"gray16", TYPE_GRAY_16, 0}, {"grayf32", TYPE_GRAY_FLT, 0}, {"rgb16", TYPE_RGB_16, TYPE_XYZ_16},
        {"rgbf32", TYPE_RGB_FLT, TYPE_XYZ_FLT}, {"cmyk16", TYPE_CMYK_16, 0}, {"cmykf32", TYPE_CMYK_FLT, 0},
        {"lab16", TYPE_Lab_16, 0}, {"labf32", TYPE_Lab_FLT, 0},
    };
    cmsBool xyz = cmsGetColorSpace(profile) == cmsSigXYZData;
    for (size_t i = 0; i < sizeof formats / sizeof formats[0]; i++)
        if (strcmp(token, formats[i].token) == 0) return xyz && formats[i].xyz != 0 ? formats[i].xyz : formats[i].format;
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

/* Little CMS takes a float ink as a percentage; the files hold 0 to 1. */
static void ScaleInk(cmsUInt32Number format, unsigned char* samples, size_t count, float factor) {
    float* values = (float*)samples;
    if (format != TYPE_CMYK_FLT) return;
    for (size_t i = 0; i < count * 4; i++) values[i] *= factor;
}

static int Transform(char** argv) {
    cmsHPROFILE source = cmsOpenProfileFromFile(argv[0], "r");
    cmsHPROFILE target = cmsOpenProfileFromFile(argv[1], "r");
    cmsUInt32Number intent = (cmsUInt32Number)strtoul(argv[2], NULL, 10);
    cmsUInt32Number flags = cmsFLAGS_NOOPTIMIZE | (strcmp(argv[3], "1") == 0 ? cmsFLAGS_BLACKPOINTCOMPENSATION : 0);
    cmsUInt32Number sourceFormat;
    cmsUInt32Number targetFormat;
    size_t sourcePixel;
    size_t targetPixel;
    size_t length;
    size_t count;
    unsigned char* samples;
    unsigned char* expected;
    cmsHTRANSFORM transform;
    FILE* file;

    if (source == NULL || target == NULL) Fail("a profile cannot be opened");
    if (intent > 3 || (strcmp(argv[3], "0") != 0 && strcmp(argv[3], "1") != 0))
        Fail("the intent is 0-3 and bpc 0 or 1");
    sourceFormat = FormatOf(argv[4], source);
    targetFormat = FormatOf(argv[5], target);
    sourcePixel = T_CHANNELS(sourceFormat) * T_BYTES(sourceFormat);
    targetPixel = T_CHANNELS(targetFormat) * T_BYTES(targetFormat);
    samples = ReadAll(argv[6], &length);
    if (length == 0 || length % sourcePixel != 0) Fail("the sample file does not hold whole pixels");
    count = length / sourcePixel;
    transform = cmsCreateTransform(source, sourceFormat, target, targetFormat, intent, flags);
    if (transform == NULL) Fail("the transform cannot be created");
    expected = (unsigned char*)malloc(count * targetPixel);
    if (expected == NULL) Fail("out of memory");
    ScaleInk(sourceFormat, samples, count, 100.0f);
    cmsDoTransform(transform, samples, expected, (cmsUInt32Number)count);
    ScaleInk(targetFormat, expected, count, 0.01f);
    file = fopen(argv[7], "wb");
    if (file == NULL || fwrite(expected, targetPixel, count, file) != count || fclose(file) != 0)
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
            "       icc_reference make <kind> <out.icc>\n"
            "       icc_reference transform <source.icc> <target.icc> <intent 0-3> <bpc 0|1> <sourceFormat> "
            "<targetFormat> <samples> <expected>\n");
    return 2;
}
