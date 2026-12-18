# Imaging wave A handoff 65 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add variations, kern and fallbacks`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-45 done; next phase 46 (shaping phase 9).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-8 done; next phase 9: Arabic and Hebrew
  (`Shaping/Shapers/`: the Arabic family with `stch`, the fallback presentation-form writer for fonts without `GSUB`,
  Hebrew); D2's note: Arabic joining types and the fallback tables (`gen-arabic-table.py`) are phase 9's, extending
  `tools/unicode/generate.py`. Check `test "FullyQualifiedName~Shaping"`, group `arabic` passing (new `Arabic`
  theory in `ShapingConformanceTests`, as `Extended` was added).
- Owner choices taken in this run (shaping plan Log): 1 (phase 1, floor names the corpus's kern formats), 2 (a `*` case
  may reach a shaping cap), 3 (fonts without outline tables load as `FontFormat.NoOutlines`).
- Phase 8's pieces: `ShapingFont` (2.14 coordinates, `Deltas`, `GsubVariations`/`GposVariations`, `Kern`),
  `OpenType/VariationDeltas`, `OpenType/KernTable`, `GlyphMetrics` (one per `Shape` call, on `ShapingBuffer.Metrics`),
  `ShapingFallback`; font module: `MetricWork`, `ExtentBox`, the `InstanceData`/`FontInstance` metric overloads.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*'` into the scratchpad
  (`hb-ot-shaper-arabic.cc`, `hb-ot-shaper-arabic-fallback.hh`, `hb-ot-shaper-arabic-joining-list.hh`,
  `hb-ot-shaper-hebrew.cc`, `gen-arabic-table.py` from the archive's `src/`).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`, `Gpos`, `Extended`; rows from `ShapingCorpusFloorTests.PinnedGroups`;
  `arabic` has 10 commit and 151 nightly cases).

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

- Shaping phase 8: `ShapingConformanceTests` (Release, both gates) 22 of 22 (`extended` 136 commit and 158 nightly
  cases, 97 of which failed before the phase); `KernTableTests` 4 of 4; the wider command above 3,372 of 3,373 plus 3
  of 3 on the framework host, the one failure the known `ModuleGuardTests` one.
- Shaping phases 1-7: as the shaping plan's Log records with their checks.

## Not verified

- VariationIndex deltas: their only cases (`text-rendering-tests/GPOS-5/2-6`) are in the `arabic` group; phase 9's
  rows check them. `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.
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
- `ushort.CompareTo(int)` boxes and throws `ArgumentException`; compare glyph ids as `int`.
- hb-shape's `--ned`/`--no-advances` output prints pen plus offset; the harness does the same.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed.

## Next

1. Shaping phase 9: read the plan's D7 (Arabic family, `stch`, fallback shaping) and phase 9's Changes; extend
   `tools/unicode/generate.py` for joining types and the fallback tables, port `hb-ot-shaper-arabic.cc` with its
   fallback writer (GSUB single and ligature subtables for the same engine) and `hb-ot-shaper-hebrew.cc`.
2. Add `ArabicRows()`/`Arabic` to `ShapingConformanceTests`; run the phase Check, fix what the `arabic` cases show
   (GPOS-5 there checks VariationIndex deltas).
3. Add `Ported` rows, run the wider command above, mark phase 9 (wave phase 46) done in both plans with its Log line
   and commit.
