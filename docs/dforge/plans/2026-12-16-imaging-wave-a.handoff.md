# Imaging wave A handoff 62 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): add the sanitizer, GDEF and GSUB engine` (shaping phase 6, first half); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-42 done, phase 43 (shaping phase 6) in progress.
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-5 done; phase 6 half built (its Log has the
  build decisions so far).
- Phase 6 code in `src/Darkraise/Text/Shaping/OpenType/`: `Sanitizer` (hb-sanitize.hh: `Run` with the 32-edit
  writable retry, `Offset16/24/32`, `Offset16Array`, `CheckArray16`), `SetDigest` (hb-set-digest.hh), `Coverage`,
  `ClassDefinition.Sanitize`, `GlyphDefinitionTable` (full GDEF sanitize, blocklist, mark sets), `LayoutTable`
  (GSUBGPOS sanitize with `LookupSanitizer`, FeatureParams, FeatureVariations; lookup accessors), `ApplyContext`
  (hb_ot_apply_context_t, `SkippingIterator`, `MatchFunc`, `LigatureProps`), `ContextLookups` (match_input,
  ligate_input, backtrack, lookahead, apply_lookup, context and chain context formats 1-3 with rule-set fast paths and
  their sanitize), `SubstitutionLookups` (GSUB types 1-8, recursion, sanitize), `LookupApplier` (hb_ot_map_t::apply for
  GSUB). `ShapingPipeline.SubstitutePlan` calls `LookupApplier.Substitute`; `ShapingFont` sanitizes GSUB, GPOS (lists
  only, subtables accepted until phase 7) and GDEF.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*'` into the scratchpad.
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests`.

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"   # the phase Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader"
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
csharpier format <files>
```

## Done and checked

- The phase 6 engine commit: `src/Darkraise` and `tests/Darkraise.Tests` build in Release with no error;
  `test "FullyQualifiedName~Shaping"` (Release, both gates, `--no-build` after that build) 541 of 541, so group `basic`
  still passes with GSUB applied.
- Shaping phases 1-5: as the shaping plan's Log records with their checks.

## Not verified

- Group `gsub` has no theory yet, so no GSUB lookup has been checked against HarfBuzz's expectations.
- The sanitizer's repair path (a neutered offset, the second pass, the 32-edit cap) and the GDEF blocklist have no
  test; the AOT check `Text/Shaping/OpenType` was updated (`ShapingChecks.Tables`) but not run.
- `darkraise-aot` was not published with NativeAOT here; vertical metrics are provisional (phase 8).
- `PortedFileHeaderTests` was not run with the seven new ported files, which have no `Ported` rows yet.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar and thai shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 have no corpus case (owner choice 1, phase 8's `KernTableTests`).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5; the retake after phase 13
  covers them.

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- HarfBuzz Null objects: a Null offset reads as an all-zero structure, and a Null `Rule`/`ChainRule` matches the
  current glyph alone (it advances one glyph); a Null `Sequence` deletes the glyph. `ContextLookups.OffsetFrom` and
  `OffsetArrayItem` return 0 for Null; keep every reader guarding position 0.
- `src/Darkraise` runs `latest-recommended` analyzers as errors (CA2014, CA1068, CA1822); the test project CA1859.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.

## Next

1. Add `GsubRows()`/`Gsub` to `ShapingConformanceTests` beside `BasicRows()`/`Basic` (rows from
   `ShapingCorpusFloorTests.PinnedGroups`), run the phase Check, and fix what the `gsub` cases show.
2. Add `PortedFileHeaderTests.Ported` rows for `Sanitizer`, `SetDigest`, `Coverage`, `ApplyContext`, `ContextLookups`,
   `SubstitutionLookups` and `LookupApplier` (origins in their headers), and run the AOT check `Text/Shaping/OpenType`
   through `CheckRegistryTests`.
3. Run the second command above, then mark phase 6 done in both plans with its Log line and commit.
