# Imaging wave A handoff 69 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add font fallback and line layout`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-49 done; next phase 50 (shaping phase 13, the
  epic's last build phase; sessions 62-63), then phase 51 (shaping Verify).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-12 done; next phase 13: untrusted input, fuzz,
  documentation (asked 7; D11, D17, D18; acceptance A7, A8, A10). Changes: `tests/Darkraise.Imaging.Testing/Fuzzing/`
  (targets `fuzz.text-shaping` and `fuzz.text-paragraph`), `fuzz/text-*` (seeds, 16-entry `corpus/`), `register.json`,
  `ci.yml`, `ShapingLimitsTests`, `ShapingMalformedTests`, `ShapingThreadingTests`, `ShapingCancellationTests`, peak-input
  tests, `ReadmeUnicodeTests`, `ReadmeShapingTests`, both READMEs, CLAUDE.md. Check: `test "FullyQualifiedName~Shaping|
  FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"` and
  `darkraise-aot` published with NativeAOT under the cap, `--module Text/Unicode --module Text/Shaping`.
- Phase 12's public surface: `FontFallback` (`SelectFont`, -1 for default ignorables), `TextStyleRun`, `TextBlock`
  (`Create`, `BreakLines`), `TextLine`, `LineRun`, `LineOverflow`; internal `ShapingBudget` (a block's one budget) and
  `TextShaper.ShapeWithin` (context range plus budget). Test fonts: `tests/Darkraise.Tests/Shaping/LineFonts.cs`
  (ranges with advances, a `kern` format 0 helper, optional `ShapingLimits` and extra tables).
- Owner choices taken in this run (shaping plan Log): 1, 2, 3 and 4.
- Every HarfBuzz shaper is ported (`Shaping/Shapers/`); `SyllableMachine` has an index-map overload used by the USE.
- HarfBuzz 11.4.5 sources are extracted in the scratchpad only; re-extract: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`,
  `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*' 'harfbuzz-11.4.5/src/gen-*'`
  (phase 13 writes tests and fuzz targets; HarfBuzz's `hb-limits.hh` and `hb-sanitize.hh` are reference only).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`, `Gpos`, `Extended`, `Arabic`, `Indic`, `Use`; rows from
  `ShapingCorpusFloorTests.PinnedGroups`).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Darkraise.Tests.Fonts"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -E DARKRAISE_CONFORMANCE_GATES=commit,nightly -- timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class "Darkraise.Tests.Shaping.ShapingConformanceTests"   # about 7 s after a build
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
csharpier format <files>
```

## Done and checked

- Shaping phase 12: the Check 22 of 22 (Release, both gates); the wider command 3,403 of 3,404 plus 3 of 3 on the
  framework host, the one failure the known `ModuleGuardTests` one; `CheckRegistryTests` ran the extended
  `Text/Shaping` AOT check under the JIT.
- Shaping phases 1-11: as the shaping plan's Log records with their checks.

## Not verified

- `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.
- Uncharged work that phase 13 bounds (shaping plan Log, phases 9-11): VariationIndex delta evaluation, the
  FeatureVariations substitution scan in plan compile, the per-lookup digest of `WouldSubstitute`, Indic's per-consonant
  `WouldSubstitute` calls and the Myanmar syllable sort (`ShapingBuffer.Sort`, quadratic).
- The Arabic `stch` path past the glyph cap, the `MaxMetricWork` cap, the GPOS apply-time checks, the 16-bit
  attachment-chain guards, long mark runs, the sanitizer's repair path and the GDEF blocklist have no test of their own:
  phase 13's `ShapingLimitsTests`, `ShapingMalformedTests` and peak-input tests.
- `darkraise-aot` was not published with NativeAOT here (phase 13 does).
- No consumer outside `Text/Fonts` switches on `FontFormat`, checked in this repository only.
- A face without `hhea`/`hmtx` gives TrueType phantom points advance 0 where HarfBuzz uses upem / 2 (variable fonts only).
- USE shaping is exercised only through the corpus; no hand-written `UseShaper` test (the corpus covers its pauses).
- Uncharged work a security review found in phase 11's commit (shaping plan Log, phase 12): `ThaiShaper`'s NIKHAHIT
  `MergeOutClusters` and `UseShaper.ReorderSyllable`'s merges and moves; phase 13 bounds them with the others.
- `TextBlock` with eight threads calling `BreakLines`, the 10,000-item glyph-multiplying block and the variable or CFF
  metric caps are A7's, phase 13's tests; phase 12 tested only the shared glyph budget and cancellation.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar, thai and hangul shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5 (phase 8 changed the font
  module again); the retake after phase 13 covers them.

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- A `cd` inside a Bash call persists to later calls; use absolute paths or `cd` back to the repository root.
- A new file under `src/Darkraise/Text/Fonts` must be named in `tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs`
  (`FontTargetTests`); a new ported file needs a `PortedFileHeaderTests` row.
- `ShapingBuffer` needs `Metrics = new GlyphMetrics(font, token)` (a required member) wherever one is made.
- `tools/unicode/generate.py` changes need `tools/tests/test_unicode_generate.py`'s output count raised, and
  `UnicodeDataSizeTests` holds the tables within 5 % of 138,219 bytes (142,557 now; about 2,500 bytes of room).
- An internal overload of a public method named in a `cref` makes the cref ambiguous (CS0419, an error): give it
  another name, as `TextShaper.ShapeWithin`.
- `ushort.CompareTo(int)` boxes and throws `ArgumentException`; compare glyph ids as `int`.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed.
- csharpier lays the generated machine tables out one value per line (`UseMachine.cs` is 5,741 lines); harmless.
- The `cases.json` of each shaping corpus is an object whose `cases` list holds `group` and `shaper` per case.

## Next

1. Shaping phase 13: read the shaping plan's D11, D17 and D18, phase 13's Changes, acceptance A7, A8 and A10, and the
   Log's "For phase 13" lines (phases 9, 10, 11 and 12); read `tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs` and
   one existing fuzz target with its `register.json` entry and `fuzz/` folder, and `docs/dforge/gates.md` gate 4.
2. Bound the uncharged work the Log lists (charges to the operation budget, token checks), then write the limits,
   malformed, threading, cancellation and peak-input tests, the two fuzz targets with seeds and corpora, the README
   samples and their tests, and the CLAUDE.md lines; run the phase Check and publish `darkraise-aot`.
3. Mark phase 13 (wave phase 50) done in both plans with its Log line and commit; the campaigns of gate 4 and the push
   run are the owner's (the run never pushes), so Verify reports them as not run.
