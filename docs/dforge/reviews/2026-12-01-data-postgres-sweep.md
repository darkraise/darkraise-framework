# Review record: 2026-12-01-data-postgres-sweep

Plan: docs/dforge/plans/2026-12-01-data-postgres-sweep.md
Retained: 2026-12-01

Review depth: full (spec,task-risk:1)
Final review: dispatched at 8dc635007 (merge base 57c2c4f1b) — Claude review dforge:judge-opus -> final-review-report.md; lenses security, silent-failures, test-quality, code-quality (parts lang-bash, lang-csharp, lang-python, type-design, docs-comments) -> lens-<id>-report.md; QA waits for ci-mirror
Final review: ci-mirror at 8dc635007 -> tools/test.sh --project core --exclude-trait Category=Corpus pass, python3 -m unittest discover -s tools/tests -v pass (the integration check's pass at this HEAD); uncovered: Windows Git Bash, macOS
Final review: reports in — Claude review (judge-opus) ready to merge with fixes, 0 Critical, 2 Important, 12 Minor (final-review-report.md; gate 8 n/a, gate 9 green but one Minor, gate 7 open on gate 4); lenses security 0/0/1, silent-failures 0/0/3, test-quality 0/0/7, code-quality 0/0/8 (lens-<id>-report.md); one list (external round skipped), so every finding enters the fix wave unverified
Final review: gate 5 push run 46620013508 at 8dc635007 (master merged) — portable / linux success
Acceptance QA: complete — 32 pass, 0 fail, 0 flaky, 1 cannot-test, 5 demo
Final review: [qa] A30: cannot-test: no-surface — the end-of-epic pool run; for the fixer: push runs 46616127803 (25349bb7d) and 46620013508 (8dc635007) are green with core, core-tests JIT and AOT, aot, aot-v3, data and data-aot against postgres-14, postgres-18, mysql-8.4 and sqlserver-2022
Final review: minor (deferred): master's tools/test.sh framework host leaves .superpowers/run/core-native.journal untracked and not ignored (the .log files beside it are); master's tooling, not this branch's
Final review: gate 4 fuzz run 46620045268 completed success
Final review: gate 4 fuzz run 46620039074 completed success
Final review: gate 4 fuzz run 46620032839 completed success
Final review: gate 4 fuzz run 46620025730 completed success
Final review: fix wave — commits 9714b11a3..f201da4f7 (a9dc67ee4 driver findings, 2af813f3e escape set, 1dcce6385 ErrorCodes origin, e545eceda behaviour guards and fuzz startup, f201da4f7 register rows #80 timing flakes and #81 Command Timeout round trip); report final-fix-report.md; data, guard and fuzz tests 3738 passed 0 failed; scoped re-review dispatched (dforge:judge-opus, range 8dc635007..f201da4f7 with QA's commits)
Final review: scoped re-review (judge-opus) at 8dc635007..f201da4f7 — fix round open: 2 rejections disputed (Minor: prepare skipped by a refused BEGIN untested; ScriptedServer.IsStopped swallows EndOfStreamException), 3 new Minor (isolation scan no longer convicts a CREATE outside test methods; Idle_rule_order's outer disposals unbounded; A13 hostile text not fed to two Warnings); both Important addressed; all other rejections upheld; QA acceptance tests verified
Final review: parked — the five residual Minors — Ruling: (unseated) final-residual items in an auto run are parked as deferred rows of the run's register (auto-run.md), registered as rows #82-#86; no second fix wave
Final review: integration check at f201da4f7 — tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests: pass (suite-run log .dforge/suites/1796123548-2836398.log)
final review lens security — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 3 Minor; fixed 3, rejected 0
final review lens test-quality — 0 Critical, 0 Important, 7 Minor; fixed 6, rejected 1
final review lens code-quality — 0 Critical, 0 Important, 8 Minor; fixed 7, rejected 0; parts lang-csharp=3,type-design=2,docs-comments=3
Test ratio: 4462 test / 764 code lines (57c2c4f..1185cc9)
Final review: [ci] push run 46634256957 at f201da4f7 — portable / linux failed in Tool tests: QA's A27 (tools/tests/test_data_postgres_sweep_acceptance.py) ran systemd-run --scope, which the pool runner refuses ("Failed to start transient scope unit: Access denied"); fixed in 466214e45 (the cap is probed and skipped when refused; the A27 assertions are unchanged)
Final review: [ci] push run 46636021870 at 466214e45 — portable / linux failed in Tool tests again: A27 (test_a27_debug_skips_both_allocation_tests_...) now runs uncapped, but its Debug `tools/test.sh --project core -c Debug "Reading_rows_allocates|a21_reading_rows"` printed "--- core: build errors / core: build failed / exit 1" with no diagnostic line on the pool (job 142602612055; local runs pass). Next: find why the Debug build fails inside the Tool tests step (systematic-debugging; tools/test.sh build-error printing, the step's environment), fix, push feat at HEAD, wait for the push run; fuzz runs 46634255427/46634261487/46634268671/46634275722 at f201da4f7 still to take (python3 tools/fuzz/run.py take <dir>; their source paths are unchanged since f201da4f7)
Final review: [ci] 3b: A27 failure messages now carry the exit code and test.sh's log tail (commit 62b50261b); feat pushed there to get the cause from the next push run
Final review: [ci] push run 46640926420 at 62b50261b: A27's log tail shows 'timeout: failed to execute process: No such file or directory' — CI's Tool tests step has no dotnet on PATH; A27 now skips without dotnet as A26 does without docker (2ac482105), feat pushed there
Final review: gate 4 green at 56920c058 — fuzz runs 46634255427, 46634261487, 46634268671, 46634275722 (all success, 0 findings) taken; fuzz_floor.py: fuzz floor met (8 targets)
Final review: gate 5 green — push run 46644963862 at 56920c058: portable / linux success
Final review: gates re-run at 56920c058 — 1 red: master has moved past the branch (merge master into auto/data-postgres-sweep, move feat, push, wait for the push run, re-run gates); 3 pending none; 4 fuzz floor met; 6 no corpus path
Final review: master merged cleanly at 55e402974; feat pushed there for gate 5
Final review: gates at 55e402974 — 1 contains master, 3 pending none, 4 fuzz floor met (8 targets), 5 push run 46649027437 success, 6 no corpus path
Final review: clean (commits 57c2c4f..55e4029, 5 parked)
Final review: [ci] gate 6 red — corpus run 46653585952 at 55e4029 (host primary): Corpus tests success; Test failed only in Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance.a10 (the JIT coverage run of darkraise-core-tests passed 959/959, then exited 134 on COMException 0x80131130 'Unable to get nested type properties'); a10 passed in push run 46649027437 at the same commit and on primary in 46644963862; gate 6 declares no Known-flaky, so no retry

## Amendments

## A1 — Task 19
Reason: Task 4 defines no `IsDebugBuild`; Task 19 would duplicate the Debug check three times.
Cost if wrong: one shared helper in a test class.
### Old
````text
2. `ReaderTests.Reading_rows_allocates_nothing_per_row` starts with
   `Assert.SkipWhen(IsDebugBuild, "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates")`,
   with `IsDebugBuild` as in Task 4 (`typeof(DatabaseSource).Assembly`'s `DebuggableAttribute`).
````
### New
````text
2. In `ReaderTests`, add one member,
   `internal static bool IsDebugBuild => typeof(DatabaseSource).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;`,
   and make `Disposing_a_fully_read_reader_allocates_nothing` (Task 4) pass it to its `Assert.SkipWhen` instead of its
   inline condition. `ReaderTests.Reading_rows_allocates_nothing_per_row` starts with
   `Assert.SkipWhen(IsDebugBuild, "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates")`.
   a21 uses `ReaderTests.IsDebugBuild` (no second copy of the expression).
````

## A2 — Task 22
Reason: Spec §1 closes #23 with no code change; Task 22 lists only six of its seven closures.
Cost if wrong: one register row's status.
### Old
````text
For #18, #22, #25, #28, #39 and #57, set the row `closed` with the spec §1 ruling and evidence as its note
````
### New
````text
For #18, #22, #23, #25, #28, #39 and #57, set the row `closed` with the spec §1 ruling and evidence as its note
````

## A3 — Task 1
Reason: With C8 unwired, the A35 test's red run fails for a reason other than defect #74.
Cost if wrong: the seam is wired one step earlier.
### Old
````text
Expected: the test projects do not compile, since C8 and C9 do not exist yet. Add C8 and C9 as bare properties first
(C9 set where the count is passed, C8 read nowhere yet), then run again: the three unit tests and
`A_refused_begin_runs_no_statement` fail; `Begin_commits_only_on_commit` passes today and must still pass after Step 3.
````
### New
````text
Expected: the test projects do not compile, since C8 and C9 do not exist yet. Add C8 and C9 first, as seams and not
the fix: C9 set where the count is passed, and C8 read by `BeginTransactionAsync` (the recorded BEGIN text is C8's when
set), so today's simple-Query BEGIN carries the invalid text. Run again: the three unit tests fail, and
`A_refused_begin_runs_no_statement` fails on its zero count (the BEGIN's 42601 surfaces, but the INSERT committed in
autocommit: defect #74); `Begin_commits_only_on_commit` passes today and must still pass after Step 3.
````

## A4 — Task 10
Reason: A flag set on creation breaks `Rejects_a_declared_size_above_its_cap_before_requesting_it` (100,001-byte messages), and the reader-level test needs the reader to clear the flag.
Cost if wrong: the clear moves from `StartAsync` into `MessageReader`.
### Old
````text
1. `MessageReader.MaxStartupMessageBytes` (C5) and a startup flag, set when the reader is created and cleared by
   `StartAsync` where it reads ReadyForQuery; `CheckHeader` refuses a larger message while the flag is set, through
   `BackendMessage.LimitExceeded` with a message naming the fixed bound.
````
### New
````text
1. `MessageReader.MaxStartupMessageBytes` (C5) and an `internal bool InStartup` flag, false by default, so a reader
   built directly (the existing `MessageReaderTests.Rejects_a_declared_size_above_its_cap_before_requesting_it` reads
   100,001-byte messages) keeps only the `DatabaseLimits` caps. `PostgresConnection` sets it to true on the
   connection's reader before the first startup read; `MessageReader` clears it itself when it returns a ReadyForQuery
   (the spec's "until the first ReadyForQuery"; `StartAsync` needs no change for the flag).
   `The_startup_bound_ends_at_the_first_ready` sets it on its reader. `CheckHeader` refuses a message above the bound
   while the flag is set, through `BackendMessage.LimitExceeded` with a message naming the fixed bound.
````

## A5 — Task 13
Reason: The commit omits `PostgresSourceOptions.cs` (C10), which `Authenticator` uses.
Cost if wrong: one extra path staged.
### Old
````text
git add src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs src/Darkraise/Data/Drivers/Postgres/DriverLog.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs
````
### New
````text
git add src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs src/Darkraise/Data/Drivers/Postgres/DriverLog.cs src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs
````

## A6 — Task 22
Reason: The work is on `auto/data-postgres-sweep`; pushing `feat/data-postgres-sweep` as written sends the stale branch, and `tools/ci-dispatch.sh` refuses from a branch whose origin copy is not HEAD.
Cost if wrong: two no-op checkouts at the same commit.
### Old
````text
ALLOW_PUSH=1 git push -u origin feat/data-postgres-sweep
```

Then `tools/ci-wait.sh` for the push run: core, `core-tests` (JIT and AOT), AOT tests, and `data` and `data-aot`
against PostgreSQL 14 and 18, MySQL 8.4 and SQL Server 2022 are green (A30). Then
`tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.*'`: every PostgreSQL row is present in `bench-report` and
the managed side reports `aot` true (A28, A29). A red step is debugged with dforge:systematic-debugging, fixed on the
branch and pushed again.
````
### New
````text
git branch -f feat/data-postgres-sweep HEAD
ALLOW_PUSH=1 git push -u origin feat/data-postgres-sweep
```

The run's commits are on `auto/data-postgres-sweep`, so the local `feat/data-postgres-sweep` is first moved to HEAD;
the worktree stays on `auto/data-postgres-sweep`. Then `tools/ci-wait.sh "$(git rev-parse HEAD)"` for the push run:
core, `core-tests` (JIT and AOT), AOT tests, and `data` and `data-aot` against PostgreSQL 14 and 18, MySQL 8.4 and
SQL Server 2022 are green (A30). `tools/ci-dispatch.sh` dispatches on the checked-out branch's name, so run the bench
dispatch as `git switch feat/data-postgres-sweep` (the same commit, a clean tree), then
`tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.*'`, then `git switch auto/data-postgres-sweep`: every
PostgreSQL row is present in `bench-report` and the managed side reports `aot` true (A28, A29). A red step is debugged
with dforge:systematic-debugging, fixed by a commit on `auto/data-postgres-sweep`, and pushed again with the two
commands above.
````

## A7 — Task 8
Reason: Text that is mostly U+2028 would push the startup ErrorResponse past Task 10's 64 KiB bound.
Cost if wrong: the test text is more specific than needed.
### Old
````text
  of 10,000 characters holding `\u2028`, asserts `DatabaseServerException.Message` (and the connect failure's message)
````
### New
````text
  of 10,000 characters each, ASCII except one `\u2028` and one `\u202E` within the first 4,096 characters (so the
  startup message stays under Task 10's 64 KiB startup bound and both characters fall inside the cap), asserts
  `DatabaseServerException.Message` (and the connect failure's message)
````

## A8 — Task 4
Reason: The #73 Debug failures keep the integration check red at every scheduled run until Task 19, and Task 4 already adds the first Debug skip in ReaderTests.
Cost if wrong: Task 4 grows by two test-file edits that Task 19 would otherwise make.
### Old
````text
- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`.
Expected: PASS in Release; in Debug the allocation test reports skipped.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Cancellation.cs src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs
git commit -m "fix(data): stale timer, buffered token and drain source"
```
````
### New
````text
- [ ] **Step 3b: Skip the #73 allocation gates in Debug (moved from Task 19 so the integration check is green from Task 6)**

Also modifies `tests/Darkraise.Tests/Data/Drivers/data-postgres-driver.acceptance.cs` (#73).

1. In `ReaderTests`, add one member,
   `internal static bool IsDebugBuild => typeof(DatabaseSource).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;`,
   and make `Disposing_a_fully_read_reader_allocates_nothing` pass it to its `Assert.SkipWhen` instead of the inline
   condition of Step 1.
2. `ReaderTests.Reading_rows_allocates_nothing_per_row` starts with
   `Assert.SkipWhen(IsDebugBuild, "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates")`.
3. a21 (`a21_reading_rows_allocates_nothing_per_row_and_a_prepared_query_ignores_its_column_count`): run its
   1-versus-10-column comparison first, then `Assert.SkipWhen(ReaderTests.IsDebugBuild, …)` with the same Release
   command, then the zero assertion (Decision 6). No second copy of the Debug expression.

- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`, then
`tools/test.sh --project core 'Reading_rows_allocates|a21_reading_rows|Disposing_a_fully_read_reader'` (Debug) and
`tools/test.sh --project core -c Release 'Reading_rows_allocates|a21_reading_rows|Disposing_a_fully_read_reader'`.
Expected: PASS in Release; in Debug the three allocation tests report skipped, naming the Release command, and the
namespace run has no failure.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Cancellation.cs src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs tests/Darkraise.Tests/Data/Drivers/data-postgres-driver.acceptance.cs
git commit -m "fix(data): stale timer, buffered token and drain source"
```
````

## A9 — Task 20
Reason: Spec #33's `IsDynamicCodeCompiled` follows `IsDynamicCodeSupported`, which PublishAot's runtimeconfig sets false in the JIT build, so A28 cannot pass. `JitInfo` tells a JIT from NativeAOT directly.
Cost if wrong: one expression in each tool, caught by the local publish check before the commit.
### Old
````text
1. `BenchCommand`: `json.WriteBoolean("aot", !RuntimeFeature.IsDynamicCodeCompiled);`; the same change in
   `tools/benchmarks/efcore/Program.cs` for consistency.
2. The three insert setups: `"TRUNCATE TABLE " + <the insert table>` instead of `DELETE FROM` (Decision 13); first
   confirm no foreign key references the insert table in `tools/benchmarks/efcore/BenchContext.cs`.
3. `PostgresDriverRowsTests.Runners_are_registered_and_rows_lose_managed`: delete the "listed" half; keep the
   registration and `rows.json` checks (#56).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Benchmarks"`, and build `tools/benchmarks/efcore` under the
memory cap.
Expected: PASS.
````
### New
````text
1. `BenchCommand`: `json.WriteBoolean("aot", System.Runtime.JitInfo.GetCompiledMethodCount() == 0);` (the same line
   in `tools/benchmarks/efcore/Program.cs`, so both tools report the field one way). Spec #33's
   `RuntimeFeature.IsDynamicCodeCompiled` cannot satisfy A28: on CoreCLR it returns `IsDynamicCodeSupported`, which
   PublishAot writes as false into the build's runtimeconfig (seat ruling, amendment A9). Under the JIT the count is
   above zero once `Main` runs, and NativeAOT has no JIT, so it is 0 there. `Darkraise.Benchmarks.csproj` is unchanged.
   Remove `using System.Runtime.CompilerServices;` from a file only if nothing else in it uses that namespace. The
   commit body states that the expression replaces spec #33's, and why.
2. The three insert setups: `"TRUNCATE TABLE " + <the insert table>` instead of `DELETE FROM` (Decision 13); first
   confirm no foreign key references the insert table in `tools/benchmarks/efcore/BenchContext.cs`.
3. `PostgresDriverRowsTests.Runners_are_registered_and_rows_lose_managed`: delete the "listed" half; keep the
   registration and `rows.json` checks (#56).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Benchmarks"`, and build `tools/benchmarks/efcore` under the
memory cap. Then publish the bench natively and run it once:
`export BENCH_OUT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o "$BENCH_OUT" -m:2'; dotnet build-server shutdown`,
then `python3 -c "import struct,zlib,sys;c=lambda t,d:struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d));sys.stdout.buffer.write(b'\x89PNG\r\n\x1a\n'+c(b'IHDR',struct.pack('>IIBBBBB',1,1,8,6,0,0,0))+c(b'IDAT',zlib.compress(b'\x00\x00\x00\x00\x00'))+c(b'IEND',b''))" > "$BENCH_OUT/one.png"`
and `timeout 60 "$BENCH_OUT/darkraise-bench" run png.decode --warmup 0 --passes 1 --options {} "$BENCH_OUT/one.png"`.
Expected: PASS. The publish has no trim or AOT warning, and the native run exits 0 and prints JSON whose `aot` is
`true` (A28's native half; Task 22's A29 dispatch confirms it on the pool). Remove `$BENCH_OUT` afterwards.
````
