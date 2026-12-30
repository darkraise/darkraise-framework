# Archives and comics

**Asked:** R73 of the media programme, wave F: ZIP, RAR 4 and 5, 7z and tar read under limits; comic archives with `ComicInfo.xml` and page order.

**Branch:** `feat/imaging-archives`, on `feat/imaging-epub`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: read only. Passwords for 7z only; encrypted ZIP and RAR are refused.
- D2: RAR is ported from libarchive (BSD). UnRAR's licence forbids its use for this, and SharpCompress's RAR code comes from it, so neither was looked at. Solid RAR 4, which libarchive refuses, is own work.
- D3: BZip2, Deflate64, LZMA and AES are own work from their descriptions; PPMd and the filters come from the LZMA SDK (public domain).
- D4: one fuzz target, `archive-read`, instead of one a decoder (owner, 2026-12-26: less time in verification). Its seeds hold every method, and header checksums are not compared there.
- D5: refused as rare: RAR before 2.9, RAR 7's packing, Zstandard in 7z and ZIP, PPMd and XZ in ZIP, PKZIP's old methods.
- D6: `IBook` has `IsRightToLeft`; comics become EPUBs through `EpubWriter.Write(IBook, …)`.

## Checks

| Check | Result (2026-12-27, Linux x64) |
|---|---|
| 279 archives of libarchive and SharpCompress against bsdtar, 7-Zip and unar | same names, lengths and MD5s in 272; 7 differ for a reason in `cases.json` |
| unit tests of archives, comics and books, with analysers | 262 run, 0 failed |
| guards, registers and fuzz replays | 43,672 run, 0 failed |
| three comics (ZIP, 7z, tar) as EPUB, epubcheck 5.4.0 | warnings about spaces in names only |
| ClamAV on the corpus | 303 files, none infected |
| 75 MB against 7-Zip | LZMA2 0.89 s to 0.50; PPMd 10.9 to 6.9; BZip2 1.5 to 1.2 |
| `archive-read` fuzzed 20 minutes twice after the review's fixes | no findings |
| Windows, macOS, Arm | not run yet; the single CI run at the end |

## Review

Two automated reviews of the commits: work without a bound in hostile archives (many small files over one solid block, x86 filters, PPMd models over the limit) and names that repeat. Fixed in `9555beddf8`, `4cf61907ef` and `e135127421`.
