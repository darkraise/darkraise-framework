# Imaging wave A handoff 56 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- `heif-layer:` rule (AVIF D7) for `Codecs/Heif` and its contract files.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `1076601fe` and the report commit; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-37 done. AVIF, HEIC and JPEG XL each have a
  verify report (`…-avif-decode.verify.md`, `…-heic-decode.verify.md`, `…-jpeg-xl-decode.verify.md`); each epic
  plan stays open until the owner accepts its report.
- Next: wave phase 38 = phase 1 (Corpora) of `docs/dforge/plans/2026-12-16-text-shaping.md`: pin HarfBuzz 11.4.5,
  confirm licences, write cases with groups, glyph names and exclusions (its D14); files and Check in that phase.
- libjxl tools and sources stay under `~/.cache/darkraise-conformance/` (not needed for shaping).

## Commands

```bash
tools/test.sh --project core -c Release "FullyQualifiedName~Shaping.ShapingCorpusFloor|FullyQualifiedName~Shaping.ShapingExclusion"   # shaping phase 1's Check
timeout 900 python3 tools/tool-tests.py --jobs 4 <tools/tests/test_*.py touched>
git merge-base --is-ancestor master HEAD && echo ok; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 37 (JPEG XL Verify) done in session 40. Fixed N1, a gray LF frame (`846379300`): row `synth-lf-frame-gray`
  threw before the fix and matches djxl after it. Fixed N5, the judge's new Low (`1076601fe`). Closed P04-F4 and N4
  (`027dda4b0`) and P05-F2 (`575cf1211`) with tests; both budget tests fail when their charge is removed. A second
  dforge:judge-opus confirmed all four. Report `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`.
- Checks behind the report:
  - On `575cf1211`: the Release Verify test line, 25,805 of 25,811 passed. The failures were the two known ones, the
    Timing test, and one `ServeBudgetTests` row that passed on rerun.
  - On `1076601fe`: the JPEG XL rows and `ServeBudgetTests`, 296 of 296; the tool tests (95); gates 1, 3 and 12; and
    the NativeAOT `darkraise-aot --expect v128`, 212 passed with no warning.

## Not verified

- JPEG XL report row 7b: `Worst_seed_runs_within_the_bound` takes 4.5 s when run alone against its 4 s bound. The
  owner decides the bound.
- `ServeBudgetTests.Resampling_bound_covers_its_rentals` (Lanczos3, 300x200 to 1000x667) failed once in the full line
  ("the meter saw nothing"). It passed with its whole class on rerun. Not investigated further.
- CI gates for all three verified epics: push run 5/15/16, scene budgets 13, fuzz campaigns 4, nightly 6/10/14.

## Gaps against the ask

- JPEG XL: owner choice 8 (subsampled modular YCbCr has no reference file), the Timing bound, and the open Lows the
  report lists (P01-F1's call-site test, N2, N3 and 33 more).

## Gotchas

- `git rm` stages a deletion that a later `git commit` takes along, even when other paths were added by name. Commit
  with explicit paths, or check `git show --stat HEAD`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check`.
- `tools/test.sh` prints only the names of failed tests. The details are in the newest
  `.superpowers/run/test-core-*.log`.
- `docs/dforge` needs `git add -f`.
- `fd` is not installed. Use `rg --files` or `find`.

## Next

1. Read `docs/dforge/plans/2026-12-16-text-shaping.md`: its D14 and phase 1. Then build phase 1 (Corpora) and run its
   Check.
