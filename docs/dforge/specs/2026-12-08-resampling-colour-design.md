# Resampling and colour — design

**Written 2026-12-08.** M2 epic #6 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R31 resampling (box, bilinear, bicubic, Mitchell,
Lanczos3), premultiplied, with a linear-light option; R32 colour: embedded ICC v2/v4 applied on decode, conversion to
sRGB or a target profile, CMYK and Lab; R1 core only, R2 untrusted input, R3 fuzz, R4 speed, R5 conformance, R6
ported code, R7 documentation, R58 NativeAOT). Designed against `81b0fea2c` (`auto/simple-formats`); `Imaging/Color`,
`Imaging/Pixels` and `Imaging/Transforms` are identical there and on `master` `472c7c31e`. The epic starts from the
`master` commit that holds the simple-formats merge (Decision 2).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Process.** Not asked: the request is "write its spec", which is the full dforge flow.
2. **Where the epic starts.** Asked because `auto/simple-formats` is finished and unmerged (60 commits ahead of
   `master`, 120 behind; its Task 30 owes the merge of `master`, the push run, the dispatches and six fuzz campaigns).
   Options: from `master` now, merge simple formats first, or stack on its head. Answer: **"Merge simple formats
   first"**: Task 30 runs as planned, the branch is merged into local `master` (no push of `master`), and this epic
   starts from that commit. Recorded as a ruling in the simple-formats ledger.
3. **Colour engine (the approach).** Asked how complete the engine is: a full engine of LittleCMS's class, any source
   with RGB matrix targets only, or the do-less option (extend the editor's reader so every source converts to sRGB
   only, which does not meet "or a target profile"). Answer: **"Full engine, LittleCMS-class (Recommended)"**: any v2
   or v4 input, display, output or colour-space profile as source or target; gray, RGB, CMYK, Lab and XYZ;
   matrix/tone-curve and lookup-table profiles; the four rendering intents with black point compensation; LittleCMS 2
   as the pinned reference for output and speed; device-link, abstract and named-colour profiles deferred.
4. **Reach into the editor.** Asked: colour rebuilt and kernels shared, portable modules only, or the editor moved
   over in full. Answer: **"Colour rebuilt, kernels shared (Recommended)"**: the editor's `ColorEngine` sits on the
   new engine, so one ICC reader exists; CMYK, Lab, gray and table-based files convert into the document's RGB
   working profile instead of being tagged sRGB; export embeds the document's profile; the tile resampler stays, takes
   its kernel maths from the shared table and gains Box and Mitchell.
5. **Applied on decode.** Asked whether decoding converts by default. Answer: **"Only when asked (Recommended)"**:
   decoding keeps returning stored pixels and the profile bytes; a caller asks for a target profile through a
   colour-converting sink or a decode call that takes one; the serving pipeline (R33) will ask for sRGB.

Finish: keep

The `Finish:` line follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch), not a
question.

Rulings made while writing, not asked (the critic and Fable check them):

6. **Two homes, no new project.** Resampling is a new folder and namespace, `src/Darkraise/Imaging/Resampling`
   (`Darkraise.Imaging.Resampling`). Colour management goes into the existing `src/Darkraise/Imaging/Color`
   (`Darkraise.Imaging.Color`), whose public `ColorProfile`, `ColorTransform` and `ColorEngine` become the one colour
   API of the engine and of plain `PixelBuffer` callers; the parser and pipeline internals sit in `Color/Icc`
   (`Darkraise.Imaging.Color.Icc`, internal types only). Both namespaces sit above the codec module: they may
   reference `Darkraise.IO`, `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Codecs`, `Darkraise.Imaging.Primitives`,
   the `FileFormatException` family and, for the existing `ColorPolicies`, `ImportWarning`; they reference nothing of
   the document model, and the codec module still references neither (§2).
7. **Frozen files.** No file a fuzz target lists in its `SourcePaths` changes: among them `PixelBuffer.cs`,
   `PixelConverter*.cs`, `PixelFormat.cs`, `SampleDepth.cs`, `SimdOps.cs`, `SimdSupport.cs`, `DecodeLimits.cs`,
   `DecodeRequest.cs`, `ImageInfo.cs`, `ImageHeader.cs`, `IPixelSink.cs`, `FileFormatException.cs`, everything under
   `Codecs/<Format>/` and `src/Darkraise/IO/`. Each such edit would cost every listing target a one-hour campaign.
   Consequences: Lab and XYZ conversion live in the colour module, not in `PixelConverter` (the primitives spec left
   Lab to R32); no new exception type is added (the existing `MalformedFileException`, `UnsupportedFormatException`
   and `ImageLimitExceededException` serve); colour entry points on `CodecRegistry` are extension methods in
   `Darkraise.Imaging.Color`. Before changing any file outside the two new homes a task runs
   `rg -l '<file name>' tests/Darkraise.Imaging.Testing/Fuzzing` and stops on a hit.
8. **References.** Colour: LittleCMS 2.19.1 (the version the current `IccProfileReader` was checked against), built
   from its release archive, pinned by URL and SHA-256 in `conformance/icc/source.json`. Resampling:
   `stb_image_resize2.h`, pinned by commit and SHA-256 in `conformance/resample/source.json`, with Lanczos3 supplied
   through its filter callbacks. R4 and R5 name no native for either service, so the corpora's references serve both
   fidelity and speed. The resampling kernels are defined by formula in §3; the reference checks the implementation,
   and a case where its conventions differ from §3's formulas is excluded with its reason and a hand-computed test
   (§6).
9. **Defaults.** `ResampleOptions.Filter` is `Lanczos3` and `LinearLight` is false (what darkcloud's ImageSharp
   resize does today is gamma-space bicubic; a caller passes `Bicubic` to keep that look). Colour conversion defaults
   to the relative colorimetric intent with black point compensation on. The spec review asks the owner about the
   intent default (A13).
10. **Untagged pixels.** With no usable embedded profile, RGB and gray pixels are taken as sRGB (gray with sRGB's
    curve), Lab pixels as D50 Lab, and CMYK pixels are converted with `PixelConverter`'s ink formula, because no
    freely redistributable press profile is shipped; `ColorConversionOptions.DefaultCmykProfile` lets a host supply
    one. A profile that is malformed, of an unsupported kind, or whose colour space does not match the pixel format
    is treated as absent and reported (§4), unless the caller asks for strict handling.
11. **A profile writer for built-ins only.** Export has to embed the built-in Adobe RGB and Display P3 profiles,
    which carry no ICC bytes today, so `ColorProfile.ToIcc()` serialises a built-in as a v4 matrix/tone-curve
    profile. No general profile editing or creation API is added.
12. **Ported code.** The files of `Color/Icc` that follow LittleCMS's numerics (lookup-table interpolation, intent
    linking, black point detection) carry the origin header naming Little CMS 2.19.1 and the owner's attestation, and
    `THIRD-PARTY-NOTICES.md` gains its MIT notice (R6). The resampler is written from §3's formulas;
    `stb_image_resize2.h` is a reference tool only and is not listed, as libpng is not.
13. **No UI part.** The engine accepts Box and Mitchell; the editor's dialogs keep offering the four filters they
    offer today (a deferred row), so no screen changes and dforge:ui-ux does not apply.
14. **Out of this epic, each a deferred register row:** device-link, abstract and named-colour profiles;
    `multiProcessElementsType` (D2Bx/B2Dx) pipelines, where the integer A2B/B2A tags the ICC specification requires
    beside them are used; ICC v5 (iccMAX); gamut-check and proofing transforms; profiles synthesised from PNG gAMA,
    cHRM, sRGB and cICP chunks or from EXIF `ColorSpace` (the metadata epic, R34, exposes them); resampling planar
    YCbCr (M11 video); EXIF orientation as a pixel operation (R33's "orient"); resize-mode arithmetic (fit, cover,
    pad: R33); the editor's dialogs offering Box and Mitchell; export of a non-sRGB document to a format whose
    container holds no profile (GIF, QOI, TGA, PNM, ICO); bmpsuite `q/rgb24prof2` as a colour-applied case
    (simple-formats register row 51).
15. **Target on open, the tag limit and export under `StripAll`** (ruled while answering the critic). Conversion on
    open targets sRGB, the working profile such a document gets today, because no import policy reaches the open
    path (§5). A profile declaring more than `MaxTags` tags fails with `ImageLimitExceededException`, which changes
    one existing test's expected type (§4). A non-sRGB export carries its profile under `MetadataPolicy.StripAll`
    too (§5).

CI: a push run covers linux-x64 only; Windows (the editor and Win32UI suites) and macOS run from `ci.yml` dispatch
inputs, which the plan's last task uses. The spec review asks whether to run them early.

## 1. Scope

In: a `PixelBuffer` resampler with a streaming sink (§3); ICC v2 and v4 profile parsing, transforms between any two
supported profiles, and the opt-in ways to apply them on decode and on buffers (§4); the profile writer for
built-ins; the editor's `ColorEngine` on the new engine, conversion to sRGB on open for profiles that cannot be a working
profile, profile embedding on export, the shared kernel table and the two added filters (§5); two conformance
corpora, one fuzz target, six benchmark rows, NativeAOT checks and documentation (§6-§8).

Out: Decision 14's list; any change to a codec, to `PixelConverter` or to another frozen file (Decision 7); WIC's own
colour handling on Windows (a WIC decode already delivers RGB, so a CMYK profile on it is a mismatch and is treated as
absent, as today).

## 2. Layering and public API

`CodecArchitectureAcceptanceTests`' allowlist rule gains two namespaces: no type in `Darkraise.Imaging.Resampling` or
`Darkraise.Imaging.Color` (signatures and bodies) references `Darkraise.Imaging.Documents`, `.Tiles`, `.Compositing`,
`.History`, `.Formats`, `.Transforms`, `.Develop` or the engine runtime types; `Darkraise.IO`,
`Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` still reference neither namespace. `Imaging/Resampling`
and `Imaging/Color` each get an `.editorconfig` making CS1591 an error; the existing public types of `Imaging/Color`
are documented in this epic (gate 8).

**`Darkraise.Imaging.Resampling`**

- `enum ResampleFilter : byte { Nearest, Bilinear, Bicubic, Lanczos3, Box, Mitchell }`: moved from
  `Darkraise.Imaging.Transforms` with its four names and numeric values unchanged, the two new members appended. No
  2.x version is tagged (`git tag -l`: `v1.0.0`, `v1.0.1`), so the move is inside the open 2.0 break; no shim.
- `sealed record ResampleOptions`: `Filter` (default `Lanczos3`), `LinearLight` (default false),
  `RectI? SourceRegion` (default null: the whole source).
- `static class Resampler`: `PixelBuffer Resize(PixelBuffer source, SizeI size, ResampleOptions? options = null,
  CancellationToken cancellationToken = default)` and `bool Supports(PixelFormat format)`. The engine's internal
  `Darkraise.Imaging.Transforms.Resampler` is renamed `TileResampler` so the two names never meet.
- `sealed class ResamplingSink : IPixelSink, IDisposable`:
  `new ResamplingSink(IPixelSink inner, SizeI size, ResampleOptions? options = null, CancellationToken
  cancellationToken = default)`.
- internal `ResampleKernel`: `Radius(ResampleFilter)` and `Evaluate(ResampleFilter, double)`, the one kernel table.

**`Darkraise.Imaging.Color`** (additions; existing members stay unless §5 says otherwise)

- `ColorProfile`: `static ColorProfile Parse(ReadOnlyMemory<byte> icc, ColorProfileLimits? limits = null,
  CancellationToken cancellationToken = default)`; `Version`, `ProfileClass` (`Input`, `Display`, `Output`,
  `ColorSpace`), `ColorSpace` (`ColorSpaceClass` gains `Lab` and `Xyz`), `ConnectionSpace`, `HeaderIntent`,
  `IsMatrixShaper`, `CanBeSource(RenderingIntent)`, `CanBeTarget(RenderingIntent)`, `ReadOnlyMemory<byte> ToIcc()`;
  the built-ins gain `ColorProfile.LabD50`. `IccBytes` keeps today's meaning (empty for a built-in). `RgbToXyz` and
  `Trc` throw `InvalidOperationException` on a profile whose `IsMatrixShaper` is false: they hold no placeholder.
- `enum RenderingIntent { Perceptual, RelativeColorimetric, Saturation, AbsoluteColorimetric }`.
- `sealed record ColorProfileLimits`: `MaxProfileBytes` (default 16,777,216, `DecodeLimits.MaxMetadataBytes`'
  default) and `MaxTags` (default 100, today's reader's and LittleCMS's bound); `From(DecodeLimits)`.
- `sealed record ColorConversionOptions`: `Intent` (default `RelativeColorimetric`), `BlackPointCompensation`
  (default true), `PixelFormat? TargetFormat`, `ColorProfile? DefaultCmykProfile`, `bool StrictProfiles` (default
  false), `ColorProfileLimits Limits`.
- `ColorTransform`: `static ColorTransform Create(ColorProfile source, PixelFormat sourceFormat, ColorProfile target,
  PixelFormat targetFormat, ColorConversionOptions? options = null)`; the existing
  `Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)` and `IsIdentity`. A transform is
  immutable and safe to use from several threads.
- `static class ColorConverter`: `PixelBuffer Convert(PixelBuffer source, ColorProfile target,
  ColorConversionOptions? options = null, CancellationToken cancellationToken = default)`.
- `sealed class ColorConvertingSink : IFormatChoosingSink` (it chooses the image's native format): `new ColorConvertingSink(IPixelSink inner, ColorProfile target,
  ColorConversionOptions? options = null)`, with `ColorConversionOutcome Outcome` (set at `Begin`).
- `enum ColorConversionOutcome { Converted, AlreadyInTarget, AssumedDefault, ProfileIgnored, FormulaCmyk }`.
- `static class CodecRegistryColorExtensions`: `PixelBuffer DecodeToProfile(this CodecRegistry registry,
  IByteSource source, ColorProfile target, DecodeRequest? request = null, ColorConversionOptions? options = null,
  CancellationToken cancellationToken = default)`.

## 3. Resampling

**Geometry.** A resize maps the source rectangle (`SourceRegion`, else the whole image) of `W×H` pixels onto `w×h`
output pixels, each axis on its own, with pixel centres aligned: for output index `i` the source position is
`(i + 0.5)·s − 0.5` with `s = W / w`. Taps outside the rectangle read the nearest edge pixel of the rectangle (clamp).
On minification (`s > 1`) the kernel is stretched by `s` (support `r·s`); on magnification it is used as is. The
weights of one output pixel are evaluated in double precision, divided by their sum, and applied as 32-bit floats.
When `w = W` and `h = H` the pixels are copied unchanged and no filter runs (Mitchell does not interpolate, so
filtering would blur).

**Kernels** (`t` the distance in kernel units): `Nearest` takes the pixel at `floor((i + 0.5)·s)`; `Box` is 1 for
`|t| < 0.5` and 0.5 at `|t| = 0.5` (r = 0.5), an exact area average at integer ratios; `Bilinear` is the triangle
`1 − |t|` (r = 1); `Bicubic` is the Keys cubic with a = −0.5, Catmull-Rom, as the engine's is today (r = 2);
`Mitchell` is the Mitchell-Netravali cubic with B = C = 1/3 (r = 2); `Lanczos3` is `sinc(t)·sinc(t/3)` (r = 3).
`ResampleKernel` holds these once; the engine's `ResampleKernels.Radius` and `Evaluate` call it (§5).

**Pixels.** Accepted formats: every interleaved `Gray`, `Rgb` (any channel order, alpha first or last), `Cmyk` and
`Lab` format at `UInt8`, `UInt16`, `Float16` or `Float32`, alpha `None`, `Straight` or `Premultiplied`. A planar
format throws `NotSupportedException` naming it (`Supports` answers first). The output has the source's format, ICC
profile and orientation. Work is in 32-bit float per channel:

1. decode to float (integers divided by their maximum);
2. with `LinearLight`, each colour channel (never alpha) goes through the inverse sRGB transfer function
   (IEC 61966-2-1); `LinearLight` with a `Cmyk` or `Lab` format throws `ArgumentException`; a caller whose pixels are
   in another space converts them first (§4);
3. a straight-alpha format is premultiplied (premultiplied and alpha-less formats are filtered as they are);
4. the horizontal pass, then the vertical pass;
5. a straight-alpha format is divided by alpha (alpha 0 gives colour 0), linear light is re-encoded, values are
   clamped to the sample range for integer formats (floats keep overshoot) and rounded half to even.

**Streaming.** `ResamplingSink` resizes what the codec delivers: at `Begin` it reads `ImageHeader.Extent` as the
source rectangle, builds both axes' weight tables and calls `inner.Begin` with the target size (`Extent` the whole
target, format, profile and orientation passed on). Each `WriteRows` band is filtered horizontally into
float rows at the target width. The vertical pass keeps at most seven such rows (`2r + 1` for the widest kernel) at
any ratio. When the height is kept or enlarged it holds the last `2r + 1` filtered source rows and gathers each
output row from them. When the height is reduced it holds one accumulator row for each output row still open and
adds every filtered source row into them with its weight; a source row touches at most `ceil(2r) + 1` output rows,
and an output row is emitted when the last source row of its support has arrived. Beside those rows the sink holds
the two weight tables, at most `(2r + 2)·max(W, w)` and `(2r + 2)·max(H, h)` weights, so its memory grows with the
widths and heights and never with a pixel count or with the ratio: a 65,535×65,535 source resized to 65,535×1 holds
seven rows. Its buffers come from `CodecBuffers` and return on `Dispose` or after the last row.
`Resampler.Resize` runs the same code over a `BufferSink`, so both give the same bytes. The token is checked once per
output row and once per `WriteRows` call. A target width or height below 1 throws `ArgumentOutOfRangeException`; a
target plane over `Array.MaxLength` bytes fails in `PixelBuffer.Allocate` as today.

**SIMD.** The horizontal and vertical passes have scalar, `Vector128` and `Vector256` paths chosen through
`SimdSupport`, written so that every width performs the same operations in the same order (no fused multiply-add) and
produces byte-identical output; `Vector128` covers AdvSimd on Arm (R58).

## 4. Colour management

**Parsing (`Color/Icc/IccReader`, replacing `IccProfileReader`).** The 128-byte header: size, version (major 2 or
4), class, data colour space, connection space (XYZ or Lab), rendering intent, the `acsp` signature. The tag table:
at most `MaxTags` entries, every offset and size inside the profile; tags may share data. Tag types read: `XYZType`,
`curveType`, `parametricCurveType` (function types 0-4), `lut8Type`, `lut16Type`, `lutAToBType`, `lutBToAType`,
`s15Fixed16ArrayType`, `textDescriptionType` and `multiLocalizedUnicodeType`. Tags used: the three colourants and
tone curves, `kTRC`, `wtpt`, `chad`, `A2B0-2`, `B2A0-2`, `desc`.

- Refused with `UnsupportedFormatException` naming the reason: a major version other than 2 or 4; a device-link,
  abstract or named-colour class; a data colour space other than gray, RGB, CMYK, Lab or XYZ.
- Refused with `MalformedFileException`: an empty buffer, a missing signature, a tag table that runs past the
  profile, a lookup table whose declared grid, channel counts or curve sizes do not fit its tag's bytes, a
  channel count that disagrees with the header's colour space.
- One tag rule for every profile kind, today's LittleCMS-checked answer: a tag-table entry whose offset or size falls
  outside the profile is skipped as if absent, and what is then missing decides the result. For a matrix/tone-curve
  RGB profile a missing colourant is unsupported and a missing or unreadable curve falls back to sRGB's; a gray
  profile without `kTRC` uses sRGB's curve; a table profile with no usable table for a side has no path for that
  side (Transforms). A tag inside the profile whose own sizes do not fit its bytes is malformed, as the list above
  says.
- The assertions of the existing reader tests hold with `IccProfileReader.Read` replaced by `ColorProfile.Parse`,
  with two stated changes (A9): `bad-too-many-tags.icc` fails with `ImageLimitExceededException` instead of
  `MalformedFileException`, because the tag count is now a caller-settable limit (below), and the gray-profile test
  asserts the `kTRC` curve and that `RgbToXyz` throws, where it pinned placeholders.

**Untrusted input (R2, gate 7).** A profile larger than `MaxProfileBytes`, or declaring more than `MaxTags` tags,
fails with `ImageLimitExceededException` before anything is allocated for it. Every table the parser allocates is
sized from bytes it has bounds-checked inside the profile, so no allocation exceeds four times the profile size, and a
transform's precomputed tables have fixed sizes (below). The token is checked once per tag while parsing and once per
band of at most 256 rows while transforming. Every failure is a `FileFormatException` subclass.

**Transforms.** `ColorTransform.Create` links source device values to the connection space and on to target device
values:

- Source side: the `A2B` table of the intent, falling back as LittleCMS does (the requested intent's tag, then
  `A2B0`, then the matrix and curves); a gray profile uses `kTRC`. Target side: the matching `B2A` table with the same
  fallback, or the inverted matrix and curves. A profile with no path for its side (an input-class table profile with
  no `B2A` as a target) throws `UnsupportedFormatException`; `CanBeSource` and `CanBeTarget` answer first.
- Between the sides: XYZ and Lab connection spaces are converted, v2 and v4 Lab encodings reconciled, absolute
  colorimetric scales by the media white points (through `chad` where present), and black point compensation scales
  in XYZ between the black points LittleCMS's detection finds (Decision 12). It applies to the relative colorimetric
  intent when asked and always between v4 perceptual or saturation tables, as in LittleCMS.
- Lookup tables are interpolated tetrahedrally for three inputs and, for four, tetrahedrally in the first three with
  linear interpolation in the fourth, LittleCMS's scheme.

**Pixel formats.** Source and target formats are interleaved, at `UInt8`, `UInt16`, `Float16` or `Float32`, and
their colour model must match their profile's colour space: `Gray`, `Rgb` (any channel order), `Cmyk` (plain or
`Inverted`), `Lab`. An XYZ-space profile pairs with an `Rgb`-model format holding X, Y, Z at `UInt16` (ICC
u1Fixed15), `Float16` or `Float32`. Lab samples use the ICC encodings: 8-bit `L = v·100/255`, `a = b = v − 128`;
16-bit `L = v·100/65535`, `a = b = v/257 − 128`; float in natural units. Alpha is carried: copied with its depth
scaled, the colour un-premultiplied before and premultiplied after where the formats say so; a target without alpha
drops it and a source without it gives the maximum. A mismatch of model and profile throws `ArgumentException`
naming both.

**Paths.** Three evaluation paths, chosen at `Create`:

1. *Matrix*: both profiles are matrix/tone-curve RGB profiles, at any sample type. Today's `ColorTransform`
   arithmetic exactly (decode through the source curve, 3×3 matrix, clamp, encode through the target curve), so the
   engine's pinned bytes hold; input curves are tabulated per sample value, which changes no result.
2. *Fast 8-bit*: any other pair of profiles when both formats are `UInt8`. A precomputed table over the source cube
   (33 points per axis for one or three inputs, 17 for four), built with the precise path and interpolated as above.
   Its tables are at most 17⁴·4 floats.
3. *Precise*: every remaining case (a profile that is not matrix/tone-curve RGB on either side, and a 16-bit or
   float format on either side): the linked stages in 32-bit float per pixel.

**Applying it.**

- `ColorConvertingSink` resolves the source profile at `Begin`: the header's ICC bytes parsed under
  `options.Limits`; when absent, malformed, of an unsupported kind or not matching the pixel format's colour model,
  the default of Decision 10 (`StrictProfiles` rethrows the parse failure and throws `UnsupportedFormatException`
  for a mismatch). `Outcome` says which: `Converted`, `AlreadyInTarget` (rows pass through untouched),
  `AssumedDefault` (no profile), `ProfileIgnored` (unusable profile), `FormulaCmyk`. The inner sink's header carries
  the target format (`TargetFormat`, else the target profile's model at the source's sample type, with alpha when the
  source has it and the model allows it) and the target profile's bytes from `ToIcc()`, or null when the target is
  the built-in sRGB. A planar source throws `NotSupportedException`; the caller puts a `ConvertingSink` first.
- `CodecRegistryColorExtensions.DecodeToProfile` decodes through a `ColorConvertingSink` into a `BufferSink`.
- `ColorConverter.Convert` does the same for a buffer, reading `source.IccProfile`.

**Writer.** `ToIcc()` returns the original bytes of a parsed profile and, for a built-in, a v4 display profile with
`desc`, `wtpt`, `chad`, the three colourants and parametric curves (`LabD50`: a v4 Lab colour-space profile with
identity tables). Parsing the result gives a profile whose transforms equal the built-in's.

## 5. The editor's engine

- **One reader.** `IccProfileReader.cs` is deleted. `ColorEngine.LoadProfile` and `RegisterProfile` call
  `ColorProfile.Parse`; `GetTransform(ColorTransformKey)` builds through `ColorTransform.Create` for `Bgra8` and
  `Bgra16`, which takes the matrix path for every pair of working profiles, so every pinned export and colour test
  passes unchanged (A21).
- **Working profiles.** A working profile must be a matrix/tone-curve RGB profile. Today the reader enforces that by
  refusing every other profile; with one reader that parses table profiles, each gate that tests
  `ColorSpace == Rgb` tests `IsMatrixShaper` instead: `DocumentManager.ResolveEmbeddedProfile`,
  `ProfileCommandRules.RequireAssignable` (assign and convert), `DfpReader`'s profile registration, and
  `ColorEngine.RegisterProfile` and `EnsureRegistered`, which throw `UnsupportedFormatException` for any other
  profile. Assigning or converting to a table-based RGB profile is refused as a gray or CMYK profile is today (A32),
  so `Document`, `CommitDevelopCommand` and `DevelopThumbnailRenderer` never read `RgbToXyz` of a profile without
  one.
- **Open.** `DocumentManager` calls `Codecs.Identify` before the decode (it returns the ICC bytes without decoding)
  and parses the profile. When there is none, when it is a matrix/tone-curve RGB profile, or when it does not parse,
  the decode runs through today's sink and nothing changes. When it is a gray, CMYK, Lab or XYZ profile that matches
  the pixels, or a table-based RGB profile, the decode runs through a `ColorConvertingSink` with `TargetFormat`
  `Bgra8` or `Bgra16`, placed in front of the engine's `TileRasterSink`. Its target is sRGB, the profile such a
  document is tagged with today: no import policy reaches open, and `OpenOptions.ConvertToWorkingProfile` stays the
  unread seam it is. The document is tagged sRGB and gets one `ImportWarning` of the new kind `ProfileConverted`
  naming the source profile. `ColorConvertingSink` is an `IFormatChoosingSink` that chooses the image's native
  format, so a decoder that offers formats delivers the samples the profile describes. Outcomes `ProfileIgnored` and
  `FormulaCmyk` keep today's result (sRGB tag, `PixelConverter`'s formula). A PSD opens through its own reader and a
  WIC decode delivers RGB whatever the file holds (§1); neither changes.
- **Export.** `ExportService` writes the profile of the exported pixels whenever that profile is not sRGB, whatever
  `MetadataPolicy` says: a profile is part of what the pixels mean, so `StripAll` removes EXIF, XMP and IPTC and
  keeps it. The profile is the document profile's `ToIcc()` under `ExportColorMode.Preserve`, and none after
  `ConvertToSRgb`. An sRGB export's bytes are unchanged. When the codec's `MetadataSupport` lacks `IccProfile`, or
  the profile exceeds the container's block limit, the file is written without it and the export reports one
  `OperationWarning` saying so. This discharges JPEG register row 4 and WebP register row 7.
- **Kernels.** `Transforms.ResampleKernels.Radius` and `Evaluate` call `ResampleKernel`; `BuildWeights`, the edge
  rule (coverage drops outside the source) and every other line of the tile resampler stay. `ResampleFilter.Box` and
  `Mitchell` work in every transform that takes a filter. Export presets store the filter by name and load as
  before (A22); a `.dfp` document stores no filter. The dialogs list the four filters of today (Decision 13).

## 6. Conformance corpora (R5)

Neither corpus decodes a file through `CodecRegistry`, so neither uses the decode theory or a `manifest.json`: gate 3
maps every directory holding one to a folder under `Codecs/` and exits 2 on these two. Each holds a `cases.json`
instead, as `jpeg-encode` holds `encode.json`, which gate 3 does not read, and each has its own theory in
`Category=Conformance` (`IccConformanceTests`, `ResampleConformanceTests`) over its own runner in
`Darkraise.Imaging.Testing`. They keep the rest of `tests/assets/verification/conformance/README.md`: a `source.json`
with pins and licences, a generator under `tools/conformance` that builds the pinned reference from source, and the
`references=<name>:verify` dispatch, for which `generate.py` gains a corpus kind `values` that runs the corpus's own
generator and compares its output with the committed files byte for byte. The README gains a section on the kind.

Schemas. An `icc` case is `{id, source, target, intent, bpc, sourceFormat, targetFormat, path, samples, expected}`:
`path` is `matrix`, `fast8` or `precise` and names the tolerance row; `samples` and `expected` are raw little-endian
files of 16-bit or 32-bit float values (`.u16`, `.f32`). A `resample` case is `{id, source, filter, linearLight,
format, sourceSize, targetSize, expected}`, `source` and `expected` raw sample files at the format's depth. Each
`cases.json` holds its `tolerances` object, keyed by path (`icc`) or by depth (`resample`), with the values below.

**`conformance/icc`** (`icc_generate.py`, `icc_reference.c` over LittleCMS 2.19.1). Profiles: generated through
LittleCMS's API so no licence question arises — v2 and v4 RGB matrix profiles with gamma, each parametric type and
sampled curves; gray; Lab v2 and v4; table-based RGB and CMYK profiles (`lut8`, `lut16`, `lutAToB`/`lutBToA`) built
from an analytic ink model — plus three public sets, each recorded with its licence in `source.json`: the ICC's
`sRGB_v4_ICC_preference.icc` and `sRGB2014.icc`, and the CC0 Compact-ICC-Profiles; a file whose licence the corpus
task cannot confirm allows redistribution is left out. Cases: profile pairs × the four intents × black point compensation on and off × sample sets (a
grid over the device cube, the corners and 4,096 seeded random values). Expected values: LittleCMS with
`cmsFLAGS_NOOPTIMIZE` at 16-bit and float formats. Tolerances: the precise path, 32 of 65,535 at 16 bits and 0.0005 in
float; the matrix path, one 8-bit level and 257 of 65,535; the fast 8-bit path, two 8-bit levels of the 16-bit
expected value rounded to 8 bits.
A second, hand-written list holds malformed profiles (truncations, offsets past the end, oversized grids, wrong
channel counts) with the exception type each must raise.

**`conformance/resample`** (`resample_generate.py`, `resample_reference.c` over `stb_image_resize2.h`). Sources are
generated (gradients, a zone plate, a checkerboard, seeded noise, an alpha edge; odd sizes). Cases: the six filters ×
scales (2:1, 3.7:1, 1:2.5, anisotropic, to one pixel, from one pixel) × `Gray8`, `Rgb8`, `Rgba8` straight and
premultiplied, `Rgb16`, `RgbaFloat` × linear light on and off. Tolerance: one level at 8 bits, 257 of 65,535 at 16,
0.004 in float; a straight-alpha result is compared after premultiplying both sides, because the reference keeps
colour under zero alpha. The plan's second task records the reference's convention for every case before the
resampler is written; a case where it differs from §3's formulas (expected: `Nearest` and `Box` at non-integer
ratios, where the reference uses a trapezoid) goes to `excluded` with its reason and a hand-computed test. After exclusions every filter keeps at least one compared
case in each scale class (down, up, anisotropic) and each alpha mode; a guard test holds that, and a class left empty
stops for the owner.

## 7. Fuzz, benchmarks, NativeAOT, documentation

- **Fuzz (R3, gate 4).** One target, `icc-profile`: parse the input as a profile; when it parses, build transforms
  with it as source to sRGB and as target from sRGB at each intent it supports and convert 64 fixed pixels. The
  oracle accepts a result or a `FileFormatException` subclass, no allocation over four times the input plus the
  fixed table sizes, and no call over 10 s. Seeds: the corpus profiles and the malformed list. Its `SourcePaths` are
  `Imaging/Color/Icc`, the files of `Imaging/Color` the parser and transforms use (named one by one in the plan, not
  the folder, which also holds the editor's colour maths) and the shared files it reaches. One 61-minute campaign in the last task. The resampler parses no
  external input and gets no target.
- **Benchmarks (R4).** Six rows, bar 2.0, not gated: `resample.lanczos3.down` (`Rgba8` 4000×3000 to 800×600),
  `resample.bicubic.down.linear` (the same with linear light) and `resample.mitchell.up` (800×600 to 2000×1500)
  against `stb_image_resize2.h`; `colour.rgb.matrix` (`Rgb8` Adobe RGB to sRGB, 12 megapixels), `colour.cmyk.table`
  (`Cmyk8` through a table profile to sRGB `Rgb8`) and `colour.rgb.table16` (`Rgb16` through a table profile)
  against LittleCMS with its default flags. The harness compares the two sides' checksums exactly (`tools/benchmarks/run.py` allows only
  `exact`), and these rows' sides differ within §6's tolerances by design, so the rows run in a new compare mode
  `self`: each side's checksum must repeat across its own rounds and the sides are not compared, fidelity being the
  corpora's job. The corpus assets `benchmark.resample` and `benchmark.colour` are generated, and the natives are
  §6's two reference builds.
- **NativeAOT (R58).** `Darkraise.AotTests` gains module checks for `Imaging.Resampling` and `Imaging.Color` and SIMD
  checks for the two convolution passes at scalar, 128-bit and 256-bit widths; `ModuleGuardTests` and
  `SimdGuardTests` pass; `--minimum-expected-checks` rises at its four places.
- **Documentation (R7, gate 8).** `src/Darkraise/Imaging/README.md` gains "Resampling" and "Colour management"
  sections whose samples equal the test bodies marked `// README:resampling` and `// README:colour`; `CHANGELOG.md`
  records the `ResampleFilter` move and the new API; `CLAUDE.md`'s 1a and Imaging lines name the two modules.

## 8. Testing

Unit tests hold the formulas: kernel values and radii at hand-computed points, weights summing to one, a constant
image staying constant under every filter and scale, the copy at equal size, the premultiplied and linear-light
examples of A3 and A4, sink and buffer equality under every row chunking, cancellation, and the format refusals.
Colour unit tests hold each tag type's parsing on hand-built bytes, each refusal, the Lab encodings, alpha carriage,
each `Outcome`, the writer's round trip and the three paths' selection. The corpora run in the conformance theory
(`Category=Conformance`). The engine's existing colour, export and transform tests are the regression net and change
only where a type was renamed. Windows-only tests (`Darkraise.Win32UI.Tests`, the editor suite) are not built on the
dev host; the last task's `windows=true` dispatch runs them.

## 9. Plan shape

1. The riskiest-assumption slice: the LittleCMS reference tool, one generated CMYK table profile, and the precise
   path from it to sRGB, compared under §6's tolerance, and the 17⁴ fast table built from that path, measured against
   the two-level bar. A miss stops for the owner.
2. The resampling reference tool and its convention record (§6).
3. Colour: reader, linking, intents and black point compensation, the three paths, formats and alpha, the writer,
   the sink and entry points.
4. Resampling: kernel table, scalar passes, sink, SIMD.
5. The engine: reader swap, open, export, kernel table, the enum move and the rename.
6. Corpora, fuzz target, benchmark rows, NativeAOT checks, documentation.
7. CI evidence: merge `master`, push, `references=icc:verify` and `references=resample:verify`, `corpus=true`,
   `windows=true`, `macos=true`, `aot=true`, `bench=true`, the `icc-profile` campaign.

## Acceptance

A1. [test, high] `Resampler.Resize` produces, for each of `Nearest`, `Box`, `Bilinear`, `Bicubic`, `Mitchell` and `Lanczos3`, the weights §3's formulas give: kernel values at hand-computed points match to 1e-12, and every case of `conformance/resample` not listed in `excluded` is within its tolerance of the reference.
A2. [test, high] A resize to the source's own size returns the source's pixels unchanged for every filter, and a constant-colour image stays that colour exactly under every filter, scale and accepted format.
A3. [test, high] A straight-alpha image whose left half is transparent red (alpha 0) and right half opaque blue, halved in width with `Bilinear`, has no red in any output pixel: colour is weighted by alpha, and a fully transparent output pixel has colour 0.
A4. [test, high] A `Gray8` checkerboard of single pixels of 0 and 255, halved in both axes with `Box`, gives 128 in every output pixel without `LinearLight` and 188 with it.
A5. [test, high] `ResamplingSink` delivers the same bytes as `Resampler.Resize` for the same input whether the source rows arrive one at a time, in bands of 7 or in one call, and passes the source's ICC profile and orientation on.
A6. [test, high] Resizing a streamed 16000×16000 `Rgba8` source to 400×400 with `Lanczos3` through `ResamplingSink` rents under 8 MiB in total, counted through `CodecBuffers`' hooks; the source is 1,024,000,000 bytes. A 4000×16000 `Rgba8` source resized to 4000×4 rents under 4 MiB: at most seven float rows of the target width plus the two weight tables, at any ratio.
A7. [test, neg, high] A planar format, and `LinearLight` on a `Cmyk` or `Lab` format, are refused with the exception §3 names before any row is read; a token cancelled inside the inner sink's first `WriteRows` stops the resize with `OperationCanceledException` and the inner sink receives no further call.
A8. [test, high] The scalar, 128-bit and 256-bit paths of both convolution passes give byte-identical output on every resample corpus case, on the JIT and in the NativeAOT check app.
A9. [test, high] `ColorProfile.Parse` reads v2 and v4 gray, RGB, CMYK, Lab and XYZ profiles of the input, display, output and colour-space classes with matrix/tone-curve, `lut8`, `lut16`, `lutAToB` and `lutBToA` data, reporting version, class, colour space, connection space, header intent and description; the assertions of the existing `IccProfileReader` tests hold with `Read` replaced by `Parse`, except the two changes §4 states (the over-`MaxTags` exception type, and the gray profile's `kTRC` in place of placeholders).
A10. [test, neg, high] A device-link, abstract or named-colour profile, a version other than 2 or 4 and a colour space outside the five fail with `UnsupportedFormatException`; every profile of the malformed list fails with the exception type the list names; a profile over `MaxProfileBytes` or with more than `MaxTags` tags fails with `ImageLimitExceededException` before any allocation sized from it.
A11. [test, neg, high] Called on `ColorProfile.Parse` and `ColorTransform.Create` directly, every truncation of every corpus profile of at most 64 KiB and every single-byte corruption of the first 512 bytes of one matrix and one table profile either yields a usable result or throws a `FileFormatException` subclass: no other exception type, no call over 10 s, no allocation over four times the input plus the fixed table sizes.
A12. [test, medium] Every case of `conformance/icc` is within its tolerance of LittleCMS 2.19.1: 32 of 65,535 and 0.0005 on the precise path, one 8-bit level between matrix/tone-curve profiles, two 8-bit levels on the fast 8-bit path. Q: Is "within one 8-bit level of LittleCMS between matrix profiles and two levels through lookup tables" the fidelity bar you want, or must table profiles also be within one level?
A13. [test, medium] With default options a conversion uses the relative colorimetric intent with black point compensation; each of the four intents, with compensation on and off, is selectable and matches the corpus. Q: Is relative colorimetric with black point compensation (Photoshop's default) the right default, or should the default be perceptual (LittleCMS's and most thumbnailers')?
A14. [test, high] Transforms accept every interleaved `Gray`, `Rgb` (each channel order and alpha position), `Cmyk` (plain and `Inverted`) and `Lab` format at `UInt8`, `UInt16`, `Float16` and `Float32` on either side, carry alpha as §4 says for straight, premultiplied and absent alpha, and throw `ArgumentException` naming both when a format's colour model does not match its profile.
A15. [test, high] RGB to CMYK through a table-based output profile and CMYK to RGB through the same profile both match the corpus; a profile with no path for the side asked of it makes `Create` throw `UnsupportedFormatException`, and `CanBeSource` and `CanBeTarget` predict it.
A16. [test, high] `CodecRegistryColorExtensions.DecodeToProfile` of a JPEG with an embedded Adobe RGB profile and of a CMYK JPEG with an embedded table profile, target sRGB, returns the pixels `ColorTransform` gives for the plain decode, with `IccProfile` null; `ColorConverter.Convert` gives the same pixels from the decoded buffer.
A17. [test, neg, high] `CodecRegistry.DecodeToBuffer`, `Decode` and every codec return the same bytes as before this epic for every fixture: nothing converts colour unless a caller uses §2's colour entry points.
A18. [test, high] `ColorConvertingSink.Outcome` is `AssumedDefault` for an image with no profile, `ProfileIgnored` for a malformed profile, an unsupported kind and a profile whose colour space does not match the pixels, `FormulaCmyk` for CMYK pixels with no usable profile and no `DefaultCmykProfile` (output equal to `PixelConverter`'s), `AlreadyInTarget` when source and target are the same profile (rows identical), and with `StrictProfiles` the ignored cases throw instead.
A19. [test, high] `ToIcc()` of sRGB, Adobe RGB, Display P3 and `LabD50` parses back to a profile whose transforms equal the built-in's on the corpus sample set, LittleCMS reads each as the same colour space within the matrix tolerance, and `ToIcc()` of a parsed profile returns its original bytes.
A20. [test, high] The editor opens a CMYK JPEG, a gray PNG with a gray profile and an RGB image with a table-based profile by converting through the profile into sRGB, tags the document sRGB and reports one `ProfileConverted` warning; a matrix/tone-curve RGB profile is kept as the working profile exactly as today.
A21. [test, neg, high] Every existing engine colour, export and transform test passes with assertions on observable results unchanged (type renames aside), and an sRGB document's export bytes are identical to those before this epic for every format.
A22. [test, neg, high] An export preset written before this epic that names `Nearest`, `Bilinear`, `Bicubic` or `Lanczos3` loads with the same filter and exports the same bytes, and a preset naming `Box` or `Mitchell` round-trips.
A23. [test, high] Exporting a Display P3 document and a document holding an embedded matrix profile to JPEG, PNG and WebP with `ExportColorMode.Preserve` writes a file whose decoded `IccProfile` parses to the document's profile, under `MetadataPolicy.StripAll` as under `Preserve`; with `ConvertToSRgb` the file carries no profile; an export to a codec that cannot carry the profile writes the file and reports one `OperationWarning`.
A24. [test, high] `ResampleFilter.Box` and `Mitchell` resize a layer through the tile resampler with the weights of the shared kernel table, and `ResampleKernels.Evaluate` and `Radius` return the shared table's values for all six filters.
A25. [test, neg, high] No type in `Darkraise.Imaging.Resampling` or `Darkraise.Imaging.Color` references the document model (§2's list), and no type in `Darkraise.IO`, `Darkraise.Imaging.Pixels` or `Darkraise.Imaging.Codecs*` references either namespace, checked by the architecture test.
A26. [test, neg, high] At the epic's head, before the `icc-profile` campaign is recorded, `python3 tools/gates/fuzz_floor.py` names `icc-profile` and no other target as below its floor: the epic changed no file an existing fuzz target lists.
A27. [test, high] The fuzz target `icc-profile` is registered with its store, its seeds reach a transform, and its ledger holds a campaign of at least 3,660 seconds with no finding; `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A28. [test, medium] The six benchmark rows of §7 are registered with bar 2.0 and not gated, each run in the `self` compare mode, and a `bench=true` dispatch records all six. Q: Are `stb_image_resize2` (resize) and LittleCMS (colour) the native references you want the 2x speed bar measured against, recorded but not gated as the simple formats' rows are?
A29. [test, high] The NativeAOT check app holds checks for `Imaging.Resampling`, `Imaging.Color` and both convolution passes at every width, and passes on linux-x64 at both instruction-set builds and in the `aot=true` legs.
A30. [test, high] Every public type and member of `Imaging/Resampling` and `Imaging/Color` is documented with CS1591 an error in both folders, and the README's "Resampling" and "Colour management" samples equal the test bodies marked `// README:resampling` and `// README:colour`, which run.
A31. [test, high] `CorePortabilityTests` passes, the core project builds with zero warnings, every file adapted from LittleCMS opens with the origin header and `THIRD-PARTY-NOTICES.md` names Little CMS.
A32. [test, neg, high] Assigning or converting a document to a table-based RGB profile, registering one with `ColorEngine`, and opening a `.dfp` that holds one are refused as a gray or CMYK profile is today, and `RgbToXyz` and `Trc` of a profile that is not matrix/tone-curve RGB throw `InvalidOperationException`.

## Riskiest assumption

That a managed pipeline can reproduce LittleCMS's results through lookup-table profiles inside §6's tolerances: 32 of
65,535 on the precise path, and two 8-bit levels on the fast path. Matrix/tone-curve profiles are proven (the current
reader's answers were checked against LittleCMS 2.19.1, `IccProfileReader.cs:9-13`); table profiles, CMYK, the
intents' linking and black point detection are not, and the fidelity claim of the whole colour half rests on them.
Evidence: unverified — the plan's first task verifies it, with the reference tool, one generated CMYK table profile
and the precise path to sRGB over the corpus sample set at the four intents. A miss goes to the owner before any
other colour task.

## Critic findings

Architecture critic, 2026-12-08 (`dforge:judge-opus`): 0 Blocker, 6 High, 12 Medium, 6 Nit. Every High finding is
fixed in the text above; none is answered by keeping the design.

- High, fixed — §5 Open could not choose its sink before the decode and named an import policy that does not reach
  open: the flow is `Identify`, parse, then choose; the target is sRGB; the sink is an `IFormatChoosingSink`.
- High, fixed — one reader would admit table-based RGB profiles as working profiles: §5 Working profiles names the
  four gates, `RgbToXyz` and `Trc` throw, A32 added.
- High, fixed — the corpora did not fit the decode framework and a `manifest.json` would fail gate 3: §6 gives them
  `cases.json`, their own theories, schemas and the `values` kind.
- High, fixed — A9 contradicted A10 and the reader's deletion: §4 gives one tag rule and states the two test changes.
- High, fixed — the streaming bound grew with the vertical ratio: §3 accumulates on minification, seven rows at any
  ratio, and A6 states it.
- High, fixed — export under `MetadataPolicy.StripAll` stayed untagged: §5 Export writes the profile whatever the
  policy and warns when it cannot; A23 extended.
- Medium, fixed — the benchmark harness has no tolerance compare mode (§7's `self` mode, A28).
- Medium, fixed — the riskiest-assumption slice left out the fast path (§9 step 1).
- Medium, fixed — the fuzz target's `SourcePaths` took the whole `Imaging/Color` folder (§7).
- Medium, fixed — the resample corpus had no floor on exclusions (§6).
- Medium, fixed — `.dfp` stores no `ResampleFilter` and presets store it by name (A22, §5 Kernels).
- Medium — the matrix path "at any sample type" clamps and has no float tolerance.
- Medium — Decision 11: a built-in written by `ToIcc()` parses back as a different profile identity.
- Medium — `AlreadyInTarget` is undefined for an embedded sRGB profile, and every sink builds its transform anew.
- Medium — a conversion's outcome is not returned by `DecodeToProfile` or `Convert`, carries no reason, and
  `FormulaCmyk` mis-tags for a target other than sRGB.
- Medium — Decision 6: `Darkraise.Imaging.Color.PixelLayout` collides with `Darkraise.Imaging.Pixels.PixelLayout`.
- Medium — the `ResampleFilter` move breaks Windows-only code first compiled in the last task (the spec review's
  early CI question).
- Medium — Decision 14's list of containers that hold no profile does not match the engine's export formats.
- Nit — LittleCMS 2.19.1 is what `IccProfileReader.cs` names; that the release archive exists is unverified.
- Nit — Decision 7's reason for extension methods, and its pre-edit check being weaker than the gate.
- Nit — the shared kernel table's values for `Nearest` are not defined.
- Nit — the default target format is underspecified.
- Nit — `LinearLight` uses the sRGB curve whatever profile the buffer carries.
- Nit — the fuzz target's budgets and formats are not stated in the harness's terms.
