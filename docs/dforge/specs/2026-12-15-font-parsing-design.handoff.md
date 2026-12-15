# Font parsing handoff 2 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane. Phase 1's plan changes are logged there too.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` (cut from `master`
  `a63d26c10`), head `f6dced054` + this note. Nothing pushed.
- The imaging home worktree carries this branch (dforge's nested-worktree guard refused a harness worktree); after the
  merge it goes back to `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`. Phase 1 done: `git log --oneline b4a728374..`
  (generator, corpus, plan log, this note). Next: phase 2, "sfnt core".
- Corpus: `tests/assets/verification/conformance/fonts` (register asset `conformance.fonts`, gate commit, LFS, 20.8 MB,
  666 cases). Its schema and conventions are in `tests/assets/verification/conformance/README.md` §Fonts corpus:
  read that before writing the conformance tests. References are `references/<face>.json.gz` (one per face); WOFF,
  WOFF2 and collection cases point at their source face's reference with `tableHashes` / `absentTables` overrides.
- Generator cache: `~/.cache/darkraise-conformance` holds the pinned downloads, `fonts-venv-*` (fontTools 4.69.1),
  `fonts-freetype-*` and `fonts-woff2-*`; a rerun needs no network.

## Commands

```
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts.FontCorpusFloor"
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts|FullyQualifiedName~Aot"   # phase 2's check
git lfs pull --include "tests/assets/verification/conformance/fonts/**"   # only needed on another checkout
TMPDIR=/var/tmp/... python3 tools/conformance/fonts_generate.py --out <new dir>   # about 4 minutes with a warm cache
python3 -m unittest tools/tests/test_fonts_generate.py
git add -f <paths under docs/dforge>   # docs/dforge is git-ignored
```

## Done and checked

- Generator, FreeType tool and W3C list committed; two generations byte-identical (`diff -r` of two runs: IDENTICAL).
- FreeType 2.15.0 agrees with fontTools on all 17 CFF, CFF2 and Type1 faces (each case's `"freetype": "agrees"`).
- `FontCorpusFloorTests` passes with `DARKRAISE_CONFORMANCE_GATES=commit` (1 succeeded, 0 skipped), and fails naming
  `type1-flex` when that feature is stripped from `cases.json` (checked, file restored byte for byte).
- Tool tests: `test_fonts_generate.py` (12) and the conformance, LFS and register tool tests, 205 tests, 0 failed.
- 703 case and reference files are LFS pointers in HEAD; `cases.json` and `source.json` are plain git.
- D11/D12 external claims checked while writing the generator: `getBestCmap` order as the plan says; `t1Lib` reads PFB,
  PFA and binary streams; fontTools writes cmap formats 0, 2, 4, 6, 12, 13, 14 (not 8, 10); licences read (OFL with
  RFN 'Source' for Noto CJK, renamed; GUST/LPPL for Heros, derived files renamed; W3C and wpt BSD for the W3C files),
  recorded in `source.json` and `THIRD-PARTY-NOTICES.md`.

## Not verified

- The CI `references=fonts` dispatch (generates on ubuntu-24.04 with Python 3.12; brotli wheels for 3.12-3.14 are
  pinned) and `references=fonts:verify`: not run, no push this session. Check at the session-10 push if wanted.
- The push run's shard 4 fetching `conformance.fonts` through `tools/lfs-include.py` and passing the floor test:
  checked only locally.

## Gaps against the ask

- No case composes a CID FD matrix that changes coordinates (FreeType gives no usable cross-check for it); phase 5
  must cover that composition with hand-written tests (logged).
- cmap formats 8 and 10 have no corpus case (fontTools cannot write them): `CharacterMapTests` hand-builds them in
  phase 3, as the plan says.

## Gotchas

- fontTools reads no `post` 2.5 and no WOFF2 collection, strips a decompiled component's scale and XY flags (use
  `transform` / `firstPt`), and drops cmap mappings to glyph 0; the README lists the conventions the readings follow.
- Type1 glyph ids in the readings follow FreeType's order (`.notdef` first), not raw `CharStrings` order.
- `/tmp` is a small shared tmpfs; point `TMPDIR` at the root disk for generator runs and NativeAOT publishes.
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit`.
- Tests go in `tests/Darkraise.Tests/Fonts`, namespace `Darkraise.Tests.Fonts` (CI shard 4); never under `Text/`.

## Next session

1. Phase 2 (sfnt core): `src/Darkraise/Text/Fonts/` (`.editorconfig` with CS1591 as an error, `README.md`,
   `FontFile`, `FontFace`, `FontInstance`, `FontInfo`, `FontLoadOptions`, `FontLimits`, `FontWarning`) and `Sfnt/`;
   `SfntConformanceTests` over the TrueType and collection cases, the namespace guard, AOT checks for `Text/Fonts`
   and `Sfnt` with the four pinned counts raised. Start by reading README §Fonts corpus and one reference file.
