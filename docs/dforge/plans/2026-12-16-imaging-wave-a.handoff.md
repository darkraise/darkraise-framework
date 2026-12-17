# Imaging wave A handoff 30 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `948cea9ed` (phase 6 docs; its code is `be2fd2830`); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-19 done. Next: wave phase 20, HEIC phase 7
  "The HEIC codec" of `docs/dforge/plans/2026-12-16-heic-decode.md` (D1, D5-D10, D12, D13's `conformance/heic`;
  check `<f> "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"`).
- D12's precondition: the shared layer is `058cf3c03` (AVIF Log, phase 3); later `heif-layer:` commits `d88d27725`
  and `6bc413912`. Run `git merge-base --is-ancestor 058cf3c03 HEAD` and
  `<f> "FullyQualifiedName~HeifLayerContractTests"` first; if either fails, stop and hand off (never write a layer).
- The HEVC decoder is complete for D2: `HevcDecoder` (`AcceptParameterSets` for an hvcC's arrays, `DecodePicture`
  over NAL units, `DecodeSample` over a length-prefixed HEIF sample; `Limits`, `Charge`, `Trace`) returns `HevcPicture`
  (planes at the coded size, depths, conformance window unapplied, `Hash`). `HevcHeaderReader.DepthRepresentation`
  holds a depth SEI. Phase 7 builds `HevcCodedImageDecoder` (`IHeifCodedImageDecoder`) and `HeicCodec` on it.
- `heic_generate.py` (phase 1, tool-tested) writes `conformance/heic/`; its output is committed in phase 7, with the
  serving probe inputs (D16) and the `heif-enc` alpha decision (HEIC Log, phase 1).
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored
  `tests/assets/verification/conformance/hevc-jctvc/cases/`. HM, libheif, libde265 and x265 are built in
  `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/` (HM's source under `src/HM`).
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.HevcConformance|FullyQualifiedName~Heic.Hevc.HevcMalformed"  # 94
$f "FullyQualifiedName~Heic.Hevc.HevcConformanceJctvc"   # no gate named: the 140 materialized jctvc rows, 46 s
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Notices"
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
tools/warnings.sh core Imaging/Codecs/Heic/
csharpier format <the changed files by name>
```

## Done and checked

- HEIC phase 6 (`be2fd2830`): slices, dependent segments, tiles and wavefronts, with filters across slice and tile
  edges by their flags. `DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.HevcConformance|FullyQualifiedName~Heic.Hevc.HevcMalformed"`:
  94 passed (19 unfiltered, 12 filtered, 13 structure, 44 header faults, 4 slice-data faults, the filter-row cadence
  and the mid-picture parameter set test), 140 jctvc rows skipped.
- With no gate named, all 140 `hevc-jctvc` rows passed (413 pictures: parsed hash SEI equals the row, samples give its
  MD5, CRC or checksum, output planes equal HM's MD5s).
- `FullyQualifiedName~Heic|…PortedFileHeader|…Aot.ModuleGuardTests|…Notices` under the commit gate: 4,322 passed, 280
  jctvc rows skipped, 1 failed: `ModuleGuardTests.Every_module_folder_has_a_check` for `Models/Editing` only (below).
- `tools/warnings.sh core Imaging/Codecs/Heic/`: 0.

## Not verified

- Eight core tests fail on the head, none from this work (judged from the code at the merge, not by running either
  parent):
  - From the AVIF epic, before the merge: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`
    (the AVIF decoder's 32-byte sniff; the test expects 22), `ServingLayeringTests.Layering` (A31 forbids
    `Codecs.Avif` from using `Codecs.Heif`), and the acceptance tests `a25_the_fuzz_job_passes_seeds_only…`
    (`avif-decode` and `av1-frame` seed lines) and `FuzzHarnessAcceptanceTests.a1_list_prints_every_target_as_json`
    (the AVIF targets missing from its list).
  - From `master`: `src/Darkraise/Models/Editing` (since `93da80392`) has no AOT check, failing
    `ModuleGuardTests.Every_module_folder_has_a_check` and acceptance WebP A26, simple formats A28, AOT matrix A12.
  The owner was asked who fixes them; no answer yet. The push run (gate 15) fails until they are fixed.
- HEIC phase 1's tool tests were not rerun after `57ea1b1ad`; no tool changed since.
- Two runs of `heic_generate.py` giving equal bytes is not checked; it matters at HEIC phase 7.

## Gaps against the ask

- `hevc-jctvc` excludes seven zips; three fail only because the cut removes pictures their reference picture sets
  name (HEIC Log). Phase 2's slice header parser reads those sets, so the cut could later keep only pictures whose
  sets are all kept; not part of any phase yet.
- The commit `filtered` and `structure` groups have no stream with SAO beside PCM or bypass across a slice edge; the
  nightly `HevcConformanceJctvcTests` covers those paths (it runs only where the jctvc corpus is materialized).

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`
  (the pass and fail counts are its `succeeded:`/`failed:`/`skipped:` lines).
- A filter text with quotes inside (a theory row's `id: "…"`) matches nothing through `tools/test.sh`; filter by class.
- `tools/build.sh` takes a project path, not `core`; `tools/test.sh` builds what it runs anyway.
- `AllocationHook.Allocate<T>` takes unmanaged types only: a reference array (`HevcSliceHeader[]`) is a plain `new`,
  charged through `MapBytes`.
- `csharpier format <folder>` also reformats files the session did not touch: format the changed files by name.
- MD5 in tests needs the `CA5351` suppression with a justification (see `HevcConformanceUnfilteredTests`).
- `HevcConformanceUnfilteredTests.Planes` reads string values only; jctvc CRC and checksum values are JSON numbers.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.

## Next

1. Read HEIC plan phase 7, D1, D5-D10, D12 and rulings 1-20 (`docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md`),
   the AVIF codec's `IHeifCodedImageDecoder` implementation as the model; run D12's precondition first.
