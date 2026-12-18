# Imaging wave A handoff 59 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `e984c5b3c` (shaping phase 3); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-40 done. AVIF, HEIC and JPEG XL each have a
  verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1 (Corpora), 2 (Unicode data) and 3 (Bidi) done.
- Next: wave phase 41 = shaping phase 4 (Graphemes, line breaks, script runs): D4, written from UAX #29, #14 and #24 in
  `Text/Unicode/` (`Graphemes.Enumerate`, `LineBreaks.Enumerate` giving `LineBreakOpportunity(int Index, bool
  Mandatory)`, `ScriptRuns.Enumerate`), each an allocation-free enumerator with a `CancellationToken` checked every
  4,096 code units; `GraphemeConformanceTests` and `LineBreakConformanceTests` over `conformance/unicode`
  (`GraphemeBreakTest.txt`, `LineBreakTest.txt`, rows of 1,000 lines), `ScriptRunTests`, `UnicodeScalingTests`.
- Unicode data: `UnicodeProperties` (internal) gives `GetLineBreakClass`, `IsEastAsianWide`, `IsUnassignedPictographic`,
  `GetGraphemeClusterBreak`, `GetIndicConjunctBreak`, `IsExtendedPictographic`, `GetScript`, `GetScriptExtensions`,
  `GetGeneralCategory`; enums with UCD short names in `UnicodePropertyValues.cs`. Tables come from
  `python3 tools/unicode/generate.py`; never edit `*.g.cs` by hand.
- Bidi (phase 3): `BidiParagraph` (`Split`, `Create`, `Levels`, `GetVisualRuns`, `TryGetMirror`), `BidiRun`,
  `BidiDirection`, `TextRange(Start, Length)` (public, meant for the later enumerators too); the algorithm is the
  internal `BidiResolver` on code points, L2 is `BidiReordering`. `BidiConformanceTests` holds the conformance-row
  pattern phase 4 can copy: pinned data-line counts, `TheoryDataRow<int>` rows of 1,000, `MetadataCorpus.SourceAvailability`
  for the skip or fail, first 20 failures reported.
- Caches: HarfBuzz 11.4.5's release archive is
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  later shaper phases read its sources with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-ot-*'` into the scratchpad.
  The nightly fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/` (git-ignored).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode"   # phase 4's Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode.Bidi"
python3 tools/unicode/generate.py            # rewrite the tables; --out DIR to compare
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_unicode_generate.py
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
csharpier format <files>
```

## Done and checked

- Shaping phase 3 (`e984c5b3c`): UAX #9 in `Text/Unicode/` (P1-P3, X1-X10, W1-W7, N0-N2, I1-I2, L1-L2, L4 through
  `TryGetMirror`); `BidiConformanceTests` (every line of both files, 492 rows), `BidiSplitTests` (P1, and exactly the
  seven Bidi_Class B characters split, checked against `DerivedBidiClass.txt`), `BidiHandWrittenTests` (Adlam and
  Hanifi Rohingya, lone surrogates, several lines, L1 with BN and isolates, arguments, cancellation),
  `BidiScalingTests` (constant 96, worst measured 80); README section; the `Text/Unicode` AOT check also reorders one
  paragraph. Checked: Release `Unicode.Bidi` 617 of 617 after formatting; `Unicode|Darkraise.Tests.Aot|PortedFileHeader`
  933 of 934 (the known `ModuleGuardTests` failure).
- Shaping phase 2 (`30cc73410`): Unicode 16.0 tables and properties, checked as handoff 58 recorded (tool test 9 of
  9, every code point against the files).

## Not verified

- `darkraise-aot` was not published with NativeAOT here: the `Text/Unicode` checks (bidi included) ran under the JIT
  only. The push run's `aot-app` job, or phase 13's local publish, runs them natively.
- `shaping_generate.py` still has no tool test of its own: add `tools/tests/test_shaping_generate.py` (option, feature
  and expectation parsing, `derive_exclusion`, `categorize`, `script_tags`, the committed corpus against the pins) in a
  later phase.
- Two runs of `generate.py shaping` giving the same bytes was not run; the counts were the same over four runs.
- The shaping case `group`s rest on reachable lookups, a superset of those HarfBuzz applies; a later phase whose
  group's theory fails on a case that needs later work fixes the generator and the pinned counts with a Log line.
- Shard time: the bidi rows add to the push run's `Test (4/4)` step (each BidiTest row takes a few ms; the whole
  Unicode namespace ran in seconds here); measured only in Verify against the 281 s bound.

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
- The test project runs CA1859 as an error: a private method or `Lazy` returning a `List` must say `List`.
- In `src/Darkraise`, CS0419 is an error: an internal overload with the public method's name makes its `<see cref>`
  ambiguous, so give internal variants their own names (`CreateCounting`, `GetVisualRunsCounting`).
- Count a Unicode test file's data lines in the test itself, not with a shell grep: a grep pattern undercounted
  `BidiTest.txt` by one.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.
- `tools/lfs-pointers.py --gate commit` lists the vorbis references as pointers in this checkout; that predates the run.

## Next

1. Read the shaping plan's D4 and phase 4, then build phase 4 (graphemes, line breaks, script runs) and run its Check.
