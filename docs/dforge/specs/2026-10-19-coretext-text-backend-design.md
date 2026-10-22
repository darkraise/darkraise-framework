# CoreText text backend for macOS (XP-11)

**Status:** draft for owner review (2026-10-19)

**Source:** framework closeout spec `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` section 11 (XP-11, size L) and register `docs/superpowers/registers/2026-10-18-framework-closeout.md` row 10; the original row is cross-platform register row 11 ("Optional: non-Windows text backend (CoreText first)"). Triage facts: `docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`, "Big items", "Row 11". This spec was drafted without owner questions; every open question was answered with the recommended option, and each such choice is listed in section 14.

**Execution strategy:** sequential. The phases form one chain: the parity oracle (phase 1) must exist before the macOS layout and pixel parity tests (phases 3 and 4) can judge anything, and the project skeleton (phase 2) comes before both. `tools/test.sh` also kills every darkraise process its run started, so two plans at once would break each other's runs.

**Size:** L, at the upper end. About 2,000 to 2,600 product lines (macOS project about 1,900 to 2,300, the core coverage helper about 250, the DirectWrite private-font seam about 200) and about 1,800 test lines, across roughly 30 files, plus three bundled font files, an oracle file, goldens, a CI leg and a package.

## 1. Goals and non-goals

Goals:

1. On macOS, a host can set `EngineOptions.Text` and `EngineOptions.Fonts` to CoreText implementations of `ITextBackend` and `IFontCatalog`, selected with one call that mirrors `UseWindowsImaging()`. Text layers then draw, hit-test and edit through the engine API on macOS, as they do on Windows.
2. The backend obeys the engine's text contract exactly where the contract is explicit (UTF-16 offsets, grapheme-cluster boundaries, layout space with its origin at the draw origin, straight RGBA at document depth, determinism, thread safety), and that contract is pinned by one shared test class run by every backend: the fake, DirectWrite and CoreText.
3. Layout parity with DirectWrite is measured, not assumed: both backends lay out the same bundled OFL font, DirectWrite's results are recorded on Windows as an oracle file, and the macOS leg compares CoreText against it with stated tolerances.
4. Rendering on macOS is deterministic across macOS releases for a given font file and CoreText shaping result, because the coverage comes from the engine's own analytic rasterizer, not from CoreGraphics.
5. The core stays portable with zero dependencies and no native import; Win32UI stays Windows-only; no third-party native library is used.
6. Everything macOS-specific is verified on hosted macOS CI and nowhere else claimed.

Non-goals:

- Linux. No Linux text backend is built here (section 11 says what a later FreeType-free path would be).
- An Image I/O (macOS) codec backend for JPEG, TIFF and GIF. `SystemCodecs` stays null on macOS; XP-10 (managed codecs) is the portable answer.
- Features DirectWrite's backend does not have today: tracking (`TrackingPerMille`), baseline shift, per-run colour, underline and strikethrough, colour (emoji) glyphs and bold simulation. Matching DirectWrite is the target, not exceeding it.
- Changing the DirectWrite backend's rendering. Its pixels, goldens and the `SystemFontDependent` adjudication stay as they are. The only Windows change is an internal, test-only private font collection (section 7.2).
- A public "register this font file" API for hosts on either platform (section 14, D-12).
- Re-pinning the Windows text goldens against the bundled font. This spec makes that possible; it is a follow-up row, not part of this work (section 13).
- The Imaging editor on macOS: `Darkraise.Imaging.Editor` depends on Win32UI and stays Windows-only. The macOS consumer is a headless host (rendering, export, scripted text edits through `TextEditSession`).

## 2. The seams being implemented

All in `src/Darkraise/Imaging/Text`:

- `ITextBackend.CreateLayout(TextContent, double ppi)` returns an `ITextLayout`. The backend must be safe to call from any thread; each layout is used from one thread at a time.
- `ITextLayout`: `Metrics` (layout-space bounds), `ClusterBoundaries()` (every grapheme-cluster boundary as a UTF-16 offset, 0 to length), `HitTestPoint`, `HitTestTextPosition` (caret x, y, height), `HitTestTextRange` (one rectangle per visual run), `Rasterize(in ContentRasterRequest)` and `RasterizeToBuffer(...)`. Layout space has its origin at the content's draw origin, before `Anchor` and `Transform`.
- `IFontCatalog.Resolve(family, weight, style)` returns `FontResolution(ResolvedFamily, IsSubstitute)`; `GetFamiliesAsync` lists the installed families.
- `TextParametricContent` creates a fresh layout for every `Rasterize`, `RasterizeToBuffer` and bounds call, so layout creation is on the hot path of every tile.
- `IParametricContent.Rasterize` must be deterministic: identical content, scale and region give identical pixels.

The DirectWrite reference (`src/Darkraise.Win32UI/Imaging`) fixes the behaviours the contract leaves implicit, and CoreText must reproduce them:

- Font size in layout units is `SizePt * ppi / 72`, so one layout unit is one document pixel.
- Point text never wraps: DirectWrite lays it out in a 1,000,000-unit box. Paragraph text wraps at `BoxSize.Width`; lines past `BoxSize.Height` are still laid out.
- `LineHeightFactor` sets uniform line spacing `size * factor` with the baseline at 80 percent of the line box.
- Justify justifies every line but the last of each paragraph.
- Glyphs are positioned at `Anchor + layout point`; at a scale other than 1 or a non-identity `Transform`, the device transform is `Scale(scale) * Transform`.
- Coverage is accumulated per glyph run, modulated by the base colour's alpha and composited with integer source-over; the output is the base colour wherever coverage is non-zero and transparent elsewhere, with 16-bit targets taking each 8-bit sample times 257.
- A run whose ink misses the requested region is skipped before any rasterizing.

## 3. Approaches considered

Three layout-and-raster designs were compared.

**A. CoreText for fonts, shaping and line breaking; the engine rasterizes the outlines (recommended).** CoreText resolves fonts, shapes text (kerning, ligatures, combining marks, bidi, font fallback) and suggests line breaks through `CTTypesetter`. The backend stacks and aligns the lines itself, using DirectWrite's rules from section 2. Glyph outlines come from `CTFontCreatePathForGlyph` and are filled by the core's analytic scanline rasterizer through a new public helper (section 6). Pixels then depend only on the font file and the shaping result, not on CoreGraphics' anti-aliasing, which Apple changes between releases; the rasterizer is the same managed code on every OS, and a later Linux backend can reuse it.

**B. `CTFramesetter` frames drawn into a `CGBitmapContext`.** This is the least layout code, but it has three problems. A frame stops filling when its path is full, so paragraph overflow lines would vanish, while DirectWrite keeps them. CoreText's own baseline placement for a fixed line height differs from DirectWrite's 80-percent rule. And CoreGraphics anti-aliasing (font smoothing and dilation) changes with macOS releases, so goldens would break on runner image updates, the same failure mode that already forces `SystemFontDependent` on Windows.

**C. A managed OpenType engine, with CoreText used only to find font files.** This is the Linux-capable design, but shaping (GSUB, GPOS, complex scripts) is XL work on its own and would make this spec the Linux spec.

A is chosen. It keeps CoreText for the hard, script-aware parts and gives the deterministic pixels the engine's cache and goldens need.

## 4. Project, target framework, packaging and selection

### 4.1 Project

A new project `src/Darkraise.MacOS/Darkraise.MacOS.csproj` (namespace root `Darkraise.MacOS`, imaging types in `Darkraise.MacOS.Imaging`) references only `Darkraise`. It is named for the platform rather than for CoreText so that a later macOS backend (for example an Image I/O codec backend) has a home, the way Win32UI hosts all of the Windows backends.

- **Target framework: plain `net10.0`**, with `[SupportedOSPlatform("macos")]` on every type that touches native code, and `LibraryImport` against the system frameworks by absolute path: `/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation`, `.../CoreText.framework/CoreText` and `.../CoreGraphics.framework/CoreGraphics`. This is the same convention the .NET runtime uses for its own macOS interop (`Interop.Libraries.CoreFoundationLibrary`). Since macOS 11 these files are not on disk, but `dlopen` resolves the paths against the dyld shared cache.
- The attribute goes on types, not on the assembly. An assembly-level attribute would make the pure managed parts (font matching, line stacking) macOS-only to the platform analyzer (CA1416), so their tests could not run on Windows.
- `net10.0-macos` was rejected: it needs the macOS workload on every build machine and CI leg, brings in Microsoft's macOS bindings, and whether it builds on Windows at all is Unknown. Plain `net10.0` builds in the normal Windows solution build, so the code is at least compiled on every push.
- Settings like the other engine projects: `Nullable`, `ImplicitUsings`, `LangVersion latest`, `AllowUnsafeBlocks` (CGPath element pointers), `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`, `GenerateDocumentationFile`. `InternalsVisibleTo Darkraise.MacOS.Tests`.
- Added to `Darkraise Framework.slnx`.

### 4.2 Packaging

`IsPackable` true; the package is `Darkraise.MacOS`, version from `Directory.Build.props`, with a `README.md`. `publish.yml` adds it to the pack list. It carries no native asset and no runtime identifier: it calls only frameworks macOS ships.

### 4.3 How a host selects it

```csharp
namespace Darkraise.MacOS.Imaging;

[SupportedOSPlatform("macos")]
public static class MacOSImaging
{
    public static ITextBackend Text { get; }   // process-wide, lazy
    public static IFontCatalog Fonts { get; }  // process-wide, lazy

    /// Fills Text and Fonts where the host left them null; SystemCodecs is untouched.
    public static EngineOptions UseMacOSImaging(this EngineOptions options);
}
```

`UseMacOSImaging()` throws `PlatformNotSupportedException` when `OperatingSystem.IsMacOS()` is false. The assembly loads on any OS, so without this check a mistaken call would fail later with a `DllNotFoundException` deep in the first layout. A cross-platform host writes:

```csharp
var options = new EngineOptions();
if (OperatingSystem.IsWindows()) options = options.UseWindowsImaging();
else if (OperatingSystem.IsMacOS()) options = options.UseMacOSImaging();
```

The analyzer enforces the guard, because the method carries `[SupportedOSPlatform("macos")]`.

## 5. The macOS backend

### 5.1 Files

| File | Responsibility |
|---|---|
| `Interop/CoreFoundation.cs` | `CFRelease`, `CFRetain`, CFString, CFArray, CFDictionary, CFNumber and CFAttributedString calls; constant lookup through `NativeLibrary.GetExport` (for example `kCTFontAttributeName`, which is an exported `CFStringRef` global) |
| `Interop/CoreText.cs` | CTFont, CTFontDescriptor, CTFontCollection, CTFontManager, CTTypesetter, CTLine and CTRun calls |
| `Interop/CoreGraphics.cs` | `CGPathApply`, `CGPathRelease`, the `CGPathElement` and `CGPoint` structs |
| `Interop/CFHandle.cs` | `SafeHandle` that calls `CFRelease`; an internal live-handle counter for the leak test |
| `Imaging/MacOSImaging.cs` | Selection (section 4.3) |
| `Imaging/CoreTextFontCatalog.cs` | `IFontCatalog` (section 5.4) |
| `Imaging/CoreTextTextBackend.cs` | `ITextBackend` and the `ITextLayout` implementation |
| `Imaging/Text/FontResolver.cs` | Family canonicalisation, face lookup and the font cache shared by catalog and backend |
| `Imaging/Text/FontMatcher.cs` | Pure managed weight and style matching over face descriptions |
| `Imaging/Text/LayoutBuilder.cs` | Attributed string, typesetter, line breaking, measured lines |
| `Imaging/Text/LineStack.cs` | Pure managed line positioning, alignment, metrics and hit-test arithmetic over measured lines |
| `Imaging/Text/GlyphOutlines.cs` | `CGPath` to `OutlineCommand` conversion and the process-wide outline cache |

### 5.2 CoreFoundation memory

- CoreFoundation's ownership rule is encoded in the interop signatures: a function whose name contains Create or Copy returns a `CFHandle` (owned, released on dispose); a Get function returns a plain `nint` (borrowed, never released).
- A layout owns its typesetter and line handles and releases them in `Dispose`; `SafeHandle` finalization catches a layout that is never disposed.
- An internal counter of live `CFHandle`s lets a test prove that a create, rasterize and dispose loop returns to its starting count.

### 5.3 Fonts and font matching

- **Family canonicalisation.** A requested family name is matched case-insensitively against the catalog's family list, as DirectWrite's `FindFamilyName` does, and the canonical spelling is used from then on.
- **Faces of a family** come from `CTFontDescriptorCreateMatchingFontDescriptors` on a descriptor carrying `kCTFontFamilyNameAttribute`. For each face the resolver reads `usWeightClass` and the italic and oblique bits from the font's `OS/2` table (`CTFontCopyTable`), the same values DirectWrite matches on.
- **`FontMatcher`** applies the CSS Fonts level 4 matching rules: style first (italic, then oblique, then normal, in the order the request implies), then weight. A request between 400 and 500 tries ascending weights up to 500 first, then descending, then ascending above 500. A request below 400 tries descending first, a request above 500 ascending first. Ties break by the PostScript name, ordinal, so the choice is deterministic. It is pure managed code over face descriptions, so its tests run on Windows.
- **Synthetic oblique.** When italic or oblique is requested and the matched face is upright, the outlines are skewed. The angle is taken from DirectWrite's oblique simulation, measured in phase 1 from the oracle's ink bounds; until then the value is Unknown. No bold simulation (a non-goal).
- **Missing family.** The substitute is `Helvetica`, which every macOS release ships, with `IsSubstitute` true. If Helvetica is absent, the first family in the list is used; if the list is empty, the result is `Helvetica` with `IsSubstitute` true and layout falls back to CoreText's own default. This mirrors `WindowsFontCatalog`, whose substitute is Segoe UI. Documents authored on Windows in Segoe UI therefore lay out in Helvetica on macOS and report a substitute, exactly as a missing font does on Windows.
- **Agreement.** The catalog and the backend share one `FontResolver`, so the family a picker shows is the family the layout uses (the contract `EngineFontCatalogPort` relies on).
- **Caching.** `CTFont` objects are thread-safe to share (Apple, Core Text Overview, multicore considerations), so resolved descriptors and sized fonts are cached process-wide, keyed by family, weight, style and size. Layout objects (`CTTypesetter`, `CTLine`, `CTRun`) are not thread-safe and never leave the layout that made them, which matches the engine's "one layout, one thread" rule.

### 5.4 Font catalog

- `GetFamiliesAsync` runs on `Task.Run`. It enumerates `CTFontCollectionCreateFromAvailableFonts`, reads each descriptor's non-localized `kCTFontFamilyNameAttribute` (`CTFontDescriptorCopyAttribute`, not the localized variant) and drops names starting with "." (Apple's hidden system families, which Apple says not to use by name). The result is distinct, ordinal. The cancellation token is checked before and during the walk.
- `CTFontManagerCopyAvailableFontFamilyNames` was rejected because whether it returns localized names in a non-English user locale is Unknown, and DirectWrite's catalog returns en-us names. A document must store the same family string on both platforms.
- The list is computed once per process and cached. A font installed later appears after a restart, as with DirectWrite's system collection snapshot.

### 5.5 Layout

1. **Attributed string.** The text goes into a `CFMutableAttributedString`. The base style and each `StyleRun` override (family, weight, style, size) set `kCTFontAttributeName` over their ranges with the resolved `CTFont`. Overrides DirectWrite ignores (colour, tracking, baseline shift) are ignored here too.
2. **Hard breaks** split paragraphs at `\r\n`, `\n`, `\r`, U+0085, U+2028 and U+2029, the set DirectWrite treats as line breaks. A position inside `\r\n` belongs to the line it ends.
3. **Line breaking.** Paragraph text calls `CTTypesetterSuggestLineBreak(typesetter, start, BoxSize.Width)` within each paragraph; point text uses each hard-break segment as one line. Each line becomes a `CTLine` from `CTTypesetterCreateLine`. Lines beyond `BoxSize.Height` are kept.
4. **Measured line.** For each line the builder reads the typographic bounds (`CTLineGetTypographicBounds`: ascent, descent, leading), the trailing whitespace width (`CTLineGetTrailingWhitespaceWidth`) and its string range, into a managed `MeasuredLine`.
5. **`LineStack`** (managed) positions the lines:
   - Default spacing: the line box height and baseline offset follow DirectWrite's default line spacing for the largest font on the line. The exact formula (in particular where the line gap goes) is Unknown today; phase 1 pins it from the oracle, and phase 3 implements the pinned formula.
   - Uniform spacing: height `size * factor`, baseline at 80 percent of it.
   - Alignment: the line's width excludes trailing whitespace. Left is offset 0, center `(W - w) / 2`, right `W - w`, where `W` is `BoxSize.Width` for paragraph text and 1,000,000 for point text, as DirectWrite does.
   - Justify: `CTLineCreateJustifiedLine(line, 1.0, W)` for every line but the last of each paragraph.
   - `Metrics` is (minimum line offset, 0, maximum line width without trailing whitespace, total height), the shape of `DWRITE_TEXT_METRICS`.
6. **Clusters.** `ClusterBoundaries()` uses .NET's `StringInfo` text-element enumeration (Unicode extended grapheme clusters), which is the contract's definition and what the fake backend uses. CoreText's caret positions are snapped to these boundaries, so every caret the layout reports is a boundary it also lists.
7. **Hit testing:**
   - `HitTestPoint`: pick the line by y (clamped to the first and last line), then call `CTLineGetStringIndexForPosition` at `x - lineOffset`. The result is clamped to the line's range without its hard break and snapped to the nearest cluster boundary.
   - `HitTestTextPosition`: the caret x is the line offset plus the primary offset from `CTLineGetOffsetForStringIndex`; y is the line top and height is the line box height.
   - `HitTestTextRange`: for each line, one rectangle per `CTRun` intersecting the range, spanning the minimum and maximum offsets of the intersection's ends. This is one rectangle per visual run, correct for right-to-left runs too.

### 5.6 Rasterization

- For each line and each `CTRun`, the backend reads the run's actual font from the run attributes (which includes the fallback font CoreText chose), the glyphs (`CTRunGetGlyphs`) and their positions (`CTRunGetPositions`, relative to the line origin).
- **Culling.** A run whose ink bounds (`CTFontGetBoundingRectsForGlyphs`, transformed to device space) miss the region is skipped before any outline work, as DirectWrite skips runs.
- **Outlines.** `GlyphOutlines` converts `CTFontCreatePathForGlyph` paths with `CGPathApply` and an `[UnmanagedCallersOnly]` callback into `OutlineCommand` arrays. It flips y from CoreText's y-up space into layout space. Outlines are extracted once per (font, glyph) at 1,000 units and scaled, since CoreText outlines are unhinted and scale linearly. They live in a process-wide cache that is cleared when it passes 4,096 entries. Phase 4 measures whether that bound is right.
- **Coverage.** Each run's glyphs become one `GlyphCoverage` run (section 6): nonzero union of the run's outlines, then integer source-over into the accumulator, modulated by the base colour's alpha. The device transform is `Scale(scale) * Transform`, applied to `Anchor + line origin + glyph position + outline point`, with the synthetic oblique skew applied first when it is needed.
- **Output** goes through `GlyphCoverage.WriteTo` into the `SurfaceWriter` tiles or the dense buffer. Both paths share one accumulation, so they are byte-identical by construction.
- **Glyphs with no outline** (bitmap colour glyphs such as Apple Color Emoji) keep their advance in the layout and draw no ink. DirectWrite draws a monochrome outline for COLR emoji, so emoji ink differs between the platforms; this is accepted and documented (section 12).
- **Cancellation.** The token is checked before each run.
- **Errors.** A CoreText function that returns null where an object is required throws `InvalidOperationException` naming the function. Layout creation fails loudly, as DirectWrite's `ThrowExceptionForHR` does. The engine's "no text backend" refusal (XP-35-2) is not touched.

## 6. Core addition: `GlyphCoverage`

The core's analytic rasterizer (`Imaging/Vector/ScanlineRasterizer`) is internal. The macOS project cannot reach it, and core grants internals only to test assemblies. A small public helper is therefore added to `src/Darkraise/Imaging/Text`:

```csharp
public enum OutlineVerb : byte { MoveTo, LineTo, QuadTo, CubicTo, Close }

/// One outline command in layout units; P2 and P3 are unused by verbs that need fewer points.
public readonly record struct OutlineCommand(OutlineVerb Verb, PointD P1, PointD P2, PointD P3);

/// Accumulates anti-aliased glyph coverage for one device region and writes it as straight colour.
public sealed class GlyphCoverage
{
    public GlyphCoverage(RectI region);
    public RectI Region { get; }
    public void BeginRun();
    public void AddOutline(ReadOnlySpan<OutlineCommand> outline, in Matrix3x2D toDevice);
    public void EndRun(byte alpha);   // nonzero fill of the run, then integer source-over
    public void WriteTo(SurfaceWriter target, ColorRgba color);
    public void WriteTo(Span<byte> dest, TileFormat format, ColorRgba color);
}
```

- Curves are flattened with the same tessellation rule as `GeometryFlattener`, and edges are filled by `ScanlineRasterizer` (nonzero).
- Source-over, alpha modulation and the 8-bit and 16-bit write-out repeat `GlyphRasterizer`'s integer formulas exactly. DirectWrite and CoreText then differ only in coverage, not in compositing.
- It is pure managed code with no native import, so `CorePortabilityTests` stays green, and its tests run on all three operating systems.
- It also makes the DirectWrite backend's private write-out code redundant. Moving DirectWrite onto it is deliberately not part of this spec (it would put Windows golden risk into a macOS spec) and is a follow-up row (section 13).

## 7. Parity with DirectWrite

### 7.1 Why parity needs a bundled font

The two platforms share no system font of the same version: Segoe UI exists only on Windows, and Arial's versions differ between Windows and macOS. Parity is therefore judged on a font file both backends load:

- **Font:** Noto Sans Regular, Bold and Italic as static TTFs, from `notofonts/latin-greek-cyrillic`. The license is SIL OFL 1.1, "Copyright 2022 The Noto Project Authors", and no Reserved Font Name is declared. The three files (about 1.5 MB) go unmodified to `tests/assets/verification/fonts/`.
  - They are stored in plain git, not LFS, because the portable CI checks out without LFS.
  - They get `-text` in `.gitattributes` and a `register.json` entry (`storage: git`, `gate: commit`).
  - `THIRD-PARTY-NOTICES.md` gets the OFL text. The fonts are test assets only and are never packed.
- Noto follows Google Fonts' vertical-metrics policy (the `hhea`, typo and win metrics agree), which removes the usual DirectWrite versus CoreText disagreement over which ascent and descent to use.

### 7.2 Loading the bundled font on each side

- **Windows (test-only).** The DirectWrite backend gains an internal constructor taking font file paths. It builds a private collection through `IDWriteFactory::CreateFontFileReference`, `IDWriteFactory3::CreateFontSetBuilder`, `IDWriteFontSetBuilder1::AddFontFile` (Windows 10 build 14393 or later) and `IDWriteFactory3::CreateFontCollectionFromFontSet`, and `TextLayoutBuilder` passes that collection to `CreateTextFormat` instead of null. The public constructor and behaviour are unchanged. About 200 lines of interop and seam in Win32UI; `WindowsImagingAssemblyTests` is unaffected (still `dwrite`).
- **macOS (test-only).** An internal helper registers the files for the process with `CTFontManagerRegisterFontsForURL(url, kCTFontManagerScopeProcess, ...)`. The test project calls it from a module initializer, before the catalog caches its family list. Whether that function is deprecated in the current SDK is Unknown; phase 2 checks it, and `CTFontManagerRegisterFontURLs` is the fallback.

### 7.3 Fixtures and the oracle

`tests/Darkraise.Imaging.Testing/TextParityFixtures.cs` defines the shared fixtures, all in Noto Sans at 96 ppi:

| Id | Content | Pins |
|---|---|---|
| point-48 | "Hǵ Å", 48 pt, left | ink above the cap line, the existing golden's text |
| para-justify | "The quick brown fox jumps over the lazy dog near the calm riverbank.", 18 pt, justify, factor 1.3, box 240 | wrapping, justify, uniform spacing |
| para-default | same text, left, no factor | default line box formula |
| para-center, para-right | same text, center and right | alignment offsets |
| breaks | "One\nTwo\r\nThree", 24 pt point | hard breaks, CRLF caret rules |
| runs | "Regular Bold Italic Big", overrides weight 700, italic, 32 pt on ranges | run fonts and mixed line heights |
| kerning | "AVATAR Wa To", 36 pt | GPOS kerning applied by both |
| marks | "é ä ñ", 36 pt | combining clusters |
| ligature | "office fit flow", 36 pt | ligature clusters (known divergence, below) |
| transform | point-48 with a 15 degree rotation, rendered at scales 1.0 and 0.5 | device transform |
| fallback | "Noto 漢字 שלום", 24 pt | fallback runs (metrics excluded, below) |

The oracle is `tests/assets/verification/text-parity/oracle.json`:

- **Header:** schema version, the DirectWrite DLL version, the Windows build and the SHA-256 of each font file.
- **Per fixture:** `Metrics`, `ClusterBoundaries`, line start offsets, `HitTestTextPosition` at every boundary, `HitTestPoint` at each cluster's midpoint and at points beyond each line's ends, and `HitTestTextRange` over three ranges per fixture.
- **Pixels:** 8-bit and 16-bit DirectWrite renders under `golden/text-parity/<id>-{8,16}.png`.

A Windows test in `Darkraise.Win32UI.Tests` (`TextParityOracleTests`) recomputes the oracle from DirectWrite and compares it with the checked-in file (coordinates within 0.01 px, offsets exact). With `DARKRAISE_TEXT_ORACLE=write` it rewrites the file and the PNGs instead. An oracle change is therefore always a reviewed diff. The test carries no `SystemFontDependent` trait, because the font is bundled. If the hosted Windows runner still disagrees, the trait is added with the measured deltas recorded, by the same rule as the existing goldens.

### 7.4 How parity is judged

Layout parity is judged on glyph metrics and hit-test geometry, not pixels. Both backends shape the same font file with kerning on, in DirectWrite's natural (unrounded) measuring mode, so differences should come only from float rounding and the line-box formula.

| Measure | Rule (starting value) |
|---|---|
| Line start offsets | exact |
| `ClusterBoundaries` | exact, except the ligature fixture, where CoreText's set must contain DirectWrite's (DirectWrite may report a ligature as one cluster, while the contract and CoreText use grapheme clusters) |
| `HitTestPoint` results | exact index, except where the ligature exception applies |
| `Metrics` x and width | within 0.5 px plus 0.5 percent of the value |
| `Metrics` y and height, caret y and height | within 0.5 px per line |
| Caret x | within 0.5 px |
| `HitTestTextRange` | same rectangle count; each edge within 0.5 px |
| Fallback fixture | line starts and clusters only: the fallback fonts differ by OS (for example PingFang on macOS, Yu Gothic on Windows) |

Pixel parity is judged on the alpha channel against the DirectWrite PNGs. Colour channels are checked structurally and exactly: the base colour wherever alpha is non-zero, zero elsewhere. Per-channel maximum delta is not used, because two anti-aliasers legitimately disagree on edge pixels.

| Measure | Rule (starting value) |
|---|---|
| Ink IoU at 50 percent coverage (`ImageCompare.CompareMasks`) | at least 0.90 |
| Mean absolute alpha error | at most 0.04 of full scale |
| Ink mass (sum of alpha) | within 5 percent |
| Ink bounding box | each edge within 1 px |

These become rows `text-parity/layout` and `text-parity/pixels` in `tolerances.json`, under a new `ReferenceBasis.DirectWrite` value with `decisionRef` "XP-11-parity".

**Calibration rule.** The starting values are proposals. Phase 4 records the values measured on the first green macOS run. Where the measurements are better, each tolerance is tightened to the measured value plus a margin of 25 percent of that value (at least 0.1 px for distances and 0.01 for ratios). Where a measurement is worse than its starting value, the plan stops and brings it to the owner with the measurements; a tolerance is never loosened silently.

### 7.5 macOS self goldens

The CoreText render of each fixture is also pinned as a macOS golden: `golden/text-coretext/<id>-{8,16}.png`, row `text/coretext-render`, basis self, 2 and 514 maximum delta (the DirectWrite rows' values). Because the font is bundled and the rasterizer is managed, these goldens should survive macOS image updates; a failure means CoreText's shaping changed and goes to adjudication, never to a re-pin.

CI cannot commit, so a missing golden on CI fails the test instead of bootstrapping it. The job uploads its renders as an artifact, and the plan downloads it with `gh run download` and commits it after looking at the PNGs.

## 8. Tests

### 8.1 Shared backend contract

`tests/Shared/Text/TextBackendContractTests.cs` is an abstract xUnit class linked by `<Compile Include>` into `Darkraise.Tests` (fake backend), `Darkraise.Win32UI.Tests` (DirectWrite, Segoe UI; every check is self-referential, so no `SystemFontDependent` trait) and `Darkraise.MacOS.Tests` (CoreText, Noto Sans). A linked file was chosen over a new xUnit-dependent library because `Darkraise.Imaging.Testing` must stay free of xUnit: darkfoto's AOT-published `dfverify` references it. Each subclass supplies the backend and a family. The checks:

- Empty text gives the boundaries `[0]`; boundaries are strictly increasing and run from 0 to the length.
- Every `HitTestPoint` result is a member of `ClusterBoundaries`.
- A caret round-trips: `HitTestPoint` at the caret's own x and mid-y returns the position.
- Moving one boundary across a combining sequence moves one cluster.
- A point beyond a line's end returns that line's end, never the position after its hard break.
- `HitTestTextRange` over a two-line selection gives at least two rectangles; over an empty range it gives none.
- `Metrics` plus `Anchor` contains every ink pixel at scale 1 and identity transform.
- Rendering twice gives the same hash.
- Tile-by-tile `Rasterize` equals one `RasterizeToBuffer` over the union, byte for byte.
- The 16-bit output equals the 8-bit output times 257.
- A translation moves the ink by exactly the translation.
- A cancelled token throws `OperationCanceledException`.
- Every member throws `ObjectDisposedException` after `Dispose`, `Rasterize(in ContentRasterRequest)` included (for DirectWrite this covers XP-118-m1, unless the closeout plans have already closed it).
- Eight threads creating and rendering layouts give the same hashes as one thread.

### 8.2 `Darkraise.Tests` (portable, all three operating systems)

- `GlyphCoverageTests`: the analytic coverage of an axis-aligned square and a half-pixel-offset square is exact; two overlapping outlines in one run union under nonzero; two runs composite with integer source-over; alpha modulation; the 8-bit and 16-bit write-outs; the tile and buffer paths are byte-identical; a quadratic and a cubic glyph shape match a polygon reference within 1/255.
- `FakeTextBackend` runs the shared contract.
- `CorePortabilityTests` unchanged (still green).

### 8.3 `Darkraise.Win32UI.Tests`

- DirectWrite runs the shared contract.
- `TextParityOracleTests` (section 7.3), including a test that the private collection resolves "Noto Sans" and that the public constructor still uses the system collection.

### 8.4 `Darkraise.MacOS.Tests` (new, `net10.0`, Microsoft Testing Platform executable)

Tests that call native code carry `[Trait("Category", "MacOSNative")]`; the rest are managed and also run on Windows.

| Class | Native | Pins |
|---|---|---|
| `MacOSAssemblyTests` | no | every `DllImport` path starts with `/System/Library/Frameworks/` and names CoreFoundation, CoreText or CoreGraphics; asserts CoreText is found, so the check is not vacuous |
| `MacOSImagingTests` | both | fills only nulls, keeps a host's own backends, returns the process-wide instances; throws `PlatformNotSupportedException` off macOS (that case runs on Windows and Linux) |
| `FontMatcherTests` | no | CSS weight order for requests below 400, 400 to 500 and above 500; style fallback; deterministic tie-breaks |
| `LineStackTests` | no | alignment offsets, the 1,000,000 point-text width, justify skipping last lines, uniform spacing at 80 percent, overflow lines kept, trailing whitespace excluded, hit clamping at hard breaks |
| `CoreTextFontCatalogTests` | yes | Helvetica resolves as itself; case-insensitive input returns the canonical name; a missing family substitutes Helvetica; Segoe UI substitutes; families are non-empty, contain no "."-prefixed names and contain Helvetica and Noto Sans; a pre-cancelled token throws; catalog and layout agree on the substitute |
| `CoreTextContractTests` | yes | the shared contract |
| `CoreTextParityTests` | yes | section 7.4 against the oracle |
| `CoreTextRenderTests` | yes | section 7.5 goldens; fallback text has advance and ink in a font other than the requested one; an emoji keeps its advance |
| `CoreTextLifetimeTests` | yes | 1,000 create, rasterize and dispose loops return the live `CFHandle` count to its start; abandoned layouts are released after `GC.Collect` and finalizers |
| `CoreTextEngineTests` | yes | an `EngineRuntime` with `UseMacOSImaging()` creates a document with a text layer, composites it, saves a `.dfp`, reopens it and composites the same hash; a `TextEditSession` inserts text and steps the caret across a combining sequence by one cluster |

`tools/test.sh` gains `--project macos`, which on Windows runs this suite with `Category=MacOSNative` excluded; `all` includes it. That gives the owner local feedback on the managed half. The native half runs only on macOS CI.

## 9. CI

`portable-tests.yml`, on the existing `macos-latest` leg (now macOS 26 on arm64, per the runner-images notes), after the core tests:

1. A `sw_vers` step, so every run records the macOS build its results came from.
2. Build `tests/Darkraise.MacOS.Tests/Darkraise.MacOS.Tests.csproj -c Release`.
3. Run its dll with `--no-ansi --report-trx` and `--minimum-expected-tests` set to the count phase 5 records (phases 2 to 4 use the count each phase ends with), with the timeout the closeout's XP-21-1 adds to this workflow.
4. On failure, upload the TRX and the renders directory.

The Ubuntu leg does not run the macOS suite. The Windows jobs build the new projects through the solution build, so a compile break is caught on every push.

**Pushes.** Commits are local and the owner pushes (`CLAUDE.md`), but macOS verification exists only on a pushed `feat/**` branch (`ci.yml` triggers on `feat/**` and calls the portable workflow). The plan therefore asks the owner, at the start of execution, for standing permission to push the feature branch `feat/coretext-text-backend` (never `master`) with `ALLOW_PUSH=1` at each macOS checkpoint, and reads results with `gh run watch` and `gh run download`. Without that permission, each checkpoint becomes a stop where the owner pushes by hand.

## 10. Phases

| Phase | Contents | Verified on |
|---|---|---|
| 0. Foundation | `GlyphCoverage` and `OutlineCommand` in core with `GlyphCoverageTests`; the shared contract file, run by the fake and DirectWrite (a finding in the fake is fixed test-first; a finding that would change DirectWrite behaviour goes to the owner before any fix, see risk 2); `ReferenceBasis.DirectWrite` | Windows locally; all three operating systems on CI |
| 1. Oracle | bundled Noto Sans with its notices and register entry; the DirectWrite private collection seam; `TextParityFixtures`; `TextParityOracleTests`; the generated `oracle.json` and PNGs committed after inspection; the default line-box formula and the oblique angle recorded from the oracle | Windows locally |
| 2. Skeleton | the `Darkraise.MacOS` project, the interop layer, `CFHandle`, `MacOSImaging`, `FontResolver`, `FontMatcher`, `CoreTextFontCatalog`; the `Darkraise.MacOS.Tests` project, `tools/test.sh --project macos`, the CI steps; catalog, matcher and assembly tests | managed half locally; first macOS checkpoint push |
| 3. Layout | `LayoutBuilder`, `LineStack`, clusters and hit testing; the non-pixel half of the contract; `CoreTextParityTests` layout rows | macOS checkpoint push |
| 4. Raster | `GlyphOutlines` and its cache, `Rasterize` and `RasterizeToBuffer`; the pixel half of the contract; pixel parity; macOS goldens committed from the CI artifact; tolerance calibration recorded | macOS checkpoint push |
| 5. Integration and package | lifetime, concurrency and engine tests; the expected test count; packaging in `publish.yml`; package README; `CLAUDE.md` (principle 1a, architecture, tests and build commands); closeout register row 10 and cross-platform row 11 closed | macOS checkpoint push; Windows suites locally |

Each phase ends with a local commit on the branch. Phases 2 to 5 end with a green macOS run on the pushed branch.

## 11. Linux

Out of scope here. On Linux nothing changes: `EngineOptions.Text` stays null, text layers load and save unchanged and draw transparent, and editing refuses with the engine's existing exception.

A later Linux backend has to be FreeType-free, because FreeType, HarfBuzz and fontconfig are third-party native libraries, which principle 1a forbids. Its shape would be:

- managed OpenType parsing: `cmap`, `hmtx`, `glyf`, `CFF` and `CFF2`, `kern`, `GPOS` pair adjustment, and `GSUB` ligatures;
- managed font discovery over the XDG font directories;
- `StringInfo` clusters;
- the same `GlyphCoverage` rasterizer, the same shared contract and the same parity oracle, all built here and reusable.

Complex-script shaping (Arabic joining, Indic reordering, Thai line breaking) is what makes that its own XL spec; a Latin, Greek and Cyrillic first cut would be about L. It is recorded as a follow-up row, not committed to.

## 12. Risks

Retired by design:

- Golden instability across macOS releases: the font is bundled and the rasterizer is managed.
- Overflow lines dropped by frames: lines are built from `CTTypesetter`, not `CTFramesetter`.
- CoreFoundation leaks: ownership is encoded in the interop signatures, and a counter is tested.
- Catalog and layout disagreeing: one shared resolver.

Not retired:

1. **Line-box formula.** DirectWrite's default line spacing (where the line gap goes, and how mixed font sizes on one line combine) is Unknown until phase 1 measures it. If CoreText's typographic bounds cannot reproduce it within 0.5 px, the tolerance comes to the owner.
2. **Ligature and cluster semantics.** DirectWrite may report a ligature as one cluster where the contract says grapheme clusters. The ligature fixture tolerates a superset. If DirectWrite also differs on marks or other fixtures, the shared contract may expose a DirectWrite contract violation that needs its own decision.
3. **Analytic coverage versus DirectWrite anti-aliasing.** The pixel starting values (IoU 0.90, mean error 0.04) are estimates. Stem weight in particular may differ, because DirectWrite's natural symmetric mode is not a plain analytic fill.
4. **Float determinism across architectures.** The rasterizer uses floats. arm64 is the only macOS leg (Apple's last Intel macOS is 26), and an x64 macOS host is untested. `GlyphRasterizer`'s note that a float path rounded differently under the Release JIT applies here too; the goldens run in Release on CI.
5. **Emoji.** Bitmap colour glyphs draw nothing on macOS, while DirectWrite draws monochrome outlines. Visible to users who type emoji.
6. **API currency.** Whether `CTFontManagerRegisterFontsForURL` is deprecated in the current SDK is Unknown (it is test-only, and phase 2 checks it).
7. **Verification only through pushes.** Every native assertion needs a pushed branch and a hosted run; the turnaround per checkpoint is the full CI time.
8. **Hosted Windows runner and the oracle.** DirectWrite's shaping of a bundled font is assumed stable across Windows builds. If it is not, `TextParityOracleTests` joins the `SystemFontDependent` adjudication.
9. **Centered point text (observation, not verified).** DirectWrite aligns point text inside a 1,000,000 px box, so center or right alignment on point text would place the ink about 500,000 or 1,000,000 px from the anchor. The editor offers Center and Right for the type tool. Whether this is reachable is Unknown; it is worth one check on Windows before phase 3, because CoreText copies DirectWrite's behaviour by design and would copy a defect too.

## 13. Follow-up rows this spec creates

- DirectWrite's `GlyphRasterizer` adopts `GlyphCoverage`'s compositing and write-out, which must be byte-identical (DRY across the backends).
- Re-pin the Windows text goldens against the bundled Noto Sans through the private collection, and retire `SystemFontDependent` (the owner task the attribute has carried since Stage 5).
- A public font-registration API for hosts, if a host asks for one.
- A Linux text backend (section 11).
- An Image I/O codec backend for macOS, if XP-10 is not enough.
- The centered point text check (risk 9), if it proves to be a defect.

## 14. Decisions taken for the owner

| # | Question | Decision | Alternatives and why not |
|---|---|---|---|
| D-1 | Layout and raster approach | A: CoreText shaping and `CTTypesetter`, own line stacking, glyph outlines through the core rasterizer | B (frames into a CG bitmap) drops overflow lines and gives pixels that change with macOS releases; C (managed OpenType) is the XL Linux project |
| D-2 | Project name | `Darkraise.MacOS`, imaging types in `Darkraise.MacOS.Imaging` | `Darkraise.Imaging.CoreText` leaves no home for other macOS backends |
| D-3 | Target framework | plain `net10.0`, type-level `[SupportedOSPlatform("macos")]`, `LibraryImport` by absolute framework path | `net10.0-macos` needs the workload on every machine and leg, and its Windows buildability is Unknown; an assembly-level attribute blocks managed tests on Windows |
| D-4 | Selection API | `UseMacOSImaging()` fills Text and Fonts where null and throws `PlatformNotSupportedException` off macOS | a silent no-op hides a host bug; a late `DllNotFoundException` is harder to read |
| D-5 | Packaging | its own NuGet package, packed in `publish.yml` | not packing leaves macOS hosts with a source reference only |
| D-6 | Substitute family | Helvetica | `.AppleSystemUIFont` is a hidden name Apple says not to use; Helvetica Neue is not guaranteed on every release |
| D-7 | Family enumeration | non-localized names from the available-fonts collection, "."-prefixed names dropped | `CTFontManagerCopyAvailableFontFamilyNames` may localize, and documents must store one name on both platforms |
| D-8 | Font matching | CSS Fonts 4 rules over `OS/2` weight and style bits, ties by PostScript name | CoreText's trait-based matching uses normalized weights that do not map one-to-one onto 100 to 900 |
| D-9 | Clusters | `StringInfo` grapheme clusters, CoreText carets snapped to them | CoreText's composed-character ranges are an Apple definition that may change between releases |
| D-10 | Features beyond DirectWrite (tracking, baseline shift, per-run colour, emoji ink, bold simulation) | not built; oblique synthesized to match DirectWrite | building them breaks parity in the other direction |
| D-11 | Parity font | Noto Sans Regular, Bold and Italic, unmodified, plain git | Inter and Source Sans 3 are also OFL, but Noto has no Reserved Font Name and follows Google's vertical-metrics policy; subsetting needs a tool the repo lacks |
| D-12 | Loading the bundled font | internal, test-only seams on both platforms | a public API is speculative (YAGNI) |
| D-13 | Parity criteria | metrics and hit geometry within 0.5 px, pixels on alpha by IoU, mean error, ink mass and bounds; calibrated once, never loosened silently | per-channel maximum delta fails on any two anti-aliasers |
| D-14 | Oracle source | DirectWrite on Windows, checked in as JSON and PNGs, regenerated only by an explicit environment switch | generating it on every run would let DirectWrite drift unnoticed |
| D-15 | Shared contract tests | one abstract class linked into three test projects | an xUnit-dependent testing library would break darkfoto's AOT `dfverify` dependency on `Darkraise.Imaging.Testing` |
| D-16 | DirectWrite adopting `GlyphCoverage` | deferred to a follow-up row | it would put Windows golden risk into a macOS spec |
| D-17 | CI runner | the existing `macos-latest` leg, `sw_vers` recorded | pinning a label trades surprise updates for forced migrations when images are retired |
| D-18 | Missing golden on CI | fail and upload the render; commit after looking | bootstrapping on CI writes a file nobody keeps |
| D-19 | Pushes for macOS checkpoints | ask once for standing permission to push the feature branch | manual pushes at four checkpoints also work, only slower |
| D-20 | Local tool support | `tools/test.sh --project macos` runs the managed half on Windows | no local run at all leaves matcher and line-stack bugs to CI |
| D-21 | Linux | out of scope; a FreeType-free path recorded as a follow-up | a native FreeType backend violates principle 1a |

## 15. Acceptance

1. On the macOS CI leg, `Darkraise.MacOS.Tests` passes in Release with at least the expected test count, with the shared contract, the catalog, the parity, the render, the lifetime and the engine tests all green.
2. CoreText layout matches the DirectWrite oracle within section 7.4's calibrated tolerances for every fixture, and its alpha matches DirectWrite's renders within the calibrated pixel tolerances.
3. The macOS goldens are committed, were looked at, and hold on CI.
4. The shared contract passes for the fake backend on all three operating systems and for DirectWrite on Windows.
5. `CorePortabilityTests` and `WindowsImagingAssemblyTests` stay green, and `MacOSAssemblyTests` shows only CoreFoundation, CoreText and CoreGraphics imports.
6. `tools/test.sh --project all` passes in Release on Windows (with `--exclude-trait Category=Corpus` where the LFS corpus is not checked out), and the DirectWrite goldens are unchanged.
7. `tools/warnings.sh core` and `tools/warnings.sh win32ui` show no new warning, and the new project builds with `TreatWarningsAsErrors`.
8. `publish.yml` packs `Darkraise.MacOS`, and `THIRD-PARTY-NOTICES.md` carries the OFL text.
9. `CLAUDE.md` describes the macOS backend, its project, its tests and its selection call; closeout row 10 and cross-platform row 11 are closed with the commit.
10. No darkraise process started by the work is left running (`tools/orphans.ps1`).

## Sources

- Apple, Core Text Overview, multicore considerations (font objects shareable, layout objects single-thread): https://developer.apple.com/library/mac/documentation/StringsTextFonts/Conceptual/CoreText_Programming/Overview/Overview.html
- Apple, `CTFontManagerCopyAvailableFontFamilyNames`: https://developer.apple.com/tutorials/data/documentation/coretext/ctfontmanagercopyavailablefontfamilynames().md
- Apple, `CTLineGetOffsetForStringIndex` (primary and secondary caret offsets, use with `CTLineGetStringIndexForPosition`): https://developer.apple.com/documentation/coretext/ctlinegetoffsetforstringindex(_:_:_:).md
- Apple, `CTFont` reference: https://developer.apple.com/documentation/coretext/ctfont.md
- dyld shared cache since macOS 11, `dlopen` resolves system library paths: https://github.com/python/cpython/pull/27251 and https://gitlab.haskell.org/ghc/ghc/-/merge_requests/3689
- .NET runtime's macOS interop library paths: https://github.com/dotnet/runtime/blob/main/src/libraries/Common/src/Interop/OSX/Interop.Libraries.cs
- Microsoft, `IDWriteFontSetBuilder1::AddFontFile` (Windows 10 build 14393): https://learn.microsoft.com/en-us/windows/win32/api/dwrite_3/nf-dwrite_3-idwritefontsetbuilder1-addfontfile
- Noto Sans license (OFL 1.1, no Reserved Font Name): https://github.com/notofonts/latin-greek-cyrillic/blob/main/OFL.txt
- GitHub runner images, macOS 15 arm64 notes announcing `macos-latest` moving to macOS 26 in June 2026: https://newreleases.io/project/github/actions/runner-images/release/macos-15-arm64%2F20260727.0256
