# Image metadata — items

**Source:** roadmap M2 epic #7 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md row 7) and the owner's answers of 2026-12-10
**Covers:** docs/dforge/specs/2026-12-10-image-metadata-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R34 read: EXIF (every IFD, GPS, maker notes kept raw, embedded thumbnails), XMP, IPTC-IIM and ICC across JPEG, PNG, WebP, TIFF, HEIF/AVIF and JPEG XL, typed accessors for common tags | docs/dforge/plans/2026-12-11-image-metadata.md | A1, A2, A7, A9, A16, A34-A36 | planned | - |
| 2 | R34 write-back without recompression where the container allows | docs/dforge/plans/2026-12-11-image-metadata.md | A3, A4, A8, A10-A15, A32-A34 | planned | - |
| 3 | Owner 2026-12-10: Read and write all containers, TIFF, HEIF/AVIF and JPEG XL included, before their codecs exist | docs/dforge/plans/2026-12-11-image-metadata.md | A3, A4, A12-A14 | planned | - |
| 4 | Owner 2026-12-10: MWG rules for reading and writing facts held in several blocks | docs/dforge/plans/2026-12-11-image-metadata.md | A9, A10 | planned | - |
| 5 | Owner 2026-12-10: Maker notes raw, kept valid after a rewrite | docs/dforge/plans/2026-12-11-image-metadata.md | A5, A6 | planned | - |
| 6 | Owner 2026-12-10: Library plus export options: finer export metadata policies in ExportSettings and the Export As dialog | docs/dforge/plans/2026-12-11-image-metadata.md | A22-A26 | planned | - |
| 7 | Untrusted input (R2, R3, gate 7): caller caps, cancellation, FileFormatException only, three fuzz targets with campaigns | docs/dforge/plans/2026-12-11-image-metadata.md | A17-A21, A28, A29, A33, A35 | planned | - |
| 8 | R5, R58, R7, R1: ExifTool-referenced corpus, NativeAOT check, documentation, layering and portability | docs/dforge/plans/2026-12-11-image-metadata.md | A1, A27, A30 | planned | - |
| 9 | Per-vendor maker-note tag decoding (lens, serial, shutter count) | - | - | deferred | out of scope by Decision 5 |
| 10 | XMP sidecar files (.xmp beside raw files) read and written | - | - | deferred | out of scope, spec section 1 |
| 11 | A metadata viewer or editing panel in the editor | - | - | deferred | out of scope by Decision 7 |
| 12 | CR3 and RAF metadata rewrite | - | - | deferred | read-only by Ruling 13 |
| 13 | JPEG XL orientation read from the codestream header | docs/dforge/plans/2026-12-11-image-metadata.md | A34 | planned | in scope by Decision 20: the module parses ImageMetadata |
| 14 | The Photoshop IRB's resources other than IPTC carried through an opened document | - | - | deferred | spec section 7: DocumentMetadata and .dfp keep three blocks |
| 15 | Extended XMP written by an export (the encoders write one XMP segment) | docs/dforge/plans/2026-12-11-image-metadata.md | A37 | planned | in scope by Decision 21: export writes extended XMP through MetadataWriter |
| 16 | An unknown stored MetadataPolicy falls back to Preserve in an older build | - | - | deferred | critic Medium: LenientEnumConverter fallback unchanged |
| 17 | Metadata of pages after the second in a multi-page TIFF | - | - | deferred | Fable: the adapter reads IFD0 and the next IFD only |
| 18 | An atomic MetadataWriter.RewriteFile (temporary file and rename) | - | - | deferred | Fable: decided by epic 9; AtomicFile lives in Formats |
| 19 | Stale tiff:Orientation in an exported XMP packet after the encoder stamps EXIF orientation 1 | - | - | deferred | Fable: A23 keeps XMP bytes |
| 20 | A31: JPEG XL ICC profile read and written | docs/dforge/plans/2026-12-11-image-metadata.md | A31 | planned | Decision 20 (owner 2026-12-11): built in this epic, Ruling 14 |
| 21 | PSD image resources through the metadata module | - | - | deferred | out of scope, spec section 1: the PSD codec keeps its own |
| 22 | WIC metadata path (Darkraise.Win32UI/Imaging/Wic) | - | - | deferred | out of scope, spec section 1: unchanged |
| 23 | A jxll level box when a bare JPEG XL codestream is wrapped | - | - | deferred | critic Nit: the level needs codestream header fields |
| 24 | SetOrientation on JPEG XL through the codestream header | - | - | deferred | spec section 5: refused; the header encoder could write it later |
