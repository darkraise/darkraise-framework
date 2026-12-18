# Imaging wave A handoff 60 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `75af2b4cd` (shaping phase 4); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-41 done. AVIF, HEIC and JPEG XL each have a
  verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-4 done (corpora, Unicode data, bidi,
  graphemes/line breaks/script runs).
- Next: wave phase 42 = shaping phase 5 (Shaping core, D5-D7, D11, D13): the new `src/Darkraise/Text/Shaping/` module
  (`.editorconfig` with CS1591 as error, `ShapingFont`, `TextShaper`, `ShapingOptions`, `FontFeature`, `GlyphRun`,
  `ShapedGlyph`, `ShapingLimits`, `ShapingWarning`), the default shaper, HarfBuzz's buffer, cmap mapping with
  variation selectors, normalizer, tags, feature selection, plan cache, glyph flags and default ignorables, no lookup
  applied yet; `ShapingLayeringTests`, `FontFeatureTests`, AOT checks `Text/Shaping` and `Shaping/Shapers` (five
  counts rise, see Gotchas); Check: group `basic` of `ShapingConformanceTests` passes.
- Unicode module (phases 2-4, `Text/Unicode/`): `UnicodeProperties` (internal) gives every property the shaper needs
  (`GetGeneralCategory`, `GetCombiningClass`, `TryDecompose`, `TryCompose`, `GetScript`, `GetScriptExtensions`,
  `GetUseCategory`, `GetIndicCategories`, `GetVowelConstraints`, ...); public `BidiParagraph`, `Graphemes.Enumerate`,
  `LineBreaks.Enumerate` (`LineBreakOpportunity`), `ScriptRuns.Enumerate` (`ScriptRun`), `TextRange`, `UnicodeScript`
  (ISO 15924 tags as big-endian values, as `hb_script_t`); `Utf16.Read` (internal) reads a code point. Tables come
  from `python3 tools/unicode/generate.py`; never edit `*.g.cs` by hand.
- HarfBuzz 11.4.5 sources: the release archive is
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract what a phase ports with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*'` into the scratchpad. Every
  ported file carries the origin header `PortedFileHeaderTests` checks (look at an existing ported file, e.g. the
  JPEG XL or HEIC ones, for its form). The nightly fonts are materialized in
  `tests/assets/verification/conformance/shaping-nightly/cases/` (git-ignored); the corpus loader is
  `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`.

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"   # phase 5's Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader"
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build src/Darkraise/Darkraise.csproj -c Release -m:2 --disable-build-servers -nologo -v q
csharpier format <files>
```

## Done and checked

- Shaping phase 4 (`75af2b4cd`): `Graphemes`, `LineBreaks` and `ScriptRuns` in `Text/Unicode/`, allocation-free
  enumerators written from UAX #29, #14 and #24; `GraphemeConformanceTests` (1,093 lines, 2 rows),
  `LineBreakConformanceTests` (16,672 lines, 17 rows), hand-written cases in both and in `ScriptRunTests`,
  `UnicodeScalingTests` (constants 4, 4 and 80 against 2.0, 2.0 and 65 measured); README section "Segmentation"; the
  `Text/Unicode` AOT check enumerates all three. Checked: Release `Unicode|Darkraise.Tests.Aot|PortedFileHeader`
  1,008 of 1,009 (the known `ModuleGuardTests` failure).
- Shaping phases 1-3: as the shaping plan's Log records with their checks.

## Not verified

- `darkraise-aot` was not published with NativeAOT here: the `Text/Unicode` checks (bidi, clusters, line breaks,
  script runs) ran under the JIT only. The push run's `aot-app` job, or phase 13's local publish, runs them natively.
- `shaping_generate.py` still has no tool test of its own: add `tools/tests/test_shaping_generate.py` (option, feature
  and expectation parsing, `derive_exclusion`, `categorize`, `script_tags`, the committed corpus against the pins) in a
  later phase.
- Two runs of `generate.py shaping` giving the same bytes was not run; the counts were the same over four runs.
- The shaping case `group`s rest on reachable lookups, a superset of those HarfBuzz applies; a later phase whose
  group's theory fails on a case that needs later work fixes the generator and the pinned counts with a Log line.
- Shard time: the bidi, grapheme and line break rows add to the push run's `Test (4/4)` step; measured only in Verify
  against the 281 s bound (the whole Unicode namespace runs in seconds here).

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

1. Read the shaping plan's D5-D7, D11, D13 and phase 5, extract HarfBuzz 11.4.5's buffer, normalizer, tag and
   plan sources, then build phase 5 (shaping core, group `basic`) and run its Check.
