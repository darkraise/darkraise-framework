# Resampling and colour — requirements

**Source:** roadmap M2 row 6 (R31, R32), the owner's answers of 2026-12-08, and rows earlier epics left to this one
**Covers:** docs/dforge/specs/2026-12-08-resampling-colour-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R31 Resampling (box, bilinear, bicubic, Mitchell, Lanczos3), premultiplied, with a linear-light option. | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A1-A8 | open | - |
| 2 | R32 Colour: embedded ICC v2/v4 applied on decode, conversion to sRGB or a target profile, CMYK and Lab. | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A9-A19 | open | - |
| 3 | Owner 2026-12-08: Full engine, LittleCMS-class: any v2 or v4 input, display, output or colour-space profile as source or target; the four rendering intents with black point compensation; LittleCMS 2 as the pinned reference | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A9, A12, A13, A15 | open | - |
| 4 | Owner 2026-12-08: Colour rebuilt, kernels shared: the editor's ColorEngine on the new engine, one ICC reader, conversion on open, the tile resampler on the shared kernel table with Box and Mitchell | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A20-A22, A24 | open | - |
| 5 | Owner 2026-12-08: Only when asked: decoding keeps returning stored pixels and the profile bytes | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A16, A17 | open | - |
| 6 | Codec architecture spec: embedding a document's ICC profile on export (the colour epic, R32); JPEG register row 4 and WebP register row 7 | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A23 | open | - |
| 7 | Untrusted input (R2, R3, gate 7): the ICC profile parser takes caller caps and a token, fails only with FileFormatException subclasses, and has a registered fuzz target | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A10, A11, A27 | open | - |
| 8 | R4, R58, R7, R6: benchmark rows, NativeAOT checks, documentation and the LittleCMS origin headers | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A28-A31 | open | - |
| 9 | Layering: the two modules reference nothing of the document model, the codec module references neither, and no file a fuzz target lists changes | docs/dforge/specs/2026-12-08-resampling-colour-design.md | A25, A26 | open | - |
| 10 | Device-link, abstract and named-colour ICC profiles | - | - | deferred | spec Decision 14; refused with UnsupportedFormatException until then |
| 11 | multiProcessElementsType (D2Bx/B2Dx) pipelines and ICC v5 (iccMAX) | - | - | deferred | spec Decision 14 |
| 12 | Gamut-check and proofing transforms | - | - | deferred | spec Decision 14 |
| 13 | Profiles synthesised from PNG gAMA, cHRM, sRGB and cICP chunks or EXIF ColorSpace | - | - | deferred | spec Decision 14; needs the metadata epic (R34) to expose them |
| 14 | Resampling planar YCbCr formats | - | - | deferred | spec Decision 14; M11 video |
| 15 | The editor's dialogs offer Box and Mitchell | - | - | deferred | spec Decision 13: no UI part in this epic |
| 16 | Export of a non-sRGB document to a format whose container holds no profile (GIF, QOI, TGA, PNM, ICO): convert to sRGB or warn | - | - | deferred | spec Decision 14 |
| 17 | bmpsuite q/rgb24prof2 as a colour-applied conformance case | - | - | deferred | simple-formats register row 51 |
