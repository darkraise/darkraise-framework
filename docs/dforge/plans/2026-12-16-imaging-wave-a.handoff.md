# Imaging wave A handoff 31 — 2026-12-18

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
  `50649c89d` (phase 7a); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-19 done; phase 20 (HEIC phase 7 of
  `docs/dforge/plans/2026-12-16-heic-decode.md`) is `(building from 60409b593)`, split: 7a done, 7b next.
- 7a: `HeicCodec`, `HevcCodedImageDecoder`, `HevcConfiguration`, the D8 public types, the registry line,
  `conformance/heic` (44 cases), `serving/heic-probe/` (four grid files and `probe.json`), the `heic` variant in
  `MemoryProbeTests` (file-backed through `Variant.Probe`), tests in `tests/Darkraise.Tests/Imaging/Codecs/Heic/Heic*.cs`.
- 7b, what is left of phase 7:
  1. The serving row: run `DARKRAISE_SERVING_MEMORY_OUT=<scratch file> tools/test.sh --project core "FullyQualifiedName~Serving.MemoryProbeTests.Measure_serving_memory"`
     (it rewrites every row: copy only the `heic` row into `tests/assets/verification/serving-memory.json`, after
     `avif`, as the AVIF epic did), then add `["heic"]` with the same `fixedBytes`/`rowMultiple`/`divisor` to
     `src/Darkraise/Imaging/Serving/ServingDecoderTable.cs`; then run
     `tools/test.sh --project core "FullyQualifiedName~Serving.MemoryProbeTests|FullyQualifiedName~Serving.ServeBudgetTests"`
     and in Release `-c Release ServeBudgetTests`.
  2. `ModuleGuardTests.Every_codec_in_core_is_checked` fails on `HeicCodec`: add it to `CodecChecks.Codecs`
     (`tests/Darkraise.AotTests/Modules/CodecChecks.cs` line 32 list, and the registry-order list near line 906),
     mirroring AVIF; the HEIC AOT checks themselves are phase 8's.
  3. Run phase 7's check, mark phase 7 done in both plans with a Log line, commit.
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored `conformance/hevc-jctvc/cases/`. HM,
  libheif, libde265 and x265 are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`.
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"  # phase 7's check
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Codecs.Heic.Heic"   # the 7a tests alone
python3 tools/conformance/heic_generate.py --out <new dir>        # conformance/heic, about 4 minutes
python3 tools/conformance/heic_generate.py --probe-out <new dir>  # serving/heic-probe, seconds
python3 tools/tool-tests.py tools/tests/test_heic_generate.py
tools/warnings.sh core Imaging/Codecs/Heic/
csharpier format <the changed files by name>
```

## Done and checked

- D12's precondition: `git merge-base --is-ancestor 058cf3c03 HEAD` succeeded; `HeifLayerContractTests` 23 passed.
- `heic_generate.py --out` twice: identical trees (44 cases, 2,092,450 bytes); `--probe-out` twice: identical (388 KB).
- Phase 7's check under the commit gate: 4,553 passed, 285 skipped, 1 failed (`Detect_IsContentOnlyAndAsksOnlyDecoders`,
  pre-existing). Every coded item's planes, every grid and `iden`, the region tests, colour, composition over the
  reference planes, auxiliaries (listing and decode) and every refused file (exact type, identify and decode) pass.
- `tools/warnings.sh core Imaging/Codecs/Heic/`: 0. Tool tests: `test_heic_generate.py` 23, plus
  `test_conformance_generate.py`, `test_conformance_values.py`, `test_lfs_pointers.py`, `test_workflows.py`: 0 failed.

## Not verified

- `MemoryProbeTests` with the `heic` variant has not run: the measure (7b step 1) runs it.
- A wide run (`Imaging.Tests.Codecs|Verification|Conformance|PortedFileHeader|Notices|ModuleGuard|Serving`):
  32,586 passed, 41 failed. Caused by this phase: `ModuleGuardTests.Every_codec_in_core_is_checked` (7b step 2).
  Not caused by it: LFS objects not fetched in this checkout (`dds-rounding`, `vorbis`, the WebP benchmark images, a
  shared DCP hash), `Models/Editing`'s missing AOT check from `master`, `GltfConformanceTests` `SimpleMorph/glTF-Embedded`
  (Models, untouched), and `ServeRobustnessTests.Cancel_within_100ms` ("the serve ended before the cancellation was
  requested", a timing test under the full run's load; rerun it alone in 7b to confirm it is not HEIC's).
- The eight failures from before this phase (handoff 30: AVIF's sniff length, `ServingLayeringTests.Layering`, the
  two fuzz acceptance tests, and `Models/Editing`'s AOT check with its three acceptance tests) still wait on the owner.

## Gaps against the ask

- Decision 4's real-device files do not exist; `conformance/heic-device/` is not made.
- `hevc-jctvc` still excludes seven zips (HEIC Log, phase 1).

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- A wide filter such as `FullyQualifiedName~Verification` pulls in LFS corpora this checkout has not fetched: read the
  failures by cause before calling them regressions.
- `ImageInfo` and `ImageHeader` hold byte arrays, so record equality fails on ICC, Exif and XMP: compare them apart.
- `CodecRegistry.Detect` returns the `ImageFormatInfo`, not the codec.
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files.
- `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`); a rewrite with `ensure_ascii=False`
  changes unrelated lines.
- `csharpier format <folder>` reformats untouched files: format the changed files by name.

## Next

1. Phase 7b step 1: run the serving measure into a scratch file and copy the `heic` row.
