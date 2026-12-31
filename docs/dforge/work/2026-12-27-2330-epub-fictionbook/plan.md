# EPUB and FictionBook

**Asked:** R69 (EPUB polish and validation) and R71 (FictionBook read and write) of the media programme, wave F.

**Branch:** `feat/imaging-epub`, on `feat/imaging-pdf-edit`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the validator uses epubcheck 5.4.0's message numbers, and its own test books are the corpus. No full RELAX NG content models (programme plan, question 23).
- D2: `IBook` is what a converter takes. `EpubWriter.Write(IBook, …)` makes an EPUB 3 of any format, which is also the way for R78.
- D3: a FictionBook that is not well-formed XML is mended and `IsRepaired` says so; it is not refused.
- D4: what the format cannot hold (lists, sounds, scripts, styles, inline drawings) is written as text or left out. `src/Darkraise/Documents/README.md` lists it.
- D5: the fuzz target `book-read` is strict: the EPUB made from any input has no error in its package or text, and the FB2 made from it is well formed.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| EPUB and FictionBook tests, with analysers | 232 run, 0 failed |
| epubcheck's scenarios | 916 of 922 agree; the 6 others are recorded in `cases.json` |
| 12 FB2 samples and 7 Project Gutenberg books, converted both ways | no schema error, no validator error; no text lost, list numbers added in one |
| epubcheck 5.4.0 on 38 converted books | no error or warning; run before the last changes to the converter |
| fuzz `book-read` | first run: one finding (a damaged ZIP entry), fixed and kept as a repro; result of the next run: handoff |
| automated security reviews | six findings on hostile books, all fixed |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Left out

- FictionBook: roles of contributors other than author, translator and maker of the file; the day of publication. A place in a series that is no whole number is written as it is, against the schema.
- The converted books stay in the scratch folder: the samples are GPL.
