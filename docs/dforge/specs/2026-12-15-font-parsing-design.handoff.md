# Font parsing handoff 5 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `d110c7c52` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phases 1 to 4 done; its `## Log` lists the choices
  each made. Next: phase 5, "CFF".
- Module: `src/Darkraise/Text/Fonts`. `FontFile` (entry points) → `Sfnt/SfntDirectory` (table directory, collections)
  → `Sfnt/SfntFace.Load` (parses one face) → `Sfnt/SfntDescription` (the tables `ReadInfoAsync` reads too).
  `FontReader` is the bounds-checked big-endian reader, `FontBytes` the file behind both paths, `LoadContext` the
  budget, the token and the table sharing between collection faces (`Share`).
  Character maps: `CharacterMap` (public) over a `Sfnt/CmapSubtable`, one subclass per layout, read from the bytes at
  each lookup; `Sfnt/CmapTable` picks the best map. Names: `Sfnt/GlyphNames` (`post`), `GlyphList.ToUnicode` (Adobe's).
  `SfntDescription.Optional` drops a malformed optional table with a warning: parsers throw `MalformedFileException`.
  Outlines: `FontInstance.GetOutline` → `SfntFace.SendOutline` → `TrueType/TrueTypeGlyphs` (the face's `glyf`) →
  `TrueTypeOutline.Build` (components put in place) → `Send`. `TrueTypeGlyph` is one parsed `glyf` entry. Shared with the
  formats to come: `GlyphWork` (the `MaxGlyphWork` budget and the token) and `BoundingSink` (the control-point box).
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases, readings and tolerances, `SfntBuilder` writes small
  fonts by hand (`Glyphs(…)` sets `glyf`, `loca`, `maxp`, `hhea` and `hmtx` together), `OutlineRecorder` is a sink that
  keeps an outline as the corpus writes it.
- Corpus: `tests/assets/verification/conformance/fonts`; schema and conventions in
  `tests/assets/verification/conformance/README.md` §Fonts corpus.
- ttf-parser 0.25.1 (the port origin): `git clone --depth 1 -b v0.25.1 https://github.com/harfbuzz/ttf-parser`. fontTools
  4.69.1 is installed in `~/.cache/darkraise-conformance/fonts-venv-*`.

## Commands

```
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts"                          # seconds after the build
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts|FullyQualifiedName~Aot"   # over 2 minutes
csharpier format <files>
git add -f <paths under docs/dforge>   # docs/dforge is git-ignored
export TMPDIR=<dir on the root disk> AOT_OUT=<dir>; systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 --disable-build-servers'
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 3
```

## Done and checked

- Phase 4's check passed with the commit gate selected: the `Fonts`, `Aot`, `PortedFileHeader` and `CorePortability`
  filters together, 507 passed, 0 failed, 0 skipped.
- A linux-x64 NativeAOT publish runs the three `Text/Fonts` checks: 3 passed. The pinned count is now 154.
- `TrueTypeConformanceTests`: every glyph of every TrueType sfnt and collection case (variable ones at their default)
  gives fontTools' outline, control box and instructions, exactly unless a component is scaled (1/1024 then).
- `TrueTypeOutlineTests`: what the corpus does not hold (the side-bearing move, scaled offsets, one-point and empty
  contours, packed flags, long offsets), damaged glyphs and `loca`, each limit, cancellation, the vertical origin, and
  3,000 damaged `glyf` tables with a fixed seed. Breaking the code in 13 places failed a matching test each time.

## Not verified

- Nothing has run on CI, Windows or macOS: no push until session 10.
- The whole core suite was not run; only the filters above.
- The CI `references=fonts` dispatch and `references=fonts:verify`: check them at the session-10 push if wanted.

## Gaps against the ask

- A CFF or CFF2 face's `GetOutline` throws `UnsupportedFormatException` (`SfntFace.SendOutline`), which phase 5 replaces
  for CFF and phase 8 for CFF2; `TrueTypeOutlineTests.A_PostScript_face_is_not_outlined_yet` goes with it.
- `GetVerticalOrigin` falls back to `vmtx` for TrueType faces only; phase 5 adds D4's fallback for a CFF face without
  `VORG`, which needs the outline's top edge.
- `GetGlyphName` answers from `post` only; phase 5 adds the CFF charset, which comes first for a CFF face.
- `FontInfo` has no axes yet (phase 7), and `FontLoadOptions.Format` does not exist yet (phase 5).
- No case composes a CID FD matrix that changes coordinates: phase 5 covers it with hand-written tests.

## Gotchas

- Work on input must be charged to the load's budget when it is attempted, not when it succeeds, and across all faces:
  a collection can point 256 faces at overlapping tables (`Overlapping_name_tables_of_a_collection_share_one_budget`).
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit`. It prints
  failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- A file that opens with an `// Origin:` header needs its project in `THIRD-PARTY-NOTICES.md` at once and a row in
  `PortedFileHeaderTests.Ported`.
- The notices text for ttf-parser names the ported tables: extend it when `cff` joins.
- A limit on nesting is capped at 256 (`FontLimits.MaxNesting`), because nesting is read by recursion: use it for
  `MaxSubroutineDepth` too.
- Charge `GlyphWork` for everything a glyph makes the parser visit, empty things included: 32,767 empty contours named
  through nested components took 15 s before they were charged.
- Each new folder under `Text/Fonts` needs an AOT check, which raises the count in the four workflow lines and
  `CheckRegistryTests` (154 now). Phase 5 adds `Cff`, so 155.
- fontTools' readings: a code mapped to glyph 0 is unmapped, `post` 2.5 names are the generator's, and a `gvar` font
  without `vmtx` has heights the parser does not give.
- Enumerating one map costs at most 1,114,112 lookups, but a 1 MiB font can name one subtable 65,535 times: phase 10's
  `fuzz.font-sfnt` target, which D13 has enumerate every `cmap`, needs a cap across the maps of a face.
- Check ttf-parser against the OpenType specification while porting: its `name` version 1 and `cmap` formats 2 and 4
  readings were wrong.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.

## Next

1. Phase 5 (CFF): `Text/Fonts/Cff/` (INDEX, DICTs, charsets, encodings, CID-keyed fonts with FD matrices, bare CFF
   through `FontLoadOptions.Format`, the Type 2 interpreter with `MaxSubroutineDepth`), glyph names from the charset, an
   AOT check, with `CffConformanceTests`. Start by reading the plan's D3 to D5 and D9, ttf-parser's
   `src/tables/cff/`, and the `cff` and `locations[0]` fields of `references/synth-cff-operators.json.gz` and
   `references/synth-cid-fd-matrix-bare.json.gz`.
