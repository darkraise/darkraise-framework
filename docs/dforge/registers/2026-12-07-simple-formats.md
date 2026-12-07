# Simple formats: BMP, ICO, TGA, PNM, QOI

**Source:** roadmap (M2 register #5 and #13; portable media stack R20)
**Covers:** docs/dforge/specs/2026-12-07-simple-formats-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R20 BMP decode and encode: every header version, RLE | docs/dforge/plans/2026-12-07-simple-formats.md | A1, A2, A4, A5, A18, A35, A36, A38 | doing | - |
| 2 | R20 ICO/CUR decode and encode | docs/dforge/plans/2026-12-07-simple-formats.md | A6, A7, A14, A19, A35, A37, A38 | doing | - |
| 3 | R20 TGA decode and encode | docs/dforge/plans/2026-12-07-simple-formats.md | A8, A20, A35, A36 | doing | - |
| 4 | R20 PNM/PAM/PFM decode and encode | docs/dforge/plans/2026-12-07-simple-formats.md | A9, A20, A35 | doing | - |
| 5 | R20 QOI decode and encode | docs/dforge/plans/2026-12-07-simple-formats.md | A10, A21, A33, A35 | doing | - |
| 6 | M2 register #13: BMP gets a registered fuzz target, and the RLE first-pass scan and per-band re-walk (BmpCodec.cs:366-370, :387) check the cancellation token | docs/dforge/plans/2026-12-07-simple-formats.md | A15, A25, gate 7 | doing | - |
| 7 | BMP OS/2 Huffman 1D compression: refused with UnsupportedFormatException until M4's CCITT decoder (R23) exists | - | - | deferred | spec Decision 15 |
| 8 | 64-bit BMP: refused with UnsupportedFormatException | - | - | deferred | spec Decision 15 |
| 9 | TGA image types 32 and 33: refused with UnsupportedFormatException | - | - | deferred | spec Decision 15 |
| 10 | Editor Export As panes for BMP, ICO, CUR, TGA, PNM and QOI | - | - | deferred | spec Decision 11: API only, a later UI epic, as the GIF and WebP epics deferred theirs; the ExportService mapping is row 12 |
| 11 | PNM encode with a maxval other than 255 or 65,535 | - | - | deferred | spec Decision 15 |
| 12 | Engine export of BMP, ICO, CUR, TGA, PNM and QOI: FormatOptions records and the ExportService mapping (R56, M5 register #4 Engine on managed codecs) | - | - | deferred | spec Decision 11; critic High 3, Fable ruling 10 |
| 13 | CodecRegistry.DecodeRegion checks a region against frame 0's size: give it a per-frame size when a second format needs one (icon frames now, TIFF pages in M5) | - | - | deferred | spec Decision 15 and §3 Icon frames; critic High 1, Fable ruling 8 |
| 14 | ImageInfo.Warnings XML doc says Identify returns none (ImageInfo.cs:50), untrue for GIF, WebP and the new codecs; the file is frozen by spec §4 | - | - | deferred | spec Decision 15; critic Nit |
| 15 | Recovery of a truncated or corrupt PNG payload (an icon entry, a BI_PNG BMP): belongs in PngCodec; an exception to spec Decision 4 | - | - | deferred | spec Decision 15; Fable ruling 6 |
| 16 | BMP header under 40 bytes (OS/2 2.x, 16 bytes): libnsbmp refuses it; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 17 | BMP at 2 bits per pixel: libnsbmp refuses it; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 18 | BMP OS/2 RLE24: libnsbmp refuses it; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 19 | BMP BI_ALPHABITFIELDS: libnsbmp refuses it; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 20 | BMP BI_BITFIELDS in a 52-byte header: libnsbmp refuses it; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 21 | BMP BI_PNG payload: libnsbmp refuses it; the corpus keeps the generator's pixels, which are the png corpus's libpng reference of the payload | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 22 | BMP BI_JPEG payload: libnsbmp refuses it; the corpus keeps the generator's pixels, which are the jpeg corpus's libjpeg-turbo reference of the payload | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | - |
| 23 | BMP pixel offset inside the palette (list B (f), (g)): libnsbmp refuses a file that holds fewer entries than colorsUsed; the corpus keeps the generator's pixels | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 24 | BMP index past the palette (list B (d)): libnsbmp leaves the pixel transparent; the corpus keeps the generator's opaque black | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 25 | BMP RLE in a top-down file (list B (e)): libnsbmp decodes it; the corpus keeps the generator's refusal | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 26 | BMP channels narrower than 8 bits (list B (h)): libnsbmp shifts without replicating the bits; the full-range 16-bit cases are excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 27 | BMP pixel offset inside the header or masks (list B (g)): libnsbmp decodes it; the refused cases are excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 28 | BMP cut inside a row or an absolute run: libnsbmp drops the pixels of the part it holds, the recovery rule keeps them; the cases are excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A4's hand-computed test | planned | spec Decision 4 and 12 |
| 29 | ICO 32-bit entry whose stored alpha is all zero (list I (b)): libnsbmp never reads the AND mask; the case is excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A7's hand-computed test | planned | owner ruling 2026-12-07: the spec's answer stands |
| 30 | ICO entry below 32 bits with a missing or short AND mask (list I (e)): libnsbmp leaves the rows transparent, the decoder makes them opaque; the cases are excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A7's hand-computed test | planned | spec Decision 12 |
| 31 | ICO of 1,000 entries on one payload: ico_reference decodes every entry, the decoder drops those past the byte budget of spec section 4; the case is excluded | docs/dforge/plans/2026-12-07-simple-formats.md | A6's hand-computed test | planned | spec Decision 12 |
