# PDF renderer

**Asked:** R44 of the media programme (wave E): the pages of a PDF file drawn as PDFium draws them, on any system.

**Branch:** `feat/imaging-pdf-render`, on `feat/imaging-pdf-text`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `PdfPage.Render` gives a `PixelBuffer` or draws on a `Canvas`. `ContentReader` lists what a page draws, and `PageRenderer` draws the list, so text extraction and drawing read a page in one way.
- D2: PDFium's rules for pixels are kept (thin lines, filled rectangles, stretched pictures, clips); its rasterizer is not ported, the canvas's is used.
- D3: where PDFium is wrong and the standard is clear, the standard wins. Each such page has an approved picture and a reason in `pages.json`.
- D4: fonts that are not in the file use the 14 stand-ins only, never the system's. Chinese, Japanese and Korean text without its font shows nothing.
- D5: a form field or free text without an appearance shows nothing. Making appearances belongs to forms (R46).
- D6: one budget (`PdfLimits.MaxDrawingWork`) counts everything a page makes the renderer do.
- D7: overprinting is not simulated, and glyphs are not hinted.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| PDFium's files, 593 pages (committed) | 539 within 0.5 % of its picture, 54 within 0.5 % of an approved one with a reason |
| 1,105 first pages of pdf.js's files (not committed) | 517 equal, 1,011 within 0.5 %, 1,077 within 5 %; the rest are missing fonts, form fields and PDFium's own errors |
| speed at 144 dots per inch, 201 of those pages | 2.0 times PDFium's time in the median and in total; JBIG2 with refinement and some pages of small texts up to 13 times (10 to 50 ms) |
| automated security review | seven ways to hang, crash or overspend, all fixed |
| fuzz, `pdf-draw` | 2.0 million inputs found one overspending page, fixed; 4.7 million more over the fixes found nothing |
| NativeAOT, Linux x64 | 333 checks are registered and pass under the JIT; the native build has not been run since |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Left out

- Drawing with the system's fonts; a caller's choice of layers; a benchmark row beside PDFium (`tools/benchmarks`); PDFium's `pdfium_tests` and pdf.js's files as a nightly corpus.
- The filter `BrotliDecode`, which is not in the standard yet.
