# Font parsing handoff 9 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `5b8c44d71` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phases 1 to 8 done; its `## Log` lists the choices
  each made. Next: phase 9, "WOFF2".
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
  each font dictionary), `ParseVersion2` for CFF2 (`CffFont.Version2.cs`) and `Cff/Type2Program`, which runs one glyph's
  charstring of either version. `CffFont.Send` takes the scales `CffFont.Variations.GetScales(location)` gives, which
  `SfntInstance` works out once; empty is the default.
  WOFF: `Woff/WoffFile.Load` unpacks every table (`WoffFontBytes.Unpack`), `WoffFile.Open` each when it is read, for
  `ReadInfoAsync`; both give `SfntDirectory.FromTables` the records of the unpacked tables. `FontFile.Parse` and
  `ReadInfo` choose by `WoffFile.IsWoff`.
  Type1: `Type1/Type1Font.Parse` → `Type1Data` → `Type1Dictionary`, `Type1Encoding`, `Type1Program`, `Type1Face`.
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases, readings and tolerances, `SfntBuilder` writes small
  fonts by hand, `GlyphBuilder` the entries of `glyf`, `VariationBuilder` the variation tables (its `Store` writes the item
  variation store CFF2 uses too), `Cff2Builder` CFF2 fonts, `WoffBuilder` packs an sfnt font, `CffBuilder` CFF fonts (`CffBuilder.Code` turns text such as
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
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 8
```

## Done and checked

- Phase 8's check passed with the commit gate selected: the `Fonts`, `Aot`, `PortedFileHeader` and `CorePortability`
  filters together, 1,506 passed, 0 failed, 0 skipped.
- A linux-x64 NativeAOT publish ran the whole check app: 159 passed, eight of them `Text/Fonts`. The pinned count is now 159.
- `VariableConformanceTests`: the three CFF2 cases give fontTools' outlines and boxes at every recorded location, and
  `noto-sans-jp-cff2` its vertical origins through `VVAR`'s map (163 glyphs move), which no test of the corpus held before.
- `WoffConformanceTests`: all 292 W3C WOFF files are taken as their suite expects (262 load, 30 are refused). The five WOFF
  cases give their source fonts' table bytes, readings and outlines, Roboto Flex at every location.
- `Cff2Tests` and `WoffTests`: every operator, both selection formats, 21 damaged CFF2 tables, 18 damaged programs, every
  cut and 21 changed fields of a WOFF font, the budgets, and 9,000 damaged fonts with a fixed seed.
- Breaking the code in 47 places, one at a time: 33 failed a test at once, eleven more after tests were added for them, one
  showed a line that did nothing (removed), and two change nothing that shows (a later check refuses the same input).
- Three findings of the automated review of these commits were confirmed by a failing test and fixed: settings compared
  with every axis, empty contours walked uncharged, and a blend by no region uncharged.

## Not verified

- Nothing has run on CI, Windows or macOS: no push until session 10.
- The whole core suite was not run; only the filters above.
- The side-bearing maps of `HVAR` and `VVAR`, a private dictionary's `vsindex` and FDSelect format 4 are held by hand-written
  tests only: no corpus font has them.
- The worst time of a hostile CFF2 glyph and of a hostile WOFF load was not measured; phase 10's peak-input tests do.
- The CI `references=fonts` dispatch and `references=fonts:verify`: check them at the session-10 push if wanted.

## Gaps against the ask

- WOFF2 is refused with `UnsupportedFormatException` until phase 9 (asked 4, and the WOFF2 collection of asked 5).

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
  `CheckRegistryTests` (159 now). Phase 9 adds no folder, so a WOFF2 check there is a choice.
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
- A commit starts an automated security review that answers minutes later; its three findings so far were real. Work that is
  charged by what it removes or declares is charged nothing when that is zero: charge what is visited.
- A foreground command past two minutes moves to the background: run the four-filter check that way from the start.
- The W3C files and the malformed cases often fail for a second reason too, so they do not prove the check they are named
  for: hold each check of the WOFF2 reader with a file that is right in everything else (`WoffTests`).

## Next

1. Phase 9 (WOFF2) in `Text/Fonts/Woff/`: the directory (known tags, `UIntBase128`, `255UInt16`), one Brotli stream through
   `BrotliDecoder` into a buffer of the declared length, the `glyf`/`loca` and `hmtx` transforms and collections, whose faces
   share rebuilt tables, all charged to the load's budget. `SfntDirectory.FromTables` takes the rebuilt tables. Checks:
   `WoffConformanceTests` for the five WOFF2 cases, the 298 W3C WOFF2 files and the two malformed ones, and
   `CollectionConformanceTests`, which does not exist yet, for the WOFF2 collection; adding `.woff2` to
   `SfntConformanceTests.Cases` runs the cases through the other theories. Start by reading the plan's D3, D8, D9 and D10
   and the phase 1 log entries on WOFF2 (the pinned version is 1.0.3, `tableHashes`, `absentTables`), Google woff2's
   `src/woff2_dec.cc` (the pinned archive is in `~/.cache/darkraise-conformance`, its URL in
   `tools/conformance/fonts_generate.py`), then `WoffFile`, `WoffFontBytes`, `SfntDirectory` and `TrueTypeGlyph`. A new
   ported file needs its origin header, a `THIRD-PARTY-NOTICES.md` entry for Google woff2 and a `PortedFileHeaderTests` row.
