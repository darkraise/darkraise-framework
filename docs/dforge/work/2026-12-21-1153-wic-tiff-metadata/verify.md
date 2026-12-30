# Verification: WIC TIFF metadata through the portable module

**Plan:** docs/dforge/work/2026-12-21-1153-wic-tiff-metadata/plan.md · **Branch:** feat/win32ui-windows-test-fixes · **Head:** 02a381e6c · **Date:** 2026-12-22

The diff under review is `433edcc5d..02a381e6c`. The last commit, 02a381e6c, changes only the plan, so the code is the same as 0d4de5727, which both CI runs below tested.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | "WicTiffCodec reads EXIF/XMP/IPTC with core's MetadataReader" | done and checked | `WicTiffMetadataReadTests` passes on the dev host (part of a 38-test run that passed, together with item 2's class). In Windows run 50890179223, `WicEncodeCodecTests.Metadata_IsWrittenAndOrientationReplaced(tiff)` and `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, StripAll)` pass by name (`evidence/windows-run-50890179223.txt`). |
| 2 | "and after the WIC pixel encode writes them with MetadataWriter (entry by entry, since the TIFF image directory doubles as EXIF IFD0)" | done and checked | `TiffMetadataEmbedderTests` passes on the dev host (18 tests, in the same 38-test run). `tools/test.sh --project core "FullyQualifiedName~TiffRewriteTests\|…"` → 17 passed. On Windows, the six `Tiff_WithMetadata_RoundTripsBitExactly` cases pass (8 and 16 bits; none, LZW and Zip compression). Pillow 12.3.0 decodes four embedded files to the source's pixels, with FillOrder, DNGVersion and ImageSourceData left out (`evidence/pillow-check.txt`). |
| 3 | "Works on every Windows build": the four TIFF metadata tests of the Win32UI suite pass on the hosted Windows runners | done and checked | In run 50890179223 (`windows=true` on `windows-latest`, at 0d4de57), the four tests pass by name: `WicEncodeCodecTests.Metadata_IsWrittenAndOrientationReplaced(tiff)`, `CodecArchitectureAcceptanceTests.a14_…(tiff)`, `MetadataPreserveTests.Export_ToADifferentContainer_StillPreserves` and `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, Preserve)`. `win32ui.trx` has 17,222 passed, 6 not executed and no failed result. Only the `windows-latest` image was run. The plan put desktop Windows builds out of scope, since no runner has one. |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Build | `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Debug -m:2 -nodeReuse:false` | pass: 0 warnings, 0 errors | 47 s |
| Warnings | `tools/warnings.sh win32ui src/Darkraise.Win32UI/Imaging` | pass: total 0 | 91 s |
| Ratchet held (gate 12) | `python3 tools/gates/ratchet_held.py --base master` | pass: held (base 116f598) | 0 s |
| Push run (gates 15 and 16) | push run 50890143538 on 0d4de57 | pass on its second attempt. The first attempt lost `data-sample` (the SQL Server 2025 container crashed at start), `data-aot (sqlserver-2025)` (hit its 12-minute limit) and `serving-memory` (`EncoderTableTests` row `avif-q0-49-s9`). All three passed on rerun with no change. | read |
| Windows dispatch | run 50890179223 on 0d4de57 (`windows=true`) | **fail, outside this work.** The `windows` job failed on one core test, `DataAotTestAppAcceptanceTests.A3_an_announcement_with_problems_fails_with_every_problem_and_still_runs_every_usable_server`: an empty test body took 0.82 s against the test's 300 ms limit. `portable / data-selection` was cancelled at its 12-minute limit. Neither is on the plan's list of known failures. Neither was rerun at the base on Windows, but the diff changes no file under `Data`. A3 passed in baseline run 50723171732, and all 31 `DataAotTestAppAcceptanceTests` pass here at HEAD. `data-selection` passed in the push run. | read |

## UI

The plan has no `UI` acceptance line.

**Demo list for the owner:** none.

## Review

The reviewer was `dforge:judge-opus` (the plan panel did not use the `risk` lens). It read the whole 1,374-line diff against the plan and found every asked item delivered and D1 to D3 followed, including the Log's recorded departures. A separate `dforge:judge-opus` judge confirmed both findings at Low and refuted none. It also checked the two areas the reviewer had left open and found no defect: LONG8 entries are swapped in 8-byte units both ways, and a rewrite that outgrows its reserved size is still correct because the `MemoryStream` grows. No Blocker, High or Medium finding, so nothing was fixed.

**Low, listed and not fixed:**

- F1 `src/Darkraise.Win32UI/Imaging/Codecs/TiffMetadataEmbedder.cs:91`: `output.ToArray()` copies the rewrite's whole buffer. A TIFF export that carries metadata therefore briefly holds three copies of the encoded file: WIC's array, the stream's buffer and the copy. That is about 1.2 GB peak for an 8000×6000 16-bit RGBA uncompressed file. The result is correct.
- F2 `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/TiffMetadataEmbedderTests.cs:138`: the code follows the Log's wider byte-order rule, but no test pins the extra tags (OECF, SpatialFrequencyResponse, DeviceSettingDescription, SourceExposureTimesOfCompositeImage, GPS text starting `UNICODE\0`) or the IFD8 type. A later edit could drop one without any test failing.

## Not in scope, noticed

- `ClipTimeline`, from the earlier Win32UI work on this branch, has no demo entry, which the project's rule asks of every new control.
- TIFF exports have no warning channel, a limit the plan records in D3. An EXIF block that does not parse, or a rewrite that fails, gives a pixel-only file with no `ExportResult` warning, and `ExportService.WarnUnreadable`'s "written as stored" is untrue for TIFF.
- Chance failures in these runs: A3's 300 ms limit on a stalled Windows runner, `EncoderTableTests` row `avif-q0-49-s9` (19.477 against 19.25 working bytes per pixel), the SQL Server 2025 container crashing at start, and jobs cut off at the 12-minute limit.

## Next

1. **Recommended:** Accept the Windows dispatch's two failures as outside this work and close the plan. The report cannot close it while a gate reads fail · `Close /root/repositories/darkraise-framework-imaging/docs/dforge/work/2026-12-21-1153-wic-tiff-metadata/plan.md: the Windows dispatch's A3 timing failure and data-selection cut are accepted as outside this work.`
2. Rerun only the failed jobs of the Windows dispatch, for a fully green run at 0d4de57 (about an hour) · `gh run rerun 50890179223 --failed`
3. Add the missing `ClipTimeline` demo entry, which the project's rule requires · `/demo-entry ClipTimeline`
