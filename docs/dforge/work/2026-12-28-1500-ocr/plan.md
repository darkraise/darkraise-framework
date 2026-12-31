# Text recognition and searchable PDF

**Asked:** the OCR of wave I of the media programme: text of pictures with Tesseract's models (R47 to R49), and searchable PDF files of scans (R50).

**Branch:** `feat/imaging-ocr`, on `feat/imaging-conversion`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Darkraise.Ocr` runs the LSTM models of Tesseract 4 and 5, ported from 5.5.0. The old character classifier is left out. Models are not in the package.
- D2: how a page is cut into lines is the module's own design, not Tesseract's: rows and gutters of white space, tables, titles, light text, pages on their side and tilted lines.
- D3: a line is read exactly as Tesseract does; a page is not, and is measured by its error rate.
- D4: hidden text needs no font of the host: one glyph for every character, as in Tesseract's own PDF files, but with an outline, without which PDFium gives characters no height.
- D5: lines within two degrees of level are written level, because poppler tears tilted words apart.
- Not done: vertical Japanese, handwriting, formulas.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 395 lines in seven languages, against Tesseract 5.5.0 | equal; the 171 English ones repeated after the review fixes |
| 154 rendered pages, error rate of characters | 0.89 % and 2.73 % (two sets), Tesseract 11.32 % and 16.18 %; the same after the review fixes |
| real scans | none tested: every page was drawn by a browser |
| searchable PDF of 10 pages in five languages | PDFium finds every word; poppler too, but for pages tilted 3 degrees (81 % of the words whole) |
| unit tests, with analysers | OCR 37, scans 21, none failed |
| fuzz `ocr-read` | clean at `54120f6c94`: 25 minutes, 68,901 runs, no finding |
| Windows, macOS, Arm, the NativeAOT app | not run |

## Review

- Automated security reviews: six findings, fixed in `19e1bb655b`.
- One independent review: 12 findings, all fixed in `ae805c3af9` or, for the limit of specks, documented. The worst: a short line under a title was taken for its accents and lost.
- Fuzzing found one defect: a word's place outside the picture on a tilted page.
