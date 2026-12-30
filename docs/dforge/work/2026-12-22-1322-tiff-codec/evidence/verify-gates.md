# Verify gates, 2026-12-23

On `d7f2ff3`, base `9157dfb4a`, on the dev host under the memory cap. Logs: `/var/tmp/claude/claude-0/s/769989667790/scratchpad/gates/`.

| Gate | Command | Result | Time |
|---|---|---|---|
| Quickest check (handoff 12) | `tests/Darkraise.Tests/bin/Debug/net10.0/Darkraise.Tests --filter "FullyQualifiedName~Codecs.Tiff\|…\|FullyQualifiedName~TiffDecodeTargetTests"` | 1,765 passed, 2 skipped, 0 failed | 43 s |
| The same with `PortedFileHeader`, `CodecDocumentation` and `ConvertingSink`, TRX kept | `… --report-trx` (`<scratch>/gates/trx/tiff.trx`) | 1,830 passed, 2 skipped (`CcittFaxTargetTests` and `TiffDecodeTargetTests` one Release-only bound each), 0 failed. Per class: TiffCorpusTests 374, TiffIdentifyTests 394, TiffMetadataTests 364, TiffDecodeTargetTests 352, EncodeConformanceTests 62 (the `tiff-encode` rows among them), TiffEncodeTests 55, TiffMappingTests 54, CcittFaxTargetTests 30, TiffLimitsTests 27, CodecDocumentationTests 25, ColorConvertingSinkTests 20, ServingTargetTests 18, PortedFileHeaderTests 13, TiffFrameTests 8, ConvertingSinkTests 7, SystemCodecExportTests 7, TiffLabTests 5, TiffRegionTests 5, TiffCorpusFloorTests 4, TiffFaxTests 3, TiffNoticesTests 2, ReadmeTiffTests 1 | 36 s |
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD && echo "contains master"` | fail: `master` (`93113d775`, the SQLite storage merge, 50 commits) moved after `9157dfb4a`. `git merge-tree --write-tree master HEAD` merges without a conflict (tree `ca8ae3338`); ten files changed on both sides, among them `ci.yml`, `register.json`, `FuzzTargets.cs` and the two closed fuzz lists, where master adds `data-sqlite-file` and `data-sqlite-journal`; master adds no AOT check, so the pinned 229 holds | 0 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt && echo "no new project"` | pass: `no new project` | 0 s |
| 3 Conformance pending marks | `python3 tools/gates/conformance_pending.py` | pass: `conformance pending: none (ico, tiff, tiff-full)` | 0.3 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass: `ratchet: held (base 9157dfb)`, no `ruled:` or `note:` line | 0.6 s |
| Warnings | `tools/warnings.sh core src/Darkraise/Imaging/Codecs/Tiff src/Darkraise/IO/Compression` | pass: `total: 0` | 45 s |
| Local fuzzing, `tiff-decode` | `tools/fuzz/run.py --target tiff-decode --minutes 1 …` (seeds `conformance/tiff/cases`, `fuzz/tiff-decode/seeds`) | pass: exit 0, no finding | 72 s |
| Local fuzzing, `ccitt-fax` | `tools/fuzz/run.py --target ccitt-fax --minutes 1 …` (seeds `fuzz/ccitt-fax/seeds`) | fail: exit 1 after 885 runs, one `overcap` finding (below) | 16 s |
| NativeAOT publish | `dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o <scratch>/aot-out -m:2 --disable-build-servers` | pass: exit 0, no trim or AOT warning | 141 s |
| NativeAOT run | `<scratch>/aot-out/darkraise-aot --expect v128 --minimum-expected-checks 229 --results <scratch>/gates/aot/aot.trx` | pass: `229 passed, 0 failed`, the three `Imaging/Codecs/Tiff` checks and `IO/Containers TIFF IFD reads back` among them | 23 s |

## After the fixes, on `fff9dcb`

The review's four Medium fixes (`e11da88`, `6846dec`, `b2c84e8`, `fff9dcb`) reach the warnings folders, the NativeAOT
app's JPEG strip check and both fuzz targets, so those gates ran again. Logs: `<scratch>/gates/after-fixes/`.

| Gate | Result | Time |
|---|---|---|
| Tests before the fixes, the new rows built (`red-run.log`) | the 7 expected failures: `An_APPn_after_a_fill_or_stray_byte_leaves_a_JPEG_page_s_samples_as_stored` ×4, `The_widest_two_dimensional_line_passes_within_budget` ×2, `FuzzReplayTests` on `ccitt-fax/repros/overcap-d13505878f11`; 34,447 passed | 11 min |
| Tests after the fixes (`green-run.log`): the TIFF classes of the quickest check, `PortedFileHeader`, `CodecDocumentation`, `ConvertingSink` and the 285 replay rows of `ccitt-fax`, `tiff-decode` and `serving` | 2,122 passed, 2 skipped, 0 failed | 42 s |
| The cap test against a mutant without the cap (`mutant-run-2.log`), then the real code (`cap-run.log`) | the mutant fails, "No exception was thrown" (the 1040x1040 tile decodes); `TiffLimitsTests` 28 passed | 6 s |
| A simulated `take` (`simulate-take.log`): both corpora replaced by hash-named units of the local campaigns (3,993,929 and 7,080,553 bytes) | with a ledger line 1,300 passed (the corpus tests, `FuzzStoreTests`, the units' replay rows); without one, the old rule, `Corpus_is_the_small_conformance_cases` and the `Seeds_are_the_cases_first_segments` rows fail; both stores restored from git | 2 min |
| Core.Tests host: `darkraise-core-tests --filter CcittFax --filter ImagePreviewProvider --filter AssetClassification` | 76 passed: CcittFaxTests 14, CcittFaxTableTests 2, ImagePreviewProviderTests 17 (`CreatePreview_LabTiff_IsConvertedToSRgb` among them), AssetClassificationTests 43 | 0.4 s |
| Warnings | `total: 0` | 76 s |
| NativeAOT publish and run | publish exit 0; `229 passed, 0 failed` | 172 s + 34 s |
| Local fuzzing, from a `darkraise-fuzz` publish made after the commit | `tiff-decode`: exit 0, 190,121 runs in 60 s, no finding; `ccitt-fax`: exit 0, 9,935 runs in 61 s, no finding | 73 s, 70 s |
| Gates 1, 2, 3 and 12 | 1 fails as before (`master` 50 commits ahead, `git merge-tree` exit 0: no conflict); 2 `no new project`; 3 `conformance pending: none (ico, tiff, tiff-full)`; 12 `ratchet: held (base 9157dfb)` | 1 s |

## The `ccitt-fax` finding

- Input: 66 bytes, SHA-256 `d13505878f111842bdb1ad58726bc4663c24ccef8d2c34f328d954a5384abf00`, base64
  `/z4UwKQUX0GEqDDTSww0EEraT7ESB4bOMc6Au0oTl8nIxnejERyH5FwPDBsDwy2Eo5oDINJPDdNqGxlb1J7SOmwr`.
- Verdict: `IdentifyBudget 1048584 > 1048576 bytes; BufferBudget 1048584 > 1048576 bytes`.
- Selector `0xFF`: Group 4, two strips, width `Widths[31]` = 65,535.
- Root cause: the target's budget, not the decoder. `CcittFaxDecoder` sizes each run array as libtiff's
  `Fax3SetupState` sizes `nruns` (`TIFFroundup_32(rowpixels + 1, 32)`, doubled for a two-dimensional coding), plus the
  one run `_TIFFFax3fillruns` may append: at 65,535 that is 131,073 entries of 4 bytes, two arrays, 1,048,584 bytes
  (libtiff allocates `2 * nruns` entries, 1,048,576 bytes). `CcittFaxTarget`'s remark sizes the widest line's arrays as
  "two of 65,569 entries of 4 bytes", leaving out the doubling, and sets `IdentifyBudget` and `BufferBudget` to 1 MiB,
  which every Group 3 2D or Group 4 input at width 65,535 passes by 8 bytes. The largest single request, 524,292 bytes,
  is within `MaxRequest`.
- Fixed in `b2c84e8`, after the review had answered and the judge confirmed this root cause (G1): `IdentifyBudget`
  and `BufferBudget` 1,048,584 bytes, the remark's figures corrected, the theory
  `The_widest_two_dimensional_line_passes_within_budget` for Group 3 2D and Group 4, and the input committed as
  `fuzz/ccitt-fax/repros/overcap-d13505878f11` for `FuzzReplayTests`.
