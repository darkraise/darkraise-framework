# Kindle books

**Asked:** R70 of the media programme, wave G: MOBI, KF8 and PalmDOC as books, without DRM.

**Branch:** `feat/imaging-kindle`, on `feat/imaging-archives`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: after foliate-js (MIT). libmobi (LGPL) and KindleUnpack (GPL) were not looked at; `mobitool` is an oracle, as a program only.
- D2: read only. Copy protection, Topaz, print replicas and KFX are refused by name. KFX is open: there are two or three public samples, so it comes last or stays a stated limit.
- D3: a file with two books gives the KF8 one, and the old one where that is damaged.
- D4: the HTML 3 of old books is made valid XHTML; a place that a link names gets an `id`.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| text of three Gutenberg books in both formats against their EPUBs | equal, but for small capitals one MOBI writes as capitals |
| 20 real and own books as EPUB, epubcheck 5.4.0 | no errors; one dictionary has 13,587 pages, more files than our validator allows |
| own small books read by `mobitool` | the same parts |
| unit, corpus, guard and register tests, with analysers | 44,043 run, 0 failed |
| `kindle-read` fuzzed 20 minutes at `eb6f8587fb` | 5,970,842 runs, no findings |
| Windows, macOS, Arm, the NativeAOT app with 340 checks | not run yet |

## Review

One automated review, five findings, all fixed in `3c7d08e17d`: overlapping parts of the text, many entries that share one long name, entries without numbers, attributes repeated around each block, and a pattern that took quadratic time.
