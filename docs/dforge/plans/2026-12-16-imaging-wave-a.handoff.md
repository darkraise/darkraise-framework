# Imaging wave A handoff 57 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `acd076cf0` (shaping phase 1); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-38 done. AVIF, HEIC and JPEG XL each have a
  verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phase 1 (Corpora) done in session 41.
- Next: wave phase 39 = shaping phase 2 (Unicode data): `tools/unicode/generate.py` with `tools/unicode/inputs.json`
  pinning the eighteen UCD 16.0 files and the three `ms-use` files (D2), the `Text/Unicode/Data/*.g.cs` tables,
  `UnicodeScript`, the folder's `.editorconfig` and README, the three Unicode tests, notices and the AOT check.
- Caches: HarfBuzz 11.4.5's release archive unpacked at `~/.cache/darkraise-conformance/shaping-harfbuzz-0f052eb4ab01d8ba/`
  (its `src/ms-use/` holds the three Microsoft files; `src/gen-use-table.py`, `gen-indic-table.py` and
  `gen-vowel-constraints.py` are in the archive, which `shaping_generate.unpacked_harfbuzz` extracts only partly:
  `test/shape/`, `src/ms-use/`, `COPYING`). The UCD files `UnicodeData.txt`, `Scripts.txt` and
  `PropertyValueAliases.txt` 16.0.0 are cached by SHA-256 (pins in `shaping_generate.UCD_INPUTS`). The fontTools
  4.69.1 environment is `fonts_generate.make_venv()`'s.
- The nightly fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/` (git-ignored).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping.ShapingCorpusFloor|FullyQualifiedName~Shaping.ShapingExclusion"   # phase 1's Check
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
timeout 900 python3 tools/tool-tests.py --jobs 4 <tools/tests/test_*.py touched>
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode"   # phase 2's Check, with tools/tests/test_unicode_generate.py
```

## Done and checked

- Shaping phase 1 (`acd076cf0`): `tools/conformance/shaping_generate.py` writes `conformance/unicode`,
  `conformance/shaping` (4,855 cases, 275 fonts, 4.96 MB) and `conformance/shaping-nightly` (1,104 cases, 181 fonts
  from the pinned archive); register entries, `.gitignore`, `generate.py` FORMATS (`shaping-nightly`, `shaping`,
  `unicode`), the conformance README section and the notices. Checked: the phase's Check, 461 of 461 (Release, both
  gates); tool tests for the touched files, 105 of 105; gate 3 reports nothing pending; the corpus files are committed
  as LFS pointers (`git show HEAD:<file>`).
- Exclusions 665 (panel counted 651; the 14 more are `directwrite.tests` and `kbts.tests`), owner choice 1 (the
  floor's `kern` formats), the shapers with no commit-gate case and the group counts are in the shaping plan's Log.

## Not verified

- `shaping_generate.py` has no tool test of its own (the repository keeps one per generator, such as
  `test_fonts_generate.py`): add `tools/tests/test_shaping_generate.py` (option, feature and expectation parsing,
  `derive_exclusion`, `categorize`, `script_tags`, the committed corpus against the pins) in a later phase.
- Two runs giving the same bytes (`generate.py shaping --verify <new> <committed>`) was not run; the counts were the same
  over four runs.
- The case `group`s rest on reachable lookups, a superset of those HarfBuzz applies; a later phase whose group's
  theory fails on a case that needs later work fixes the generator and the pinned counts with a Log line.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 have no corpus case (owner choice 1, phase 8's `KernTableTests`).

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check`.
- The test project runs CA1859 as an error: a private method returning a `Dictionary` must say so.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.
- `tools/lfs-pointers.py --gate commit` lists the vorbis references as pointers in this checkout; that predates the run.

## Next

1. Read the shaping plan's D1, D2 and phase 2, then build phase 2 (Unicode data) and run its Check.
