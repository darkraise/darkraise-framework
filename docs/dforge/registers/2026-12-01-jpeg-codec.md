# JPEG codec — requirements

**Source:** roadmap M2 #1 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md), portable media stack spec R15, R16
**Covers:** docs/dforge/specs/2026-12-01-jpeg-codec-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R15 JPEG decode: baseline, extended 12-bit, progressive, lossless (SOF3), arithmetic coding, every chroma subsampling, Adobe CMYK/YCCK, restart markers, DCT-domain scaled decode, truncated input yields the decoded part plus a warning. | - | A1-A9, A15, A16, A27, A29 | open | - |
| 2 | R16 JPEG encode: baseline and progressive, quality 1-100, 4:4:4/4:2:2/4:2:0, optimized Huffman tables, EXIF, ICC and XMP carried. | - | A10-A14, A26, A28 | open | - |
| 3 | Bench follow-ups for the first M2 epic that adds a benchmark row: bench #5's real fix (a checksum of the timed decode's own output on both sides, required to match) and #16 C17 (shared helpers on PngDecodeRow) | - | A21 | open | - |
| 4 | ExportService builds ImageMetadata without IccProfile (ExportService.cs:205-209), so the JPEG encoder's ICC support is unreachable from the engine, as it was with WIC: decide whether export carries the ICC profile | - | - | open | Fable spec review R24; adjacent, not changed by the JPEG spec |
