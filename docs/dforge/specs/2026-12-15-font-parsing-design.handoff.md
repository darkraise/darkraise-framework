# Font parsing handoff 3 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `e511df850` + this note. Nothing pushed. After the merge the worktree goes back to
  `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phases 1 and 2 done; its `## Log` lists the choices
  each made. Next: phase 3, "Character maps and glyph names".
- Module: `src/Darkraise/Text/Fonts`. `FontFile` (entry points) → `Sfnt/SfntDirectory` (table directory, collections)
  → `Sfnt/SfntFace.Load` (parses one face) → `Sfnt/SfntDescription` (the tables `ReadInfoAsync` reads too).
  `FontReader` is the bounds-checked big-endian reader, `FontBytes` the file behind both paths, `LoadContext` the
  budget, the token and the table sharing between collection faces (`Share`).
  `SfntDescription.Optional` drops a malformed optional table with a warning: parsers throw `MalformedFileException`.
- Tests: `tests/Darkraise.Tests/Fonts`. `FontCorpus` loads cases and readings, `SfntBuilder` writes small fonts by hand.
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
"$AOT_OUT/darkraise-aot" --module Text/Fonts --minimum-expected-checks 2
```

## Done and checked

- Phase 2's check passed with the commit gate selected (315 passed, 0 failed, 0 skipped). After it, the name decoding
  budget was fixed; since then only the `Fonts` filter was run (84 passed), not the AOT tests or the native publish.
- `SfntConformanceTests`: every sfnt and collection case (CFF and CFF2 ones included) gives fontTools' names and name
  records, style, line metrics, default advances and bearings, vertical origins and table hashes; 14 malformed cases
  keep their contract.
- `PortedFileHeaderTests` and the three layering guards (fonts, serving, metadata) pass.
- A linux-x64 NativeAOT publish runs both `Text/Fonts` checks: 2 passed. The pinned count is 153 in four workflow lines
  and in `CheckRegistryTests`.

## Not verified

- Nothing has run on CI, Windows or macOS: no push until session 10.
- The whole core suite was not run; only the filters above.
- The CI `references=fonts` dispatch and `references=fonts:verify`: check them at the session-10 push if wanted.

## Gaps against the ask

- `GetVerticalOrigin` answers from `VORG` only; phases 4 and 5 add D4's fallback to the vertical metrics.
- `FontInfo` has no axes yet (phase 7), and `FontLoadOptions.Format` does not exist yet (phase 5).
- No case composes a CID FD matrix that changes coordinates: phase 5 covers it with hand-written tests.
- cmap formats 8 and 10 have no corpus case: phase 3's `CharacterMapTests` hand-builds them.

## Gotchas

- Work on input must be charged to the load's budget when it is attempted, not when it succeeds, and across all faces:
  a collection can point 256 faces at overlapping tables (`Overlapping_name_tables_of_a_collection_share_one_budget`).
  The `cmap` and `post` parsers of phase 3 face the same attack.
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit`. It prints
  failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- A file that opens with an `// Origin:` header needs its project in `THIRD-PARTY-NOTICES.md` at once and a row in
  `PortedFileHeaderTests.Ported` (ttf-parser's notice is in; the Adobe Glyph List's, BSD 3-clause, is not).
- The notices text for ttf-parser names the ported tables: extend it when `cmap` joins.
- Each new folder under `Text/Fonts` needs an AOT check, which raises the count in the four workflow lines and
  `CheckRegistryTests`. Phase 3 adds no folder.
- fontTools' readings: a code mapped to glyph 0 is unmapped, `post` 2.5 names are the generator's, and a `gvar` font
  without `vmtx` has heights the parser does not give.
- `PostTable.Parse` reads the 32-byte header only and is shared with `ReadInfoAsync`, which fetches no more than that:
  the glyph names need their own step in `SfntFace.Load`. `malformed-post-index-past-end` expects a `post` warning.
- Check ttf-parser against the OpenType specification while porting: its `name` version 1 reading was wrong.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.

## Next

1. Phase 3 (character maps and glyph names): `Sfnt/` cmap subtable formats 0, 2, 4, 6, 8, 10, 12, 13 and 14,
   `CharacterMap` (best map in D6's order, `TryGetGlyph`, bounded `EnumerateMappings`), `post` glyph names and
   `GlyphList.cs` (the Adobe Glyph List), with `CharacterMapConformanceTests` and `CharacterMapTests`. Start by reading
   the plan's D6 and the `cmaps`, `bestCmap` and `glyphNames` fields of `references/synth-cmap-unicode.json.gz`.
