# Imaging wave A handoff 32 — 2026-12-18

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
  `491274c54` (phase 7b); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-20 done; next is phase 21, HEIC phase 8 (SIMD
  and NativeAOT) of `docs/dforge/plans/2026-12-16-heic-decode.md`: D14's kernels in `Heic/Hevc/Simd` at three widths,
  `tests/Darkraise.AotTests/Modules/HeicChecks.cs`, `SimdChecks.Hevc.cs`, the four pinned counts in
  `.github/workflows/portable-tests.yml` and `ci.yml`. First step: mark phase 21 / HEIC phase 8 `(building from <head>)`
  in both plans and commit, then read D14 (HEIC plan line 213) and the AVIF SIMD and AOT checks it mirrors.
- `HeicCodec` is already in `CodecChecks.Codecs` and the registry check's built-ins (7b); the guard test
  `ModuleGuardTests.Every_codec_in_core_is_checked` lists it among codecs with no check of their own, a line phase 8
  removes when `HeicChecks` covers it (the expected list at `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` ~line 116).
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored `conformance/hevc-jctvc/cases/`. HM,
  libheif, libde265 and x265 are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`.
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
$f "FullyQualifiedName~Aot|FullyQualifiedName~Heic.Hevc.TransformVector|FullyQualifiedName~Heic.Hevc.IntraVector|FullyQualifiedName~Heic.Hevc.FilterVector"  # phase 8's check
export AOT_OUT=/var/tmp/aot-heic; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'
"$AOT_OUT/darkraise-aot" --module Imaging/Codecs/Heic --expect v128
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"  # phase 7's check, 4,512 passed
tools/warnings.sh core Imaging/Codecs/Heic/
csharpier format <the changed files by name>
```

## Done and checked

- Phase 7 done (`50649c89d`, `491274c54`). Its check under the commit gate: 4,512 passed, 285 skipped, 0 failed.
- The `heic` serving row (fixed 0, row multiple 5, divisor 1) in `serving-memory.json` and `ServingDecoderTable`;
  `MemoryProbeTests`, `ServeBudgetTests`, `ModuleGuardTests` and `CheckRegistryTests`: 220 passed, 6 skipped,
  1 failed (`Every_module_folder_has_a_check`: `Models/Editing`, from `master`). `-c Release ServeBudgetTests`: 15 passed.
- `ServeRobustnessTests` alone: 24 passed; the wide run's `Cancel_within_100ms` failure was load, not HEIC.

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

1. Mark phase 21 (HEIC phase 8) building in both plans, then read D14 and build the HEVC SIMD kernels.
