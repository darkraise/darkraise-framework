# Codec architecture — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R1, R13)
**Covers:** docs/dforge/specs/2026-11-24-codec-architecture-design.md, docs/dforge/specs/2026-11-25-register-sweep-1-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R1 Every module of this programme is in src/Darkraise under Darkraise.*, references only the BCL, has no native import (CorePortabilityTests passes) and builds clean as AOT-compatible with zero warnings. | docs/dforge/plans/2026-11-24-codec-architecture.md | A12, A17 (Task 16): CodecModuleBoundaryTests and CorePortabilityTests pass on CI with zero warnings | done | - |
| 2 | R13 A pixel-buffer and codec-registry API (formats sniffed by content, identify without decoding, decode and encode frames) exists independently of the editor's document model; the engine's document import uses it. | docs/dforge/plans/2026-11-24-codec-architecture.md | A1-A11, A13-A16, A18-A22 pass on CI; editor open/export through CodecRegistry (Tasks 23-26) | done | - |
| 3 | Run the Windows (core, win32ui, editor) and macOS CI legs on master: every WIC codec, WicMetadataBlocks IPTC read/write, the WIC EXIF form, and all Win32UI and editor test classes (incl. QA A1/A4/A10/A14/A19 halves) have never run | - | - | open | after CI on ghr: one dispatch of ci.yml with windows and macos inputs once billing returns |
| 4 | Preflight-17 (parked): ImageInfo.BitsPerSample differs for palette PNG vs BMP; align before the first M2 consumer shows bit depth | docs/dforge/plans/2026-11-25-register-sweep-1.md | A4 | doing | - |
| 5 | Task 6: PNG iCCP/XMP inflate buffers are not acquired through CodecBuffers | docs/dforge/plans/2026-11-25-register-sweep-1.md | A5 | doing | - |
| 6 | Task 11: NU1903 advisory in the sample projects (pre-existing) | - | - | open | - |
| 7 | Task 21: RawReopenTests corpus case fails with CameraProfileMissing locally; never checked on base 4f0d9d4a | - | - | open | - |
| 8 | Task 28: ScmlImport checks the R9 project budget only after an image decodes (pre-existing) | docs/dforge/plans/2026-11-25-register-sweep-1.md | A9 | doing | - |
| 9 | Final review: ExportPresetStore.Load drops every preset when one is bad, and the next Save overwrites the file; skip per preset instead | docs/dforge/plans/2026-11-25-register-sweep-1.md | A10-A12 | doing | - |
| 10 | Final review: no regression tests for the hardening fixes (sliced PNG CRC, iptc.bin cap, SniffLength bound, read-only Codecs, ByteSource past-end seek and handle leak, interlaced/GIF token checks, ScmlUpdate fault propagation, pooled-buffer clear) | docs/dforge/plans/2026-11-25-register-sweep-1.md | A13 | doing | - |
| 11 | Final review: BMP RLE begins the sink for the declared size with no plausibility bound; PNG CRC-walks all IDAT before CheckImage (time, up to 2 GiB) | docs/dforge/plans/2026-11-25-register-sweep-1.md | A6-A8 | doing | - |
| 12 | Final review: QA A10 tests assert Assert.Equal(CodecPriority.SystemFallback, -100), a tautology (portable and Win32UI acceptance files) | docs/dforge/plans/2026-11-25-register-sweep-1.md | A14 | doing | - |
| 13 | Final review (rejected on spec): registry decode resolves Find(id) rather than the codec whose Sniff matched (spec §3.5); WIC block-write failures not surfaced as export warnings (Windows, unverified) | docs/dforge/plans/2026-11-25-register-sweep-1.md | A1-A3 | planned | decode half fixed; AddWindowsCodecs skips a WIC codec whose id a portable codec fully covers, which removes the fallback a declining portable codec would need — revisit with the first M2 portable JPEG or TIFF codec (Fable spec ruling 20) |
| 14 | Final review (rejected on spec, WIC half of #13): WIC block-write failures not surfaced as export warnings (Windows, unverified) | - | - | open | split from #13; needs the Windows leg |
| 15 | Export dialog: show a warning when ExportPresetStore.Load skipped presets or Save kept a .bak (critic, register-sweep-1) | - | - | open | UI work: needs dforge:ui-ux; also report a failed preset save instead of letting it escape the click handler (Fable ruling 18) |
