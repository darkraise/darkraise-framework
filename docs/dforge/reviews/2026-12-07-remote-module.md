# Review record: 2026-12-07-remote-module

Plan: docs/dforge/plans/2026-12-07-remote-module.md
Retained: 2026-12-08

Review depth: full (spec)
Acceptance QA: complete — 15 pass, 0 fail, 0 flaky, 0 cannot-test, 1 demo
final review lens security — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens test-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,type-design=0,docs-comments=0
Test ratio: 5464 test / 526 code lines (daec198..b243eaf)
Final review: clean (commits daec198..b243eaf)

## Amendments

## A1 — Header
Reason: the run commits on `auto/remote-module` and CI runs on pushes to `feat/**` only, so pushing the local `feat/remote` sends none of the work and A10 would be read from a run that never built the module, or from none.
Cost if wrong: `origin/feat/remote` holds the auto run's commits before the owner has reviewed them; only an owner's force push takes them back.
### Old
````text
- Pushes: no task pushes. The branch is pushed for CI once, after the last task, by the gates step (`ALLOW_PUSH=1 git push origin feat/remote`, spec §4.13 and `CLAUDE.md`'s standing rule); never `master`, never a tag. A10 is read from that push run.
````
### New
````text
- Pushes: no task pushes. The run's commits are on `auto/remote-module` and the run never moves the local `feat/remote`, while CI runs on a push to `feat/**` only. The gates step therefore pushes the run's HEAD to the remote branch once, after the last task. First `git merge-base --is-ancestor auto/remote-module HEAD` must exit 0 (HEAD holds the run's work); if it does not, stop and report without pushing. Then `ALLOW_PUSH=1 git push origin HEAD:refs/heads/feat/remote` (spec §4.13 and `CLAUDE.md`'s standing rule), which fast-forwards `origin/feat/remote` or creates it. If the remote refuses the push as not a fast-forward, stop and report; never force. Never `git push origin feat/remote` (the local base does not hold the work), never `master`, never a tag. A10 is read from the push run of HEAD's commit (`tools/ci-wait.sh --event push <HEAD's commit id>`).
````
