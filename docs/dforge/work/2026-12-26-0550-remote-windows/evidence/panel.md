# The panel's findings on plan.md, 2026-12-26 (one reviewer: requirements, design, feasibility, verification, risk)

Shortened to the claim and its main evidence; line numbers and phases are those of the plan as the reviewer read it.

- F1 [High] [verification] The checks of phases 2 and 3 name tool tests that are red on a Windows PC before any work: `test_remote_check.py` starts `bash`, which from Python there is the launcher of WSL (run: "execvpe(/bin/bash) failed"), and 14 tests of `test_workflows` stand in the CI plan's
  `tool-tests-windows-baseline.txt`. The CI plan ran them through its `evidence/gitbash_tests.py`.
- F2 [High] [feasibility] D7, D10, phase 3: the runner trials are the last step of a job first seen by push 1, so the first red step hides all; phase 3 promises to change phase 11's rows before phase 4, but nobody waits for the run and phase 4 reads it at its end; no push is kept for a job that never reached
  them; not under "Not tried": `remote-check.sh` and `dq` on a runner, the native publish of the quick program (`IsAotCompatible` warns at the tests' reflection), the pinned hash.
- F3 [Medium] [feasibility] By the plan's own measure phase 4 reads about 138 KB and phase 5 about 190 KB; session 7 holds 32 of the 109 tests to write.
- F4 [Medium] [feasibility] Approval 3, D10: `tools/ci-dispatch.sh` waits for the run it starts, 55 minutes; part 8 used `gh workflow run` for such dispatches. No command is named for the read.
- F5 [Medium] [verification] A7, "Known": in the last report that ran the Windows suite `Core tests` (5) and `Win32UI tests` (12) were red for other reasons (`2026-12-19-0011-data-orphans-at-save/verify.md:22`); the plan is silent on it.
- F6 [Medium] [verification] F27 names the row G32, which gets a runner test in phase 11: `work_check.py` then demands it in `planted.py`, where a test that skips is a failure.
- F7 [Medium] [design] D3: the clash of the registries can be read today (`DarkraiseTestRegistry` and `DarkraiseTestProgram`, internal, in the global namespace; by reading CS0436, which `NoWarn` settles), and the plan names only the costly fallback, which builds the core library after each change of it, 96 s.
- F8 [Medium] [design] D3, phase 8: through `darkraise-core-tests.dll` the half's tests see core's internal test helpers (`ScriptedLogin`, `LoginKeys`), which the real `Darkraise.Win32UI.Tests` does not have; that shows only in D9.
- F9 [Medium] [risk] One environment variable keeps the runner tests from emptying and switching off the Windows agent of a developer's PC.
- F10 [Medium] [risk] Rule 36 against rule 17: Pageant reached by `IdentityAgent` goes through core's connector, which never asks who owns the pipe; no README sentence and no flow says so.
- F11 [Medium] [feasibility] D7: both repairs fall to phase 4, which has no workflow file and no tool test; `Darkraise.Core.Tests.csproj` refuses any `FrameworkTestsPart` but two.
- F12 [Low] [requirements] Not told: the SSH part's open row "the agent client against Windows' own agent service" (G50 closes it); the old plan's question about a test window that answers `WM_COPYDATA`; design.md "Decided" still says that an auto run never pushes, but for part 8.
- F13 [Low] [requirements] The numbers 24 and 25 may be given twice, against dforge's contract.
- F14 [Low] [feasibility] `Needs:` of phases 4, 9 and 11 leave out phases whose run or tests they rest on.
- F15 [Low] [verification] Gate 18 is left out in silence; A3 promises both halves natively, D7 runs the half alone.
- F16 [Low] [design] N15 asks for the real `Find()` with a pipe of the test, which rule and "Tests" exclude; rule 7 does not say that what was never read must not go back to the pool either.

Checked and found right by the reviewer: the five conflicts of the patch; 145 flows, 71 and 38 tests, 46 faults, every rule in a flow; every draft test that the tables name exists; every quoted text of a fault stands once in its file; the phase lists agree with the tables.

## The judge's rulings (judge-opus), and what was done

All 16 confirmed; F2 lowered to Medium, F7, F8 and F10 to Low; no lens needs a further round.

- F1: the checks run tool tests through `gitbash_tests.py`, tried here: `test_remote_check`, `test_remote_ci_scope`, `test_guides` and the two that pin gate 19 are green that way before any work; of `test_workflows` only what is not in the baseline counts.
- F2, F3: the phases were cut again, still 12 in 10 sessions. The runner tests that need no mend come with the job in phase 3, those of the logins in phase 9, so three pushes show them before Verify; the job has two legs, and its `runner` step runs whatever was red before it; a push is kept for a job that never got
  there. The serial half has three phases in place of two, each at most 75 KB; the store's two phases have a session each. "Not tried" names the rest.
- F4: `gh workflow run`, read later by its id. F5: the state of the Windows suite stands under "Known", green in a full dispatch of 2026-12-25.
- F6: `work_check.py` leaves the runner tests out of what a fault has to name. F7: `CS0436` in the new project's `NoWarn`; the other way only when something else clashes. F8: `work_check.py` refuses a name of core's own tests in the half's.
- F9: three signs of GitHub's runner in place of one; no test empties the agent or touches its service. F10: rule 36, "Documents" and `deferred.md` 4 say it.
- F11: phase 3 decides about the split, with the files it needs, by part 8's last run. F12: "Left from before", question 9, and phase 1's line for "Decided". F13: the asks are 30 and 31. F14, F15: corrected; gate 18 stands under "Known". F16: `Find(suffix)`; rule 7 and N4 name what nobody read.

## The fixes, read once more (a fresh judge-opus)

All 16 hold. Found in the changed text, and fixed:

- G1 [Medium]: the job had Windows' agent on whenever the `runner` tests ran, so "agent off" (G47, G7) could not be shown. The step is two now, `RunnerAgentOffTests` before the service starts; G47 moved to phase 3.
- G2 [Medium]: four tests of `test_workflows` are red here beyond the baseline, for want of PyYAML. Only what is red after the phase and not before it counts.
- G3 [Low]: an old phase number in `contract.md`. G4 [Low]: the KB of phases 6 and 8 are on top of the phase before. G5 [Low]: phase 9 needs phase 4. G6 [Low]: `work_check.py` refuses every name in `Darkraise.Tests` but the guards'.
- G7 [Low]: `Find` has two overloads in place of an optional parameter, which a method group does not take.

## Changed at the approval, 2026-12-26

The owner approved all but question 4 and added ask 32. So:

- No test reaches the Credential Manager of a PC whose owner has not said yes: the switch `DARKRAISE_CREDENTIAL_TESTS`, the level `vault` and the class `CredentialManagerTests` (D12, "Tests" in `contract.md`). V8, V10 and N30 moved from phase 10 to phase 3, because only a push run answers them and rules 22 and 23 rest on the answer.
- No time limit goes up (D13). `work_check.py` compares them with the commits of `bases.txt`. It was tried on a copy: a limit raised, taken away, made a variable or new and too long, of a job, a step, a test program's `--timeout` and a script, each is named; a new one within the limit passes.

A fresh judge-opus read these changes; all it found is confirmed and fixed:

- H1 [Medium]: a third draft test, `NativeStructTests.Each_import_that_reads_credentials_reaches_Windows`, reads the Credential Manager with no condition, and the check did not see it. Phase 1 gives it the switch before the first run, phase 2 moves it, and the check looks for reads and lists too.
- H2, H3 [Medium]: false alarms of the check when a second base is added or `remote-check.sh` hands on an argument more. It counts by the base with the fewest limits and names a limit by the command alone.
- H4 [Low]: a `--timeout` that is taken away was not named. H5 [Low]: a renamed step could get 15 minutes; a split keeps name and limit (D13). H6 [Low]: who writes the answer of V8, V10 and N30 down when push 1 did not reach them (D10).
