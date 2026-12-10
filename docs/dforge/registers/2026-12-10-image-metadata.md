# Image metadata — items

**Source:** roadmap M2 epic #7 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md row 7) and the owner's answers of 2026-12-10
**Covers:** docs/dforge/specs/2026-12-10-image-metadata-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R34 read: EXIF (every IFD, GPS, maker notes kept raw, embedded thumbnails), XMP, IPTC-IIM and ICC across JPEG, PNG, WebP, TIFF, HEIF/AVIF and JPEG XL, typed accessors for common tags | docs/dforge/specs/2026-12-10-image-metadata-design.md | A1, A2, A7, A9, A16 | open | - |
| 2 | R34 write-back without recompression where the container allows | docs/dforge/specs/2026-12-10-image-metadata-design.md | A3, A4, A8, A10-A15 | open | - |
| 3 | Owner 2026-12-10: Read and write all containers, TIFF, HEIF/AVIF and JPEG XL included, before their codecs exist | docs/dforge/specs/2026-12-10-image-metadata-design.md | A3, A4, A12-A14 | open | - |
| 4 | Owner 2026-12-10: MWG rules for reading and writing facts held in several blocks | docs/dforge/specs/2026-12-10-image-metadata-design.md | A9, A10 | open | - |
| 5 | Owner 2026-12-10: Maker notes raw, kept valid after a rewrite | docs/dforge/specs/2026-12-10-image-metadata-design.md | A5, A6 | open | - |
| 6 | Owner 2026-12-10: Library plus export options: finer export metadata policies in ExportSettings and the Export As dialog | docs/dforge/specs/2026-12-10-image-metadata-design.md | A22-A26 | open | - |
| 7 | Untrusted input (R2, R3, gate 7): caller caps, cancellation, FileFormatException only, three fuzz targets with campaigns | docs/dforge/specs/2026-12-10-image-metadata-design.md | A17-A20, A28, A29 | open | - |
| 8 | R5, R58, R7, R1: ExifTool-referenced corpus, NativeAOT check, documentation, layering and portability | docs/dforge/specs/2026-12-10-image-metadata-design.md | A1, A27, A30 | open | - |
| 9 | Per-vendor maker-note tag decoding (lens, serial, shutter count) | - | - | deferred | out of scope by Decision 5 |
| 10 | XMP sidecar files (.xmp beside raw files) read and written | - | - | deferred | out of scope, spec section 1 |
| 11 | A metadata viewer or editing panel in the editor | - | - | deferred | out of scope by Decision 7 |
| 12 | CR3 and RAF metadata rewrite | - | - | deferred | read-only by Ruling 13 |
