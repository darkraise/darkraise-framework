# Imaging wave A handoff 25 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: the `docs(imaging)` commit
  after `fd522eff2` (a security review's two fixes to phase 2: wrap-safe SPS size checks, a constant-time
  `more_rbsp_data()`), on `e3de610b7` (HEIC phase 2); nothing pushed. `master` was merged in on 2026-12-17
  (`5696bb033`): gate 1 passes.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-14 done. Next: wave phase 15, HEIC phase 3
  "Transforms and intra prediction" of `docs/dforge/plans/2026-12-16-heic-decode.md` (`Heic/Hevc/Transform/`,
  `Heic/Hevc/Intra/`; check `<f> "FullyQualifiedName~Heic.Hevc.TransformVector|FullyQualifiedName~Heic.Hevc.IntraVector"`).
  It is the first phase that ports from HM (D4): each ported file gets the five-line origin header naming
  `https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0`, a `PortedFileHeaderTests.Ported` row, and its files added
  to the first paragraph of the HM section of `THIRD-PARTY-NOTICES.md`. Each new `Heic/Hevc/*` folder gets a
  `ModuleGuardTests` allowlist row (`HevcStage`, as `Heic` and `Heic/Hevc/Bitstream` have).
- Phase 2's code is `src/Darkraise/Imaging/Codecs/Heic/Hevc/Bitstream/`: `HevcHeaderReader.Accept` takes NAL units in
  decoding order and returns `HevcSliceSegment`s; `HevcSps`/`HevcPps` carry the derived sizes, tile boundaries,
  `HevcScalingList` (null coefficients mean the default list; phase 3 adds Tables 7-5/7-6 and the scaling factors)
  and the QP offsets. Its decisions are the HEIC Log's three phase 2 entries.
- The vectors phase 3 tests against are `tests/assets/verification/hevc-vectors/` (`transform.json`, `dequant.json`,
  `intra.json`; fetched here, LFS). The HEVC tests' helper is `tests/Darkraise.Tests/Imaging/Codecs/Heic/Hevc/HevcStreams.cs`.
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored
  `tests/assets/verification/conformance/hevc-jctvc/cases/` (and in
  `/var/tmp/claude/claude-0/s/156562001553/scratchpad/jctvc`), so a run without `DARKRAISE_CONFORMANCE_GATES` reads
  them. HM, libheif, libde265 and x265 are built in
  `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/` (HM's source under `src/HM`).
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
$f "FullyQualifiedName~Heic"                                     # every HEIC/HEVC test, jctvc headers included: 291
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc"   # the plan's gate: jctvc rows skip
$f "FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuardTests"
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
tools/warnings.sh core Imaging/Codecs/Heic/
```

## Done and checked

- HEIC phase 2 (`e3de610b7`): `$f "FullyQualifiedName~Heic"` → 291 of 291 passed (the parameter-set, slice header and
  hash SEI rows of all 44 traced `hevc` streams, 44 header-stage malformed and 8 unsupported streams with their
  stages, the depth SEI from `heic_generate.py`, the corpus floor, and the headers of all 140 `hevc-jctvc` streams);
  under `DARKRAISE_CONFORMANCE_GATES=commit` 142 passed, the 140 jctvc rows skipped. `test_hevc_generate.py` and
  `test_conformance_generate.py` pass after the `malformed-pps-sps-missing` stage change. The core build has no new
  warning (it treats warnings as errors).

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
- HEIC phase 1's own check was not rerun after `57ea1b1ad` beyond `HevcCorpusFloorTests`, which passes.
- Two runs of `heic_generate.py` giving equal bytes is not checked; it matters at HEIC phase 7.

## Gaps against the ask

- `hevc-jctvc` excludes seven zips; three fail only because the cut removes pictures their reference picture sets
  name (HEIC Log). Phase 2's slice header parser now reads those sets, so the cut could later keep only pictures
  whose sets are all kept; not part of any phase yet.

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- An SPS's own short-term sets never carry `delta_idx_minus1`; only a slice header's set does (fixed in phase 2 after
  99 jctvc streams failed).
- HM's trace names are the parsers' trace names: a header element added later must use HM's string for its
  `ParameterSetTests` comparison to hold.
- HM's headers put `std` in scope (a helper named `list` is ambiguous in `hevc_vectors.cpp`); HM writes its programs
  into its own source tree; HM option names: `--MaxCuDQPDepth`; unknown options fail the encoder.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.

## Next

1. Read HEIC plan D4 and phase 3, the `transform`, `dequant` and `intra` kernels in `tools/conformance/hevc_vectors.cpp`
   and their JSON in `tests/assets/verification/hevc-vectors/`; write `TransformVectorTests` over `transform.json` first.
