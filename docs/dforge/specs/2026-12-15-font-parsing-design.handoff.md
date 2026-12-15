# Font parsing handoff 6 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `92aa76b76` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phases 1 to 5 done; its `## Log` lists the choices
  each made. Next: phase 6, "Type1".
- Module: `src/Darkraise/Text/Fonts`. `FontFile` (entry points) → `Sfnt/SfntDirectory` (table directory, collections)
  → `Sfnt/SfntFace.Load` (parses one face) → `Sfnt/SfntDescription` (the tables `ReadInfoAsync` reads too).
  `FontReader` is the bounds-checked big-endian reader, `FontBytes` the file behind both paths, `LoadContext` the
  budget, the token and the table sharing between collection faces (`Share`).
  Character maps: `CharacterMap` (public) over a `Sfnt/CmapSubtable`, one subclass per layout, read from the bytes at
  each lookup; `Sfnt/CmapTable` picks the best map. Names: `Sfnt/GlyphNames` (`post`), `GlyphList.ToUnicode` (Adobe's).
  `SfntDescription.Optional` drops a malformed optional table with a warning: parsers throw `MalformedFileException`.
  Outlines: `FontInstance.GetOutline` → `SfntFace.SendOutline` → `TrueType/TrueTypeGlyphs` (the face's `glyf`) →
  `TrueTypeOutline.Build` (components put in place) → `Send`. `TrueTypeGlyph` is one parsed `glyf` entry. Shared with the
  formats to come: `GlyphWork` (the `MaxGlyphWork` budget, the token, growing buffers) and `BoundingSink` (the
  control-point box; it needs no sink to pass on to).
  `FaceData` is what a `FontFace` answers from: `SfntFace`, or `CffFace` for a CFF font that stands alone. Type1 adds a
  third. `PostScriptDescription` turns a font dictionary into names, style, metrics and units per em for both, and
  `OutlineBuffer` keeps a PostScript outline until its program has run.
  CFF: `Cff/CffFont.Parse` (header, dictionaries, `CffIndex` lists, `CffCharset`, `CffEncoding`, the `CffFontPart` of
  each font dictionary) and `Cff/Type2Program`, which runs one glyph's charstring.
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases, readings and tolerances, `SfntBuilder` writes small
  fonts by hand (`Glyphs(…)` sets `glyf`, `loca`, `maxp`, `hhea` and `hmtx` together), `OutlineRecorder` is a sink that
  keeps an outline as the corpus writes it. `OutlineReading.CheckDefault` compares a whole face with a reading's
  outlines and boxes. `CffBuilder` writes CFF fonts by hand, and `CffBuilder.Code` turns text such as
  `"0 0 rmoveto 5 hlineto endchar"` into a charstring.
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
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 4
```

## Done and checked

- Phase 5's check passed with the commit gate selected: the `Fonts`, `Aot`, `PortedFileHeader` and `CorePortability`
  filters together, 753 passed, 0 failed, 0 skipped. After the string cap that followed it, `Fonts` and
  `PortedFileHeader` passed again: 520.
- A linux-x64 NativeAOT publish ran the four `Text/Fonts` checks: 4 passed. The pinned count is now 155. The publish
  predates the last edits (an advance or dictionary number past a float's range, the string cap), which only the JIT
  tests ran.
- `CffConformanceTests`: every glyph of all nine CFF faces' cases (sfnt, collection and alone) gives fontTools' outline
  and box, and the charsets or CIDs, encodings, font dictionary selection, subroutine counts and widths match.
- `CffOutlineTests` and `CffFontTests`: every operator with results worked out by hand, damaged programs and
  dictionaries, each limit, matrices, predefined charsets and encodings, cancellation, and 9,000 damaged fonts with a
  fixed seed. Breaking the code in 22 places fails a test each time.

## Not verified

- Nothing has run on CI, Windows or macOS: no push until session 10.
- The whole core suite was not run; only the filters above.
- The CI `references=fonts` dispatch and `references=fonts:verify`: check them at the session-10 push if wanted.

## Gaps against the ask

- A CFF2 face's `GetOutline` throws `UnsupportedFormatException` and its `GetVerticalOrigin` is null without `VORG`
  (`SfntFace`), which phase 8 replaces; `TrueTypeOutlineTests.A_CFF2_face_is_not_outlined_yet` goes with it.
- `Type2Program` runs version 1 charstrings only: phase 8 adds `blend`, `vsindex`, the 513-operand stack and programs
  without a width or `endchar`, and `CffIndex` needs CFF2's 32-bit count.
- `FontInfo` has no axes yet (phase 7), and `FontFormat` no `Type1` (phase 6).

## Gotchas

- Work on input must be charged to the load's budget when it is attempted, not when it succeeds, and across all faces:
  a collection can point 256 faces at overlapping tables (`Overlapping_name_tables_of_a_collection_share_one_budget`).
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit`. It prints
  failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- A file that opens with an `// Origin:` header needs its project in `THIRD-PARTY-NOTICES.md` at once and a row in
  `PortedFileHeaderTests.Ported`.
- The notices text for ttf-parser names the ported tables: extend it when more join. Phase 6 ports from fontTools, which
  the notices do not name yet.
- A limit on nesting is capped at 256 (`FontLimits.MaxNesting`), because nesting is read by recursion: use it for
  `MaxPostScriptNesting` too.
- Charge `GlyphWork` for everything a glyph makes the parser visit, empty things included: 32,767 empty contours named
  through nested components took 15 s before they were charged.
- Each new folder under `Text/Fonts` needs an AOT check, which raises the count in the four workflow lines and
  `CheckRegistryTests` (155 now). Phase 6 adds `Type1`, so 156.
- Reading widths at load runs glyph programs, and subroutines multiply: charge each glyph's `GlyphWork.Done` to the
  load (`CffFont.ReadWidths`). Type1 reads its widths at load too.
- A string's length comes from the input, and one string may serve every glyph: cap it where it is decoded
  (`CffFont.Decode`, 1,024 bytes). Type1 names and dictionary strings need the same.
- fontTools' readings: a code mapped to glyph 0 is unmapped, `post` 2.5 names are the generator's, and a `gvar` font
  without `vmtx` has heights the parser does not give.
- Enumerating one map costs at most 1,114,112 lookups, but a 1 MiB font can name one subtable 65,535 times: phase 10's
  `fuzz.font-sfnt` target, which D13 has enumerate every `cmap`, needs a cap across the maps of a face.
- Check ttf-parser against the OpenType specification while porting: its `name` version 1, `cmap` formats 2 and 4 and
  CFF Expert Encoding readings were wrong.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.

## Next

1. Phase 6 (Type1): `Text/Fonts/Type1/` (PFA, PFB and PDF-style streams, the eexec boundary and decryption, cleartext
   limits with `MaxPostScriptNesting`, `Encoding`, `CharStrings`, `Subrs` and the font dictionary, the Type1 interpreter
   with `seac`, `div`, flex and hint replacement), `FontFormat.Type1` and its signatures in the sniffing, the Unicode map
   from glyph names, an AOT check, with `Type1ConformanceTests` and `Type1ScopeTests`. Start by reading the plan's D3 to
   D6, D9 and D10, fontTools' `t1Lib` and `misc/psCharStrings.py` in the virtual environment, and the `type1` and
   `locations[0]` fields of `references/small-heros-pfa.json.gz` and `references/synth-type1-seac.json.gz`.
