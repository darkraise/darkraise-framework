# Imaging wave A handoff 33 — 2026-12-18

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
  `8eb7097be` (phase 21, HEIC phase 8); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-21 done; next is phase 22, HEIC phase 9
  (untrusted input, fuzz, documentation) of `docs/dforge/plans/2026-12-16-heic-decode.md`: the two fuzz targets
  `fuzz.heic-decode` and `fuzz.hevc-stream` (D15) in `tests/Darkraise.Imaging.Testing/Fuzzing/`, their seeds under
  `tests/assets/verification/fuzz/`, `register.json` and the `ci.yml` seed lines; limits, cancellation, threading,
  peak-input and README tests in `tests/Darkraise.Tests/Imaging/Codecs/Heic/`; the `heic` README section (D16) and
  CLAUDE.md's codec sentence and module list. First step: mark phase 22 / HEIC phase 9 `(building from <head>)` in both
  plans and commit, then read D15 and D16 (HEIC plan lines 216-235) and the AVIF fuzz targets and README test they
  mirror.
- The HEVC kernels are in `src/Darkraise/Imaging/Codecs/Heic/Hevc/Simd`, forced per thread with `HevcSimd.Force`.
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored `conformance/hevc-jctvc/cases/`. HM,
  libheif, libde265 and x265 are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`.
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
$f "FullyQualifiedName~Heic|FullyQualifiedName~Fuzz|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard"  # phase 9's check
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"  # 4,515 passed after phase 8
export AOT_OUT=/var/tmp/aot-heic; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'
"$AOT_OUT/darkraise-aot" --expect v128 --minimum-expected-checks 194
tools/warnings.sh core Imaging/Codecs/Heic/
python3 tools/tool-tests.py tools/tests/test_workflows.py   # after any ci.yml change
csharpier format <the changed files by name>
```

## Done and checked

- Phase 8 done (`8eb7097be`). Its check: 3,722 passed, 1 failed (`Every_module_folder_has_a_check`: `Models/Editing`,
  from `master`); the NativeAOT app: `--module Imaging/Codecs/Heic --expect v128` 8 passed, whole app 194 passed.
- After phase 8, under the commit gate, the phase 7 check: 4,515 passed, 285 skipped, 0 failed; the 140 `hevc-jctvc`
  streams under the nightly gate: 140 passed; warnings 0; workflow tool tests 107 passed.

## Not verified

- The probe theory's `heic` rows on CI's `serving-memory` job: run by the owner's push.
- The failures that predate phase 7 still wait on the owner: AVIF's sniff length (`Detect_IsContentOnlyAndAsksOnlyDecoders`),
  `ServingLayeringTests.Layering`, the two fuzz acceptance tests, and `Models/Editing`'s AOT check with its three
  acceptance tests. Wide filters also fail on LFS objects this checkout has not fetched (`dds-rounding`, `vorbis`, the
  WebP benchmark images, a shared DCP hash) and `GltfConformanceTests` `SimpleMorph/glTF-Embedded` (Models).

## Gaps against the ask

- Decision 4's real-device files do not exist; `conformance/heic-device/` is not made.
- `hevc-jctvc` still excludes seven zips (HEIC Log, phase 1).

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- The memory probe's `UnknownPool` outcome means a rental from a shared pool the meter has not learned: set a stack
  trace in `LiveBytesMeter.PoolListener.OnEventWritten` where `UnknownPool` is set (events fire on the renting thread),
  build the probe to a scratch folder and run `darkraise-memory-probe decode --source <file>` to find the caller.
- `serving-memory.json` is written with `json.dumps(..., indent=2)`; the measure rewrites every row, copy only yours.
- A wide filter such as `FullyQualifiedName~Verification` pulls in LFS corpora this checkout has not fetched: read the
  failures by cause before calling them regressions.
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files.
- `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <folder>` reformats untouched files: format the changed files by name.

## Next

1. Mark phase 22 (HEIC phase 9) building in both plans, then read D15 and D16 and build the fuzz targets and tests.
