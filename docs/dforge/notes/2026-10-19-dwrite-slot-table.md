# DirectWrite slot table (XP-9 phase 6)

Built for spec `docs/superpowers/specs/2026-10-19-win32-interop-dedupe-design.md` section 6.2, at master `0c3900a1` (2026-10-19). Slot numbers are absolute vtable indices: IUnknown holds 0 to 2. The order is the Windows SDK `um/dwrite.h` declaration order of each interface. "Direct2D" is the declaration in `src/Darkraise.Win32UI/Graphics/Direct2D/` (`DWriteInterfaces.cs`, `DWriteGlyphInterfaces.cs`); "Imaging" is the one in `src/Darkraise.Win32UI/Imaging/Interop/` (`DWrite.cs`, `DWriteText.cs`). `()` marks an imaging zero-parameter slot holder. Every signature is `[PreserveSig]`. "Merged" is the declaration the merged interface carries, verbatim, in `Darkraise.Win32UI.Graphics.Direct2D`.

Rules (spec 6.2): 1 a placeholder takes the other side's real signature; 2 called by one side only, that side's signature; 3 called by both with the same managed types after the struct merge, the Direct2D form; 4 an interface passed typed on one side and raw on the other, raw `IntPtr`, and the typed side converts by hand exactly as its generated stub did; 5 a blittable struct by pointer on one side and typed `out` on the other, the typed form; 6 a BOOL as `[MarshalAs(Bool)] bool` against `int`, `int`; 7 implemented on both sides, the raw form, except `GetCurrentTransform`, which takes `out DWRITE_MATRIX`. A slot declared on both sides with identical types and called by neither is marked 3 (identical).

## Cross-check

- Both declarations of every interface list its slots in the same order with no gap up to the last slot each declares. The imaging `IDWriteFontCollection` stops at slot 5 and the imaging `IDWriteTextFormat` at slot 10; the imaging `IDWriteTextLayout` is flat and redeclares slots 3 to 27 as holders before its own 28 to 66. A missing trailing slot cannot misroute a call.
- Direct2D comment ordinals map to slots as: `IDWriteFactory`, `IDWriteFontCollection` and `IDWriteTextFormat` ordinal n is slot n + 2; `IDWriteTextLayout` ordinal n is slot n + 27. The imaging comments carry absolute slots. The two agree on every row below.
- Slots either side calls: factory 3, 4, 5, 7, 15, 18, 20, 23; collection 3, 4, 5; format 3, 4, 5, 9, 10; layout 31, 32, 33, 35, 36, 58, 59, 60, 62, 64, 65, 66; and DirectWrite calls slots 3 to 9 of both renderer implementations. Slot 66 runs in `DirectWriteTextBackendTests` (`layout.HitTestTextRange(0, 2)`), so the shared order through 66 is confirmed by running code.
- The `IDWriteTextFormat` header comment in `DWriteInterfaces.cs` (lines 129 to 149) lists the slots out of order; the declarations under it are right. Task 103 corrects the comment.
- `TextLayoutBuilder` sets alignment, wrapping and line spacing on the format (lines 46 to 54), not on the layout; the slots are 3, 5 and 10 either way.

## IDWriteFactory (`b859ee5a-d838-4b5b-a2e8-1adc7d93db48`)

Implemented by DirectWrite. Callers: Direct2D `FontRegistry.cs`, `DWriteTextMeasurer.cs`, `Direct2DDrawingContext.cs`, `DirectWriteShaper.cs`; imaging `WindowsFontCatalog.cs`, `TextLayoutBuilder.cs`, `GlyphRasterizer.cs`.

| Slot | Method | Direct2D | Imaging | Calls | Rule | Merged |
|---|---|---|---|---|---|---|
| 3 | GetSystemFontCollection | `int GetSystemFontCollection(out IDWriteFontCollection fontCollection, [MarshalAs(UnmanagedType.Bool)] bool checkForUpdates)` | `int GetSystemFontCollection(out nint fontCollection, int checkForUpdates)` | both: `FontRegistry.cs:119`; `WindowsFontCatalog.cs:199` | 4 (outbound) and 6 | `int GetSystemFontCollection(out IntPtr fontCollection, int checkForUpdates)` |
| 4 | CreateCustomFontCollection | `int CreateCustomFontCollection(IntPtr collectionLoader, IntPtr collectionKey, uint collectionKeySize, out IntPtr fontCollection)` | `()` | Direct2D: `FontRegistry.cs:178` | 1 | `int CreateCustomFontCollection(IntPtr collectionLoader, IntPtr collectionKey, uint collectionKeySize, out IntPtr fontCollection)` |
| 5 | RegisterFontCollectionLoader | `int RegisterFontCollectionLoader(IntPtr fontCollectionLoader)` | `()` | Direct2D: `FontRegistry.cs:165` | 1 | `int RegisterFontCollectionLoader(IntPtr fontCollectionLoader)` |
| 6 | UnregisterFontCollectionLoader | `int UnregisterFontCollectionLoader(IntPtr fontCollectionLoader)` | `()` | none | 1 | `int UnregisterFontCollectionLoader(IntPtr fontCollectionLoader)` |
| 7 | CreateFontFileReference | `int CreateFontFileReference([MarshalAs(UnmanagedType.LPWStr)] string filePath, IntPtr lastWriteTime, out IntPtr fontFile)` | `()` | Direct2D: `FontRegistry.cs:52` | 1 | `int CreateFontFileReference([MarshalAs(UnmanagedType.LPWStr)] string filePath, IntPtr lastWriteTime, out IntPtr fontFile)` |
| 8 | CreateCustomFontFileReference | `int CreateCustomFontFileReference(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, IntPtr fontFileLoader, out IntPtr fontFile)` | `()` | none | 1 | `int CreateCustomFontFileReference(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, IntPtr fontFileLoader, out IntPtr fontFile)` |
| 9 | CreateFontFace | `int CreateFontFace(int fontFaceType, uint numberOfFiles, IntPtr fontFiles, uint faceIndex, int fontFaceSimulationFlags, out IntPtr fontFace)` | `()` | none | 1 | `int CreateFontFace(int fontFaceType, uint numberOfFiles, IntPtr fontFiles, uint faceIndex, int fontFaceSimulationFlags, out IntPtr fontFace)` |
| 10 | CreateRenderingParams | `int CreateRenderingParams(out IntPtr renderingParams)` | `()` | none | 1 | `int CreateRenderingParams(out IntPtr renderingParams)` |
| 11 | CreateMonitorRenderingParams | `int CreateMonitorRenderingParams(IntPtr monitor, out IntPtr renderingParams)` | `()` | none | 1 | `int CreateMonitorRenderingParams(IntPtr monitor, out IntPtr renderingParams)` |
| 12 | CreateCustomRenderingParams | `int CreateCustomRenderingParams(float gamma, float enhancedContrast, float clearTypeLevel, int pixelGeometry, int renderingMode, out IntPtr renderingParams)` | `()` | none | 1 | `int CreateCustomRenderingParams(float gamma, float enhancedContrast, float clearTypeLevel, int pixelGeometry, int renderingMode, out IntPtr renderingParams)` |
| 13 | RegisterFontFileLoader | `int RegisterFontFileLoader(IntPtr fontFileLoader)` | `()` | none | 1 | `int RegisterFontFileLoader(IntPtr fontFileLoader)` |
| 14 | UnregisterFontFileLoader | `int UnregisterFontFileLoader(IntPtr fontFileLoader)` | `()` | none | 1 | `int UnregisterFontFileLoader(IntPtr fontFileLoader)` |
| 15 | CreateTextFormat | `int CreateTextFormat([MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName, IntPtr fontCollection, int fontWeight, int fontStyle, int fontStretch, float fontSize, [MarshalAs(UnmanagedType.LPWStr)] string localeName, out IDWriteTextFormat textFormat)` | `int CreateTextFormat(string fontFamilyName, nint fontCollection, int fontWeight, int fontStyle, int fontStretch, float fontSize, string localeName, out IDWriteTextFormat textFormat)` (interface `StringMarshalling.Utf16`) | both: `Direct2DDrawingContext.cs:599`, `DWriteTextMeasurer.cs:203`, `DirectWriteShaper.cs:30`; `TextLayoutBuilder.cs:33` | 3 | `int CreateTextFormat([MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName, IntPtr fontCollection, int fontWeight, int fontStyle, int fontStretch, float fontSize, [MarshalAs(UnmanagedType.LPWStr)] string localeName, out IDWriteTextFormat textFormat)` |
| 16 | CreateTypography | `int CreateTypography(out IntPtr typography)` | `()` | none | 1 | `int CreateTypography(out IntPtr typography)` |
| 17 | GetGdiInterop | `int GetGdiInterop(out IntPtr gdiInterop)` | `()` | none | 1 | `int GetGdiInterop(out IntPtr gdiInterop)` |
| 18 | CreateTextLayout | `int CreateTextLayout([MarshalAs(UnmanagedType.LPWStr)] string str, uint stringLength, IDWriteTextFormat textFormat, float maxWidth, float maxHeight, out IDWriteTextLayout textLayout)` | `int CreateTextLayout(string text, uint stringLength, IDWriteTextFormat textFormat, float maxWidth, float maxHeight, out IDWriteTextLayout textLayout)` | both: `DWriteTextMeasurer.cs:70`, `:118`, `Direct2DDrawingContext.cs:699`, `:736`, `DirectWriteShaper.cs:43`; `TextLayoutBuilder.cs:62` | 3 | `int CreateTextLayout([MarshalAs(UnmanagedType.LPWStr)] string str, uint stringLength, IDWriteTextFormat textFormat, float maxWidth, float maxHeight, out IDWriteTextLayout textLayout)` |
| 19 | CreateGdiCompatibleTextLayout | `int CreateGdiCompatibleTextLayout([MarshalAs(UnmanagedType.LPWStr)] string str, uint stringLength, IntPtr textFormat, float layoutWidth, float layoutHeight, float pixelsPerDip, IntPtr transform, [MarshalAs(UnmanagedType.Bool)] bool useGdiNatural, out IntPtr textLayout)` | `()` | none | 1 | `int CreateGdiCompatibleTextLayout([MarshalAs(UnmanagedType.LPWStr)] string str, uint stringLength, IntPtr textFormat, float layoutWidth, float layoutHeight, float pixelsPerDip, IntPtr transform, [MarshalAs(UnmanagedType.Bool)] bool useGdiNatural, out IntPtr textLayout)` |
| 20 | CreateEllipsisTrimmingSign | `int CreateEllipsisTrimmingSign(IDWriteTextFormat textFormat, out IntPtr trimmingSign)` | `()` | Direct2D: `DWriteTextMeasurer.cs:161` | 1 | `int CreateEllipsisTrimmingSign(IDWriteTextFormat textFormat, out IntPtr trimmingSign)` |
| 21 | CreateTextAnalyzer | `int CreateTextAnalyzer(out IntPtr textAnalyzer)` | `()` | none | 1 | `int CreateTextAnalyzer(out IntPtr textAnalyzer)` |
| 22 | CreateNumberSubstitution | `int CreateNumberSubstitution(int substitutionMethod, [MarshalAs(UnmanagedType.LPWStr)] string localeName, [MarshalAs(UnmanagedType.Bool)] bool ignoreUserOverride, out IntPtr numberSubstitution)` | `()` | none | 1 | `int CreateNumberSubstitution(int substitutionMethod, [MarshalAs(UnmanagedType.LPWStr)] string localeName, [MarshalAs(UnmanagedType.Bool)] bool ignoreUserOverride, out IntPtr numberSubstitution)` |
| 23 | CreateGlyphRunAnalysis | `int CreateGlyphRunAnalysis(IntPtr glyphRun, float pixelsPerDip, IntPtr transform, int renderingMode, int measuringMode, float baselineOriginX, float baselineOriginY, out IntPtr glyphRunAnalysis)` | `int CreateGlyphRunAnalysis(in DWriteGlyphRun glyphRun, float pixelsPerDip, nint transform, int renderingMode, int measuringMode, float baselineOriginX, float baselineOriginY, out IDWriteGlyphRunAnalysis glyphRunAnalysis)` | imaging: `GlyphRasterizer.cs:202` | 2 | `int CreateGlyphRunAnalysis(in DWRITE_GLYPH_RUN glyphRun, float pixelsPerDip, IntPtr transform, int renderingMode, int measuringMode, float baselineOriginX, float baselineOriginY, out IDWriteGlyphRunAnalysis glyphRunAnalysis)` |

## IDWriteFontCollection (`a84cee02-3eea-4eee-a827-87c1a02a0fcc`)

Implemented by DirectWrite. Callers: Direct2D `FontRegistry.cs`; imaging `WindowsFontCatalog.cs`.

| Slot | Method | Direct2D | Imaging | Calls | Rule | Merged |
|---|---|---|---|---|---|---|
| 3 | GetFontFamilyCount | `uint GetFontFamilyCount()` | `uint GetFontFamilyCount()` | imaging: `WindowsFontCatalog.cs:81`, `:111` | 2 | `uint GetFontFamilyCount()` |
| 4 | GetFontFamily | `int GetFontFamily(uint index, out IntPtr fontFamily)` | `int GetFontFamily(uint index, out IDWriteFontFamily fontFamily)` | imaging: `WindowsFontCatalog.cs:39`, `:86`, `:116` | 2 | `int GetFontFamily(uint index, out IDWriteFontFamily fontFamily)` |
| 5 | FindFamilyName | `int FindFamilyName([MarshalAs(UnmanagedType.LPWStr)] string familyName, out uint index, [MarshalAs(UnmanagedType.Bool)] out bool exists)` | `int FindFamilyName(string familyName, out uint index, out int exists)` (interface `StringMarshalling.Utf16`) | both: `FontRegistry.cs:122`; `WindowsFontCatalog.cs:36`, `:106` | 6 | `int FindFamilyName([MarshalAs(UnmanagedType.LPWStr)] string familyName, out uint index, out int exists)` |
| 6 | GetFontFromFontFace | `int GetFontFromFontFace(IntPtr fontFace, out IntPtr font)` | not declared | none | 1 | `int GetFontFromFontFace(IntPtr fontFace, out IntPtr font)` |

## IDWriteTextFormat (`9c906818-31d7-4fd3-a151-7c5e225db55a`)

Implemented by DirectWrite. The imaging `IDWriteTextFormat` declares slots 3 to 10; slots 11 to 27 exist on the imaging side only as holders on its flat `IDWriteTextLayout`. The merged `IDWriteTextLayout` inherits these 25 slots.

| Slot | Method | Direct2D | Imaging | Calls | Rule | Merged |
|---|---|---|---|---|---|---|
| 3 | SetTextAlignment | `int SetTextAlignment(DWRITE_TEXT_ALIGNMENT textAlignment)` | `int SetTextAlignment(int textAlignment)` | both: `Direct2DDrawingContext.cs:611`; `TextLayoutBuilder.cs:46` | 3 (both 4-byte; the imaging caller passes the enum) | `int SetTextAlignment(DWRITE_TEXT_ALIGNMENT textAlignment)` |
| 4 | SetParagraphAlignment | `int SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT paragraphAlignment)` | `()` | Direct2D: `Direct2DDrawingContext.cs:619` | 1 | `int SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT paragraphAlignment)` |
| 5 | SetWordWrapping | `int SetWordWrapping(DWRITE_WORD_WRAPPING wordWrapping)` | `int SetWordWrapping(int wordWrapping)` | both: `Direct2DDrawingContext.cs:627`, `DWriteTextMeasurer.cs:215`, `DirectWriteShaper.cs:41`; `TextLayoutBuilder.cs:48` | 3 (both 4-byte; the imaging caller passes the enum) | `int SetWordWrapping(DWRITE_WORD_WRAPPING wordWrapping)` |
| 6 | SetReadingDirection | `int SetReadingDirection(int readingDirection)` | `()` | none | 1 | `int SetReadingDirection(int readingDirection)` |
| 7 | SetFlowDirection | `int SetFlowDirection(int flowDirection)` | `()` | none | 1 | `int SetFlowDirection(int flowDirection)` |
| 8 | SetIncrementalTabStop | `int SetIncrementalTabStop(float incrementalTabStop)` | `()` | none | 1 | `int SetIncrementalTabStop(float incrementalTabStop)` |
| 9 | SetTrimming | `int SetTrimming(IntPtr trimmingOptions, IntPtr trimmingSign)` | `()` | Direct2D: `DWriteTextMeasurer.cs:169` | 1 | `int SetTrimming(IntPtr trimmingOptions, IntPtr trimmingSign)` |
| 10 | SetLineSpacing | `int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline)` | `int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline)` | imaging: `TextLayoutBuilder.cs:54` | 2 | `int SetLineSpacing(int lineSpacingMethod, float lineSpacing, float baseline)` |
| 11 | GetTextAlignment | `DWRITE_TEXT_ALIGNMENT GetTextAlignment()` | `()` | none | 1 | `DWRITE_TEXT_ALIGNMENT GetTextAlignment()` |
| 12 | GetParagraphAlignment | `DWRITE_PARAGRAPH_ALIGNMENT GetParagraphAlignment()` | `()` | none | 1 | `DWRITE_PARAGRAPH_ALIGNMENT GetParagraphAlignment()` |
| 13 | GetWordWrapping | `DWRITE_WORD_WRAPPING GetWordWrapping()` | `()` | none | 1 | `DWRITE_WORD_WRAPPING GetWordWrapping()` |
| 14 | GetReadingDirection | `int GetReadingDirection()` | `()` | none | 1 | `int GetReadingDirection()` |
| 15 | GetFlowDirection | `int GetFlowDirection()` | `()` | none | 1 | `int GetFlowDirection()` |
| 16 | GetIncrementalTabStop | `float GetIncrementalTabStop()` | `()` | none | 1 | `float GetIncrementalTabStop()` |
| 17 | GetTrimming | `int GetTrimming(IntPtr trimmingOptions, out IntPtr trimmingSign)` | `()` | none | 1 | `int GetTrimming(IntPtr trimmingOptions, out IntPtr trimmingSign)` |
| 18 | GetLineSpacing | `int GetLineSpacing(out int lineSpacingMethod, out float lineSpacing, out float baseline)` | `()` | none | 1 | `int GetLineSpacing(out int lineSpacingMethod, out float lineSpacing, out float baseline)` |
| 19 | GetFontCollection | `int GetFontCollection(out IntPtr fontCollection)` | `()` | none | 1 | `int GetFontCollection(out IntPtr fontCollection)` |
| 20 | GetFontFamilyNameLength | `uint GetFontFamilyNameLength()` | `()` | none | 1 | `uint GetFontFamilyNameLength()` |
| 21 | GetFontFamilyName | `int GetFontFamilyName(IntPtr fontFamilyName, uint nameSize)` | `()` | none | 1 | `int GetFontFamilyName(IntPtr fontFamilyName, uint nameSize)` |
| 22 | GetFontWeight | `DWRITE_FONT_WEIGHT GetFontWeight()` | `()` | none | 1 | `DWRITE_FONT_WEIGHT GetFontWeight()` |
| 23 | GetFontStyle | `DWRITE_FONT_STYLE GetFontStyle()` | `()` | none | 1 | `DWRITE_FONT_STYLE GetFontStyle()` |
| 24 | GetFontStretch | `DWRITE_FONT_STRETCH GetFontStretch()` | `()` | none | 1 | `DWRITE_FONT_STRETCH GetFontStretch()` |
| 25 | GetFontSize | `float GetFontSize()` | `()` | none | 1 | `float GetFontSize()` |
| 26 | GetLocaleNameLength | `uint GetLocaleNameLength()` | `()` | none | 1 | `uint GetLocaleNameLength()` |
| 27 | GetLocaleName | `int GetLocaleName(IntPtr localeName, uint nameSize)` | `()` | none | 1 | `int GetLocaleName(IntPtr localeName, uint nameSize)` |

## IDWriteTextLayout (`53737037-6d14-410b-9bfe-0b182bb70961`), own slots

Implemented by DirectWrite. The merged interface is `IDWriteTextLayout : IDWriteTextFormat` (slots 3 to 27 above), with the Direct2D names, including the `_Layout` suffixes.

| Slot | Method | Direct2D | Imaging | Calls | Rule | Merged |
|---|---|---|---|---|---|---|
| 28 | SetMaxWidth | `int SetMaxWidth(float maxWidth)` | `int SetMaxWidth(float maxWidth)` | none | 3 (identical) | `int SetMaxWidth(float maxWidth)` |
| 29 | SetMaxHeight | `int SetMaxHeight(float maxHeight)` | `int SetMaxHeight(float maxHeight)` | none | 3 (identical) | `int SetMaxHeight(float maxHeight)` |
| 30 | SetFontCollection | `int SetFontCollection_Layout(IntPtr fontCollection, DWRITE_TEXT_RANGE textRange)` | `()` | none | 1 | `int SetFontCollection_Layout(IntPtr fontCollection, DWRITE_TEXT_RANGE textRange)` |
| 31 | SetFontFamilyName | `int SetFontFamilyName([MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName, DWRITE_TEXT_RANGE textRange)` | `int SetFontFamilyName(string fontFamilyName, DWriteTextRange textRange)` | imaging: `TextLayoutBuilder.cs:97` | 2 | `int SetFontFamilyName([MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName, DWRITE_TEXT_RANGE textRange)` |
| 32 | SetFontWeight | `int SetFontWeight_Layout(int fontWeight, DWRITE_TEXT_RANGE textRange)` | `int SetFontWeight(int fontWeight, DWriteTextRange textRange)` | imaging: `TextLayoutBuilder.cs:99` | 2, `_Layout` name | `int SetFontWeight_Layout(int fontWeight, DWRITE_TEXT_RANGE textRange)` |
| 33 | SetFontStyle | `int SetFontStyle_Layout(int fontStyle, DWRITE_TEXT_RANGE textRange)` | `int SetFontStyle(int fontStyle, DWriteTextRange textRange)` | imaging: `TextLayoutBuilder.cs:101` | 2, `_Layout` name | `int SetFontStyle_Layout(int fontStyle, DWRITE_TEXT_RANGE textRange)` |
| 34 | SetFontStretch | `int SetFontStretch_Layout(int fontStretch, DWRITE_TEXT_RANGE textRange)` | `int SetFontStretch(int fontStretch, DWriteTextRange textRange)` | none | 3 (identical) | `int SetFontStretch_Layout(int fontStretch, DWRITE_TEXT_RANGE textRange)` |
| 35 | SetFontSize | `int SetFontSize_Layout(float fontSize, DWRITE_TEXT_RANGE textRange)` | `int SetFontSize(float fontSize, DWriteTextRange textRange)` | imaging: `TextLayoutBuilder.cs:103` | 2, `_Layout` name | `int SetFontSize_Layout(float fontSize, DWRITE_TEXT_RANGE textRange)` |
| 36 | SetUnderline | `int SetUnderline(int hasUnderline, DWRITE_TEXT_RANGE textRange)` | `()` | Direct2D: `Direct2DDrawingContext.cs:708` | 1 | `int SetUnderline(int hasUnderline, DWRITE_TEXT_RANGE textRange)` |
| 37 | SetStrikethrough | `int SetStrikethrough(int hasStrikethrough, DWRITE_TEXT_RANGE textRange)` | `()` | none | 1 | `int SetStrikethrough(int hasStrikethrough, DWRITE_TEXT_RANGE textRange)` |
| 38 | SetDrawingEffect | `int SetDrawingEffect(IntPtr drawingEffect, DWRITE_TEXT_RANGE textRange)` | `int SetDrawingEffect(nint drawingEffect, DWriteTextRange textRange)` | none | 3 (identical) | `int SetDrawingEffect(IntPtr drawingEffect, DWRITE_TEXT_RANGE textRange)` |
| 39 | SetInlineObject | `int SetInlineObject(IntPtr inlineObject, DWRITE_TEXT_RANGE textRange)` | `()` | none | 1 | `int SetInlineObject(IntPtr inlineObject, DWRITE_TEXT_RANGE textRange)` |
| 40 | SetTypography | `int SetTypography(IntPtr typography, DWRITE_TEXT_RANGE textRange)` | `()` | none | 1 | `int SetTypography(IntPtr typography, DWRITE_TEXT_RANGE textRange)` |
| 41 | SetLocaleName | `int SetLocaleName_Layout([MarshalAs(UnmanagedType.LPWStr)] string localeName, DWRITE_TEXT_RANGE textRange)` | `()` | none | 1 | `int SetLocaleName_Layout([MarshalAs(UnmanagedType.LPWStr)] string localeName, DWRITE_TEXT_RANGE textRange)` |
| 42 | GetMaxWidth | `float GetMaxWidth()` | `()` | none | 1 | `float GetMaxWidth()` |
| 43 | GetMaxHeight | `float GetMaxHeight()` | `()` | none | 1 | `float GetMaxHeight()` |
| 44 | GetFontCollection | `int GetFontCollection_Layout(uint currentPosition, out IntPtr fontCollection, IntPtr textRange)` | `()` (`GetFontCollectionAt`) | none | 1 | `int GetFontCollection_Layout(uint currentPosition, out IntPtr fontCollection, IntPtr textRange)` |
| 45 | GetFontFamilyNameLength | `int GetFontFamilyNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange)` | `()` | none | 1 | `int GetFontFamilyNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange)` |
| 46 | GetFontFamilyName | `int GetFontFamilyName_Layout(uint currentPosition, IntPtr fontFamilyName, uint nameSize, IntPtr textRange)` | `()` | none | 1 | `int GetFontFamilyName_Layout(uint currentPosition, IntPtr fontFamilyName, uint nameSize, IntPtr textRange)` |
| 47 | GetFontWeight | `int GetFontWeight_Layout(uint currentPosition, out int fontWeight, IntPtr textRange)` | `()` | none | 1 | `int GetFontWeight_Layout(uint currentPosition, out int fontWeight, IntPtr textRange)` |
| 48 | GetFontStyle | `int GetFontStyle_Layout(uint currentPosition, out int fontStyle, IntPtr textRange)` | `()` | none | 1 | `int GetFontStyle_Layout(uint currentPosition, out int fontStyle, IntPtr textRange)` |
| 49 | GetFontStretch | `int GetFontStretch_Layout(uint currentPosition, out int fontStretch, IntPtr textRange)` | `()` | none | 1 | `int GetFontStretch_Layout(uint currentPosition, out int fontStretch, IntPtr textRange)` |
| 50 | GetFontSize | `int GetFontSize_Layout(uint currentPosition, out float fontSize, IntPtr textRange)` | `()` | none | 1 | `int GetFontSize_Layout(uint currentPosition, out float fontSize, IntPtr textRange)` |
| 51 | GetUnderline | `int GetUnderline(uint currentPosition, out int hasUnderline, IntPtr textRange)` | `()` | none | 1 | `int GetUnderline(uint currentPosition, out int hasUnderline, IntPtr textRange)` |
| 52 | GetStrikethrough | `int GetStrikethrough(uint currentPosition, out int hasStrikethrough, IntPtr textRange)` | `()` | none | 1 | `int GetStrikethrough(uint currentPosition, out int hasStrikethrough, IntPtr textRange)` |
| 53 | GetDrawingEffect | `int GetDrawingEffect(uint currentPosition, out IntPtr drawingEffect, IntPtr textRange)` | `()` | none | 1 | `int GetDrawingEffect(uint currentPosition, out IntPtr drawingEffect, IntPtr textRange)` |
| 54 | GetInlineObject | `int GetInlineObject(uint currentPosition, out IntPtr inlineObject, IntPtr textRange)` | `()` | none | 1 | `int GetInlineObject(uint currentPosition, out IntPtr inlineObject, IntPtr textRange)` |
| 55 | GetTypography | `int GetTypography(uint currentPosition, out IntPtr typography, IntPtr textRange)` | `()` | none | 1 | `int GetTypography(uint currentPosition, out IntPtr typography, IntPtr textRange)` |
| 56 | GetLocaleNameLength | `int GetLocaleNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange)` | `()` | none | 1 | `int GetLocaleNameLength_Layout(uint currentPosition, out uint nameLength, IntPtr textRange)` |
| 57 | GetLocaleName | `int GetLocaleName_Layout(uint currentPosition, IntPtr localeName, uint nameSize, IntPtr textRange)` | `()` | none | 1 | `int GetLocaleName_Layout(uint currentPosition, IntPtr localeName, uint nameSize, IntPtr textRange)` |
| 58 | Draw | `int Draw(IntPtr clientDrawingContext, IntPtr renderer, float originX, float originY)` | `int Draw(nint clientDrawingContext, IDWriteTextRenderer renderer, float originX, float originY)` | both: `DirectWriteShaper.cs:52`; `DirectWriteTextBackend.cs:139` | 4 (inbound; `DirectWriteTextBackend` converts) | `int Draw(IntPtr clientDrawingContext, IntPtr renderer, float originX, float originY)` |
| 59 | GetLineMetrics | `int GetLineMetrics(IntPtr lineMetrics, uint maxLineCount, out uint actualLineCount)` | `()` | Direct2D: `DirectWriteShaper.cs:46` | 1 | `int GetLineMetrics(IntPtr lineMetrics, uint maxLineCount, out uint actualLineCount)` |
| 60 | GetMetrics | `int GetMetrics(out DWRITE_TEXT_METRICS textMetrics)` | `int GetMetrics(out DWriteTextMetrics textMetrics)` | both: `DWriteTextMeasurer.cs:82`, `Direct2DDrawingContext.cs:749`; `DirectWriteTextBackend.cs:52` | 3 | `int GetMetrics(out DWRITE_TEXT_METRICS textMetrics)` |
| 61 | GetOverhangMetrics | `int GetOverhangMetrics(IntPtr overhangs)` | `()` | none | 1 | `int GetOverhangMetrics(IntPtr overhangs)` |
| 62 | GetClusterMetrics | `int GetClusterMetrics(IntPtr clusterMetrics, uint maxClusterCount, out uint actualClusterCount)` | `unsafe int GetClusterMetrics(DWriteClusterMetrics* clusterMetrics, uint maxClusterCount, out uint actualClusterCount)` | imaging: `DirectWriteTextBackend.cs:60`, `:65` | 2 | `unsafe int GetClusterMetrics(DWRITE_CLUSTER_METRICS* clusterMetrics, uint maxClusterCount, out uint actualClusterCount)` |
| 63 | DetermineMinWidth | `int DetermineMinWidth(out float minWidth)` | `()` | none | 1 | `int DetermineMinWidth(out float minWidth)` |
| 64 | HitTestPoint | `int HitTestPoint(float pointX, float pointY, out int isTrailingHit, out int isInside, IntPtr hitTestMetrics)` | `int HitTestPoint(float pointX, float pointY, out int isTrailingHit, out int isInside, out DWriteHitTestMetrics hitTestMetrics)` | both: `DWriteTextMeasurer.cs:131`; `DirectWriteTextBackend.cs:80` | 5 (`DWriteTextMeasurer` passes `out var`) | `int HitTestPoint(float pointX, float pointY, out int isTrailingHit, out int isInside, out DWRITE_HIT_TEST_METRICS hitTestMetrics)` |
| 65 | HitTestTextPosition | `int HitTestTextPosition(uint textPosition, int isTrailingHit, out float pointX, out float pointY, IntPtr hitTestMetrics)` | `int HitTestTextPosition(uint textPosition, int isTrailingHit, out float pointX, out float pointY, out DWriteHitTestMetrics hitTestMetrics)` | imaging: `DirectWriteTextBackend.cs:87` | 2 | `int HitTestTextPosition(uint textPosition, int isTrailingHit, out float pointX, out float pointY, out DWRITE_HIT_TEST_METRICS hitTestMetrics)` |
| 66 | HitTestTextRange | `int HitTestTextRange(uint textPosition, uint textLength, float originX, float originY, IntPtr hitTestMetrics, uint maxHitTestMetricsCount, out uint actualHitTestMetricsCount)` | `unsafe int HitTestTextRange(uint textPosition, uint textLength, float originX, float originY, DWriteHitTestMetrics* hitTestMetrics, uint maxHitTestMetricsCount, out uint actualHitTestMetricsCount)` | imaging: `DirectWriteTextBackend.cs:96`, `:101` | 2 | `unsafe int HitTestTextRange(uint textPosition, uint textLength, float originX, float originY, DWRITE_HIT_TEST_METRICS* hitTestMetrics, uint maxHitTestMetricsCount, out uint actualHitTestMetricsCount)` |

## IDWritePixelSnapping (`eaf3a2da-ecf4-4d24-b644-b34f6842024b`) and IDWriteTextRenderer (`ef8a8135-5cc6-45fe-8825-c5a0724eb819`)

Called by DirectWrite during `IDWriteTextLayout.Draw`. Implemented on both sides: `GlyphCapture` (`DirectWriteShaper.cs:144`) and `GlyphRasterizer` (`GlyphRasterizer.cs:17`). `IDWriteTextRenderer : IDWritePixelSnapping`. Rule 7 for every slot.

| Slot | Method | Direct2D | Imaging | Merged |
|---|---|---|---|---|
| 3 | IsPixelSnappingDisabled | `int IsPixelSnappingDisabled(IntPtr context, out int disabled)` | `int IsPixelSnappingDisabled(nint clientDrawingContext, out int isDisabled)` | `int IsPixelSnappingDisabled(IntPtr context, out int disabled)` |
| 4 | GetCurrentTransform | `int GetCurrentTransform(IntPtr context, out D2D1_MATRIX_3X2_F transform)` | `int GetCurrentTransform(nint clientDrawingContext, out DWriteMatrix transform)` | `int GetCurrentTransform(IntPtr context, out DWRITE_MATRIX transform)` (`GlyphCapture` adapts) |
| 5 | GetPixelsPerDip | `int GetPixelsPerDip(IntPtr context, out float pixelsPerDip)` | `int GetPixelsPerDip(nint clientDrawingContext, out float pixelsPerDip)` | `int GetPixelsPerDip(IntPtr context, out float pixelsPerDip)` |
| 6 | DrawGlyphRun | `int DrawGlyphRun(IntPtr context, float x, float y, int measuringMode, IntPtr run, IntPtr description, IntPtr effect)` | `int DrawGlyphRun(nint clientDrawingContext, float baselineOriginX, float baselineOriginY, int measuringMode, nint glyphRun, nint glyphRunDescription, nint clientDrawingEffect)` | `int DrawGlyphRun(IntPtr context, float x, float y, int measuringMode, IntPtr run, IntPtr description, IntPtr effect)` |
| 7 | DrawUnderline | `int DrawUnderline(IntPtr context, float x, float y, IntPtr underline, IntPtr effect)` | `int DrawUnderline(nint clientDrawingContext, float baselineOriginX, float baselineOriginY, nint underline, nint clientDrawingEffect)` | `int DrawUnderline(IntPtr context, float x, float y, IntPtr underline, IntPtr effect)` |
| 8 | DrawStrikethrough | `int DrawStrikethrough(IntPtr context, float x, float y, IntPtr strikethrough, IntPtr effect)` | `int DrawStrikethrough(nint clientDrawingContext, float baselineOriginX, float baselineOriginY, nint strikethrough, nint clientDrawingEffect)` | `int DrawStrikethrough(IntPtr context, float x, float y, IntPtr strikethrough, IntPtr effect)` |
| 9 | DrawInlineObject | `int DrawInlineObject(IntPtr context, float x, float y, IntPtr inlineObject, int sideways, int rightToLeft, IntPtr effect)` | `int DrawInlineObject(nint clientDrawingContext, float originX, float originY, nint inlineObject, int isSideways, int isRightToLeft, nint clientDrawingEffect)` | `int DrawInlineObject(IntPtr context, float x, float y, IntPtr inlineObject, int sideways, int rightToLeft, IntPtr effect)` |

## Imaging-only interfaces moved unchanged (not duplicated)

Checked against `dwrite.h`, moved to `Graphics/Direct2D/DWriteFontInterfaces.cs` with their own string-marshalling form:

- `IDWriteFontFamily` (`da20d8ef-812a-4c43-9802-62ec4abd7add`): 3 `GetFontCollection`, 4 `GetFontCount`, 5 `GetFont` (the `IDWriteFontList` base), 6 `GetFamilyNames`, 7 `GetFirstMatchingFont(weight, stretch, style, out font)`.
- `IDWriteLocalizedStrings` (`08256209-099a-4b34-b86d-c22b110e7771`): 3 `GetCount`, 4 `FindLocaleName`, 5 `GetLocaleNameLength`, 6 `GetLocaleName`, 7 `GetStringLength`, 8 `GetString`.
- `IDWriteGlyphRunAnalysis` (`7d97dbf7-e085-42d4-81e3-6a883bded118`): 3 `GetAlphaTextureBounds(textureType, out RECT)`, 4 `CreateAlphaTexture(textureType, in RECT, byte*, uint)`.

## Structs (field type and order against `dwrite.h`)

| Merged (Direct2D) | Imaging copy | `dwrite.h` fields | Same layout |
|---|---|---|---|
| `DWRITE_GLYPH_OFFSET` | `DWriteGlyphOffset` | FLOAT advanceOffset; FLOAT ascenderOffset | yes |
| `DWRITE_GLYPH_RUN` | `DWriteGlyphRun` | IDWriteFontFace* fontFace; FLOAT fontEmSize; UINT32 glyphCount; UINT16 const* glyphIndices; FLOAT const* glyphAdvances; DWRITE_GLYPH_OFFSET const* glyphOffsets; BOOL isSideways; UINT32 bidiLevel | yes (pointer fields against `nint`, 48 bytes on x64) |
| `DWRITE_TEXT_RANGE` | `DWriteTextRange` | UINT32 startPosition; UINT32 length | yes |
| `DWRITE_TEXT_METRICS` | `DWriteTextMetrics` | FLOAT left, top, width, widthIncludingTrailingWhitespace, height, layoutWidth, layoutHeight; UINT32 maxBidiReorderingDepth, lineCount | yes |
| `DWRITE_HIT_TEST_METRICS` | `DWriteHitTestMetrics` | UINT32 textPosition, length; FLOAT left, top, width, height; UINT32 bidiLevel; BOOL isText, isTrimmed | yes |
| `DWRITE_CLUSTER_METRICS` (new) | `DWriteClusterMetrics` | FLOAT width; UINT16 length; UINT16 holding five one-bit flags and 11 padding bits | yes |
| `DWRITE_MATRIX` (new) | `DWriteMatrix` | FLOAT m11, m12, m21, m22, dx, dy | yes; also the layout of `D2D1_MATRIX_3X2_F` |
| Core `RECT` | `Rect` | LONG left, top, right, bottom | yes |
