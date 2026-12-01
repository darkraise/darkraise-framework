# M2 web-formats-serving — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | JPEG codec | docs/dforge/specs/2026-12-01-jpeg-codec-design.md | R15, R16 | doing | - |
| 2 | PNG and APNG | PNG and APNG | R17 | open | - |
| 3 | GIF codec | GIF codec | R18 | open | - |
| 4 | WebP codec | WebP codec | R19 | open | - |
| 5 | Simple formats: BMP, ICO, TGA, PNM, QOI | Simple formats: BMP, ICO, TGA, PNM, QOI | R20 | open | - |
| 6 | Resampling and colour | Resampling and colour | R31, R32 | open | - |
| 7 | Image metadata | Image metadata | R34 | open | - |
| 8 | Serving pipeline | Serving pipeline | R33 | open | - |
| 9 | darkcloud off ImageSharp and MetadataExtractor | darkcloud off ImageSharp and MetadataExtractor | R51 | open | - |
| 10 | PNG epic exit: no `pending` mark left in `conformance/png/manifest.json` | - | - | open | - |
| 11 | Bench follow-ups for the first M2 epic that adds a benchmark row: bench #5's real fix (a checksum of the timed decode's own output on both sides, required to match) and #16 C17 (shared helpers on PngDecodeRow) | - | - | deferred | register sweep 2 Decision 6; docs/dforge/registers/2026-11-27-portable-benchmark-harness.md #5, #16 |
| 12 | PNG epic, untrusted input: the iCCP/iTXt caps (constant 16 MiB MaxMetadataBytes) become DecodeLimits fields; the chunk walk checks cancellation per bounded bytes, not per 4096 chunks; the unknown critical chunk CRC (PngChunkReader.cs:294) and the metadata inflate loop take the caller's token | - | gate 7, R2 | open | M1 close gate 7, moved by owner ruling A 2026-11-30 (.dforge/gate7-m1-report.md) |
| 13 | Simple formats epic, untrusted input: BMP gets a registered fuzz target, and the RLE first-pass scan and per-band re-walk (BmpCodec.cs:366-370, :387) check the cancellation token | - | gate 7, R2, R3 | open | M1 close gate 7, moved by owner ruling A 2026-11-30 (.dforge/gate7-m1-report.md) |
| 14 | WebP epic, untrusted input: WebPContainer takes caller caps on chunk and frame count (its Limits sit at their maximum), a cancellation token in Read and the frame loop, and a fuzz target over its own code | - | gate 7, R2, R3 | open | M1 close gate 7, moved by owner ruling A 2026-11-30 (.dforge/gate7-m1-report.md) |
| 15 | GIF epic, untrusted input: validate the LZW minimum code size byte before LzwDecoder's constructor, which throws ArgumentOutOfRangeException on an out-of-range value | - | gate 7, R2 | open | M1 close gate 7, moved by owner ruling A 2026-11-30 (.dforge/gate7-m1-report.md) |
