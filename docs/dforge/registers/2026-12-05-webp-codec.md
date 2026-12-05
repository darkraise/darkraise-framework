# WebP codec — requirements

**Source:** roadmap M2 #4 (docs/dforge/registers/2026-11-24-m2-web-formats-serving.md), portable media stack spec R19; M2 register #14
**Covers:** docs/dforge/specs/2026-12-05-webp-codec-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R19 WebP decode: lossy VP8 with alpha, lossless VP8L, animation | docs/dforge/plans/2026-12-05-webp-codec.md | A1-A14, A23, A29, A35 | doing | - |
| 2 | R19 WebP encode: lossy VP8 with alpha, lossless VP8L, animation | docs/dforge/plans/2026-12-05-webp-codec.md | A15-A22, A33, A36 | doing | - |
| 3 | M2 register #14: WebPContainer takes caller caps on chunk and frame count (its Limits sit at their maximum), a cancellation token in Read and the frame loop, and a fuzz target over its own code | docs/dforge/plans/2026-12-05-webp-codec.md | A8, A9, A24, A34 | doing | - |
| 4 | Export dialog: offer the WebP encoder's Effort, loop count and keyframe distance in the editor's Export As WebP pane | - | - | deferred | owner 2026-12-05 (Decision 9): API only in this epic, the dialog in a later UI epic |
| 5 | Release notes: the engine ships WebP; a host WebP codec added at CodecPriority.Default now loses to WebPCodec (Ruling 22, Breaking CHANGELOG entry) | docs/dforge/plans/2026-12-05-webp-codec.md | CHANGELOG Breaking entry and README notes (A28, Task 35) | doing | - |
| 6 | Correct the DecodeLimitsExtensions.cs comment that names WebPContainer once no fuzz ledger line lists the file (Ruling 19) | - | - | deferred | every jpeg-decode ledger line lists the file; a change costs a campaign |
| 7 | ICC on export: ExportService carries no ICC profile to any codec (PNG, JPEG, TIFF, WebP); carry it with MetadataPolicy.Preserve | - | - | deferred | owner 2026-12-05 (Decision 27): outside the WebP epic |
| 8 | r17-l-anim-anmf-header: excluded from conformance/webp, libwebp 1.6.0 refuses every cut animation (demux failed); the decoder keeps the complete frames with webp.truncated (Ruling 17 (l), Decision 6) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 9 | r17-l-anim-between: excluded from conformance/webp, libwebp 1.6.0 refuses every cut animation (demux failed); the decoder keeps the complete frames with webp.truncated (Ruling 17 (l), Decision 6) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 10 | r17-l-anim-frame0-data: excluded from conformance/webp, libwebp 1.6.0 refuses every cut animation (demux failed); the decoder keeps the complete frames with webp.truncated (Ruling 17 (l), Decision 6) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 11 | r17-l-anim-frame1-data: excluded from conformance/webp, libwebp 1.6.0 refuses every cut animation (demux failed); the decoder keeps the complete frames with webp.truncated (Ruling 17 (l), Decision 6) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 12 | r17-l-anim-frame2-data: excluded from conformance/webp, libwebp 1.6.0 refuses every cut animation (demux failed); the decoder keeps the complete frames with webp.truncated (Ruling 17 (l), Decision 6) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 13 | r17-m-anim-vp8l-invalid: excluded from conformance/webp, libwebp 1.6.0 refuses the animation (VP8_STATUS_BITSTREAM_ERROR); the decoder delivers frame 1 as the canvas after frame 0's disposal with webp.corrupt-frame-data (Ruling 18, Decision 24) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 14 | r17-n-anim-anmf-overrun: excluded from conformance/webp, libwebp 1.6.0 refuses the animation (demux failed); the decoder reads the overrunning last ANMF as a cut frame with webp.truncated (Ruling 17 (n)) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 15 | r17-n-anim-chunk-overrun: excluded from conformance/webp, libwebp 1.6.0 refuses the animation (demux failed); the decoder drops the overrunning chunk after the last frame (Ruling 17 (n)) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 16 | r17-n-anim-stray: excluded from conformance/webp, libwebp 1.6.0 refuses the animation (demux failed); the decoder drops the stray bytes after the last frame (Ruling 17 (n)) | docs/dforge/plans/2026-12-05-webp-codec.md | its hand-computed test | planned | - |
| 17 | bryce.webp: excluded from webp-suite, over 16 Mi pixels (11158x2156, 24,056,648 pixels; its rgba16 reference would be 192 MB) | - | - | deferred | spec section 6 pixel bound; the decoder's large-image path is covered by hand tests in Tasks 15-16 |
