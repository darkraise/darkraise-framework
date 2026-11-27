# Codec architecture — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R1, R13)
**Covers:** docs/dforge/specs/2026-11-24-codec-architecture-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R1 Every module of this programme is in src/Darkraise under Darkraise.*, references only the BCL, has no native import (CorePortabilityTests passes) and builds clean as AOT-compatible with zero warnings. | docs/dforge/plans/2026-11-24-codec-architecture.md | A12, A17 (Task 16): CodecModuleBoundaryTests and CorePortabilityTests pass on CI with zero warnings | done | - |
| 2 | R13 A pixel-buffer and codec-registry API (formats sniffed by content, identify without decoding, decode and encode frames) exists independently of the editor's document model; the engine's document import uses it. | docs/dforge/plans/2026-11-24-codec-architecture.md | A1-A11, A13-A16, A18-A22 pass on CI; editor open/export through CodecRegistry (Tasks 23-26) | done | - |
| 3 | Run the Windows (core, win32ui, editor) and macOS CI legs on master: every WIC codec, WicMetadataBlocks IPTC read/write, the WIC EXIF form, and all Win32UI and editor test classes (incl. QA A1/A4/A10/A14/A19 halves) have never run | - | - | open | after CI on ghr: one dispatch of ci.yml with windows and macos inputs once billing returns |
| 4 | Preflight-17 (parked): ImageInfo.BitsPerSample differs for palette PNG vs BMP; align before the first M2 consumer shows bit depth | - | - | open | - |
| 5 | Task 6: PNG iCCP/XMP inflate buffers are not acquired through CodecBuffers | - | - | open | - |
| 6 | Task 11: NU1903 advisory in the sample projects (pre-existing) | - | - | open | - |
| 7 | Task 21: RawReopenTests corpus case fails with CameraProfileMissing locally; never checked on base 4f0d9d4a | - | - | open | - |
| 8 | Task 28: ScmlImport checks the R9 project budget only after an image decodes (pre-existing) | - | - | open | - |
| 9 | Final review: ExportPresetStore.Load drops every preset when one is bad, and the next Save overwrites the file; skip per preset instead | - | - | open | - |
| 10 | Final review: no regression tests for the hardening fixes (sliced PNG CRC, iptc.bin cap, SniffLength bound, read-only Codecs, ByteSource past-end seek and handle leak, interlaced/GIF token checks, ScmlUpdate fault propagation, pooled-buffer clear) | - | - | open | - |
| 11 | Final review: BMP RLE begins the sink for the declared size with no plausibility bound; PNG CRC-walks all IDAT before CheckImage (time, up to 2 GiB) | - | - | open | - |
| 12 | Final review: QA A10 tests assert Assert.Equal(CodecPriority.SystemFallback, -100), a tautology (portable and Win32UI acceptance files) | - | - | open | - |
| 13 | Final review (rejected on spec): registry decode resolves Find(id) rather than the codec whose Sniff matched (spec §3.5); WIC block-write failures not surfaced as export warnings (Windows, unverified) | - | - | open | - |
