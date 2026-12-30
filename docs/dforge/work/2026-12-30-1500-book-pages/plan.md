# Pages of books

**Asked:** Waves H and I of the media programme, the parts that are left: R75 and R76 (what books need of CSS), R77 (pages, on screen and in pictures) and the second half of R78 (EPUB to PDF).

**Branch:** `feat/imaging-book-pages`, cut from `feat/imaging-join-master`. Not pushed (owner, 2026-12-26).

## Decisions

- D1: the page runtime of the webview is used as it is (`Css`, `Layout`, `Web`). It has floats, counters, `@layer` and generated content by now, so of the 18,500 lines planned most are not needed.
- D2: a document is laid out once, as one tall sheet as wide as a page's text. Lines, pictures and rows that a page's end would cut move down with all after them, and the pages are strips of the sheet. Text is not broken anew, since the pages of a section are given the width of the narrowest. A table's head is not repeated.
- D3: one painter for pictures and PDF (`PagePainter` over `PageSurface`). Text stays text in a PDF, and a JPEG keeps its bytes. Left out: masks, filters other than opacity, scroll bars.
- D4: hyphens are soft hyphens put into the text before the layout, by TeX's patterns. Only patterns under the MIT, a BSD or the all-permissive licence are in the package: 18 languages, 374 KB. Russian, Swedish, Turkish, Croatian and Catalan are under the LPPL alone, Czech, Hungarian and Latvian under the GPL, LGPL or MPL; Bulgarian, Finnish and Romanian name no clear licence.
- D5: the book's `@page` rules count only when they are asked for (`UsesPageRules`): few books mean paper by them.
- D6: any `IBook` can be laid out, so FictionBook, Kindle, comics and DjVu become PDF by the same way.
- D7: `break-*`, `orphans` and `widows` are real properties now, and the webview's report no longer lists them as ignored.

## Left out

Paragraphs from right to left and mixed directions across elements, vertical writing, columns, ruby, subgrid, footnotes, repeated heads of tables, boxes in the margins of a page (`@top-center`), pages with names. A float inside a line of text that is taller than a page is cut wherever the page ends.

## Steps

1. Shaped text and line breaks; hyphenation; `@page`, print media and breaks in CSS; the paginator.
2. The painter; `BookRenderer` and `BookPages`; `BookPdf`.
3. Comparison with Chrome's `printToPDF` over about ten public-domain books; a fuzz target; review.

## Checks

All on Linux x64; Windows (with the moved `TextOutline` in Win32UI, which only compiles so far), macOS and Arm wait for the one CI run at the end.

| Check | Result |
| --- | --- |
| Core tests of `Css`, `Layout`, `Web`, `Documents`, `Pdf` | 5,842 pass |
| Architecture, guards and fuzz target tests | 870 pass |
| Strict build of the core | clean |
| Pages against Chrome 150's print to PDF, 560 by 800 pixels, one line of widows and orphans | 84: 205 of 208 equal, 1342: 364 of 368, 11: 84 of 94, 1661: 277 of 281, 174: 213 of 218, 2701: 580 of 628, 345: 382 of 389, 98: 308 of 311 |
| Whole books as PDF | 98: 412 pages in 3.6 s, 2701: 630 in 3.7 s, Shakespeare: 4,828 in 11.8 s, each with 146 to 187 MB, 13 samples of the IDPF read by poppler without an error |

Known differences from Chrome, on purpose: no empty page after a cover as high as the page, none between two forced breaks, a heading of two lines and a paragraph of three stay whole. In 11 the monospace font is another one; the pages that differ in 2701 move one line at a time.

Reviews: two by machine of the commits (6 findings on limits) and one of the whole module (18 findings, the worst: pictures of backgrounds never drawn, files of large books missing without a word, floated and positioned chapters cut to one page). All are fixed; each wrong result has a test, limits only where one is cheap.

## KFX books (2026-12-30)

KFX books come through the same `IBook`, so they become pages and PDF files too. Found on the way and fixed: one letter of a font that has only pictures of its letters, such as most emoji, stopped a whole conversion to PDF.

| Check | Result |
| --- | --- |
| Core tests of `Documents` | 671 pass |
| Kindle corpus and fuzz target, architecture | 119 pass |
| Five books of three converters (boko, kfx_converter, fb2cng) | open, and are valid as EPUB; the text of "War and Peace" equals its source |

Reviews: one by machine (3 findings on limits) and one of the module (26 findings; the worst: MOBI books and comics whose first name begins with `CONT` no longer opened, and files under 2 MB cost up to 18 s or 1.5 GB). All are fixed. No file of Amazon's without a protection was found, so none is tested.

An hour of fuzzing on `book-pages`, `kindle-read` and ten targets that share code with them (2026-12-30) found one defect: the shadow of a box over many pages was made whole for each page, 780 MB for twenty small pages. It is fixed, and the hour after it was clean. `media-read` stopped once at the target's own limit, which allowed too many packets.
