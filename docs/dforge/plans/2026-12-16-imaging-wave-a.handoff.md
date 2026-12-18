# Imaging wave A handoff 64 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add every GPOS lookup type` (`0f9fd5902`); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-44 done; next phase 45 (shaping phase 8).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-7 done; next phase 8: `FeatureVariations`,
  VariationIndex deltas, `kern`, fallback positioning and spaces, vertical runs, the metric budget, the font module's
  metric overloads; Check `test "FullyQualifiedName~Shaping|FullyQualifiedName~Fonts"`, group `extended` passing.
- Owner choices taken in this run (shaping plan Log): 1 (phase 1, floor names the corpus's kern formats), 2 (a `*` case
  may reach a shaping cap), 3 (fonts without outline tables load as `FontFormat.NoOutlines`). Choice 1 sends `kern`
  format 2 and Apple format 3 to phase 8's `KernTableTests` with synthetic fonts.
- Lookup engine in `src/Darkraise/Text/Shaping/OpenType/`: `LookupApplier` (`Substitute`, `Position`),
  `SubstitutionLookups`, `PositioningLookups` (every GPOS type, its lazy sanitize, `PositionFinishOffsets`),
  `ContextLookups`, `ApplyContext` (`ApplySanitizer`, the read-only apply-time checker), `Sanitizer` (`ForApply`),
  `LayoutTable` (`FeatureVariationsOffset` is sanitized but not applied yet). Phase 8's places are marked in
  `ShapingPipeline.PositionPlan` (kern, fallback kern, fallback mark positioning) and `PositioningLookups`' header
  (Device tables: VariationIndex deltas under variations; `ApplyValue` reads past device offsets today).
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*'` into the scratchpad
  (`hb-ot-kern-table.hh`, `hb-ot-shape-fallback.cc`, `hb-ot-layout-common.hh` for Device/VariationDevice and
  FeatureVariations, `hb-ot-font.cc` for vertical origins).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`, `Gpos`; rows from `ShapingCorpusFloorTests.PinnedGroups`).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Fonts"   # phase 8's Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Darkraise.Tests.Fonts"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -E DARKRAISE_CONFORMANCE_GATES=commit,nightly -- timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class "Darkraise.Tests.Shaping.ShapingConformanceTests"   # quick iteration, about 7 s after a build
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
csharpier format <files>
```

## Done and checked

- Shaping phase 7 (GPOS): `ShapingConformanceTests` (Release, both gates) 20 of 20 (`basic` 16, `gsub` 2, `gpos` 2
  rows; 173 commit and 18 nightly `gpos` cases); with the GPOS pass switched off 117 of those 191 failed, so the rows
  test positioning. The wider command above: 3,366 of 3,367 plus 3 of 3 on the framework host, the one failure the
  known `ModuleGuardTests` one; the extended AOT check `Text/Shaping/OpenType` (a GPOS kept whole, one repaired, a mark
  attachment finished) passed under the JIT (`CheckRegistryTests`).
- Shaping phases 1-6: as the shaping plan's Log records with their checks.

## Not verified

- The GPOS apply-time checks (a cursive or matrix anchor that fails and reads as not found), the guards where a 16-bit
  attachment chain leaves a buffer longer than 32,767 glyphs, and the prefix-sum mark offsets over a long mark run have
  no test of their own; phase 13's `ShapingMalformedTests` and peak-input tests are where they belong. The sanitizer's
  repair path and the GDEF blocklist are in the same position since phase 6.
- `darkraise-aot` was not published with NativeAOT here (phase 13 does); vertical metrics are provisional (phase 8).
- No consumer outside `Text/Fonts` switches on `FontFormat`, checked by search in this repository only; other repos
  (darkfoto, the modder) were not searched.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 have no corpus case (owner choice 1, phase 8's `KernTableTests`).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5 (and `FontFormat.cs`
  changed again); the retake after phase 13 covers them.
- `in-house/indic-decompose/1` (indic, nightly) uses a font with no `hhea`/`hmtx`, which the font module still
  requires; phase 10 meets it (HarfBuzz's default advance there is not ported).

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- HarfBuzz Null objects: a Null offset reads as an all-zero structure, an index past an array reads a Null record.
  `ContextLookups.OffsetFrom` and `OffsetArrayItem` return 0 for Null; keep every reader guarding position 0.
- GPOS's load-time sanitize is lazy (`lazy_some_gpos`): anything read past at load must be checked through
  `ApplyContext.ApplySanitizer` before it is read, because `TableReader` throws `MalformedFileException` out of bounds.
  VariationDevice tables reached by phase 8 are such reads (`ValueFormat::get_device` sanitizes on use).
- `GlyphPosition.AttachChain` is 16-bit, as HarfBuzz's.
- hb-shape's `--ned`/`--no-advances` output prints pen plus offset (`hb_buffer_serialize`); the harness does the same.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors (CA2014, CA1068, CA1822); the test project CA1859.
  `AllocationHook` is `Darkraise.IO`.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.

## Next

1. Shaping phase 8: read the plan's D8, D10 and D11 (`MaxMetricWork`) and phase 8's Changes; port `FeatureVariations`
   (at the instance's location rounded to 2.14) and VariationIndex deltas through the font module's item variation
   store (with the token and load budget D8 names), then `kern` (formats per D10), fallback mark positioning and
   spaces (`hb-ot-shape-fallback.cc`), vertical origins (`hb_ot_get_glyph_v_origins`), the font module's internal metric
   overloads with `GlyphWork`.
2. Add `ExtendedRows()`/`Extended` to `ShapingConformanceTests` and `KernTableTests` (OpenType format 2, Apple format 3,
   synthetic fonts, owner choice 1); run the phase Check, fix what the `extended` cases show.
3. Add `Ported` rows for new ported files, run the wider command above, mark phase 8 (wave phase 45) done in both plans
   with its Log line and commit.
