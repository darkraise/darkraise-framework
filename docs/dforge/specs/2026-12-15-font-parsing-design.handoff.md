# Font parsing handoff 8 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `e1ee5b884` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phases 1 to 7 done; its `## Log` lists the choices
  each made. Next: phase 8, "CFF2 and WOFF".
- Module: `src/Darkraise/Text/Fonts`. `FontFile` (entry points) → `Sfnt/SfntDirectory` (table directory, collections)
  → `Sfnt/SfntFace.Load` (parses one face) → `Sfnt/SfntDescription` (the tables `ReadInfoAsync` reads too, `fvar`
  included). `FontReader` is the bounds-checked big-endian reader, `FontBytes` the file behind both paths, `LoadContext`
  the budget, the token and the table sharing between collection faces (`Share`).
  `SfntDescription.Optional` drops a malformed optional table with a warning: parsers throw `MalformedFileException`.
  `InstanceData` is what a `FontInstance` answers from (metrics, advances, bearings, outline). `FaceData` extends it: a
  face is its own default instance. `SfntFace`, `CffFace` (a CFF font that stands alone) and `Type1Face` are faces;
  `Sfnt/SfntInstance` is a variable sfnt face away from its default, made by `FaceData.At`.
  Variations: `Sfnt/SfntVariations` holds the optional tables of a face with axes; `Variations/` has `FvarTable`
  (axes, named instances, normalizing), `AvarTable`, `GvarTable` (a glyph's point deltas, through
  `TupleVariationReader` and `InferredDeltas`), `ItemVariationStore` (`GetScales` once per location, `GetDelta` per
  row), `DeltaSetIndexMap`, `MetricsVariations` (`HVAR`, `VVAR`), `MvarTable`, and `VariationRegion`, the scale of one axis.
  A location is `ReadOnlyMemory<float>`, one normalized coordinate per axis; empty means the default.
  TrueType outlines: `TrueTypeGlyphs` (the face's `glyf`, `gvar` and both metrics) → `TrueTypeOutline.Build` (components
  put in place, at a location) → `Send`. Shared: `GlyphWork` (the `MaxGlyphWork` budget, the token, growing buffers) and
  `BoundingSink` (the control-point box; it needs no sink to pass on to).
  `PostScriptDescription` turns a font dictionary into names, style, metrics and units per em for the fonts that stand
  alone, and `OutlineBuffer` keeps a PostScript outline until its program has run.
  CFF: `Cff/CffFont.Parse` (header, dictionaries, `CffIndex` lists, `CffCharset`, `CffEncoding`, the `CffFontPart` of
  each font dictionary) and `Cff/Type2Program`, which runs one glyph's charstring.
  Type1: `Type1/Type1Font.Parse` → `Type1Data` → `Type1Dictionary`, `Type1Encoding`, `Type1Program`, `Type1Face`.
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases, readings and tolerances, `SfntBuilder` writes small
  fonts by hand, `GlyphBuilder` the entries of `glyf`, `VariationBuilder` the variation tables (its `Store` writes the item
  variation store CFF2 uses too), `CffBuilder` CFF fonts (`CffBuilder.Code` turns text such as
  `"0 0 rmoveto 5 hlineto endchar"` into a charstring) and `Type1Builder` Type1 ones. `OutlineRecorder` is a sink that
  keeps an outline as the corpus writes it; `OutlineReading.Check` compares an instance with one recorded location.
- Corpus: `tests/assets/verification/conformance/fonts`; schema and conventions in
  `tests/assets/verification/conformance/README.md` §Fonts corpus.
- ttf-parser 0.25.1 (the port origin): `git clone --depth 1 -b v0.25.1 https://github.com/harfbuzz/ttf-parser`. fontTools
  4.69.1 is installed in `~/.cache/darkraise-conformance/fonts-venv-*`.

## Commands

```
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts"                          # under a minute
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~CorePortability"   # the phase check
csharpier format <files>
git add -f <paths under docs/dforge>   # docs/dforge is git-ignored
export TMPDIR=<dir on the root disk> AOT_OUT=<dir>; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 --disable-build-servers'
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 6
```

## Done and checked

- Phase 7's check passed with the commit gate selected: the `Fonts`, `Aot`, `PortedFileHeader` and
  `CorePortability` filters together, 1,055 passed, 0 failed, 0 skipped.
- A linux-x64 NativeAOT publish ran the whole check app: 157 passed, six of them `Text/Fonts`. The pinned count is now 157.
- `VariableConformanceTests`: Roboto Flex (948 glyphs, 23 locations), its small subset and the `avar` 2 font give fontTools'
  axes, named instances, normalized coordinates, metrics, advances, outlines and boxes at every recorded location; the three
  CFF2 cases all of these but outlines and boxes, advance heights included.
- `VariationTests`: every packing, region shape and table by hand, 29 damaged tables, ten kinds of damaged glyph data, both
  floods, the budgets, and 2,000 damaged fonts with a fixed seed. Breaking the code in 44 of
  46 places fails a test; the other two change nothing that shows (a later check or the formula gives the same result).
- A one-off comparison with fontTools over 60 random variable fonts matched in shape; FreeType agreed on where composites
  with a moving origin lie (plan `## Log`).
- Timed in Release: Roboto Flex loads in 17 ms and draws a varied glyph in 0.13 ms; the slowest hostile glyph took 26 ms.

## Not verified

- Nothing has run on CI, Windows or macOS: no push until session 10.
- The whole core suite was not run; only the filters above.
- `VVAR`'s map for vertical origins and the side-bearing maps of `HVAR` and `VVAR` are held by hand-written tests only: no
  corpus font has them.
- The CI `references=fonts` dispatch and `references=fonts:verify`: check them at the session-10 push if wanted.

## Gaps against the ask

- A CFF2 face's `GetOutline` throws `UnsupportedFormatException` and its `GetVerticalOrigin` is null without `VORG`
  (`SfntFace`), which phase 8 replaces; `TrueTypeOutlineTests.A_CFF2_face_is_not_outlined_yet` goes with it.
- `SfntInstance` varies TrueType outlines only. For CFF2, phase 8 gives it the outline, and the side bearings and the vertical
  origin it has no `HVAR` or `VVAR` map for (they stay at the default's values now).
- `Type2Program` runs version 1 charstrings only: phase 8 adds `blend`, `vsindex`, the 513-operand stack and programs
  without a width or `endchar`, and `CffIndex` needs CFF2's 32-bit count.
- `ItemVariationStore` does not give out a list's regions yet, which `blend` needs beside `GetScales`.

## Gotchas

- Work on input must be charged to the load's budget when it is attempted, not when it succeeds, and across all faces:
  a collection can point 256 faces at overlapping tables (`Overlapping_name_tables_of_a_collection_share_one_budget`).
- `LoadContext.Share` keys a table by its record: check whatever depends on the face (the axis count) outside the shared
  parse, as `SfntVariations.Load` does.
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit`. It prints
  failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- A file that opens with an `// Origin:` header needs its project in `THIRD-PARTY-NOTICES.md` at once and a row in
  `PortedFileHeaderTests.Ported`.
- A limit on nesting is capped at 256 (`FontLimits.MaxNesting`), because nesting is read by recursion.
- Charge `GlyphWork` for everything a glyph makes the parser visit, empty things included: 32,767 empty contours named
  through nested components took 15 s before they were charged.
- Each new folder under `Text/Fonts` needs an AOT check, which raises the count in the four workflow lines and
  `CheckRegistryTests` (157 now). Phase 8 adds `Woff`, so 158.
- Reading widths at load runs glyph programs, and subroutines multiply: charge each glyph's `GlyphWork.Done` to the
  load (`CffFont.ReadWidths`, `Type1Font.ReadMetrics`).
- A string's length comes from the input, and one string may serve every glyph: cap it where it is decoded
  (`CffFont.Decode`, `PostScriptScanner.Decode`, 1,024 bytes).
- fontTools' readings: a code mapped to glyph 0 is unmapped, `post` 2.5 names are the generator's, a `gvar` font without
  `vmtx` has heights the parser does not give, and what comes from phantom points is rounded.
- Enumerating one map costs at most 1,114,112 lookups, but a 1 MiB font can name one subtable 65,535 times: phase 10's
  `fuzz.font-sfnt` target, which D13 has enumerate every `cmap`, needs a cap across the maps of a face. One advance can read
  65,535 deltas (0.11 ms), so the target should ask for those of its 256 glyphs only.
- Check ttf-parser against the OpenType specification while porting: its `name` version 1, `cmap` formats 2 and 4, CFF
  Expert Encoding and hidden-axis flag readings were wrong.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.
- Set the scratch path in full in every Bash call: a shell variable does not outlive its call, and an empty one sent a
  session's scratch files to `/`. The working directory may reset between calls too: start each with `cd`.

## Next

1. Phase 8 (CFF2 and WOFF): `CFF2` through `Cff/CffFont` and `Cff/Type2Program` (`blend`, `vsindex`, the variation store
   in the top dictionary), the outline, bearings and origin of a varied CFF2 face in `SfntInstance`, then `Woff/` for WOFF
   with the running budget, and an AOT check. Checks: the CFF2 outlines in `VariableConformanceTests` (drop its TrueType
   condition) and `WoffConformanceTests` for the WOFF cases. Start by reading the plan's D5, D7, D8 and D9, ttf-parser's
   `src/tables/cff/cff2.rs` and `charstring.rs`, `CffFont`, `Type2Program`, `CffIndex` and `ItemVariationStore`, and the
   `small-jp-cff2` and `synth-cff2-vsindex` references.
