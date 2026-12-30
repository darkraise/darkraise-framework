# Verification: Remote: a push run far below 30 minutes, and a local check below one

**Plan:** docs/dforge/work/2026-12-25-2243-remote-ci-time/plan.md · **Branch:** feat/remote-ci-time · **Head:** 27169def4 · **Date:** 2026-12-26
**Took:** 4 hours · 7 sessions · the longest wait was for GitHub's runners (20 minutes of queue in one push run)

A push run of a `feat/remote*` branch has 7 to 11 minutes of work now, where it had 25 jobs and 49 minutes. The last one ended 7.9 minutes after its push. One of the
four push runs still passed 30 minutes, by the queue for runners alone, which this branch cannot prevent: asked item 1 stays open for that.

## Choices made for the owner

None.

**Approved steps:** 1, the `rest=true` dispatch: twice, 51825184464 on 93ab49f9c (started by the owner) and 51837600074 on 27169def4; used up. 2, `ci-wait.sh --event push`: on 51821351703
(stopped again at the owner's word), 51832989613 and 51836581828; it cancelled nothing. 3, the push: b6680250d, 93ab49f9c, 3d658a7f8 and 27169def4, never with force.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | A push run ends within 30 minutes, also on a slow runner | gap | item 4: the work is met, 7.0 to 10.8 minutes in four runs, and at 1.6 times no job of the last run passes 12.0 of its 15 (`job_times.py 51836581828`, exit 0). The queue is not: whole runs took 7.9, 10.7 (red, repaired), 19.3 and 30.9 minutes, the last with 20.2 of queue. Closing it: D1 on `master` and dispatches started one after another, or the owner's word that a run late by its queue alone is accepted |
| 2 | Nothing that a run proves is lost; what moves is named with its reason | done and checked | `test_remote_ci_scope.py` (15 tests) holds every job and tool test file in one of the two halves; `rest=true` run 51837600074 on 27169def4 is green, 18 jobs, the longest 10.9 minutes (`job_times.py --measured`, exit 0); the reasons are the plan's table |
| 3 | A phase's checks take a minute at most, with the times before and after | done and checked | `tools/remote-check.sh` after a changed file: 37.1 to 38.6 s in five runs (`evidence/after-local.md`) and 39 s after the review's fix, before 58 s; 4,802 tests pass, 74 skip. After a change outside the module it builds the libraries first and says so: 96 and 108 s today |
| 4 | Nobody waits more than 30 minutes; a later run is cancelled and its slow part named | done and checked | `test_ci_wait.py` (17 tests); the rule stands in `CLAUDE.md` under "CI"; `tools/ci-wait.sh --event push` held the last two push runs. No real run has been cancelled by it yet. It holds `feat/remote*` alone, by the owner's answer 5 |
| 5 | The first phase saves the most minutes; the first fast run proves part 6 too | done and checked | phase 1 is the smaller `Nightly` (abadea6cd), which counts once it is on `master`; part 6 is in every push run, 51836581828 the last green one |
| 6 | A hang in `framework-aot` leaves time for the journal | done and checked | steps of 8 and 4 minutes in a job of 15, held by `test_a_hang_in_framework_aot_leaves_time_for_its_journal`; the publish took 300 s at most since the repair, at 1.6 times exactly its 8 minutes, so it has nothing to spare (item 5, later) |

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Scripts 1, 2, 3 and 12 | `bash -c 'git merge-base --is-ancestor master HEAD && …'` (`evidence/script-gates.txt`: gate 1 alone is red, `master` is 77 commits ahead; 2, 3 and 12 pass; item 3) | fail (also at base: yes) | 0.1 s of 10 s |
| Local check | `tools/remote-check.sh` (after a changed file; the first run after the fix built the library anew, 96 s) | pass (4802 tests, 0 fail) | 39 s of 60 s |
| Push run | `tools/ci-wait.sh --event push '@{u}'` | pass (run 51836581828 on 27169def4) | 474 s of 1800 s |
| On CI: gates 5, 15 and 16 | the same push run | pass (run 51836581828 on 27169def4) | 474 s of 1800 s |
| On CI: gate 20 | `gh workflow run ci.yml --ref feat/remote-ci-time -f rest=true` (`Data runs agree` and `Webview tests (JIT)` are green) | pass (run 51837600074 on 27169def4) | 660 s of 1800 s |

Not of this plan: gate 14 is red from `master`'s own nightly, and gates 4, 6, 10 and 13 belong to the landing of the Remote parts.

## UI

None: the work has no user interface.

**Demo list for the owner:** none

## Review

**Reviewed:** 9150c47ae by dforge:judge-opus; 4 confirmed, 0 refuted
**Confirmed and not fixed:** none
**Not confirmed by the review:** asked 2 for want of a `rest=true` run on the last head; run 51837600074 has shown it since

- F1, Medium, fixed in 6282877f7: the local check compiled against a `Darkraise.dll` with an old copy of the module, so a use of a type that was renamed or deleted still passed. The library
  is built without the module now. Shown with a class renamed and its uses left: five errors, exit 1.
- F2, Medium, fixed in 27169def4: `test-remote` left out two guards that read the module's own test files. It runs them now (14 tests, 4 s). The test that pins the step's namespaces asks for more than before.
- F3, Medium, fixed in 9150c47ae: `job_times.py` said `ok` for a run with a red or cancelled job. It exits 1 now, seen on run 51814140947.
- The judge read the three fixes: all gone, nothing new. It also confirmed the kinds of items 3, 4 and 5.
- Not checked by the reviewers: `tools/dq` was read and has no test; the askpass publish was tried on win-x64 and linux-x64, not in the `aot=true` legs for linux-arm64 and osx-arm64;
  `tools/remote-check.sh` has not run on Linux, only its tool tests have.

**Low, listed and not fixed:** F4, `docs/dforge/gates.md:83`: gate 5 keeps `Budget: 900s` beside the sentence that gives a `feat/remote*` run 30 minutes. A sentence there mends it;
the number stays, because `test_verification_speed_qa_acceptance.py` holds it for the other branches.

## Not in scope, noticed

- A `rest=true` dispatch beside `bench`, `fuzz`, `scenes`, `references`, `captures` or `webview` runs no rest and is not refused; gate 20's `--expect-step` catches it.
- A dispatch with `aot=true` alone runs no analyzer any more; the push run and `rest=true` do.
- `CLAUDE.md` says that `test-remote` runs the guards in the root namespace; since F2 it also runs those of `Darkraise.Tests.Testing` and `Darkraise.Acceptance.Tests`.
- For the next plan here: `tools/ci-wait.sh --event push` cancels a run of this branch that is older than 30 minutes, also one that only waits in the queue.
- Not taken up, in `deferred.md`: fewer runner hours for the fuzz campaigns (1), the short push run for the other programmes (2), `master` into the branch before the parts land (3).

## Next

1. **Recommended:** Take the smaller `Nightly` to `master` and push it — it frees 12 of the 20 runners and is the first half of what closes asked item 1 · `git -C D:/Repositories/Personal/darkraise-framework cherry-pick abadea6cdef7da388951ab2ec1c17c9e5e14affc`
2. Settle item 4: accept a run that is late by its queue alone, or plan the staggered dispatches — the plan stays open until then · `Continue docs/dforge/work/2026-12-25-2243-remote-ci-time/plan.md`
3. Build part 8, certificates and security keys — it is approved, and its push runs are short now · `Build docs/dforge/work/2026-12-25-2315-remote-certificates/plan.md (dforge:using-dforge).`
