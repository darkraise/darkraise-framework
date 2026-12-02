# Review record: 2026-11-30-register-sweep-3

Plan: docs/dforge/plans/2026-11-30-register-sweep-3.md
Retained: 2026-11-30

Review depth: standard (spec,task-risk:2)
Acceptance QA: complete — 11 pass, 0 fail, 0 flaky, 0 cannot-test, 3 demo
Final review: parked — tools/lib.sh:11 tools/test.sh cannot start on Linux — Ruling: the code stands on this branch. Add a deferred row to docs/dforge/registers/2026-11-25-ci-on-ghr.md — the finding is real but neither a one-line fix (lib.sh:46 falls back to $TEMP, also unset on Linux) nor this plan's work (test.sh is a Windows tool; a Linux port is named by neither spec nor plan); nothing downstream depends on it — cost if wrong: one more small commit on a later branch
Final review: clean (commits 96384ec4a..6a758c904, 1 parked)

## Amendments

## A1 — Task 2
Reason: gate 4 must apply take's attempt rule, and it already loads run.py, so the rule should live once in run.py.
Cost if wrong: two small helpers in run.py that gate 4 could have done without.
### Old
````text
1. Add `run_attempt()` to `run.py` with C1's rule (the bench's `tools/benchmarks/run.py:153-157` is the model).
2. `new_report`: add `"runAttempt": None` right after `"runId"`. `run_steps`: set `report["runAttempt"] = run_attempt()` on the line after `report["runId"]`. `ledger_line`: emit `"runAttempt"` right after `"runId"`.
3. `take`: before reading `campaigns.jsonl`, validate the ledger's attempt by C2, raising C3's invalid message. Read every existing line's pair by C2 (an absent or null attempt is 1), and refuse the report's pair with C3's repeated message. Print C3's success line. Everything else in `take` stays as it is.
````
### New
````text
1. Add `run_attempt()` to `run.py` with C1's rule (the bench's `tools/benchmarks/run.py:153-157` is the model). Beside it add C2 as two module-level functions, the only place the rule is written (gate 4 calls them through the `run` module it loads, Task 3): `valid_attempt(value)` returns `value is None or (type(value) is int and value > 0)` (`type(...) is int` refuses `True` and `1.0`), and `attempt_of(line)` returns `line.get("runAttempt") or 1`.
2. `new_report`: add `"runAttempt": None` right after `"runId"`. `run_steps`: set `report["runAttempt"] = run_attempt()` on the line after `report["runId"]`. `ledger_line`: emit `"runAttempt"` right after `"runId"`.
3. `take`: before reading `campaigns.jsonl`, refuse the ledger line when `not valid_attempt(ledger.get("runAttempt"))`, raising C3's invalid message. Read every existing line's pair as `(line.get("runId"), attempt_of(line))`, and refuse the report's pair `(ledger["runId"], attempt_of(ledger))` with C3's repeated message. Print C3's success line. Everything else in `take` stays as it is.
````

## A2 — Task 3
Reason: gate 4 must apply take's rule; calling run.py's helpers from A1 keeps one copy of it.
Cost if wrong: two signature changes in fuzz_floor.py, which only its subprocess tests call.
### Old
````text
1. `ledger_lines`: for each parsed line, validate `runAttempt` by C2, raising C4's invalid message with the file's line number (blank lines keep counting, as `enumerate` does today).
2. `unique_runs`: key on `(line["runId"], line.get("runAttempt") or 1)`; the conflict message is C4's.
````
### New
````text
1. `ledger_lines(repo, run, target)`: for each parsed line, raise C4's invalid message with the file's line number when `not run.valid_attempt(line.get("runAttempt"))` (Task 2's helper; blank lines keep counting, as `enumerate` does today). Do not write the rule again in `fuzz_floor.py`.
2. `unique_runs(run, target, lines)`: key on `(line["runId"], run.attempt_of(line))`; the conflict message is C4's, with `n` = `run.attempt_of(line)`. `main` passes the `run` it already loads to both: `valid_lines(repo, run, target, unique_runs(run, target, ledger_lines(repo, run, target)), out)`.
````

## A3 — Task 4
Reason: the fixture's fake replay cannot produce a missing verdict or a missing kind, and the process assertion the task extends does not exist.
Cost if wrong: two extra keys in a test fake and one extra subTest.
### Old
````text
- Extend the existing cancellation test in `tools/tests/test_fuzz_run.py` with `report["harnessError"] is None`, and the existing no-leftover-process assertion of the harness-error test with the replay-refusal path (A8).
````
### New
````text
- Extend the fixture's fake `darkraise-fuzz` replay in `tools/tests/test_fuzz_run.py` (the `replay.json` plan read near `:136-151`) with two plan keys. `"noVerdict": true` prints nothing to stdout before `sys.exit(plan["exit"])`. `"dropKind": true` leaves `kind` out of the printed verdict. `test_replay_refusal_leaves_a_report` gives its second artifact `{"exit": 2}` in one subTest and `{"exit": 1, "noVerdict": true}` in the other. `test_unexpected_errors_and_early_failures_leave_a_report` gets its `KeyError` from `{"exit": 1, "dropKind": true}`.
- Extend `ProcessTests::test_groups_and_cancellation`. In its `SIGTERM during the campaign` subTest, assert `report["harnessError"]` is None (A8). Add a last subTest `a replay refusal stops every group`: after `self.fixture.forget("driver-pgid", "driver-sleeping")`, write `replay.json` as `{"crash-a": {"exit": 2}}` and run with `FAKE_DRIVER_CHILD=1` and `FAKE_FINDINGS=crash-a`. Assert exit 2, `harnessError` set, and `os.killpg(self.pgid(), 0)` raising `ProcessLookupError` (A8). No existing harness-error test asserts that no process is left, so this subTest is that assertion. It guards A8 and may already pass before Step 3.
````

## A4 — Task 5
Reason: `scripts/register` is the dforge plugin's tool, not a file in this repository.
Cost if wrong: one lookup of the tool's usage line.
### Old
````text
5. Registers: `register set` fuzz #10 and #11 `done`, each with a note naming its tasks, units and acceptance numbers (#10: Tasks 1-3, U1, A1-A5, A14; #11: Task 4, U2, A6-A8); aot-matrix #12 `verify`, note `U3 (Task 1): A9, A10, A13 (Task 1 Step 0 results); A11 owed: the end-of-epic push (bench #20)`. Run `scripts/register check` on both.
````
### New
````text
5. Registers, with the dforge plugin's register tool (`bash <dforge plugin root>/scripts/register`; it is not in this repository; `register set FILE ID STATE --note TEXT`): set fuzz #10 and #11 to `done`, each with a note naming its tasks, units and acceptance numbers (#10: Tasks 1-3, U1, A1-A5, A14; #11: Task 4, U2, A6-A8); set aot-matrix #12 to `verify`, note `U3 (Task 1): A9, A10, A13 (Task 1 Step 0 results); A11 owed: the end-of-epic push (bench #20)`. Run the same tool's `check` on both register files, and never edit the register tables by hand.
````

## A5 — Header
Reason: the run is on auto/register-sweep-3 stacked on sweep 2, and the header names the base branch.
Cost if wrong: none; the line states the branch the ledger records and the push Decision 3 already implies.
### Old
````text
**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-aot-matrix` on `auto/register-sweep-2` (spec `Worktree: in-place`, Decision 3), where the spec is committed (`ee8bd50a6`)
````
### New
````text
**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-aot-matrix` on `auto/register-sweep-3`, cut from `auto/register-sweep-2` at `96384ec4a` (spec `Worktree: in-place`, Decision 3: sweep 3 stacks on sweep 2); never switch to or commit on `auto/register-sweep-2`. This branch's tip holds both sweeps, so the one end-of-epic push (A11) carries this tip. The spec is committed at `ee8bd50a6`.
````
