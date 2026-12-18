# Imaging wave A handoff 53 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- `heif-layer:` rule (AVIF D7) for `Codecs/Heif` and its contract files, as before; the JPEG XL fixes touch none.
- JPEG XL owner choices 1-7 stand as handoff 52 listed them (JPEG XL plan Log); choice 7's figures are now three
  408x408 frames requesting 55 MB (histograms charged, `de47ca810`).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `7a7edd482`; nothing pushed.
- Wave plan phase 37 (JPEG XL Verify) is in progress: dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`,
  diff base `aa1269514`, reviewed head `94096b38f`. Review state (every finding, the judge's rulings, what is fixed):
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.review.md`. Report to write: `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`
  (D3: `**Plan:**` names the JPEG XL plan alone; format as `2026-12-16-heic-decode.verify.md`). Then phase 38.
- libjxl 0.11.2 source `~/.cache/darkraise-conformance/metadata-libjxl-source-ab38928f7f6248e2/libjxl-0.11.2`;
  `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard|FullyQualifiedName~SimdGuard|FullyQualifiedName~CheckRegistry|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Serving.ServeBudget|FullyQualifiedName~Notices|FullyQualifiedName~Imaging.Tests.Metadata"   # the Verify test line, ~25,700 tests, background
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JxlDecodeTargetTests.Worst_seed_runs_within_the_bound"   # the Timing gate, alone and last
python3 tools/conformance/jxl_generate.py --corpus jpeg-xl --out <scratch>/jpeg-xl   # regenerate; diff cases.json against the committed one
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_conformance_values.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py
git merge-base --is-ancestor master HEAD && echo ok; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Gates 1, 2, 3, 12 pass at `94096b38f` (gate 3 again after the new rows: no format touched).
- Verify test line at `94096b38f` (Release): 25,731 of 25,736; failures the two known ones and the Timing test
  `Worst_seed_runs_within_the_bound` (4,974 ms under the parallel run; it passed in smaller runs since, e.g. the
  407-test run after the fixes). Framework host 11 of 11.
- NativeAOT publish of `darkraise-aot` at `94096b38f`: no warning, `--expect v128 --minimum-expected-checks 212` →
  212 passed. Tool tests touched (85) pass, also with an empty `XDG_CACHE_HOME`.
- Review: eleven `dforge:judge-opus` part reviewers plus a gate 7/8 reviewer, one judge: 56 confirmed, 0 refuted
  (5 High, 14 Medium, 37 Low). Gate 8 green; gate 7 red until P08-F1 is fixed (its fuzz clause waits on gate 4, CI).
- Fixed: the five Highs and P02-F1 (`a44eede3e`..`7a7edd482`), four regression rows (`df709f4d2`), each failing on
  the code before its fix; the reviewer's files `gl.jxl`, `gla.jxl`, `lf.jxl` and the judge's `-e 1/-e 2` float files
  now match djxl. Release runs after the fixes: 196 (conformance areas, limits, cancellation, fuzz), 342 then 30
  (entropy, serving), 121 (delivery, animation, docs) all pass.

## Not verified

- The full Verify test line has not run on the fixed head; run it once all fixes are in, then the Timing gate alone.
- The judge has not yet confirmed the fix diff (`94096b38f..HEAD`, docs aside): send it once, after the Mediums.
- CI gates as handoff 52 (push run 5/15/16, scene budgets 13, fuzz campaigns 4, nightly 6/10/14).

## Gaps against the ask

- As handoff 52, plus whatever the remaining Mediums leave open.

## Gotchas

- Restoring files with `tar xf` keeps their old mtimes, so the incremental build keeps a stale output: `touch` them.
- A `dotnet build -o` of a scratch app with a `HintPath` reference may copy an older `Darkraise.dll`; copy the DLL in.
- Generator rows: `ENCODINGS` rows seed their pictures from `len(cases)`, so a new row goes after those loops or every
  `synth-enc-*` row changes. New commit rows need their `input.jxl` copied to `fuzz/jxl-decode/seeds/<id>.jxl`
  (`JxlDecodeTargetTests.Seeds_and_corpus_are_the_commit_cases`).
- Scratch evaluator for a fuzz target: `<scratchpad>/peak/eval.cs` (`dotnet run -c Release --file eval.cs -- <files>`).
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check`. `tools/test.sh` prints failed names only; details in the newest
  `.superpowers/run/test-core-*.log`. `docs/dforge` needs `git add -f`.

## Next

1. Fix the remaining Mediums in the judge's order, each with a test and its own commit: P03-F2 (LF frames of non-XYB
   images and modular YCbCr: build them, or log an owner choice), P06-F2 (chroma `QuantField[row + sbx]`), P08-F2
   (ICC segments from the synthesised profile; correct the phase 11 Log line), P04-F4 and P08-F1 (charging and
   cancellation), then the tests P09-F1, P09-F3, P10-F1, P10-F2 (loop count: record `num_loops` from jxlinfo and add a
   looping row), P10-F3 (alpha mode on the suite's alpha rows), P10-F4, P10-F5.
2. Send the fix diff to one `dforge:judge-opus` to confirm; run the Verify test line, then the Timing test alone.
3. Write the report (every asked item, owner choices 1-7, the 37 Lows listed), delete this note, log phase 37 done in
   both plans, commit; then phase 38.
