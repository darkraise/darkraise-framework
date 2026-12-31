# What this work leaves for later

## 1. A `windows=true` and a `macos=true` dispatch of one branch cancel each other

- Kind: later
- Why: the concurrency group of `ci.yml` leaves out both inputs, so GitHub takes the second for a repeat of the first. It waits since 2026-12-14 in row 13 of `docs/dforge/registers/2026-11-24-m13-hardening.md`. One run with both inputs works
- Affects: nothing

## 2. The imaging branch has split the same job in another way

- Kind: later
- Why: `origin/feat/imaging-wave-c` (43db34242) has the parts `core` and `rest`, and a step `SQLite engine tests`. Whoever lands second meets a conflict in the job `windows` and in the tests that pin it. The five parts hold everything of `rest`; the SQLite step belongs into `core`, with its line in `test_windows_parts.py`
- Affects: nothing

## 3. A program that hangs in the Windows suite is cut off by its job before it is named

- Kind: only yours
- Why: finding F1 of Verify. D4 ends each part after 30 minutes, D3 keeps `--timeout 3600` of `Core tests`, and `tools/test.sh` prints `TIMED OUT after` only once a program has ended. So a hung core program ends as a cancelled job without that line, and in `windows (solution)` the Win32UI and editor suites do not run. The step still shows which part hung, and nothing hangs today. Both decisions are the owner's, and no push is left to prove a change of `ci.yml`
- Affects: nothing
- Closing it takes: a yes to a shorter `--timeout` of the step `Core tests` in `.github/workflows/ci.yml` and of its pin in `tools/tests/test_windows_parts.py`, then a push and one `windows=true` dispatch. 900 s is proposed: the programs take 7.5 to 10.7 minutes, and the acceptance program, which starts about 9 minutes into its job, 7.5 to 8.3. The line then names the program; the hung test itself is named in `windows (framework)` alone, whose host keeps a journal. After a hang in `solution` the later suites may still not finish
- Judged: dforge:judge-opus
- State: dropped — settled: the owner said yes on 2026-12-27; `--timeout 900` and its pin are in d492d624c, and run 52059199524 ran all three programs within it

## 4. The fix of Verify is not proved by a push run

- Kind: push or release
- Why: the pushes of approval 1 are used up. The commit after a1f955575 changes `tools/tests/test_ci_wait.py` alone, beside documents; its tests are green on this PC, but the push run has not seen it
- Affects: nothing
- Closing it takes: `ALLOW_PUSH=1 git push origin feat/remote-windows-suite`, then `tools/ci-wait.sh --event push '@{u}'`
- Judged: dforge:judge-opus
- State: dropped — settled: pushed with d492d624c by the owner's word; push run 52058283777 is green

## 5. Two tests of `Darkraise.Tests` were red once in the Windows suite

- Kind: later
- Why: run 52059199524 on d492d624c, and no earlier run that is known. `ConnectionPoolTests.Disposal_awaits_background_closes(path: "reset then close")` waits at most 5 s for a step of the thread pool; it stands since 2026-12-08 in row 13 of `docs/dforge/registers/2026-12-08-data-bulk-concurrency.md` as one that fails under load. `WorkerProcessTests.A_process_that_does_not_answer_in_time_times_out_and_disposing_it_ends_the_process` finds the worker in `Process.GetProcesses()` right after it has ended, cause unknown. Tried: both 8 times on this PC, green. Not this work's code, but by the plan's rule the Windows gate is failed
- Affects: nothing
- Closing it takes: the cause of the second first, then a mend of each in `tests/Darkraise.Tests/Data/Drivers/Pooling/ConnectionPoolTests.cs` and `tests/Darkraise.Tests/Assets/Sweep/WorkerProcessTests.cs`, a push and one `windows=true` dispatch; or the owner's word that they stay
