# Imaging wave A handoff 58 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `30cc73410` (shaping phase 2); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-39 done. AVIF, HEIC and JPEG XL each have a
  verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1 (Corpora) and 2 (Unicode data) done.
- Next: wave phase 40 = shaping phase 3 (Bidi): UAX #9 written from the specification in `Text/Unicode/`
  (`BidiParagraph.Split`, `BidiParagraph.Create`, `GetVisualRuns`, D3), `BidiConformanceTests` over
  `conformance/unicode` (`BidiTest.txt`, `BidiCharacterTest.txt`, rows of 1,000 lines), `BidiScalingTests`,
  `BidiSplitTests`, `BidiHandWrittenTests`.
- Unicode data: `UnicodeProperties` (internal, `src/Darkraise/Text/Unicode/UnicodeProperties.cs`) gives every property
  the bidi algorithm needs: `GetBidiClass`, `GetBracketType`, `TryGetPairedBracket`, `TryGetMirror`, `IsBidiMirrored`,
  and `TryDecompose` for BD16's canonical equivalents (U+2329/U+232A decompose to U+3008/U+3009). Enums with UCD short
  names in `UnicodePropertyValues.cs`.
- Tables come from `python3 tools/unicode/generate.py` (inputs under `tools/unicode`, pinned in `inputs.json`); never
  edit `*.g.cs` by hand.
- Caches: HarfBuzz 11.4.5's release archive is
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  later shaper phases read its sources with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-ot-*'` into the scratchpad.
  The nightly fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/` (git-ignored).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode.Bidi"   # phase 3's Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode"
python3 tools/unicode/generate.py            # rewrite the tables; --out DIR to compare
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_unicode_generate.py
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
```

## Done and checked

- Shaping phase 2 (`30cc73410`): `tools/unicode/generate.py`, `inputs.json`, seventeen UCD files and three `ms-use`
  files with their licences; `Text/Unicode/` (`.editorconfig`, README, `UnicodeScript.g.cs`, `UnicodeProperties`,
  `ScriptExtensions`, the enums, `Data/*.g.cs`, 138,219 bytes); `UnicodePropertyTests` (every code point against the
  files), `UnicodeDataSizeTests`, `UnicodeLayeringTests`; two AOT checks (212 → 214 in the four workflow lines and
  `CheckRegistryTests`); `PortedFileHeaderTests` rows; notices. Checked: tool test 9 of 9; Release run of
  `Unicode|Darkraise.Tests.Aot|PortedFileHeader` 316 of 317 (the known `ModuleGuardTests` failure), the Unicode
  namespace alone 25 of 25, the new checks under the JIT included.
- USE and Indic tables equal HarfBuzz 11.4.5's at all 1,114,112 code points; HarfBuzz's vowel generator reproduces its
  file from the committed inputs; the derived Full_Composition_Exclusion equals `DerivedNormalizationProps.txt`
  (each checked once in the scratchpad; the shaping plan's Log).

## Not verified

- `darkraise-aot` was not published with NativeAOT here: the two Unicode checks ran under the JIT only. The push run's
  `aot-app` job, or phase 13's local publish, runs them natively.
- `shaping_generate.py` still has no tool test of its own: add `tools/tests/test_shaping_generate.py` (option, feature
  and expectation parsing, `derive_exclusion`, `categorize`, `script_tags`, the committed corpus against the pins) in a
  later phase.
- Two runs of `generate.py shaping` giving the same bytes was not run; the counts were the same over four runs.
- The shaping case `group`s rest on reachable lookups, a superset of those HarfBuzz applies; a later phase whose
  group's theory fails on a case that needs later work fixes the generator and the pinned counts with a Log line.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 have no corpus case (owner choice 1, phase 8's `KernTableTests`).
- Arabic joining types and fallback presentation-form tables are not generated yet: phase 9 ports
  `gen-arabic-table.py` into `tools/unicode/generate.py` (shaping plan Log, phase 2).

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- A new AOT check raises five counts: four `--minimum-expected-checks` lines and `CheckRegistryTests` line 202.
- The test project runs CA1859 as an error: a private method returning a `Dictionary` must say so.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.
- `tools/lfs-pointers.py --gate commit` lists the vorbis references as pointers in this checkout; that predates the run.

## Next

1. Read the shaping plan's D3 and phase 3, then build phase 3 (Bidi) and run its Check.
