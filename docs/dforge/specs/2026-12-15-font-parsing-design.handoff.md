# Font parsing handoff 11 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1`. Never push `master` or
  tags.
- **The push of this branch waits for the owner's word** (see "Blocked on the owner").
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Blocked on the owner

`origin/master` was force-pushed from the owner's account on 2026-12-15 at 23:14 (+07), `a0fc376ae` to `43edba72f`. It is the
same history since 2026-07-24 (`edd75fcf6`) with the `Claude-Session:` lines taken out of 45 messages, plus the
control-size-layout commits. Local `master` (`a63d26c10`) and this branch are on the old history, and 128 commits of
local `master` (the serving pipeline to the close of M2) are not in the new one. Pushing the branch would add 40 commits,
none with such a line, on top of the old history. The owner chooses: push as it is for the CI run, or first move local `master`
and this branch to the new history. Other worktrees (`-ef`, `-improvement`, `-speed`) are on the old history too.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `72b1662a1` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. All ten phases are done; its `## Log` lists the choices
  each made. Next: the push run, then Verify.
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
  WOFF2: `Woff/Woff2File.Load` and `Open` → `Woff2Directory.Read` (header, tables, a collection's faces) →
  `Woff2Stream.Unpack` (the one Brotli stream, table by table, fetched in 64 KiB pieces) → for a load, per face,
  `Woff2Glyphs` (`glyf`, `loca`), `Woff2Metrics` (`hmtx`) and `Woff2Checksum` (`head`). `Woff2FontBytes` holds each table in
  memory of its own. `WoffLayout` checks the order of the blocks for both formats.
  Type1: `Type1/Type1Font.Parse` → `Type1Data` → `Type1Dictionary`, `Type1Encoding`, `Type1Program`, `Type1Face`.
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases, readings and tolerances, `SfntBuilder` writes small
  fonts by hand, `GlyphBuilder` the entries of `glyf`, `VariationBuilder` the variation tables (its `Store` writes the item
  variation store CFF2 uses too), `Cff2Builder` CFF2 fonts, `WoffBuilder` packs an sfnt font, `Woff2Builder` packs
  tables as WOFF2 (its `TransformedGlyf` writes the transformed outlines, stream by stream), `CffBuilder` CFF fonts (`CffBuilder.Code` turns text such as
  `"0 0 rmoveto 5 hlineto endchar"` into a charstring) and `Type1Builder` Type1 ones. `OutlineRecorder` is a sink that
  keeps an outline as the corpus writes it; `OutlineReading.Check` compares an instance with one recorded location.
- Fuzzing: `tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs` is the run the three targets share (limits, caps and what
  the module promises), `FontSfntTarget`, `FontWoff2Target` (takes `wOFu`, tables not compressed) and
  `FontCharstringsTarget` (takes `%!Plain`, private part not encrypted). `Fonts/FontPeakInputs.cs` writes the costliest fonts,
  `FontTargetTests` runs the targets. Stores in `tests/assets/verification/fuzz/font-*`; described in that README, §The font
  targets.
- `FontMalformedTests` (every malformed case), `FontLimitsTests` (a row per property of `FontLimits`), `FontThreadingTests`,
  `ReadmeFontTests` (the README's three samples).
- Corpus: `tests/assets/verification/conformance/fonts`; schema and conventions in
  `tests/assets/verification/conformance/README.md` §Fonts corpus.
- ttf-parser 0.25.1 (the port origin): `git clone --depth 1 -b v0.25.1 https://github.com/harfbuzz/ttf-parser`. fontTools
  4.69.1 is installed in `~/.cache/darkraise-conformance/fonts-venv-*`.

## Commands

```
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts"    # about two minutes
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~CorePortability|FullyQualifiedName~FuzzHarnessAcceptance|FullyQualifiedName~SharedCodecPrimitivesAcceptance|FullyQualifiedName~SliceGuard"   # the phase check, 13 minutes: run it in the background
python3 tools/tool-tests.py                                                                   # 80 s
python3 tools/gates/fuzz_floor.py                                                             # minutes: in the background
ALLOW_PUSH=1 git push -u origin feat/font-parsing; tools/ci-wait.sh --event push              # only after the owner's word
gh workflow run ci.yml --ref feat/font-parsing -f fuzz=font-sfnt -f fuzz_minutes=61           # and font-woff2, font-charstrings
python3 tools/fuzz/run.py take <artifact dir>                                                 # then commit its ledger line
export TMPDIR=<dir on the root disk> AOT_OUT=<dir>; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 --disable-build-servers'
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 8
```

## Done and checked

- Phase 10's check, with the two acceptance classes that pin the target list: `Darkraise.Tests` 22,892 passed, 0 failed, 15
  skipped (bounds that hold for Release builds); acceptance 542 passed, 7 skipped; framework host 11 passed.
- After that run only `FontTargetTests` and `test_workflows.py` changed: the first passed again in Debug and Release (26), and
  all 1,384 tool tests passed.
- A linux-x64 NativeAOT publish ran the whole check app: 159 passed, eight of them `Text/Fonts`.
- Every font of the corpus passes all three targets. `darkraise-fuzz replay` on the worst seeds: 1.4 s, 0.4 s and 0.9 s in
  Release (a campaign allows 10 s), 8, 3 and 5 s in Debug.
- A local mutation run without coverage, 25 minutes on six threads over the three targets: 142 million inputs, 37 million of
  them loaded, no finding. An earlier one found the flex defect (`b470b23b4`).

## Not verified

- Nothing has run on CI, Windows or macOS. The seed lines of `ci.yml` are held by `test_workflows.py` only; the first campaign
  proves them, and that the worst seeds stay under libFuzzer's 10 s when instrumented.
- No campaign has run: gate 4 reports the three targets below their floor until each has its clean hour in the ledger.
- The side-bearing maps of `HVAR` and `VVAR`, a private dictionary's `vsindex` and FDSelect format 4 are held by hand-written
  tests only: no corpus font has them.
- The CI `references=fonts` dispatch and `references=fonts:verify`; the generator now also writes `format` for the malformed
  bare CFF case, which `cases.json` got by hand.

## Gaps against the ask

- A8 needs the three clean campaigns and their ledger lines. Nothing else is known to be missing; Verify judges gates 7 and 8.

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
  `CheckRegistryTests` (159 now).
- Reading widths at load runs glyph programs, and subroutines multiply: charge each glyph's `GlyphWork.Done` to the
  load (`CffFont.ReadWidths`, `Type1Font.ReadMetrics`).
- A string's length comes from the input, and one string may serve every glyph: cap it where it is decoded
  (`CffFont.Decode`, `PostScriptScanner.Decode`, 1,024 bytes).
- fontTools' readings: a code mapped to glyph 0 is unmapped, `post` 2.5 names are the generator's, a `gvar` font without
  `vmtx` has heights the parser does not give, and what comes from phantom points is rounded.
- `FuzzOracle.cs`, `FuzzTarget.cs` and `FuzzVerdict.cs` are in every target's code hash: a change to one voids the fuzzed
  hour of all 38 targets. The oracle sees `AllocationHook` requests as it is.
- A change to any `.cs` file of `Text/Fonts` voids the hour of the three font targets, so take the campaigns last.
- `tools/tests/test_workflows.py` is also run from a copy that holds no `tests/assets`: it may not look at files there.
- Check ttf-parser against the OpenType specification while porting: its `name` version 1, `cmap` formats 2 and 4, CFF
  Expert Encoding and hidden-axis flag readings were wrong.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.
- Set the scratch path in full in every Bash call: a shell variable does not outlive its call, and an empty one sent a
  session's scratch files to `/`. The working directory may reset between calls too: start each with `cd`.
- A commit starts an automated security review that answers minutes later; its three findings so far were real. Work that is
  charged by what it removes or declares is charged nothing when that is zero: charge what is visited.
- A foreground command past two minutes moves to the background: run the four-filter check that way from the start.
- The W3C files and the malformed cases often fail for a second reason too, so they do not prove the check they are named
  for: hold each check with a file that is right in everything else (`Woff2Tests`).
- `BrotliDecoder` reports `NeedMoreData` together with output: take what it wrote, and ask again before fetching more.
- Google's decoder runs from `~/.cache/darkraise-conformance/fonts-woff2-*/woff2_decompress <file>`: a fast second opinion on any
  WOFF2 file. To compare damaged ones, damage the unpacked stream and pack it again; damage to the file mostly breaks Brotli.

## Next

1. Ask the owner about the push (see "Blocked on the owner"), then push and wait for the run.
2. Session 11 is Verify (dforge:verifying): the review against the plan with gates 7 and 8, the three campaigns, the branch
   nightly (gates 6 and 14), the scene budgets (gate 13) and the report. Dispatch the campaigns once the review's fixes are in.
