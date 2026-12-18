# Imaging wave A handoff 61 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add the shaping core and default shaper` (shaping phase 5); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-42 done. AVIF, HEIC and JPEG XL each have a
  verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-5 done. Next: wave phase 43 = shaping phase 6
  (GDEF and GSUB): HarfBuzz's sanitizer, full `GDEF`, the common tables of `hb-ot-layout-common.hh` (Coverage, the
  rest of ClassDef, FeatureVariations headers), the context and chaining engine of `hb-ot-layout-gsubgpos.hh`, every
  `GSUB` type, `FeatureMap` stages applied (`hb_ot_map_t::substitute`, `apply`); Check: groups `basic` and `gsub`. The
  plan warns phase 6 may need a handoff mid-phase (about 430 KB of HarfBuzz source).
- Shaping module (`src/Darkraise/Text/Shaping/`, README there): public `ShapingFont`, `TextShaper`, `ShapingOptions`,
  `FontFeature`, `GlyphRun`, `ShapedGlyph(Flags)`, `ShapingLimits`, `ShapingWarning`, `ShapingDirection`,
  `ShapingClusterLevel`, `ShapingFlags`; internal port of HarfBuzz: `ShapingBuffer` (hb-buffer), `GlyphInfo`/
  `UnicodeProps` (hb-ot-layout.hh), `ShapingPipeline` (hb_ot_shape_internal), `Normalizer`, `FeatureMap`/
  `FeatureMapBuilder` (hb-ot-map), `ShapePlan`/`ShapePlanner`, `OpenTypeTags` (+ `.g.cs`), `NominalGlyphs` (cmap
  choice), `UnicodeFunctions`, `Directions`; `Shapers/` (`ComplexShaper` hooks, `DefaultShaper`, `ShaperSelection`:
  every kind categorized, all run the default shaper until their phase); `OpenType/` (`TableReader`,
  `ClassDefinition`, `GlyphDefinitionTable`, `LayoutTable`). GSUB/GPOS lookups are not applied yet: the pipeline's
  `SubstitutePlan` stops after the glyph classes, and `PositionPlan` does only zero-width marks and default ignorables.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*'` into the scratchpad
  (`OT/Layout/GSUB/*.hh`, `OT/Layout/Common/*.hh` hold the lookups). Every ported file opens with the five-line origin
  header and gets a `PortedFileHeaderTests.Ported` row (the `Text/Shaping/…` rows are at the end of the list).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (add `GsubRows()`/`Gsub` beside `BasicRows()`/`Basic` for phase 6).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"   # the phase Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader"
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
python3 tools/shaping/port_harfbuzz_tables.py <harfbuzz-11.4.5.tar.xz>   # rewrites OpenTypeLanguageTags.g.cs and ArabicPuaMap.g.cs
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build src/Darkraise/Darkraise.csproj -c Release -m:2 --disable-build-servers -nologo -v q
csharpier format <files>
```

## Done and checked

- Shaping phase 5 (this note's parent commit): Release run of `Shaping|Unicode|Darkraise.Tests.Aot|PortedFileHeader`
  1,552 of 1,553, the one failure the known `ModuleGuardTests` (`Models/Editing`); `ShapingConformanceTests.Basic`
  16 of 16 rows (3,698 commit and 12 nightly cases); `FontFeatureTests`, `ShapingLayeringTests` pass; AOT checks
  `Text/Shaping`, `Text/Shaping/Shapers`, `Text/Shaping/OpenType` pass under the JIT (`CheckRegistryTests`, counts
  217 in `ci.yml`, `portable-tests.yml` and `CheckRegistryTests`).
- The Mac Roman table in `NominalGlyphs` was compared entry by entry with HarfBuzz's (128 of 128 equal).
- Shaping phases 1-4: as the shaping plan's Log records with their checks.

## Not verified

- `darkraise-aot` was not published with NativeAOT here: the `Text/Unicode` and `Text/Shaping*` checks ran under the
  JIT only. The push run's `aot-app` job, or phase 13's local publish, runs them natively.
- Vertical advances and origins are provisional (shaping plan Log, phase 5) and untested by any case; phase 8 ports
  `hb_ot_get_glyph_v_origins` and its metric budget.
- `shaping_generate.py` and `tools/shaping/port_harfbuzz_tables.py` have no tool tests; running the latter twice was
  not compared byte for byte.
- Two runs of `generate.py shaping` giving the same bytes was not run; the counts were the same over four runs.
- The shaping case `group`s rest on reachable lookups (a superset of those HarfBuzz applies); a later group's theory
  that fails on a case needing later work fixes the generator and the pinned counts with a Log line.
- Shard time: the shaping and Unicode rows add to the push run's `Test (4/4)` step; measured only in Verify against
  the 281 s bound.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 have no corpus case (owner choice 1, phase 8's `KernTableTests`).
- Arabic joining types and fallback presentation-form tables are not generated yet: phase 9 ports
  `gen-arabic-table.py` into `tools/unicode/generate.py`.
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5 (`CharacterMap.cs` is a
  hashed source); the retake after phase 13 that the shaping plan's Gates list covers them.

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- A new AOT check raises five counts: four `--minimum-expected-checks` lines and `CheckRegistryTests`.
- `src/Darkraise` runs `latest-recommended` analyzers as errors: CA2014 (no `stackalloc` in a loop), CA1068
  (`CancellationToken` last, private methods too), CA1822 (an internal property returning a constant must read
  instance data). The test project runs CA1859 as an error too.
- `CharacterMap.TryGetGlyph` refuses glyph ids past the glyph count; HarfBuzz does not, so the shaper uses the internal
  `TryGetUncheckedGlyph`. Any further change under `src/Darkraise/Text/Fonts` is checked against `FontRun`'s hashed
  source list (`tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs`).
- HarfBuzz's `hb-shape` clusters count code points of the item (the pre-context excluded); `ShapingConformanceTests`
  converts back from this API's UTF-16 indices of the whole text.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.
- `tools/lfs-pointers.py --gate commit` lists the vorbis references as pointers in this checkout; that predates the run.

## Next

1. Read the shaping plan's D8, D11 and phase 6, extract HarfBuzz's `hb-ot-layout-gsubgpos.hh`, `hb-ot-layout-common.hh`,
   `hb-sanitize.hh`, `OT/Layout/GDEF/GDEF.hh` and `OT/Layout/GSUB/*.hh`, then build phase 6 (sanitizer, GDEF, the
   context engine, every GSUB type) and run its Check: groups `basic` and `gsub`.
