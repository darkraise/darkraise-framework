# PDF text extraction

**Asked:** R43 of the media programme (wave E): the text of a PDF file's pages with its places, words, lines and blocks in reading order, bookmarks and attachments.

**Branch:** `feat/imaging-pdf-text`, on `feat/imaging-pdf`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the page's text is PDFium's, character by character with its place, so that it has an oracle. Reading order is separate (`GetBlocks`) and is the framework's own; PdfPig's analysis was not ported.
- D2: where PDFium's text is worse, the framework's differs: glyph names of drawn fonts, codes of more than two bytes, texts whose glyphs are missing, forms that show themselves.
- D3: fonts that are not in the file use PDFium's 14 stand-ins, which are in the package (265 kB). Its two Multiple Master fonts cannot be read, so the boxes of other missing fonts are only near.
- D4: Adobe's character maps come packed from PDFium's sources (270 kB) instead of from `cmap-resources`, in the subset PDF names.
- D5: `Content` gives texts, marks and what tells where a text belongs. The renderer extends it.
- D6: fonts whose programs are damaged are repaired before they are read (`FontRepair`), in the PDF module, so that `FontFile` stays strict.
- D7: attachments of page annotations are not listed. No one asked for them.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| PDFium's 358 files | the text, kinds and places of 15,404 characters, 28 bookmarks and 12 attachments as PDFium's, but for 13 files whose pages differ |
| 1,134 files of pdf.js (not committed), 2,324,000 characters | 1,042 files the same; the others are missing fonts' boxes, better text, or damaged files |
| 374 bookmarks and 35 attachments of both sets | as PDFium's but for one bookmark into another file |
| reading order | looked at by hand on a paper of two columns, a book, a law, an article, a form and a page of charts |
| speed | 2.3 million characters of 1,134 files in 5.4 s, blocks included; three to five times PDFium's time |
| independent review | its findings on the API and on limits are fixed: `GetOutline`, `GetAttachments` and `GetBlocks` are methods, since they read |
| NativeAOT, Linux x64 | 331 checks pass |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Afterwards

The renderer's epic made `FontFile` read the damaged fonts of the pdf.js files, and applies a font's matrix to its glyphs. `issue19484_1.pdf` and `_2.pdf` of pdf.js stay refused: the empty password is right, but no key decrypts their contents, as PDFium and qpdf find too.
