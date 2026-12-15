# Font parsing handoff 1 — 2026-12-15

- Commits are local only; the owner pushes. `feat/**` may be pushed for CI with `ALLOW_PUSH=1` (planned at the end of
  session 10 only). Never push `master` or tags.
- One phase per session (plan §Sessions); commit at the end of each phase, keep the branch, no merge unless told.
- Builds and test runs on the dev host run under the memory cap (`tools/test.sh` applies it itself; wrap any other
  build or publish in `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%` with a timeout).
- Owner decisions of 2026-12-15 are in the plan's `**Approved:**` line and `## Log`: `avar` 2 deferred, plain Type1
  only, no benchmark rows, Vector canvas runs as a parallel lane.

## Where things are

- Repository `/root/repositories/darkraise-framework-imaging`, branch `feat/font-parsing` cut from `master`
  (`a63d26c10`), head `cfc7ab76b` (the spec and the M3 register edit). Nothing pushed.
- The imaging home worktree normally idles detached at `master`; it carries this epic's branch because dforge's
  nested-worktree guard refused a harness worktree. After the merge it goes back to `git switch --detach master`.
- The plan: `docs/dforge/specs/2026-12-15-font-parsing-design.md`, approved. Phases done: none. Next: phase 1,
  "Corpus and references".
- The M3 register `docs/dforge/registers/2026-11-24-m3-fonts-vector.md` row 1 names the spec; rows 2 and 3 carry the
  notes on `EBDT`, `kern` and AAT.

## Commands

```
DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh --project core "FullyQualifiedName~Fonts.FontCorpusFloor"
git lfs pull --include "tests/assets/verification/conformance/fonts/**"
python3 tools/conformance/fonts_generate.py        # to be written in phase 1
git add -f <paths under docs/dforge>               # docs/dforge is git-ignored
```

## Done and checked

- Spec written, reviewed by five lenses and an Opus judge (52 confirmed findings fixed, the fixes re-checked by the
  judge), approved by the owner — the plan's `**Panel:**` and `**Approved:**` lines.
- Committed as `cfc7ab76b` — `git log --oneline -1`.

## Not verified

- Every external-tool claim in D11 and D12 (fontTools' WOFF2 and Type1 support and its `getBestCmap` order, Google
  `woff2_compress` collections, FreeType's Type1 and CFF dumps, the fonts' licences and Reserved Font Names, the W3C
  test files' licence): fontTools is not installed on the dev host. Phase 1 checks each while writing the generator;
  a claim that fails is a plan change logged in `## Log` and, if it changes scope, a question for the owner.
- The 25 MB commit-gate corpus budget: measured when the corpus is built.

## Gaps against the ask

- None yet; nothing is built.

## Gotchas

- `python3 -c "import fontTools"` and `import brotli` fail on the host: the generator creates its own pinned virtual
  environment (network to PyPI is needed; unverified).
- `/tmp` is a small shared tmpfs; point `TMPDIR` at the root disk for big generator runs and NativeAOT publishes.
- `tools/test.sh` with a filter text skips its LFS check: always set `DARKRAISE_CONFORMANCE_GATES=commit` after
  `git lfs pull`, or pointer rows skip instead of failing.
- Tests go in `tests/Darkraise.Tests/Fonts`, never `tests/Darkraise.Tests/Text` (`SliceGuardTests` forbids it).
- dforge 6.0.0 ships no `scripts/`; the 5.11.0 scripts still work for `handoff`.

## Next

1. Phase 1: write `tools/conformance/fonts_generate.py` (pinned virtual environment with fontTools and brotli, the
   FreeType cross-check `tools/conformance/font_reference.c`, Google `woff2` 1.0.2), fetch and pin the D12 fonts with
   their licence texts, generate `cases.json` and the references, register `conformance.fonts`, document the set in
   the conformance README, and add `FontCorpusFloorTests`.
2. Parallel lane (owner decision 2): the Vector canvas spec, started in its own session and worktree, not on this
   branch.
