# Serving pipeline and AVIF encode — items

**Source:** roadmap M2 epic #8 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md row 8) and M8 epic #2 (docs/dforge/registers/2026-11-24-m8-modern-formats.md row 2, pulled in by the owner 2026-12-11), and the owner's answers of 2026-12-11
**Covers:** docs/dforge/specs/2026-12-11-serving-pipeline-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R33 serving pipeline: decode, orient, resize (fit, cover, exact), colour, encode to several outputs from one decode, first frame or animated, under a memory budget and cancellation, scaled decode where the format allows | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | A1-A18, A33-A36 | doing | - |
| 2 | R25 AVIF encode via an AV1 intra encoder ported from libaom: stills and sequences, 8/10/12-bit, 4:0:0 to 4:4:4, alpha, lossless, ICC/CICP, EXIF and XMP items | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | A19-A25, A32 | doing | - |
| 3 | Untrusted input (R2, R3, gate 7): header caps and budget refuse before allocating, cancellation, FileFormatException only, serving and avif-encode fuzz targets with campaigns | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | A6-A8, A10, A11, A26, A33 | doing | - |
| 4 | R5, R58, R7, R6, R1: serving and avif-encode corpora, NativeAOT checks, README sections, origin headers and notices, layering and portability | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | A2, A19, A24, A27, A29-A31 | doing | - |
| 5 | R4 benchmark rows recorded: serve.jpeg.tiers, avif.encode.s6, avif.encode.s9 | docs/dforge/specs/2026-12-11-serving-pipeline-design.md | A28 | doing | - |
| 6 | The 2x speed gate for serve.jpeg.tiers and the avif.encode rows | - | - | deferred | Decision 12: judged at M13 Performance budget met |
| 7 | AVIF decode | - | - | deferred | M8 epic #1 (R24); AvifCodec is encode-only |
| 8 | A process-wide memory budget shared by concurrent serves | - | - | deferred | Decision 3 |
| 9 | Serving from an embedded EXIF thumbnail instead of decoding | - | - | deferred | spec section 1 |
| 10 | AV1 inter frames, palette and intra block copy, superres, film grain | - | - | deferred | spec section 1: R25 is intra |
| 11 | libaom all-intra speeds 0-5, 7 and 8 | - | - | deferred | spec section 6.3 ports speeds 6 and 9 (critic High 4) |
| 12 | Multithreaded AV1 encoding (tiles or row multithreading) | - | - | deferred | spec section 6.4: single thread, deterministic |
| 13 | AVIF grid items for images beyond the AV1 level limits | - | - | deferred | spec section 1: one item at seq_level_idx 31 |
| 14 | clli and mdcv HDR boxes in AVIF | - | - | deferred | spec section 1 |
