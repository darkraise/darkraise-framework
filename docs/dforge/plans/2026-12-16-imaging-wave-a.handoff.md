# Imaging wave A handoff 55 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- `heif-layer:` rule (AVIF D7) for `Codecs/Heif` and its contract files; the JPEG XL fixes touch none.
- JPEG XL owner choices 1-8 stand (JPEG XL plan Log).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `9de929375`; nothing pushed.
- Wave plan phase 37 (JPEG XL Verify) is in progress: dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`.
  Every High and Medium has a fix commit; the judge confirmed the fix diff `94096b38f..9de929375` with 4 PARTIAL and one
  new High, N1 (review file, section "Judge's confirmation of the fixes"). The draft report is
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify-draft.md`: choices, asked items and gates written; its Review
  section is still to write. Then phase 38 (text shaping phase 1), which moves to session 41 of the wave plan.
- libjxl 0.11.2 source `~/.cache/darkraise-conformance/metadata-libjxl-source-ab38928f7f6248e2/libjxl-0.11.2`;
  `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin` (no `jxl_from_tree`).
  The nightly corpus (`jpeg-xl-full`) is materialised locally.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard|FullyQualifiedName~SimdGuard|FullyQualifiedName~CheckRegistry|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Serving.ServeBudget|FullyQualifiedName~Notices|FullyQualifiedName~Imaging.Tests.Metadata"   # the Verify test line, ~25,800 tests, about 4 min, background
TMPDIR=<scratch>/tmp timeout 1500 python3 tools/conformance/jxl_generate.py --corpus jpeg-xl --out <scratch>/gen/jpeg-xl   # about 1 min; compare cases.json by id, copy only new case folders, cases.json and source.json
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_conformance_values.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py tools/tests/test_conformance_pending.py
git merge-base --is-ancestor master HEAD && echo ok; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Session 39 fixed P10-F3 (`7047ae3f1`), P10-F2 (`5173c187e`), P10-F4 (`ac66f6b16`), P10-F5 (`9de929375`); each one's
  check is its Log line. New commit rows `synth-animation-loops`, `synth-patches-line`, `synth-preview-large`,
  `synth-crop-over-canvas` (seeds added; only the first entered `jxl-decode`'s `corpus/`). Hand-built sections live in
  `tests/Darkraise.Tests/Imaging/Codecs/JpegXl/JxlHandBuilt.cs`.
- On `9de929375`: the Release test line 25,799 of 25,804 (failed: the two known ones and the Timing test below),
  framework host 11 of 11; tool tests 95 passed; gates 1, 3, 12 pass; NativeAOT linux-x64 publish without warning,
  `darkraise-aot --expect v128` 212 passed.

## Not verified

- `Worst_seed_runs_within_the_bound` run alone: 4,470-4,640 ms against 4 s, and 4,495 ms at the reviewed head
  `94096b38f` (a temporary worktree, removed), so not caused by the Verify fixes; it passes after
  `Worst_seed_passes_within_budget` warms the decoder (as phase 13's check ran it). The draft report gives it to the
  owner (row 7b); do not change the bound in Verify.
- CI gates as handoff 52 (push run 5/15/16, scene budgets 13, fuzz campaigns 4, nightly 6/10/14).

## Gaps against the ask

- Owner choice 8 (subsampled modular YCbCr has no reference file); the Timing bound (row 7b); whatever N1's fix leaves.

## Gotchas

- `git rm` stages a deletion that a later `git commit` takes along even when other paths were added by name: commit
  with explicit paths or check `git show --stat HEAD`.
- cjxl 0.11.2 writes `num_loops` 0 for every input and finds no patches in a glyph line unless `--patches=1`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check`. `tools/test.sh` prints failed names only; details in the newest
  `.superpowers/run/test-core-*.log`. `docs/dforge` needs `git add -f`.

## Next

1. Fix N1 with a test first: add a commit row `synth-lf-frame-gray` (a PGM, `-d 1 --progressive_dc=1
   --disable_perceptual_optimizations`, area `filters`, after the last row of `synthetic_cases`), see it fail on the
   current code (IndexOutOfRangeException), then copy a gray LF frame's one plane into three as libjxl's `rgb_from_gray`
   does (dec_modular.cc:548-563) where the LF frame is saved for the VarDCT DC, and correct the comment at
   `JxlFrameDecoder.cs:26`; regenerate, copy, add the seed; one commit.
2. Close the PARTIALs where cheap, each with a test that fails without the code it guards: P04-F4 (spline index charge
   through `JxlHandBuilt.Splines`), P05-F2 (`references` charge), N4 (an MA tree past 65,536 nodes through
   `JxlHandBuilt.MaTree` for the `GlobalSymbols` row); P01-F1's call-site test and N2/N3 may stay listed.
3. Send the new fixes to one `dforge:judge-opus`; rerun the Verify test line.
4. Finish the draft's Review section, rename it to `2026-12-16-jpeg-xl-decode.verify.md`, delete this note, log
   phase 37 done in both plans, commit; then phase 38.
