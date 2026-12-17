# Imaging wave A handoff 34 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `06bfc748a` (phase 22 done); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-22 done; next is phase 23, HEIC Verify:
  dforge:verifying on `docs/dforge/plans/2026-12-16-heic-decode.md`, writing
  `docs/dforge/plans/2026-12-16-heic-decode.verify.md` with a row for every asked item (1-10) of that plan. First step:
  mark phase 23 `(building from <head>)` in the wave plan and commit, then read the HEIC plan's Acceptance (A1-A12) and
  Gates and dforge:verifying.
- HEIC phase 9's code: `e86408317` (fuzz targets `heic-decode`, `hevc-stream`), `69ef1480a` (limits, cancellation,
  threading tests), `3586faf1e` (README `## HEIC`, `ReadmeHeicTests`, CLAUDE.md). The HEIC plan's Log holds owner
  choice 1 (the `hevc-stream` selector) and decision 2's speed measurement (1.05 against libde265) for the report.
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored `conformance/hevc-jctvc/cases/`. HM,
  libheif, libde265 and x265 are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`.
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
$f "FullyQualifiedName~Heic|FullyQualifiedName~Fuzz|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard"  # phase 9's check
$f -c Release "FullyQualifiedName~HeicDecodeTarget|FullyQualifiedName~HevcStreamTarget|FullyQualifiedName~Heic.HeicLimits|FullyQualifiedName~Heic.HeicCancellation|FullyQualifiedName~Heic.HeicThreading|FullyQualifiedName~ReadmeHeic"
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"
DARKRAISE_CONFORMANCE_GATES=nightly $f "FullyQualifiedName~HevcConformanceJctvc"
export AOT_OUT=/var/tmp/aot-heic; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'
"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks 194
tools/warnings.sh core Imaging/Codecs/Heic/
python3 tools/tool-tests.py tools/tests/test_workflows.py
python3 tools/gates/fuzz_floor.py   # gate 4; campaigns need the owner's push and a nightly dispatch
```

## Done and checked

- Phase 22 (HEIC phase 9) done. Its check: 29,054 passed, 25 skipped (Release-only timing bounds), 1 failed
  (`Every_module_folder_has_a_check`: `Models/Editing`, from `master`). In Release the new tests passed (189), with the
  peak inputs at 1.3 s (`fuzz-worst.heic`, 66 MB requested) and 0.74 s (`fuzz-worst.hevc`, 28 MB), under the 4 s bound.
  `test_workflows.py`: 64 passed.
- Phase 8's checks still hold as of handoff 33 (AOT app 194 passed; commit-gate HEIC run 4,515 passed; nightly jctvc 140).

## Not verified

- The `heic-decode` and `hevc-stream` campaigns (gate 4) and the ledger lines they and the voided `serving`,
  `isobmff` and `metadata-read` campaigns need: they run on a nightly dispatched on the pushed branch, so they wait on
  the owner's push. Verify reports them as left to CI (wave plan Gates).
- The push run (gate 5, `serving-memory`'s `heic` rows) and gates 6, 13, 14: the owner's push.
- The failures that predate phase 7 still wait on the owner: AVIF's sniff length (`Detect_IsContentOnlyAndAsksOnlyDecoders`),
  `ServingLayeringTests.Layering`, the two fuzz acceptance tests, and `Models/Editing`'s AOT check with its three
  acceptance tests. Wide filters also fail on LFS objects this checkout has not fetched (`dds-rounding`, `vorbis`, the
  WebP benchmark images, a shared DCP hash) and `GltfConformanceTests` `SimpleMorph/glTF-Embedded` (Models).

## Gaps against the ask

- Decision 4's real-device files do not exist; `conformance/heic-device/` is not made.
- `hevc-jctvc` still excludes seven zips (HEIC Log, phase 1).
- Asked 6 (a fuzz target) is met in code; its clean 61-minute campaigns wait on the owner's push.

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
  `ITestOutputHelper` lines (the peak inputs' figures) are in a `--trx <dir>` run's `core.trx`.
- A wide filter such as `FullyQualifiedName~Verification` pulls in LFS corpora this checkout has not fetched: read the
  failures by cause before calling them regressions.
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files.
- `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <folder>` reformats untouched files: format the changed files by name. A README sample compared
  by `AssertTheReadmeShows` must already be in csharpier's shape (lines under 130 columns with their indentation).

## Next

1. Mark phase 23 (HEIC Verify) building in the wave plan, then run dforge:verifying on the HEIC plan.
