# Resampling and Colour Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add to the portable core a `PixelBuffer` resampler with a streaming sink (box, bilinear, bicubic, Mitchell, Lanczos3; premultiplied, with a linear-light option) and a full ICC colour engine (v2 and v4 input, display, output and colour-space profiles; gray, RGB, CMYK, Lab and XYZ; matrix/tone-curve and lookup-table profiles; four intents with black point compensation), applied only when a caller asks, put the editor's `ColorEngine` and tile resampler on them, and deliver the programme duties: two conformance corpora, one fuzz target, six benchmark rows, NativeAOT checks, documentation and notices.

**Architecture:** References first: a LittleCMS 2.19.1 tool and an `stb_image_resize2.h` tool, each pinned by SHA-256, record the reference answers before the code they check is written, and the first task is the riskiest-assumption slice (one generated CMYK table profile, the precise path to sRGB under the corpus tolerance, and the 17⁴ fast table measured against its bar). Colour management lives in the existing `src/Darkraise/Imaging/Color` with internals in `Color/Icc`; resampling is the new `src/Darkraise/Imaging/Resampling`; both sit above the codec module, which references neither, and no file a fuzz target lists changes. The editor's engine then moves onto the new reader and the shared kernel table, followed by the corpora, the `icc-profile` fuzz target, the benchmark rows and the CI evidence.

**Tech Stack:** .NET 10 BCL (core `Darkraise`, no native import), `System.Runtime.Intrinsics` kernels at the scalar, 128-bit and 256-bit widths, xUnit v3 on Microsoft Testing Platform, Python 3 tools with `unittest`, C reference tools built with a direct `cc` (LittleCMS 2.19.1, `stb_image_resize2.h`), GitHub Actions on hosted runners, Git LFS, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-12-08-resampling-colour-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 and Tasks 4 and 20 have risk 3

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 17 — consented 2026-12-08

**Worktree setup:** none

**Plan review:** 2026-12-09 — dforge:judge-opus — executability 11 / coherence 11 / coverage 15 / assumptions 10 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); the change adds no project under `src/` (gate 2: `tools/gates/src-projects.txt` unchanged).
- Two homes (spec Decision 6). Resampling: `src/Darkraise/Imaging/Resampling`, namespace `Darkraise.Imaging.Resampling`. Colour: the existing `src/Darkraise/Imaging/Color`, namespace `Darkraise.Imaging.Color`, whose public `ColorProfile`, `ColorTransform` and `ColorEngine` are the one colour API; the parser and pipeline internals sit in `Color/Icc` (`Darkraise.Imaging.Color.Icc`, internal types only). Both may reference `Darkraise.IO`, `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Codecs`, `Darkraise.Imaging.Primitives`, the `FileFormatException` family and, for the existing `ColorPolicies`, `ImportWarning`; nothing of the document model. The codec module references neither. `Darkraise.Imaging.Resampling` may reference `Darkraise.Imaging.Color` for `Srgb` and `SrgbTransfer` only; `Darkraise.Imaging.Color` never references `Darkraise.Imaging.Resampling`.
- Frozen files (spec Decision 7). No file a fuzz target lists in its `SourcePaths` changes: among them `PixelBuffer.cs`, `PixelConverter*.cs`, `PixelFormat.cs`, `SampleDepth.cs`, `SimdOps.cs`, `SimdSupport.cs`, `DecodeLimits.cs`, `DecodeRequest.cs`, `ImageInfo.cs`, `ImageHeader.cs`, `IPixelSink.cs`, `FileFormatException.cs`, everything under `Codecs/<Format>/` and `src/Darkraise/IO/`. So Lab and XYZ conversion live in the colour module, no new exception type is added (`MalformedFileException`, `UnsupportedFormatException` and `ImageLimitExceededException` serve), and colour entry points on `CodecRegistry` are extension methods in `Darkraise.Imaging.Color`. After each task `python3 tools/gates/fuzz_floor.py` runs, and the task stops when it names a target other than `icc-profile`.
- References (spec Decision 8). Colour: LittleCMS 2.19.1 built from its release archive, pinned by URL and SHA-256 in `conformance/icc/source.json`. Resampling: `stb_image_resize2.h`, pinned by commit and SHA-256 in `conformance/resample/source.json`, with Lanczos3 supplied through its filter callbacks. A pinned archive or header that cannot be fetched with its SHA-256 stops for the owner before any other task. A case where the reference's conventions differ from spec §3's formulas is excluded with its reason and a hand-computed test.
- Defaults (spec Decision 9). `ResampleOptions.Filter` is `Lanczos3` and `LinearLight` is false. Colour conversion defaults to the relative colorimetric intent with black point compensation on.
- Untagged pixels (spec Decision 10). With no usable embedded profile, RGB and gray pixels are taken as sRGB (gray with sRGB's curve), Lab pixels as D50 Lab, and CMYK pixels are converted with `PixelConverter`'s ink formula; `ColorConversionOptions.DefaultCmykProfile` lets a host supply a profile. A profile that is malformed, of an unsupported kind, over `ColorProfileLimits`, or whose colour space does not match the pixel format is treated as absent and reported, unless the caller asks for strict handling.
- Applied only when asked (spec Decision 5). Decoding keeps returning stored pixels and the profile bytes; a caller asks for a target profile through a colour-converting sink or a decode call that takes one.
- Writer for built-ins only (spec Decision 11). `ColorProfile.ToIcc()` serialises a built-in as a v4 matrix/tone-curve profile, byte-stable, with `cprt`; `Parse` of those bytes returns the built-in instance itself. No general profile editing or creation API.
- Ported code (spec Decision 12). The files of `Color/Icc` that follow LittleCMS's numerics (lookup-table interpolation, intent linking, black point detection) carry the origin header naming Little CMS 2.19.1 and the owner's attestation, and `THIRD-PARTY-NOTICES.md` gains its MIT notice. The resampler is written from spec §3's formulas; `stb_image_resize2.h` is a reference tool only and is not listed.
- No UI part (spec Decision 13). The engine accepts Box and Mitchell; the editor's dialogs keep the four filters they offer today. No screen changes.
- Out of this epic (spec Decision 14, each a deferred register row): device-link, abstract and named-colour profiles; `multiProcessElementsType` pipelines; ICC v5; gamut-check and proofing transforms; profiles synthesised from PNG chunks or EXIF; planar YCbCr resampling; EXIF orientation; resize-mode arithmetic; any change to a codec or to `PixelConverter`.
- Spec Decision 15. Conversion on open targets sRGB. A profile declaring more than `MaxTags` tags fails with `ImageLimitExceededException`, which changes one existing test's expected type. A non-sRGB export carries its profile under `MetadataPolicy.StripAll` too.
- Resampling geometry (spec §3). Each axis on its own, pixel centres aligned: output index `i` reads source position `(i + 0.5)·s − 0.5` with `s = W / w`; taps outside the source rectangle (`SourceRegion`, else the whole image) clamp to its nearest edge pixel; on minification (`s > 1`) the kernel is stretched by `s` (support `r·s`), on magnification it is used as is; one output pixel's weights are evaluated in double precision, divided by their sum and applied as 32-bit floats; when `w = W` and `h = H` the pixels are copied unchanged and no filter runs.
- Kernels (spec §3; `t` the distance in kernel units): `Nearest` takes the pixel at `floor((i + 0.5)·s)`; `Box` is 1 for `|t| < 0.5` and 0.5 at `|t| = 0.5` (r = 0.5); `Bilinear` is `1 − |t|` (r = 1); `Bicubic` is the Keys cubic with a = −0.5 (r = 2); `Mitchell` is the Mitchell-Netravali cubic with B = C = 1/3 (r = 2); `Lanczos3` is `sinc(t)·sinc(t/3)` (r = 3). `ResampleKernel` holds these once and the engine's `ResampleKernels.Radius` and `Evaluate` call it. For `Nearest` the table returns what `Transforms/ResampleKernels.cs` returns today (radius 0, the triangle's value), so the tile resampler's bytes cannot change; `Resampler` and `ResamplingSink` do not use the table for `Nearest`.
- Resampling pixels (spec §3). Accepted: every interleaved `Gray`, `Rgb` (any channel order, alpha first or last), `Cmyk` and `Lab` format at `UInt8`, `UInt16`, `Float16` or `Float32`, alpha `None`, `Straight` or `Premultiplied`. A planar format is refused, naming it: `Resampler.Resize` throws `NotSupportedException` before it creates the sink, and `ResamplingSink.Begin` throws `CodecUnavailableException`; an argument error that does not depend on the image is thrown by the sink's constructor. The output has the source's format, ICC profile and orientation. Steps, in 32-bit float per channel: decode to float (integers divided by their maximum); with `LinearLight`, each colour channel (never alpha) through the inverse sRGB transfer function, applied to the stored values of a `Premultiplied` format (`LinearLight` with a `Cmyk` or `Lab` format throws `ArgumentException` from `Resize` and `CodecUnavailableException` from the sink's `Begin`); a straight-alpha format is premultiplied; the horizontal pass, then the vertical pass; a straight-alpha format is divided by alpha (alpha 0 gives colour 0), linear light is re-encoded, integer formats are clamped to the sample range (floats keep overshoot) and rounded half to even.
- Resampling streaming (spec §3). `ResamplingSink.Begin` reads `ImageHeader.Extent` as the source rectangle, builds both axes' weight tables and calls `inner.Begin` with the target size. The vertical pass keeps at most seven float rows at the target width (`2r + 1` for the widest kernel) at any ratio: the last `2r + 1` filtered source rows when the height is kept or enlarged, one accumulator row per open output row when it is reduced. The two weight tables hold at most `(2r + 2)·max(W, w)` and `(2r + 2)·max(H, h)` weights. Every buffer comes from `CodecBuffers`, rented once at `Begin`, and returns on `Dispose` or after the last row. `Resampler.Resize` runs the same code over a `BufferSink`, so both give the same bytes. The token is checked once per output row and once per `WriteRows` call. A target width or height below 1 throws `ArgumentOutOfRangeException`.
- Resampling SIMD (spec §3). The horizontal and vertical passes have scalar, `Vector128` and `Vector256` paths chosen through `SimdSupport`; every width performs the same operations in the same order (no fused multiply-add) and produces byte-identical output; `Vector128` covers AdvSimd on Arm.
- ICC parsing (spec §4; `Color/Icc/IccReader` replaces `IccProfileReader`). Header: 128 bytes (size, version with major 2 or 4, class, data colour space, connection space XYZ or Lab, rendering intent, the `acsp` signature). Tag table: at most `MaxTags` entries, every offset and size inside the profile; tags may share data. Tag types read: `XYZType`, `curveType`, `parametricCurveType` (function types 0-4), `lut8Type`, `lut16Type`, `lutAToBType`, `lutBToAType`, `s15Fixed16ArrayType`, `textDescriptionType`, `multiLocalizedUnicodeType`. Tags used: the three colourants and tone curves, `kTRC`, `wtpt`, `chad`, `A2B0-2`, `B2A0-2`, `desc`. `UnsupportedFormatException` naming the reason: a major version other than 2 or 4; a device-link, abstract or named-colour class; a data colour space other than gray, RGB, CMYK, Lab or XYZ. `MalformedFileException`: an empty buffer, a missing signature, a tag table that runs past the profile, a lookup table whose declared grid, channel counts or curve sizes do not fit its tag's bytes, a channel count that disagrees with the header's colour space, a curve that evaluates to a non-finite value. One tag rule: a tag-table entry whose offset or size falls outside the profile is skipped as if absent, and what is then missing decides (a matrix/tone-curve RGB profile with a missing colourant is unsupported, a missing or unreadable curve falls back to sRGB's; a gray profile without `kTRC` uses sRGB's curve; a table profile with no usable table for a side has no path for that side); a colourant, tone-curve or description tag whose own sizes do not fit keeps today's answer (unsupported, sRGB's curve, the default name). The existing reader tests hold with `IccProfileReader.Read` replaced by `ColorProfile.Parse`, with two stated changes (A9): `bad-too-many-tags.icc` fails with `ImageLimitExceededException`, and the gray-profile test asserts the `kTRC` curve and that `RgbToXyz` throws.
- ICC untrusted input (spec §4; R2, gate 7). A profile larger than `MaxProfileBytes`, or declaring more than `MaxTags` tags, fails with `ImageLimitExceededException` before anything is allocated for it. No allocation sized from the profile exceeds four times the profile size, and every other table has a fixed size (a tabulated curve is 8,193 floats, `ToneCurve.cs`). The token is checked once per tag while parsing and once per band of at most 256 rows while transforming. Every failure is a `FileFormatException` subclass.
- Transforms (spec §4). Source side: the `A2B` table of the intent with LittleCMS's fallback (the requested intent's tag, then `A2B0`, then the matrix and curves); a gray profile uses `kTRC`. Target side: the matching `B2A` table with the same fallback, or the inverted matrix and curves; a gray target is the inverse of `kTRC` applied to the connection space's luminance. A profile with no path for its side throws `UnsupportedFormatException`; `CanBeSource` and `CanBeTarget` answer first. Between the sides: XYZ and Lab connection spaces are converted, v2 and v4 Lab encodings reconciled, absolute colorimetric scales by the media white points (through `chad` where present), and black point compensation scales in XYZ between the black points LittleCMS's detection finds; it applies to the relative colorimetric intent when asked and always between v4 perceptual or saturation tables. Lookup tables are interpolated tetrahedrally for three inputs and, for four, tetrahedrally in the first three with linear interpolation in the fourth.
- Colour pixel formats (spec §4). Source and target formats are interleaved, at `UInt8`, `UInt16`, `Float16` or `Float32`, and their colour model must match their profile's colour space: `Gray`, `Rgb` (any channel order), `Cmyk` (plain or `Inverted`), `Lab`; an XYZ-space profile pairs with an `Rgb`-model format holding X, Y, Z at `UInt16` (ICC u1Fixed15), `Float16` or `Float32`. Lab encodings: 8-bit `L = v·100/255`, `a = b = v − 128`; 16-bit `L = v·100/65535`, `a = b = v/257 − 128`; float in natural units. Alpha is carried: copied with its depth scaled, the colour un-premultiplied before and premultiplied after where the formats say so; a target without alpha drops it and a source without it gives the maximum. A mismatch of model and profile throws `ArgumentException` naming both.
- Three paths, chosen at `ColorTransform.Create` (spec §4). *Matrix*: both profiles matrix/tone-curve RGB, both formats `UInt8` or `UInt16`, the intent not absolute colorimetric unless both media white points are equal, and black point compensation off or changing nothing (both detected black points zero); today's `ColorTransform` arithmetic exactly (source curve, 3×3 matrix, clamp, target curve), so the engine's pinned bytes hold. *Fast 8-bit*: any other case when both formats are `UInt8`; a table over the source cube built with the precise path (33 points per axis for three inputs, 17 for four; a gray source uses a 256-entry table of the precise path's results, not interpolated); at most 17⁴·4 floats. *Precise*: every remaining case, the linked stages in 32-bit float per pixel, unclamped for float formats where LittleCMS's float pipeline is.
- Applying colour (spec §4). `ColorConvertingSink` resolves the source profile at `Begin`: the header's ICC bytes parsed under `options.Limits`; when absent, malformed, over a limit, of an unsupported kind or not matching the pixel format's colour model, the default of the Untagged pixels line (`StrictProfiles` rethrows the parse or limit failure and throws `UnsupportedFormatException` for a mismatch). `AlreadyInTarget` rows pass through untouched; an embedded profile with any other id converts and reports `Converted`, and each `Begin` builds its transform. CMYK pixels with a malformed profile report `FormulaCmyk` with `IgnoredProfileReason` set. The ink formula's result is sRGB, converted on to a non-sRGB target, so no formula output is tagged with another profile. The inner sink's header carries the target format and the target profile's bytes from `ToIcc()`, or null when the target is the built-in sRGB. With `TargetFormat` null the target format has the source's sample type (`UInt16` for an XYZ target from a `UInt8` source), the source's channel order and alpha position when both are `Rgb`-model and R, G, B order otherwise, and the source's alpha mode with alpha last wherever the source has alpha. A planar source is refused in `Begin` with `CodecUnavailableException`. `DecodeToProfile` decodes through a `ColorConvertingSink` into a `BufferSink`; `ColorConverter.Convert` does the same for a buffer, reading `source.IccProfile`, and throws `NotSupportedException` for a planar one before it creates the sink.
- Writer (spec §4). `ToIcc()` returns the original bytes of a parsed profile and, for a built-in, a v4 display profile with `desc`, `cprt`, `wtpt`, `chad`, the three colourants and parametric curves (`LabD50`: a v4 Lab colour-space profile with identity tables), with a fixed creation date and zero creator and profile-id fields.
- Engine, one reader (spec §5). `IccProfileReader.cs` is deleted. `ColorEngine.LoadProfile` and `RegisterProfile` call `ColorProfile.Parse`; `GetTransform(ColorTransformKey)` builds through `ColorTransform.Create` for `Bgra8` and `Bgra16` with `RelativeColorimetric` and `BlackPointCompensation` false, which takes the matrix path, so every pinned export and colour test passes unchanged (A21).
- Engine, working profiles (spec §5). A working profile must be a matrix/tone-curve RGB profile: each gate that tests `ColorSpace == Rgb` tests `IsMatrixShaper` instead (`DocumentManager.ResolveEmbeddedProfile`, `ProfileCommandRules.RequireAssignable`, `DfpReader`'s profile registration, `ColorEngine.RegisterProfile` and `EnsureRegistered`, which throw `UnsupportedFormatException` for any other profile). Assigning or converting to a table-based RGB profile is refused (A32). A `.dfp` holding a table-based RGB, gray or CMYK profile still opens with the profile unregistered and its transforms falling back to sRGB.
- Engine, Open and Place (spec §5). `DocumentManager.DecodeToSurfaceAsync` calls `Codecs.Identify` before the decode, under the decode request's limits, and parses the profile. No profile, a matrix/tone-curve RGB profile or one that does not parse: today's sink, nothing changes. A gray, CMYK, Lab or XYZ profile that matches the pixels, or a table-based RGB profile: the decode runs through a `ColorConvertingSink` in front of `TileRasterSink`, with `TargetFormat` `Bgra16` when `Identify`'s `PixelFormat.SampleType` is `UInt16` and `Bgra8` otherwise, target sRGB; the document is tagged sRGB and gets one `ImportWarning` of the new kind `ProfileConverted` naming the source profile (appended after `RecoveredCorruptData`). A placed file is converted the same way and `PlacedSourceResult.Warnings` carries the warning. Outcomes `ProfileIgnored` and `FormulaCmyk` keep today's result. A PSD and a WIC decode do not change.
- Engine, export (spec §5). `ExportService` writes the profile of the exported pixels whenever it is not sRGB, whatever `MetadataPolicy` says (`StripAll` keeps it): the document profile's `ToIcc()` under `ExportColorMode.KeepWorkingProfile`, none after `ConvertToSRgb`; an unresolvable document profile id is exported without a profile; an sRGB export's bytes are unchanged. When the codec's `MetadataSupport` lacks `IccProfile`, or the profile exceeds the container's block limit, the file is written without it and the export reports one `OperationWarning`. This discharges JPEG register row 4 and WebP register row 7.
- Engine, kernels (spec §5). `Transforms.ResampleKernels.Radius` and `Evaluate` call `ResampleKernel`; `BuildWeights`, the edge rule and every other line of the tile resampler stay. `ResampleFilter.Box` and `Mitchell` work in every transform that takes a filter. Export presets store the filter by name and load as before (A22).
- Corpora, shape (spec §6). Neither corpus holds a `manifest.json` (gate 3 would exit 2 on it); each holds a `cases.json`, its own theory in `Category=Conformance` (`IccConformanceTests`, `ResampleConformanceTests`) over its own runner in `Darkraise.Imaging.Testing`, a `source.json` with pins and licences, a generator under `tools/conformance` that builds the pinned reference from source, a register asset (`conformance.icc`, `conformance.resample`) with gate `commit`, its files under `cases/` and `references/` (LFS through `.gitattributes`), and honours `DARKRAISE_CONFORMANCE_GATES`. `generate.py` gains a corpus kind `values` that runs the corpus's own generator and compares its output with the committed files byte for byte, for the `references=<name>:verify` dispatch; `tests/assets/verification/conformance/README.md` gains a section on the kind. The `references` job's three steps that look for a committed corpus (`Committed corpus`, `Generate twice`, `Verify against the committed corpus`) gain `cases.json`.
- Corpora, schemas (spec §6). An `icc` case is `{id, source, target, intent, bpc, sourceFormat, targetFormat, path, samples, expected}`: `path` is `matrix`, `fast8` or `precise` and names the tolerance row; `samples` and `expected` are raw little-endian files (`.u16`, `.f32`). A `resample` case is `{id, source, filter, linearLight, format, sourceSize, targetSize, expected}`. Each `cases.json` holds its `tolerances` object, keyed by path (`icc`) or by depth (`resample`).
- `conformance/icc` (spec §6; `icc_generate.py`, `icc_reference.c` over LittleCMS 2.19.1). Profiles generated through LittleCMS's API (v2 and v4 RGB matrix profiles with gamma, each parametric type and sampled curves; gray; Lab v2 and v4; table-based RGB and CMYK profiles as `lut8`, `lut16`, `lutAToB`/`lutBToA` from an analytic ink model) plus three public sets recorded with their licence in `source.json` (the ICC's `sRGB_v4_ICC_preference.icc` and `sRGB2014.icc`, the CC0 Compact-ICC-Profiles); a file whose licence cannot be confirmed to allow redistribution is left out. Cases: profile pairs × four intents × black point compensation on and off × sample sets (a grid over the device cube, the corners, 4,096 seeded random values). Expected: LittleCMS with `cmsFLAGS_NOOPTIMIZE` at 16-bit and float formats. Tolerances: precise, 32 of 65,535 at 16 bits and 0.0005 in float; matrix, one 8-bit level and 257 of 65,535; fast 8-bit, two 8-bit levels of the 16-bit expected value rounded to 8 bits. A hand-written list holds malformed profiles (truncations, offsets past the end, oversized grids, wrong channel counts) with the exception type each must raise. `icc_generate.py` sets the device class of LittleCMS's Lab and XYZ profiles to colour-space before saving them (the riskiest-assumption slice confirms they are abstract-class as created), and the malformed list gains one abstract-class Lab profile expected as `UnsupportedFormatException`.
- `conformance/resample` (spec §6; `resample_generate.py`, `resample_reference.c` over `stb_image_resize2.h`). Generated sources (gradients, a zone plate, a checkerboard, seeded noise, an alpha edge; odd sizes). Cases: six filters × scales (2:1, 3.7:1, 1:2.5, anisotropic, to one pixel, from one pixel) × `Gray8`, `Rgb8`, `Rgba8` straight and premultiplied, `Rgb16`, `RgbaFloat` × linear light on and off. Tolerance: one level at 8 bits, 257 of 65,535 at 16, 0.004 in float; a straight-alpha result is compared after premultiplying both sides. The second task records the reference's convention for every case before the resampler is written; a case where it differs from spec §3 (expected: `Nearest` and `Box` at non-integer ratios) goes to `excluded` with its reason and a hand-computed test. After exclusions every filter keeps at least one compared case in each scale class (down, up, anisotropic) and each alpha mode; a guard test holds that, and a class left empty stops for the owner.
- Fuzz (spec §7; R3, gate 4). One target, `icc-profile`: parse the input as a profile; when it parses, build transforms with it as source to sRGB and as target from sRGB at each intent it supports and convert 64 fixed pixels, at `UInt16` for every intent and at `UInt8` for one. The oracle accepts a result or a `FileFormatException` subclass, no allocation over four times the input plus the fixed table sizes, and no call over 10 s. Its budgets are `FuzzBudgets`: it parses under a `ColorProfileLimits.MaxProfileBytes` the target fixes, `HeapCeiling` is four times that plus the fixed table bytes of the transforms one run builds (a number the target's file states), and `MaxRequest` and `BufferBudget` bound the `CodecBuffers` rents of converting 64 pixels. Seeds: the corpus profiles and the malformed list. Its `SourcePaths` name `src/Darkraise/Imaging/Color/Icc` and, one by one, the files of `Imaging/Color` the parser and transforms use and the shared files it reaches, never the `Imaging/Color` folder. One 61-minute campaign in the last task. The resampler gets no target.
- Benchmarks (spec §7; R4). Six rows, bar 2.0, not gated, compare mode `self` (each side's checksum must repeat across its own rounds; the sides are not compared): `resample.lanczos3.down` (`Rgba8` 4000×3000 to 800×600), `resample.bicubic.down.linear` (the same with linear light) and `resample.mitchell.up` (800×600 to 2000×1500) against `stb_image_resize2.h`; `colour.rgb.matrix` (`Rgb8` Adobe RGB to sRGB, 12 megapixels), `colour.cmyk.table` (`Cmyk8` through a table profile to sRGB `Rgb8`) and `colour.rgb.table16` (`Rgb16` through a table profile) against LittleCMS with its default flags. Both sides checksum the raw bytes of their output buffer. The corpus assets `benchmark.resample` and `benchmark.colour` are generated, and the natives are the two reference builds.
- NativeAOT (spec §7; R58). `Darkraise.AotTests` gains module checks for `Imaging.Resampling` and `Imaging.Color` and SIMD checks for the two convolution passes at scalar, 128-bit and 256-bit widths; `ModuleGuardTests` and `SimdGuardTests` pass; `--minimum-expected-checks` (116 today) rises at its four places (`ci.yml` twice, `portable-tests.yml` twice).
- Documentation (spec §7; R7, gate 8). `src/Darkraise/Imaging/README.md` gains "Resampling" and "Colour management" sections whose samples equal the test bodies marked `// README:resampling` and `// README:colour`; `CHANGELOG.md` records the `ResampleFilter` move, the `ColorTransformKey` change with the removal of `Darkraise.Imaging.Color.PixelLayout`, and the new API; `CLAUDE.md`'s 1a and Imaging lines name the two modules. `LinearLight`'s documentation states the sRGB assumption and the premultiplied case.
- Testing (spec §8). Unit tests hold the formulas; the corpora run in `Category=Conformance`; the engine's existing colour, export and transform tests are the regression net and change only where a type was renamed. Windows-only projects (`Darkraise.Win32UI`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Editor` and its tests) are not built on the dev host: a task that edits them greps for every use first, and the `windows=true` dispatches after Task 17 and in Task 25 compile and run them.
- Stops for the owner. Where this plan says a task stops for the owner (a pin that cannot be fetched with its SHA-256, a miss of the riskiest-assumption slice, an empty class of the resample corpus), the task is not completed and nothing later starts: outside an auto run ask the owner; in an auto run it is a `blocked-plan` item for the ruling seat that names the measured numbers.
- Dev host commands. `CAP='systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --'` wraps every raw `dotnet` build, publish or test executable, with `-m:2`, a `timeout`, and `dotnet build-server shutdown` afterwards; `tools/test.sh` applies the cap itself. A filtered run is `tools/test.sh --project core --timeout 900 "<ClassA>|<ClassB>"`; a tool test is `timeout 900 python3 -m unittest tools.tests.<module> -v`. Never two core suites at once on this host. Changed C# files are formatted with `csharpier format <files>` before the commit. The core project builds with zero warnings (`tools/warnings.sh core` adds none).
- Commits and pushes. Commits are local, `<type>(<scope>): <subject>` with a subject of at most 50 characters, no attribution line; files under `docs/dforge` need `git add -f`; `.superpowers/` is never staged. Nothing is pushed except the run's branch to `origin feat/resampling-colour` with `ALLOW_PUSH=1`, at the early CI point and in Task 25; `master` and tags are never pushed. The early CI run after Task 17 is a `ci.yml` dispatch with the input `windows=true` (`tools/ci-dispatch.sh windows=true` at the pushed head), not a bare dispatch.
- Foreign tests (Data, Testing, DontStarve, Git) are never edited; a failure outside the baseline of Assumptions is reported, and a baseline name that fails is not this plan's.
- Acceptance file. `tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs` (class `ResamplingColourAcceptanceTests`, namespace `Darkraise.Imaging.Tests`) holds one fact per statement, named `A<n>_…`, each calling the tests that prove it; Task 4 creates it and the task that completes a statement adds its fact. A statement whose proof needs a CI run (A27's campaign, A28's dispatch, A29's native legs, the Windows half of A23) gets its local half as the fact and its run recorded by Task 25.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- Order (spec §9): the riskiest-assumption slice first (a miss of the precise tolerance or of the fast table's two-level bar stops for the owner); the resampling reference tool and its convention record; colour (reader, linking, intents and black point compensation, the three paths, formats and alpha, the writer, the sink and entry points); resampling (kernel table, scalar passes, sink, SIMD); the engine (reader swap, open, export, kernel table, the enum move and the rename), then the early CI run, one `windows=true` dispatch on the pushed branch; corpora, fuzz target, benchmark rows, NativeAOT checks, documentation; CI evidence last (merge `master`, push, `references=icc:verify` and `references=resample:verify`, `corpus=true`, `windows=true`, `macos=true`, `aot=true`, `bench=true`, the `icc-profile` campaign).

## Contracts

Stated once; a task's Interfaces block cites an entry by its heading (`Contracts › <heading>`).

**Layering test.** `CodecArchitectureAcceptanceTests`' allowlist rule gains two namespaces: no type in `Darkraise.Imaging.Resampling` or `Darkraise.Imaging.Color` (signatures and bodies) references `Darkraise.Imaging.Documents`, `.Tiles`, `.Compositing`, `.History`, `.Formats`, `.Transforms`, `.Develop` or the engine runtime types; `Darkraise.IO`, `Darkraise.Imaging.Pixels` and `Darkraise.Imaging.Codecs*` reference neither namespace; `Darkraise.Imaging.Resampling` references `Darkraise.Imaging.Color` for `Srgb` and `SrgbTransfer` only, and `Darkraise.Imaging.Color` never references `Darkraise.Imaging.Resampling`. `Imaging/Resampling` and `Imaging/Color` each get an `.editorconfig` making CS1591 an error, and the existing public types of `Imaging/Color` are documented in this epic (gate 8).

**`Darkraise.Imaging.Resampling`**

- `enum ResampleFilter : byte { Nearest, Bilinear, Bicubic, Lanczos3, Box, Mitchell }`: moved from `Darkraise.Imaging.Transforms` with its four names and numeric values unchanged, `Box` and `Mitchell` appended; no shim.
- `sealed record ResampleOptions`: `Filter` (default `Lanczos3`), `LinearLight` (default false), `RectI? SourceRegion` (default null: the whole source).
- `static class Resampler`: `PixelBuffer Resize(PixelBuffer source, SizeI size, ResampleOptions? options = null, CancellationToken cancellationToken = default)` and `bool Supports(PixelFormat format)`. The engine's internal `Darkraise.Imaging.Transforms.Resampler` is renamed `TileResampler`.
- `sealed class ResamplingSink : IPixelSink, IDisposable`: `new ResamplingSink(IPixelSink inner, SizeI size, ResampleOptions? options = null, CancellationToken cancellationToken = default)`.
- internal `ResampleKernel`: `Radius(ResampleFilter)` and `Evaluate(ResampleFilter, double)`, the one kernel table.

**`Darkraise.Imaging.Color`** (additions; existing members stay unless spec §5 says otherwise)

- `ColorProfile`: `static ColorProfile Parse(ReadOnlyMemory<byte> icc, ColorProfileLimits? limits = null, CancellationToken cancellationToken = default)`; `Version`, `ProfileClass` (`Input`, `Display`, `Output`, `ColorSpace`), `ColorSpace` (`ColorSpaceClass` gains `Lab` and `Xyz`), `ConnectionSpace`, `HeaderIntent`, `IsMatrixShaper`, `CanBeSource(RenderingIntent)`, `CanBeTarget(RenderingIntent)`, `ReadOnlyMemory<byte> ToIcc()`; the built-ins gain `ColorProfile.LabD50`. `IccBytes` keeps today's meaning (empty for a built-in). `IsMatrixShaper` is true only for an RGB profile with its three colourants. `RgbToXyz` and `Trc` throw `InvalidOperationException` on a profile whose `IsMatrixShaper` is false; a gray profile's `kTRC` is read through an internal member. `Parse` returns the built-in instance itself (same `Id`, empty `IccBytes`) when its input equals that built-in's `ToIcc()` bytes.
- `enum RenderingIntent { Perceptual, RelativeColorimetric, Saturation, AbsoluteColorimetric }`.
- `sealed record ColorProfileLimits`: `MaxProfileBytes` (default 16,777,216) and `MaxTags` (default 100); `From(DecodeLimits)`.
- `sealed record ColorConversionOptions`: `Intent` (default `RelativeColorimetric`), `BlackPointCompensation` (default true), `PixelFormat? TargetFormat`, `ColorProfile? DefaultCmykProfile`, `bool StrictProfiles` (default false), `ColorProfileLimits Limits`.
- `ColorTransform`: `static ColorTransform Create(ColorProfile source, PixelFormat sourceFormat, ColorProfile target, PixelFormat targetFormat, ColorConversionOptions? options = null)`; the existing `Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)` and `IsIdentity`. A transform is immutable and safe to use from several threads.
- `static class ColorConverter`: `PixelBuffer Convert(PixelBuffer source, ColorProfile target, ColorConversionOptions? options = null, CancellationToken cancellationToken = default)`, and an overload that adds `out ColorConversionOutcome outcome` after `target`.
- `sealed class ColorConvertingSink : IFormatChoosingSink` (it chooses the image's native format): `new ColorConvertingSink(IPixelSink inner, ColorProfile target, ColorConversionOptions? options = null)`, with `ColorConversionOutcome Outcome` and `string? IgnoredProfileReason`, both set at `Begin`; an internal constructor overload adds a `CancellationToken`, checked once per band of at most 256 rows, which `ColorConverter.Convert` and `DecodeToProfile` pass their token to (the public constructor has none: a decode is cancelled through the decoder's own token); the reason is the swallowed exception's message or the mismatch named, and null when no embedded profile was set aside.
- `enum ColorConversionOutcome { Converted, AlreadyInTarget, AssumedDefault, ProfileIgnored, FormulaCmyk }`; the precedence is `FormulaCmyk`, `ProfileIgnored`, `AssumedDefault`; `AlreadyInTarget` means equal `ColorProfile.Id`.
- `static class CodecRegistryColorExtensions`: `PixelBuffer DecodeToProfile(this CodecRegistry registry, IByteSource source, ColorProfile target, DecodeRequest? request = null, ColorConversionOptions? options = null, string? extensionHint = null, CancellationToken cancellationToken = default)`, and an overload that adds `out ColorConversionOutcome outcome` after `target`; `extensionHint` goes to `CodecRegistry.Decode`.
- `ColorTransformKey` becomes `(ColorProfileId From, ColorProfileId To, PixelFormat Format)` and the public enum `Darkraise.Imaging.Color.PixelLayout` is removed (22 uses in eight portable files of `src/Darkraise/Imaging` and `tests/Darkraise.Tests`); `CHANGELOG.md` records it.

**Icc internals** (`Darkraise.Imaging.Color.Icc`, all internal)

- `IccReader.Read(ReadOnlyMemory<byte> icc, ColorProfileLimits limits, CancellationToken cancellationToken)` returns `IccProfileData`: the header fields, the tag table and the parsed tags (`IccLut` for `lut8Type`, `lut16Type`, `lutAToBType` and `lutBToAType`; `ToneCurve` for curves; `Matrix3` and XYZ values).
- `IccLut.Interpolate(ReadOnlySpan<float> input, Span<float> output)`: tetrahedral for three inputs; for four, tetrahedral in the first three and linear in the fourth.
- `IccBlackPoint.Detect(ColorProfile profile, RenderingIntent intent)` returns the XYZ black point as LittleCMS's detection finds it.
- `IccLink.Build(ColorProfile source, ColorProfile target, RenderingIntent intent, bool blackPointCompensation)` returns `IccPipeline`; `IccPipeline.Evaluate(ReadOnlySpan<float> source, Span<float> destination, int pixelCount)` works on device values as floats (gray, RGB and CMYK in 0..1, Lab and XYZ in natural units), `SourceChannels` and `TargetChannels` give the counts. `UnsupportedFormatException` when a side has no path.
- `FastTable8.Build(IccPipeline pipeline)` and `FastTable8.Transform(ReadOnlySpan<byte> source, Span<byte> destination, int pixelCount)`: 33 points per axis for three inputs, 17 for four, 256 entries for a gray source.
- `PixelCodec`: rows of a `PixelFormat` to and from the pipeline's floats, with channel order, the Lab and XYZ encodings and alpha carriage of Global Constraints › Colour pixel formats.
- `IccWriter.Write(ColorProfile builtIn)` returns the built-in's v4 bytes.
- `ColorTransform.Path` (internal enum `ColorTransformPath { Matrix, Fast8, Precise }`): the path `Create` chose.

**Resampling internals** (`Darkraise.Imaging.Resampling`, all internal)

- `ResampleWeights.Build(ResampleFilter filter, int sourceStart, int sourceLength, int targetLength)` returns one axis's table: per output index the first tap, the tap count and the normalised `float` weights.
- `ResamplePasses`: `Horizontal` and `Vertical` over float rows, each as `HorizontalScalar`, `HorizontalV128`, `HorizontalV256` (and `Vertical…`) behind a `SimdSupport` dispatch, the naming `tests/Darkraise.AotTests/Simd` guards by reflection (`SimdGuardTests`).

**Tools and corpora**

- Reference builds. `tools/conformance/icc_reference.c` over LittleCMS 2.19.1 (`conformance/icc/source.json`: `lcms2.url`, `lcms2.sha256`, `lcms2.licence`) and `tools/conformance/resample_reference.c` over `stb_image_resize2.h` (`conformance/resample/source.json`: `stb.url` with its 40-hex commit, `stb.sha256`, `stb.licence`); each generator fetches its pin, checks the SHA-256 and compiles with one direct `cc` call into `~/.cache/darkraise-conformance/build`.
- `icc_reference` commands: `describe <profile>` (version, class, colour space, connection space, the detected black point per intent), `make <kind> <out.icc>`, `transform <source.icc> <target.icc> <intent 0-3> <bpc 0|1> <sourceFormat> <targetFormat> <samples> <expected>` with `cmsFLAGS_NOOPTIMIZE`.
- `tools/conformance/icc_generate.py`: `--slice --out <dir>` (Task 1) and `--out <dir>` (the whole corpus, Task 19); `tools/conformance/resample_generate.py --out <dir>`.
- Corpus layout, under `tests/assets/verification/conformance/<icc|resample>/`: `source.json`, `cases.json` (`{schemaVersion, tolerances, cases, excluded}`; `excluded` entries are `{id, reason}`; `icc` adds `malformed`: `{file, exception}`), `cases/` (`icc`: `profiles/*.icc`, `samples/*.u16|*.f32`, `malformed/*.icc`; `resample`: sources as raw rows with their size in the case) and `references/`. Format tokens in a case are lower case: the colour model, then the bit depth, `f32` or `f16` for floats, and `p` after `rgba` for premultiplied (`gray8`, `rgb8`, `rgba8`, `rgba8p`, `rgb16`, `cmyk8`, `cmyk16`, `lab16`, `rgbaf32`).
- Slice cases (Task 1): `slice-cmyk-lut16-<perceptual|relative|saturation|absolute>-<bpc0|bpc1>` (path `precise`, `cmyk16` to `rgb16`) and `slice-cmyk-lut16-<intent>-bpc1-fast8` (path `fast8`, `cmyk8` to `rgb8`, the samples and the expected file of the `bpc1` precise case); source `cases/profiles/cmyk-lut16.icc`, target `cases/profiles/srgb-lcms.icc`, samples `cases/samples/cmyk-slice.u16` (10,657 samples, every value a multiple of 257).
- Register assets `conformance.icc` and `conformance.resample` (kind `corpus`, storage `lfs`, gate `commit`), `benchmark.resample` and `benchmark.colour`, `fuzz.icc-profile` (storage `git`).

**Test support** (`Darkraise.Imaging.Testing`)

- `IccCorpus` and `ResampleCorpus`: `Load()` reads the corpus's `cases.json` through `VerificationAssets.Path` and `ImagingTestingJsonContext`; `Cases`, `Excluded`, `Tolerances`, `Format(string token)` returning the `PixelFormat`, and `ReadSamples`/`ReadExpected` for a case; both honour `DARKRAISE_CONFORMANCE_GATES` through `ConformanceGates`.
- `JpegIccFixture.WithProfile(byte[] jpeg, ReadOnlySpan<byte> icc)`: the JPEG with the profile in APP2 `ICC_PROFILE` segments after SOI; `PngIccFixture.WithProfile(PixelBuffer pixels, ReadOnlySpan<byte> icc)`: a PNG of the pixels with the profile in `iCCP`, written by the default registry's PNG codec (both created in Task 9).
- `IccProfileBuilder` (created in Task 4, `tests/Darkraise.Imaging.Testing/IccProfileBuilder.cs`): hand-built profile bytes for tests, every "hand-built" profile of this plan: `Gray(double gamma)`, `Lab(int version)` (class `spac`, identity tables), `Xyz()`, `Matrix(int version, white point, optional curves)`, `RgbTable(int version)` (an RGB `lut16` or `lutAToB`/`lutBToA` profile sampling sRGB), `CmykTable(bool withB2A)`, and `WithHeader`/`WithTag`/`WithoutTag`/`Truncate` edits for the refusal cases.

**Fuzz, bench, AOT**

- Fuzz target id `icc-profile`, class `IccProfileTarget`, store `tests/assets/verification/fuzz/icc-profile/`.
- `Checksum.OfBytes(ReadOnlySpan<byte>)` in `tests/Darkraise.Benchmarks/Checksum.cs`: the existing hash over a buffer's raw bytes.
- Benchmark natives `stb-resize` (`tools/benchmarks/resample_bench.c`) and `lcms2` (`tools/benchmarks/colour_bench.c`); the six row ids of Global Constraints › Benchmarks; compare mode `self`.
- AOT checks: `("Imaging/Resampling", "resizes match pinned bytes")`, `("Imaging/Color", "profiles parse, convert and write")`, `("Imaging/Color/Icc", "table profiles link and interpolate")`, and the SIMD checks `simd ResamplePasses.Horizontal` and `simd ResamplePasses.Vertical`. The count is 116 today, 118 after Task 13 (the two SIMD checks) and 121 after Task 23 (the three module checks).

## Assumptions (evidence)

- The epic starts from the `master` commit that holds the simple-formats merge (spec Decision 2): the run's base
  `feat/resampling-colour` was cut at `master` `d4a6e7dbf` on 2026-12-09 (`git switch -c feat/resampling-colour master`
  with `git rev-parse HEAD` equal to `git rev-parse master`); `d4a6e7dbf` is `abf1bb1a2` (the merged head) plus the
  records commit `docs(plans): complete simple-formats`.
- Integration check baseline at `abf1bb1a2`, run 2026-12-08 on the dev host under the memory cap, red only on a known
  set that is not this epic's, so any other failing name during this plan is new:
  - core (`tools/test.sh --project core --exclude-trait Category=Corpus`, 881 s): xUnit host 32,111 with 7 failed
    (`WebPCodecQaAcceptanceTests.a24_the_worst_case_seed_runs_in_under_two_seconds_and_passes_the_oracle`, a Debug
    timing limit; `PngApngQaAcceptanceTests.a27_every_added_public_declaration_has_a_doc_comment` and
    `a27_every_folder_with_an_added_public_declaration_makes_cs1591_an_error`; `TestingPlatformToolingAcceptance` a1,
    a7, a10 and a14), framework host 4,445 with 1 failed (Git `A12: eight concurrent GitLog.ReadAsync loops …`);
  - `python3 -m unittest discover -s tools/tests -v`: 795 tests in 469 s, 2 failed (Data
    `test_data_base_exit_acceptance` A18; Data `test_data_postgres_sweep_acceptance` a27, a systemd scope name
    collision of this host). Under a host load average above 40 the same command reached a 1,500 s timeout inside
    `test_benchmark_corpus.GifBenchBuildTests`: give it 3,000 s.
- Hosted CI baseline at `abf1bb1a2` (push run 48107274878, 2026-12-08): the Linux job is red in `Test` on
  PngApngQa a27 (two facts) and TestingPlatformTooling a10, and in `Framework tests (JIT)` and `Framework coverage`
  on Git A12; every other step is green, the AOT, data and tool-test steps included. `corpus=true` dispatch
  48107276861: `Corpus tests` green. These four names are `master`'s own (simple-formats register row 53).
- Gates at `abf1bb1a2`: `no new project`, `conformance pending: none (bmp, bmp-suite, gif, ico, pnm, qoi, qoi-suite,
  tga)`, `fuzz floor: met (16 targets)`. Spec Decision 7's pre-edit check (`python3 tools/gates/fuzz_floor.py` after
  each task) starts from a met floor.
- The spec's riskiest assumption (table profiles, CMYK, intent linking and black point detection inside the tolerances):
  unverified — Task 2 verifies it. The slice is drawn as Tasks 1 and 2 because one task holding the reference tool, the
  generator, the corpus registration and the managed path scores 6 on the reducible axes (Rule S): Task 1 builds the
  reference the measurement needs and nothing else starts before Task 2 ends.
- That a LittleCMS 2.19.1 release archive exists at
  `https://github.com/mm2/Little-CMS/releases/download/lcms2.19.1/lcms2-2.19.1.tar.gz`: unverified — Task 1 verifies it
  (only `src/Darkraise/Imaging/Color/IccProfileReader.cs:9-13` names that version) and stops for the owner otherwise.
- The device class of the Lab and XYZ profiles LittleCMS's API creates (expected abstract): unverified — Task 1 verifies
  it and records it in `source.json`.
- What `stb_image_resize2.h` does at its edges and for `Nearest` and `Box` at non-integer ratios: unverified — Task 3
  verifies it and records each difference in `excluded`.
- Early CI point. The spec's `Early CI: midway — consented 2026-12-08` is written as `after task 17`, not ci-line.md's
  `after task 13` (`ceil(25/2)`): the spec's CI paragraph and the owner's answer at the spec review place the run
  "directly after §9 step 5", and Tasks 14 to 17 are the ones that change Windows-only code.
- That `stb_image_resize2.h` offers its sRGB data type at 8 bits only: unverified — Task 3 verifies it; the plan does
  not depend on it, because the reference tool does the linear-light conversion itself at every depth.
- Plan review, round 1 (`dforge:judge-opus`; the external panel returned no review: agy on quota, codex off by
  setting): executability 11, coherence 11 and assumptions 10 are borderline. Decision: its ten Important findings are
  fixed in the text above and no second round runs, since no finding was Critical and no score was 8 or below.
- `SimdGuardTests` finds vector kernels by reflection and wants a check named `simd <Type>.<Kernel>`
  (`tests/Darkraise.AotTests/Simd`, read by the plan reviewer on 2026-12-09), and `ModuleGuardTests` asks for a check
  per folder that makes CS1591 an error, subfolders apart; the counts 118 and 121 follow from that and are held by
  `CheckRegistryTests` against the workflow literals.
- File facts read on 2026-12-09 at `d4a6e7dbf`: `enum ResampleFilter` is declared in
  `src/Darkraise/Imaging/Transforms/ResampleKernels.cs:3`; `IccProfileReader` is used only by `ColorEngine.cs` and
  `IccProfileReaderTests.cs`; the two `ColorSpace != ColorSpaceClass.Rgb` gates are `ProfileCommands.cs:309` and
  `DocumentManager.Open.cs:526`; `tools/benchmarks/run.py:25` is `COMPARE_MODES = ("exact",)`; the AOT minimum is 116
  at `ci.yml` (two places) and `portable-tests.yml:145,161`; the `references` job's three steps are `ci.yml:269-311`.

## Task index

1. LittleCMS reference tool and the slice's reference data
2. Riskiest-assumption slice: the precise path and the fast table against LittleCMS
3. Resampling reference tool, corpus and convention record
4. ICC reader: ColorProfile.Parse, limits and refusals
5. Linking: sides, intents, connection spaces and black point compensation
6. ColorTransform.Create and the three paths
7. Colour pixel formats and alpha
8. Profile writer, LabD50 and built-in identity
9. Colour-converting sink, entry points and the layering rule
10. Kernel table and weight tables
11. ResamplingSink, the scalar passes and Resampler.Resize
12. Resample conformance runner, theory and guard
13. SIMD convolution passes
14. Engine on one reader, and the working-profile gates
15. Conversion on open and place
16. Profile embedding on export
17. Shared kernel table, the enum move and the TileResampler rename
18. Corpus kind values and the references job
19. ICC corpus, its theory and the hostile-input sweep
20. Fuzz target icc-profile
21. Benchmark compare mode self and raw checksums
22. Benchmark corpus, natives and the six rows
23. NativeAOT checks
24. Documentation, CS1591, changelog and notices
25. CI evidence: merge, push, references, corpus, Windows, macOS, AOT, bench and fuzz

---

### Task 1: LittleCMS reference tool and the slice's reference data

**Files:**
- Create: `tools/conformance/icc_reference.c`
- Create: `tools/conformance/icc_generate.py`
- Create: `tests/assets/verification/conformance/icc/source.json`
- Create: `tests/assets/verification/conformance/icc/cases.json`
- Create: `tests/assets/verification/conformance/icc/cases/profiles/cmyk-lut16.icc`, `cases/profiles/srgb-lcms.icc`, `cases/samples/cmyk-slice.u16`, `references/slice-cmyk-lut16-<intent>-<bpc>.u16` (eight files)
- Modify: `tests/assets/verification/register.json` (`conformance.icc`), `.gitattributes` (the corpus's `cases/**` and `references/**` in LFS, as `conformance/tga` has them)
- Test: `tools/tests/test_icc_generate.py`

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › Tools and corpora: the `icc_reference` commands, `icc_generate.py --slice`, the corpus layout and the slice cases.

**Items:** 2, 3
**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_icc_generate.py::SourcePinTests::test_pin_and_mismatch` (unit): `source.json`'s `lcms2.url` ends `lcms2-2.19.1.tar.gz`, `lcms2.sha256` is 64 lower-case hex digits and `lcms2.licence` is `MIT`; `icc_generate.check_pin(path, digest)` on a file of other bytes raises `GenerateError` whose message holds both digests; fails today because the module does not exist.
- `::SliceTests::test_slice_cases` (unit): `cases.json` has `schemaVersion` 1, `tolerances` `{"precise": {"u16": 32, "f32": 0.0005}, "matrix": {"u8": 1, "u16": 257}, "fast8": {"u8": 2}}`, exactly the twelve slice ids of Contracts, each with the ten keys of Global Constraints › Corpora, schemas; `cases/samples/cmyk-slice.u16` is 85,256 bytes with every little-endian value a multiple of 257; each of the eight expected files is 63,942 bytes; a `fast8` case names the expected file of its `bpc1` precise case; fails today because the corpus does not exist.
- `::SliceTests::test_recorded_facts` (unit): `source.json` holds `lcms2.createdClasses` with the four-character class `describe` printed for `lab2`, `lab4` and `xyz`, and `slice.blackPoints` with one XYZ triple per intent for `cmyk-lut16.icc`; fails today for the same reason.
- `::SliceTests::test_slice_is_reproducible` (integration, skipped when the pinned archive is neither cached nor reachable): `icc_generate.py --slice --out <tmp>` writes files byte-identical to the committed ones.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_icc_generate -v`
Expected: FAIL (`No module named` for the generator, or a missing `source.json`).

- [ ] **Step 3: Implement**

1. `icc_generate.py`: fetch the archive of Assumptions' URL into the build cache, record its SHA-256 in `source.json` on the first fetch and check it on every later one (`check_pin`), then compile LittleCMS's `src/*.c` with `icc_reference.c` in one `cc -O2 -I<include>` call linked with `-lm`. An archive that cannot be fetched, or whose digest differs from a recorded pin, stops for the owner (Global Constraints › Stops for the owner).
2. `icc_reference.c`: the three commands of Contracts. `make cmyk-lut16` builds a v2 output-class CMYK profile with `A2B0-2` (17 grid points) and `B2A0-2` (33 grid points) `lut16` tables sampled from an analytic ink model (each ink subtracts from its complement, black scales all three, the result taken through sRGB to Lab D50); `make srgb` saves `cmsCreate_sRGBProfile()`; `make lab2`, `lab4`, `xyz` save LittleCMS's built-in profiles unchanged. `describe` prints one `key=value` line per field, the class as its four-character signature and `cmsDetectBlackPoint`'s XYZ per intent.
3. `--slice`: the two profiles; the sample file (the 9⁴ grid over the 8-bit levels 0, 32, 64, 96, 128, 160, 192, 224, 255, then 4,096 quadruples from `random.Random(20261208)`, every value times 257, little-endian); the eight expected files through `transform … cmyk16 rgb16`; `cases.json`; `createdClasses` and `slice.blackPoints` in `source.json`.
4. Register `conformance.icc` (requirement ids `R5`, `R32`; `owningDoc` `conformance/README.md`; `passCriteriaRef` `conformance/icc`) and add the `.gitattributes` lines.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_icc_generate -v`, then `tools/test.sh --project core --timeout 900 "AssetRegister"`, then `python3 tools/gates/conformance_pending.py` and `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `conformance pending: none …`; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/icc_reference.c tools/conformance/icc_generate.py tools/tests/test_icc_generate.py tests/assets/verification/conformance/icc tests/assets/verification/register.json .gitattributes
git commit -m "test(colour): add the LittleCMS reference and slice"
```

### Task 2: Riskiest-assumption slice: the precise path and the fast table against LittleCMS

**Files:**
- Create: `src/Darkraise/Imaging/Color/Icc/IccReader.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccProfileData.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccLut.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccLink.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccPipeline.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccBlackPoint.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/FastTable8.cs`
- Create: `src/Darkraise/Imaging/Color/RenderingIntent.cs`
- Modify: `src/Darkraise/Imaging/Color/ColorProfile.cs` (an internal constructor over `IccProfileData` and the internal `Data` property)
- Create: `tests/Darkraise.Imaging.Testing/IccCorpus.cs`
- Modify: `tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs`
- Modify: `THIRD-PARTY-NOTICES.md` (Little CMS, MIT), `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`Ported`)
- Test: `tests/Darkraise.Tests/Imaging/Color/Icc/RiskiestAssumptionTests.cs`, `IccLutTests.cs`

**Interfaces:**
- Consumes: Contracts › Tools and corpora: the slice cases (Task 1).
- Produces: Contracts › Icc internals: `IccReader.Read` for the header, the tag table and `lut16Type`, `IccLut`, `IccBlackPoint`, `IccLink.Build`, `IccPipeline`, `FastTable8`; Contracts › Test support: `IccCorpus`.

**Items:** 2, 3
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `RiskiestAssumptionTests.cs::The_precise_path_is_within_32_of_littlecms` (integration, `Category=Conformance`, a theory over the eight precise slice cases): the pipeline from `cmyk-lut16.icc` to `srgb-lcms.icc` (the target read by today's `IccProfileReader`) at the case's intent and compensation, evaluated on the 10,657 samples and rounded to 16 bits, differs from the expected file by at most 32 on every channel of every sample; the failure message names the worst sample and its error; fails today because `IccLink` does not exist.
- `::The_fast_table_is_within_two_levels` (integration, the four `fast8` cases): `FastTable8.Build` of the same pipeline holds 17⁴ nodes of three floats, and its output for the samples divided by 257 differs from the expected values rounded to 8 bits (`(v + 128) / 257`) by at most 2; fails today for the same reason.
- `::The_detected_black_point_is_littlecms_s` (integration): `IccBlackPoint.Detect` for each intent equals `source.json`'s `slice.blackPoints` within 1e-4 per component.
- `IccLutTests.cs::Interpolation_returns_the_nodes_and_a_hand_computed_point` (unit): a 2×2×2 table with one output whose node value is `r + 2g + 4b` returns each node exactly and 4.0 at (0.5, 0.25, 0.75); a 2×2×2×2 table whose value is that plus `8k` returns 8.0 at (0.5, 0.25, 0.75, 0.5); a 2×2×2 table that is 1 at node (1, 1, 1) and 0 elsewhere returns 0.25 at (0.5, 0.25, 0.75), the tetrahedral answer (trilinear would give 0.09375); fails today because `IccLut` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "RiskiestAssumptionTests|IccLutTests"`
Expected: FAIL (compile error: `IccLink` is not defined).

- [ ] **Step 3: Implement**

1. `RenderingIntent`, and `ColorProfile`'s internal constructor over `IccProfileData` (kept in the internal `Data`), so `IccLink.Build` takes two profiles from this task on: the slice's source is built with it and its target comes from today's `IccProfileReader`. `IccReader.Read`: the 128-byte header, the tag table (bounds-checked, at most `MaxTags`) and `lut16Type` with its input and output curves, as much as this profile needs; Task 4 completes it. `IccCorpus` reads `cases.json`.
2. `IccLut`: the table held as floats, one-dimensional input and output curves, tetrahedral interpolation following LittleCMS's `cmsintrp.c` (the same tetrahedron choice and operation order), the fourth input linear between two three-dimensional evaluations.
3. `IccLink.Build`: the source `A2B` table for the intent, v2 Lab decoding, Lab to XYZ, black point compensation in XYZ between `IccBlackPoint.Detect`'s two points, absolute colorimetric by the media white points, then the target's inverse matrix and curves. `IccBlackPoint` follows `cmssamp.c`.
4. `FastTable8`: the pipeline evaluated at the 17⁴ nodes, interpolated as `IccLut` does.
5. Every file that follows LittleCMS's numerics opens with the five-line Origin header (Little CMS 2.19.1, MIT, the owner's attestation) and is listed in `PortedFileHeaderTests.Ported`; `THIRD-PARTY-NOTICES.md` gains the notice.
6. A case over its bound after the code matches `cmsintrp.c`, `cmssamp.c` and `cmscnvrt.c` line for line stops for the owner with the worst errors per case; the checkpoint's `verified:` field records the measured maximum of both paths.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "RiskiestAssumptionTests|IccLutTests|PortedFileHeaderTests|CorePortabilityTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color/Icc tests/Darkraise.Imaging.Testing/IccCorpus.cs tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs tests/Darkraise.Tests/Imaging/Color/Icc tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs THIRD-PARTY-NOTICES.md
git commit -m "feat(colour): link a CMYK table profile to sRGB"
```

### Task 3: Resampling reference tool, corpus and convention record

**Files:**
- Create: `tools/conformance/resample_reference.c`
- Create: `tools/conformance/resample_generate.py`
- Create: `tests/assets/verification/conformance/resample/source.json`
- Create: `tests/assets/verification/conformance/resample/cases.json`, with its `cases/*` and `references/*`
- Modify: `tests/assets/verification/register.json` (`conformance.resample`), `.gitattributes`
- Test: `tools/tests/test_resample_generate.py`

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › Tools and corpora: `resample_generate.py`, the `resample` corpus and its `excluded` list.

**Items:** 1
**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_resample_generate.py::ModelTests::test_kernels` (unit): `resample_generate.kernel` returns, within 1e-12, box 1, 0.5 and 0 at 0.25, 0.5 and 0.75; bilinear 0.75 at 0.25; bicubic 0.5625 at 0.5 and −0.0625 at 1.5; mitchell 8/9 at 0, 1/18 at 1 and −5/144 at 1.5; lanczos3 1 at 0, 0 at 1 and −4/(3π²) at 1.5; fails today because the module does not exist.
- `::ModelTests::test_weights` (unit): `resample_generate.weights("bilinear", 4, 2)` is `[(0, [0.5, 0.375, 0.125]), (1, [0.125, 0.375, 0.5])]` (first tap, normalised weights after edge clamping) within 1e-12, and every row of `weights(f, W, w)` sums to 1 for the six filters and (W, w) in (8, 4), (37, 10), (10, 37), (1, 5), (5, 1).
- `::CorpusTests::test_cases` (unit): `cases.json` has `tolerances` `{"u8": 1, "u16": 257, "f32": 0.004}`; ids are unique; every case has the eight keys of Global Constraints › Corpora, schemas; every compared case's reference file has `width·height·channels·bytes` bytes; every `excluded` entry has an `id` of a case and a non-empty `reason`.
- `::CorpusTests::test_floor` (unit): after exclusions each of the six filters has at least one compared case in each scale class (`down`, `up`, `anisotropic`) and each alpha mode (none, straight, premultiplied).
- `::CorpusTests::test_corpus_is_reproducible` (integration, skipped when the pinned header is neither cached nor reachable): `resample_generate.py --out <tmp>` writes files byte-identical to the committed ones.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_resample_generate -v`
Expected: FAIL (`No module named` for the generator).

- [ ] **Step 3: Implement**

1. `resample_generate.py` fetches `stb_image_resize2.h` at the head commit of `nothings/stb` on the day of the task from `raw.githubusercontent.com`, records the commit and SHA-256 in `source.json` and checks them on every later run; a header that cannot be fetched or whose digest differs from a recorded pin stops for the owner.
2. `resample_reference.c`: one command `resize <source> <W> <H> <channels> <format> <w> <h> <filter> <linear 0|1> <out>` over `stbir_resize` with `STBIR_EDGE_CLAMP`, the filters `STBIR_FILTER_POINT_SAMPLE`, `BOX`, `TRIANGLE`, `CATMULLROM` and `MITCHELL`, Lanczos3 through `stbir_set_filter_callbacks` (support 3), `STBIR_RGBA` for straight alpha and `STBIR_RGBA_PM` for premultiplied. Linear light is done by the tool, not by stb's 8-bit sRGB data type, so every depth has a route: the tool converts the colour channels to linear floats with the sRGB inverse transfer function, resizes as float, and re-encodes with the forward function, rounding half to even for the integer formats.
3. Sources (seeded, odd sizes between 31×23 and 97×61, raw rows): two gradients, a zone plate, a checkerboard, noise from `random.Random(20261208)` and an alpha edge. Cases: six filters × six scales (2:1, 3.7:1, 1:2.5, anisotropic 2:1 by 1:1.5, to one pixel, from one pixel) × `gray8`, `rgb8`, `rgba8`, `rgba8p`, `rgb16`, `rgbaf32` × linear light off and on.
4. The convention record: `kernel` and `weights` are Global Constraints › Resampling geometry and › Kernels in double precision, and a pure-Python resize built on them (the pixel steps of › Resampling pixels) is compared with the reference for every case under the tolerance, straight alpha after premultiplying both sides; a case over it goes to `excluded` with the reason `reference convention differs: max error <e>`. A class the floor test finds empty stops for the owner.
5. Register `conformance.resample` (requirement ids `R5`, `R31`) and add the `.gitattributes` lines.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_resample_generate -v`, then `tools/test.sh --project core --timeout 900 "AssetRegister"`, then `python3 tools/gates/conformance_pending.py` and `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the gates print what they printed after Task 1.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/resample_reference.c tools/conformance/resample_generate.py tools/tests/test_resample_generate.py tests/assets/verification/conformance/resample tests/assets/verification/register.json .gitattributes
git commit -m "test(resample): add the stb reference corpus"
```

### Task 4: ICC reader: ColorProfile.Parse, limits and refusals

**Files:**
- Modify: `src/Darkraise/Imaging/Color/ColorProfile.cs`, `src/Darkraise/Imaging/Color/Icc/IccReader.cs`, `src/Darkraise/Imaging/Color/Icc/IccProfileData.cs`
- Create: `src/Darkraise/Imaging/Color/ColorProfileLimits.cs`
- Create: `src/Darkraise/Imaging/Color/ProfileClass.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccTags.cs`
- Create: `tests/Darkraise.Imaging.Testing/IccProfileBuilder.cs`
- Create: `tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorProfileParseTests.cs`, `IccTagTypeTests.cs`, `IccProfileReaderTests.cs`

**Interfaces:**
- Consumes: Contracts › Icc internals: `IccReader.Read`, `IccLut` (Task 2).
- Produces: Contracts › `Darkraise.Imaging.Color`: `ColorProfile.Parse` and the properties beside it except `CanBeSource`, `CanBeTarget`, `ToIcc` and `LabD50`; `ColorProfileLimits`; the acceptance file; Contracts › Test support: `IccProfileBuilder`.

**Items:** 2, 3, 7
**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `ColorProfileParseTests.cs::Parse_reports_the_header` (unit): `cmyk-lut16.icc` gives `Version.Major` 2, `ProfileClass.Output`, `ColorSpaceClass.Cmyk`, a Lab `ConnectionSpace`, `IsMatrixShaper` false; `srgb-lcms.icc` gives 4, `Display`, `Rgb`, XYZ, true and a non-empty `Description`; hand-built gray, Lab (`spac` class) and XYZ profiles give their class and colour space; fails today because `Parse` does not exist.
- `::Parse_refuses` (unit, a theory): major version 5, class `link`, `abst` and `nmcl`, and data colour space `HSV ` each throw `UnsupportedFormatException`; an empty buffer, a header without `acsp`, a tag table running past the profile, a `lut16` whose grid does not fit its tag, a table whose channel count disagrees with the header, and a curve evaluating to a non-finite value each throw `MalformedFileException`; a 17 MiB buffer and a profile declaring 101 tags throw `ImageLimitExceededException` with under 16 KiB allocated on the calling thread (`GC.GetAllocatedBytesForCurrentThread`); a cancelled token throws `OperationCanceledException`.
- `::The_one_tag_rule` (unit): a tag entry whose offset lies outside the profile is skipped; a matrix RGB profile then missing a colourant throws `UnsupportedFormatException`; with a missing curve `Trc` equals sRGB's; a gray profile without `kTRC` has sRGB's curve; `RgbToXyz` and `Trc` of a gray, CMYK or table-based RGB profile throw `InvalidOperationException`.
- `IccTagTypeTests.cs` (unit, one fact per type on hand-built bytes): `curveType` with 0 entries is the identity, with one entry of gamma 2.2 gives 0.5^2.2 at 0.5, with three entries 0, 32768, 65535 gives 0.25 at 0.25 within 1e-4; `parametricCurveType` types 0 to 4 match their formula at 0.5 with sRGB's parameters; `XYZType` and `s15Fixed16ArrayType` decode 1.0 from `0x00010000`; `textDescriptionType` and `multiLocalizedUnicodeType` give the description; `lut8Type`, `lut16Type`, `lutAToBType` and `lutBToAType` give their grid sizes and channel counts.
- `IccProfileReaderTests.cs` (existing, switched): every assertion holds with `IccProfileReader.Read` replaced by `ColorProfile.Parse`, except that `bad-too-many-tags.icc` expects `ImageLimitExceededException` and the gray-profile test asserts the `kTRC` curve and that `RgbToXyz` throws.
- `resampling-colour.acceptance.cs::A9_…` and `A10_…` (the unit half) call the tests above.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ColorProfileParseTests|IccTagTypeTests|IccProfileReaderTests"`
Expected: FAIL (compile error: `ColorProfile.Parse` is not defined).

- [ ] **Step 3: Implement**

1. `IccReader.Read` in full, as Global Constraints › ICC parsing and › ICC untrusted input say: the size and tag-count limits before any allocation, every offset and size checked against the profile, the token once per tag, no allocation sized from the profile over four times its size, tabulated curves resampled to 8,193 floats.
2. `IccTags`: one reader per tag type of the list; a lookup-table tag whose sizes do not fit is malformed, a colourant, tone-curve or description tag whose sizes do not fit keeps today's answer.
3. `ColorProfile.Parse` and the new properties; `ColorSpaceClass` gains `Lab` and `Xyz`; the old `IccProfileReader` stays in place for `ColorEngine` until Task 14.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ColorProfileParseTests|IccTagTypeTests|IccProfileReaderTests|RiskiestAssumptionTests|ResamplingColourAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Imaging.Testing/IccProfileBuilder.cs tests/Darkraise.Tests/Imaging/Color tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): parse ICC profiles under limits"
```

### Task 5: Linking: sides, intents, connection spaces and black point compensation

**Files:**
- Modify: `src/Darkraise/Imaging/Color/Icc/IccLink.cs`, `src/Darkraise/Imaging/Color/Icc/IccBlackPoint.cs`, `src/Darkraise/Imaging/Color/ColorProfile.cs`
- Create: `src/Darkraise/Imaging/Color/Icc/IccPcs.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/Icc/IccLinkTests.cs`

**Interfaces:**
- Consumes: Contracts › Icc internals (Task 2); `ColorProfile.Parse` (Task 4).
- Produces: `IccLink.Build` for every profile kind on either side; `ColorProfile.CanBeSource` and `CanBeTarget`.

**Items:** 2, 3
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `IccLinkTests.cs::A_side_falls_back_as_littlecms_does` (unit, hand-built profiles): a table profile holding only `A2B0` serves all four intents from it; one holding `A2B0` and `A2B1` serves relative and absolute colorimetric from `A2B1`; an RGB profile with no table uses its matrix and curves; fails today because `IccLink` reads only the slice's shape.
- `::CanBeSource_and_CanBeTarget_predict_Build` (unit): for a CMYK profile with `A2B0` and no `B2A` tag, `CanBeSource` is true and `CanBeTarget` false for each intent, and `Build` with it as target throws `UnsupportedFormatException`; fails today because the members do not exist.
- `::Lab_encodings_are_reconciled` (unit): a v2 and a v4 identity Lab table profile map the device triple for L = 50, a = 20, b = −30 to the same connection-space value within 1e-4.
- `::Absolute_colorimetric_uses_the_media_white_points` (unit): between two matrix profiles whose `wtpt` are D50 and (0.9, 0.95, 0.8), source white under the absolute intent reaches the target as XYZ D50 scaled by the two white points, within 1e-5; under the relative intent it reaches target white.
- `::A_gray_target_inverts_kTRC_on_luminance` (unit): sRGB (0.5, 0.5, 0.5) to a gray profile with gamma 2.2 gives `Y^(1/2.2)` for sRGB's linear value of 0.5, within 1e-5; white gives 1.
- `::Compensation_applies_where_the_rule_says` (unit): with compensation off under the relative intent the pipeline has no scaling stage; between two v4 perceptual tables it has one whatever the option says; the built-in sRGB's detected black point is (0, 0, 0).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "IccLinkTests"`
Expected: FAIL (compile error: `CanBeSource` is not defined).

- [ ] **Step 3: Implement**

1. `IccLink.Build` as Global Constraints › Transforms says: both sides for gray, RGB, CMYK, Lab and XYZ profiles; the intent fallback (the requested tag, then tag 0, then the matrix and curves); `B2A` tables and inverted matrix and curves on the target side; the gray source and target.
2. `IccPcs`: XYZ and Lab conversion at D50, the v2 and v4 Lab encodings, `chad` in the absolute intent.
3. `IccBlackPoint` for every profile kind, following `cmssamp.c`; `CanBeSource` and `CanBeTarget` answer from the tags present.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "IccLinkTests|RiskiestAssumptionTests|PortedFileHeaderTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Tests/Imaging/Color/Icc tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs
git commit -m "feat(colour): link every profile kind and intent"
```

### Task 6: ColorTransform.Create and the three paths

**Files:**
- Modify: `src/Darkraise/Imaging/Color/ColorTransform.cs`, `src/Darkraise/Imaging/Color/Icc/FastTable8.cs`
- Create: `src/Darkraise/Imaging/Color/ColorConversionOptions.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorTransformCreateTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `IccLink.Build`, `FastTable8`, `IccBlackPoint` (Tasks 2 and 5).
- Produces: Contracts › `Darkraise.Imaging.Color`: `ColorTransform.Create`, `ColorConversionOptions`; Contracts › Icc internals: `ColorTransform.Path`.

**Items:** 2, 3
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ColorTransformCreateTests.cs::The_defaults_are_relative_colorimetric_with_compensation` (unit): `new ColorConversionOptions()` has `Intent` `RelativeColorimetric`, `BlackPointCompensation` true, `TargetFormat` null, `StrictProfiles` false and `Limits` equal to `new ColorProfileLimits()`; fails today because the type does not exist.
- `::The_path_is_chosen_at_Create` (unit, a theory on `Path`): sRGB to Adobe RGB at `Bgra8` with compensation off is `Matrix`; the same with compensation on is `Matrix` (both black points are zero); the same at 16 bits is `Matrix`; absolute colorimetric between profiles of equal white points is `Matrix` and of different white points at 8 bits is `Fast8`; a float format is `Precise`; `cmyk-lut16.icc` to sRGB is `Fast8` at 8 bits and `Precise` at 16; a gray 8-bit source (`IccProfileBuilder.Gray(2.2)`) to a table target is `Fast8` with a 256-entry table; an 8-bit RGB table source (`IccProfileBuilder.RgbTable(2)`) has a 33³ table.
- `::The_matrix_path_gives_todays_bytes` (unit): for 256 pinned `Bgra8` pixels, sRGB to Display P3 through `Create` gives 1,024 bytes whose SHA-256 is a literal in the test, recorded in Step 1 from the transform `ColorEngine.GetTransform` returns before `Create` exists (so the test keeps its meaning after Task 14 routes the engine through `Create`).
- `::Create_throws_for_a_side_without_a_path` (unit): a target whose `CanBeTarget` is false throws `UnsupportedFormatException`.
- `::A_transform_is_safe_from_several_threads` (unit): eight threads converting the same 4,096 pixels through one `Fast8` and one `Precise` transform all get the single-threaded bytes.
- `resampling-colour.acceptance.cs::A13_…` (its default-options half) calls the first test.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ColorTransformCreateTests"`
Expected: FAIL (compile error: `ColorTransform.Create` is not defined).

- [ ] **Step 3: Implement**

1. `Create` chooses the path by Global Constraints › Three paths and keeps the existing arithmetic, unchanged, as the matrix path; in this task the formats it accepts are the `Rgb`-model 8-bit and 16-bit formats today's transform handles, `cmyk8`, `cmyk16`, `gray8` and the float RGB formats (Task 7 adds the rest).
2. `FastTable8` gains the three-input (33³) and gray (256 entries, not interpolated) forms.
3. The precise path runs `IccPipeline.Evaluate` per band, unclamped for float formats; a transform holds no mutable state after `Create`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ColorTransformCreateTests|ColorEngineTests|TransferCurveTests|RiskiestAssumptionTests|ResamplingColourAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Tests/Imaging/Color/ColorTransformCreateTests.cs tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): choose a transform path at Create"
```

### Task 7: Colour pixel formats and alpha

**Files:**
- Create: `src/Darkraise/Imaging/Color/Icc/PixelCodec.cs`
- Modify: `src/Darkraise/Imaging/Color/ColorTransform.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorTransformFormatTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ColorTransform.Create` (Task 6).
- Produces: Contracts › Icc internals: `PixelCodec`; `Create` for every format of Global Constraints › Colour pixel formats.

**Items:** 2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ColorTransformFormatTests.cs::Every_interleaved_format_is_accepted` (unit, a theory over each `Gray`, `Rgb` (each channel order, alpha first and last), `Cmyk` (plain and `Inverted`) and `Lab` format at `UInt8`, `UInt16`, `Float16` and `Float32`, as source and as target): `Create` succeeds with the profile of the format's model and converts 16 pixels without throwing; fails today because `Create` accepts only Task 6's formats.
- `::Channel_order_is_honoured` (unit): sRGB to sRGB from `Rgba8` (10, 20, 30, 40) to `Bgra8` gives (30, 20, 10, 40), and to `Argb8` gives (40, 10, 20, 30).
- `::Lab_and_xyz_encodings` (unit): with `LabD50` on both sides, 8-bit (255, 128, 128) and 16-bit (65535, 32896, 32896) both decode to L = 100, a = 0, b = 0 and convert to `Float32` (100, 0, 0) within 1e-3; an XYZ profile with an `Rgb16` format reads 32768 as 1.0.
- `::Alpha_is_carried` (unit): straight 8-bit alpha 128 becomes 32896 at 16 bits; a premultiplied source is divided by alpha before the conversion and multiplied after it (a pixel of alpha 0 gives colour 0); a target without alpha drops it; a source without alpha gives 255, 65535 or 1.0.
- `::A_model_mismatch_names_both` (unit): `Create` with a CMYK profile and an `Rgb8` format throws `ArgumentException` whose message contains `Cmyk` and `Rgb`.
- `resampling-colour.acceptance.cs::A14_…` calls these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ColorTransformFormatTests"`
Expected: FAIL (`Every_interleaved_format_is_accepted` throws for `Lab16`).

- [ ] **Step 3: Implement**

1. `PixelCodec` decodes a band of any accepted format to the pipeline's floats and encodes back: integers divided by their maximum, the Lab and XYZ encodings, `Cmyk` `Inverted`, channel order and alpha position from the `PixelFormat`, half floats through `Half`, integer results clamped and rounded half to even.
2. Alpha carriage around the pipeline as Global Constraints › Colour pixel formats says. The matrix and fast paths keep their own byte loops and use `PixelCodec` only for the layouts they do not handle.
3. `Create` validates model against profile colour space before anything is built.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ColorTransformFormatTests|ColorTransformCreateTests|ColorEngineTests|ResamplingColourAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Tests/Imaging/Color/ColorTransformFormatTests.cs tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): convert every interleaved format"
```

### Task 8: Profile writer, LabD50 and built-in identity

**Files:**
- Create: `src/Darkraise/Imaging/Color/Icc/IccWriter.cs`
- Modify: `src/Darkraise/Imaging/Color/ColorProfile.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorProfileWriterTests.cs`

**Interfaces:**
- Consumes: `ColorProfile.Parse` (Task 4).
- Produces: Contracts › `Darkraise.Imaging.Color`: `ToIcc()`, `ColorProfile.LabD50`, `Parse` returning a built-in for its own bytes; Contracts › Icc internals: `IccWriter`.

**Items:** 2
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `ColorProfileWriterTests.cs::A_built_in_is_byte_stable_and_parses_back_to_itself` (unit, a theory over sRGB, Adobe RGB, Display P3 and `LabD50`): two `ToIcc()` calls return equal bytes; `Parse` of them returns the same instance (`Assert.Same`) with an empty `IccBytes`; fails today because `ToIcc` does not exist.
- `::The_written_header_is_fixed` (unit): byte 8 is 4; the class is `mntr` for the three RGB profiles and `spac` for `LabD50`; the creation date (bytes 24 to 35) is 2026-01-01 00:00:00; bytes 80 to 99 (creator and profile id) are zero; the RGB profiles hold exactly the tags `desc`, `cprt`, `wtpt`, `chad`, `rXYZ`, `gXYZ`, `bXYZ`, `rTRC`, `gTRC`, `bTRC`, with parametric curves; `LabD50` holds `desc`, `cprt`, `wtpt`, `A2B0` and `B2A0` with identity tables.
- `::A_reparsed_copy_keeps_the_numbers` (unit): the bytes with one description character changed parse to a new profile whose `RgbToXyz` equals the built-in's within 1e-4 per element (s15Fixed16) and whose `Trc` agrees within 1e-6 at 17 points.
- `::A_parsed_profile_returns_its_bytes` (unit): `Parse(bytes).ToIcc()` equals `bytes` for `cmyk-lut16.icc`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ColorProfileWriterTests"`
Expected: FAIL (compile error: `ToIcc` is not defined).

- [ ] **Step 3: Implement**

1. `IccWriter.Write`: the v4 header and tag table with tags in the order the test lists, 4-byte aligned, `multiLocalizedUnicodeType` for `desc` and `cprt`, `s15Fixed16` colourants adapted to D50 with the Bradford `chad`, `parametricCurveType` curves, the bytes cached per built-in.
2. `ColorProfile.LabD50` (colour space `Lab`, class `ColorSpace`, usable as source and target at every intent); `ToIcc()`; `Parse` compares its input with each built-in's bytes before parsing.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ColorProfileWriterTests|ColorProfileParseTests|ColorEngineTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Tests/Imaging/Color/ColorProfileWriterTests.cs
git commit -m "feat(colour): write the built-in profiles as ICC v4"
```

### Task 9: Colour-converting sink, entry points and the layering rule

**Files:**
- Create: `src/Darkraise/Imaging/Color/ColorConvertingSink.cs`
- Create: `src/Darkraise/Imaging/Color/ColorConverter.cs`
- Create: `src/Darkraise/Imaging/Color/CodecRegistryColorExtensions.cs`
- Create: `src/Darkraise/Imaging/Color/ColorConversionOutcome.cs`
- Create: `tests/Darkraise.Imaging.Testing/JpegIccFixture.cs`
- Create: `tests/Darkraise.Imaging.Testing/PngIccFixture.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorConvertingSinkTests.cs`, `ColorEntryPointTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ColorTransform.Create` (Tasks 6 and 7), `ToIcc()` (Task 8), `ColorProfile.Parse` (Task 4).
- Produces: Contracts › `Darkraise.Imaging.Color`: `ColorConvertingSink`, `ColorConverter`, `CodecRegistryColorExtensions`, `ColorConversionOutcome`; Contracts › Layering test; Contracts › Test support: `JpegIccFixture`.

**Items:** 2, 5, 9
**Depends on:** Task 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ColorConvertingSinkTests.cs::Outcome_follows_the_source_profile` (unit, a theory, target sRGB unless said): no profile gives `AssumedDefault` and a null reason; a truncated profile, a 17 MiB profile, a 101-tag profile, an abstract-class profile and a CMYK profile on RGB pixels each give `ProfileIgnored` with a non-empty `IgnoredProfileReason`; CMYK pixels with no profile, and with a truncated one (reason set), give `FormulaCmyk` and bytes equal to `PixelConverter`'s for an sRGB target, and those bytes converted from sRGB for a Display P3 target; CMYK pixels with `DefaultCmykProfile` set give `AssumedDefault`; an embedded Adobe RGB profile gives `Converted`; pixels whose profile parses to the target's `Id` give `AlreadyInTarget` and identical rows; fails today because the sink does not exist.
- `::Strict_profiles_throw` (unit): with `StrictProfiles` each ignored case rethrows its `FileFormatException` subclass and the mismatch throws `UnsupportedFormatException`.
- `::The_inner_header_is_the_target_s` (unit): the inner sink's header has a null ICC profile for an sRGB target and `DisplayP3.ToIcc()` for Display P3; with `TargetFormat` null an `Rgba16` source keeps `Rgba16`, a `Cmyk8` source gives `Rgb8`, a `Gray8` source with straight alpha gives `Rgba8`, and an XYZ target from a `UInt8` source is `UInt16`; a planar source throws `CodecUnavailableException` from `Begin`.
- `::A_cancelled_token_stops_the_conversion` (unit): through the internal constructor, a token cancelled inside the inner sink's first `WriteRows` makes the next band of a 1,024-row image throw `OperationCanceledException` and the inner sink gets no further call; `ColorConverter.Convert` and `DecodeToProfile` with an already-cancelled token throw `OperationCanceledException`.
- `ColorEntryPointTests.cs::DecodeToProfile_equals_the_transform_of_the_plain_decode` (integration): for a JPEG encoded by the default registry from a 64×64 gradient and given Adobe RGB's `ToIcc()` by `JpegIccFixture`, and for the first CMYK case of `conformance/jpeg/manifest.json` given `cmyk-lut16.icc`, `DecodeToProfile(…, ColorProfile.SRgb)` returns the bytes `ColorTransform.Create(…).Transform` gives for `DecodeToBuffer`'s pixels, with `IccProfile` null; `ColorConverter.Convert` of the decoded buffer returns the same bytes; both `out` overloads return `Converted`; `ColorConverter.Convert` of a planar buffer throws `NotSupportedException`.
- `CodecArchitectureAcceptanceTests.cs::The_colour_and_resampling_modules_keep_their_layer` (unit): the rule of Contracts › Layering test over the core assembly's IL, and the rule's namespace list holds `Darkraise.Imaging.Resampling` and `Darkraise.Imaging.Color`; fails today because the list holds neither.
- `resampling-colour.acceptance.cs::A16_…`, `A17_…` (the layering fact and the decode conformance theory, unchanged), `A18_…` and `A25_…` call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ColorConvertingSinkTests|ColorEntryPointTests|CodecArchitectureAcceptanceTests"`
Expected: FAIL (compile error: `ColorConvertingSink` is not defined).

- [ ] **Step 3: Implement**

1. `ColorConvertingSink` as Global Constraints › Applying colour says: the source profile resolved at `Begin` under `options.Limits`, the precedence `FormulaCmyk`, `ProfileIgnored`, `AssumedDefault`, one transform per `Begin`, rows passed through for `AlreadyInTarget`, the ink formula's sRGB result converted on to another target, the default target format rule, the inner header.
2. `ColorConverter.Convert` and `DecodeToProfile` run it into a `BufferSink`; `extensionHint` goes to `CodecRegistry.Decode`.
3. The architecture rule, with its namespace list; if an existing type of `Darkraise.Imaging.Color` breaks it, the task stops with a `blocked-plan` item naming the type, because the spec asserts none does.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ColorConvertingSinkTests|ColorEntryPointTests|CodecArchitectureAcceptanceTests|ResamplingColourAcceptanceTests"`, then the Integration check (this is the third task since the last full run), then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the Integration check fails only on the baseline names of Assumptions; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Color tests/Darkraise.Imaging.Testing/JpegIccFixture.cs tests/Darkraise.Imaging.Testing/PngIccFixture.cs tests/Darkraise.Tests/Imaging/Color tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): convert on decode when asked"
```

### Task 10: Kernel table and weight tables

**Files:**
- Create: `src/Darkraise/Imaging/Resampling/ResampleFilter.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResampleOptions.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResampleKernel.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResampleWeights.cs`
- Test: `tests/Darkraise.Tests/Imaging/Resampling/ResampleKernelTableTests.cs`, `ResampleWeightsTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: Contracts › `Darkraise.Imaging.Resampling`: `ResampleFilter` (the new enum; `Darkraise.Imaging.Transforms.ResampleFilter` stays until Task 17, and no file imports both namespaces before then), `ResampleOptions`, `ResampleKernel`; Contracts › Resampling internals: `ResampleWeights.Build`.

**Items:** 1
**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `ResampleKernelTableTests.cs::Kernel_values_match_the_formulas` (unit): `ResampleKernel.Evaluate` returns, within 1e-12, the values `test_resample_generate.py::test_kernels` lists (Box 1, 0.5, 0 at 0.25, 0.5, 0.75; Bilinear 0.75 at 0.25; Bicubic 0.5625 at 0.5 and −0.0625 at 1.5; Mitchell 8/9 at 0, 1/18 at 1 and −5/144 at 1.5; Lanczos3 1 at 0, 0 at 1 and −4/(3π²) at 1.5) and 0 at and beyond each radius except Box at 0.5; fails today because `ResampleKernel` does not exist.
- `::Radii_and_enum_values` (unit): the radii are 0.5, 1, 2, 2 and 3 for `Box`, `Bilinear`, `Bicubic`, `Mitchell` and `Lanczos3`; the enum's numeric values are `Nearest` 0, `Bilinear` 1, `Bicubic` 2, `Lanczos3` 3, `Box` 4, `Mitchell` 5; for `Nearest`, `Radius` and `Evaluate` at 0, 0.25 and 0.5 equal `Darkraise.Imaging.Transforms.ResampleKernels`' answers for its `Nearest`.
- `::Options_defaults` (unit): `new ResampleOptions()` has `Filter` `Lanczos3`, `LinearLight` false and `SourceRegion` null.
- `ResampleWeightsTests.cs::Bilinear_four_to_two` (unit): the table for (`Bilinear`, 0, 4, 2) is first tap 0 with weights 0.5, 0.375, 0.125 and first tap 1 with 0.125, 0.375, 0.5, within 1e-7.
- `::Rows_sum_to_one_inside_the_bound` (unit): for the five filters and (W, w) in (8, 4), (37, 10), (10, 37), (1, 5), (5, 1), each row sums to 1 within 1e-6, every tap lies inside the source range, and the table holds at most `(2r + 2)·max(W, w)` weights; with `sourceStart` 3 and length 5 no tap is below 3 or above 7.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResampleKernelTableTests|ResampleWeightsTests"`
Expected: FAIL (compile error: `ResampleKernel` is not defined).

- [ ] **Step 3: Implement**

1. The enum, the options record and `ResampleKernel` with Global Constraints › Kernels' formulas in double precision.
2. `ResampleWeights.Build` by › Resampling geometry: the centre `(i + 0.5)·s − 0.5`, the stretched support on minification, edge taps folded onto the nearest edge pixel, weights divided by their sum in double precision and stored as floats, in one array rented from `CodecBuffers` by the caller.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResampleKernelTableTests|ResampleWeightsTests|CodecArchitectureAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Resampling tests/Darkraise.Tests/Imaging/Resampling
git commit -m "feat(resample): add the kernel and weight tables"
```

### Task 11: ResamplingSink, the scalar passes and Resampler.Resize

**Files:**
- Create: `src/Darkraise/Imaging/Resampling/ResamplingSink.cs`
- Create: `src/Darkraise/Imaging/Resampling/Resampler.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResamplePasses.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResamplePixels.cs`
- Test: `tests/Darkraise.Tests/Imaging/Resampling/ResamplerTests.cs`, `ResamplingSinkTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: Contracts › Resampling internals: `ResampleWeights.Build`; `ResampleKernel` (Task 10).
- Produces: Contracts › `Darkraise.Imaging.Resampling`: `Resampler`, `ResamplingSink`; Contracts › Resampling internals: `ResamplePasses`' scalar entry points.

**Items:** 1
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ResamplerTests.cs::Equal_size_copies_and_constants_stay` (unit): for each of the six filters a resize to the source's size returns its bytes; a constant image of every accepted integer format stays that value exactly at 37×29 to 10×8, 10×8 to 37×29 and 37×29 to 37×8; a constant `Float16` and `Float32` image stays within 1e-5 relative; fails today because `Resampler` does not exist.
- `::Transparent_red_does_not_bleed` (unit): a 4×1 straight `Rgba8` row of two (255, 0, 0, 0) and two (0, 0, 255, 255) pixels halved with `Bilinear` has red 0 in both output pixels, and an output pixel of alpha 0 has colour 0.
- `::Checkerboard_box` (unit): an 8×8 `Gray8` checkerboard of 0 and 255 halved with `Box` is 128 everywhere without `LinearLight` and 188 with it.
- `::Refusals` (unit): a planar buffer throws `NotSupportedException` naming the format; `LinearLight` on `Cmyk8` and on `Lab16` throws `ArgumentException`; a size of 0×5 throws `ArgumentOutOfRangeException`; `Supports` is false for the planar format and true for `Rgba8`; `SourceRegion` (2, 2, 4, 4) of an 8×8 image resized to 4×4 equals the crop's bytes.
- `ResamplingSinkTests.cs::The_sink_equals_Resize_under_every_chunking` (unit): for a 37×29 `Rgba8` noise image to 10×8 and to 60×45 with `Lanczos3`, rows delivered one at a time, in bands of 7 and in one call give `Resize`'s bytes; the inner header carries the source's ICC profile and orientation and the target size.
- `::The_rents_are_bounded` (unit, through `CodecBuffers`' hooks): a generated 16000×16000 `Rgba8` source streamed in bands of 64 rows to 400×400 with `Lanczos3` rents under 8 MiB in total; a 4000×16000 source to 4000×4 rents under 4 MiB; every rent is made in `Begin` and returned by the last row.
- `::The_sink_refuses_in_Begin_and_stops_on_cancellation` (unit): a planar header, and `LinearLight` with a `Cmyk8` header, throw `CodecUnavailableException` from `Begin` before any row; a token cancelled inside the inner sink's first `WriteRows` ends the resize with `OperationCanceledException` and the inner sink gets no further call; a target size below 1 throws `ArgumentOutOfRangeException` from the constructor.
- `resampling-colour.acceptance.cs::A2_…` to `A7_…` call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResamplerTests|ResamplingSinkTests"`
Expected: FAIL (compile error: `Resampler` is not defined).

- [ ] **Step 3: Implement**

1. `ResamplePixels`: the pixel steps of Global Constraints › Resampling pixels, per row, to and from 32-bit floats (decode, optional inverse sRGB transfer through `SrgbTransfer`, premultiply, and their inverses with clamping and half-to-even rounding).
2. `ResamplePasses.Horizontal` and `Vertical`, scalar, one multiply and one add per tap in tap order.
3. `ResamplingSink` by › Resampling streaming: both weight tables and at most seven float rows at the target width rented at `Begin`; the horizontal pass per incoming row; the vertical pass as a ring of filtered rows when the height is kept or enlarged and as accumulator rows per open output row when it is reduced; the token once per output row and once per `WriteRows`; the equal-size copy; `Nearest` without the table.
4. `Resampler.Resize` validates, then feeds the buffer's rows through a `ResamplingSink` into a `BufferSink`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResamplerTests|ResamplingSinkTests|ResamplingColourAcceptanceTests|CodecArchitectureAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Resampling tests/Darkraise.Tests/Imaging/Resampling tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(resample): resize buffers and streams"
```

### Task 12: Resample conformance runner, theory and guard

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/ResampleCorpus.cs`
- Modify: `tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ResampleConformanceTests.cs`, `ResampleManifestGuardTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: Contracts › Tools and corpora: the `resample` corpus (Task 3); `Resampler.Resize` (Task 11).
- Produces: Contracts › Test support: `ResampleCorpus`.

**Items:** 1
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `ResampleConformanceTests.cs::Every_compared_case_matches_the_reference` (integration, `Category=Conformance`, a theory over the cases not in `excluded`): `Resampler.Resize` of the case's source with its filter, `LinearLight` and target size differs from the reference by at most the corpus tolerance of its depth (1, 257 or 0.004), a straight-alpha case after premultiplying both sides; the theory honours `DARKRAISE_CONFORMANCE_GATES` and skips an unfetched LFS file as `ConformanceTests` does; fails today because `ResampleCorpus` does not exist.
- `ResampleManifestGuardTests.cs::The_corpus_keeps_its_floor` (unit): after exclusions each filter has a compared case in each scale class and each alpha mode, every `excluded` id names a case and has a reason, and each excluded case is named by a `[Fact]` of `ResampleExcludedCaseTests` (below) through a `// excluded: <id>` comment.
- `ResampleExcludedCaseTests.cs` (unit, one fact per convention class `cases.json` excludes): the hand-computed output of Global Constraints › Kernels for that class, for example `Nearest` at 3.7:1 taking the pixel at `floor((i + 0.5)·3.7)`.
- `resampling-colour.acceptance.cs::A1_…` calls `ResampleKernelTableTests` and the theory.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResampleConformanceTests|ResampleManifestGuardTests|ResampleExcludedCaseTests"`
Expected: FAIL (compile error: `ResampleCorpus` is not defined).

- [ ] **Step 3: Implement**

1. `ResampleCorpus` per Contracts › Test support, its JSON types in `ImagingTestingJsonContext`.
2. A compared case that misses its tolerance is a resampler defect, fixed in `src/Darkraise/Imaging/Resampling`; a case is never moved to `excluded` from this task (the list is Task 3's record).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResampleConformanceTests|ResampleManifestGuardTests|ResampleExcludedCaseTests|ResamplingColourAcceptanceTests"`, then the Integration check, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the Integration check fails only on the baseline names; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing tests/Darkraise.Tests/Imaging/Conformance tests/Darkraise.Tests/Imaging/Resampling tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs src/Darkraise/Imaging/Resampling
git commit -m "test(resample): hold the resampler to the corpus"
```

### Task 13: SIMD convolution passes

**Files:**
- Modify: `src/Darkraise/Imaging/Resampling/ResamplePasses.cs`
- Create: `src/Darkraise/Imaging/Resampling/ResamplePasses.Simd.cs`
- Create: `tests/Darkraise.AotTests/Modules/SimdChecks.Resampling.cs`
- Modify: `.github/workflows/ci.yml`, `.github/workflows/portable-tests.yml` (`--minimum-expected-checks 118`), `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Resampling/ResampleSimdTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ResamplePasses`' scalar entry points (Task 11); `ResampleCorpus` (Task 12).
- Produces: Contracts › Resampling internals: `ResamplePasses`' `V128` and `V256` entry points and the dispatch.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ResampleSimdTests.cs::Each_width_equals_scalar_on_seeded_rows` (unit): for both passes, 1 to 4 channels, widths 1, 7, 8, 9, 31 and 64 and tap counts 1 to 14, rows from `new Random(20261209)` give bit-identical floats through `Scalar`, `V128` and `V256` (a width the processor lacks is skipped the way the existing SIMD kernel tests skip it); fails today because `V128` is not defined.
- `::Each_width_equals_scalar_on_the_corpus` (integration, `Category=Conformance`): with the dispatch forced to each width in turn, every compared resample corpus case gives the scalar run's bytes.
- `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs` (existing, extended): `CheckRegistry.All` holds `simd ResamplePasses.Horizontal` and `simd ResamplePasses.Vertical`, each comparing the 128-bit and 256-bit paths with scalar, and its count is 118, the literal at the four workflow places; `SimdGuardTests` passes.
- `resampling-colour.acceptance.cs::A8_…` (the JIT half) calls these.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResampleSimdTests"`
Expected: FAIL (compile error: `ResamplePasses.V128` is not defined).

- [ ] **Step 3: Implement**

1. `Vector128` and `Vector256` paths for both passes with the scalar path's operations in its order: one multiply and one add per tap, no fused multiply-add, the same tail handling per pixel, so the floats are identical.
2. The dispatch through `SimdSupport` and the test-only width override; `SimdSupport.cs` itself does not change (a frozen file).
3. `SimdGuardTests` finds vector kernels by reflection, so the two SIMD checks land here: `SimdChecks.Resampling.cs` through `SimdHarness`, and the count 118 at the four workflow places and in any tool test that names the literal.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResampleSimdTests|ResampleConformanceTests|ResamplingSinkTests|SimdGuardTests|CheckRegistryTests|ResamplingColourAcceptanceTests"`, then `timeout 900 python3 -m unittest tools.tests.test_workflows tools.tests.test_aot_matrix_acceptance -v`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Resampling tests/Darkraise.Tests/Imaging/Resampling tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs tests/Darkraise.AotTests tests/Darkraise.Tests/Aot .github/workflows tools/tests
git commit -m "perf(resample): vectorise both convolution passes"
```

### Task 14: Engine on one reader, and the working-profile gates

**Files:**
- Delete: `src/Darkraise/Imaging/Color/IccProfileReader.cs`
- Modify: `src/Darkraise/Imaging/Color/ColorEngine.cs`, `ColorTransform.cs`, `src/Darkraise/Imaging/Documents/Commands/ProfileCommands.cs`, `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`, `src/Darkraise/Imaging/Formats/Dfp/DfpReader.cs`, `src/Darkraise/Imaging/Formats/Export/ExportService.cs`
- Test: `tests/Darkraise.Tests/Imaging/Color/ColorEngineTests.cs`, `IccProfileRegistryTests.cs`, `IccProfileReaderTests.cs`, `TransferCurveTests.cs`, `ProfileCommandTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/FlattenToRgba8Tests.cs`, `tests/Darkraise.Tests/Imaging/Color/Icc/RiskiestAssumptionTests.cs` (its target read through `ColorProfile.Parse`); `resampling-colour.acceptance.cs`
- Create: `tests/Darkraise.Tests/Imaging/Color/WorkingProfileGateTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Formats/ExportBaselineTests.cs`

**Interfaces:**
- Consumes: `ColorProfile.Parse`, `IsMatrixShaper` (Task 4); `ColorTransform.Create` (Tasks 6 and 7).
- Produces: Contracts › `Darkraise.Imaging.Color`: `ColorTransformKey(ColorProfileId From, ColorProfileId To, PixelFormat Format)`; `Darkraise.Imaging.Color.PixelLayout` removed.

**Items:** 4
**Depends on:** Task 9
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `WorkingProfileGateTests.cs::A_table_based_rgb_profile_is_not_a_working_profile` (unit): for an RGB `lut16` profile built by the test, `ColorEngine.RegisterProfile` throws `UnsupportedFormatException`; the assign-profile and convert-to-profile commands fail with the result a gray profile gets today (the same `ActionResult` or exception type and message key as `ProfileCommandTests`' gray case); `DocumentManager.ResolveEmbeddedProfile` returns sRGB's id for it; fails today because the gates test `ColorSpace == Rgb`, which the profile satisfies.
- `::A_dfp_with_a_non_matrix_profile_opens_on_srgb` (integration): a `.dfp` written with a table-based RGB, a gray and a CMYK profile opens, registers none of them and its transforms are sRGB's, as for an unparseable profile.
- `ExportBaselineTests.cs::Srgb_export_bytes_are_pinned` (integration, written and run before any change of this task): for one pinned sRGB document, the export to every portable format the engine exports (JPEG, PNG, WebP, GIF, BMP, TGA, PNM, QOI, ICO) under `MetadataPolicy.Preserve` and `StripAll` has the SHA-256 recorded in the test from the unchanged engine; it is A21's "before this epic" baseline and passes before and after every later task.
- `ColorEngineTests.cs` and the three other colour test files (existing): every assertion on an observable result is unchanged; only `PixelLayout.Bgra8` and `PixelLayout.Bgra16` become the `PixelFormat` values and `IccProfileReader.Read` becomes `ColorProfile.Parse`.
- `resampling-colour.acceptance.cs::A21_…` (its colour half) and `A32_…` call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "WorkingProfileGateTests|ExportBaselineTests"`
Expected: `ExportBaselineTests` passes; `WorkingProfileGateTests` FAILS (`RegisterProfile` returns a profile instead of throwing).

- [ ] **Step 3: Implement**

1. First, with no source file changed, write `ExportBaselineTests`, record its hashes and see it pass. Then `ColorEngine.LoadProfile` and `RegisterProfile` call `ColorProfile.Parse`; `GetTransform` builds through `ColorTransform.Create` with `RelativeColorimetric` and `BlackPointCompensation` false for the key's format; `IccProfileReader.cs` is deleted.
2. `ColorTransformKey` takes a `PixelFormat`; the enum `Darkraise.Imaging.Color.PixelLayout` is removed and its 22 uses in the eight portable files of Contracts move to the `Bgra8` and `Bgra16` formats. Grep `src/Darkraise.Win32UI`, `src/Darkraise.Imaging.Editor` and their test projects for `ColorTransformKey` and the enum and change any use there the same way (they are not built on this host).
3. The four gates of Global Constraints › Engine, working profiles test `IsMatrixShaper`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 1500 "Imaging.Tests.Color|Imaging.Tests.Formats|Imaging.Tests.Documents|ResamplingColourAcceptanceTests"`, then `rg -n "IccProfileReader\.|class IccProfileReader\b|Color\.PixelLayout" src tests` (no match), then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging/Color src/Darkraise/Imaging/Documents src/Darkraise/Imaging/Formats tests/Darkraise.Tests/Imaging
git commit -m "refactor(colour): put the engine on one ICC reader"
```

### Task 15: Conversion on open and place

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs` (`DecodeToSurfaceAsync`), `src/Darkraise/Imaging/ImportWarning.cs`, `src/Darkraise/Imaging/Formats/PlacedSourceLoader.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/OpenColourConversionTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ColorConvertingSink` (Task 9); the gates of Task 14; `JpegIccFixture`.
- Produces: `ImportWarningKind.ProfileConverted`.

**Items:** 4
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `OpenColourConversionTests.cs::A_non_matrix_profile_is_converted_on_open` (integration, a theory): the CMYK JPEG carrying `cmyk-lut16.icc`, a gray PNG carrying a gray gamma-2.2 profile and an RGB PNG carrying a table-based RGB profile each open as a document tagged sRGB whose pixels equal `DecodeToProfile(…, ColorProfile.SRgb, options with TargetFormat Bgra8)` and whose warnings hold exactly one `ProfileConverted` naming the source profile's description; a 16-bit PNG of the same kind is converted at `Bgra16`; fails today because the profile is dropped without a conversion.
- `::A_matrix_profile_is_kept` (integration): a PNG carrying Display P3's `ToIcc()` opens with that working profile, pixels unconverted and no `ProfileConverted` warning.
- `::Place_converts_the_same_way` (integration): placing the CMYK JPEG gives the same pixels and `PlacedSourceResult.Warnings` holds the one warning.
- `::Ignored_profiles_keep_todays_result` (integration): a truncated profile on RGB pixels opens as today, with no `ProfileConverted`.
- `resampling-colour.acceptance.cs::A20_…` calls these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "OpenColourConversionTests"`
Expected: FAIL (the document holds no `ProfileConverted` warning).

- [ ] **Step 3: Implement**

1. `ImportWarningKind.ProfileConverted`, appended after `RecoveredCorruptData`.
2. `DecodeToSurfaceAsync` by Global Constraints › Engine, Open and Place: `Codecs.Identify` under the decode request's limits, the profile parsed, today's sink for no profile, a matrix/tone-curve RGB profile or one that does not parse, otherwise a `ColorConvertingSink` in front of `TileRasterSink` with target sRGB and `Bgra16` or `Bgra8` by `Identify`'s sample type; the warning only for outcome `Converted`. The PSD and WIC paths are untouched.
3. `PlacedSourceLoader` passes the warning into `PlacedSourceResult.Warnings`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 1500 "OpenColourConversionTests|Imaging.Tests.Formats|ResamplingColourAcceptanceTests"`, then the Integration check, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the Integration check fails only on the baseline names; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging/Formats/OpenColourConversionTests.cs tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): convert non-matrix profiles on open"
```

### Task 16: Profile embedding on export

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportService.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/ExportProfileTests.cs`; `tests/Darkraise.Win32UI.Tests/Imaging/Formats/ExportProfileWindowsTests.cs` (the TIFF case); `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ToIcc()` (Task 8); `ColorProfile.Parse` (Task 4).
- Produces: nothing a later task consumes.

**Items:** 6
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ExportProfileTests.cs::A_non_srgb_export_carries_its_profile` (integration, a theory over JPEG, PNG, WebP and GIF × `MetadataPolicy.Preserve` and `StripAll` × a Display P3 document and a document holding an embedded matrix profile): with `ExportColorMode.KeepWorkingProfile` the written file's decoded `IccProfile` parses to the document's profile (the same `Id` for Display P3, equal `RgbToXyz` and `Trc` for the embedded one); fails today because `StripAll` drops the profile.
- `::The_other_cases` (integration): with `ConvertToSRgb` the file has no profile; a document whose profile id does not resolve is exported without one and without a warning; `ExportBaselineTests` (Task 14's pins of the sRGB export bytes) still passes.
- `::A_profile_too_large_for_the_container_warns_once` (integration): a profile above the codec's block limit gives a file without it and exactly one `OperationWarning` in `ExportResult.Warnings`.
- `ExportProfileWindowsTests.cs::Tiff_through_wic_warns_once` (integration, Windows only): a Display P3 document exported to TIFF writes the file and reports one `OperationWarning`; it is compiled and run by the dispatches, not on this host.
- `resampling-colour.acceptance.cs::A23_…` and `A21_…` (its export half, with `ExportBaselineTests`) call the portable tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExportProfileTests"`
Expected: FAIL (the `StripAll` rows decode a null `IccProfile`).

- [ ] **Step 3: Implement**

1. `ExportService` by Global Constraints › Engine, export: the exported pixels' profile, when it is not sRGB, goes into the encode metadata after the policy is applied; none after `ConvertToSRgb` or for an unresolvable id; `WarnIfMetadataCannotBeCarried` and `DropOversizeMetadata` give the one warning when the codec's `MetadataSupport` lacks `IccProfile` or the block limit is exceeded.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 1500 "ExportProfileTests|Imaging.Tests.Formats|ResamplingColourAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Formats/Export/ExportService.cs tests/Darkraise.Tests/Imaging/Formats/ExportProfileTests.cs tests/Darkraise.Win32UI.Tests/Imaging/Formats/ExportProfileWindowsTests.cs tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "feat(colour): embed the profile on every export"
```

### Task 17: Shared kernel table, the enum move and the TileResampler rename

**Files:**
- Modify: `src/Darkraise/Imaging/Transforms/ResampleKernels.cs` (the enum's declaration removed; `Radius` and `Evaluate` delegate); Rename: `src/Darkraise/Imaging/Transforms/Resampler.cs` to `TileResampler.cs`
- Modify: every file that names `ResampleFilter` or the engine's `Resampler` (`rg -l "ResampleFilter|\bResampler\b" src tests`: 20 files under `src/Darkraise/Imaging` and `src/Darkraise.Imaging.Editor`, 23 under `tests/Darkraise.Tests`, `tests/Darkraise.Imaging.Editor.Tests` and `tests/Darkraise.Win32UI.Tests`)
- Test: `tests/Darkraise.Tests/Imaging/Transforms/ResampleKernelTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: `ResampleKernel`, `Darkraise.Imaging.Resampling.ResampleFilter` (Task 10).
- Produces: one `ResampleFilter`; the engine's `TileResampler`.

**Items:** 4
**Depends on:** Task 16
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Transforms/ResampleKernelTests.cs::Kernels_come_from_the_shared_table`**

- `ResampleKernelTests.cs::Kernels_come_from_the_shared_table` (unit, added): for the six filters and t in 0, 0.25, 0.5, 1, 1.5, 2.5, `ResampleKernels.Evaluate` and `Radius` equal `ResampleKernel`'s; fails today because the engine's enum has no `Box` or `Mitchell`.
- `::Box_and_mitchell_resize_a_layer` (integration, added): a 16×16 layer resized to 8×8 through the tile resampler with `Box` and with `Mitchell` equals the bytes `ResampleWeights.Build`'s weights give when applied by the test in the tile resampler's order (horizontal, then vertical, 8-bit rounding as `BuildWeights` does).
- `ExportPresetStoreTests.cs::Filters_round_trip_by_name` (unit, added): a preset JSON written before this epic naming `Nearest`, `Bilinear`, `Bicubic` or `Lanczos3` loads with that filter and its export of a pinned document gives the bytes it gave before the task (pinned first); presets naming `Box` and `Mitchell` round-trip.
- `resampling-colour.acceptance.cs::A22_…` and `A24_…` call these tests, and `A21_…` gains the transform tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResampleKernelTests|ExportPresetStoreTests"`
Expected: FAIL (compile error: `ResampleFilter.Box` is not defined in `Darkraise.Imaging.Transforms`).

- [ ] **Step 3: Implement**

1. Remove the enum from `ResampleKernels.cs`; every file that names it gains `using Darkraise.Imaging.Resampling;` (no shim, no alias). `ResampleKernels.Radius` and `Evaluate` call `ResampleKernel`; `BuildWeights`, the edge rule and every other line of the tile resampler stay.
2. Rename the engine's internal `Resampler` to `TileResampler` in its file and its 10 users, so `Darkraise.Imaging.Resampling.Resampler` is the only `Resampler`.
3. The Windows-only projects are edited from the grep alone; a switch over the filter there that has no default arm gets the two new cases with the behaviour of `Bicubic`'s arm only where the code is not a dialog list (the dialogs keep their four filters).
4. The header's Early CI run follows this task: push the run's branch to `feat/resampling-colour` and dispatch `windows=true` (Global Constraints › Commits and pushes); a red Windows job is debugged before Task 18.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 1500 "Imaging.Tests.Transforms|ExportPresetStoreTests|Imaging.Tests.Develop|Imaging.Tests.Compositing|ResamplingColourAcceptanceTests"`, then `rg -n "Transforms\.ResampleFilter|Transforms\.Resampler\b" src tests` (no match), then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add -A src/Darkraise/Imaging src/Darkraise.Imaging.Editor tests/Darkraise.Tests tests/Darkraise.Imaging.Editor.Tests tests/Darkraise.Win32UI.Tests
git commit -m "refactor(resample): share one kernel table and enum"
```

### Task 18: Corpus kind values and the references job

**Files:**
- Modify: `tools/conformance/generate.py`, `.github/workflows/ci.yml` (the `references` job's steps `Committed corpus`, `Generate twice`, `Verify against the committed corpus`), `tests/assets/verification/conformance/README.md`
- Test: `tools/tests/test_conformance_values.py` (new), `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: `icc_generate.py`, `resample_generate.py` (Tasks 1 and 3).
- Produces: `generate.py icc|resample` with `--inputs`, `--out` and `--carry-from`, kind `values`.

**Items:** 1, 2
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_conformance_values.py::ValuesKindTests::test_formats_are_registered` (unit): `generate.py`'s format table holds `icc` and `resample` with `"kind": "values"` and their generator scripts; fails today because neither is registered.
- `::test_verify_compares_byte_for_byte` (unit, with a stub generator): `generate.verify_values(format, committed_dir, generated_dir)` returns no problem for identical trees and one problem naming the file for a one-byte difference, a missing file and an extra file.
- `::test_inputs_lists_the_corpus` (unit): `generate.py icc --inputs` prints the LFS include patterns of `conformance/icc/cases/**` and `references/**`.
- `tools/tests/test_workflows.py::ReferencesJobTests::test_cases_json_counts_as_a_corpus` (unit, added): each of the three steps' `run` text tests `-f "$dir/cases.json"` beside `manifest.json` and `encode.json`; fails today because the steps name two files.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_conformance_values tools.tests.test_workflows -v`
Expected: FAIL (`icc` is not a format of `generate.py`).

- [ ] **Step 3: Implement**

1. The kind `values` in `generate.py`: run the corpus's own generator into the output directory and, under `:verify`, compare it with the committed files byte for byte; `--inputs` and `--carry-from` as the other kinds have them.
2. The three workflow steps gain `cases.json`.
3. A section "Value corpora" in `tests/assets/verification/conformance/README.md`: the layout, `cases.json`, the `excluded` and `malformed` lists, how to regenerate.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_conformance_values tools.tests.test_workflows tools.tests.test_icc_generate tools.tests.test_resample_generate -v`, then `python3 tools/conformance/generate.py resample --out "$TMPDIR/resample-verify"` compared with the committed corpus by `diff -r`, then the Integration check, then `python3 tools/gates/conformance_pending.py` and `python3 tools/gates/fuzz_floor.py`
Expected: PASS; no difference; the Integration check fails only on the baseline names; the gates print what they printed before.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/generate.py tools/tests/test_conformance_values.py tools/tests/test_workflows.py .github/workflows/ci.yml tests/assets/verification/conformance/README.md
git commit -m "ci(conformance): verify value corpora"
```

### Task 19: ICC corpus, its theory and the hostile-input sweep

**Files:**
- Modify: `tools/conformance/icc_generate.py`, `tools/conformance/icc_reference.c`, `tools/tests/test_icc_generate.py`
- Modify: `tests/assets/verification/conformance/icc/cases.json`, `tests/assets/verification/conformance/icc/source.json`, and the corpus's new files under `cases/profiles`, `cases/samples`, `cases/malformed` and `references`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/IccConformanceTests.cs`, `IccHostileInputTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: Contracts › Tools and corpora; `IccCorpus` (Task 2); the colour API (Tasks 4 to 9).
- Produces: the whole `icc` corpus with its `malformed` list.

**Items:** 2, 3, 7
**Depends on:** Task 18
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_icc_generate.py::CorpusTests::test_corpus_shape` (unit, added): `cases.json` holds, beside the slice cases, cases for every source kind (v2 and v4 RGB matrix with gamma, each parametric type and a sampled curve; gray; Lab v2 and v4; RGB and CMYK tables as `lut8`, `lut16` and `lutAToB`/`lutBToA`; the three public sets; the four `builtin-*.icc` files) at each of the four intents with compensation on and off and the paths `precise` (16-bit and float), `matrix` and `fast8`; at least one RGB to CMYK, CMYK to RGB and RGB to gray pair; `source.json` records each public set's URL, SHA-256 and licence; `malformed` holds at least one truncation, one offset past the end, one oversized grid, one wrong channel count and the abstract-class Lab profile, each with an exception name; fails today because only the slice exists.
- `IccConformanceTests.cs::Every_case_is_within_its_tolerance` (integration, `Category=Conformance`, a theory): `ColorTransform.Create` for the case's profiles, formats, intent and compensation takes the path the case names and its output for the samples is within the tolerance row of that path (32 and 0.0005; 1 and 257; 2 against the expected value rounded to 8 bits); fails today because the cases do not exist.
- `::Every_malformed_profile_raises_its_exception` (integration): `ColorProfile.Parse` of each `malformed` file throws exactly the listed type.
- `::The_built_ins_are_the_committed_files` (unit): `ToIcc()` of sRGB, Adobe RGB, Display P3 and `LabD50` equals `cases/profiles/builtin-<name>.icc`, the files LittleCMS read to produce their cases.
- `IccHostileInputTests.cs::Truncations_and_corruptions_fail_cleanly` (integration): every truncation of every corpus profile of at most 64 KiB, and every single-byte change (to `0x00`, `0xFF` and the byte plus one) in the first 512 bytes of `srgb-lcms.icc` and `cmyk-lut16.icc`, through `ColorProfile.Parse` and then `ColorTransform.Create` to sRGB at `UInt16`, either succeeds or throws a `FileFormatException` subclass, in under 10 s per call and with under four times the input plus 4 MiB allocated on the thread.
- `resampling-colour.acceptance.cs::A10_…` (completed), `A11_…`, `A12_…`, `A13_…` (completed), `A15_…` and `A19_…` call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_icc_generate -v`
Expected: FAIL (`test_corpus_shape`: no gray case).

- [ ] **Step 3: Implement**

1. `icc_reference make` gains the remaining kinds (the profiles of Global Constraints › `conformance/icc`); `icc_generate.py --out` writes the whole corpus: the generated profiles, the Lab and XYZ profiles with their device class set to `spac` before saving, the public sets fetched and checked by SHA-256 (a file whose licence cannot be confirmed to allow redistribution is left out and named in `source.json`), the built-ins' bytes copied from a managed run (`dotnet run` is not used: the generator reads `cases/profiles/builtin-*.icc`, which Step 3.2 writes once), the sample sets (a grid, the corners, 4,096 seeded values per colour space) and the expected files through `transform` with `cmsFLAGS_NOOPTIMIZE`.
2. Write the four `builtin-*.icc` files once from a test helper run (`ColorProfile.<name>.ToIcc()`), then generate.
3. The hand-written malformed list: each file is built by the generator from a valid profile by one named edit.
4. A case over its tolerance is an engine defect, fixed in `src/Darkraise/Imaging/Color`; a reference convention that differs from Global Constraints (none is expected for colour) goes to `excluded` with its reason and a hand-computed test only by a `blocked-plan` ruling.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_icc_generate -v`, then `tools/test.sh --project core --timeout 1500 "IccConformanceTests|IccHostileInputTests|RiskiestAssumptionTests|ResamplingColourAcceptanceTests|AssetRegister"`, then `python3 tools/conformance/generate.py icc --out "$TMPDIR/icc-verify"` compared with the committed corpus by `diff -r`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; no difference; `fuzz floor: met (16 targets)`.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance tools/tests/test_icc_generate.py tests/assets/verification/conformance/icc tests/Darkraise.Tests/Imaging/Conformance tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs src/Darkraise/Imaging/Color
git commit -m "test(colour): hold the engine to the ICC corpus"
```

### Task 20: Fuzz target icc-profile

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/IccProfileTarget.cs`
- Create: `tests/assets/verification/fuzz/icc-profile/campaigns.jsonl` (empty), in a store that also holds `corpus/.gitkeep`, `repros/.gitkeep`, `seeds/fuzz-worst.icc` and `icc-profile.dict`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs` (`All`), `tests/assets/verification/register.json` (`fuzz.icc-profile`), `tests/assets/verification/fuzz/README.md`, `.github/workflows/ci.yml` (the fuzz job's LFS and seed lines for `icc-profile`)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/IccProfileTargetTests.cs`, `tools/tests/test_workflows.py`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: the colour API (Tasks 4 to 9); the `icc` corpus (Task 19).
- Produces: Contracts › Fuzz, bench, AOT: the target `icc-profile` and its store.

**Items:** 7
**Depends on:** Task 19
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `IccProfileTargetTests.cs::The_target_is_registered_with_its_budgets` (unit): `FuzzTargets.All` holds `icc-profile`; its `SourcePaths` hold `src/Darkraise/Imaging/Color/Icc` and name files, never the folder `src/Darkraise/Imaging/Color`; every path exists; every file of `Imaging/Color` that `IccProfileTarget`'s call graph reaches (read from the IL through `IlTypeReferences`) is listed; its `FuzzBudgets` have `HeapCeiling` equal to four times the target's `MaxProfileBytes` plus the constant `FixedTableBytes` the file states; fails today because the target does not exist.
- `::Every_seed_reaches_a_transform_or_a_format_exception` (integration): each corpus profile and each malformed file runs through the target under `FuzzOracle` with verdict pass; at least one seed sets the target's `RunHook` to `"transform"` for all four intents; `seeds/fuzz-worst.icc` runs in under 2 s.
- `::An_unexpected_exception_is_a_finding` (unit): a stub parser throwing `InvalidOperationException` gives a failing verdict.
- `tools/tests/test_workflows.py` (added): the fuzz job's seed line for `icc-profile` names `conformance/icc/cases/profiles` and `cases/malformed`, and its LFS include holds them.
- `resampling-colour.acceptance.cs::A27_…` (its local half: registered, seeds reach a transform) calls these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "IccProfileTargetTests"`
Expected: FAIL (compile error: `IccProfileTarget` is not defined).

- [ ] **Step 3: Implement**

1. `IccProfileTarget` as Global Constraints › Fuzz says: the whole input is the profile (no selector byte, so `tools/fuzz/run.py`'s `SELECTOR_TARGETS` is unchanged); parse under the fixed `MaxProfileBytes` (1 MiB, libfuzzer-dotnet's input ceiling); for each intent the profile supports as source and as target, `ColorTransform.Create` with sRGB at `UInt16` and 64 fixed pixels converted; one intent also at `UInt8`; the budgets with their derivation in the file's remarks.
2. The store, the register asset, the README row and the workflow lines, as the `tga-decode` target has them.
3. From this task on `python3 tools/gates/fuzz_floor.py` names `icc-profile` as below its floor and no other target: that is A26's state until Task 25's campaign.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "IccProfileTargetTests|FuzzStoreTests|FuzzReplayTests|ResamplingColourAcceptanceTests"`, then `timeout 900 python3 -m unittest tools.tests.test_workflows tools.tests.test_fuzz_run -v`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the gate names `icc-profile` and no other target.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification/fuzz tests/assets/verification/register.json tests/Darkraise.Tests/Imaging/Fuzzing/IccProfileTargetTests.cs tools/tests/test_workflows.py .github/workflows/ci.yml tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "test(colour): fuzz the ICC profile parser"
```

### Task 21: Benchmark compare mode self and raw checksums

**Files:**
- Modify: `tools/benchmarks/run.py`, `tests/Darkraise.Benchmarks/Checksum.cs`, `tests/Darkraise.Benchmarks/README.md`
- Test: `tools/tests/test_bench_run.py` (the module that tests `run.py` today), `tests/Darkraise.Tests/Benchmarks/ChecksumTests.cs`

**Interfaces:**
- Consumes: nothing of this plan.
- Produces: compare mode `self`; `Checksum.OfBytes(ReadOnlySpan<byte>)`.

**Items:** 8
**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_bench_run.py::CompareModeTests::test_self_mode` (unit, added): a row with `"compare": "self"` validates; with managed checksums `a, a, a` and native checksums `b, b, b` the run reports no checksum error; with managed `a, a, c` it reports the error that names the managed side and round 3; an `exact` row with `a` and `b` still reports the mismatch; `"compare": "tolerance"` is refused; fails today because `COMPARE_MODES` is `("exact",)`.
- `ChecksumTests.cs::OfBytes_is_the_fnv1a_of_the_bytes` (unit): `Checksum.OfBytes` of the ASCII bytes `abc` is the value the existing `Rgba8` checksum gives for a buffer holding those bytes when the two share an algorithm, and it differs for a one-byte change; fails today because `OfBytes` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_bench_run -v`
Expected: FAIL (`self` is not a compare mode).

- [ ] **Step 3: Implement**

1. `COMPARE_MODES = ("exact", "self")`; the checksum check compares each side with its own first round always and the two sides with each other only on an `exact` row.
2. `Checksum.OfBytes` over a buffer's raw bytes with the existing hash; the `Rgba8` entry point keeps its results.
3. The README's compare-mode paragraph.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_bench_run -v`, then `tools/test.sh --project core --timeout 900 "Tests.Benchmarks"`, then the Integration check, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the Integration check fails only on the baseline names; the gate names `icc-profile` only.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/run.py tools/tests/test_bench_run.py tests/Darkraise.Benchmarks/Checksum.cs tests/Darkraise.Benchmarks/README.md tests/Darkraise.Tests/Benchmarks/ChecksumTests.cs
git commit -m "test(bench): add the self compare mode"
```

### Task 22: Benchmark corpus, natives and the six rows

**Files:**
- Create: `tools/benchmarks/resample_bench.c`
- Create: `tools/benchmarks/colour_bench.c`
- Create: `tools/benchmarks/resample_colour_corpus.py`
- Create: `tests/Darkraise.Benchmarks/Rows/ResampleRows.cs`
- Create: `tests/Darkraise.Benchmarks/Rows/ColourRows.cs`
- Modify: `tests/Darkraise.Benchmarks/rows.json` (natives `stb-resize` and `lcms2`, six rows), the row table in `tests/Darkraise.Benchmarks/BenchCommand.cs`, `tests/assets/verification/register.json` (`benchmark.resample`, `benchmark.colour`), `tests/Darkraise.Benchmarks/README.md`
- Test: `tools/tests/test_benchmark_corpus.py`, `tests/Darkraise.Tests/Benchmarks/ResampleColourRowTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: compare mode `self`, `Checksum.OfBytes` (Task 21); `Resampler.Resize`, `ColorTransform.Create`; the two pinned reference sources (Tasks 1 and 3).
- Produces: Contracts › Fuzz, bench, AOT: the two natives and the six rows.

**Items:** 8
**Depends on:** Task 21
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ResampleColourRowTests.cs::The_six_rows_are_registered` (unit): `rows.json` holds exactly the ids `resample.lanczos3.down`, `resample.bicubic.down.linear`, `resample.mitchell.up`, `colour.rgb.matrix`, `colour.cmyk.table` and `colour.rgb.table16` beside the existing rows, each with `"compare": "self"`, `"bar": 2.0`, `"gated": false`, native `stb-resize` for the first three and `lcms2` for the others, and the options of Global Constraints › Benchmarks (source and target sizes, formats, filter, `linearLight`); fails today because the rows do not exist.
- `::Each_row_runs_and_repeats_its_checksum` (integration): each managed row, run twice on a reduced input (one sixteenth of the pixels), returns the same `Checksum.OfBytes` of its output buffer and a buffer of the target size and format.
- `tools/tests/test_benchmark_corpus.py::ResampleColourCorpusTests::test_corpus_is_deterministic` (unit, added): `resample_colour_corpus.py --out <tmp>` twice writes identical files: a 4000×3000 and an 800×600 `Rgba8` image, a 4000×3000 `Rgb8`, `Cmyk8` and `Rgb16` image, all from `random.Random(20261209)` over smooth gradients, and the profiles copied from `conformance/icc/cases/profiles`.
- `::test_natives_build` (integration, skipped without a C compiler or the cached pins): both natives compile with the `build` lines of `rows.json` and print one checksum line per round in the protocol the existing natives use.
- `resampling-colour.acceptance.cs::A28_…` (its local half) calls `The_six_rows_are_registered`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResampleColourRowTests"`
Expected: FAIL (`resample.lanczos3.down` is not a row).

- [ ] **Step 3: Implement**

1. The corpus generator and the two register assets (generated, not committed: `benchmark.resample` and `benchmark.colour` follow the `benchmark.*` assets of the simple formats).
2. `resample_bench.c` over the pinned `stb_image_resize2.h` and `colour_bench.c` over the pinned LittleCMS with its default flags, each reading the corpus file, timing the rounds and printing the FNV checksum of its output bytes; their `natives` entries fetch the pin through the conformance generators' cache.
3. The six managed rows, each one call (`Resampler.Resize` or `ColorTransform.Transform` over the whole buffer) per round.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResampleColourRowTests|Tests.Benchmarks|ResamplingColourAcceptanceTests"`, then `timeout 3000 python3 -m unittest tools.tests.test_benchmark_corpus tools.tests.test_bench_run -v`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS; the gate names `icc-profile` only.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks tools/tests/test_benchmark_corpus.py tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/assets/verification/register.json tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "test(bench): add resampling and colour rows"
```

### Task 23: NativeAOT checks

**Files:**
- Create: `tests/Darkraise.AotTests/Modules/ResamplingChecks.cs`
- Create: `tests/Darkraise.AotTests/Modules/ColorChecks.cs`
- Modify: `tests/Darkraise.AotTests/CheckRegistry.cs`, `tests/Darkraise.AotTests/README.md`, `.github/workflows/ci.yml`, `.github/workflows/portable-tests.yml` (`--minimum-expected-checks`)
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`, `ModuleGuardTests.cs`, `SimdGuardTests.cs`, `tools/tests/test_workflows.py`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: the two modules' public API; `ResamplePasses`' three widths (Task 13).
- Produces: Contracts › Fuzz, bench, AOT: the four checks and the new count.

**Items:** 1, 8
**Depends on:** Task 22
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs::The_module_checks_exist`**

- `CheckRegistryTests.cs::The_module_checks_exist` (unit, one added name list `ResamplingColourChecks`): `CheckRegistry.All` holds `("Imaging/Resampling", "resizes match pinned bytes")`, `("Imaging/Color", "profiles parse, convert and write")` and `("Imaging/Color/Icc", "table profiles link and interpolate")` (a module check does not cover a subfolder, and Task 24's `.editorconfig` makes `ModuleGuardTests` ask for each); `CheckRegistry.All.Count` is 121, the number after `--minimum-expected-checks` at all four workflow places; `Every_check_passes_under_the_jit` runs each; fails today because the registry holds none of them.
- `ModuleGuardTests` and `SimdGuardTests` (existing): pass with the three modules and Task 13's two passes listed.
- `resampling-colour.acceptance.cs::A29_…` (its local half) and `A8_…` (completed) call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "CheckRegistryTests"`
Expected: FAIL (`resizes match pinned bytes` is not registered).

- [ ] **Step 3: Implement**

1. `ResamplingChecks`: a 9×7 `Rgba8` image built from byte literals resized to 4×3 with each of the six filters and to 13×11 with `Lanczos3` and `LinearLight`, compared with bytes pinned from the JIT run; the sink under three chunkings gives the same bytes.
2. `ColorChecks`: a matrix profile and a small `lut16` CMYK profile built from byte literals parse; sRGB to Display P3 at `Bgra8`, CMYK to sRGB at 8 and 16 bits and Lab to sRGB at `Float32` equal pinned values; each built-in's `ToIcc()` parses back to itself; a truncated profile throws `MalformedFileException`.
3. The `Imaging/Color/Icc` check: the `lut16` profile's black point, one tetrahedral interpolation and one linked CMYK to sRGB pixel per intent equal pinned values.
4. The count 121 at the four workflow places and in any tool test that names the literal.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "CheckRegistryTests|ModuleGuardTests|SimdGuardTests|ResamplingColourAcceptanceTests"`, then `timeout 900 python3 -m unittest tools.tests.test_workflows tools.tests.test_aot_matrix_acceptance -v`, then the NativeAOT publish of `CLAUDE.md` under `$CAP` and `"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks 121`, then the same publish with `-p:IlcInstructionSet=x86-64-v3` and `--expect v128,v256`, then `dotnet build-server shutdown` and `python3 tools/gates/fuzz_floor.py`
Expected: PASS; both native runs exit 0; the gate names `icc-profile` only.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.AotTests tests/Darkraise.Tests/Aot .github/workflows tools/tests tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git commit -m "test(aot): check resampling and colour natively"
```

### Task 24: Documentation, CS1591, changelog and notices

**Files:**
- Create: `src/Darkraise/Imaging/Resampling/.editorconfig`
- Create: `src/Darkraise/Imaging/Color/.editorconfig`
- Modify: `src/Darkraise/Imaging/README.md`, `CHANGELOG.md`, `CLAUDE.md`, `THIRD-PARTY-NOTICES.md`, the public types of `src/Darkraise/Imaging/Color` and `src/Darkraise/Imaging/Resampling` (doc comments only)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/ResamplingColourDocumentationTests.cs`, `tests/Darkraise.Tests/Imaging/ReadmeResamplingColourTests.cs`; `resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: every public type of Contracts › `Darkraise.Imaging.Resampling` and › `Darkraise.Imaging.Color`.
- Produces: nothing a later task consumes.

**Items:** 8, 9
**Depends on:** Task 23
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ResamplingColourDocumentationTests.cs::Both_folders_make_cs1591_an_error` (unit): each folder's `.editorconfig` holds `dotnet_diagnostic.CS1591.severity = error`, and every public type and member of the two namespaces in the core assembly has an entry in the assembly's XML documentation file; fails today because neither `.editorconfig` exists.
- `ReadmeResamplingColourTests.cs::Resampling_sample` and `::Colour_sample` (integration): each test's body between its `// README:resampling` (or `// README:colour`) marker and the method's end equals, whitespace-normalised, the fenced C# block under the README's "Resampling" (or "Colour management") heading, and runs: the first decodes a PNG through a `ResamplingSink` to 64×48 and asserts the size; the second calls `DecodeToProfile` on a JPEG carrying Adobe RGB and asserts `IccProfile` is null and the outcome `Converted`; fails today because the headings do not exist.
- `::The_records_are_written` (unit): `CHANGELOG.md` names `ResampleFilter` with `Darkraise.Imaging.Resampling`, `ColorTransformKey`, `PixelLayout`, `Resampler`, `ColorConvertingSink` and `DecodeToProfile`; `CLAUDE.md`'s 1a line and its `Imaging/` line each name `Imaging/Resampling` and the colour module; `THIRD-PARTY-NOTICES.md` names Little CMS and not `stb_image_resize2`; the XML documentation of `ResampleOptions.LinearLight` contains `sRGB` and `premultiplied`.
- `resampling-colour.acceptance.cs::A30_…` and `A31_…` (with `CorePortabilityTests` and `PortedFileHeaderTests`) call these tests.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResamplingColourDocumentationTests|ReadmeResamplingColourTests"`
Expected: FAIL (no `.editorconfig` in `Imaging/Resampling`).

- [ ] **Step 3: Implement**

1. The two `.editorconfig` files, then a doc comment on every public type and member of both folders, the existing types of `Imaging/Color` included, until `tools/build.sh` reports no CS1591 and `tools/warnings.sh core` adds no warning.
2. The two README sections (what each module does, the defaults, the untagged-pixel rules, the outcome values, what is deferred), each with its sample.
3. `CHANGELOG.md`, `CLAUDE.md` (1a, the `Imaging/` line of the core library, and the test and tool lines that list corpora, fuzz targets or benchmark rows) and the notices.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/build.sh`, then `tools/test.sh --project core --timeout 900 "ResamplingColourDocumentationTests|ReadmeResamplingColourTests|CodecDocumentationTests|ModuleGuardTests|PortedFileHeaderTests|CorePortabilityTests|ResamplingColourAcceptanceTests"`, then the Integration check, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS with zero warnings; the Integration check fails only on the baseline names; the gate names `icc-profile` only.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging CHANGELOG.md CLAUDE.md THIRD-PARTY-NOTICES.md tests/Darkraise.Tests/Imaging
git commit -m "docs(imaging): document resampling and colour"
```

### Task 25: CI evidence: merge, push, references, corpus, Windows, macOS, AOT, bench and fuzz

**Files:**
- Modify: `tests/assets/verification/fuzz/icc-profile/campaigns.jsonl`, `tests/Darkraise.Benchmarks/results.jsonl`, `tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs`
- Create: `docs/dforge/notes/2026-12-09-resampling-colour-ci.md`
- Test: `tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs`

**Interfaces:**
- Consumes: everything above; `tools/ci-dispatch.sh`, `tools/ci-wait.sh`, `tools/fuzz/run.py`.
- Produces: the recorded runs.

**Items:** 1, 2, 7, 8, 9
**Depends on:** Task 24
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs::A27_…`**

- `resampling-colour.acceptance.cs::A27_…` (integration, added half): the `icc-profile` store's `campaigns.jsonl` holds a campaign of at least 3,660 seconds with no finding; fails today because the ledger is empty.
- `::A26_…` (unit, added): the notes file records the output of `python3 tools/gates/fuzz_floor.py` at the head before the campaign, and it names `icc-profile` and no other target.
- `::A28_…` (unit, added half): `results.jsonl` holds a kept baseline for each of the six row ids.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ResamplingColourAcceptanceTests"`
Expected: FAIL (`A27`: no campaign).

- [ ] **Step 3: Implement**

1. Merge `master` into the run's branch (`git merge master`; a conflict in `CLAUDE.md`, `register.json`, `rows.json` or a workflow keeps both sides' lines), run the Integration check, `python3 tools/gates/conformance_pending.py`, the `no new project` check of gate 2 and `python3 tools/gates/fuzz_floor.py`, and record the last one's output in the notes file (A26).
2. Push the branch to `feat/resampling-colour` with `ALLOW_PUSH=1` and read the push run with `tools/ci-wait.sh`: every step green except the four baseline names of Assumptions.
3. Dispatch, at that head, `references=icc:verify`, `references=resample:verify`, `corpus=true`, `windows=true` with `macos=true` in one dispatch, `aot=true` and `bench=true`, each through `tools/ci-dispatch.sh` with `--expect-step` for its deciding step; a red step that is this plan's is debugged with dforge:systematic-debugging, fixed, pushed and dispatched again.
4. Run the `icc-profile` campaign for 61 minutes through the `fuzz=icc-profile` dispatch the other targets use, and commit the ledger line it produces; download `bench-report` and append the six rows' baselines to `results.jsonl`.
5. The notes file lists each run id with its conclusion: the push run, the two `references` runs, `corpus`, Windows and macOS (the editor and Win32UI suites, which prove the Windows halves of A20, A22 and A23 and compile Tasks 14 and 17's edits), the `aot` legs (A8, A29), `bench` (A28) and the campaign (A27).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ResamplingColourAcceptanceTests"`, then `python3 tools/gates/fuzz_floor.py`
Expected: PASS with no skipped fact; `fuzz floor: met (17 targets)`.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz/icc-profile/campaigns.jsonl tests/Darkraise.Benchmarks/results.jsonl tests/Darkraise.Tests/Imaging/resampling-colour.acceptance.cs
git add -f docs/dforge/notes/2026-12-09-resampling-colour-ci.md
git commit -m "test(imaging): record the epic's CI evidence"
```
