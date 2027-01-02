namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// ── DirectWrite enums ──

internal enum DWRITE_FACTORY_TYPE
{
    Shared = 0,
    Isolated = 1,
}

internal enum DWRITE_TEXT_ALIGNMENT
{
    Leading = 0,
    Trailing = 1,
    Center = 2,
    Justified = 3,
}

internal enum DWRITE_PARAGRAPH_ALIGNMENT
{
    Near = 0,
    Far = 1,
    Center = 2,
}

internal enum DWRITE_WORD_WRAPPING
{
    Wrap = 0,
    NoWrap = 1,
    EmergencyBreak = 2,
    WholeWord = 3,
    Character = 4,
}

internal enum DWRITE_FONT_WEIGHT
{
    Thin = 100,
    ExtraLight = 200,
    Light = 300,
    Normal = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800,
    Black = 900,
}

internal enum DWRITE_FONT_STYLE
{
    Normal = 0,
    Oblique = 1,
    Italic = 2,
}

internal enum DWRITE_FONT_STRETCH
{
    Undefined = 0,
    UltraCondensed = 1,
    ExtraCondensed = 2,
    Condensed = 3,
    SemiCondensed = 4,
    Normal = 5,
    SemiExpanded = 6,
    Expanded = 7,
    ExtraExpanded = 8,
    UltraExpanded = 9,
}

// ── DirectWrite structs ──

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TEXT_RANGE(uint startPosition, uint length)
{
    public uint StartPosition = startPosition;
    public uint Length = length;

    public static DWRITE_TEXT_RANGE All(uint textLength) => new(0, textLength);
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TEXT_METRICS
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

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_HIT_TEST_METRICS
{
    public uint TextPosition;
    public uint Length;
    public float Left;
    public float Top;
    public float Width;
    public float Height;
    public uint BidiLevel;
    public int IsText; // BOOL
    public int IsTrimmed; // BOOL
}

// DWRITE_CLUSTER_METRICS: canWrapLineAfter, isWhitespace, isNewline, isSoftHyphen and isRightToLeft are one-bit
// fields that share one UINT16 with 11 padding bits. The imaging backend reads only Length, to map caret
// positions onto grapheme-cluster boundaries so a caret step never lands inside a base+combining cluster.
[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_CLUSTER_METRICS
{
    public float Width;
    public ushort Length;
    public ushort Flags;
}

/// <summary>Trimming granularity for <see cref="IDWriteTextFormat.SetTrimming"/> — how a trimmed
/// line may be cut. Character trims mid-word (design-system.md §13.3: single-line labels trim at
/// the trailing edge, not at a word boundary).</summary>
internal enum DWRITE_TRIMMING_GRANULARITY
{
    None = 0,
    Character = 1,
    Word = 2,
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TRIMMING
{
    public DWRITE_TRIMMING_GRANULARITY Granularity;
    public uint Delimiter;
    public uint DelimiterCount;
}

// ────────────────────────────────────────────────────────────────
// IDWriteTextFormat — text format used for text layout
// Vtable after IUnknown(3): 25 methods in exact dwrite.h order
//
//  1 SetTextAlignment          14 GetIncrementalTabStop
//  2 SetParagraphAlignment     15 GetTrimming
//  3 SetWordWrapping           16 GetLineSpacing
//  4 SetReadingDirection       17 GetFontCollection
//  5 SetFlowDirection          18 GetFontFamilyNameLength
//  6 SetIncrementalTabStop     19 GetFontFamilyName
//  7 SetTrimming               20 GetFontWeight
//  8 SetLineSpacing            21 GetFontStyle
//  9 GetTextAlignment          22 GetFontStretch
// 10 GetParagraphAlignment     23 GetFontSize
// 11 GetWordWrapping           24 GetLocaleNameLength
// 12 GetReadingDirection       25 GetLocaleName
// 13 GetFlowDirection
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("9c906818-31d7-4fd3-a151-7c5e225db55a")]
internal partial interface IDWriteTextFormat
{
    // 1. SetTextAlignment
    [PreserveSig]
    int SetTextAlignment(DWRITE_TEXT_ALIGNMENT textAlignment);

    // 2. SetParagraphAlignment
    [PreserveSig]
    int SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT paragraphAlignment);

    // 3. SetWordWrapping
    [PreserveSig]
    int SetWordWrapping(DWRITE_WORD_WRAPPING wordWrapping);

    // 4. SetReadingDirection
    [PreserveSig]
    int SetReadingDirection(int readingDirection);

    // 5. SetFlowDirection
    [PreserveSig]
    int SetFlowDirection(int flowDirection);

    // 6. SetIncrementalTabStop
    [PreserveSig]
    int SetIncrementalTabStop(float incrementalTabStop);

    // 7. SetTrimming
    [PreserveSig]
    int SetTrimming(IntPtr trimmingOptions, IntPtr trimmingSign);

    // 8. SetLineSpacing
    [PreserveSig]
    int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline);

    // 9. GetTextAlignment
    [PreserveSig]
    DWRITE_TEXT_ALIGNMENT GetTextAlignment();

    // 10. GetParagraphAlignment
    [PreserveSig]
    DWRITE_PARAGRAPH_ALIGNMENT GetParagraphAlignment();

    // 11. GetWordWrapping
    [PreserveSig]
    DWRITE_WORD_WRAPPING GetWordWrapping();

    // 12. GetReadingDirection
    [PreserveSig]
    int GetReadingDirection();

    // 13. GetFlowDirection
    [PreserveSig]
    int GetFlowDirection();

    // 14. GetIncrementalTabStop
    [PreserveSig]
    float GetIncrementalTabStop();

    // 15. GetTrimming
    [PreserveSig]
    int GetTrimming(IntPtr trimmingOptions, out IntPtr trimmingSign);

    // 16. GetLineSpacing
    [PreserveSig]
    int GetLineSpacing(out int lineSpacingMethod, out float lineSpacing, out float baseline);

    // 17. GetFontCollection
    [PreserveSig]
    int GetFontCollection(out IntPtr fontCollection);

    // 18. GetFontFamilyNameLength
    [PreserveSig]
    uint GetFontFamilyNameLength();

    // 19. GetFontFamilyName
    [PreserveSig]
    int GetFontFamilyName(IntPtr fontFamilyName, uint nameSize);

    // 20. GetFontWeight
    [PreserveSig]
    DWRITE_FONT_WEIGHT GetFontWeight();

    // 21. GetFontStyle
    [PreserveSig]
    DWRITE_FONT_STYLE GetFontStyle();

    // 22. GetFontStretch
    [PreserveSig]
    DWRITE_FONT_STRETCH GetFontStretch();

    // 23. GetFontSize
    [PreserveSig]
    float GetFontSize();

    // 24. GetLocaleNameLength
    [PreserveSig]
    uint GetLocaleNameLength();

    // 25. GetLocaleName
    [PreserveSig]
    int GetLocaleName(IntPtr localeName, uint nameSize);
}

// ────────────────────────────────────────────────────────────────
// IDWriteTextLayout — fully analyzed and formatted text block
// Extends IDWriteTextFormat (25 inherited methods)
// Vtable after IDWriteTextFormat: 39 new methods in exact dwrite.h order
//
//  1 SetMaxWidth               21 GetFontStyle
//  2 SetMaxHeight              22 GetFontStretch
//  3 SetFontCollection         23 GetFontSize
//  4 SetFontFamilyName         24 GetUnderline
//  5 SetFontWeight             25 GetStrikethrough
//  6 SetFontStyle              26 GetDrawingEffect
//  7 SetFontStretch            27 GetInlineObject
//  8 SetFontSize               28 GetTypography
//  9 SetUnderline              29 GetLocaleNameLength
// 10 SetStrikethrough          30 GetLocaleName
// 11 SetDrawingEffect          31 Draw
// 12 SetInlineObject           32 GetLineMetrics
// 13 SetTypography             33 GetMetrics ← NEED
// 14 SetLocaleName             34 GetOverhangMetrics
// 15 GetMaxWidth               35 GetClusterMetrics
// 16 GetMaxHeight              36 DetermineMinWidth
// 17 GetFontCollection         37 HitTestPoint
// 18 GetFontFamilyNameLength   38 HitTestTextPosition
// 19 GetFontFamilyName         39 HitTestTextRange
// 20 GetFontWeight
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("53737037-6d14-410b-9bfe-0b182bb70961")]
internal partial interface IDWriteTextLayout : IDWriteTextFormat
{
    // 1. SetMaxWidth
    [PreserveSig]
    int SetMaxWidth(float maxWidth);

    // 2. SetMaxHeight
    [PreserveSig]
    int SetMaxHeight(float maxHeight);

    // 3. SetFontCollection(fontCollection, textRange)
    [PreserveSig]
    int SetFontCollection_Layout(IntPtr fontCollection, DWRITE_TEXT_RANGE textRange);

    // 4. SetFontFamilyName(fontFamilyName, textRange)
    [PreserveSig]
    int SetFontFamilyName([MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName, DWRITE_TEXT_RANGE textRange);

    // 5. SetFontWeight(fontWeight, textRange)
    [PreserveSig]
    int SetFontWeight_Layout(int fontWeight, DWRITE_TEXT_RANGE textRange);

    // 6. SetFontStyle(fontStyle, textRange)
    [PreserveSig]
    int SetFontStyle_Layout(int fontStyle, DWRITE_TEXT_RANGE textRange);

    // 7. SetFontStretch(fontStretch, textRange)
    [PreserveSig]
    int SetFontStretch_Layout(int fontStretch, DWRITE_TEXT_RANGE textRange);

    // 8. SetFontSize(fontSize, textRange)
    [PreserveSig]
    int SetFontSize_Layout(float fontSize, DWRITE_TEXT_RANGE textRange);

    // 9. SetUnderline(hasUnderline, textRange)
    [PreserveSig]
    int SetUnderline(int hasUnderline, DWRITE_TEXT_RANGE textRange);

    // 10. SetStrikethrough(hasStrikethrough, textRange)
    [PreserveSig]
    int SetStrikethrough(int hasStrikethrough, DWRITE_TEXT_RANGE textRange);

    // 11. SetDrawingEffect(drawingEffect, textRange)
    [PreserveSig]
    int SetDrawingEffect(IntPtr drawingEffect, DWRITE_TEXT_RANGE textRange);

    // 12. SetInlineObject(inlineObject, textRange)
    [PreserveSig]
    int SetInlineObject(IntPtr inlineObject, DWRITE_TEXT_RANGE textRange);

    // 13. SetTypography(typography, textRange)
    [PreserveSig]
    int SetTypography(IntPtr typography, DWRITE_TEXT_RANGE textRange);

    // 14. SetLocaleName(localeName, textRange)
    [PreserveSig]
    int SetLocaleName_Layout([MarshalAs(UnmanagedType.LPWStr)] string localeName, DWRITE_TEXT_RANGE textRange);

    // 15. GetMaxWidth
    [PreserveSig]
    float GetMaxWidth();

    // 16. GetMaxHeight
    [PreserveSig]
    float GetMaxHeight();

    // 17. GetFontCollection(currentPosition, fontCollection, textRange)
    [PreserveSig]
    int GetFontCollection_Layout(uint currentPosition, out IntPtr fontCollection, IntPtr textRange);

    // 18. GetFontFamilyNameLength(currentPosition, nameLength, textRange)
    [PreserveSig]
    int GetFontFamilyNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange);

    // 19. GetFontFamilyName(currentPosition, fontFamilyName, nameSize, textRange)
    [PreserveSig]
    int GetFontFamilyName_Layout(uint currentPosition, IntPtr fontFamilyName, uint nameSize, IntPtr textRange);

    // 20. GetFontWeight(currentPosition, fontWeight, textRange)
    [PreserveSig]
    int GetFontWeight_Layout(uint currentPosition, out int fontWeight, IntPtr textRange);

    // 21. GetFontStyle(currentPosition, fontStyle, textRange)
    [PreserveSig]
    int GetFontStyle_Layout(uint currentPosition, out int fontStyle, IntPtr textRange);

    // 22. GetFontStretch(currentPosition, fontStretch, textRange)
    [PreserveSig]
    int GetFontStretch_Layout(uint currentPosition, out int fontStretch, IntPtr textRange);

    // 23. GetFontSize(currentPosition, fontSize, textRange)
    [PreserveSig]
    int GetFontSize_Layout(uint currentPosition, out float fontSize, IntPtr textRange);

    // 24. GetUnderline(currentPosition, hasUnderline, textRange)
    [PreserveSig]
    int GetUnderline(uint currentPosition, out int hasUnderline, IntPtr textRange);

    // 25. GetStrikethrough(currentPosition, hasStrikethrough, textRange)
    [PreserveSig]
    int GetStrikethrough(uint currentPosition, out int hasStrikethrough, IntPtr textRange);

    // 26. GetDrawingEffect(currentPosition, drawingEffect, textRange)
    [PreserveSig]
    int GetDrawingEffect(uint currentPosition, out IntPtr drawingEffect, IntPtr textRange);

    // 27. GetInlineObject(currentPosition, inlineObject, textRange)
    [PreserveSig]
    int GetInlineObject(uint currentPosition, out IntPtr inlineObject, IntPtr textRange);

    // 28. GetTypography(currentPosition, typography, textRange)
    [PreserveSig]
    int GetTypography(uint currentPosition, out IntPtr typography, IntPtr textRange);

    // 29. GetLocaleNameLength(currentPosition, nameLength, textRange)
    [PreserveSig]
    int GetLocaleNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange);

    // 30. GetLocaleName(currentPosition, localeName, nameSize, textRange)
    [PreserveSig]
    int GetLocaleName_Layout(uint currentPosition, IntPtr localeName, uint nameSize, IntPtr textRange);

    // 31. Draw(clientDrawingContext, renderer, originX, originY)
    [PreserveSig]
    int Draw(IntPtr clientDrawingContext, IntPtr renderer, float originX, float originY);

    // 32. GetLineMetrics(lineMetrics, maxLineCount, actualLineCount)
    [PreserveSig]
    int GetLineMetrics(IntPtr lineMetrics, uint maxLineCount, out uint actualLineCount);

    // 33. GetMetrics
    [PreserveSig]
    int GetMetrics(out DWRITE_TEXT_METRICS textMetrics);

    // 34. GetOverhangMetrics(overhangs)
    [PreserveSig]
    int GetOverhangMetrics(IntPtr overhangs);

    // 35. GetClusterMetrics(clusterMetrics, maxClusterCount, actualClusterCount); a null buffer probes the count
    [PreserveSig]
    unsafe int GetClusterMetrics(DWRITE_CLUSTER_METRICS* clusterMetrics, uint maxClusterCount, out uint actualClusterCount);

    // 36. DetermineMinWidth(minWidth)
    [PreserveSig]
    int DetermineMinWidth(out float minWidth);

    // 37. HitTestPoint(pointX, pointY, isTrailingHit, isInside, hitTestMetrics)
    [PreserveSig]
    int HitTestPoint(
        float pointX,
        float pointY,
        out int isTrailingHit,
        out int isInside,
        out DWRITE_HIT_TEST_METRICS hitTestMetrics
    );

    // 38. HitTestTextPosition(textPosition, isTrailingHit, pointX, pointY, hitTestMetrics)
    [PreserveSig]
    int HitTestTextPosition(
        uint textPosition,
        int isTrailingHit,
        out float pointX,
        out float pointY,
        out DWRITE_HIT_TEST_METRICS hitTestMetrics
    );

    // 39. HitTestTextRange(textPosition, textLength, originX, originY, hitTestMetrics, maxCount, actualCount); a null
    // buffer probes the count
    [PreserveSig]
    unsafe int HitTestTextRange(
        uint textPosition,
        uint textLength,
        float originX,
        float originY,
        DWRITE_HIT_TEST_METRICS* hitTestMetrics,
        uint maxHitTestMetricsCount,
        out uint actualHitTestMetricsCount
    );
}

// ────────────────────────────────────────────────────────────────
// IDWriteFontCollection — an enumerable set of font families: probed for an installed family by FontRegistry
// and enumerated by the imaging font catalog.
// Vtable after IUnknown(3): 4 methods in exact dwrite.h order
//
// 1 GetFontFamilyCount
// 2 GetFontFamily
// 3 FindFamilyName ← NEED
// 4 GetFontFromFontFace
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("a84cee02-3eea-4eee-a827-87c1a02a0fcc")]
internal partial interface IDWriteFontCollection
{
    // 1. GetFontFamilyCount
    [PreserveSig]
    uint GetFontFamilyCount();

    // 2. GetFontFamily(index, fontFamily)
    [PreserveSig]
    int GetFontFamily(
        uint index,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteFontFamily>))] out IDWriteFontFamily fontFamily
    );

    // 3. FindFamilyName(familyName, index, exists); exists is a BOOL
    [PreserveSig]
    int FindFamilyName([MarshalAs(UnmanagedType.LPWStr)] string familyName, out uint index, out int exists);

    // 4. GetFontFromFontFace(fontFace, font)
    [PreserveSig]
    int GetFontFromFontFace(IntPtr fontFace, out IntPtr font);
}

// ────────────────────────────────────────────────────────────────
// IDWriteFactory — root factory for all DirectWrite objects
// Vtable after IUnknown(3): 21 methods in exact dwrite.h order
//
//  1 GetSystemFontCollection ← NEED 12 UnregisterFontFileLoader
//  2 CreateCustomFontCollection  13 CreateTextFormat ← NEED
//  3 RegisterFontCollectionLoader 14 CreateTypography
//  4 UnregisterFontCollectionLoader 15 GetGdiInterop
//  5 CreateFontFileReference     16 CreateTextLayout ← NEED
//  6 CreateCustomFontFileReference 17 CreateGdiCompatibleTextLayout
//  7 CreateFontFace              18 CreateEllipsisTrimmingSign
//  8 CreateRenderingParams       19 CreateTextAnalyzer
//  9 CreateMonitorRenderingParams 20 CreateNumberSubstitution
// 10 CreateCustomRenderingParams 21 CreateGlyphRunAnalysis
// 11 RegisterFontFileLoader
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48")]
internal partial interface IDWriteFactory
{
    // 1. GetSystemFontCollection(fontCollection, checkForUpdates); raw, because the imaging font catalog wraps the
    // collection with its own ComWrappers, and checkForUpdates is a BOOL
    [PreserveSig]
    int GetSystemFontCollection(out IntPtr fontCollection, int checkForUpdates);

    // 2. CreateCustomFontCollection(collectionLoader, collectionKey, collectionKeySize, fontCollection)
    [PreserveSig]
    int CreateCustomFontCollection(
        IntPtr collectionLoader,
        IntPtr collectionKey,
        uint collectionKeySize,
        out IntPtr fontCollection
    );

    // 3. RegisterFontCollectionLoader(fontCollectionLoader)
    [PreserveSig]
    int RegisterFontCollectionLoader(IntPtr fontCollectionLoader);

    // 4. UnregisterFontCollectionLoader(fontCollectionLoader)
    [PreserveSig]
    int UnregisterFontCollectionLoader(IntPtr fontCollectionLoader);

    // 5. CreateFontFileReference(filePath, lastWriteTime, fontFile)
    [PreserveSig]
    int CreateFontFileReference([MarshalAs(UnmanagedType.LPWStr)] string filePath, IntPtr lastWriteTime, out IntPtr fontFile);

    // 6. CreateCustomFontFileReference(fontFileReferenceKey, fontFileReferenceKeySize, fontFileLoader, fontFile)
    [PreserveSig]
    int CreateCustomFontFileReference(
        IntPtr fontFileReferenceKey,
        uint fontFileReferenceKeySize,
        IntPtr fontFileLoader,
        out IntPtr fontFile
    );

    // 7. CreateFontFace(fontFaceType, numberOfFiles, fontFiles, faceIndex, fontFaceSimulationFlags, fontFace)
    [PreserveSig]
    int CreateFontFace(
        int fontFaceType,
        uint numberOfFiles,
        IntPtr fontFiles,
        uint faceIndex,
        int fontFaceSimulationFlags,
        out IntPtr fontFace
    );

    // 8. CreateRenderingParams(renderingParams)
    [PreserveSig]
    int CreateRenderingParams(out IntPtr renderingParams);

    // 9. CreateMonitorRenderingParams(monitor, renderingParams)
    [PreserveSig]
    int CreateMonitorRenderingParams(IntPtr monitor, out IntPtr renderingParams);

    // 10. CreateCustomRenderingParams(gamma, enhancedContrast, clearTypeLevel, pixelGeometry, renderingMode, renderingParams)
    [PreserveSig]
    int CreateCustomRenderingParams(
        float gamma,
        float enhancedContrast,
        float clearTypeLevel,
        int pixelGeometry,
        int renderingMode,
        out IntPtr renderingParams
    );

    // 11. RegisterFontFileLoader(fontFileLoader)
    [PreserveSig]
    int RegisterFontFileLoader(IntPtr fontFileLoader);

    // 12. UnregisterFontFileLoader(fontFileLoader)
    [PreserveSig]
    int UnregisterFontFileLoader(IntPtr fontFileLoader);

    // 13. CreateTextFormat
    [PreserveSig]
    int CreateTextFormat(
        [MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName,
        IntPtr fontCollection,
        int fontWeight,
        int fontStyle,
        int fontStretch,
        float fontSize,
        [MarshalAs(UnmanagedType.LPWStr)] string localeName,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteTextFormat>))] out IDWriteTextFormat textFormat
    );

    // 14. CreateTypography(typography)
    [PreserveSig]
    int CreateTypography(out IntPtr typography);

    // 15. GetGdiInterop(gdiInterop)
    [PreserveSig]
    int GetGdiInterop(out IntPtr gdiInterop);

    // 16. CreateTextLayout
    [PreserveSig]
    int CreateTextLayout(
        [MarshalAs(UnmanagedType.LPWStr)] string str,
        uint stringLength,
        IDWriteTextFormat textFormat,
        float maxWidth,
        float maxHeight,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteTextLayout>))] out IDWriteTextLayout textLayout
    );

    // 17. CreateGdiCompatibleTextLayout(string, stringLength, textFormat, layoutWidth, layoutHeight, pixelsPerDip, transform, useGdiNatural, textLayout)
    [PreserveSig]
    int CreateGdiCompatibleTextLayout(
        [MarshalAs(UnmanagedType.LPWStr)] string str,
        uint stringLength,
        IntPtr textFormat,
        float layoutWidth,
        float layoutHeight,
        float pixelsPerDip,
        IntPtr transform,
        [MarshalAs(UnmanagedType.Bool)] bool useGdiNatural,
        out IntPtr textLayout
    );

    // 18. CreateEllipsisTrimmingSign(textFormat, trimmingSign)
    [PreserveSig]
    int CreateEllipsisTrimmingSign(IDWriteTextFormat textFormat, out IntPtr trimmingSign);

    // 19. CreateTextAnalyzer(textAnalyzer)
    [PreserveSig]
    int CreateTextAnalyzer(out IntPtr textAnalyzer);

    // 20. CreateNumberSubstitution(substitutionMethod, localeName, ignoreUserOverride, numberSubstitution)
    [PreserveSig]
    int CreateNumberSubstitution(
        int substitutionMethod,
        [MarshalAs(UnmanagedType.LPWStr)] string localeName,
        [MarshalAs(UnmanagedType.Bool)] bool ignoreUserOverride,
        out IntPtr numberSubstitution
    );

    // 21. CreateGlyphRunAnalysis(glyphRun, pixelsPerDip, transform, renderingMode, measuringMode, baselineOriginX, baselineOriginY, glyphRunAnalysis)
    [PreserveSig]
    int CreateGlyphRunAnalysis(
        in DWRITE_GLYPH_RUN glyphRun,
        float pixelsPerDip,
        IntPtr transform, // NULL ⇒ identity; else pointer to a DWRITE_MATRIX
        int renderingMode,
        int measuringMode,
        float baselineOriginX,
        float baselineOriginY,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteGlyphRunAnalysis>))] out IDWriteGlyphRunAnalysis glyphRunAnalysis
    );
}
