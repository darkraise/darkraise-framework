using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

// DirectWrite text-layout / glyph-analysis surface (sibling to DWrite.cs). Every interface inherits
// IUnknown (slots 0-2); members below are declared in EXACT dwrite.h vtable order starting at slot 3,
// including uncalled methods declared as zero-parameter slot-holders (an uncalled COM method occupies
// one slot regardless of signature, so only the used methods carry real parameter lists). A skipped or
// reordered slot corrupts the offset of every method after it, so the ordering is load-bearing.

// IDWriteTextFormat — base formatting object. Only the setters through SetLineSpacing (slot 10) are
// called; the rest of the 25-method surface is unused here and lives on IDWriteTextLayout instead.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("9c906818-31d7-4fd3-a151-7c5e225db55a")]
internal partial interface IDWriteTextFormat
{
    [PreserveSig]
    int SetTextAlignment(int textAlignment); // slot 3

    [PreserveSig]
    int SetParagraphAlignment(); // slot 4

    [PreserveSig]
    int SetWordWrapping(int wordWrapping); // slot 5

    [PreserveSig]
    int SetReadingDirection(); // slot 6

    [PreserveSig]
    int SetFlowDirection(); // slot 7

    [PreserveSig]
    int SetIncrementalTabStop(); // slot 8

    [PreserveSig]
    int SetTrimming(); // slot 9

    [PreserveSig]
    int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline); // slot 10
}

// IDWriteTextLayout : IDWriteTextFormat — the base's 25 methods (slots 3-27) are redeclared inline to
// keep the derived methods correctly offset (the T1 IDWriteFontFamily idiom). Used: SetFontFamilyName/
// Weight/Style/Size for per-run overrides, Draw (slot 58) to drive the renderer, GetMetrics (slot 60),
// and the caret/hit-test surface GetClusterMetrics (62), HitTestPoint (64), HitTestTextPosition (65) and
// HitTestTextRange (66); GetOverhangMetrics (61) and DetermineMinWidth (63) are uncalled slot-holders.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("53737037-6d14-410b-9bfe-0b182bb70961")]
internal partial interface IDWriteTextLayout
{
    // --- IDWriteTextFormat (slots 3-27) ---
    [PreserveSig]
    int SetTextAlignment(int textAlignment); // slot 3

    [PreserveSig]
    int SetParagraphAlignment(); // slot 4

    [PreserveSig]
    int SetWordWrapping(int wordWrapping); // slot 5

    [PreserveSig]
    int SetReadingDirection(); // slot 6

    [PreserveSig]
    int SetFlowDirection(); // slot 7

    [PreserveSig]
    int SetIncrementalTabStop(); // slot 8

    [PreserveSig]
    int SetTrimming(); // slot 9

    [PreserveSig]
    int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline); // slot 10

    [PreserveSig]
    int GetTextAlignment(); // slot 11

    [PreserveSig]
    int GetParagraphAlignment(); // slot 12

    [PreserveSig]
    int GetWordWrapping(); // slot 13

    [PreserveSig]
    int GetReadingDirection(); // slot 14

    [PreserveSig]
    int GetFlowDirection(); // slot 15

    [PreserveSig]
    int GetIncrementalTabStop(); // slot 16

    [PreserveSig]
    int GetTrimming(); // slot 17

    [PreserveSig]
    int GetLineSpacing(); // slot 18

    [PreserveSig]
    int GetFontCollection(); // slot 19

    [PreserveSig]
    int GetFontFamilyNameLength(); // slot 20

    [PreserveSig]
    int GetFontFamilyName(); // slot 21

    [PreserveSig]
    int GetFontWeight(); // slot 22

    [PreserveSig]
    int GetFontStyle(); // slot 23

    [PreserveSig]
    int GetFontStretch(); // slot 24

    [PreserveSig]
    int GetFontSize(); // slot 25

    [PreserveSig]
    int GetLocaleNameLength(); // slot 26

    [PreserveSig]
    int GetLocaleName(); // slot 27

    // --- IDWriteTextLayout own methods (slots 28-60) ---
    [PreserveSig]
    int SetMaxWidth(float maxWidth); // slot 28

    [PreserveSig]
    int SetMaxHeight(float maxHeight); // slot 29

    [PreserveSig]
    int SetFontCollection(); // slot 30

    [PreserveSig]
    int SetFontFamilyName(string fontFamilyName, DWRITE_TEXT_RANGE textRange); // slot 31

    [PreserveSig]
    int SetFontWeight(int fontWeight, DWRITE_TEXT_RANGE textRange); // slot 32

    [PreserveSig]
    int SetFontStyle(int fontStyle, DWRITE_TEXT_RANGE textRange); // slot 33

    [PreserveSig]
    int SetFontStretch(int fontStretch, DWRITE_TEXT_RANGE textRange); // slot 34

    [PreserveSig]
    int SetFontSize(float fontSize, DWRITE_TEXT_RANGE textRange); // slot 35

    [PreserveSig]
    int SetUnderline(); // slot 36

    [PreserveSig]
    int SetStrikethrough(); // slot 37

    [PreserveSig]
    int SetDrawingEffect(nint drawingEffect, DWRITE_TEXT_RANGE textRange); // slot 38

    [PreserveSig]
    int SetInlineObject(); // slot 39

    [PreserveSig]
    int SetTypography(); // slot 40

    [PreserveSig]
    int SetLocaleName(); // slot 41

    [PreserveSig]
    int GetMaxWidth(); // slot 42

    [PreserveSig]
    int GetMaxHeight(); // slot 43

    [PreserveSig]
    int GetFontCollectionAt(); // slot 44

    [PreserveSig]
    int GetFontFamilyNameLengthAt(); // slot 45

    [PreserveSig]
    int GetFontFamilyNameAt(); // slot 46

    [PreserveSig]
    int GetFontWeightAt(); // slot 47

    [PreserveSig]
    int GetFontStyleAt(); // slot 48

    [PreserveSig]
    int GetFontStretchAt(); // slot 49

    [PreserveSig]
    int GetFontSizeAt(); // slot 50

    [PreserveSig]
    int GetUnderlineAt(); // slot 51

    [PreserveSig]
    int GetStrikethroughAt(); // slot 52

    [PreserveSig]
    int GetDrawingEffectAt(); // slot 53

    [PreserveSig]
    int GetInlineObjectAt(); // slot 54

    [PreserveSig]
    int GetTypographyAt(); // slot 55

    [PreserveSig]
    int GetLocaleNameLengthAt(); // slot 56

    [PreserveSig]
    int GetLocaleNameAt(); // slot 57

    [PreserveSig]
    int Draw(nint clientDrawingContext, IDWriteTextRenderer renderer, float originX, float originY); // slot 58

    [PreserveSig]
    int GetLineMetrics(); // slot 59

    [PreserveSig]
    int GetMetrics(out DWRITE_TEXT_METRICS textMetrics); // slot 60

    [PreserveSig]
    int GetOverhangMetrics(); // slot 61

    [PreserveSig]
    unsafe int GetClusterMetrics(
        DWRITE_CLUSTER_METRICS* clusterMetrics, // NULL probes for actualClusterCount
        uint maxClusterCount,
        out uint actualClusterCount
    ); // slot 62

    [PreserveSig]
    int DetermineMinWidth(); // slot 63

    [PreserveSig]
    int HitTestPoint(
        float pointX,
        float pointY,
        out int isTrailingHit,
        out int isInside,
        out DWRITE_HIT_TEST_METRICS hitTestMetrics
    ); // slot 64

    [PreserveSig]
    int HitTestTextPosition(
        uint textPosition,
        int isTrailingHit,
        out float pointX,
        out float pointY,
        out DWRITE_HIT_TEST_METRICS hitTestMetrics
    ); // slot 65

    [PreserveSig]
    unsafe int HitTestTextRange(
        uint textPosition,
        uint textLength,
        float originX,
        float originY,
        DWRITE_HIT_TEST_METRICS* hitTestMetrics, // NULL probes for actualHitTestMetricsCount
        uint maxHitTestMetricsCount,
        out uint actualHitTestMetricsCount
    ); // slot 66
}

// IDWriteGlyphRunAnalysis — GetAlphaTextureBounds (slot 3) then CreateAlphaTexture (slot 4) are all we call.
[GeneratedComInterface]
[Guid("7d97dbf7-e085-42d4-81e3-6a883bded118")]
internal partial interface IDWriteGlyphRunAnalysis
{
    [PreserveSig]
    int GetAlphaTextureBounds(int textureType, out RECT textureBounds); // slot 3

    [PreserveSig]
    unsafe int CreateAlphaTexture(int textureType, in RECT textureBounds, byte* alphaValues, uint bufferSize); // slot 4
}

// IDWritePixelSnapping — base of the text renderer callback (slots 3-5). Implemented by the managed
// GlyphRasterizer (a [GeneratedComClass] CCW); DirectWrite calls these during IDWriteTextLayout::Draw.
[GeneratedComInterface]
[Guid("eaf3a2da-ecf4-4d24-b644-b34f6842024b")]
internal partial interface IDWritePixelSnapping
{
    [PreserveSig]
    int IsPixelSnappingDisabled(nint clientDrawingContext, out int isDisabled); // slot 3

    [PreserveSig]
    int GetCurrentTransform(nint clientDrawingContext, out DWRITE_MATRIX transform); // slot 4

    [PreserveSig]
    int GetPixelsPerDip(nint clientDrawingContext, out float pixelsPerDip); // slot 5
}

// IDWriteTextRenderer : IDWritePixelSnapping — the drawing callbacks (slots 6-9). Only DrawGlyphRun
// captures runs; the others are no-op S_OK. Bodies never throw into native (fatal at the ABI boundary).
[GeneratedComInterface]
[Guid("ef8a8135-5cc6-45fe-8825-c5a0724eb819")]
internal partial interface IDWriteTextRenderer : IDWritePixelSnapping
{
    [PreserveSig]
    int DrawGlyphRun(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        int measuringMode,
        nint glyphRun, // DWRITE_GLYPH_RUN const* — read manually in the callback
        nint glyphRunDescription,
        nint clientDrawingEffect
    ); // slot 6

    [PreserveSig]
    int DrawUnderline(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        nint underline,
        nint clientDrawingEffect
    ); // slot 7

    [PreserveSig]
    int DrawStrikethrough(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        nint strikethrough,
        nint clientDrawingEffect
    ); // slot 8

    [PreserveSig]
    int DrawInlineObject(
        nint clientDrawingContext,
        float originX,
        float originY,
        nint inlineObject,
        int isSideways,
        int isRightToLeft,
        nint clientDrawingEffect
    ); // slot 9
}
