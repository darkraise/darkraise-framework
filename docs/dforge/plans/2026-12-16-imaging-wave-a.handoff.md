# Imaging wave A handoff 73 — 2026-12-18

- The four epic plans are built on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Build decisions go in the plan's Log; an auto run takes the recommended option of an owner's choice and logs it.
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit; nothing
  pushed. `master` has 28 commits the branch lacks (gate 1 fails in every epic report until the owner merges).
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-51 done. Next: the wave Verify (D6, session 65).
- The four epic reports exist: `docs/dforge/plans/2026-12-16-avif-decode.verify.md`, `2026-12-16-heic-decode.verify.md`,
  `2026-12-16-jpeg-xl-decode.verify.md`, `2026-12-16-text-shaping.verify.md`. Each stays open until the owner accepts it.

## Commands

```bash
git log --oneline master..feat/imaging-wave-a | wc -l
grep -n "^### Phase" docs/dforge/plans/2026-12-16-imaging-wave-a.md | grep -vc "(done)"
grep -n "^### Phase" docs/dforge/plans/2026-12-16-{avif-decode,heic-decode,jpeg-xl-decode,text-shaping}.md | grep -v "(done)"
```

## Done and checked

- Shaping Verify (phase 51): the review's three open test gaps closed in `8faecb959`, each row failing with its charge
  reverted and the judge confirming all three; the test line 27,966 of 27,968 plus 14 of 14 (known failures only),
  `FuzzHarnessAcceptanceTests` 54 of 54, NativeAOT publish clean and `darkraise-aot --expect v128` 217 of 217, tool
  tests 83 of 83; gates 2, 3, 12 pass, gate 1 fails (above). All in the shaping report.

## Not verified

- Every CI gate of the four epics (push run, fuzz campaigns, nightly corpus and sweep, scene budgets, shard time):
  the owner's push. Each epic report lists its own.

## Gaps against the ask

- The open rows of the four epic reports (owner); the wave report copies them, it does not close them.

## Gotchas

- The wave Verify runs no long gate again (wave Gates): its rows come from the four epic reports.
- An epic report's `**Plan:**` line names its epic plan alone (D3); the wave report's names the wave plan.
- `docs/dforge` needs `git add -f`; commit with explicit paths and check `git show --stat HEAD`.

## Next

1. Run dforge:verifying on the wave plan (D6): check A1 (phases 1-51 `(done)` here and in the four epic plans) and A2
   (each epic report gives every asked item a row), copy each epic report's gate rows, write
   `docs/dforge/plans/2026-12-16-imaging-wave-a.verify.md`, delete this note; that report ends the run.
