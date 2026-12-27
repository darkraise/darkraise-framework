# DjVu documents

**Asked:** the DjVu part of wave G of the media programme: pages, text, links and contents, read only.

**Branch:** `feat/imaging-djvu`, on `feat/imaging-kindle`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: after djvu-rs 0.43.0 (MIT) and the DjVu 3 specification. DjVuLibre (GPL) was not looked at; its programs are the oracle.
- D2: a full-size page equals DjVuLibre's, byte for byte. A page is drawn where `ddjvu` refuses it (a mask of another size than the page, a mask with a ground and no colours), and shapes that hang below the page are drawn.
- D3: fax masks in stripes and thumbnails are not read.
- D4: limits hold for all parts of a page together: 16 MiB of notes, 2^20 pieces of a text, 2^20 letters of comments in a mask, 2^17 parts, and pictures and masks of at most four times the page.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| own samples against DjVuLibre | equal, but for the four differences of D2 |
| 19 pages of ten real scans against DjVuLibre | equal, text too |
| unit tests, with analysers | 46 run, 0 failed |
| corpus, fuzz replay, vector and native-check registry tests | 43,322 run, 0 failed |
| fuzz `djvu-read` at `fc966508b1` | one finding after 817 s and 1.6 million runs, fixed in `da5c009ec8` |
| fuzz `djvu-read` at `da5c009ec8` | clean, 1,735,865 runs in 1,200 s |
| Windows, macOS, Arm, the NativeAOT app with 343 checks | not run yet |

## Review

One independent and one automated review of `e5792dd69b`: 15 findings, fixed in `fc966508b1`. Not tested by a file of its own: the limit on the comments of a mask, and stopping in the middle of a page.
