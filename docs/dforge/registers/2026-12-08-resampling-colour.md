# Resampling and colour — requirements

**Source:** roadmap M2 row 6 (R31, R32), the owner's answers of 2026-12-08, and rows earlier epics left to this one
**Covers:** docs/dforge/specs/2026-12-08-resampling-colour-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R31 Resampling (box, bilinear, bicubic, Mitchell, Lanczos3), premultiplied, with a linear-light option. | docs/dforge/plans/2026-12-09-resampling-colour.md | A1-A8 | done | merged into local master 2026-12-10 (e716ece53) |
| 2 | R32 Colour: embedded ICC v2/v4 applied on decode, conversion to sRGB or a target profile, CMYK and Lab. | docs/dforge/plans/2026-12-09-resampling-colour.md | A9-A19 | open | audit 2026-12-15 (.dforge/milestone-M2-audit-report.md): partial, A19's matrix tolerance missed with eight cases excluded (row 27); earlier note: merged into local master 2026-12-10 (e716ece53) |
| 3 | Owner 2026-12-08: Full engine, LittleCMS-class: any v2 or v4 input, display, output or colour-space profile as source or target; the four rendering intents with black point compensation; LittleCMS 2 as the pinned reference | docs/dforge/plans/2026-12-09-resampling-colour.md | A9, A12, A13, A15 | done | merged into local master 2026-12-10 (e716ece53) |
| 4 | Owner 2026-12-08: Colour rebuilt, kernels shared: the editor's ColorEngine on the new engine, one ICC reader, conversion on open, the tile resampler on the shared kernel table with Box and Mitchell | docs/dforge/plans/2026-12-09-resampling-colour.md | A20-A22, A24 | done | merged into local master 2026-12-10 (e716ece53) |
| 5 | Owner 2026-12-08: Only when asked: decoding keeps returning stored pixels and the profile bytes | docs/dforge/plans/2026-12-09-resampling-colour.md | A16, A17 | done | merged into local master 2026-12-10 (e716ece53) |
| 6 | Codec architecture spec: embedding a document's ICC profile on export (the colour epic, R32); JPEG register row 4 and WebP register row 7 | docs/dforge/plans/2026-12-09-resampling-colour.md | A23 | done | merged into local master 2026-12-10 (e716ece53) |
| 7 | Untrusted input (R2, R3, gate 7): the ICC profile parser takes caller caps and a token, fails only with FileFormatException subclasses, and has a registered fuzz target | docs/dforge/plans/2026-12-09-resampling-colour.md | A10, A11, A27 | done | merged into local master 2026-12-10 (e716ece53) |
| 8 | R4, R58, R7, R6: benchmark rows, NativeAOT checks, documentation and the LittleCMS origin headers | docs/dforge/plans/2026-12-09-resampling-colour.md | A28-A31 | done | merged into local master 2026-12-10 (e716ece53) |
| 9 | Layering: the two modules reference nothing of the document model, the codec module references neither, and no file a fuzz target lists changes | docs/dforge/plans/2026-12-09-resampling-colour.md | A25, A26 | done | merged into local master 2026-12-10 (e716ece53) |
| 10 | Device-link, abstract and named-colour ICC profiles | - | - | deferred | spec Decision 14; refused with UnsupportedFormatException until then |
| 11 | multiProcessElementsType (D2Bx/B2Dx) pipelines and ICC v5 (iccMAX) | - | - | deferred | spec Decision 14 |
| 12 | Gamut-check and proofing transforms | - | - | deferred | spec Decision 14 |
| 13 | Profiles synthesised from PNG gAMA, cHRM, sRGB and cICP chunks or EXIF ColorSpace | - | - | deferred | spec Decision 14; needs the metadata epic (R34) to expose them |
| 14 | Resampling planar YCbCr formats | - | - | deferred | spec Decision 14; M11 video |
| 15 | The editor's dialogs offer Box and Mitchell | - | - | deferred | spec Decision 13: no UI part in this epic |
| 16 | Export of a non-sRGB document to a format whose container holds no profile (GIF, QOI, TGA, PNM, ICO): convert to sRGB or warn | - | - | deferred | spec Decision 14 |
| 17 | bmpsuite q/rgb24prof2 as a colour-applied conformance case | - | - | deferred | simple-formats register row 51 |
| 18 | PSD and WIC TIFF embedded profiles are not converted on open | - | - | deferred | spec Decision 14 (review ruling): the PSD and WIC decode paths do not change |
| 19 | A host-chosen working profile on open (conversion on open targets sRGB only) | - | - | deferred | spec Decision 15 and review ruling |
| 20 | Transform reuse across sinks, with numeric profile equality for AlreadyInTarget | - | - | deferred | review ruling: AlreadyInTarget is equal ColorProfile.Id and each Begin builds its transform |
| 21 | Place converts into the target document's profile instead of sRGB | - | - | deferred | review ruling on spec 5 Open and A20 |
| 22 | ColorModel.Xyz as a pixel colour model | - | - | deferred | review ruling on Decision 7: PixelFormat.cs is a frozen file |
| 23 | A profile with singular colourants or a zero media white point parses and converts every pixel to black (NaN) with no refusal | - | - | deferred | final review 2026-12-10 (security, silent-failures lenses): reject in IccReader.Read or Matrix3.Inverse; the fix is under the icc-profile fuzz target's source paths and needs a new 61-minute campaign |
| 24 | Under MetadataPolicy.StripAll an export embeds a parsed profile's original bytes, so its desc, cprt, dmnd, dmdd and private tags survive | - | - | deferred | final review 2026-12-10: spec Decision 15 keeps the profile under StripAll; owner decision whether to write a minimal re-synthesised profile instead; CHANGELOG states the current behaviour |
| 25 | The six resample and colour benchmark rows run 4.2x to 11.5x their native references against a bar of 2.0 | - | - | deferred | final review 2026-12-10: not gated (A28); colour.rgb.table16 (TransformPrecise, per-pixel IccPipeline.Evaluate) is the worst at 11.46 |
| 26 | Open and Place identify a file before decoding it, and parse a converted file's profile twice | - | - | deferred | final review 2026-12-10: hand the parsed ColorProfile to ColorConvertingSink, or decide on the codec's first header read |
| 27 | The built-in Adobe RGB written profile misses A19's matrix tolerance at two near-black 16-bit samples (337 against 257) | - | - | open | audit 2026-12-15 (.dforge/milestone-M2-audit-report.md): fix the Adobe RGB profile writer or record the exception in A19 is undecided; A19 not amended; earlier note: final review 2026-12-10: the eight cases are excluded in conformance/icc and held by IccExcludedCaseTests (s15Fixed16 rounding of the written colourants); fix the writer or record the exception in A19 |
| 28 | ResamplingColourAcceptanceTests' A<n> facts re-run the unit and conformance tests they call; A26_BeforeTheCampaignOnlyIccProfileIsBelowItsFloor is covered by test_resampling_colour_qa_acceptance.py's test_a26_without_the_icc_profile_campaign | - | - | deferred | final review: for dforge:test-simplifier (residual rulings R3, R4) |
| 29 | A .dfp whose stored profile entry is corrupt or unreadable opens on sRGB with no ImportWarning | - | - | deferred | final review 2026-12-10 residual R5: DfpReader.RestoreEmbeddedProfile returns silently on InvalidDataException/IOException; add the ProfileDiscarded warning there and widen CHANGELOG line 347 to unparseable profiles |
