# Portable media stack — product spec

**Written 2026-11-24** from a discovery interview with the owner (questions and answers in §11). darkraise-framework
at `e3cb121d`; darkcloud at `abac08eb1`.

**Execution strategy:** parallel tracks from the one home worktree `../darkraise-framework-imaging`, each epic a
sub-agent or sub-session in a temporary harness worktree under the primary checkout's `.claude/worktrees/`, on
`feat/<slug>` moved to local `master` first, merged into `master` in completion order; builds and tests run locally
under the memory cap, and CI runs once per epic on the ghr runner pool (§7).

## 1. Problem

Applications on darkraise-framework reach for third-party and native libraries whenever they touch images, PDFs,
fonts or OCR. darkcloud alone ships ImageSharp (five unpatched advisories, the fix behind a paid licence key),
SkiaSharp with native assets, PDFtoImage over native PDFium, PdfPig, MetadataExtractor, and shells out to
`heif-convert` and `tesseract`. The framework's own image engine decodes only PNG and BMP off Windows; JPEG, GIF
and TIFF go through WIC. Every such dependency is a licence, a native binary per platform, and a security surface
the owner does not control.

The product is a complete, managed, zero-dependency media stack inside the core `Darkraise` package: raster codecs,
image metadata, fonts and text, vector graphics and SVG, PDF (read, render, write, edit, sign), OCR, ebooks and documents (EPUB, Kindle,
FictionBook, DjVu, comics, Markdown, Office) with an HTML/CSS layout engine, and video and audio (codecs, containers,
streaming) — on every OS and under NativeAOT, safe for untrusted input.

## 2. Users and their top tasks

| User | Top tasks |
|---|---|
| darkcloud (Linux server) | thumbnail and preview untrusted uploads of every image format, PDF and SVG; read EXIF for search; extract PDF text; OCR scans; draw book-map sketches |
| darkfoto (Windows editor, on `Darkraise.Imaging`) | open and export every format with full fidelity, colour management and metadata, without WIC |
| darkhold and other darkraise apps | display images and PDFs, render text portably |
| third-party users of the MIT `Darkraise` NuGet package | a documented, stable API for all of the above |

## 3. Success measures

- **Dependencies removed (measured in darkcloud):** `SixLabors.ImageSharp`, `SkiaSharp` (+ native assets),
  `PDFtoImage`, `PdfPig`, `MetadataExtractor`, `VersOne.Epub`, `AngleSharp`, `HtmlSanitizer`, `HtmlAgilityPack`, `SharpCompress`,
  `z440.atl.core`, `Markdig` and `DocumentFormat.OpenXml`, and the `heif-convert`, `tesseract` and `ffmpeg` binaries are gone from
  `Directory.Packages.props` and the Dockerfile, with darkcloud's unit, integration and E2E suites green.
- **Speed:** within 2x of the native reference on the benchmark corpus, same machine and inputs, NativeAOT build (R4).
- **Portability:** a NativeAOT-published app exercising every module passes on linux-x64, linux-arm64, win-x64 and
  osx-arm64 (R58).
- **Fidelity:** each decoder matches its reference decoder on the format's conformance suite within the tolerance
  its epic spec states (R5).
- **Safety:** zero crashes, hangs or over-cap allocations across each decoder's fuzz campaign (R3).

## 4. Non-goals

GPU acceleration (CPU SIMD only), handwriting OCR. Video, first ruled a non-goal, was brought in by the owner as the
later milestones M11 and M12 as codecs,
containers, streaming and transcoding. A media player (playback UI, A/V sync, audio output) has no requirement; it
would be a new epic row.

## 5. Constraints

1. **Everything portable lives in the core `Darkraise` package** under `Darkraise.*` namespaces: no new projects or
   packages for these modules. It references only the BCL, has no native import (`CorePortabilityTests`), works
   published with NativeAOT on linux-x64, linux-arm64, win-x64 and osx-arm64, and keeps `TreatWarningsAsErrors` at `latest-recommended`. Only a module that needs a specific
   environment or a third-party library may live elsewhere.
2. **Porting is allowed from any source.** Owner attestation (2026-11-24): the owner holds the authors' approval to
   port or adopt their code for internal use and public NuGet distribution. Each ported file names its origin,
   version and this attestation in a header comment, and `THIRD-PARTY-NOTICES.md` carries every origin's notice.
3. **Builds and tests run on the ghr self-hosted runner pool through CI on pushed feature branches**, never on this
   shared dev host. The owner allows pushing feature branches (never `master`) for that purpose, overriding the
   framework's local-only commit rule for those branches only.
4. **Releases:** a tagged nuget.org release (`v2.<n>.0`) per feature milestone, M1 releasing v2.0.0 (the codec
   architecture's API break); darkcloud pins the tagged version.
5. **Untrusted input:** every decoder enforces declared-size caps before allocating, honours cancellation, and fails
   with a typed exception (R2).

## 6. Requirements

Every requirement belongs to exactly one epic (§8).

### Cross-cutting
- **R1** Every module of this programme is in `src/Darkraise` under `Darkraise.*`, references only the BCL, has no
  native import (`CorePortabilityTests` passes) and builds clean as AOT-compatible with zero warnings.
- **R2** Every parser and decoder of external input: refuses input whose declared dimensions, pixel count, frame
  count, decompressed size or nesting depth exceeds caller-settable caps before allocating for it; checks its
  `CancellationToken` at least once per row, block or object; and fails malformed input only with a
  `FileFormatException` subclass — never `IndexOutOfRangeException`, `OutOfMemoryException`, stack overflow or a hang.
- **R3** Each decoder and parser has a fuzz target, and a campaign of at least 24 CPU-hours per target ends with zero
  crashes, zero hangs over 10 s and zero allocations over cap.
- **R4** On the benchmark corpus on the reference machine, each codec's decode and encode, PDF page render and OCR
  page time, measured on the NativeAOT build, is at most 2x the native reference (libjpeg-turbo, libpng, giflib, libwebp, libtiff, OpenJPEG, jbig2dec,
  dav1d/libaom, libde265/x265, libjxl, LibRaw, PDFium, Tesseract, FFmpeg's codecs) for the same work.
- **R5** Each decoder matches its reference decoder's output on that format's public conformance corpus within the
  tolerance its epic spec states (bit-exact where the format is lossless).
- **R6** Every ported file has an origin header and every origin appears in `THIRD-PARTY-NOTICES.md`.
- **R7** Every public type and member is XML-documented, each module has a README section with a runnable sample,
  and the public API is unchanged in kind within a minor version.

### Foundations
- **R8** Pushing a feature branch runs the portable build and test suite on the ghr pool and reports per-suite
  results; Win32UI stays on Windows CI.
- **R9** Conformance corpora and reference outputs (from the native references) live in Git LFS under
  `tests/assets`, with a tolerance table per format.
- **R10** A portable (`net10.0`) benchmark harness runs every R4 row and records the native baseline beside it.
- **R11** A fuzz harness runs any decoder target on the ghr pool and keeps a corpus and crash repro per target.
- **R12** Shared primitives exist once: bit readers and writers, Huffman and arithmetic coders, LZW, SIMD DCT/IDCT,
  colour-conversion kernels, and container parsers for TIFF IFDs, RIFF and ISOBMFF/HEIF boxes.
- **R13** A pixel-buffer and codec-registry API (formats sniffed by content, identify without decoding, decode and
  encode frames) exists independently of the editor's document model; the engine's document import uses it.
- **R14** `docs/dforge/gates.md` declares the gates every epic passes before merge (R1, R2, R3 per target, R5, R7).

### Raster codecs
- **R15** JPEG decode: baseline, extended 12-bit, progressive, lossless (SOF3), arithmetic coding, every chroma
  subsampling, Adobe CMYK/YCCK, restart markers, DCT-domain scaled decode, truncated input yields the decoded part
  plus a warning.
- **R16** JPEG encode: baseline and progressive, quality 1-100, 4:4:4/4:2:2/4:2:0, optimized Huffman tables, EXIF,
  ICC and XMP carried.
- **R17** PNG and APNG decode and encode, every bit depth, colour type and interlace.
- **R18** GIF decode (every frame, disposal, transparency, timing) and encode (palette quantization and dithering
  choices).
- **R19** WebP decode and encode: lossy VP8 with alpha, lossless VP8L, animation.
- **R20** BMP (every header version, RLE), ICO/CUR, TGA, PNM/PAM/PFM and QOI decode and encode.
- **R21** TIFF decode (strips, tiles, BigTIFF, multi-page; None, PackBits, LZW, Deflate, JPEG, CCITT G3/G4;
  predictors; 1-32-bit integer and float; planar; CMYK, Lab, YCbCr) and encode (None, PackBits, LZW, Deflate; 8 and
  16 bit).
- **R22** JPEG 2000 (JP2/J2K) decode and encode.
- **R23** JBIG2 and CCITT G3/G4 decode (PDF and TIFF).
- **R24** AVIF decode: AV1 intra frames at 8/10/12 bit, alpha, grids, image sequences as frames.
- **R25** AVIF encode via an AV1 intra encoder.
- **R26** HEIC decode: HEVC intra frames, alpha, grids, depth.
- **R27** HEIC encode via an HEVC intra encoder.
- **R28** JPEG XL decode and encode (VarDCT and modular, lossless JPEG recompression).
- **R29** DNG decode (every DNG compression) to the raw develop pipeline through `IRawDecoder`.
- **R30** Vendor raw decode (CR2, CR3, NEF, ARW, RAF, ORF, RW2 and the other formats LibRaw covers) through
  `IRawDecoder`.

### Image services
- **R31** Resampling (box, bilinear, bicubic, Mitchell, Lanczos3), premultiplied, with a linear-light option.
- **R32** Colour: embedded ICC v2/v4 applied on decode, conversion to sRGB or a target profile, CMYK and Lab.
- **R33** A serving pipeline: decode → orient → resize → colour → encode under a memory budget and cancellation,
  refusing decompression bombs by declared header size, using scaled decode where the format allows, producing
  first-frame or animated output in WebP, JPEG, PNG or AVIF.
- **R34** Metadata: EXIF (every IFD, GPS, maker notes kept raw, embedded thumbnails), XMP, IPTC-IIM and ICC read and
  written across JPEG, PNG, WebP, TIFF, HEIF/AVIF and JPEG XL, typed accessors for common tags, write-back without
  recompression where the container allows.

### Fonts and text
- **R35** Font parsing: TrueType, OpenType/CFF/CFF2, Type1 (PFA/PFB), WOFF and WOFF2, collections, variable fonts.
- **R36** Glyph rasterization: anti-aliased, TrueType hinting interpreter, subpixel positioning, colour fonts (COLR
  v0/v1, CBDT, sbix, SVG-in-OT).
- **R37** Shaping and layout: OpenType GSUB/GPOS with complex scripts (Arabic, Indic, Southeast Asian, Hangul), UAX
  #9 bidi, UAX #14 line breaking, font fallback.
- **R38** A portable `ITextBackend` and `IFontCatalog` so the engine's text layers render on Linux and macOS.
- **R39** Font subsetting (TrueType, CFF) for embedding.

### Vector and SVG
- **R40** A 2D canvas: paths, nonzero/even-odd fills, strokes (joins, caps, dashes), linear/radial/conic/mesh
  gradients, patterns, clipping, blend modes, anti-aliasing, path boolean operations, drawn into the pixel buffer.
- **R41** Static SVG rendering (SVG 1.1 and the common SVG 2 subset): shapes, paths, text, gradients, patterns,
  masks, clip paths, common filters, CSS; no scripts, no external fetches.

### PDF
- **R42** PDF parsing: classic and stream xref, object streams, incremental updates, broken-xref repair, every
  standard filter, RC4 and AES encryption (R2-R6) with passwords, linearized files.
- **R43** Text extraction: encodings, ToUnicode and predefined CJK CMaps, positioned glyphs, words, lines and reading
  order, metadata, outlines, attachments.
- **R44** Page rendering: the full PDF 2.0 imaging model (every font type incl. Type3, image masks and soft masks,
  shading types 1-7, patterns, transparency groups, blend modes, knockout, optional content, annotation appearances)
  at any DPI, matching PDFium within the epic's tolerance on a corpus.
- **R45** PDF writing: pages with text (subset-embedded fonts), images and vector content, compression, object
  streams, incremental save.
- **R46** PDF editing: page merge, split, rotate and reorder; annotations; AcroForm fill and flatten; digital
  signatures sign and verify.

### OCR
- **R47** Managed inference kernels (convolution, LSTM, matrix ops, SIMD) able to run the OCR models.
- **R48** Page preprocessing and layout: binarization, deskew, orientation and script detection, page segmentation.
- **R49** Printed-text recognition (Latin, CJK and other scripts with available models) producing words with boxes
  and confidence, character error rate within the epic's bound of Tesseract's on the same pages.
- **R50** Searchable PDF output: an OCR text layer written through R45.

### Adoption
- **R51** darkcloud previews, thumbnails and search metadata use R33/R34; `SixLabors.ImageSharp` and
  `MetadataExtractor` are removed and TIFF decoding is re-enabled.
- **R52** darkcloud book-map sketches use R40 and SVG uploads get thumbnails through R41; `SkiaSharp` is removed once
  R53 lands.
- **R53** darkcloud PDF page images and text extraction use R43/R44; `PDFtoImage` and `PdfPig` are removed.
- **R54** darkcloud HEIC/AVIF previews use R24/R26; `heif-convert` leaves the image.
- **R55** darkcloud OCR uses R49; `tesseract` leaves the image.
- **R56** The engine imports and exports every R15-R30 format through the managed codecs on every OS; WIC becomes an
  opt-in on Windows.

### Release
- **R57** Each feature milestone ships as a tagged nuget.org release and darkcloud moves to it with green suites.

### NativeAOT
- **R58** A NativeAOT-published test app exercises every module and passes in CI on linux-x64, linux-arm64, win-x64
  and osx-arm64; every SIMD kernel has a scalar path and an Arm (AdvSimd) path beside its x86 paths.

### Video and audio
- **R59** Containers: MP4/ISOBMFF (including fragmented MP4), Matroska/WebM, MPEG-TS and Ogg demux and mux.
- **R60** Royalty-free video decode: AV1, VP9 and VP8, 8 and 10 bit, frame-accurate seek.
- **R61** H.264 and HEVC video decode (inter frames), 8 and 10 bit, frame-accurate seek.
- **R62** Audio decode: AAC (LC, HE), Opus, MP3, FLAC, Vorbis and PCM.
- **R63** Streaming packaging: remux to fragmented-MP4 and MPEG-TS segments with HLS and DASH manifests, and
  byte-range serving.
- **R64** Royalty-free video encode: AV1 and VP9.
- **R65** H.264 and HEVC video encode.
- **R66** Audio encode: AAC, Opus, FLAC and Vorbis.
- **R67** A transcoding pipeline: decode → scale → encode to an adaptive-bitrate ladder under memory, time and
  cancellation caps.
- **R68** darkcloud video posters, transcodes and download post-processing use R59-R67; `ffmpeg` leaves the image.

### Ebooks and documents
- **R69** EPUB 2 and 3 read and write on the existing `Darkraise.Documents.Epub` (moved from `Darkraise.Text.Epub` in M1): epubcheck-class validation, fixed layout,
  media overlays, IDPF and Adobe font deobfuscation, nav and NCX, refines metadata, cover; DRM-encrypted content
  is detected and refused.
- **R70** Kindle read: MOBI (PalmDOC, HUFF/CDIC), AZW3/KF8 and KFX (Ion): content, metadata, cover and table of
  contents; DRM-protected books are detected and refused.
- **R71** FictionBook (FB2, FBZ) read and write.
- **R72** DjVu decode: IW44, JB2 and BZZ, bundled and indirect multi-page files, page rendering, the hidden text layer
  and outline.
- **R73** Archives: ZIP (incl. ZIP64), RAR 4 and 5 extraction, 7z (LZMA, LZMA2, PPMd, BCJ/BCJ2, AES) and tar, under
  archive-bomb caps; comic archives (CBZ, CBR, CB7, CBT) with ComicInfo.xml and page order.
- **R74** An HTML5 parser following the WHATWG tokenizer and tree construction, a DOM with CSS Selectors Level 4
  queries and XPath, and an allowlist sanitizer, polishing the framework's existing HTML/XPath module.
- **R75** CSS parsing and cascade: CSS 2.1 and the common CSS3 modules (selectors, specificity, inheritance,
  computed values, media queries, `@font-face`, custom properties).
- **R76** Layout: block and inline formatting, floats, positioning, tables, lists, flexbox, grid, images, vertical
  writing modes and hyphenation, shaping text through R37.
- **R77** Pagination and page rendering: reflowable EPUB, FB2 and Kindle content paginated at a given viewport and
  rendered to the pixel buffer through R40 and to PDF through R45.
- **R78** Ebook conversion: every R69-R72 format to EPUB 3, and EPUB to PDF through R77.
- **R79** Markdown: CommonMark and GFM parsing to an AST, and sanitized HTML rendering.
- **R80** Office Open XML: DOCX, XLSX and PPTX read (text, structure, metadata) and write.
- **R81** Audio metadata: ID3v1 and v2.2-2.4, MP4/M4B atoms and chapters, FLAC and Vorbis comments, embedded pictures,
  read and write.
- **R82** darkcloud's library, reader, search and downloads use R69-R74 and R79-R81; `VersOne.Epub`, `AngleSharp`,
  `HtmlSanitizer`, `HtmlAgilityPack`, `SharpCompress`, `z440.atl.core`, `Markdig` and `DocumentFormat.OpenXml` are
  removed, and MOBI, AZW3, KFX, FB2 and DjVu books get metadata, covers and reading.

## 7. Architecture direction

- **Namespaces in core:** `Darkraise.Imaging.Codecs.<Format>` (codecs), `Darkraise.Imaging.Metadata`,
  `Darkraise.Imaging.Serving`, `Darkraise.Text` (fonts, shaping, layout), `Darkraise.Graphics` (canvas) and
  `Darkraise.Graphics.Svg`, `Darkraise.Pdf`, `Darkraise.Ocr`, `Darkraise.Numerics.Inference`, `Darkraise.Media`
  (containers, video, audio, streaming), `Darkraise.Html` and `Darkraise.Css` (DOM, sanitizer, cascade),
  `Darkraise.Layout`, `Darkraise.Documents` (ebooks, Markdown, Office; M1 moved `Darkraise.Text.Epub` here as
  `Darkraise.Documents.Epub`), `Darkraise.Archives`. M1's architecture
  epic fixes the names and the pixel-buffer type before any codec lands.
- **Layering:** primitives (R12) → codecs and fonts → canvas → PDF and SVG → OCR. The editor engine sits beside the
  codecs and consumes them through R13; the serving pipeline does not use the document model. Video reuses the
  ISOBMFF parser, the AV1 and HEVC intra decoders, the resampler and the SIMD kernels.
- **Parallel tracks** (imaging parallel tracks design §3): the home worktree `../darkraise-framework-imaging` idles
  detached at `master` and runs the orchestrating session. Each epic runs in a sub-agent or sub-session with the
  harness's worktree isolation, on `feat/<slug>` moved to local `master` as its first commands, and pushes its branch
  for one CI run on ghr. At most three epics are in flight, with builds and tests in the shared
  `darkraise-build.slice` under its memory cap. Before the merge the epic branch merges `master` and reruns the gates
  that read changed paths when `master` moved; the home session then merges it into `master` in the primary
  checkout in completion order and removes the temporary worktree and the local branch. Tracks never share a branch;
  a track needing an unmerged primitive waits for its merge.
- **Reference outputs** come from the native libraries, run once offline on the ghr host; the libraries are never a
  dependency of any project.

## 8. Epics

| Epic | Milestone | Requirements | Waits for | Wave |
|---|---|---|---|---|
| Product brief approved | M0 | - | - | - |
| Requirement list approved | M0 | - | - | - |
| Non-goals approved | M0 | - | - | - |
| Architecture: module layout, pixel buffer, codec registry | M1 | R1, R13 | - | - |
| CI on ghr for feature branches | M1 | R8 | - | - |
| Conformance corpora and reference outputs | M1 | R9 | - | - |
| Portable benchmark harness | M1 | R10 | - | - |
| Fuzz harness | M1 | R11 | - | - |
| Shared codec primitives | M1 | R12 | - | - |
| Gates declared | M1 | R14 | - | - |
| NativeAOT platform matrix | M1 | R58 | - | - |
| JPEG codec | M2 | R15, R16 | - | 1 |
| PNG and APNG | M2 | R17 | - | 1 |
| GIF codec | M2 | R18 | - | 1 |
| WebP codec | M2 | R19 | - | 1 |
| Simple formats: BMP, ICO, TGA, PNM, QOI | M2 | R20 | - | 1 |
| Resampling and colour | M2 | R31, R32 | - | 1 |
| Image metadata | M2 | R34 | - | 1 |
| Serving pipeline | M2 | R33 | JPEG codec, Resampling and colour, Image metadata | 2 |
| darkcloud off ImageSharp and MetadataExtractor | M2 | R51 | every other M2 epic; tag v2.1.0 | 3 |
| Font parsing | M3 | R35 | - | 1 |
| Glyph rasterization | M3 | R36 | Font parsing, Vector canvas | 2 |
| Shaping and layout | M3 | R37 | Font parsing | 2 |
| Portable text backend and subsetting | M3 | R38, R39 | Glyph rasterization, Shaping and layout | 3 |
| Vector canvas | M3 | R40 | - | 1 |
| SVG renderer | M3 | R41 | Vector canvas, Glyph rasterization, Shaping and layout | 3 |
| darkcloud sketches and SVG thumbnails | M3 | R52 | SVG renderer; tag v2.2.0 | 4 |
| PDF parser and security | M4 | R42 | - | 1 |
| PDF image filters: JBIG2, CCITT, JPEG 2000 | M4 | R22, R23 | - | 1 |
| PDF text extraction | M4 | R43 | PDF parser and security, Font parsing | 2 |
| PDF renderer | M4 | R44 | PDF parser and security, PDF image filters: JBIG2, CCITT, JPEG 2000, Vector canvas, Glyph rasterization, JPEG codec, Resampling and colour | 3 |
| darkcloud PDF on the framework | M4 | R53 | PDF renderer, PDF text extraction; tag v2.3.0 | 4 |
| PDF writer | M5 | R45 | PDF parser and security, Portable text backend and subsetting | 4 |
| PDF editing, forms and signatures | M5 | R46 | PDF writer; the CMS ruling (programme spec §10) | 5 |
| TIFF codec | M5 | R21 | JPEG codec, PDF image filters: JBIG2, CCITT, JPEG 2000 | 2 |
| Engine on managed codecs | M5 | R56 | JPEG codec, PNG and APNG, GIF codec, WebP codec, Simple formats: BMP, ICO, TGA, PNM, QOI, TIFF codec, PDF image filters: JBIG2, CCITT, JPEG 2000 | 3 |
| EPUB polish | M6 | R69 | - | 1 |
| Kindle formats | M6 | R70 | - | 1 |
| FictionBook | M6 | R71 | - | 1 |
| DjVu | M6 | R72 | - | 1 |
| Archives and comics | M6 | R73 | - | 1 |
| HTML5 DOM and sanitizer | M6 | R74 | - | 1 |
| Markdown | M6 | R79 | HTML5 DOM and sanitizer | 2 |
| Office documents | M6 | R80 | - | 1 |
| Audio metadata | M6 | R81 | - | 1 |
| darkcloud library on the framework | M6 | R82 | every other M6 epic; tag v2.5.0 | 3 |
| CSS parsing and cascade | M7 | R75 | HTML5 DOM and sanitizer | 2 |
| Layout engine | M7 | R76 | CSS parsing and cascade, Shaping and layout | 3 |
| Pagination and page rendering | M7 | R77 | Layout engine, Glyph rasterization, EPUB polish, Kindle formats, FictionBook | 4 |
| Ebook conversion | M7 | R78 | Pagination and page rendering, PDF writer, DjVu | 5 |
| AVIF decode | M8 | R24 | - | 1 |
| AVIF encode | M8 | R25 | AVIF decode | 2 |
| HEIC decode | M8 | R26 | - | 1 |
| HEIC encode | M8 | R27 | HEIC decode | 2 |
| JPEG XL codec | M8 | R28 | JPEG codec | 2 |
| darkcloud HEIC/AVIF without heif-convert | M8 | R54 | AVIF decode, HEIC decode, Serving pipeline; tag v2.7.0 | 3 |
| DNG decode | M9 | R29 | TIFF codec, JPEG codec | 3 |
| Vendor raw decode | M9 | R30 | DNG decode | 4 |
| Inference kernels | M10 | R47 | - | 1 |
| OCR preprocessing and layout | M10 | R48 | Resampling and colour | 2 |
| OCR recognition | M10 | R49 | Inference kernels, OCR preprocessing and layout | 3 |
| Searchable PDF and darkcloud OCR | M10 | R50, R55 | OCR recognition, PDF writer; tag v2.9.0 | 5 |
| Media containers | M11 | R59 | - | 1 |
| Royalty-free video decode | M11 | R60 | Media containers, AVIF decode, WebP codec | 2 |
| H.264 and HEVC decode | M11 | R61 | Media containers, HEIC decode; the licensing ruling | 2 |
| Audio decode | M11 | R62 | Media containers (AAC part: the licensing ruling) | 2 |
| Streaming packaging | M11 | R63 | Media containers | 2 |
| Royalty-free video encode | M12 | R64 | Royalty-free video decode, AVIF encode | 3 |
| H.264 and HEVC encode | M12 | R65 | H.264 and HEVC decode, HEIC encode; the licensing ruling | 3 |
| Audio encode | M12 | R66 | Audio decode (AAC part: the licensing ruling) | 3 |
| Transcoding pipeline | M12 | R67 | Royalty-free video decode, Royalty-free video encode, Audio decode, Audio encode, Resampling and colour, Streaming packaging | 4 |
| darkcloud off ffmpeg | M12 | R68 | every other M11 and M12 epic; tag v2.11.0 | 5 |
| Fuzz campaigns complete | M13 | R2, R3 | every M2-M12 epic | last |
| Performance budget met | M13 | R4, R5 | every M2-M12 epic | last |
| Ported-code notices audited | M13 | R6 | every M2-M12 epic | last |
| API documentation and samples | M13 | R7 | every M2-M12 epic | last |
| Release per milestone and final darkcloud move | M14 | R57 | every M13 epic | last |

Waits for and Wave are defined as in the imaging parallel tracks design §4: Waits for lists the epics that must be
merged into `master` before an epic starts, and Wave is 1 + the highest wave it waits for. A session that finds a
missing dependency adds it here and to the design's §4 table, recomputes the waves downstream of it, and records the
change as a ruling (`tools/tests/test_media_epic_dependencies.py` holds the two tables equal). "Engine on managed
codecs" covers the codecs merged by M5; AVIF, HEIC, JPEG XL, DNG and vendor raw each add their format to the engine
in their own epic.

## 9. Milestones

| M | Name | Exit criteria |
|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved |
| M1 | Foundations | architecture recorded; a pushed branch builds and tests on ghr; corpora, benchmark and fuzz harnesses run one sample target; primitives merged; gates.md declared; the NativeAOT test app passes on the four platforms |
| M2 | Web formats and serving | JPEG, PNG/APNG, GIF, WebP and simple formats pass R5 and their R3 target runs; serving pipeline and metadata merged; darkcloud on v2.1.0 without ImageSharp or MetadataExtractor, suites green |
| M3 | Fonts and vector | fonts, shaping, canvas and SVG merged with conformance evidence; engine text renders on Linux; darkcloud sketches and SVG thumbnails on v2.2.0 |
| M4 | PDF read and render | parser, filters, text extraction and renderer pass their corpora; darkcloud PDF previews and text on v2.3.0 without PDFtoImage or PdfPig |
| M5 | PDF write and edit, TIFF | writer, editing, forms and signatures, TIFF and the engine's managed import/export merged; v2.4.0 |
| M6 | Ebooks and documents | every R69-R74 and R79-R81 module passes its corpus and fuzz target; darkcloud's library, reader, search and downloads on v2.5.0 without the eight replaced packages |
| M7 | Layout engine | CSS, layout and pagination render a reference set of EPUB and FB2 books within the epic's tolerance of a browser rendering; EPUB to PDF conversion; v2.6.0 |
| M8 | Modern formats | AVIF, HEIC and JPEG XL decode and encode pass R5; darkcloud without heif-convert on v2.7.0 |
| M9 | Camera raw | DNG and vendor raw decode feed the develop pipeline on the raw corpus; v2.8.0 |
| M10 | OCR | recognition within its CER bound; searchable PDFs; darkcloud without tesseract on v2.9.0 |
| M11 | Video decode and streaming | containers, video and audio decoders pass their conformance streams; HLS/DASH packaging serves a remuxed file; v2.10.0 |
| M12 | Video encode and transcoding | encoders and the transcoding ladder merged with quality measured against the reference encoders; darkcloud without ffmpeg on v2.11.0 |
| M13 | Hardening | every R3 campaign complete; R4 budget met or each miss ruled by the owner; notices audited; documentation complete |
| M14 | Release | final tagged release; darkcloud on it with every listed dependency removed and its suites green; changelog and handover |

Epics run in parallel as soon as every epic in their Waits for cell (§8) is merged, at most three in flight, and are
merged in completion order; milestones close in order, through dforge:closing-a-milestone.

## 10. Risks

- **The riskiest assumption is R4 for the heavy epics.** A managed AV1 or HEVC encoder, the PDF renderer and OCR
  within 2x of native are unproven. Each of those epic specs measures a spike first and brings any miss to the owner
  before committing to the full build.
- **CI-only builds lengthen each TDD cycle** to a push and a runner job. Each track batches its red-green steps per
  push; whether a single-project local compile is allowed for iteration is open for M1's CI epic.
- **ghr capacity:** parallel tracks queue on the pool's two runners; the three-epic width bounds the queue.
- **Digital signatures need CMS/X.509:** `System.Security.Cryptography.Pkcs` is a Microsoft package outside the
  shared framework; R46's epic decides between it (relaxing constraint 1 for one Microsoft package) and a managed CMS.
- **Patent pools:** H.264, HEVC (video, beyond HEIC stills) and AAC are covered by patent pools. Their epics (R61,
  R62's AAC part, R65, R66's AAC part) start only after an owner ruling on licensing for a public NuGet package; the
  royalty-free codecs go first.
- **Video encode speed:** native encoders lean on hand-written assembly; the R4 bar will likely be missed for
  real-time transcoding and comes to the owner in M13.
- **linux-arm64 has no runner today;** M1's NativeAOT epic provisions one or the owner rules on emulation.
- **The layout engine is browser-class work** (CSS cascade, flex, grid, tables, writing modes) and likely larger than the
  PDF renderer; its spec fixes the supported CSS subset and the browser reference before building.
- **KFX and RAR** have no public specification; those epics port from existing decoders under constraint 2.
- **Standard-14 and fallback fonts** for PDF rendering need font files shipped as resources; R44's epic records their
  provenance under constraint 2.

## 11. Discovery record

| Question | Owner's answer |
|---|---|
| Which libraries does this replace? | "Everything include PDF, I want not only the features we use in darkcloud, but all the possible features we can do, so I can enhance and polish the existing module, as well as implement new module for framework" |
| Consumers | darkcloud, darkfoto, darkhold and other darkraise apps, third-party NuGet users |
| Raster formats | web core (JPEG, PNG/APNG, GIF, WebP); classic (TIFF, BMP, ICO, TGA, PNM, QOI); modern (AVIF, HEIC, JPEG XL); camera raw |
| PDF | read and text extraction, render, create and write, edit/forms/signatures; and "Ocr. Which need a dedicated Ocr module in framework" |
| Foundations as modules | fonts and shaping, vector and SVG, metadata, serving pipeline |
| Speed bar | within 2x of native |
| Porting | "All of them, I got the approved from them to port or adopt the code for internal use and for public nuget usages" |
| Order | "All of them, I want you to utilize the parallel implementation model to increase the speed since we will work on multiple modules at the same time" |
| Build host | ghr runner via CI on pushed branches |
| Release | "Tagged nuget.org release per milestone. Make sure all the modules that does not need any specific environment or 3rd lib are in the darkraise framework on, no separation project/package for module" |
| Non-goals | video codecs and playback, GPU acceleration, handwriting OCR (HEIC encode stays in scope) |
| NativeAOT (asked at approval) | "Yes, 4 platforms": linux-x64, linux-arm64, win-x64, osx-arm64 |
| Ebooks (added at approval) | EPUB polish; Kindle MOBI, AZW3, KFX; FB2/FBZ and DjVu; comic archives; "Also a layout engine"; audio metadata, Markdown and Office documents |
| Video (asked at approval) | "Add later milestones": decode, containers and streaming first, encoders and transcoding last |
