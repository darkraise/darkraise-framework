# PDF reader and security

**Asked:** R42 of the media programme (wave E): read a PDF file's objects, pages and encryption, before text extraction and the renderer.

**Branch:** `feat/imaging-pdf`, on `feat/imaging-svg`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: the objects are internal. Only documents, pages, permissions, limits and the password failure are public, so that the renderer and the writer can change them.
- D2: PDFium decides what a damaged file means; where it states pages that are not there, or refuses a file for want of a trailer, the framework reads what there is.
- D3: a cost budget for the structure (256 MiB and four times the file) instead of a limit for each kind of object.
- D4: the tests are in `Darkraise.Tests`, not in the NativeAOT host as planned, whose CI job is near its time limit. The check app covers NativeAOT.
- D5: PDFium's whole set of test files is the corpus (2 MB). The nightly sets of qpdf, veraPDF and pdf.js are left out for now: real files agreed at once, and the owner asked for less verification.
- D6: one fuzz target instead of three; files reach the filters and the ciphers.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| 358 corpus files | pages as PDFium's but for 13 files, 3,746 objects as qpdf's but for the reasons in `cases.json` |
| 22 local documents, 50,952 objects | as qpdf's; page sizes as PDFium's |
| Windows, macOS, Arm, NativeAOT | not run yet; the single CI run at the end |
