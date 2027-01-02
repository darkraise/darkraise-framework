# Imaging: .NET 11, full review, right-to-left and vertical pages, speed

**Start:** a new session in `../darkraise-framework-imaging` on local `master` (`33176f8eeb`). It first saves this plan in `docs/dforge/plans/`.
**Order:** .NET 11 first, because speed must be measured on the final runtime. The review comes before new code, and speed comes last. Each part is one branch, merged into local `master` when green.
**Every part:** tests run locally on Linux, then one CI run at the end for Linux and Windows. Nobody waits for macOS. You approve each push of `master`.

## Part 1: .NET 11
- `feat/net11` is built and passed its Linux checks on 2026-12-26, but `master` is about 1,400 commits ahead. Merge `master` in and fix the 5 conflicts and every newer `net10.0` reference.
- **You first:** install SDK 11.0.101 or newer beside SDK 10 on this machine. Without it, every framework worktree stops building once it takes the merge.
- **Still untested on 11:** Windows, macOS, Arm, fuzzing, database and corpus tests, scene budgets, benchmarks.
- EF Core stays on 10 until Oracle ships a stable MySQL provider. Packages become `net11.0` only, so the modder, doment and the other apps must move too.

## Part 2: comprehensive review
- **Scope:** image codecs and engine, vector canvas, SVG, fonts and shaping, PDF, documents, archives, text recognition, audio, video, transcoding, and the Windows half.
- **Looks for:** wrong output, hostile files that pass the limits, leaks, threading and cancellation faults, API inconsistencies before a release, missing licence notices, and documents that no longer match the code.
- **Method:** one reviewer per module, with every finding reported and graded. A finding counts once a failing test or a measurement proves it, then it is fixed. A second round covers only modules with serious findings.
- **Known items to include:** two macOS-only test failures, the `figure-read` nightly fuzz job, splitting the Windows core tests (17 of 20 minutes), and KFX, which has no real Amazon sample.

## Part 3: right-to-left, then vertical pages
- **Today:** CSS has no `direction` or `writing-mode`, "start" always means left, and every paragraph is laid out left to right. The shaping engine already handles both directions and vertical glyphs.
- **Right-to-left:** `dir`, `direction`, `unicode-bidi`, logical margins, and mixed text across elements; then lists, tables, flex, grid, page order, links and PDF text.
- **Vertical:** `writing-mode` and `text-orientation` for blocks, text, lists and pictures. Flex, grid and tables stay horizontal and are reported. Columns are left out. Ruby and justified Chinese and Japanese text were added on 2027-01-01.
- **Proof:** page comparisons with Chrome on free Arabic, Hebrew, Japanese and Chinese books, copying text out of the PDF, and fuzzing. Existing left-to-right pages must not change by a pixel.
- **Risk:** web pages use the same layout engine, and `feat/webview-browser` is changing it now. Agree with that session who merges first.

## Part 4: speed
- Measure everything again on .NET 11, then work from the largest gap down. Output stays the same, or its quality is measured again.
- **Video encoding:** HEVC is about 30 times slower than x265 and H.264 3 to 5 times slower than x264; AV1 manages 0.6 to 2.5 pictures a second at 1080p. Encode several pictures at once first. Goal: HEVC at least 4 times faster.
- **Images:** JPEG XL lossy decoding is 4.6 times native, one-bit TIFF 4.4 and TIFF LZW 2.6. Goal: at most 2.
- **PDF:** pages take 2 times PDFium's time in the median, but some with small text or JBIG2 up to 13. Goal: at most 3 for ordinary pages.

## Owner's decisions (2026-12-31)

1. .NET 11: install SDK 11.0.101 beside SDK 10 for the whole machine and merge `feat/net11` into local `master` when it is green. The other apps move before they take a newer framework; doment and darkcloud pin SDK 10 in their own `global.json`.
2. CI: one run per part, four in total, on Linux and Windows.
3. Speed: images and PDF first, then video encoding.
4. Right-to-left pages start from today's `master`; `feat/webview-browser` resolves the conflicts when it merges.

## Log

- 2026-12-31: part 1 started. `master` (`33176f8eeb`) merged into `feat/net11`; the SDK is a private copy until the merge, so that no other session's build changes before it.
- 2026-12-31: part 1 on Linux with SDK 11.0.101: the solution builds in Release without a warning, and so do the four tool projects outside it. New analyser findings: a rune appended as a string (six places) and a report of the Remote sample without a token. Two checks that .NET 11 dropped are back, both found by tests that `master` had gained: a P-521 coordinate past the field's prime (the platform reduces it now, so one host key would have many blobs), and a figure round without its `views`. The core suites pass in 14 parts and the tool tests that build nothing pass; five tests timed out while the host was out of memory and pass alone. The Win32UI and editor suites stop on Linux at the missing Windows libraries, as before.
- 2026-12-31: part 2, first round: nine reviewers, 118 findings (16 high, 36 medium, 66 low), most proved by a small program. Not read yet: camera raw, the `.dfp` reader and writer, develop, the entropy, transform and search code of the video and AV1 codecs, and the font formats beyond TrueType.
- 2027-01-01: part 2, second round over what the first had not read, and over its fixes: 80 findings; one waits for the owner, the others are fixed. Three reviewers then read the diff of the second round and found 14 defects that it had brought in, all fixed; no further round. The strict build of the solution is clean and all 16 parts of the core suites pass at `5a99e3abf0`, and so do the tool tests, but for the fuzz campaigns of PNG and JPEG.
- 2027-01-01: for a fuzz campaign on the dev host, let one `sharpfuzz` run at a time with 5 GB (it takes 10 s). Under 1.5 GB it says that the library is "not a valid .NET assembly", and several at once pass the ten minutes that `tools/fuzz/run.py` gives them.
- Seen and left: saving `known_hosts` sets the file's mode and probably fails where a mounted share refuses it (`KnownHostsFileStorage`, Remote module). `NcxWriter` writes no `navList`. `SetCover` and `RemoveCover` leave pages that name the old picture. KFX has no real sample. A full composite of a large picture with an effect of 1,000 pixels takes a minute or more.
- 2027-01-01: part 2 fuzzed on the final code: an hour each for PNG, JPEG, `.dfp` and books, three minutes for 69 other targets. It found two things that part 1 had missed, both fixed: .NET 11 refuses base64 whose last letter has spare bits, which some books and models have, and has new exceptions for zip entries that say to be encrypted. It also tests the checksum of zip entries; that stays. The nightly runs the full hours of the other targets.
- 2027-01-01: part 2 is green on Linux and Windows (`54fd529778`; push run 53051169964, dispatch 53051170686). It took three pushes: the Windows run found that no existing file could be saved over there, because .NET gives a file made with an access list no name (`FileStream.Name` is `[Unknown]`), and four tests did not hold on a slow runner. Code for Windows alone cannot be proved on the dev host, so start its run early.
- 2027-01-02: part 3 is done: right-to-left pages, vertical pages, ruby and justified Chinese and Japanese text. Green on Linux and Windows at `d7e0ace41b` (push run 53171630438, whose JIT job passed on a rerun; dispatch 53171630963). Fuzzed for an hour each on that code: web layout and book pages, no finding. The first hour of web layout had found a page of nested flex boxes that took 867 MB; an item now remembers its last 16 measures, and the page takes 72 MB.
- 2027-01-02: part 4 started: every image format measured against its native library on .NET 11.
