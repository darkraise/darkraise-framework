# Imaging wave A handoff 28 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: the `docs(imaging)` commit after
  `f6858220d` (a fix refusing parameter sets changed mid-picture; HEIC phase 4b's code is `620c91064`); nothing pushed. `master` was merged in on 2026-12-17 (`5696bb033`).
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-17 done. Next: wave phase 18, HEIC phase 5
  "Deblocking and SAO" of `docs/dforge/plans/2026-12-16-heic-decode.md` (`Heic/Hevc/Filters/`; check
  `<f> "FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~Heic.Hevc.HevcConformanceFiltered"`). It ports
  HM's `TComLoopFilter.cpp` and `TComSampleAdaptiveOffset.cpp` (D4): each ported file gets the five-line origin header,
  a `PortedFileHeaderTests.Ported` row and its names in the HM paragraph of `THIRD-PARTY-NOTICES.md`; `Heic/Hevc/Filters`
  gets a `ModuleGuardTests` row (`HevcStage`). The vectors are `deblock-luma.json`, `deblock-chroma.json` and
  `sao.json` in `tests/assets/verification/hevc-vectors/`; the `filtered` group of `conformance/hevc` (12 rows) holds
  the streams.
- Phase 4b's code: `Hevc/Syntax/HevcPictureDecoder` (one per picture; `Decode(segment, unit, ct)`, `CheckComplete`,
  `Sao`: `HevcSaoParameters` per CTB x 3 components), `HevcResidualCoding`, `HevcSao`, `HevcCtuTrace`;
  `Hevc/HevcDecoder` (`AcceptParameterSets`, `DecodePicture(units)`, `DecodeSample(sample, lengthSize)`, `Limits`,
  `Charge`, `Trace`) and `Hevc/HevcPicture` (planes at the coded size, crop unapplied, `Hash`). What phase 5 must add:
  the decoder keeps per 4x4 unit QpY, the PCM and bypass flags, the luma mode and CU depth, but no transform or
  prediction edge map yet (deblocking needs TU and PU edges and each edge's cbf); the filters run after
  `CheckComplete`, before `DecodePicture` returns; `pcm_loop_filter_disabled_flag` and bypass exempt samples.
  Dependent segments, tiles and WPP are refused with `UnsupportedFormatException` in `HevcPictureDecoder.Decode` until
  phase 6. Details are in the HEIC Log's two phase 4b entries.
- Earlier phases: `Hevc/Entropy/` (4a), `Hevc/Transform/` and `Hevc/Intra/` (3), `Hevc/Bitstream/` (2); the HEIC Log
  holds what each left to later phases.
- The tests' helpers are `tests/Darkraise.Tests/Imaging/Codecs/Heic/Hevc/HevcVectors.cs` (`Load`, `Indexes`,
  `Int16s`) and `HevcStreams.cs` (`Row`, `Read`, `Split`, `Ids`); `HevcConformanceUnfilteredTests.Decode(row)` and its
  MD5 helper are what a filtered conformance test can reuse.
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored
  `tests/assets/verification/conformance/hevc-jctvc/cases/`. HM, libheif, libde265 and x265 are built in
  `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/` (HM's source under `src/HM`).
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered"  # 27
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests"
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
tools/warnings.sh core Imaging/Codecs/Heic/
csharpier format <the changed files by name>
```

## Done and checked

- HEIC phase 4b, with `DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered"`:
  27 of 27 passed: the seven `syntax-trace.json` cases equal the decoder's CTU trace line by line (SAO, PCM, bypass,
  cu_qp_delta, transform skip and five slices among them), and all 19 `unfiltered` streams decode to their hash SEI
  MD5s and their cropped output MD5s (4:0:0, Main 10, mixed depths, PCM in 10 bits, scaling lists, CTB 16 and 32).
- With `FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests` under
  the commit gate: 2,064 passed, 140 jctvc rows skipped, 1 failed: `ModuleGuardTests.Every_module_folder_has_a_check`,
  whose log lists only `Models/Editing` (below); the new `Heic/Hevc` and `Heic/Hevc/Syntax` folders pass it.
- `tools/warnings.sh core Imaging/Codecs/Heic/`: 0 warnings.
- `f6858220d` (security review): with `FullyQualifiedName~Heic.Hevc.HevcMalformed|FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered`
  under the commit gate: 72 passed, the new parameter-set refusal test among them.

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
- The phase 4b check was run before `csharpier format`; the formatter changes whitespace only, and the wider run after
  it passed the same tests.
- HEIC phase 1's own check was not rerun after `57ea1b1ad` beyond `HevcCorpusFloorTests`, which passes.
- Two runs of `heic_generate.py` giving equal bytes is not checked; it matters at HEIC phase 7.

## Gaps against the ask

- `hevc-jctvc` excludes seven zips; three fail only because the cut removes pictures their reference picture sets
  name (HEIC Log). Phase 2's slice header parser now reads those sets, so the cut could later keep only pictures
  whose sets are all kept; not part of any phase yet.

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `csharpier format <folder>` also reformats files the session did not touch: format the changed files by name.
- MD5 in tests needs the `CA5351` suppression with a justification (see `HevcConformanceUnfilteredTests`).
- A C# conditional of two interpolated strings is a `string`, not a `FormattableString`: `HevcCtuTrace.Add` takes the
  latter, so branch with `if` instead.
- The hash SEI MD5 covers the whole coded picture, one byte per sample at 8 bits or less (two little-endian above);
  `output` MD5s are the cropped planes, always 16-bit.
- HM's trace names are the parsers' trace names; an SPS's own short-term sets never carry `delta_idx_minus1`.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.

## Next

1. Read HEIC plan phase 5, the `deblock-*` and `sao` vectors' JSON and the kernels in `tools/conformance/hevc_vectors.cpp`,
   and HM's `TComLoopFilter.cpp` and `TComSampleAdaptiveOffset.cpp`; write `FilterVectorTests` first.
