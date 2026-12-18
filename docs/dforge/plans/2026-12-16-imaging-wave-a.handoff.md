# Imaging wave A handoff 68 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add the USE, Thai and Hangul shapers`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-48 done; next phase 49 (shaping phase 12).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-11 done; next phase 12: font fallback and lines
  (asked 4, 5; D9 lines, D12 font fallback, D11's `TextBlock` budget and token checks; Changes: `Text/Shaping/`
  `FontFallback`, `TextBlock`, `TextStyleRun`, `TextLine`, `LineRun`, `LineOverflow`, tests `FontFallbackTests`,
  `TextBlockTests`). Check: `test "FullyQualifiedName~Shaping.FontFallback|FullyQualifiedName~Shaping.TextBlock"`.
  Its parts below it are already built: bidi (`Text/Unicode`, phase 3), graphemes, line breaks and script runs (phase 4),
  `TextShaper.Shape`/`GlyphRun` (phases 5-11).
- Owner choices taken in this run (shaping plan Log): 1, 2, 3 and 4.
- Every HarfBuzz shaper is ported (`Shaping/Shapers/`); `SyllableMachine` has an index-map overload used by the USE.
- HarfBuzz 11.4.5 sources are extracted in the scratchpad only; re-extract: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`,
  `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*' 'harfbuzz-11.4.5/src/gen-*'`
  (phase 12 is written from the plan, not ported; HarfBuzz is reference only).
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

- Shaping phase 11: `ShapingConformanceTests` (Release, both gates) 30 of 30 (`use`: 12 commit and 452 nightly running
  cases, Thai, Lao and Hangul among the nightly ones); the wider command 3,381 of 3,382 plus 3 of 3 on the framework
  host, the one failure the known `ModuleGuardTests` one; `CheckRegistryTests` (the AOT check's new Thai and Hangul
  shapes, under the JIT) and `PortedFileHeaderTests` (four new rows) inside it.
- Shaping phases 1-10: as the shaping plan's Log records with their checks.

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
- `ushort.CompareTo(int)` boxes and throws `ArgumentException`; compare glyph ids as `int`.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed.
- csharpier lays the generated machine tables out one value per line (`UseMachine.cs` is 5,741 lines); harmless.
- The `cases.json` of each shaping corpus is an object whose `cases` list holds `group` and `shaper` per case.

## Next

1. Shaping phase 12: read the shaping plan's D9, D11 (the `TextBlock` budget, token checks) and D12, phase 12's
   Changes and the Acceptance lines naming `FontFallbackTests` and `TextBlockTests`; read the public API of
   `Text/Unicode` (bidi, line breaks, graphemes, script runs) and `TextShaper`/`GlyphRun`.
2. Write `FontFallback`, `TextStyleRun`, `TextBlock` (itemization by bidi level, script and font, `BreakLines`),
   `TextLine`, `LineRun` and `LineOverflow` with their tests; run the phase Check.
3. Run the wider command above, mark phase 12 (wave phase 49) done in both plans with its Log line and commit.
