# Review record: 2026-11-29-register-sweep-2

Plan: docs/dforge/plans/2026-11-29-register-sweep-2.md
Retained: 2026-11-30

Review depth: full (spec,task-risk:7)
Acceptance QA: complete — 26 pass, 0 fail, 0 flaky, 0 cannot-test, 3 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 2 Important, 0 Minor; fixed 2, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-bash=0,lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 3198 test / 361 code lines (e10d169..a610755)
Final review: clean (commits e10d169..a610755)
Final review: clean (commits a610755..6a758c904, covered by register sweep 3's final review)

## Amendments

## A1 — Task 7
Reason: CI sets `GITHUB_RUN_ATTEMPT`, so the unset case fails on the pool unless Task 7's fixture drops it.
Cost if wrong: one fixture line.
### Old
````text
- `test_bench_run.py::test_run_attempt_recorded` (unit, table): a run with `GITHUB_RUN_ATTEMPT=2` gives a report with `runAttempt == 2` and a `ledger` line with `runAttempt == 2`; `GITHUB_RUN_ATTEMPT` of `0`, `x` and unset each give `runAttempt` null in the report; fails today (no field).
````
### New
````text
- `test_bench_run.py::test_run_attempt_recorded` (unit, table): a run with `GITHUB_RUN_ATTEMPT=2` gives a report with `runAttempt == 2` and a `ledger` line with `runAttempt == 2`; `GITHUB_RUN_ATTEMPT` of `0`, `x` and unset each give `runAttempt` null in the report; fails today (no field). `Fixture`'s `environment()` drops an inherited `GITHUB_RUN_ATTEMPT` (CI sets it to 1 in every job), and these cases set it only through an explicit per-run environment override, so the unset case also holds on the pool.
````

## A2 — Task 5
Reason: the auto run pushes nothing, so the pool compile this step relies on never happens during the run.
Cost if wrong: an image pull and a few minutes; the fallback line is used when docker is unavailable.
### Old
````text
Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS, `PngBenchBuildTests` skipped here; it runs on the pool in Task 10.
````
### New
````text
Run: `python3 -m unittest discover -s tools/tests`. Expected: PASS, `PngBenchBuildTests` skipped here.

Then compile and run it once in a throwaway container, because the pool compile waits for the owner's push: when `timeout 10 docker info` succeeds, run `timeout 900 docker run --rm --name rs2-pngbench -v "$PWD":/w:ro -w /w/tools/tests debian:trixie bash -c 'apt-get update -qq && apt-get install -y -qq --no-install-recommends gcc libc6-dev pkg-config libpng-dev zlib1g-dev python3 >/dev/null && python3 -m unittest -v test_benchmark_corpus.PngBenchBuildTests'; docker rm -f rs2-pngbench 2>/dev/null`. Expected: every `PngBenchBuildTests` case `ok`, none `skipped`; a failure is fixed in this task. When `docker info` fails, or the image or packages cannot be fetched, append `Task 5: PngBenchBuildTests not run locally (<reason>); A11 and the native half of A12 unverified until the owner's push` to the ledger and go on.
````

## A3 — Task 10
Reason: an auto run never pushes or dispatches without a consented Early CI line, and the spec sets `Early CI: none`.
Cost if wrong: A22, A23 and bench #8 wait for the owner instead of closing in the run.
### Old
````text
- [ ] **Step 2: Push and wait**

Run the Integration check. Expected: the pool run green; its log shows the tool-check step passed and `PngBenchBuildTests` ran (not `skipped`). A red run is fixed in a new commit and pushed again; A22 is read on the last commit.

- [ ] **Step 3: Dispatch the bench job**

Run: `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true`. Expected: exit 0; the report artifact holds both PNG rows and no error; `gh run view <id> --log` holds the summary lines `run.py --summary` printed.

- [ ] **Step 4: Record**

Write the summary lines into bench #8's note; give each closed row a note naming, per sub-finding, its spec unit (U1-U10) or the spec's Decision 6 ruling (A24).

- [ ] **Step 5: Commit**

`git commit -m "docs(registers): record register sweep 2 runs"` with the register files.
````
### New
````text
- [ ] **Step 2: Push and wait (outside an auto run only)**

In an auto run, push nothing, dispatch nothing and do not run the Integration check: the auto-run contract performs no push except the finish action (`Finish: keep` pushes nothing) or a consented `**Early CI:**` line, and the spec sets `Early CI: none`. Instead, add a row to `docs/dforge/registers/2026-11-27-portable-benchmark-harness.md`, "End-of-epic push and bench dispatch (owner)", that names the operations in order: `ALLOW_PUSH=1 git push origin auto/register-sweep-2:feat/register-sweep-2`, then `tools/ci-wait.sh --event push` (A22: the pool run green, the tool-check step passed, `PngBenchBuildTests` ran and was not skipped; a red run is fixed and pushed again); then, from a checkout of `feat/register-sweep-2` at that commit, `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true` and `gh run view <id> --log` (A23); then the bench #8 note. Outside an auto run, run the Integration check instead. Expected: as A22 above.

- [ ] **Step 3: Dispatch the bench job (outside an auto run only)**

Run: `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true`. Expected: exit 0; the report artifact holds both PNG rows and no error; `gh run view <id> --log` holds the summary lines `run.py --summary` printed.

- [ ] **Step 4: Record**

Give each row this sweep closes a note that names, per sub-finding, its spec unit (U1-U10) or the spec's Decision 6 ruling (A24). Close a row with a U5 sub-finding only when `PngBenchBuildTests` has run (in Task 5's container or on the pool); otherwise its note says "U5 half awaits A22" and the row stays open. Bench #8 stays open with the note "summary lines pending the end-of-epic dispatch (owner row above)"; outside an auto run, write the dispatch's summary lines into it and close it. In an auto run, the run's final report names A22, A23 and the bench #8 part of A24 as unmet.

- [ ] **Step 5: Commit**

`git commit -m "docs(registers): record register sweep 2 runs"` with the register files.
````

## A4 — Task 2
Reason: A4 requires `take` to accept a finding's report when features did not grow; only the no-`ft:` case tests `take`.
Cost if wrong: one extra assertion.
### Old
````text
- `test_fuzz_run.py::test_finding_with_flat_features_gets_a_ledger_line` (unit): a finding with `featuresFinal == featuresInit` gets its line; fails today.
````
### New
````text
- `test_fuzz_run.py::test_finding_with_flat_features_gets_a_ledger_line` (unit): a finding with `featuresFinal == featuresInit` gets its line, and `run.py take` on that report exits 0 and appends the line; fails today.
````

## A5 — Task 6
Reason: the test text claims "passes today" while stating that unknown ids fall through today.
Cost if wrong: none to behaviour.
### Old
````text
- `BenchCommandTests.cs::Run_EveryListedId_RoutesToItsOwnRow` (unit, theory over `list`'s ids): `bytesOut` is null exactly for the ids whose `rows.json` operation is `decode`, and an id not in `list` exits 2 with `unknown row <id>`; passes today and pins the routing, because a new id added to `list` today falls through to the encode row.
````
### New
````text
- `BenchCommandTests.cs::Run_EveryListedId_RoutesToItsOwnRow` (unit, theory over `list`'s ids): `bytesOut` is null exactly for the ids whose `rows.json` operation is `decode`, and an id not in `list` exits 2 with `unknown row <id>`; the routing half passes today and pins the routing through the rewrite; the unknown-id half fails today, because an id the dispatch does not handle falls through to the encode row.
````

## A6 — Task 7
Reason: A15 covers every key and A20 all five tool specs, and Task 8 pins load_table messages after this task rewrites it.
Cost if wrong: about six table rows.
### Old
````text
- `test_bench_run.py::TableTypeTests` (unit, table): a list `id`, a string `bar`, a boolean `bar`, a zero `bar`, a list `native`, a non-string `operation`, a string `tools`, a non-boolean `gated`, a non-object `options`, a natives key `../x`, a tool spec `-x`: each run ends with exit 2 and a report holding one harness error naming the key, no traceback on stderr; fails today with `TypeError` tracebacks.
````
### New
````text
- `test_bench_run.py::TableTypeTests` (unit, table): a list `id`, a non-string `corpus`, a string `bar`, a boolean `bar`, a zero `bar`, a list `native`, a non-string `operation`, a non-string `compare`, a string `tools`, a non-boolean `gated`, a non-object `options`, a non-string native `source`, a non-string native `build`, a natives key `../x`, and each tool spec `-x`, `a=-x`, `pkg:-x=y`, `pkg:x=-y`, `pkg:x*=y`: each run ends with exit 2 and a report holding one harness error naming the key, no traceback on stderr; fails today with `TypeError` tracebacks. The existing `load_table` messages `every row needs id, corpus, native, operation, compare, options, bar, gated`, `names an unknown native <name>` and `needs a source and a build` stay word for word (Task 8's `test_malformed_tables` pins them).
````

## A7 — Task 8
Reason: after A1, Task 7's run-attempt cases pass `GITHUB_RUN_ATTEMPT` on purpose.
Cost if wrong: none; the assertion is only scoped.
### Old
````text
- `test_bench_run.py::test_fixture_runs_never_read_the_host_cpuinfo` (unit): every subprocess `Fixture` starts has `BENCH_CPUINFO` set and `GITHUB_RUN_ATTEMPT` removed; a run whose `BENCH_CPUINFO` file lacks `avx2` ends with the x86-64-v3 harness error; an unreadable `BENCH_CPUINFO` is refused; the report's `host.cpuinfoPath` is the path given. Fails today (no variable).
````
### New
````text
- `test_bench_run.py::test_fixture_runs_never_read_the_host_cpuinfo` (unit): every subprocess `Fixture` starts has `BENCH_CPUINFO` set, and none has `GITHUB_RUN_ATTEMPT` unless the test passed it as an override (Task 7's `environment()` drops the inherited value); a run whose `BENCH_CPUINFO` file lacks `avx2` ends with the x86-64-v3 harness error; an unreadable `BENCH_CPUINFO` is refused; the report's `host.cpuinfoPath` is the path given. Fails today (no variable).
````

## A8 — Task 7
Reason: a table error is a harness error, and run.py returns 1 for those (spec 2026-11-27 §4); exit 2 means bad usage.
Cost if wrong: three assertions and a finish() code path change if exit 2 was meant.
### Old
````text
- `test_bench_run.py::TableTypeTests` (unit, table): a list `id`, a non-string `corpus`, a string `bar`, a boolean `bar`, a zero `bar`, a list `native`, a non-string `operation`, a non-string `compare`, a string `tools`, a non-boolean `gated`, a non-object `options`, a non-string native `source`, a non-string native `build`, a natives key `../x`, and each tool spec `-x`, `a=-x`, `pkg:-x=y`, `pkg:x=-y`, `pkg:x*=y`: each run ends with exit 2 and a report holding one harness error naming the key, no traceback on stderr; fails today with `TypeError` tracebacks. The existing `load_table` messages `every row needs id, corpus, native, operation, compare, options, bar, gated`, `names an unknown native <name>` and `needs a source and a build` stay word for word (Task 8's `test_malformed_tables` pins them).
````
### New
````text
- `test_bench_run.py::TableTypeTests` (unit, table): a list `id`, a non-string `corpus`, a string `bar`, a boolean `bar`, a zero `bar`, a list `native`, a non-string `operation`, a non-string `compare`, a string `tools`, a non-boolean `gated`, a non-object `options`, a non-string native `source`, a non-string native `build`, a natives key `../x`, and each tool spec `-x`, `a=-x`, `pkg:-x=y`, `pkg:x=-y`, `pkg:x*=y`: each run ends with exit 1 (a harness error, through `finish()`; exit 2 stays bad usage) and a report holding one harness error naming the key, no traceback on stderr; fails today with `TypeError` tracebacks. The existing `load_table` messages `every row needs id, corpus, native, operation, compare, options, bar, gated`, `names an unknown native <name>` and `needs a source and a build` stay word for word (Task 8's `test_malformed_tables` pins them).
````
