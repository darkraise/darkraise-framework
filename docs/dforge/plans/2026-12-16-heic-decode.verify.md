# Verification: HEIC decode

**Plan:** `docs/dforge/plans/2026-12-16-heic-decode.md` · **Head:** `705f692a8` (reviewed at `e4e746d9f`; fixes after it: see Review) · **Date:** 2026-12-18

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | selector: length size and picture count | D15 gives `fuzz.hevc-stream` "a selector byte for depth and size", but the HEVC decoder takes no depth or size setting: what a run can vary beyond the units is the NAL length's size (hvcC's 1, 2 or 4 bytes) and how many pictures one decoder decodes | a bit-depth or picture-size limit per run, which the limits already fix | asked 6, phase 9, `HevcStreamTarget.cs`, the fuzz README | change `HevcStreamTarget`'s selector and re-run its campaign |
| 2 | defer the public-sample nightly set | D13 and decision 4 promise a nightly-only generated set of public HEIC samples (Nokia's conformance files, libheif's examples) until the owner's device files exist, and the build made none: making it needs third-party files whose licences must be read and pinned, and a ruling-by-ruling triage of where libheif decodes them otherwise (33 of the 45 generated cases already carry such a `difference`), more than a Verify fix | building it now in Verify | asked 1-4 (no file from a real-world writer is checked at any gate), D13, decision 4; gap row D4 below | a follow-up epic: pin the public files by SHA-256 with their licences, a `--materialize` generator like `hevc_jctvc_generate.py`, libheif facts as the oracle, a nightly corpus leg |

Checked against the diff: `HevcStreamTarget.cs:99-100` reads `selector % 3` as the length size and `(selector / 3) % 2` as the picture mode; `tests/assets/verification/conformance/` holds `hevc`, `hevc-jctvc` and `heic` only, and `register.json` names no public-sample set.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | Decode HEVC intra frames for Main, Main 10 and Main Still Picture | done and checked | Release test line below (commit and nightly corpora): `HevcConformance*Tests` (every commit `hevc` case to its hash SEI and HM's output MD5s), `HevcConformanceJctvcTests` (140 JCT-VC streams, 413 pictures), `HevcCorpusFloorTests`, `HevcScopeTests`, `HeicCorpusFloorTests` pass. Profiles are decoded by tool (D2): every `hevc` case is one Main or Main 10 intra picture, the whole of what Main Still Picture allows, though no stream is labelled `profile_idc` 3. Decision 2's measurement (Log): 1.05 of libheif with libde265's time on a 4032x3024 grid of 48 tiles |
| 2 | Alpha | done and checked | `HeicPlaneTests` and `HeicCompositionTests` alpha rows (coded, grid, 4:0:0, limited range, `prem`) in the test line |
| 3 | Grids | done and checked | `HeicGridTests` (libheif's assembled planes, partial last tiles, reversed `dimg`, `iden`), `HeicRegionTests` (a region decodes only the tiles it touches) |
| 4 | Depth | done and checked | `HeicAuxiliaryTests` (kind, URN, orientation, `DepthRepresentation`, Apple's URN as `Other`; each image decoded unscaled to the oracle's plane), now with a 10-bit depth map (`depth-10bit`, the `Gray16` path) added in Verify. Delivered cropped by the auxiliary's own `clap` (AVIF C6), where D8 said reported only: recorded in the Log, docs corrected |
| 5 | Untrusted input: caps before allocation, cancellation per row or CTU, documented failure types | done and checked | `HevcMalformedTests`, `HeicMalformedTests`, `HeicLimitsTests`, `HeicCancellationTests` pass; gate 7 was red in review (an uncapped NAL unit list, an uncapped depth model, a tile walk without a token check) and green after the fixes the judge confirmed, each with a test that fails on the old code |
| 6 | A fuzz target | not verified | `heic-decode` and `hevc-stream` are registered with seeds; their replay rows and peak-input tests pass (Release: 1.3 s and 0.74 s, under the 4 s bound). The 61-minute campaigns and their ledger lines (gate 4) run only in a nightly; owner: push the branch, dispatch `nightly.yml` on it, then `tools/fuzz/run.py take` and `python3 tools/gates/fuzz_floor.py` |
| 7 | Bit-exact against the reference decoder on a public conformance corpus, vectors and expected outputs ported | done and checked | `HevcVectorTests` family (transform, dequant, intra, CABAC, binarization, deblocking, SAO: HM-18.0's own functions, at three SIMD widths), `HevcSyntaxTraceTests`, `HeicPlaneTests`, the conformance tests of row 1. The JCT-VC set runs nightly (ITU's terms keep it out of the commit gate, A11); gates 5 and 6 on CI |
| 8 | Origin headers and notices for ported code | done and checked | `PortedFileHeaderTests` passes; `THIRD-PARTY-NOTICES.md` has the HM section with its licence. Listed Low: its file list omits the three `Hevc/Simd` files (they carry the HM origin header) |
| 9 | XML documentation and a README section with a runnable sample | done and checked | gate 8 green: the four public types sit under `Imaging/Codecs/.editorconfig` (CS1591 error), every member documented; `ReadmeHeicTests` holds the `## HEIC` sample |
| 10 | The NativeAOT check app; scalar and Arm paths beside every x86 SIMD path | not verified | linux-x64: the NativeAOT publish has no warning and `darkraise-aot --expect v128 --minimum-expected-checks 194` → 194 passed (after the fixes too). The kernels use the portable vector API, so Arm takes the 128-bit path (review). The four-platform matrix (gate 10) runs at the M8 close; owner: the `aot=true` dispatch then |
| A12 | Serving: the `heic` row holds | not verified | `ServeBudgetTests` passes locally; the `heic` rows of `MemoryProbeTests` run only in the push run's `serving-memory` job; owner: push the branch |
| D4 | Real-device files (decision 4) and the public-sample set (D13) | gap | no `heic-device/` corpus: the owner's phone files do not exist; the public-sample nightly set is deferred (owner choice 2). Closing it: the owner supplies three to five phone HEIC files released for the repository, and the follow-up of choice 2 |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass (local `master` at `46a89b369`) | 1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt` | pass | 1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass ("no format touched"; `hevc`, `hevc-jctvc` and `heic` have no `manifest.json`, checked by hand) | 1 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass (base `46a89b3`) | 1 s |
| Test line | `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "…Heic\|…Hevc\|…Fuzz\|…PortedFileHeader\|…ModuleGuard\|…SimdGuard\|…CheckRegistry\|…CodecRegistry\|…Serving.ServeBudget\|…Notices\|…HeifLayerContract"` | pass, known failures only: 29,410 of 29,412 after the fixes (29,400 of 29,402 before them), the framework host 11 of 11; the two failures are listed below | about 4 min |
| NativeAOT (local) | `dotnet publish tests/Darkraise.AotTests … -r linux-x64`; `darkraise-aot --expect v128 --minimum-expected-checks 194` | pass: no warning, 194 passed, before and after the fixes | about 6 min |
| Tool tests touched | `python3 tools/tool-tests.py tools/tests/test_heic_generate.py tools/tests/test_hevc_generate.py tools/tests/test_hevc_vectors.py`, also with `XDG_CACHE_HOME` at an empty folder (CI's view) | pass: 82 tests, 0 failed | 1 s |
| 7, 8 Untrusted input, documentation | review | 7: fail in review, pass after the fixes; 8: pass | — |
| 5 Push run (with 15, 16, `serving-memory`) | `tools/ci-wait.sh --event push` | on CI: the owner pushes | — |
| 13 Scene budgets | `python3 tools/gates/scene_budgets.py` | on CI: starts its own run; after the push | — |
| 4 Fuzz floor | `tools/fuzz/run.py take`; `python3 tools/gates/fuzz_floor.py` | on CI: nightly campaigns not run (`heic-decode`, `hevc-stream`, and the voided `serving`, `isobmff`, `metadata-read`) | — |
| 6, 14 Full corpus, sweep | `nightly.yml` on the branch | on CI | — |
| 10 Four platforms | `ci.yml` `aot=true` | at the M8 close | — |

Known failures, both before this epic: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` (expects a 22-byte sniff; the AVIF codec already sniffs 32 bytes at the HEIC base `7f000393d`, and HEIC keeps 32) and `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing` from `master`, no AOT check).

## UI

None: the plan has no `UI` acceptance line.

## Review

Eight part reviewers (the HEIC diff in eight parts, about 2,000 to 3,000 changed lines each, given as two ranges around the mid-epic `master` merge `5696bb033`) and one gate 7/8 reviewer, all `dforge:judge-opus` (the plan's Gates: Opus in Verify, Fable at the M8 close); one `dforge:judge-opus` judge: 35 findings confirmed, none refuted, severities corrected to 4 High, 5 Medium, 26 Low.

Fixed or resolved, each confirmed by the judge on `e4e746d9f..705f692a8`:
1. The tool test's skip decorator moved onto `ProbeTests`, so `ReferenceTests` ran unguarded and would fail CI's Tool tests (High): `8c0ebff4b`; with an empty cache the old file fails one test, the new one none.
2. A HEIF sample split into an uncharged list of every NAL unit before parsing, about 16 bytes per input byte at worst, `OutOfMemoryException` at the default item cap (High): `edbf17ff4`, `SplitSample` reads units lazily; `HeicLimitsTests.A_sample_is_split_as_its_units_are_read`.
3. A depth SEI's nonlinear model array sized one int per payload bit (High): `edbf17ff4`, refused past 65,536 entries (the session's bound, argued from 16-bit depth samples; the judge recalls H.265's own range as 0 to 62); `HevcSeiTests.A_nonlinear_model_over_65536_entries_is_malformed`.
4. Grid validation parsed every tile's hvcC into a list, with no token check, so tiles sharing one large record cost tiles × record (High): `edbf17ff4`, `HevcConfiguration` keeps no list, `Validate` reads each distinct record once and checks the token per tile; `HeicLimitsTests.Large_hvcC_records_are_read_without_a_list_of_their_units` (old code: 37.9 MB for a 2.1 MB file).
5. Auxiliary images documented as uncropped while delivered cropped by their own `clap` (Medium): `ca8722bab` and a Log line (D8 against AVIF C6).
6. No auxiliary above 8 bits checked against the oracle (Medium): `70a6e5d1d`, generated case `depth-10bit`; regeneration left the 44 earlier cases byte-identical.
7. The public-sample nightly set missing (Medium): owner choice 2, gap row D4.
8. The phase 1 Log claimed an HM trace check of rewritten streams the generator does not make (Medium): corrected by a Log line in `705f692a8`.
9. Local cache paths in `hevc-jctvc/source.json`, so `references=hevc-jctvc:verify` would differ on any other host (Medium): `e41819dbf`.

**Low, listed and not fixed:** p1-F3 a re-sent SPS does not re-bind parsed PPSs (`HevcHeaderReader.cs:42`); p1-F4 a faulty depth SEI in item data fails the picture though only tests read it (`HevcHeaderReader.cs:52`); p3-F2 the listed `BitDepth` comes from hvcC's first SPS, the decode from the active one (`HevcCodedImageDecoder.cs:82-86`); p3-F3 one bad auxiliary fails the whole `GetAuxiliaryImages` (`HeicCodec.cs`); p3-F4 `ItemId` of an assembled alpha grid is made up by the layer (`HeicAuxiliaryImage.cs`); p4-F2 only the first `heic.filter-row` site is cancelled in a test; p4-F4 threading test threads without exception capture; p4-F5 HEIC malformed rows check the type only, and refused files never reach the auxiliary API; p4-F6 five container caps shown only through `Identify`, without `AllocationHook`; p4-F7 the corpus size checks the declared total, not D13's 25 MB lane limit; p4-F8 the nonlinear depth model never compared with libheif; p4-F9 a grid row without libheif's assembled planes drops out silently; p5-F1 the PCM filter exemption is not exercised at the commit gate (the three PCM streams have the same output; nightly `ipcm_*` covers it); p5-F2 no 9-bit case; p5-F3 malformed tests do not name the check that fired; p6-F2 slice-data faults not re-decoded on regeneration (also in the Log line); p6-F3 no tile-row, row-height or max-TB-under-a-smaller-CTB malformed case; p6-F4 `uses_of` untested without HM; p6-F5 fault ids and stages not compared with `cases.json`; p7-F2 the HM notice's file list omits `Hevc/Simd`; p7-F4 `conformance/heic`, `serving/heic-probe` and the fuzz seeds named in no notices section; p7-F5 auxiliary URN, kind and transforms expected from the generator's own boxes; p8-F2 only `cabac-init` regenerated by a tool test; p8-F3 patch files checked against their pins only on a fresh build, and `test_hevc_generate.py:244` compares `source.json` with itself; p8-F4 the vectors' HM version is a literal; g7-F3 the entry-point array is a plain `new` (bounded first); g8-F4 `DepthRepresentation`'s doc names the wrong condition for the reference view; N1 (from the fix review) the large-hvcC test does not exercise the dedupe set or the per-tile token check; A1 the decode path still parses a shared hvcC per tile (CPU only, cancellable).

## Not in scope, noticed

- `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` has failed since the AVIF epic made the longest sniff 32 bytes; the AVIF report does not list it. Its fix is the test's expected read (32), the AVIF epic's to own.
- `ModuleGuardTests.Every_module_folder_has_a_check` fails on `Models/Editing`, which came from `master` without an AOT check.
