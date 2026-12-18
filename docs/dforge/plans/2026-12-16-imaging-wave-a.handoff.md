# Imaging wave A handoff 63 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `test(shaping): check group gsub against HarfBuzz` and `feat(fonts): load faces without an outline table`; nothing
  pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-43 done; next phase 44 (shaping phase 7, GPOS).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-6 done; next phase 7: every `GPOS` type, mark
  filtering, zero-width marks; Check `test "FullyQualifiedName~Shaping"` with groups up to `gpos` passing.
- Owner choices taken in this run (shaping plan Log): 1 (phase 1, floor names the corpus's kern formats), 2 (a `*` case
  may reach a shaping cap), 3 (fonts without outline tables load as `FontFormat.NoOutlines`).
- Phase 6 code in `src/Darkraise/Text/Shaping/OpenType/`: `Sanitizer`, `SetDigest`, `Coverage`, `ClassDefinition`,
  `GlyphDefinitionTable`, `LayoutTable` (GSUBGPOS lists, `LookupSanitizer`), `ApplyContext` (`SkippingIterator`),
  `ContextLookups` (context and chain context formats 1-3, shared with GPOS), `SubstitutionLookups`, `LookupApplier`
  (`Substitute`; GPOS goes beside it). `ShapingFont` sanitizes GPOS's lists only; its subtables are accepted unchecked
  until phase 7.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  extract with `tar -xJf … --wildcards 'harfbuzz-11.4.5/src/hb-*' 'harfbuzz-11.4.5/src/OT/*'` into the scratchpad
  (GPOS is under `src/OT/Layout/GPOS/`).
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`, the theory
  `ShapingConformanceTests` (`Basic`, `Gsub`; rows from `ShapingCorpusFloorTests.PinnedGroups`).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"   # the phase Check
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader"
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
timeout 120 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --list-tests --filter "FullyQualifiedName~CheckRegistryTests"
csharpier format <files>
```

## Done and checked

- Shaping phase 6: `ShapingConformanceTests` (Release, both gates) 18 of 18 (`basic` 16 rows, `gsub` 2 rows of 147 and
  13 cases); with `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,364 of
  3,365 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests` one; the AOT check
  `Text/Shaping/OpenType` passed under the JIT (`CheckRegistryTests`).
- `FontFormat.NoOutlines`: `SfntTests.A_font_without_outlines_loads_with_metrics_and_no_outline` and every
  `Darkraise.Tests.Fonts` test pass in the run above.
- Shaping phases 1-5: as the shaping plan's Log records with their checks.

## Not verified

- The sanitizer's repair path (a neutered offset, the second pass, the 32-edit cap) and the GDEF blocklist have no
  test of their own; phase 13's `ShapingMalformedTests` is where they belong.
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
- HarfBuzz Null objects: a Null offset reads as an all-zero structure, and a Null `Rule`/`ChainRule` matches the
  current glyph alone; a Null `Sequence` deletes the glyph. `ContextLookups.OffsetFrom` and `OffsetArrayItem` return
  0 for Null; keep every reader guarding position 0.
- hb-shape's `--ned`/`--no-advances` output prints pen plus offset (`hb_buffer_serialize`); the harness does the same.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors (CA2014, CA1068, CA1822); the test project CA1859.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.
- `fd` is not installed. Use `rg --files` or `find`.

## Next

1. Shaping phase 7: port GPOS (`OT/Layout/GPOS/*.hh`: single, pair, cursive, mark-to-base, mark-to-ligature,
   mark-to-mark, context and chain context through `ContextLookups`, extension) with its sanitize, `LookupApplier`'s
   positioning pass and HarfBuzz's position finish (cursive chains, mark attachment offsets, zero-width marks).
2. Add `GposRows()`/`Gpos` to `ShapingConformanceTests`, run the phase Check, fix what the `gpos` cases show.
3. Add `Ported` rows for the new files, run the second command above, mark phase 7 (wave phase 44) done in both plans
   with its Log line and commit.
