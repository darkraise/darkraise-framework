# Verification: The Windows suite in under 30 minutes

**Plan:** docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md · **Branch:** feat/remote-windows-suite · **Head:** 0bbf41fc8 · **Date:** 2026-12-27
**Took:** 2.2 hours · 3 sessions · longest for the yardstick, the old job's run of 52 minutes

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | leave both time limits as approved | Shall a core program that hangs be ended before its job is, finding F1?: each mend changes D3 or D4, a shorter limit could turn a slow run red, and no push is left to prove it | `--timeout 900` for `Core tests` now; a longer job limit | no asked item; item 3 | a yes to item 3: one number in `ci.yml` and its pin in `test_windows_parts.py`, a push, one `windows=true` dispatch |

**Approved steps:** line 1, the push: 4 of 4, the last a1f955575 · line 2, reading the push run: used in each session, free of count · line 3, the old job: once, run 52045561627 · line 4, the split suite: 2 of 3, runs 52048058676 and 52053393443 · line 5, the rest of the suite: 1 of 2, run 52055772767 · line 6, the scenes: 1 of 2, run 52055773844

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | The run ends in under 30 minutes, each job in 25 or less, by jobs side by side that build only what they need | done and checked | two runs, 20.2 and 21.2 minutes from the start to the last job, no job over 21.2: `windows_run.py 52045561627 52053393443` → `evidence/gate-windows.txt`, and `evidence/split-run-1.txt`. The old job alone took 52 minutes on the same day. `ci.yml` opened: five parts, and `windows (solution)` alone builds the whole solution |
| 2 | No test dropped, no trait left out, no limit raised, no floor lowered, and how that is proved | done and checked | the first split run has the same tests as the old job on the same `src`, `tests` and `samples`, none gone, new or newly skipped, and every step ran (`evidence/split-run-1.txt`); the second has them too. One test was newly red in the first, by the cleanup of its folder; mended, and green in the second. `test_windows_parts` holds it from now on: 11 tests pass, and `break_parts.py` was red for eight broken copies of `ci.yml` |
| 3 | Two dispatches of one commit started together are told apart | done and checked | gates 20 and 13 started side by side; GitHub made both runs at 04:18:08Z on a1f955575, and each command ended with its own, 52055772767 and 52055773844 (`evidence/gate-rest.txt`, `evidence/gate-scenes.txt`); test `test_each_of_two_dispatches_started_together_waits_for_its_own_run` passes |

## Gates

| Gate | Command | Result | Time of budget |
|---|---|---|---|
| Tool tests of the changed files | `bash evidence/tool_check.sh …`, the check of the phases with `test_windows_parts`; `evidence/gate-tools.txt`. After the fix the modules that use the changed helper ran again: `evidence/gate-tools-f2.txt`, exit 0 | pass, known failures only | 99 s of 120 s |
| Scripts 2, 3 and 12 | `bash -c 'git ls-files "src/*.csproj" …'`, as the plan has it; `evidence/gate-scripts.txt` | pass | under 10 s of 10 s |
| Push run (5, 15, 16) | `tools/ci-wait.sh --event push '@{u}'`; green on a1f955575, one commit earlier, in run 52052534087 | on CI, until its run is read | 8.1 min of 30 min |
| Windows suite | `python evidence/windows_run.py 52045561627 52053393443`; exits 1 by one finding, the changed file of the mended test, which the Log names by phase 4's rule; `evidence/gate-windows.txt` | pass, known failures only | 9 s of 60 s |
| Rest of the suite (20) | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`; green on a1f955575, one commit earlier, in run 52055772767 | on CI, until its run is read | 11.7 min of 30 min |
| Scene budgets (13) | `python tools/gates/scene_budgets.py`; green on a1f955575, one commit earlier, in run 52055773844 | on CI, until its run is read | 4.2 min of 12 min |
| On CI | gates 5, 15 and 16 by the push run, gate 20 by run 52055772767, on the last pushed head; green on a1f955575, one commit earlier, in run 52052534087 | on CI, until its run is read | 8.1 min of 30 min |

The runs on GitHub are of a1f955575, the last pushed head. The head of this report, 0bbf41fc8, is one commit later and changes one tool test, `tools/tests/test_ci_wait.py`, and documents. That test and those that use its helper ran on this PC with the change; no push was left, so no CI run has seen it: item 4. So the four gates of GitHub stand as `on CI` for the head, though each was green on the commit before it. The change can reach only the tool tests, gate 16 of the push run and the job `tools` of gate 20; the scenes and the Windows suite do not read it. The gates 1, 4, 6 and 14 are the owner's at the landing, as the plan says.

## Review

**Reviewed:** 0bbf41f by dforge:judge-opus-xhigh, dforge:judge-opus; 7 confirmed, 0 refuted
**Confirmed and not fixed:** F1 Medium: a core program that hangs is cut off by its 30-minute job before `test.sh` can say `TIMED OUT`; the mend changes a decision of the owner's, item 3
**Not confirmed by the review:** A4, because gates 20 and 13 still ran; both have ended since, each with its own run

- F2 Medium, fixed in 0bbf41fc8: the tests' helper `dispatches()` accepted an input without `inputs[…]`, so the rewritten dispatch tests asked less than the old ones. The judge read the fix, the whole of what 0bbf41fc8 changes outside the documents: gone, and nothing asks less.
- F6, beyond the asks: `tools/ci-capture.sh:84` says "no run was dispatched" also when one may have started. Older than this work.
- Not checked by the reviewers: the dispatch call with gh 2.46 on the Linux host.

**Low, listed and not fixed:**

- F3 `tests/Darkraise.Win32UI.Tests/Git/WindowsProcessLauncherTests.cs:457`: the cleanup is tried again for 10 s after every test of the class, not only the one that needed it, and its comment gives a cause that nobody found. Waiting for the killed children in that one test would be narrower
- F4 `evidence/windows_run.py:24`: `Core tests` of three jobs are read as one step that was red before, so an acceptance program that ends red with every test green would not be reported. In run 52053393443 that step was green in `windows (solution)`
- F5 `evidence/tool_check.sh:6`: still excuses `test_core_runs_both_assemblies`, which passes on this PC now
- F7 `docs/guides/ci.md:15`: names the results `test-results-<part>`; those of the data parts are `test-results-data-<part>`
- F8 `.github/workflows/ci.yml:237`: `Data runs agree` starts `python3` where D3 keeps every command; it runs on Linux now

## Not in scope, noticed

- Who held the folder of `WindowsProcessLauncherTests.A_child_started_meanwhile…` in run 52048058676 is not known. One green run since the mend does not prove a rare race gone.
- 15 tests of the Windows suite are red as before, so `ci-dispatch.sh windows=true` exits 1.
- Items 1 and 2 of `deferred.md`: `windows=true` and `macos=true` dispatches of one branch cancel each other, and the imaging branch has split the same job in another way.
- `test_ci_wait` takes 97 s as one module and 23 s with its tests side by side: `tool_check.sh` takes single test names.

## Next

1. **Recommended:** Push the last commit and read its push run — no CI run has seen the fix of Verify, item 4 · `ALLOW_PUSH=1 git push origin feat/remote-windows-suite`
2. Settle item 3, a shorter limit for the core programs — a hang would then be named in place of a cancelled job · `Continue docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md: item 3, --timeout 900 for Core tests`
3. Mend F3 and F7 before it lands — a narrower cleanup, and the right artifact name in the guide · `Continue docs/dforge/work/2026-12-27-0834-windows-suite-time/plan.md: fix F3 and F7`
