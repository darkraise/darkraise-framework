# Portable media stack — roadmap

**Start from:** `docs/dforge/plans/2026-12-27-framework-roadmap.md`, the one roadmap since 2026-12-27; this file is the detail behind it.

**Frozen 2026-12-16:** the programme is tracked in docs/dforge/plans/2026-12-16-portable-media-stack.md (dforge 6); this file is history and is not updated.

**Product:** a managed, zero-dependency media stack in the core Darkraise package (raster codecs, metadata, fonts and text, vector and SVG, PDF, ebooks and documents with an HTML/CSS layout engine, OCR, video and audio) for darkcloud, darkfoto, other darkraise apps and NuGet users
**Spec:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md
**Non-goals:** GPU acceleration, handwriting OCR
**Rescope (owner 2026-12-14):** epics are not shaped around darkcloud's replacements; base codecs and popular formats come first, video (M11, M12), OCR (M10) and PDF (M5) later; finished work merges to master before new branches; per-epic gates are lighter (one-hour fuzz campaigns batched with M13 catching up, port-and-vector tests instead of bit-exact native-reference conformance, one Fable review per milestone instead of per-epic final review panels); independent epics may run as 4-5 parallel lanes

| M | Name | Exit criteria | Register | State | Note |
|---|---|---|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved | docs/dforge/registers/2026-11-24-m0-discovery.md | closed | audit 2026-11-24 2f0c643: 7 MET, 0 deferred |
| M1 | Foundations | architecture recorded; a pushed branch builds and tests on ghr; corpora, benchmark and fuzz harnesses run one sample target; primitives merged; gates.md declared; the NativeAOT test app passes on the four platforms | docs/dforge/registers/2026-11-24-m1-foundations.md | closed | audit 2026-11-30 078944a: 130 MET (11 by owner ruling), 32 deferred or n/a; re-check 2026-12-01 |
| M2 | Web formats and serving | JPEG, PNG/APNG, GIF, WebP and simple formats pass R5 and their R3 target runs; serving pipeline and metadata merged; suites green (darkcloud clause dropped by the owner's 2026-12-14 rescope) | docs/dforge/registers/2026-11-24-m2-web-formats-serving.md | closed | audit 2026-12-15 870d5bd: 123 MET, 157 deferred (A26 by owner ruling) |
| M3 | Fonts and vector | fonts, shaping, canvas and SVG merged with conformance evidence; engine text renders on Linux; darkcloud sketches and SVG thumbnails on v2.2.0 | docs/dforge/registers/2026-11-24-m3-fonts-vector.md | open | - |
| M4 | PDF read and render | parser, filters, text extraction and renderer pass their corpora; darkcloud PDF previews and text on v2.3.0 without PDFtoImage or PdfPig | docs/dforge/registers/2026-11-24-m4-pdf-read-render.md | open | - |
| M5 | PDF write and edit, TIFF | writer, editing, forms and signatures, TIFF and the engine's managed import/export merged; v2.4.0 | docs/dforge/registers/2026-11-24-m5-pdf-write-tiff.md | open | - |
| M6 | Ebooks and documents | every R69-R74 and R79-R81 module passes its corpus and fuzz target; darkcloud's library, reader, search and downloads on v2.5.0 without the eight replaced packages | docs/dforge/registers/2026-11-24-m6-ebooks-documents.md | open | - |
| M7 | Layout engine | CSS, layout and pagination render a reference set of EPUB and FB2 books within the epic's tolerance of a browser rendering; EPUB to PDF conversion; v2.6.0 | docs/dforge/registers/2026-11-24-m7-layout-engine.md | open | - |
| M8 | Modern formats | AVIF, HEIC and JPEG XL decode and encode pass R5; darkcloud without heif-convert on v2.7.0 | docs/dforge/registers/2026-11-24-m8-modern-formats.md | open | - |
| M9 | Camera raw | DNG and vendor raw decode feed the develop pipeline on the raw corpus; v2.8.0 | docs/dforge/registers/2026-11-24-m9-camera-raw.md | open | - |
| M10 | OCR | recognition within its CER bound; searchable PDFs; darkcloud without tesseract on v2.9.0 | docs/dforge/registers/2026-11-24-m10-ocr.md | open | - |
| M11 | Video decode and streaming | containers, video and audio decoders pass their conformance streams; HLS/DASH packaging serves a remuxed file; v2.10.0 | docs/dforge/registers/2026-11-24-m11-video-decode-streaming.md | open | - |
| M12 | Video encode and transcoding | encoders and the transcoding ladder merged with quality measured against the reference encoders; darkcloud without ffmpeg on v2.11.0 | docs/dforge/registers/2026-11-24-m12-video-encode-transcoding.md | open | - |
| M13 | Hardening | every R3 campaign complete; R4 budget met or each miss ruled by the owner; notices audited; documentation complete | docs/dforge/registers/2026-11-24-m13-hardening.md | open | - |
| M14 | Release | final tagged release; darkcloud on it with every listed dependency removed and its suites green; changelog and handover | docs/dforge/registers/2026-11-24-m14-release.md | open | - |
