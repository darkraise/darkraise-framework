# Imaging wave A handoff 54 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- `heif-layer:` rule (AVIF D7) for `Codecs/Heif` and its contract files; the JPEG XL fixes touch none.
- JPEG XL owner choices 1-8 stand (JPEG XL plan Log); choice 8 (subsampled modular YCbCr built, no reference file)
  was taken in session 38.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `d616b936d`; nothing pushed.
- Wave plan phase 37 (JPEG XL Verify) is in progress: dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`,
  diff base `aa1269514`, reviewed head `94096b38f`. Review state and every fix commit:
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.review.md` ("Fixed in Verify"). Report to write:
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md` (D3: `**Plan:**` names the JPEG XL plan alone; format as
  `2026-12-16-heic-decode.verify.md`). Then phase 38.
- libjxl 0.11.2 source `~/.cache/darkraise-conformance/metadata-libjxl-source-ab38928f7f6248e2/libjxl-0.11.2`;
  `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`. The nightly
  corpus (`jpeg-xl-full`) is materialised locally, so suite rows such as `animation_spline` run here.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard|FullyQualifiedName~SimdGuard|FullyQualifiedName~CheckRegistry|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Serving.ServeBudget|FullyQualifiedName~Notices|FullyQualifiedName~Imaging.Tests.Metadata"   # the Verify test line, ~25,700 tests, background
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JxlDecodeTargetTests.Worst_seed_runs_within_the_bound"   # the Timing gate, alone and last
TMPDIR=<scratch>/tmp timeout 1500 python3 tools/conformance/jxl_generate.py --corpus jpeg-xl --out <scratch>/gen/jpeg-xl   # ~4 min; compare cases.json by id, copy only new case folders, cases.json and source.json
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_conformance_values.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py
git merge-base --is-ancestor master HEAD && echo ok; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Session 38 fixed P03-F2, P06-F2, P08-F2, P04-F4, P08-F1, P09-F1, P09-F3 and P10-F1, one commit each
  (`bd64c4763`..`d616b936d`); each one's check is its Log line in the JPEG XL plan. New commit rows
  `synth-lf-frame-plain`, `synth-modular-ycbcr` and `jbrd-icc-enumerated` fail on the code before their fix (run
  with the fixed sources set aside, or with the pre-fix DLL) and pass after.
- Targeted Release runs after the fixes, all passing: filter, modular, VarDCT, corpus-floor, identify and fuzz-store
  tests (230, then 258 and 34 after the jbrd row); cancellation, animation and feature conformance (60, nothing
  skipped); cancellation, reconstruction and jbrd target (95); SIMD guard (4; `ModuleGuardTests` fails as known);
  fuzz targets and serving (135); colour conformance and profile tests (65).
- Both fuzz stores' seeds and `corpus/` folders follow the new commit rows (`JxlDecodeTargetTests` and
  `JxlJbrdTargetTests` pass).

## Not verified

- The full Verify test line has not run on the fixed head; run it once all fixes are in, then the Timing gate alone.
- `tools/tests/test_conformance_values.py` and the other tool tests have not run since the generator changed.
- The judge has not confirmed the fix diff (`94096b38f..HEAD`, docs aside): send it once, after the last Medium.
- P06-F2 and P10-F1 have no failing case on this host (P06-F2: no encoder writes subsampled VarDCT with a varying quant
  field; P10-F1: needs a runtime whose libm rounds PQ/HLG curves differently). P04-F4's charges are checked by reading.
- CI gates as handoff 52 (push run 5/15/16, scene budgets 13, fuzz campaigns 4, nightly 6/10/14).

## Gaps against the ask

- As handoff 52, plus owner choice 8 (subsampled modular YCbCr has no reference file) and whatever P10-F2..F5 leave.

## Gotchas

- Restoring files with `tar xf` keeps their old mtimes, so the incremental build keeps a stale output: `touch` them.
- A scratch app with a `HintPath` reference copies an older `Darkraise.dll`: rebuild `src/Darkraise` in Release and
  copy the DLL in.
- Generator rows: `ENCODINGS` rows seed their pictures from `len(cases)`, so a new row goes after those loops. A new
  commit row needs its `input.jxl` in `fuzz/jxl-decode/seeds/<id>.jxl`, a jbrd row also `<id>.jxl` and
  `<id>-jbrU.jxl` (`JxlJbrdTarget.Store`) in `fuzz/jxl-jbrd/seeds`, and both stores' `corpus/` hold the first 16
  inputs of at most 4,096 bytes in ordinal order (`corpus/` of jxl-decode has no extension); `JxlJbrdTargetTests`
  pins the jbrd row count (13).
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check`. `tools/test.sh` prints failed names only; details in the newest
  `.superpowers/run/test-core-*.log`. `docs/dforge` needs `git add -f`.

## Next

1. Fix the remaining Mediums, each with a test and its own commit:
   - P10-F2 (loop count): in `jxl_generate.py` give `apng_crop` a `plays=0` argument written to acTL's num_plays, add a
     row `synth-animation-loops` (animation, features `animation`, `loops`, lossless, `apng_crop(full, [(8, 6,
     first)], plays=3)`, `-d 0`) after `synth-preview`, and in `build_commit` record `row["loops"]` from jxlinfo's
     `num_loops:` line on every row whose jxlinfo shows `have_animation: 1` (refuse a `loops` row with 0); then
     `JxlIdentifyTests` asserts `info.Animation.LoopCount` equals `loops` and that synthetic rows carry `loops` exactly
     when animated. Regenerate, copy, add the seed and its `corpus/` effect.
   - P10-F3 (alpha mode): suite `alpha_premultiplied` already has feature `alpha-premultiplied`, and jxlinfo shows it
     is the only premultiplied alpha row of both corpora; the runner (`JxlConformance`, where `Fourth` is computed)
     asserts the delivered `AlphaMode` is `Premultiplied` on rows with that feature and `Straight` on other rows whose
     `extra_channel_type` holds Alpha; `check_case` can check the commit rows' jxlinfo `alpha_premultiplied` against it.
   - P10-F4 (cancellation rows for `PatchRead`, `PatchDraw`, `SplineRead`, `SplinePoint`; a checkpoint for the global
     stream's symbol loop), P10-F5 (limits rows for preview and crop sizes, MA tree nodes, spline points and area,
     patch count).
2. Send the fix diff to one `dforge:judge-opus` to confirm; run the tool tests, the Verify test line, then the Timing
   test alone.
3. Write the report (every asked item, owner choices 1-8, the 37 Lows listed), delete this note, log phase 37 done in
   both plans, commit; then phase 38.
