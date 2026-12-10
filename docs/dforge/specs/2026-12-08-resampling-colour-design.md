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

Early CI: midway — consented 2026-12-08

Worktree: in-place

The `Finish:` line follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch), not a
question. The other two lines are the owner's answers at the spec review (2026-12-08): the early run is one
`windows=true` dispatch on the pushed branch directly after §9 step 5, and the epic runs in place in the home
worktree on a branch cut from the local `master` commit that holds the simple-formats merge. The same review
confirmed A12, A13 and A28 and approved the spec to run unattended once that merge is done.

Rulings made while writing, not asked (the critic and Fable check them):

6. **Two homes, no new project.** Resampling is a new folder and namespace, `src/Darkraise/Imaging/Resampling`
   (`Darkraise.Imaging.Resampling`). Colour management goes into the existing `src/Darkraise/Imaging/Color`
   (`Darkraise.Imaging.Color`), whose public `ColorProfile`, `ColorTransform` and `ColorEngine` become the one colour
   API of the engine and of plain `PixelBuffer` callers; the parser and pipeline internals sit in `Color/Icc`
   (`Darkraise.Imaging.Color.Icc`, internal types only). Both namespaces sit above the codec module: they may
   reference `Darkraise.IO`, `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Codecs`, `Darkraise.Imaging.Primitives`,
   the `FileFormatException` family and, for the existing `ColorPolicies`, `ImportWarning`; they reference nothing of
   the document model, and the codec module still references neither (§2). `Darkraise.Imaging.Resampling` may
   reference `Darkraise.Imaging.Color` for the sRGB transfer function only (`Srgb`, `SrgbTransfer`);
   `Darkraise.Imaging.Color` never references `Darkraise.Imaging.Resampling`.
7. **Frozen files.** No file a fuzz target lists in its `SourcePaths` changes: among them `PixelBuffer.cs`,
   `PixelConverter*.cs`, `PixelFormat.cs`, `SampleDepth.cs`, `SimdOps.cs`, `SimdSupport.cs`, `DecodeLimits.cs`,
   `DecodeRequest.cs`, `ImageInfo.cs`, `ImageHeader.cs`, `IPixelSink.cs`, `FileFormatException.cs`, everything under
   `Codecs/<Format>/` and `src/Darkraise/IO/`. Each such edit would cost every listing target a one-hour campaign.
   Consequences: Lab and XYZ conversion live in the colour module, not in `PixelConverter` (the primitives spec left
   Lab to R32); no new exception type is added (the existing `MalformedFileException`, `UnsupportedFormatException`
   and `ImageLimitExceededException` serve); colour entry points on `CodecRegistry` are extension methods in
   `Darkraise.Imaging.Color`, because the codec module may not reference that namespace. After each task
   `python3 tools/gates/fuzz_floor.py` runs, and the task stops when it names a target other than `icc-profile` (a
   search for a file name cannot see a directory entry such as `Codecs/Jpeg` in a target's list).
8. **References.** Colour: LittleCMS 2.19.1 (the version the current `IccProfileReader` was checked against), built
   from its release archive, pinned by URL and SHA-256 in `conformance/icc/source.json`. Resampling:
   `stb_image_resize2.h`, pinned by commit and SHA-256 in `conformance/resample/source.json`, with Lanczos3 supplied
   through its filter callbacks. R4 and R5 name no native for either service, so the corpora's references serve both
   fidelity and speed. The resampling kernels are defined by formula in §3; the reference checks the implementation,
   and a case where its conventions differ from §3's formulas is excluded with its reason and a hand-computed test
   (§6).
9. **Defaults.** `ResampleOptions.Filter` is `Lanczos3` and `LinearLight` is false (what darkcloud's ImageSharp
   resize does today is gamma-space bicubic; a caller passes `Bicubic` to keep that look). Colour conversion defaults
   to the relative colorimetric intent with black point compensation on; the owner confirmed that default at the spec
   review (A13).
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
    offer today, and the export dialog shows no selected filter for a preset naming `Box` or `Mitchell`
    (`ExportAsDialog.View.cs:147`); both are one deferred row, so no screen changes and dforge:ui-ux does not apply.
14. **Out of this epic, each a deferred register row:** device-link, abstract and named-colour profiles;
    `multiProcessElementsType` (D2Bx/B2Dx) pipelines, where the integer A2B/B2A tags the ICC specification requires
    beside them are used; ICC v5 (iccMAX); gamut-check and proofing transforms; profiles synthesised from PNG gAMA,
    cHRM, sRGB and cICP chunks or from EXIF `ColorSpace` (the metadata epic, R34, exposes them); resampling planar
    YCbCr (M11 video); EXIF orientation as a pixel operation (R33's "orient"); resize-mode arithmetic (fit, cover,
    pad: R33); the editor's dialogs offering Box and Mitchell, and the export dialog selecting them for a preset
    that names one; converting to sRGB automatically an export of a non-sRGB document through a codec whose
    `MetadataSupport` lacks `IccProfile` (TIFF through WIC today; the JPEG, PNG, WebP and GIF codecs all declare
    it), which is written untagged with §5's warning; a PSD's embedded profile (the PSD reader reports none and
    decodes RGB only) and a CMYK or gray TIFF decoded by WIC, neither converted through its profile; conversion on
    open into a host-chosen working profile (`OpenOptions`); Place converting a source into the target document's
    profile (it does not for RGB sources today either); reuse of a built transform across images and frames, and
    treating a foreign profile numerically equal to the target as `AlreadyInTarget` (R33); `ColorModel.Xyz`
    replacing the `Rgb`-model stand-in for XYZ samples when `PixelFormat.cs` next changes; bmpsuite `q/rgb24prof2`
    as a colour-applied case (simple-formats register row 51).
15. **Target on open, the tag limit and export under `StripAll`** (ruled while answering the critic). Conversion on
    open targets sRGB, the working profile such a document gets today, because no import policy reaches the open
    path (§5). A profile declaring more than `MaxTags` tags fails with `ImageLimitExceededException`, which changes
    one existing test's expected type (§4). A non-sRGB export carries its profile under `MetadataPolicy.StripAll`
    too (§5).

CI: a push run covers linux-x64 only; Windows (the editor and Win32UI suites) and macOS run from `ci.yml` dispatch
inputs, which the plan's last task uses; one `windows=true` dispatch runs early, directly after §9 step 5 (the
`Early CI:` line above).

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
`Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` still reference neither namespace.
`Darkraise.Imaging.Resampling` references `Darkraise.Imaging.Color` for `Srgb` and `SrgbTransfer` only, and
`Darkraise.Imaging.Color` never references `Darkraise.Imaging.Resampling`; the same test holds that direction.
`Imaging/Resampling` and `Imaging/Color` each get an `.editorconfig` making CS1591 an error; the existing public
types of `Imaging/Color` are documented in this epic (gate 8).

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
  the built-ins gain `ColorProfile.LabD50`. `IccBytes` keeps today's meaning (empty for a built-in).
  `IsMatrixShaper` is true only for an RGB profile with its three colourants. `RgbToXyz` and `Trc` throw
  `InvalidOperationException` on a profile whose `IsMatrixShaper` is false: they hold no placeholder, and a gray
  profile's `kTRC` is read through an internal member. `Parse` returns the built-in instance itself (same `Id`,
  empty `IccBytes`) when its input equals that built-in's `ToIcc()` bytes.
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
  ColorConversionOptions? options = null, CancellationToken cancellationToken = default)`, and an overload that
  adds `out ColorConversionOutcome outcome` after `target`.
- `sealed class ColorConvertingSink : IFormatChoosingSink` (it chooses the image's native format):
  `new ColorConvertingSink(IPixelSink inner, ColorProfile target, ColorConversionOptions? options = null)`, with
  `ColorConversionOutcome Outcome` and `string? IgnoredProfileReason`, both set at `Begin`: the reason is the
  swallowed exception's message or the mismatch named, and null when no embedded profile was set aside.
- `enum ColorConversionOutcome { Converted, AlreadyInTarget, AssumedDefault, ProfileIgnored, FormulaCmyk }`.
- `static class CodecRegistryColorExtensions`: `PixelBuffer DecodeToProfile(this CodecRegistry registry,
  IByteSource source, ColorProfile target, DecodeRequest? request = null, ColorConversionOptions? options = null,
  string? extensionHint = null, CancellationToken cancellationToken = default)`, and an overload that adds
  `out ColorConversionOutcome outcome` after `target`. `extensionHint` goes to `CodecRegistry.Decode`, as `DecodeToBuffer` has it,
  so a format detected only with its extension (TGA) decodes through the method.
- `ColorTransformKey` becomes `(ColorProfileId From, ColorProfileId To, PixelFormat Format)` and the public enum
  `Darkraise.Imaging.Color.PixelLayout` is removed: it collides with `Darkraise.Imaging.Pixels.PixelLayout` for a
  caller that imports both namespaces. Its 22 uses are in eight portable files of `src/Darkraise/Imaging` and
  `tests/Darkraise.Tests`, so the dev host compiles all of them.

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
`ResampleKernel` holds these once; the engine's `ResampleKernels.Radius` and `Evaluate` call it (§5). For `Nearest`
the table returns what the engine's returns today (`Transforms/ResampleKernels.cs`: radius 0, the triangle's value),
so the tile resampler's bytes cannot change; `Resampler` and `ResamplingSink` do not use the table for `Nearest`.

**Pixels.** Accepted formats: every interleaved `Gray`, `Rgb` (any channel order, alpha first or last), `Cmyk` and
`Lab` format at `UInt8`, `UInt16`, `Float16` or `Float32`, alpha `None`, `Straight` or `Premultiplied`. A planar
format is refused, naming it (`Supports` answers first): `Resampler.Resize` checks the buffer's format before it
creates the sink and throws `NotSupportedException`, and `ResamplingSink.Begin` throws `CodecUnavailableException`,
as `ConvertingSink.Begin` does for a missing conversion, because `CodecRegistry.Decode` wraps any exception a sink
raises that is not a `FileFormatException` into `CodecFaultException`. An argument error that does not depend on the
image is thrown by the sink's constructor. The output has the source's format, ICC profile and orientation. Work is
in 32-bit float per channel:

1. decode to float (integers divided by their maximum);
2. with `LinearLight`, each colour channel (never alpha) goes through the inverse sRGB transfer function
   (IEC 61966-2-1); `LinearLight` with a `Cmyk` or `Lab` format throws `ArgumentException` from `Resize` and
   `CodecUnavailableException` from the sink's `Begin`; a caller whose pixels are in another space converts them
   first (§4). The flag's documentation states that it assumes sRGB-encoded samples whatever `IccProfile` the buffer
   carries, and that for a `Premultiplied` format the transfer function is applied to the stored, premultiplied
   values;
3. a straight-alpha format is premultiplied (premultiplied and alpha-less formats are filtered as they are);
4. the horizontal pass, then the vertical pass;
5. a straight-alpha format is divided by alpha (alpha 0 gives colour 0), linear light is re-encoded, values are
   clamped to the sample range for integer formats (floats keep overshoot) and rounded half to even.

**Streaming.** `ResamplingSink` resizes what the codec delivers: at `Begin` it reads `ImageHeader.Extent` as the
source rectangle, builds both axes' weight tables and calls `inner.Begin` with the target size (`Extent` the whole
target, format, profile and orientation passed on). Each `WriteRows` band is filtered horizontally into
float rows at the target width. The sink keeps one source row and at most eight filtered rows at
any ratio. When the height is kept or enlarged it holds the last `2r + 1` filtered source rows and gathers each
output row from them. When the height is reduced it holds one accumulator row for each output row still open and
adds every filtered source row into them with its weight; a source row touches at most `ceil(2r) + 1` output rows,
and an output row is emitted when the last source row of its support has arrived. Beside those rows the sink holds
the two weight tables, at most `(2r + 2)·max(W, w)` and `(2r + 2)·max(H, h)` weights, so its memory grows with the
widths and heights and never with a pixel count or with the ratio: a 65,535×65,535 source resized to 65,535×1 holds
at most eight filtered rows. Its buffers come from `CodecBuffers`, each rented once at `Begin`, and return on `Dispose` or after the
last row.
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
  side (Transforms). A `lut8Type`, `lut16Type`, `lutAToBType` or `lutBToAType` tag inside the profile whose grid,
  channel counts or embedded curve sizes do not fit its bytes is malformed; a colourant, tone-curve or description
  tag whose own sizes do not fit keeps today's answer (unsupported, sRGB's curve, the default name), and a curve
  that evaluates to a non-finite value stays malformed.
- The assertions of the existing reader tests hold with `IccProfileReader.Read` replaced by `ColorProfile.Parse`,
  with two stated changes (A9): `bad-too-many-tags.icc` fails with `ImageLimitExceededException` instead of
  `MalformedFileException`, because the tag count is now a caller-settable limit (below), and the gray-profile test
  asserts the `kTRC` curve and that `RgbToXyz` throws, where it pinned placeholders.

**Untrusted input (R2, gate 7).** A profile larger than `MaxProfileBytes`, or declaring more than `MaxTags` tags,
fails with `ImageLimitExceededException` before anything is allocated for it. Every table the parser allocates is
sized from bytes it has bounds-checked inside the profile, so no allocation sized from the profile exceeds four times
the profile size, and every other table has a fixed size (a tabulated curve is 8,193 floats, `ToneCurve.cs`; a
transform's precomputed tables, below). The token is checked once per tag while parsing and once per
band of at most 256 rows while transforming. Every failure is a `FileFormatException` subclass.

**Transforms.** `ColorTransform.Create` links source device values to the connection space and on to target device
values:

- Source side: the `A2B` table of the intent, falling back as LittleCMS does (the requested intent's tag, then
  `A2B0`, then the matrix and curves); a gray profile uses `kTRC`. Target side: the matching `B2A` table with the same
  fallback, or the inverted matrix and curves; a gray target is the inverse of `kTRC` applied to the connection
  space's luminance, as LittleCMS's gray output is. A profile with no path for its side (an input-class table
  profile with no `B2A` as a target) throws `UnsupportedFormatException`; `CanBeSource` and `CanBeTarget` answer first.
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

1. *Matrix*: both profiles are matrix/tone-curve RGB profiles, both formats are `UInt8` or `UInt16`, the intent is
   not absolute colorimetric unless both media white points are equal, and black point compensation is off or
   changes nothing (both detected black points are zero). Today's `ColorTransform` arithmetic exactly (decode
   through the source curve, 3×3 matrix, clamp, encode through the target curve), so the engine's pinned bytes hold;
   input curves are tabulated per sample value, which changes no result.
2. *Fast 8-bit*: any other case when both formats are `UInt8`. A precomputed table over the source cube (33 points
   per axis for three inputs, 17 for four), built with the precise path and interpolated as above; a one-input
   (gray) source uses a 256-entry table holding the precise path's result for every sample value, so it carries no
   interpolation error. Its tables are at most 17⁴·4 floats.
3. *Precise*: every remaining case (a 16-bit format on either side of a pair the matrix path does not take, and
   every float format): the linked stages in 32-bit float per pixel, unclamped for float formats where LittleCMS's
   float pipeline is.

**Applying it.**

- `ColorConvertingSink` resolves the source profile at `Begin`: the header's ICC bytes parsed under
  `options.Limits`; when absent, malformed, over a limit of `ColorProfileLimits`, of an unsupported kind or not
  matching the pixel format's colour model, the default of Decision 10 (`StrictProfiles` rethrows the parse or limit
  failure and throws `UnsupportedFormatException` for a mismatch). `Outcome` says which: `Converted`,
  `AlreadyInTarget` (rows pass through untouched), `AssumedDefault` (no profile), `ProfileIgnored` (unusable
  profile), `FormulaCmyk`; when several apply, the one reported is the first of `FormulaCmyk`, `ProfileIgnored`,
  `AssumedDefault`, so CMYK pixels with a malformed profile report `FormulaCmyk` with `IgnoredProfileReason` set.
  `AlreadyInTarget` means the source and target profiles have equal `ColorProfile.Id` (a file this library wrote
  matches its built-in: Writer, below); an embedded profile with any other id converts and reports `Converted`, and
  each `Begin` builds its transform. The ink formula's result is sRGB, converted on to the target when the target is
  not sRGB, so no formula output is tagged with another profile.
- The inner sink's header carries the target format and the target profile's bytes from `ToIcc()`, or null when the
  target is the built-in sRGB. With `TargetFormat` null the target format has the source's sample type (`UInt16` for
  an XYZ target from a `UInt8` source), the source's channel order and alpha position when both are `Rgb`-model and
  R, G, B order otherwise, and the source's alpha mode with alpha last wherever the source has alpha.
- A planar source is refused in `Begin` with `CodecUnavailableException` (§3 gives the reason); the caller puts a
  `ConvertingSink` first.
- `CodecRegistryColorExtensions.DecodeToProfile` decodes through a `ColorConvertingSink` into a `BufferSink`.
- `ColorConverter.Convert` does the same for a buffer, reading `source.IccProfile`; it checks the buffer's format
  before it creates the sink and throws `NotSupportedException` for a planar one.

**Writer.** `ToIcc()` returns the original bytes of a parsed profile and, for a built-in, a v4 display profile with
`desc`, `cprt` (ICC.1 requires it), `wtpt`, `chad`, the three colourants and parametric curves (`LabD50`: a v4 Lab
colour-space profile with identity tables). A built-in's bytes are stable: a fixed creation date and zero creator and
profile-id fields. `ColorProfile.Parse` of those bytes returns the built-in instance itself, so a Display P3 document
exported and reopened keeps the built-in profile.

## 5. The editor's engine

- **One reader.** `IccProfileReader.cs` is deleted. `ColorEngine.LoadProfile` and `RegisterProfile` call
  `ColorProfile.Parse`; `GetTransform(ColorTransformKey)`, whose key now names a `PixelFormat` (§2), builds through
  `ColorTransform.Create` for `Bgra8` and `Bgra16` with `RelativeColorimetric` and `BlackPointCompensation` false,
  which takes the matrix path and keeps today's arithmetic for every pair of working profiles, so every pinned
  export and colour test passes unchanged (A21).
- **Working profiles.** A working profile must be a matrix/tone-curve RGB profile. Today the reader enforces that by
  refusing every other profile; with one reader that parses table profiles, each gate that tests
  `ColorSpace == Rgb` tests `IsMatrixShaper` instead: `DocumentManager.ResolveEmbeddedProfile`,
  `ProfileCommandRules.RequireAssignable` (assign and convert), `DfpReader`'s profile registration, and
  `ColorEngine.RegisterProfile` and `EnsureRegistered`, which throw `UnsupportedFormatException` for any other
  profile. Assigning or converting to a table-based RGB profile is refused as a gray or CMYK profile is today (A32),
  so `Document`, `CommitDevelopCommand` and `DevelopThumbnailRenderer` never read `RgbToXyz` of a profile without
  one. A `.dfp` that holds a table-based RGB, gray or CMYK profile still opens: the profile is not registered
  (`RegisterProfile` throws `UnsupportedFormatException`, which `DfpReader` already catches) and the document's
  transforms fall back to sRGB, as for an unparseable profile. A gray profile registers today, so this is a change
  for a `.dfp` holding one.
- **Open and Place.** `DocumentManager.DecodeToSurfaceAsync`, the one decode Open and Place share, calls
  `Codecs.Identify` before the decode, under the decode request's limits (it returns the ICC bytes and the pixel
  format without decoding), and parses the profile. When there is none, when it is a matrix/tone-curve RGB profile,
  or when it does not parse, the decode runs through today's sink and nothing changes. When it is a gray, CMYK, Lab
  or XYZ profile that matches the pixels, or a table-based RGB profile, the decode runs through a
  `ColorConvertingSink` placed in front of the engine's `TileRasterSink`, with `TargetFormat` `Bgra16` when
  `Identify`'s `PixelFormat.SampleType` is `UInt16` and `Bgra8` otherwise (the choice `TileRasterSink.AsCodecSink`
  makes today). Its target is sRGB, the profile such a document is tagged with today: no import policy reaches
  open, and `OpenOptions.ConvertToWorkingProfile` stays the unread seam it is. The document is tagged sRGB and gets
  one `ImportWarning` of the new kind `ProfileConverted` naming the source profile (the kind is appended after
  `RecoveredCorruptData`, so no existing member's value moves). A placed file is converted to sRGB the same way and
  `PlacedSourceResult.Warnings` carries the warning; Place does not convert a source into the target document's
  profile, as it does not for RGB sources today (Decision 14).
  `ColorConvertingSink` is an `IFormatChoosingSink` that chooses the image's native
  format, so a decoder that offers formats delivers the samples the profile describes. Outcomes `ProfileIgnored` and
  `FormulaCmyk` keep today's result (sRGB tag, `PixelConverter`'s formula). A PSD opens through its own reader and a
  WIC decode delivers RGB whatever the file holds (§1); neither changes.
- **Export.** `ExportService` writes the profile of the exported pixels whenever that profile is not sRGB, whatever
  `MetadataPolicy` says: a profile is part of what the pixels mean, so `StripAll` removes EXIF, XMP and IPTC and
  keeps it. The profile is the document profile's `ToIcc()` under `ExportColorMode.KeepWorkingProfile`, and none
  after `ConvertToSRgb`; a document profile id that `ColorEngine.TryGetProfile` cannot resolve is exported without a
  profile, as its transforms already treat it as sRGB. An sRGB export's bytes are unchanged. When the codec's
  `MetadataSupport` lacks `IccProfile` (TIFF through WIC today), or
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
Each corpus has a register asset (`conformance.icc`, `conformance.resample`) with gate `commit`, keeps its profiles
and sample files under `cases/` and `references/` so `.gitattributes` puts them in LFS, and its theory honours
`DARKRAISE_CONFORMANCE_GATES` as the decode theory does. The `references` job's three steps that look for a
committed corpus (`Committed corpus`, `Generate twice`, `Verify against the committed corpus`) test for
`manifest.json` or `encode.json` today, so they gain `cases.json`: without it a `:verify` dispatch of either corpus
fails with `no committed corpus to verify`, and the corpus's LFS files are not fetched.

Schemas. An `icc` case is `{id, source, target, intent, bpc, sourceFormat, targetFormat, path, samples, expected}`,
plus `fast8Class` on a `fast8` case of a named class of pair: `path` is `matrix`, `fast8` or `precise` and names the
tolerance row, and `fast8Class` the row `fast8:<class>` instead; `samples` and `expected` are raw little-endian
files of 16-bit or 32-bit float values (`.u16`, `.f32`). A `resample` case is `{id, source, filter, linearLight,
format, sourceSize, targetSize, expected}`, `source` and `expected` raw sample files at the format's depth. Each
`cases.json` holds its `tolerances` object, keyed by path (`icc`) or by depth (`resample`), with the values below
(`tolerances.json` is read only for directories with a `manifest.json`).

**`conformance/icc`** (`icc_generate.py`, `icc_reference.c` over LittleCMS 2.19.1). Profiles: generated through
LittleCMS's API so no licence question arises — v2 and v4 RGB matrix profiles with gamma, each parametric type and
sampled curves; gray; Lab v2 and v4; table-based RGB and CMYK profiles (`lut8`, `lut16`, `lutAToB`/`lutBToA`) built
from an analytic ink model — plus three public sets, each recorded with its licence in `source.json`: the ICC's
`sRGB_v4_ICC_preference.icc` and `sRGB2014.icc`, and the CC0 Compact-ICC-Profiles; a file whose licence the corpus
task cannot confirm allows redistribution is left out. Cases: profile pairs × the four intents × black point compensation on and off × sample sets (a
grid over the device cube, the corners and 4,096 seeded random values). Expected values: LittleCMS with
`cmsFLAGS_NOOPTIMIZE` at 16-bit and float formats. Tolerances: the precise path, 32 of 65,535 at 16 bits and 0.0005 in
float; the matrix path, one 8-bit level and 257 of 65,535; the fast 8-bit path, two 8-bit levels of the 16-bit
expected value rounded to 8 bits, except for four named classes of pair, each held to its measured worst case (owner
decision, 2026-12-09; the first rule that holds names the class, from LittleCMS's facts of the two profiles, where a
table profile is one that is not gray and not matrix/tone-curve): a table target, 14 levels; a Lab source, 4; a table
source, 7; the absolute intent between different media white points, 4. LittleCMS's own optimized 8-bit transforms
were measured on the same cases and are no closer (106 of 211 cases over two levels, against the engine's 86). A test
holds the list of classes and their bounds, and each case's class to its profiles.
A second, hand-written list holds malformed profiles (truncations, offsets past the end, oversized grids, wrong
channel counts) with the exception type each must raise.
The Lab and XYZ profiles LittleCMS's API creates (`cmsCreateLab2Profile`, `cmsCreateLab4Profile`,
`cmsCreateXYZProfile`) are abstract-class, which §4 refuses (an inference §9 step 1 confirms), so `icc_generate.py`
sets their device class to colour-space before saving the corpus copies, the reference tool computes the expected
values from those saved files, and the malformed list gains one abstract-class Lab profile expected as
`UnsupportedFormatException`.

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
  with it as source to sRGB and as target from sRGB at each intent it supports and convert 64 fixed pixels, at
  `UInt16` for every intent and at `UInt8` for one, so the precise path and the fast table builder both run without
  eight table builds per input. The oracle accepts a result or a `FileFormatException` subclass, no allocation over
  four times the input plus the fixed table sizes, and no call over 10 s. Its budgets are stated as `FuzzBudgets`:
  it parses under a `ColorProfileLimits.MaxProfileBytes` the target fixes, `HeapCeiling` is four times that plus the
  fixed table bytes of the transforms one run builds (a number the target's file states), and `MaxRequest` and
  `BufferBudget` bound the `CodecBuffers` rents of converting 64 pixels. Seeds: the corpus profiles and the malformed
  list. Its `SourcePaths` are `Imaging/Color/Icc`, the files of `Imaging/Color` the parser and transforms use (named
  one by one in the plan, not the folder, which also holds the editor's colour maths) and the shared files it reaches.
  One 61-minute campaign in the last task. The resampler parses no external input and gets no target.
- **Benchmarks (R4).** Six rows, bar 2.0, not gated: `resample.lanczos3.down` (`Rgba8` 4000×3000 to 800×600),
  `resample.bicubic.down.linear` (the same with linear light) and `resample.mitchell.up` (800×600 to 2000×1500)
  against `stb_image_resize2.h`; `colour.rgb.matrix` (`Rgb8` Adobe RGB to sRGB, 12 megapixels), `colour.cmyk.table`
  (`Cmyk8` through a table profile to sRGB `Rgb8`) and `colour.rgb.table16` (`Rgb16` through a table profile)
  against LittleCMS with its default flags. The harness compares the two sides' checksums exactly (`tools/benchmarks/run.py` allows only
  `exact`), and these rows' sides differ within §6's tolerances by design, so the rows run in a new compare mode
  `self`: each side's checksum must repeat across its own rounds and the sides are not compared, fidelity being the
  corpora's job. Both sides checksum the raw bytes of their output buffer for `Rgba8`, `Rgb8` and `Rgb16`, because
  `tests/Darkraise.Benchmarks/Checksum.cs` accepts `Rgba8` only and the `self` mode needs a checksum for the `Rgb8`
  and `Rgb16` rows. The corpus assets `benchmark.resample` and `benchmark.colour` are generated, and the natives are
  §6's two reference builds.
- **NativeAOT (R58).** `Darkraise.AotTests` gains module checks for `Imaging.Resampling` and `Imaging.Color` and SIMD
  checks for the two convolution passes at scalar, 128-bit and 256-bit widths; `ModuleGuardTests` and
  `SimdGuardTests` pass; `--minimum-expected-checks` rises at its four places.
- **Documentation (R7, gate 8).** `src/Darkraise/Imaging/README.md` gains "Resampling" and "Colour management"
  sections whose samples equal the test bodies marked `// README:resampling` and `// README:colour`; `CHANGELOG.md`
  records the `ResampleFilter` move, the `ColorTransformKey` change with the removal of
  `Darkraise.Imaging.Color.PixelLayout`, and the new API; `CLAUDE.md`'s 1a and Imaging lines name the two modules.

## 8. Testing

Unit tests hold the formulas: kernel values and radii at hand-computed points, weights summing to one, a constant
image staying constant under every filter and scale, the copy at equal size, the premultiplied and linear-light
examples of A3 and A4, sink and buffer equality under every row chunking, cancellation, and the format refusals.
Colour unit tests hold each tag type's parsing on hand-built bytes, each refusal, the Lab encodings, alpha carriage,
each `Outcome`, the writer's round trip and the three paths' selection. The corpora run in the conformance theory
(`Category=Conformance`). The engine's existing colour, export and transform tests are the regression net and change
only where a type was renamed. Windows-only tests (`Darkraise.Win32UI.Tests`, the editor suite) are not built on the
dev host; the `windows=true` dispatch after §9 step 5 and the last task's run them.

## 9. Plan shape

1. The riskiest-assumption slice: the LittleCMS reference tool, one generated CMYK table profile, and the precise
   path from it to sRGB, compared under §6's tolerance, and the 17⁴ fast table built from that path, measured against
   the two-level bar. A miss stops for the owner, and so does a LittleCMS archive that cannot be fetched at its
   pinned URL with its SHA-256, before any other task (that a 2.19.1 release archive exists is unverified: only
   `IccProfileReader.cs` names that version). The slice also confirms the device class of the Lab and XYZ profiles
   LittleCMS's API creates (§6).
2. The resampling reference tool and its convention record (§6); a header that cannot be fetched at its pin stops
   for the owner the same way.
3. Colour: reader, linking, intents and black point compensation, the three paths, formats and alpha, the writer,
   the sink and entry points.
4. Resampling: kernel table, scalar passes, sink, SIMD.
5. The engine: reader swap, open, export, kernel table, the enum move and the rename; then the early CI run, one
   `windows=true` dispatch on the pushed branch, because the dev host builds none of the Windows-only code this
   step changes.
6. Corpora, fuzz target, benchmark rows, NativeAOT checks, documentation.
7. CI evidence: merge `master`, push, `references=icc:verify` and `references=resample:verify`, `corpus=true`,
   `windows=true`, `macos=true`, `aot=true`, `bench=true`, the `icc-profile` campaign.

## Acceptance

A1. [test, high] `Resampler.Resize` produces, for each of `Nearest`, `Box`, `Bilinear`, `Bicubic`, `Mitchell` and `Lanczos3`, the weights §3's formulas give: kernel values at hand-computed points match to 1e-12, and every case of `conformance/resample` not listed in `excluded` is within its tolerance of the reference.
A2. [test, high] A resize to the source's own size returns the source's pixels unchanged for every filter, and a constant-colour image stays that colour exactly under every filter and scale for every accepted integer format, and within 1e-5 relative of its colour for the `Float16` and `Float32` formats.
A3. [test, high] A straight-alpha image whose left half is transparent red (alpha 0) and right half opaque blue, halved in width with `Bilinear`, has no red in any output pixel: colour is weighted by alpha, and a fully transparent output pixel has colour 0.
A4. [test, high] A `Gray8` checkerboard of single pixels of 0 and 255, halved in both axes with `Box`, gives 128 in every output pixel without `LinearLight` and 188 with it.
A5. [test, high] `ResamplingSink` delivers the same bytes as `Resampler.Resize` for the same input whether the source rows arrive one at a time, in bands of 7 or in one call, and passes the source's ICC profile and orientation on.
A6. [test, high] Resizing a streamed 16000×16000 `Rgba8` source to 400×400 with `Lanczos3` through `ResamplingSink` rents under 8 MiB in total, counted through `CodecBuffers`' hooks; the source is 1,024,000,000 bytes. A 4000×16000 `Rgba8` source resized to 4000×4 rents under 4 MiB: one source row and at most eight filtered rows of the target width plus the two weight tables, at any ratio.
A7. [test, neg, high] A planar format, and `LinearLight` on a `Cmyk` or `Lab` format, are refused before any row is read, with `NotSupportedException` and `ArgumentException` from `Resampler.Resize` and with `CodecUnavailableException` from `ResamplingSink.Begin`; a token cancelled inside the inner sink's first `WriteRows` stops the resize with `OperationCanceledException` and the inner sink receives no further call.
A8. [test, high] The scalar, 128-bit and 256-bit paths of both convolution passes give byte-identical output on every resample corpus case, on the JIT and in the NativeAOT check app.
A9. [test, high] `ColorProfile.Parse` reads v2 and v4 gray, RGB, CMYK, Lab and XYZ profiles of the input, display, output and colour-space classes with matrix/tone-curve, `lut8`, `lut16`, `lutAToB` and `lutBToA` data, reporting version, class, colour space, connection space, header intent and description; the assertions of the existing `IccProfileReader` tests hold with `Read` replaced by `Parse`, except the two changes §4 states (the over-`MaxTags` exception type, and the gray profile's `kTRC` in place of placeholders).
A10. [test, neg, high] A device-link, abstract or named-colour profile, a version other than 2 or 4 and a colour space outside the five fail with `UnsupportedFormatException`; every profile of the malformed list fails with the exception type the list names; a profile over `MaxProfileBytes` or with more than `MaxTags` tags fails with `ImageLimitExceededException` before any allocation sized from it.
A11. [test, neg, high] Called on `ColorProfile.Parse` and `ColorTransform.Create` (with `UInt16` formats) directly, every truncation of every corpus profile of at most 64 KiB and every single-byte corruption of the first 512 bytes of one matrix and one table profile either yields a usable result or throws a `FileFormatException` subclass: no other exception type, no call over 10 s, no allocation over four times the input plus the fixed table sizes.
A12. [test, confirmed] Every case of `conformance/icc` is within its tolerance of LittleCMS 2.19.1: 32 of 65,535 and 0.0005 on the precise path, one 8-bit level between matrix/tone-curve profiles, two 8-bit levels on the fast 8-bit path, or for a case of one of §6's four named classes of pair its class's bound (14, 4, 7 and 4 levels; owner decision 2026-12-09).
A13. [test, confirmed] With default options a conversion uses the relative colorimetric intent with black point compensation; each of the four intents, with compensation on and off, is selectable and matches the corpus.
A14. [test, high] Transforms accept every interleaved `Gray`, `Rgb` (each channel order and alpha position), `Cmyk` (plain and `Inverted`) and `Lab` format at `UInt8`, `UInt16`, `Float16` and `Float32` on either side, carry alpha as §4 says for straight, premultiplied and absent alpha, and throw `ArgumentException` naming both when a format's colour model does not match its profile.
A15. [test, high] RGB to CMYK through a table-based output profile, CMYK to RGB through the same profile and RGB to gray through a gray profile all match the corpus; a profile with no path for the side asked of it makes `Create` throw `UnsupportedFormatException`, and `CanBeSource` and `CanBeTarget` predict it.
A16. [test, high] `CodecRegistryColorExtensions.DecodeToProfile` of a JPEG with an embedded Adobe RGB profile and of a CMYK JPEG with an embedded table profile, target sRGB, returns the pixels `ColorTransform` gives for the plain decode, with `IccProfile` null; `ColorConverter.Convert` gives the same pixels from the decoded buffer.
A17. [test, neg, high] `CodecRegistry.DecodeToBuffer`, `Decode` and every codec return the same bytes as before this epic for every fixture: nothing converts colour unless a caller uses §2's colour entry points.
A18. [test, high] `ColorConvertingSink.Outcome` is `AssumedDefault` for an image with no profile; `ProfileIgnored`, with `IgnoredProfileReason` set, for a malformed profile, a profile over `MaxProfileBytes` or `MaxTags`, an unsupported kind and a profile whose colour space does not match the pixels; `FormulaCmyk` for CMYK pixels with no usable profile and no `DefaultCmykProfile`, a malformed profile included (for an sRGB target the output equals `PixelConverter`'s, for another target that output converted from sRGB); `AlreadyInTarget` when source and target have the same `ColorProfile.Id` (rows identical) and `Converted` for an embedded profile with any other id; the `out` overloads of `DecodeToProfile` and `ColorConverter.Convert` return the same value; and with `StrictProfiles` the ignored cases throw instead.
A19. [test, high] `ToIcc()` of sRGB, Adobe RGB, Display P3 and `LabD50` returns the same bytes on every call and parses back to the built-in itself, LittleCMS reads the written bytes as the same colour space within the matrix tolerance, and `ToIcc()` of a parsed profile returns its original bytes.
A20. [test, high] The editor opens a CMYK JPEG, a gray PNG with a gray profile and an RGB image with a table-based profile by converting through the profile into sRGB, tags the document sRGB and reports one `ProfileConverted` warning; placing such a file converts it the same way and `PlacedSourceResult.Warnings` carries the warning; a matrix/tone-curve RGB profile is kept as the working profile exactly as today.
A21. [test, neg, high] Every existing engine colour, export and transform test passes with assertions on observable results unchanged (type renames aside), and an sRGB document's export bytes are identical to those before this epic for every format.
A22. [test, neg, high] An export preset written before this epic that names `Nearest`, `Bilinear`, `Bicubic` or `Lanczos3` loads with the same filter and exports the same bytes, and a preset naming `Box` or `Mitchell` round-trips.
A23. [test, high] Exporting a Display P3 document and a document holding an embedded matrix profile to JPEG, PNG, WebP and GIF with `ExportColorMode.KeepWorkingProfile` writes a file whose decoded `IccProfile` parses to the document's profile, under `MetadataPolicy.StripAll` as under `Preserve`; with `ConvertToSRgb` the file carries no profile; a document whose profile id does not resolve is exported without one; an export to a codec that cannot carry the profile (TIFF through WIC, in the Windows suite) writes the file and reports one `OperationWarning`.
A24. [test, high] `ResampleFilter.Box` and `Mitchell` resize a layer through the tile resampler with the weights of the shared kernel table, and `ResampleKernels.Evaluate` and `Radius` return the shared table's values for all six filters.
A25. [test, neg, high] No type in `Darkraise.Imaging.Resampling` or `Darkraise.Imaging.Color` references the document model (§2's list), and no type in `Darkraise.IO`, `Darkraise.Imaging.Pixels` or `Darkraise.Imaging.Codecs*` references either namespace; `Darkraise.Imaging.Color` references nothing of `Darkraise.Imaging.Resampling`, which references of `Darkraise.Imaging.Color` only `Srgb` and `SrgbTransfer`; all checked by the architecture test.
A26. [test, neg, high] At the epic's head, before the `icc-profile` campaign is recorded, `python3 tools/gates/fuzz_floor.py` names `icc-profile` and no other target as below its floor: the epic changed no file an existing fuzz target lists.
A27. [test, high] The fuzz target `icc-profile` is registered with its store, its seeds reach a transform, and its ledger holds a campaign of at least 3,660 seconds with no finding; `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A28. [test, confirmed] The six benchmark rows of §7 are registered with bar 2.0 and not gated, each run in the `self` compare mode, and a `bench=true` dispatch records all six.
A29. [test, high] The NativeAOT check app holds checks for `Imaging.Resampling`, `Imaging.Color` and both convolution passes at every width, and passes on linux-x64 at both instruction-set builds and in the `aot=true` legs.
A30. [test, high] Every public type and member of `Imaging/Resampling` and `Imaging/Color` is documented with CS1591 an error in both folders, and the README's "Resampling" and "Colour management" samples equal the test bodies marked `// README:resampling` and `// README:colour`, which run.
A31. [test, high] `CorePortabilityTests` passes, the core project builds with zero warnings, every file adapted from LittleCMS opens with the origin header and `THIRD-PARTY-NOTICES.md` names Little CMS.
A32. [test, neg, high] Assigning or converting a document to a table-based RGB profile and registering one with `ColorEngine` are refused as a gray or CMYK profile is today; a `.dfp` that holds a table-based RGB, gray or CMYK profile opens with the profile unregistered and its transforms falling back to sRGB, as for an unparseable profile; and `RgbToXyz` and `Trc` of a profile that is not matrix/tone-curve RGB throw `InvalidOperationException`.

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
fixed in the text above; none is answered by keeping the design. The Medium and Nit findings not marked fixed are
ruled in `## Review rulings`, except the Windows compile timing, which the owner settled at the spec review (`Early CI:` in `## Decisions`).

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

## Review rulings

Fable's spec review, round 1, 2026-12-08 (`dforge:judge-fable`, spec read at `b8bd2d1f8`): 37 rulings, 1 undecided,
0 Blocker and 0 High open, so no second round. Each ruling is applied in the text above. A12, A13 and A28 are not
ruled on. Not verified by the review: that LittleCMS 2.19.1's release archive exists, what `stb_image_resize2.h`
does at its edges, and the device class of LittleCMS's Lab and XYZ profiles (§9 steps 1 and 2 verify them).
The one undecided item, answered by the owner at the spec review: a `windows=true` dispatch runs directly after
§9 step 5, and again in step 7.

- Decision 6 — confirmed; `Darkraise.Imaging.Resampling` may reference `Darkraise.Imaging.Color` for `Srgb` and `SrgbTransfer` only, never the reverse, and A25 holds that direction.
- Decision 7 — confirmed; the pre-edit check is `fuzz_floor.py` after each task, the extension methods' reason is the codec module's layering, and `ColorModel.Xyz` is a deferred row.
- Decision 8 — confirmed; a pinned archive or header that cannot be fetched with its SHA-256 stops for the owner before any other task (§9 steps 1 and 2).
- Decision 9 — confirmed as written; the intent default stays with the owner's A13.
- Decision 10 — confirmed; a profile over `ColorProfileLimits` is unusable like a malformed one, and the ink formula's result is sRGB, converted on to a non-sRGB target and never tagged otherwise (§4, A18).
- Decision 11 — confirmed; a built-in's `ToIcc()` is byte-stable and writes `cprt`, and `Parse` of those bytes returns the built-in instance itself (§4 Writer, A19; the critic's Medium on profile identity).
- Decision 12 — confirmed as written.
- Decision 13 — confirmed; the deferred row also covers the export dialog showing no selected filter for a preset naming `Box` or `Mitchell`.
- Decision 14 — overruled in one clause and extended: the no-profile case is a codec whose `MetadataSupport` lacks `IccProfile` (TIFF through WIC; GIF embeds), A23 names GIF and the Windows TIFF case, and rows are added for PSD and WIC TIFF profiles, a host-chosen working profile on open, and transform reuse with numeric profile equality (the critic's Medium on the container list).
- Decision 15 — confirmed in all three parts.
- Critic High 1 (open path) — settled; what the bullet left open is ruled in the two §5 Open lines below.
- Critic High 2 (working profiles) — settled; A32's wording is corrected in its own line below.
- Critic High 3 (corpora) — settled: `cases.json`, the two theories and the `values` kind fit without a gate change.
- Critic High 4 (A9 against A10) — settled by replacing the last sentence of §4's tag rule: only a lookup-table tag whose sizes do not fit is malformed; a colourant, tone-curve or description tag keeps today's fallback.
- Critic High 5 (streaming bound) — settled: seven rows at any ratio, with every buffer rented once at `Begin`.
- Critic High 6 (export under `StripAll`) — settled; the member name is corrected in the §5 Export line below.
- §4 Paths item 1 and §5 One reader (critic Medium, and an own finding) — the matrix path is taken only for matrix/tone-curve RGB pairs at `UInt8` or `UInt16` where the intent and black point compensation change nothing; every other case takes the fast or precise path, float formats always the precise one, and `ColorEngine.GetTransform` asks for relative colorimetric without compensation; the tolerance figures stay with A12.
- §2 and A18, `AlreadyInTarget` (critic Medium) — it means equal `ColorProfile.Id`; any other embedded profile converts and reports `Converted`, and each `Begin` builds its transform.
- §2 and §4, the outcome (critic Medium) — `DecodeToProfile` and `ColorConverter.Convert` gain an overload with `out ColorConversionOutcome`, the sink gains `IgnoredProfileReason`, and the precedence is `FormulaCmyk`, `ProfileIgnored`, `AssumedDefault`.
- §2 and Decision 6, `PixelLayout` (critic Medium) — `ColorTransformKey` holds a `PixelFormat` and the public enum `Darkraise.Imaging.Color.PixelLayout` is removed; `CHANGELOG.md` records it.
- §3 Kernels and A24 (critic Nit) — the shared table returns for `Nearest` what the engine's returns today, and `Resampler` and `ResamplingSink` do not use it for `Nearest`.
- §4 Applying it, the default target format (critic Nit) — the source's sample type, channel order, alpha position and alpha mode, as §4 now states.
- §3 Pixels step 2 (critic Nit) — `LinearLight`'s documentation states the sRGB assumption and the premultiplied case.
- §7 Fuzz and A11 (critic Nit) — the `icc-profile` target states its budgets as `FuzzBudgets` and converts at `UInt16` for every intent and `UInt8` for one.
- §4 Untrusted input (critic Nit) — the bound reads "no allocation sized from the profile exceeds four times the profile size, and every other table has a fixed size".
- §5 Open and A20, Place (own finding) — the flow lives in `DecodeToSurfaceAsync`, so a placed file is converted to sRGB as an opened one is; A20 gains the Place case and Decision 14 the row that Place does not convert into the target document's profile.
- §5 Open, details (own finding) — `TargetFormat` is `Bgra16` for a `UInt16` source and `Bgra8` otherwise, `Identify` runs under the decode request's limits, and `ProfileConverted` is appended after `RecoveredCorruptData`.
- §5 Export and A23 (own finding) — the member is `ExportColorMode.KeepWorkingProfile`, and an unresolvable document profile id is exported without a profile.
- §3, §4 and A7, exception types (own finding) — a sink's refusal in `Begin` that depends on the image is `CodecUnavailableException`, an argument error that does not is thrown by its constructor, and `Resampler.Resize` and `ColorConverter.Convert` keep `NotSupportedException` and `ArgumentException`.
- §2, `DecodeToProfile` (own finding) — it gains `string? extensionHint = null` and passes it to `CodecRegistry.Decode`.
- §4 Transforms, gray targets (own finding) — a gray target is the inverse of `kTRC` applied to the connection space's luminance; A15 gains an RGB to gray case.
- §4 Paths item 2 (own finding) — a gray source uses a 256-entry table of the precise path's results, not an interpolated one.
- §6 `conformance/icc`, Lab and XYZ profiles (own finding, an inference to confirm in §9 step 1) — `icc_generate.py` sets their device class to colour-space before saving them, and the malformed list gains one abstract-class Lab profile.
- §6, register and storage (own finding) — each corpus has a register asset with gate `commit`, keeps its files under `cases/` and `references/` in LFS, and its theory honours `DARKRAISE_CONFORMANCE_GATES`; the per-corpus `tolerances` object stands.
- §7 Benchmarks (own finding) — both sides of the six rows checksum the raw bytes of their output buffer; A28's question stays as it is.
- A2 (own finding) — "stays that colour exactly" applies to the integer formats; float formats stay within 1e-5 relative.
- A32 and §2 (own finding) — a `.dfp` holding a table-based RGB, gray or CMYK profile opens with the profile unregistered and falls back to sRGB; `IsMatrixShaper` is true only for an RGB profile with its three colourants, and a gray profile's `kTRC` is read through an internal member.

Added after the review, 2026-12-08, and not a ruling: §6's sentence that the `references` job's three steps which
look for a committed corpus gain `cases.json`. Found while debugging the simple-formats `references=bmp:verify`
dispatch, whose `Committed corpus` step fetched less than the generator read.
