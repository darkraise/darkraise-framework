using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Imaging.Interop;

// Minimal source-generated DirectWrite surface (NFR-12: NativeAOT, zero runtime codegen). Every interface
// inherits IUnknown (QueryInterface/AddRef/Release occupy vtable slots 0-2, supplied by the generator);
// the members below are declared in EXACT dwrite.h vtable order starting at slot 3, including methods the
// font catalog never calls, because a skipped slot would corrupt the offset of every method after it.
// Methods that return HRESULT and those that return a value by-copy (UINT32/enum) are both [PreserveSig]
// so the caller checks each HRESULT explicitly and no by-copy return is mistaken for an error code.
internal static partial class DWrite
{
    internal enum FactoryType
    {
        Shared = 0,
        Isolated = 1,
    }

    // DWRITE_FONT_STRETCH_NORMAL — no stretch axis in the model yet, so every resolve queries the normal stretch.
    internal const int FontStretchNormal = 5;

    // DWRITE_TEXT_ALIGNMENT — LEADING/TRAILING/CENTER/JUSTIFIED (justify per doc 07 §Layout build).
    internal const int TextAlignLeading = 0;
    internal const int TextAlignTrailing = 1;
    internal const int TextAlignCenter = 2;
    internal const int TextAlignJustified = 3;

    // DWRITE_WORD_WRAPPING — WRAP for paragraph text, NO_WRAP for point text (unbounded box).
    internal const int WordWrappingWrap = 0;
    internal const int WordWrappingNoWrap = 1;

    // DWRITE_LINE_SPACING_METHOD — DEFAULT lets the font choose; UNIFORM applies an explicit line height.
    internal const int LineSpacingDefault = 0;
    internal const int LineSpacingUniform = 1;

    // DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC / DWRITE_MEASURING_MODE_NATURAL (doc 07 §Glyph rasterization).
    internal const int RenderingModeNaturalSymmetric = 5;
    internal const int MeasuringModeNatural = 0;

    // DWRITE_TEXTURE_CLEARTYPE_3x1 — three subpixel coverage bytes per pixel, averaged to one scalar.
    internal const int TextureClearType3x1 = 1;

    [LibraryImport("dwrite.dll")]
    internal static partial int DWriteCreateFactory(
        FactoryType factoryType,
        in Guid iid,
        out nint factory
    );
}

// RECT (windows.h) — LONG left/top/right/bottom; glyph-run analysis reports and consumes texture bounds here.
[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

// DWRITE_MATRIX — 3x2 affine (m11,m12,m21,m22,dx,dy) of FLOATs; supplied to CreateGlyphRunAnalysis for scale/transform.
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteMatrix
{
    public float M11;
    public float M12;
    public float M21;
    public float M22;
    public float Dx;
    public float Dy;
}

// DWRITE_GLYPH_OFFSET — per-glyph advance/ascender offset (FLOATs); part of a glyph run.
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteGlyphOffset
{
    public float AdvanceOffset;
    public float AscenderOffset;
}

// DWRITE_GLYPH_RUN — exact native layout (x64): fontFace@0(8), fontEmSize@8(4), glyphCount@12(4),
// glyphIndices@16(8), glyphAdvances@24(8), glyphOffsets@32(8), isSideways@40(4), bidiLevel@44(4) = 48 bytes.
// Blittable (nint/float/uint/int) so it reads/writes directly from the callback pointer and pins under `in`.
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteGlyphRun
{
    public nint FontFace;
    public float FontEmSize;
    public uint GlyphCount;
    public nint GlyphIndices;
    public nint GlyphAdvances;
    public nint GlyphOffsets;
    public int IsSideways;
    public uint BidiLevel;
}

// DWRITE_TEXT_METRICS — left/top/width/widthIncludingTrailingWhitespace/height/layoutWidth/layoutHeight
// (FLOATs) then maxBidiReorderingDepth/lineCount (UINT32); ink/layout extents from IDWriteTextLayout::GetMetrics.
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteTextMetrics
{
    public float Left;
    public float Top;
    public float Width;
    public float WidthIncludingTrailingWhitespace;
    public float Height;
    public float LayoutWidth;
    public float LayoutHeight;
    public uint MaxBidiReorderingDepth;
    public uint LineCount;
}

// DWRITE_TEXT_RANGE — startPosition/length (UINT32) identifying a run of text positions for range properties.
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteTextRange
{
    public uint StartPosition;
    public uint Length;
}

// DWRITE_CLUSTER_METRICS — width (FLOAT), length (UINT16 = UTF-16 code units in the cluster), then a
// UINT16 packing five boolean flags plus padding. Only Length is read: it maps caret positions onto
// grapheme-cluster boundaries so a caret step never lands inside a base+combining cluster (NFR-16).
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteClusterMetrics
{
    public float Width;
    public ushort Length;
    public ushort Flags;
}

// DWRITE_HIT_TEST_METRICS — textPosition/length (UINT32), left/top/width/height (FLOAT) in layout space,
// bidiLevel (UINT32), then isText/isTrimmed (BOOL). Reported by HitTestPoint/HitTestTextPosition and one
// element per visual range by HitTestTextRange (caret placement and selection rectangles).
[StructLayout(LayoutKind.Sequential)]
internal struct DWriteHitTestMetrics
{
    public uint TextPosition;
    public uint Length;
    public float Left;
    public float Top;
    public float Width;
    public float Height;
    public uint BidiLevel;
    public int IsText;
    public int IsTrimmed;
}

// Slots 4-14 and 16-22 are declared as zero-parameter slot-holders: the vtable is offset-sensitive
// (a skipped slot corrupts every method after it), but an uncalled COM method occupies exactly one
// slot regardless of signature, so only the three used methods (CreateTextFormat @15, CreateTextLayout
// @18, CreateGlyphRunAnalysis @23) carry real signatures. StringMarshalling.Utf16 is added for the
// WCHAR* family/locale/text parameters; GetSystemFontCollection has no strings and is unaffected.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48")]
internal partial interface IDWriteFactory
{
    [PreserveSig]
    int GetSystemFontCollection(out nint fontCollection, int checkForUpdates); // slot 3

    [PreserveSig]
    int CreateCustomFontCollection(); // slot 4

    [PreserveSig]
    int RegisterFontCollectionLoader(); // slot 5

    [PreserveSig]
    int UnregisterFontCollectionLoader(); // slot 6

    [PreserveSig]
    int CreateFontFileReference(); // slot 7

    [PreserveSig]
    int CreateCustomFontFileReference(); // slot 8

    [PreserveSig]
    int CreateFontFace(); // slot 9

    [PreserveSig]
    int CreateRenderingParams(); // slot 10

    [PreserveSig]
    int CreateMonitorRenderingParams(); // slot 11

    [PreserveSig]
    int CreateCustomRenderingParams(); // slot 12

    [PreserveSig]
    int RegisterFontFileLoader(); // slot 13

    [PreserveSig]
    int UnregisterFontFileLoader(); // slot 14

    [PreserveSig]
    int CreateTextFormat( // slot 15
        string fontFamilyName,
        nint fontCollection, // NULL ⇒ system collection
        int fontWeight,
        int fontStyle,
        int fontStretch,
        float fontSize, // DIPs (1/96 inch)
        string localeName,
        out IDWriteTextFormat textFormat
    );

    [PreserveSig]
    int CreateTypography(); // slot 16

    [PreserveSig]
    int GetGdiInterop(); // slot 17

    [PreserveSig]
    int CreateTextLayout( // slot 18
        string text,
        uint stringLength,
        IDWriteTextFormat textFormat,
        float maxWidth,
        float maxHeight,
        out IDWriteTextLayout textLayout
    );

    [PreserveSig]
    int CreateGdiCompatibleTextLayout(); // slot 19

    [PreserveSig]
    int CreateEllipsisTrimmingSign(); // slot 20

    [PreserveSig]
    int CreateTextAnalyzer(); // slot 21

    [PreserveSig]
    int CreateNumberSubstitution(); // slot 22

    [PreserveSig]
    int CreateGlyphRunAnalysis( // slot 23
        in DWriteGlyphRun glyphRun,
        float pixelsPerDip,
        nint transform, // NULL ⇒ identity; else pointer to a DWriteMatrix
        int renderingMode,
        int measuringMode,
        float baselineOriginX,
        float baselineOriginY,
        out IDWriteGlyphRunAnalysis glyphRunAnalysis
    );
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("a84cee02-3eea-4eee-a827-87c1a02a0fcc")]
internal partial interface IDWriteFontCollection
{
    [PreserveSig]
    uint GetFontFamilyCount();

    [PreserveSig]
    int GetFontFamily(uint index, out IDWriteFontFamily fontFamily);

    [PreserveSig]
    int FindFamilyName(string familyName, out uint index, out int exists);
}

[GeneratedComInterface]
[Guid("da20d8ef-812a-4c43-9802-62ec4abd7add")]
internal partial interface IDWriteFontFamily
{
    // Slots 3-5 belong to the IDWriteFontList base; declared to keep the derived slots correctly offset.
    // IDWriteFont is exposed only as a raw IUnknown pointer (out nint): the catalog confirms a matching font
    // exists and releases it, never reading its properties, so no IDWriteFont interface is needed here.
    [PreserveSig]
    int GetFontCollection(out IDWriteFontCollection fontCollection);

    [PreserveSig]
    uint GetFontCount();

    [PreserveSig]
    int GetFont(uint index, out nint font);

    [PreserveSig]
    int GetFamilyNames(out IDWriteLocalizedStrings names);

    [PreserveSig]
    int GetFirstMatchingFont(int weight, int stretch, int style, out nint matchingFont);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("08256209-099a-4b34-b86d-c22b110e7771")]
internal partial interface IDWriteLocalizedStrings
{
    [PreserveSig]
    uint GetCount();

    [PreserveSig]
    int FindLocaleName(string localeName, out uint index, out int exists);

    [PreserveSig]
    int GetLocaleNameLength(uint index, out uint length);

    [PreserveSig]
    unsafe int GetLocaleName(uint index, char* localeName, uint size);

    [PreserveSig]
    int GetStringLength(uint index, out uint length);

    [PreserveSig]
    unsafe int GetString(uint index, char* stringBuffer, uint size);
}
