# Imaging wave A handoff 67 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add the Indic, Khmer and Myanmar shapers` and `fix(shaping): guard the Arabic post-context step`;
  nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-47 done; next phase 48 (shaping phase 11).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-10 done; next phase 11: USE, Thai, Lao, Hangul
  (`Shaping/Shapers/`: `hb-ot-shaper-use.cc` with its machine `hb-ot-shaper-use-machine.rl`/`.hh`,
  `hb-ot-shaper-thai.cc`, `hb-ot-shaper-hangul.cc`; the vowel constraints are already ported, `VowelConstraints`,
  for USE's preprocessing; USE categories through `UnicodeProperties.GetUseCategory`). Check
  `test "FullyQualifiedName~Shaping"`: every group passes (add the remaining groups' theories to
  `ShapingConformanceTests` as `Indic` was added; groups in `ShapingCorpus.Groups`).
- Owner choices taken in this run (shaping plan Log): 1, 2, 3, and 4 (phase 10: an sfnt without `hhea`/`hmtx` loads
  with no horizontal metrics; shaping uses upem / 2).
- Phase 10's pieces: `Shapers/SyllableMachine.cs` (Ragel's flat-table exec loop, reads `GlyphInfo.ShaperCategory`;
  the USE machine iterates only non-ignorable glyphs in HarfBuzz, so phase 11 needs a driver variant or an index map),
  `IndicMachine`/`KhmerMachine`/`MyanmarMachine` (tables lifted by the scratch script below; each with an action table
  of six forms), `Syllabic` (dotted circles, `NextSyllable`, `FindSyllables`), `IndicShaper` (`OtPosition` constants,
  `Flag`), `KhmerShaper`, `MyanmarShaper` + `MyanmarZawgyiShaper`, `VowelConstraints`;
  `LookupApplier.WouldSubstitute` (hb_ot_layout_lookup_would_substitute, with the per-lookup digest cached by
  `LayoutTable.GetLookupDigest`); `FeatureMap.GetFeatureStage`.
- The table lifter: `/var/tmp/claude/claude-0/s/828930315218/scratchpad/gen/machines.py <hb src> <out dir>` (scratch, may
  be gone; it parses `_<m>_syllable_machine_*` arrays and the action switch; add a USE entry by the same pattern).
- HarfBuzz 11.4.5 sources are extracted in the scratchpad only; re-extract: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`,
  `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*' 'harfbuzz-11.4.5/src/gen-*'`.
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`, `Gpos`, `Extended`, `Arabic`, `Indic`; rows from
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

- Shaping phase 10: `ShapingConformanceTests` (Release, both gates) 27 of 27 (`indic` 36 commit and 278 nightly cases:
  151 Indic, 119 Khmer, 7 Myanmar, 1 Zawgyi); the wider command 3,378 of 3,379 plus 3 of 3 on the framework host, the one
  failure the known `ModuleGuardTests` one; `SfntTests` (the new no-`hhea`/`hmtx` theory) and `PortedFileHeaderTests`
  (nine new rows) inside it.
- The Arabic post-context fix: `ArabicShaperTests` failed (index -1) before it and passes after; `ShapingConformanceTests`
  24 of 24 then.
- Shaping phases 1-9: as the shaping plan's Log records with their checks.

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
- The per-lookup digest of `WouldSubstitute` is uncharged (once per lookup and font): phase 13's limits.
- The AOT check `Text/Shaping/Shapers` does not shape Indic, Khmer or Myanmar text (counts unchanged).
- A face without `hhea`/`hmtx` gives TrueType phantom points advance 0 where HarfBuzz uses upem / 2 (variable fonts only).

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5 (phase 8 changed the font
  module again); the retake after phase 13 covers them.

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
- csharpier lays the generated machine tables out one value per line (`IndicMachine.cs` is 8,109 lines); harmless, a
  `// csharpier-ignore` on the table initializers would compact them if wanted.
- A pause that inserts glyphs (dotted circles) works through `ClearOutput`/`OutputInfo`/`Sync`; `Sync` copies
  `Len - Idx`, so a loop that consumes one glyph too many fails with a negative `Array.Copy` length.

## Next

1. Shaping phase 11: re-extract the HarfBuzz sources; read the plan's D7 and phase 11's Changes; port the USE shaper
   (`hb-ot-shaper-use.cc`, its machine through `SyllableMachine` or a variant that skips what HarfBuzz's iterator
   skips), Thai and Lao (`hb-ot-shaper-thai.cc`, including its PUA fallback) and Hangul; map them in
   `ShaperSelection.For`.
2. Add the remaining groups' theories to `ShapingConformanceTests`; run the phase Check (every group passes); fix what
   the cases show.
3. Add `Ported` rows, run the wider command above, mark phase 11 (wave phase 48) done in both plans with its Log line
   and commit.
