Base: d2da0c85cb082785d811d23f1f398fe6a47625ab

# Simple formats: inventory of the existing tests

Every file under `tests/Darkraise.Tests`, `tests/Darkraise.Win32UI.Tests` and `tests/Darkraise.AotTests` that mentioned
BMP, ICO, CUR, TGA, PNM, PAM, PFM or QOI at the commit above, the one the epic's first code task started from
(spec §7, docs/dforge/specs/2026-12-07-simple-formats-design.md). `tools/tests/test_simple_formats_acceptance.py` holds
the table to that commit's files, so the tests the epic adds are not listed.

`Changed by` is `none` for a file no task edits, else the first task that edits it; later tasks are named in the
description. No file outside the imaging folders and the NativeAOT exceptions needs a change.

| File | What it asserts about these formats | Changed by |
|---|---|---|
| `tests/Darkraise.AotTests/Modules/CodecChecks.cs` | `Codecs` lists the five built-in codec types, `BmpCodec` among them; two BMP checks decode a 24-bit file and a 32-bit `BI_BITFIELDS` file with a 108-byte header to the pixels written, and compare a region with the full decode; the `Registry` check requires the default registry to hold the built-in list and `Find("bmp", Decode)` to give `BmpCodec`. Tasks 12 to 16 add each new codec and its check, Task 17 the registry list, Task 18 the renamed palette enums, Task 28 the five final checks. | Task 12 |
| `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` | Every codec folder under `src/Darkraise/Imaging/Codecs` has a check and every concrete codec of core is in `CodecChecks.Codecs`; `BmpCodec` appears only in the list one guard fixture passes. It fails as soon as a new codec has no check, which Tasks 12, 14, 15 and 16 answer in `CodecChecks.cs`. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpCodecTests.cs` | `BmpCodec`'s decode on hand-built files: header sizes 12, 40, 52, 56, 108 and 124, depths 1 to 32, bitfields, RLE4 and RLE8, palettes, regions, limits, cancellation, `Identify`, and the refusals (bad header, bad size, compression and bit-count pairings, top-down RLE, truncated pixels or masks). The rows `tools/conformance/bmp_outcome_changes.json` rules `new` change: alpha masks and header pairings in Task 8, RLE pixels no command paints in Task 9, truncated pixels in Task 10. | Task 8 |
| `tests/Darkraise.Tests/Imaging/Codecs/Bmp/BmpOutcomeProbe.cs` | Nothing: with `DARKRAISE_BMP_PROBE_DIR` set it writes today's outcome of each probe file, and returns at once without it. Task 10 deletes it. | Task 10 |
| `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` | The default registry detects a BMP from content; a registry without `BmpCodec` names `bmp` in `CodecUnavailableException`; eight BMP files decode the same from every byte source and region, fail cleanly when truncated or corrupted, refuse an oversize declaration before allocating and stop on cancellation; the engine opens a 24-bit `.bmp`. No expected pixel changes. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs` | `CreateDefault_HoldsTheBuiltIns` expects exactly five codecs, `BmpCodec` second; `Detect_IsContentOnlyAndAsksOnlyDecoders` detects a BMP and expects one 12-byte sniff read; `Detect_ExtensionHint_OnlyAfterEverySniffMissed` adds a fake `tga` codec to the default registry and expects twelve bytes starting `00 00 02 00` to be detected by no codec without the `.tga` hint. All three change with the five new codecs. | Task 17 |
| `tests/Darkraise.Tests/Imaging/Codecs/CodecRobustnessTests.cs` | Every truncation and every single-byte corruption of the BMP files `BmpCodecTests` builds decodes or fails with a format exception; every byte source gives the same decode; a cancelled BMP or RLE8 decode stops. No expected pixel. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LDecoderTests.cs` | Nothing: reads `.pam` reference files of the WebP corpus through `PamFile`. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LEncoderEntropyTests.cs` | Nothing: reads a `.pam` source of the WebP encode corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LEncoderTests.cs` | Nothing: reads `.pam` sources of the WebP encode corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8LTransformTests.cs` | Nothing: reads `.pam` reference files of the WebP corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/Vp8UpsamplerTests.cs` | Nothing: reads `.pam` reference files of the WebP corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPAlphaDecoderTests.cs` | Nothing: reads `.pam` reference files of the WebP corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPConformanceTests.cs` | Nothing: reads `.pam` reference files of the WebP corpus. | none |
| `tests/Darkraise.Tests/Imaging/Codecs/WebP/WebPDecodeTests.cs` | Nothing: reads `.pam` reference frames of the WebP corpus. | none |
| `tests/Darkraise.Tests/Imaging/Conformance/ConformanceManifestTests.cs` | The manifest guard's rules on fixture manifests whose references are `.pam` files; one fixture case carries the groups `ico` and `png`. No codec is involved. | none |
| `tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs` | The runner's comparisons (pixel format, frame sizes, `.f32` references) against a fixture codec; one fixture manifest has the format `ico` with a `.ico` and a `.pfm` input, which only the manifest loader reads. | none |
| `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceManifestTests.cs` | Nothing: checks that the encode corpora's `.pam` sources exist. | none |
| `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs` | Nothing today: the existing encode theories read `.pam` sources. Task 25 adds one theory per simple encode corpus. | Task 25 |
| `tests/Darkraise.Tests/Imaging/Conformance/PamFileTests.cs` | `PamFile`, the test support reader and writer of reference files, round-trips a `.pam`; it does not use `PnmCodec`. | none |
| `tests/Darkraise.Tests/Imaging/Conformance/SimpleManifestGuardTests.cs` | The three corpus guards of the five simple corpora (every group has a case, generator-only cases are bounded, damaged cases carry only their format's warning codes). | none |
| `tests/Darkraise.Tests/Imaging/Formats/BuiltInCodecOpenTests.cs` | `DocumentManager` opens a 24-bit `.bmp` to the file's pixels at 8 bits. | none |
| `tests/Darkraise.Tests/Imaging/Formats/ClipboardCodecTests.cs` | Nothing: a comment names the test helper `BmpBuilder`; the DIB tests read clipboard blocks through `ClipboardCodec`, not `BmpCodec`. | none |
| `tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs` | Nothing: expects a PNG conformance row's reference path, a `.pam` file. | none |
| `tests/Darkraise.Tests/Imaging/webp-codec-qa.acceptance.cs` | Nothing: names `.pam` sources and references of the WebP corpora. | none |
| `tests/Darkraise.Win32UI.Tests/ImageDecoderTests.cs` | The control image decoder (`ImageDecoder`, not the engine's registry) decodes a 24-bit BMP built by the test's own `BuildBmpFile`. | none |
| `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs` | With the Windows codecs added, a 1x1 24-bit BMP is still detected as the single `BmpCodec` and every WIC codec ranks after the built-in ones. It asserts no codec count and no missing encoder or decoder. | none |
| `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/RegistryOpenTests.cs` | The engine with Windows imaging opens a 24-bit `.bmp` to its pixels, among the registry formats it lists by name. It asserts no codec count and no missing encoder or decoder. | none |
| `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Bmp/BmpWicParityTests.cs` | Every BMP variant WIC accepts decodes in `BmpCodec` to WIC's format, size and bytes; a 52-byte header and a palette cut short open only in the managed reader. The ten variants `bmp_outcome_changes.json` rules `new` move to the named list `DiffersFromWic`. | Task 10 |
| `tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicDecodeTests.cs` | The WIC decoder round-trips a BMP written by the helper `BmpBuilder`. | none |
| `tests/Darkraise.Win32UI.Tests/Imaging/Formats/WicEncodeTests.cs` | A BMP written by the helper `BmpBuilder` decodes through WIC without loss; it asserts nothing about a BMP encoder. | none |
