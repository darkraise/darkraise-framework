# Imaging wave A handoff 66 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add the Arabic and Hebrew shapers`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-46 done; next phase 47 (shaping phase 10).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-9 done; next phase 10: Indic, Khmer, Myanmar
  (`Shaping/Shapers/`: the Ragel syllable machines as state tables with a small driver, the header naming the `.rl`
  source; reordering; dotted circle; `hb-ot-shaper-syllabic.cc`; the Indic tables are already generated in
  `Text/Unicode/Data/IndicCategoryTable.g.cs` and `IndicCategories.g.cs`, read through
  `UnicodeProperties.GetIndicCategories`). Check `test "FullyQualifiedName~Shaping"`, group `indic` passing (new
  `Indic` theory in `ShapingConformanceTests`, as `Arabic` was added; `indic` has 36 commit and 278 nightly cases).
- Owner choices taken in this run (shaping plan Log): 1 (phase 1, floor names the corpus's kern formats), 2 (a `*` case
  may reach a shaping cap), 3 (fonts without outline tables load as `FontFormat.NoOutlines`).
- Phase 9's pieces: `Shapers/ArabicShaper.cs` (`CreatePlan`, `SetupMasks`, `HasArabicJoining` static for phase 11's
  USE), `Shapers/ArabicFallback.cs` (synthesized GSUB run by `LookupApplier.SubstituteSynthesized`),
  `Shapers/HebrewShaper.cs`; `ShaperSelection.For` maps Arabic and Hebrew, everything else still to the default shaper.
  The shaper hooks are on `ComplexShaper` (`CollectFeatures`, `OverrideFeatures`, `CreateData`, `PreprocessText`,
  `SetupMasks`, `ReorderMarks`, `Decompose`/`Compose`, `PostprocessGlyphs`; pauses through `FeatureMapBuilder.AddGsubPause`).
  Per-glyph shaper bytes are `GlyphInfo.ShaperCategory`/`ShaperPosition` (HarfBuzz's var2 category/auxiliary bytes);
  `GlyphInfo.Syllable` is the syllable byte.
- HarfBuzz 11.4.5 sources are extracted in this session's scratchpad only; re-extract: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`,
  `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*' 'harfbuzz-11.4.5/src/gen-*'` into the
  scratchpad (`hb-ot-shaper-indic*.{cc,hh}`, `hb-ot-shaper-indic-machine.hh` and `.rl`, `hb-ot-shaper-khmer*`,
  `hb-ot-shaper-myanmar*`, `hb-ot-shaper-syllabic.*`).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`, `Gpos`, `Extended`, `Arabic`; rows from
  `ShapingCorpusFloorTests.PinnedGroups`).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"   # phase 9's Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Darkraise.Tests.Fonts"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -E DARKRAISE_CONFORMANCE_GATES=commit,nightly -- timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class "Darkraise.Tests.Shaping.ShapingConformanceTests"   # quick iteration, about 7 s after a build
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
csharpier format <files>
```

## Done and checked

- Shaping phase 9: `ShapingConformanceTests` (Release, both gates) 24 of 24 (`arabic` 10 commit and 151 nightly
  cases); the Shaping and AOT filters on a fresh build 830 of 831; `CheckRegistryTests` 219 of 219; the generator's tool
  test 10 of 10; the wider command 3,374 of 3,375 plus 3 of 3 on the framework host; the one failure each time the
  known `ModuleGuardTests` one. The generated Arabic tables equalled HarfBuzz's `hb-ot-shaper-arabic-table.hh` in full.
- Shaping phases 1-8: as the shaping plan's Log records with their checks.

## Not verified

- `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.
- Phase 8's unbudgeted work found by a security review (shaping plan Log, phase 9): VariationIndex delta evaluation
  costs the store's region count uncharged, and the FeatureVariations substitution scan in plan compile is uncharged;
  phase 13 bounds both.
- The Arabic `stch` path past the glyph cap (copies capped one past `MaxLength`, refused by `Ensure`) has no test of its
  own: phase 13's limits tests.
- The `MaxMetricWork` cap, the GPOS apply-time checks, the 16-bit attachment-chain guards, long mark runs, the
  sanitizer's repair path and the GDEF blocklist have no test of their own: phase 13's `ShapingLimitsTests`,
  `ShapingMalformedTests` and peak-input tests.
- `darkraise-aot` was not published with NativeAOT here (phase 13 does).
- No consumer outside `Text/Fonts` switches on `FontFormat`, checked in this repository only.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5 (phase 8 changed the font
  module again); the retake after phase 13 covers them.
- `in-house/indic-decompose/1` (indic, nightly) uses a font with no `hhea`/`hmtx`, which the font module still
  requires; phase 10 meets it.

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- A new file under `src/Darkraise/Text/Fonts` must be named in `tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs`
  (`FontTargetTests`).
- `ShapingBuffer` needs `Metrics = new GlyphMetrics(font, token)` (a required member) wherever one is made.
- HarfBuzz Null objects: a Null offset reads as an all-zero structure; keep every reader guarding position 0. GPOS's
  load-time sanitize is lazy: check through `ApplyContext.ApplySanitizer` before reading past it.
- `tools/unicode/generate.py` changes need `tools/tests/test_unicode_generate.py`'s output count raised, and
  `UnicodeDataSizeTests` holds the tables within 5 % of 138,219 bytes (142,557 now; about 2,500 bytes of room).
- `ushort.CompareTo(int)` boxes and throws `ArgumentException`; compare glyph ids as `int`.
- hb-shape's `--ned`/`--no-advances` output prints pen plus offset; the harness does the same.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed.

## Next

1. Shaping phase 10: re-extract the HarfBuzz sources; read the plan's D7 and phase 10's Changes; port
   `hb-ot-shaper-syllabic.cc`, the Indic shaper with its machine (state tables plus a driver), then Khmer and Myanmar
   (and Myanmar Zawgyi's trivial shaper, if `ShaperKind.MyanmarZawgyi` needs one); map them in `ShaperSelection.For`.
2. Add `IndicRows()`/`Indic` to `ShapingConformanceTests`; run the phase Check, fix what the `indic` cases show;
   `in-house/indic-decompose/1` needs a font without `hhea`/`hmtx` to load (gap below).
3. Add `Ported` rows, run the wider command above, mark phase 10 (wave phase 47) done in both plans with its Log line
   and commit.
