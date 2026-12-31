# PDF writer

**Asked:** R45 of the media programme (wave E): pages with text, pictures and vector content, compression, object streams and incremental saves.

**Branch:** `feat/imaging-pdf-write`, on `feat/imaging-pdf-render`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `PdfWriter` writes in order to any stream. `PdfPageWriter` has the calls of a `Canvas`, so a host draws on both in one way.
- D2: it is written from the standard, not ported. PDFium's and qpdf's writers were not needed.
- D3: the same calls give the same bytes, always; no option turns it on. Only encryption uses random numbers, and no date is written that the caller does not give.
- D4: `Append` keeps the bytes of a sound file and writes the changes after them. A damaged file is written anew.
- D5: fonts are always embedded as subsets with whole-number widths, because PDFium cuts fractions off.
- D6: a paint that PDF does not have is drawn as a picture at `PaintResolution`.
- D7: new files are encrypted with AES of 256 bits only. A file that is added to keeps its own encryption, old ones included.
- D8: a reference to an object that is missing is written as null, so that it never leads to a new object. Objects numbered past 8,388,607 are left out of a file that is written anew, because other programs refuse the file with them.

## The API against what will use it

- Searchable scans (R50): `DrawText` with a null paint, tested; PDFium and poppler find the text.
- Ebooks (R77): lines of a `TextBlock`, links to later pages, bookmarks.
- Forms and signatures (R46): need two things that are not here yet, writing to objects of a source page by page, and a place in the file that is filled after the rest is written.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| all PDF tests with the replayed fuzz findings | 44,588 run, 0 failed; each scene is drawn on a canvas and on a page and compared |
| qpdf, poppler and PDFium over the files the tests write | clean, but for files made from damaged sources, where qpdf repeats the source's faults |
| one scene of dashed strokes | PDFium and poppler differ from each other in 2.3 % of the pixels; ours equals PDFium |
| speed | 1,000 pages of 50 lines in 5.7 s, of which shaping the text is 5.2 s; a picture of 12 megapixels in 0.45 s |
| automated security review | three findings (names of resources that grow, an empty owner's password, a column of a cross-reference stream that is too narrow), all fixed |
| fuzz, `pdf-read`, which adds to every input and reads the result | four short campaigns, each stopped at its first finding; three faults are fixed here, the fourth (a page written inside the catalog was lost) by the page operations of `feat/imaging-pdf-edit`, where the clean campaign is still to come |
| NativeAOT, Linux x64 | 334 checks pass in the native binary |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Left out

- PDF/A and tags for screen readers (programme plan).
- Colour glyphs, which are written in one colour; fonts of bitmaps alone; plain colours in CMYK.
- A font's embedding permission and a JPEG's EXIF turn are left to the caller, as the README says.
