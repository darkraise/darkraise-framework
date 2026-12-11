# Image metadata — items

**Source:** roadmap M2 epic #7 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md row 7) and the owner's answers of 2026-12-10
**Covers:** docs/dforge/specs/2026-12-10-image-metadata-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R34 read: EXIF (every IFD, GPS, maker notes kept raw, embedded thumbnails), XMP, IPTC-IIM and ICC across JPEG, PNG, WebP, TIFF, HEIF/AVIF and JPEG XL, typed accessors for common tags | docs/dforge/plans/2026-12-11-image-metadata.md | A1, A2, A7, A9, A16, A34-A36 | doing | evidence: references=metadata:verify 48717435017; core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744); campaigns metadata-read 48717137761, xmp 48720470803, jxl-header 48720637916 |
| 2 | R34 write-back without recompression where the container allows | docs/dforge/plans/2026-12-11-image-metadata.md | A3, A4, A8, A10-A15, A32-A34 | doing | evidence: references=metadata-rewrite:verify 48729904439 at 8930c0206; core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744); campaign metadata-rewrite 48717279946 |
| 3 | Owner 2026-12-10: Read and write all containers, TIFF, HEIF/AVIF and JPEG XL included, before their codecs exist | docs/dforge/plans/2026-12-11-image-metadata.md | A3, A4, A12-A14 | doing | evidence: TIFF, HEIF/AVIF and JPEG XL read and rewrite conformance in the core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744); references 48717435017 and 48729904439; Windows TIFF open in 48729466653 |
| 4 | Owner 2026-12-10: MWG rules for reading and writing facts held in several blocks | docs/dforge/plans/2026-12-11-image-metadata.md | A9, A10 | doing | evidence: MWG read and write tests in the core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744); references 48717435017 |
| 5 | Owner 2026-12-10: Maker notes raw, kept valid after a rewrite | docs/dforge/plans/2026-12-11-image-metadata.md | A5, A6 | doing | evidence: maker-note rewrite tests in the core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744); references=metadata-rewrite:verify 48729904439 |
| 6 | Owner 2026-12-10: Library plus export options: finer export metadata policies in ExportSettings and the Export As dialog | docs/dforge/plans/2026-12-11-image-metadata.md | A22-A26 | doing | evidence: editor 4629 run, 0 failed in windows=true 48729466653 (A22-A25); A26 unverifiable until the owner accepts a Windows capture |
| 7 | Untrusted input (R2, R3, gate 7): caller caps, cancellation, FileFormatException only, three fuzz targets with campaigns | docs/dforge/plans/2026-12-11-image-metadata.md | A17-A21, A28, A29, A33, A35 | doing | evidence: fuzz floor met (30 targets): metadata-read 48717137761, metadata-rewrite 48717279946, xmp 48720470803, jxl-header 48720637916; cap and cancellation tests in the core suite green for the metadata tests at 8930c0206 (push 48728989407, corpus 48729001744) |
| 8 | R5, R58, R7, R1: ExifTool-referenced corpus, NativeAOT check, documentation, layering and portability | docs/dforge/plans/2026-12-11-image-metadata.md | A1, A27, A30 | doing | evidence: references=metadata:verify 48717435017; AOT checks (127) green on linux-x64 v128 and x86-64-v3 (48728989407), win-x64, linux-arm64 and osx-arm64 (48720961921); A27 diff empty at 8930c0206 |
| 9 | Per-vendor maker-note tag decoding (lens, serial, shutter count) | - | - | deferred | out of scope by Decision 5 |
| 10 | XMP sidecar files (.xmp beside raw files) read and written | - | - | deferred | out of scope, spec section 1 |
| 11 | A metadata viewer or editing panel in the editor | - | - | deferred | out of scope by Decision 7 |
| 12 | CR3 and RAF metadata rewrite | - | - | deferred | read-only by Ruling 13 |
| 13 | JPEG XL orientation read from the codestream header | docs/dforge/plans/2026-12-11-image-metadata.md | A34 | doing | in scope by Decision 20: the module parses ImageMetadata; evidence: jxl-header campaign 48720637916; codestream orientation tests in the core suite at 8930c0206 (48728989407) |
| 14 | The Photoshop IRB's resources other than IPTC carried through an opened document | - | - | deferred | spec section 7: DocumentMetadata and .dfp keep three blocks |
| 15 | Extended XMP written by an export (the encoders write one XMP segment) | docs/dforge/plans/2026-12-11-image-metadata.md | A37 | doing | in scope by Decision 21: export writes extended XMP through MetadataWriter; evidence: extended XMP export tests in the core suite at 8930c0206 (48728989407) |
| 16 | An unknown stored MetadataPolicy falls back to Preserve in an older build | - | - | deferred | critic Medium: LenientEnumConverter fallback unchanged |
| 17 | Metadata of pages after the second in a multi-page TIFF | - | - | deferred | Fable: the adapter reads IFD0 and the next IFD only |
| 18 | An atomic MetadataWriter.RewriteFile (temporary file and rename) | - | - | deferred | Fable: decided by epic 9; AtomicFile lives in Formats |
| 19 | Stale tiff:Orientation in an exported XMP packet after the encoder stamps EXIF orientation 1 | - | - | deferred | Fable: A23 keeps XMP bytes |
| 20 | A31: JPEG XL ICC profile read and written | docs/dforge/plans/2026-12-11-image-metadata.md | A31 | doing | Decision 20 (owner 2026-12-11): built in this epic, Ruling 14; evidence: A31 read and rewrite tests in the core suite at 8930c0206 (48728989407); references 48717435017 |
| 21 | PSD image resources through the metadata module | - | - | deferred | out of scope, spec section 1: the PSD codec keeps its own |
| 22 | WIC metadata path (Darkraise.Win32UI/Imaging/Wic) | - | - | deferred | out of scope, spec section 1: unchanged |
| 23 | A jxll level box when a bare JPEG XL codestream is wrapped | - | - | deferred | critic Nit: the level needs codestream header fields |
| 24 | SetOrientation on JPEG XL through the codestream header | - | - | deferred | spec section 5: refused; the header encoder could write it later |
