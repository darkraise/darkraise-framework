# Any book to EPUB

**Asked:** the conversion of wave G of the media programme: `BookFile.Open` for a book of any format, and `EpubWriter.Write` for an EPUB 3 of it.

**Branch:** `feat/imaging-conversion`, on `feat/imaging-audio-tags`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: a DjVu page is a document of a fixed size: the picture of the page, its text over it without colour, and its links.
- D2: pictures of formats that readers of EPUB need not know become JPEG or PNG under the same path. One that cannot be read stays as it is.
- D3: a file of the same name stays until the new one is whole (`Darkraise.IO.FileReplacement`, shared with the audio tags).
- D4: CSS and layout completion (R75, R76) and pagination with EPUB to PDF (R77) wait until `feat/webview-scripting` is merged, which changed the same folders.

## Checks

| Check | Result (2026-12-28, Linux x64) |
|---|---|
| 199 sample books (141 DjVu, 33 FB2, 22 Kindle, 3 comics) | all converted, texts the same; repeated after the review fixes |
| 6 more: protected, damaged or over a limit | refused, no file left |
| epubcheck 5.4.0 on the outputs, before the review fixes | no errors; 4 `NAV-011` and 1 `PKG-022` warnings |
| unit tests of the documents, audio tags and file replacement, with analysers | 495 run, 0 failed |
| fuzz `book-read`, `djvu-read` since the change | not run; at the end of the wave |
| Windows, macOS, Arm, the NativeAOT app | not run |

## Review

- One independent review: 12 findings, and one of the automated security review; all fixed in `f8fc3a7c74` and `62d1bcdd47`. The worst: a failed conversion deleted the book that was at the path before.
- The sample run after the fixes found that a new path was refused; fixed before the commit, with a test.
