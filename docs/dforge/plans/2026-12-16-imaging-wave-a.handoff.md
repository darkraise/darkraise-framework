# Imaging wave A handoff 23 — 2026-12-17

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
  `7c9039323`, nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-12 done; phase 13 (HEIC phase 1 of
  `docs/dforge/plans/2026-12-16-heic-decode.md`) is marked `(building from 7f000393d; split at handoff 20)` and is still
  open: this session ended past the context budget in the middle of 1b, deliberately, after committing. No reconcile is
  needed beyond reading this note.
- 1a (HM, patches, vectors, `conformance/hevc`, `HevcCorpusFloorTests`) is committed and checked (handoffs 20-22).
- 1b this session: `97841fe9e` (`heic_generate.py`, `heic_reference.c`, `heic_reference` in `hevc_build.py`'s
  `TOOLS`, `tools/tests/test_heic_generate.py`) and `7c9039323` (`hevc_jctvc_generate.py`, `hevc_jctvc.json` with the
  147 zip pins, the JCT-VC tests in `tools/tests/test_hevc_generate.py`). Decisions: the HEIC plan's Log, the three
  entries of 2026-12-17 after "unsupported streams".
- The references are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/bin`
  (now with `heic_reference`). All 147 JCT-VC zips are in `~/.cache/darkraise-conformance/<sha256>.zip`.
- Gate 1 still fails at the head (`master` gained the data programme's commits); the owner decides when `master` is
  merged into the wave branch. The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 python3 tools/conformance/hevc_build.py   # prints bin/
python3 tools/conformance/hevc_jctvc_generate.py --out <new dir>        # ~25 min: two HM decodes per zip; run in the background
python3 tools/conformance/hevc_jctvc_generate.py --materialize <dir>    # fetch + cut every row, sha256-checked
python3 tools/conformance/heic_generate.py --out <new dir>              # ~1 min; 44 cases, ~2.5 MB (committed in phase 7)
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
tools/test.sh --project core "FullyQualifiedName~Codecs.Heic.HevcCorpusFloor"
```

## Done and checked

- ITU's terms read (H.265.1 2018-10 PDF: bitstreams are an electronic attachment under "All rights reserved ... no
  reproduction without ITU's prior written permission"; four zips opened, no licence inside): `hevc-jctvc` is nightly,
  generated. Logged.
- `hevc_jctvc_generate.py --pin` wrote `hevc_jctvc.json` (147 zips, 129 MB). HM's whole-stream decode matched each
  zip's `.md5` on the streams tried; a full run before the last fixes excluded 20 zips, and after the fixes 16 of those
  pass, leaving NUT_A, BUMPING_A, HRD_A and NoOutPrior_A excluded (reasons in the Log).
- `heic_generate.py --out` ran end to end (before the last edit that added `depth-transforms` and raw `transforms`):
  43 cases, 2.0 MB; libheif's planes equal dec265's for every coded primary; libheif's limited-range alpha equals the
  coded alpha item; the depth SEI reads back in libheif as written; the reversed grid's tiles are `[4, 3, 2, 1]`.
- Tool tests: `test_hevc_vectors` 13, `test_hevc_generate` 41 (3 skipped: the committed `hevc-jctvc` tests), 
  `test_heic_generate` 21 (one end-to-end reference test), `test_conformance_generate` 63: all pass.

## Not verified

- A full `hevc_jctvc_generate.py --out` after the last fixes (fallback matching, reserved types, `pic_output_flag`):
  only the 20 previously excluded zips were re-run. The run's total picture count and nightly decode cost are unknown.
- `heic_generate.py` after adding `depth-transforms`: covered by the unit tests only; regenerate once and check
  `differences`. Two generations' byte equality (x265 determinism with `pools=none`) is not checked.

## Gaps against the ask (phase 1 still open)

- `hevc-jctvc`: run the generator, copy `source.json` and `cases.json` into
  `tests/assets/verification/conformance/hevc-jctvc/`; add `"hevc-jctvc"` to `generate.py`'s `FORMATS` as a values
  corpus with `"materialize": ["--materialize"]` (its generator takes `--materialize DIR`, not a corpus name: check
  how `generate.py` passes the target), `--tools` and `--inputs` lines; a `.gitignore` line for
  `conformance/hevc-jctvc/cases/`; register row `conformance.hevc-jctvc` (storage `generated`, gate `nightly`,
  `passCriteriaRef` `conformance/hevc`); a README subsection under "HEVC corpus"; a `THIRD-PARTY-NOTICES.md` note that
  the set is fetched, not committed (as `avif-decode-full`'s). Then `test_conformance_generate.py`,
  `test_conformance_pending.py` and the register tool tests, and gate 3.
- Then the phase check: `<f> "FullyQualifiedName~Codecs.Heic.HevcCorpusFloor"` and the three tool test files; mark
  phase 13 done in the wave plan and phase 1 in the HEIC plan.
- `THIRD-PARTY-NOTICES.md` has no section for the Kodak-derived HEVC streams (open since handoff 22).

## Gotchas

- HM's headers put `std` in scope: a helper named `list` (or other std names) is ambiguous in `hevc_vectors.cpp`.
- `DEFAULT_INTRA_TC_OFFSET` is defined in `TComLoopFilter.cpp` only; the harness copies it.
- HM writes its libraries and programs into its own source tree (`lib/umake/…/release`, `bin/umake/…/release`).
- HM option names: `--MaxCuDQPDepth` (not `CuQpDeltaSubpartitionSize`); unknown options fail the encoder.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.
- An edit while `tools/test.sh` builds is compiled into that run: wait for its build first.
- TAppEncoder exits 0 and writes an empty stream when its input file is short (it bit `hevc_generate.py` once for
  4:2:2/4:4:4): the generator now refuses an empty stream and the floor test a zero-byte case.
- The SAO trace case (`filtered-sao`) was found by searching crops and QPs; any change to the YUV conversion can
  move SAO choices, so rerun the generator and check its "trace holds no" errors.

- HM prints some warnings without a newline, so a `POC` line can start mid-line: use `hevc_jctvc_generate.poc_lines`.
- HM refuses `--VuiParametersPresent=1` without `--TargetBitrate` (rate control stays off).
- libheif converts decoded samples to full-range sRGB unless `output_image_nclx_profile_passthrough` is set.
- ITU's server is slow per connection; fetch in parallel. `generate.fetch` allows 120 s per file.

## Next

1. Run `hevc_jctvc_generate.py --out` in the background, then commit `conformance/hevc-jctvc` with its `generate.py`
   entry, `.gitignore` line, register row and README section; then the phase check and the marks.
