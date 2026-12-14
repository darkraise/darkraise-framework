# Review record: 2026-12-12-data-sqlserver-driver

Plan: docs/dforge/plans/2026-12-12-data-sqlserver-driver.md
Retained: 2026-12-13

Review depth: full (spec,task-risk:5)
Acceptance QA: complete — 27 pass, 0 fail, 0 flaky, 22 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 4 Minor; fixed 2, rejected 2
final review lens silent-failures — 0 Critical, 0 Important, 4 Minor; fixed 1, rejected 3
final review lens test-quality — 0 Critical, 2 Important, 6 Minor; fixed 6, rejected 3
final review lens code-quality — 0 Critical, 2 Important, 3 Minor; fixed 5, rejected 0; parts code-quality=5
Test ratio: 13597 test / 9786 code lines (96d4366..dcf5a30)
Final review: clean (commits 96d4366..dcf5a30, 1 parked)

## Amendments

## A1 — Task 3
Reason: C-2's `AuthenticatorFactory` is typed by C-12, which Task 11 creates.
Cost if wrong: one interface created two tasks early.
### Old
````text
4. `SqlServerSourceOptions` (C-2) with `Parse`, validation in one `Validate()` both construction paths call, `ToString()` with `Password=***`; `[Experimental("DRDATA001")]` and XML documentation on every public member.
````
### New
````text
4. `SqlServerSourceOptions` (C-2, every member except the internal `AuthenticatorFactory`, whose type `IIntegratedAuthenticator` Task 11 creates and which Task 11 adds to this file) with `Parse`, validation in one `Validate()` both construction paths call, `ToString()` with `Password=***`; `[Experimental("DRDATA001")]` and XML documentation on every public member.
````

## A2 — Task 7
Reason: `Strict` scripted tests need a TLS-first server side that C-4 lacks; new behaviour rows need registering.
Cost if wrong: one extra test-helper method.
### Old
````text
**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerTls.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Modify: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/SqlServerServers.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TlsTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Tls.cs`

**Interfaces:**
- Consumes: Task 6's connect path, C-5, C-6
- Produces: the three `Encrypt` modes; C-5's options using `Root Certificate` from here on
````
### New
````text
**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerTls.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Modify: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/SqlServerServers.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Tests/Data/Drivers/SqlServer/SqlServerScriptedServer.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TlsTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Tls.cs`

**Interfaces:**
- Consumes: Task 6's connect path, C-5, C-6
- Produces: the three `Encrypt` modes; C-5's options using `Root Certificate` from here on; C-4's `SqlServerScriptedSession.StartStrictTlsAsync()` (the server side of `Strict`: TLS first on the raw socket with the test CA's certificate, ALPN `tds/8.0` selected, then pre-login and `LOGIN7` read under TLS; the client's ClientHello is read from the write hook, whose first write under `Strict` is the TLS record itself)
````

## A3 — Task 8
Reason: Task 6's session check writes a SQL batch before `RequestWriter` exists; Task 8 must not leave two writers.
Cost if wrong: one call site moved.
### Old
````text
1. `RequestWriter`: `ALL_HEADERS` (transaction descriptor header), the RPC to procedure id 10 with the text, the declaration encoded straight into the buffer from the kinds, lengths and decimal scales (no string, no cache, spec S15) and each value's `TYPE_INFO` + data, and the SQL batch form; the 2,098 limit check before any write.
````
### New
````text
1. `RequestWriter`: `ALL_HEADERS` (transaction descriptor header), the RPC to procedure id 10 with the text, the declaration encoded straight into the buffer from the kinds, lengths and decimal scales (no string, no cache, spec S15) and each value's `TYPE_INFO` + data, and the SQL batch form; the 2,098 limit check before any write. The SQL batch form replaces the SQL-batch and `ALL_HEADERS` writing that Task 6's session check does inline: the session check calls `RequestWriter` from here on, and no second SQL-batch or `ALL_HEADERS` writer remains in the driver.
````

## A4 — Task 6
Reason: Task 6 has no command path, so A1's `SELECT 1` cannot run here.
Cost if wrong: A1 split across two methods, still fully covered.
### Old
````text
- `Connecting.Opens_and_selects` (A1, integration, both containers): options from `SqlServerServers.Options` and the same server as a SqlClient-style string the test builds from the `DatabaseServer` fields in `servers.py connection`'s form (`Data Source=<host>,<port>;Initial Catalog=…;User ID=…;Password=<quoted>`, plus `TrustServerCertificate=true` until Task 7 and `Root Certificate=<ca>` after it) both open a connection and `SELECT 1` returns 1. (Until Task 7 the options use `TrustServerCertificate=true`; Task 7 switches C-5 to `Root Certificate`.)
````
### New
````text
- `Connecting.Opens_from_options_and_string` (A1 connect half, integration, both containers): options from `SqlServerServers.Options` and the same server as a SqlClient-style string the test builds from the `DatabaseServer` fields in `servers.py connection`'s form (`Data Source=<host>,<port>;Initial Catalog=…;User ID=…;Password=<quoted>`, plus `TrustServerCertificate=true` until Task 7 and `Root Certificate=<ca>` after it) both open a connection (login and the session check succeed) and dispose it. No command runs here, since commands arrive in Task 8, whose `Executing.Select_one_from_options_and_string` adds A1's `SELECT 1`. (Until Task 7 the options use `TrustServerCertificate=true`; Task 7 switches C-5 to `Root Certificate`.)
````

## A5 — Task 7
Reason: `SELECT 1` needs Task 8's commands; the session check already proves a query works under `Strict`.
Cost if wrong: `Strict` is not exercised by an explicit user command in this row.
### Old
````text
- `Tls.Strict_connects` (A3, integration, `RequiresCa`): `Encrypt=Strict` with the CA connects to both versions and `SELECT 1` returns 1.
````
### New
````text
- `Tls.Strict_connects` (A3, integration, `RequiresCa`): `Encrypt=Strict` with the CA connects to both versions (login under TDS 8.0 and the session check, one SQL batch read under TLS, succeed); no command runs, since commands arrive in Task 8.
````

## A6 — Task 10
Reason: the benchmark connection uses `Optional` login-only encryption, which Task 7 produces.
Cost if wrong: none (sequential order already satisfies it).
### Old
````text
**Depends on:** Task 8
````
### New
````text
**Depends on:** Task 7, Task 8
````

## A7 — Task 9
Reason: the reset acknowledgement is A22/S27; A27 is the pool stress test.
Cost if wrong: the reader is sent to the wrong acceptance statement.
### Old
````text
2. For a failing design assumption, record the finding and take it up the ruling ladder (auto run): the documented fallbacks are spec §3.4's `IGNORE` fallback (break the connection), A42's `SAVE TRANSACTION` count as recorded, A27/S27's reset acknowledgement position, and, for the wrap or the descriptor, a ruling before Task 15. Amend the plan through `scripts/plan-amend` when a ruling changes a later task. The `user options` results go on the decision list for the owner with A23.
````
### New
````text
2. For a failing design assumption, record the finding and take it up the ruling ladder (auto run): the documented fallbacks are spec §3.4's `IGNORE` fallback (break the connection), A42's `SAVE TRANSACTION` count as recorded, A22/S27's reset acknowledgement position, and, for the wrap or the descriptor, a ruling before Task 15. Amend the plan through `scripts/plan-amend` when a ruling changes a later task. The `user options` results go on the decision list for the owner with A23.
````

## A8 — Task 22
Reason: the Windows floors set in Task 12 predate the rows of Tasks 13 to 19 and 22; step 6.6's push also needs the auto-branch form.
Cost if wrong: one count-only workflow commit.
### Old
````text
5. Register rows 1 to 7 to `done` or `verify` with their acceptance evidence (`scripts/register set`); commit the fuzz records and the register (`git add -f docs/dforge/registers tests/assets/verification`, `git commit -m "docs(registers): record SQL Server epic evidence"`), neither of which changes the fuzzed code's `codeHash`.
6. `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver`: this push's run is the epic's gate run; `tools/ci-wait.sh` until every job is green.
````
### New
````text
5. Raise the Windows dispatch's `--minimum-expected-tests` values in `.github/workflows/ci.yml` (the `data` and `data-aot` suites, set by Task 12 before Tasks 13 to 19 and 22 added SQL Server rows) to the totals step 4's run reported, and commit that alone (`git add .github/workflows/ci.yml`, `git commit -m "ci(data): raise Windows SQL Server test floor"`). Then set register rows 1 to 7 to `done` or `verify` with their acceptance evidence (`scripts/register set`); commit the fuzz records and the register (`git add -f docs/dforge/registers tests/assets/verification`, `git commit -m "docs(registers): record SQL Server epic evidence"`). None of these changes the fuzzed code's `codeHash`.
6. `ALLOW_PUSH=1 git push origin HEAD:feat/data-sqlserver-driver` (this run works on `auto/data-sqlserver-driver`, Global Constraints): this push's run is the epic's gate run; `tools/ci-wait.sh` until every job is green.
````

## A9 — Task 18
Reason: A44's timeout cases need Task 18's timeout and attention, so they move here from Task 15.
Cost if wrong: the timeout half is tested three tasks later than planned.
### Old
````text
- `CancellationTests::Interrupted_transaction` (A24 transaction half, scripted): an acknowledged attention inside an explicit transaction marks it interrupted; the next command throws `InvalidOperationException`, `CommitAsync` throws `DatabaseException` saying a timeout or cancellation interrupted it.
````
### New
````text
- `CancellationTests::Interrupted_transaction` (A24 transaction half, scripted): an acknowledged attention inside an explicit transaction marks it interrupted; the next command throws `InvalidOperationException`, `CommitAsync` throws `DatabaseException` saying a timeout or cancellation interrupted it.
- `CancellationTests::Interrupted_end_and_begin` (A44 timeout half, scripted; moved from Task 15, which has no timeout): an end request (commit and rollback) interrupted by a timeout before its last statement is followed by one rollback request and ends with the connection's `@@OPTIONS` clean, or the connection broken when the descriptor stays not 0; a begin request ended by `DONE_ATTN` before its last statement is followed by one rollback request the same way; a `CommitAsync` whose response carries the commit `ENVCHANGE` while the timeout fires returns normally. It reuses Task 15's follow-up rollback and break rule.
````

## A10 — Task 6
Reason: the resolver seam is undeclared, and "never accepts" or "silent" cannot be built on loopback or portably.
Cost if wrong: the timeout path is tested through a server that never reads, rather than a silent address.
### Old
````text
- `LoginTests::Connect_timeout_across_addresses` (spec §3.2, unit): with a resolver seam returning two addresses whose first never accepts, the connection reaches the second inside `Connect Timeout`; with both silent it fails with `DatabaseConnectionException` and `IsTransient` true after `Connect Timeout`.
````
### New
````text
- `LoginTests::Connect_timeout_across_addresses` (spec §3.2, unit): through an internal seam `Func<string, CancellationToken, ValueTask<IPEndPoint[]>>? ResolverForTest` on `SqlServerSourceOptions` (added to C-2's internal seams by this task; endpoints carry their port so a test can name a closed one beside the scripted server's), resolving the host to two loopback endpoints. When the first refuses (a port obtained by binding a socket and closing it: on loopback a listener that never calls `Accept` still completes the TCP handshake, so it cannot stand in for a dead address), the connection reaches the scripted server on the second inside `Connect Timeout`. When both refuse, it fails with `DatabaseConnectionException` and `IsTransient` true. When the only endpoint is a scripted server with `NeverRead`, it fails with `DatabaseConnectionException` no later than `Connect Timeout` (1 s in the test) plus 2 s.
````

## A11 — Task 7
Reason: commands do not exist until Task 8; the post-login session check is the traffic the TLS 1.3 probe needs.
Cost if wrong: one query per connection instead of 100 on one connection.
### Old
````text
2. Record, in the task notes, the pre-login answer and `LOGINACK` bytes of a `Strict` login on both images (S3). Then the spec's 1.3 probe: with `TlsProtocolsForTest = Tls13` under 7.4 framing (`Mandatory`, and `Optional` against `forceencryption=0`), log in and run 100 `SELECT 1` on each image. If both images negotiate 1.3 and every query succeeds, the 7.4 offer becomes 1.2 and 1.3 and `Tls_versions` asserts that; otherwise it stays 1.2 only. Either outcome is recorded as a ruling (`scripts/auto-run ruling add`).
````
### New
````text
2. Record, in the task notes, the pre-login answer and `LOGINACK` bytes of a `Strict` login on both images (S3). Then the spec's 1.3 probe: with `TlsProtocolsForTest = Tls13` under 7.4 framing (`Mandatory`, and `Optional` against `forceencryption=0`), open 100 connections on each image with pooling off, each running the session check's `@@OPTIONS` SQL batch after login. That post-login traffic is where TLS 1.3's post-handshake records would surface, and it is the only query Task 7 can send, since commands arrive in Task 8. If both images negotiate 1.3 and every connection opens with its session check succeeding, the 7.4 offer becomes 1.2 and 1.3 and `Tls_versions` asserts that; otherwise it stays 1.2 only. Either outcome is recorded as a ruling (`scripts/auto-run ruling add`).
````

## A12 — Task 8
Reason: A1's `SELECT 1` half moves here from Task 6 (A4), in the class that Task 8's filter runs.
Cost if wrong: A1 spread over two classes.
### Old
````text
- `Executing.First_codecs` (A13 subset, integration): `int`, `bigint`, `nvarchar` and NULL round-trip through a parameter and a column, read back by a parameterless command and by a parameterized one.
````
### New
````text
- `Executing.First_codecs` (A13 subset, integration): `int`, `bigint`, `nvarchar` and NULL round-trip through a parameter and a column, read back by a parameterless command and by a parameterized one.
- `Executing.Select_one_from_options_and_string` (A1 query half, integration, both containers): a connection opened from `SqlServerServers.Options` and one opened from the SqlClient-style string that Task 6's `Connecting.Opens_from_options_and_string` builds each run `SELECT 1` and read 1.
````

## A13 — Task 11
Reason: Task 11's steps change two files its Files list omits.
Cost if wrong: two lines in a Files list.
### Old
````text
**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/IIntegratedAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/NegotiateAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/ServicePrincipalName.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/Protocol/Login7.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/IntegratedAuthenticationTests.cs`
````
### New
````text
**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/IIntegratedAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/NegotiateAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/ServicePrincipalName.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/Protocol/Login7.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerSourceOptions.cs` (adds C-2's internal `AuthenticatorFactory`, deferred from Task 3)
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs` (the SSPI loop of step 3.3 in the login reader, calling the factory with the SPN)
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/IntegratedAuthenticationTests.cs`
````

## A14 — Task 12
Reason: on `auto/data-sqlserver-driver`, the named push sends the stale base and the dispatch exits 2.
Cost if wrong: the refspec and the variable are no-ops on `feat/`.
### Old
````text
4. The early dispatch (spec decision 10): commit, then `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver` and `tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true`; on a red step, debug through dforge:systematic-debugging with the run's logs (`gh run view --log-failed`) and dispatch again after the fix.
````
### New
````text
4. The early dispatch (spec decision 10): commit, then `ALLOW_PUSH=1 git push origin HEAD:feat/data-sqlserver-driver` and `CI_DISPATCH_BRANCH=feat/data-sqlserver-driver tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true` (this run works on `auto/data-sqlserver-driver`, Global Constraints); on a red step, debug through dforge:systematic-debugging with the run's logs (`gh run view --log-failed`), commit the fix, then push and dispatch again in the same form.
````

## A15 — Task 14
Reason: `No_secrets_logged` asserts that a value reaches the log under `Log Parameters=true`, but no task writes a command log line.
Cost if wrong: one debug-level log call per command.
### Old
````text
2. `DriverLog`: connection, TLS, authentication and eviction logging through `ISimpleLogger` with `LogText`, never a credential or token.
````
### New
````text
2. `DriverLog`: connection, TLS, authentication, eviction and command logging through `ISimpleLogger` with `LogText`, never a credential or token (spec §3.5: logging as PostgreSQL §3.4). A command's log line carries its SQL text and parameter kinds, and its parameter values only when `Log Parameters=true` (the positive half of `No_secrets_logged`). Wire `SqlServerCommand` (an implied Modify of this task) to it; Task 16's batch logs through the same call.
````

## A16 — Task 15
Reason: Task 15 has no timeout or attention, so A44's timeout cases move to Task 18 (A10).
Cost if wrong: the timeout half is tested later, against the same rule.
### Old
````text
- `TransactionTests::Interrupted_end_and_begin` (A44, scripted): an end request answered without its last `DONE` (a timeout mid-response) is followed by one rollback request; if the descriptor stays not 0 the connection is broken; a begin request ended by an `ERROR` or `DONE_ATTN` before its last statement is followed by one rollback request; a commit response carrying the commit `ENVCHANGE` while the timeout fires returns normally.
````
### New
````text
- `TransactionTests::Incomplete_end_and_begin` (A44 error half, scripted): an end request whose response ends with an `ERROR` before its last statement ran, leaving the descriptor not 0, is followed by one rollback request, and the connection is broken when the descriptor is still not 0 after it; a begin request ended by an `ERROR` before its last statement is followed by one rollback request the same way. A44's timeout cases (an end or begin request interrupted by a timeout or `DONE_ATTN`, and the raced commit) are Task 18's `CancellationTests::Interrupted_end_and_begin`, since no timeout exists before Task 18; the follow-up rollback and break rule written here is the one Task 18 reuses.
````

## A17 — Task 21
Reason: six servers beside a capped run breaks the Global Constraints and the spec's Execution strategy.
Cost if wrong: the floor is off by the server-less row count, the gate run shows it, and one commit corrects it.
### Old
````text
2. Workflows: the third publish, `sqlserver-2025` in the data steps, the require lists, `--minimum-expected-tests` raised to the measured `Category=Database` total with both SQL Server containers announced (measured locally: `DARKRAISE_DATA_SERVERS` naming all six Linux servers, recorded in the task notes).
3. Run the xUnit host and then the NativeAOT app against the same local servers, as CI does (A41), and compare their total and skipped counts with `tools/ci-summary.py --same-counts` (A33 Linux half).
````
### New
````text
2. Workflows: the third publish, `sqlserver-2025` in the data steps, the require lists, `--minimum-expected-tests` raised to the `Category=Database` total of the six Linux servers. Measure it locally in two halves, never with all six containers up, since two SQL Server containers beside the four others do not fit beside a capped run (Global Constraints). First build the core suite and publish the NativeAOT data test app under the memory cap. Then, for the half `postgres-14 postgres-18 mysql-8.4 mysql-9.7` and afterwards the half `sqlserver-2022 sqlserver-2025`: `servers.py up` that half only, run the `Category=Database` tests with `tools/test.sh --no-build`, record the total and skipped counts, run step 3 on the same half, and `servers.py down`. The six-server total is the sum of the two halves' totals minus the server-less `local` rows, which each half counts once (subtract them once). Record both halves and the sum in the task notes.
3. In each half, run the xUnit host and then the NativeAOT app against the same local servers, as CI does (A41), and compare their total and skipped counts with `tools/ci-summary.py --same-counts` (A33 Linux half).
````

## A18 — Task 22
Reason: on `auto/data-sqlserver-driver`, step 6.1 pushes the stale base and steps 6.2 to 6.4 then exit 2.
Cost if wrong: the refspec and the variable are no-ops on `feat/`.
### Old
````text
In this order, each dispatch on the pushed HEAD (`tools/ci-dispatch.sh` refuses an unpushed one):

1. `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver`.
2. The fuzz campaigns: one dispatch per target, `tools/ci-dispatch.sh fuzz=data-sqlserver-<name> fuzz_minutes=60` for `tokens`, `values` and `connstring`; merge each with `tools/fuzz/run.py take` and run `python3 tools/gates/fuzz_floor.py` (green: a clean hour per target on the current `codeHash`).
3. The bench dispatch (A37): `tools/ci-dispatch.sh bench=true bench_rows='data.sqlserver.driver.*'`; record each row's ratio and allocations from artifact `bench-report` (a ratio above 1.2x is recorded, not failed).
4. The Windows dispatch (A8, A33 Windows half): `tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true`.
````
### New
````text
In this order, each dispatch on the pushed HEAD (`tools/ci-dispatch.sh` refuses an unpushed one). This run works on `auto/data-sqlserver-driver` (Global Constraints), so pushes go to `HEAD:feat/data-sqlserver-driver` and every dispatch names that branch through `CI_DISPATCH_BRANCH`:

1. `ALLOW_PUSH=1 git push origin HEAD:feat/data-sqlserver-driver`.
2. The fuzz campaigns: one dispatch per target, `CI_DISPATCH_BRANCH=feat/data-sqlserver-driver tools/ci-dispatch.sh fuzz=data-sqlserver-<name> fuzz_minutes=60` for `tokens`, `values` and `connstring`; merge each with `tools/fuzz/run.py take` and run `python3 tools/gates/fuzz_floor.py` (green: a clean hour per target on the current `codeHash`).
3. The bench dispatch (A37): `CI_DISPATCH_BRANCH=feat/data-sqlserver-driver tools/ci-dispatch.sh bench=true bench_rows='data.sqlserver.driver.*'`; record each row's ratio and allocations from artifact `bench-report` (a ratio above 1.2x is recorded, not failed).
4. The Windows dispatch (A8, A33 Windows half): `CI_DISPATCH_BRANCH=feat/data-sqlserver-driver tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true`.
````

## A19 — Header
Reason: `SendRawForTestAsync` cannot send a multi-packet message with `Ignore` on its last packet followed by an `ATTENTION`, which Task 9's S18 probe needs.
Cost if wrong: one unused internal test hook.
### Old
````text
**C-13 Probe hooks** (`SqlServerConnection`, internal, test use only): `ValueTask<IReadOnlyList<ProbeToken>> SendRawForTestAsync(byte packetType, ReadOnlyMemory<byte> payload, byte firstPacketStatus, CancellationToken cancellationToken)` (writes a caller-built message with the current `ALL_HEADERS` already in `payload`, returns every token of the response as `ProbeToken(byte Type, ReadOnlyMemory<byte> Bytes)`), `long TransactionDescriptor`, and `static ReadOnlyMemory<byte> AllHeadersForTest(long descriptor)`.
````
### New
````text
**C-13 Probe hooks** (`SqlServerConnection`, internal, test use only): `ValueTask<IReadOnlyList<ProbeToken>> SendRawForTestAsync(byte packetType, ReadOnlyMemory<byte> payload, byte firstPacketStatus, CancellationToken cancellationToken)` (writes a caller-built message with the current `ALL_HEADERS` already in `payload`, returns every token of the response as `ProbeToken(byte Type, ReadOnlyMemory<byte> Bytes)`), `ValueTask<IReadOnlyList<ProbeToken>> SendPacketsForTestAsync(IReadOnlyList<(byte Type, byte Status, ReadOnlyMemory<byte> Payload)> packets, bool thenAttention, TimeSpan tail, CancellationToken cancellationToken)` (writes each packet with its own status byte, the hook adding each packet's 8-byte header with packet ids counting up from 1, then one `ATTENTION` packet when `thenAttention`; reads the response to its final `DONE` (the one carrying `Attention` when an attention was sent), keeps reading for `tail` and appends any further token; Task 9's `Ignore_and_attention` uses it), `long TransactionDescriptor`, and `static ReadOnlyMemory<byte> AllHeadersForTest(long descriptor)`. Task 8 creates all four.
````

## A20 — Header
Reason: behaviour rows are registered in `BehaviourSuite.All` by hand, and most tasks that add SQL Server rows do not list `BehaviourSuite.cs`.
Cost if wrong: one header line.
### Old
````text
- A test that changes a server setting (`sp_configure 'user options'`) uses the `admin` role and restores the value in `finally`; behaviour rows run one after another in both hosts, so no group is needed.
````
### New
````text
- A test that changes a server setting (`sp_configure 'user options'`) uses the `admin` role and restores the value in `finally`; behaviour rows run one after another in both hosts, so no group is needed.
- Every task that adds a method to a file under `tests/Darkraise.Data.Testing/Behaviour/SqlServer/` registers it in the same task in `BehaviourSuite.All` (`tests/Darkraise.Data.Testing/BehaviourSuite.cs`, under `#if DATA_DRIVER_SQLSERVER`, provider `"sqlserver"`, C-5), whether or not its Files list names `BehaviourSuite.cs`. Registration is by hand, and an unregistered method never runs: a `DARKRAISE_DATA_TESTS` prefix that also matches earlier rows (Task 7's `Sqlserver_`) passes without it. Before the task's run, check that `BehaviourSuite.cs` has one `Test(Behaviour.SqlServer.…, "sqlserver")` line for each new method, and that the run's total rose by that number of methods times the SQL Server servers announced.
````

## A21 — Header
Reason: the run works on `auto/data-sqlserver-driver`. Pushing `feat/data-sqlserver-driver` by name sends the stale base, and `ci-dispatch.sh` dispatches the checked-out branch's name.
Cost if wrong: if the run is on `feat/`, the `HEAD:` refspec and the variable do nothing.
### Old
````text
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 12 (the one early `windows=true` dispatch, spec decision 10), Task 10's bench fallback (only if `run.py` refuses a local run) and Task 22 push `feat/data-sqlserver-driver`, with `ALLOW_PUSH=1` (spec §5.3 exception).
````
### New
````text
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 12 (the one early `windows=true` dispatch, spec decision 10), Task 10's bench fallback (only if `run.py` refuses a local run) and Task 22 push `feat/data-sqlserver-driver`, with `ALLOW_PUSH=1` (spec §5.3 exception).
- This run works on the local branch `auto/data-sqlserver-driver`, cut from `feat/data-sqlserver-driver`. Each push above is `ALLOW_PUSH=1 git push origin HEAD:feat/data-sqlserver-driver`; a plain `git push origin feat/data-sqlserver-driver` would push the stale local base and none of this branch's commits. Every `tools/ci-dispatch.sh` call runs as `CI_DISPATCH_BRANCH=feat/data-sqlserver-driver tools/ci-dispatch.sh …`, because the script otherwise dispatches the checked-out branch's name and exits 2 unless origin's copy of that name equals HEAD. `tools/ci-wait.sh` takes the commit and needs no change. Never push `auto/data-sqlserver-driver` itself.
````

## A22 — Task 1
Reason: the spec edit and the register note that this ruling requires touch two files Task 1 does not list.
Cost if wrong: two lines in a Files list.
### Old
````text
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md`
````
### New
````text
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md`
- Modify: `docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md` (ruling strict-2022)
- Modify: `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md` (row 2's Note, ruling strict-2022)
````

## A23 — Task 1
Reason: `mssql.conf` reads `tlsprotocols` as a space-separated list, and 2022 hangs TDS 7 logins whose client offers 1.3. Commit 444d2cd5a already does this, and the plan's text must match it.
Cost if wrong: none to the code; the plan text would just misdescribe the configuration.
### Old
````text
1. `compose.yml`: add `sqlserver-2025` as a copy of `sqlserver-2022`'s shape, image `mcr.microsoft.com/mssql/server:2025-latest` pinned by digest (`docker buildx imagetools inspect mcr.microsoft.com/mssql/server:2025-latest --format '{{json .Manifest}}'`), its own host port; both services mount the certificate directory read-only and set `MSSQL_` environment or an `mssql.conf` with `network.tlscert`, `network.tlskey`, `network.forceencryption=0` and `network.tlsprotocols=1.2,1.3`.
````
### New
````text
1. `compose.yml`: add `sqlserver-2025` as a copy of `sqlserver-2022`'s shape, image `mcr.microsoft.com/mssql/server:2025-latest` pinned by digest (`docker buildx imagetools inspect mcr.microsoft.com/mssql/server:2025-latest --format '{{json .Manifest}}'`), its own host port; both services get the certificate, key and an `mssql.conf` with `network.tlscert`, `network.tlskey`, `network.forceencryption=0` and `network.tlsprotocols` as a space-separated list: `1.2 1.3` for 2025 and `1.2` for 2022 (a comma-separated list is read as one unknown version and hangs every encrypted login; 2022 offered 1.3 hangs TDS 7 encrypted logins from ODBC 18).
````

## A24 — Task 1
Reason: the image check's 2022 Strict failure is now a ruled server limit, which the spec and the owner's register row must record.
Cost if wrong: one spec commit to revert if the owner wants the original A3 kept and proved on Windows.
### Old
````text
4. Programme spec: R35 and the D5 stage exit read "SQL Server 2022 and 2025" (spec decision 2). Programme register row 23's note gains spec §3.11's hand-over list (the casts, no `RELEASE SAVEPOINT`, the 2,098 limit per statement, `OUTPUT … INTO`, savepoints and their 32-character names, trigger counts, `SCOPE_IDENTITY()` as `numeric(38, 0)`, `ALLOW_SNAPSHOT_ISOLATION`, the null raw-SQL hole, the job storage rows), in this same change as R35's amendment (spec S24).
````
### New
````text
4. Programme spec: R35 and the D5 stage exit read "SQL Server 2022 and 2025" (spec decision 2). Programme register row 23's note gains spec §3.11's hand-over list (the casts, no `RELEASE SAVEPOINT`, the 2,098 limit per statement, `OUTPUT … INTO`, savepoints and their 32-character names, trigger counts, `SCOPE_IDENTITY()` as `numeric(38, 0)`, `ALLOW_SNAPSHOT_ISOLATION`, the null raw-SQL hole, the job storage rows), in this same change as R35's amendment (spec S24).
5. Ruling strict-2022, as its own commit after Step 5's. Edit the epic spec `docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md` in three places. (a) A3 reads: "`Encrypt=Strict` connects to SQL Server 2025 with the CI CA (TLS before pre-login, ALPN `tds/8.0`); against the SQL Server 2022 Linux image, which refuses TDS 8.0 (errorlog 17821, microsoft/mssql-docker#878), it fails with `DatabaseConnectionException` within `Connect Timeout`; and `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` before any I/O." (b) In §3.2's Login paragraph, "the `LOGINACK` bytes of a `Strict` login on both images" becomes "the `LOGINACK` bytes of a `Strict` login on SQL Server 2025 (the 2022 Linux image refuses TDS 8.0)". (c) In the Riskiest assumption's third-risk paragraph, "accepts a `Strict` login" becomes "accepts a `Strict` handshake (2025 only: the 2022 Linux image refuses TDS 8.0, a server limit ruled on 2026-12-12)". In `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md`, row 2's Note becomes: "A3's Strict connect is proved on 2025 only: the SQL Server 2022 Linux image refuses TDS 8.0 (errorlog 17821, microsoft/mssql-docker#878), and its row asserts the failure (ruling strict-2022, 2026-12-12). Open for the owner: whether Strict on 2022 must also be proved on Windows, which this plan does not build." Commit: `git add -f docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md docs/dforge/registers/2026-12-12-data-sqlserver-driver.md` then `git commit -m "docs(specs): restate Strict on SQL Server 2022"`.
````

## A25 — Task 1
Reason: the image check cannot be green for 2022 Strict; that check is now a ruled limit rather than a failure.
Cost if wrong: one line.
### Old
````text
Expected: PASS; the image check recorded green for both images
````
### New
````text
Expected: PASS; the image check recorded green for both images, except 2022's Strict handshake, which is recorded as refused (errorlog 17821) under ruling strict-2022
````

## A26 — Task 7
Reason: the 2022 Linux image refuses TDS 8.0, so A3's connect half holds on 2025 only, and the 2022 row asserts the failure (spec A3 as restated by Task 1 Step 3 item 5).
Cost if wrong: if a refreshed 2022 image accepts Strict, this row turns red and is then restored to "connects".
### Old
````text
- `Tls.Strict_connects` (A3, integration, `RequiresCa`): `Encrypt=Strict` with the CA connects to both versions (login under TDS 8.0 and the session check, one SQL batch read under TLS, succeed); no command runs, since commands arrive in Task 8.
````
### New
````text
- `Tls.Strict_connects` (A3, integration, `RequiresCa`): with `Encrypt=Strict` and the CA, on a server whose `Version` is not `"2022"` the connection opens (login under TDS 8.0 and the session check, one SQL batch read under TLS, succeed); no command runs, since commands arrive in Task 8. On `Version == "2022"` (the Linux image refuses TDS 8.0: the server closes after ServerHello, errorlog 17821), opening with `ConnectTimeout` 5 s throws `DatabaseConnectionException` no later than 7 s after the call. The row asserts on both servers and skips on neither, so the `Category=Database` counts are unchanged.
````

## A27 — Task 7
Reason: the 7.4 offer is fixed at TLS 1.2 by ruling strict-2022, so `Tls_versions` no longer depends on a probe.
Cost if wrong: one assertion to widen later.
### Old
````text
- `TlsTests::Tls_versions` (S33): under 7.4 framing the ClientHello offers TLS 1.2 only (or 1.2 and 1.3 if Step 3 item 2's probe ruled so); under `Strict` it offers 1.2 and 1.3.
````
### New
````text
- `TlsTests::Tls_versions` (S33): under 7.4 framing the ClientHello offers TLS 1.2 only (ruling strict-2022); under `Strict` it offers 1.2 and 1.3.
````

## A28 — Task 7
Reason: 2022 cannot negotiate TLS 1.3 at all (`tlsprotocols = 1.2`), and offering 1.3 under 7.4 framing hung ODBC 18's TDS 7 logins against a 2022 server with 1.3 enabled. The probe's "both images" condition cannot be met, and the 1.3 offer is unsafe against real 2022 servers. The S3 recording is possible on 2025 only.
Cost if wrong: the driver offers TLS 1.2 only under 7.4 framing where 2025 could have negotiated 1.3; a later epic can widen it.
### Old
````text
2. Record, in the task notes, the pre-login answer and `LOGINACK` bytes of a `Strict` login on both images (S3). Then the spec's 1.3 probe: with `TlsProtocolsForTest = Tls13` under 7.4 framing (`Mandatory`, and `Optional` against `forceencryption=0`), open 100 connections on each image with pooling off, each running the session check's `@@OPTIONS` SQL batch after login. That post-login traffic is where TLS 1.3's post-handshake records would surface, and it is the only query Task 7 can send, since commands arrive in Task 8. If both images negotiate 1.3 and every connection opens with its session check succeeding, the 7.4 offer becomes 1.2 and 1.3 and `Tls_versions` asserts that; otherwise it stays 1.2 only. Either outcome is recorded as a ruling (`scripts/auto-run ruling add`).
````
### New
````text
2. Record, in the task notes, the pre-login answer and `LOGINACK` bytes of a `Strict` login on SQL Server 2025 (S3), and, for 2022, the driver's exception and message when the server closes after ServerHello. The spec's 1.3 probe under 7.4 framing does not run: ruling strict-2022 fixes the 7.4 offer at TLS 1.2 only. The reasons are that 2022 is configured with `tlsprotocols = 1.2`, and that offering 1.3 inside pre-login hung ODBC 18's TDS 7 logins against 2022 with 1.3 enabled (`.dforge/sdd/2026-12-12-data-sqlserver-driver/task-1-image-check.md`). `TlsProtocolsForTest` (C-2) stays the seam `Tls_versions` uses. Record the fixed offer with `scripts/auto-run ruling add`, citing ruling strict-2022.
````

## A29 — Header
Reason: Strict's pre-login and `LOGINACK` bytes cannot be recorded on the 2022 Linux image, which refuses TDS 8.0; Task 7 (A28) and the spec (A24) already record them on 2025 only.
Cost if wrong: one header line.
### Old
````text
- The `Strict` pre-login answer and `LOGINACK` bytes: unverified — Task 7 records them on both images (spec S3).
````
### New
````text
- The `Strict` pre-login answer and `LOGINACK` bytes: unverified — Task 7 records them on SQL Server 2025 (spec S3). The SQL Server 2022 Linux image refuses every TDS 8.0 connection: the server closes after ServerHello, errorlog 17821 (Task 1 image check, `.dforge/sdd/2026-12-12-data-sqlserver-driver/task-1-image-check.md`; microsoft/mssql-docker#878). Strict on 2022 is therefore asserted to fail (ruling strict-2022, 2026-12-12).
````

## A30 — Header

Reason: Task 3 Step 3.1 records the SqlClient release tag (C-11) in the plan's Assumptions.
Cost if wrong: one line; a later SqlClient release only changes the origin headers' tag.

### Old

````
- The SqlClient release tag: unverified — Task 3 (the first porting task) reads it (C-11).
````

### New

````
- The SqlClient release tag: `v8.0.0` (Microsoft.Data.SqlClient 8.0.0, published 2026-11-26), read by Task 3 from `gh api repos/dotnet/SqlClient/releases/latest` on 2026-12-12 (C-11). Its keyword map (`SqlConnectionOptions.cs`) lists `Connection Idle Timeout` (default 300 s) as a SqlClient keyword, so the driver's own keywords are the other five of spec §3.2.
````

## A31 — Task 3
Reason: `DriverFuzzGuardTests` needs a `fuzz.data-sqlserver-*` register asset as soon as `Darkraise.Data.Drivers.SqlServer` exists, so the connstring target, whose inputs Task 3 creates, moves here from Task 20.
Cost if wrong: one small target and its store created 17 tasks early; Task 20 creates two targets instead of three.
### Old
````text
- Modify: `THIRD-PARTY-NOTICES.md`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ConnectionStringTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: C-2 (`SqlServerEncrypt`, `SqlServerSourceOptions` and `Parse`), C-11

**Items:** 4

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

All unit tests over `SqlServerSourceOptions.Parse`:

- `ConnectionStringTests::Canonical_and_aliases_agree` (A35): `Data Source=h,1500;Initial Catalog=d;User ID=u;Password=p;Integrated Security=false` and `Server=h,1500;Database=d;UID=u;PWD=p;Trusted_Connection=false` parse to options equal in every property, and `DataSource=h` parses as `Data Source=h`; fails today because the parser does not exist.
- `ConnectionStringTests::Value_grammar` (S22): `Password='a;b''c'` gives `a;b'c`, `Password="x""y"` gives `x"y`, `Data Source = h ` gives `h`, a repeated keyword's last value wins.
- `ConnectionStringTests::Server_forms` (spec §3.2, asserting `options.Address`, C-2): `h` → `(h, 1433, null)`; `tcp:h,1500` → `(h, 1500, null)`; `h\inst,1500` → `(h, 1500, inst)`; `.` and `(local)` → `(localhost, 1433, null)`; `[::1],1500` → `(::1, 1500, null)` and `::1` → `(::1, 1433, null)`; `h\inst` (no port), `np:h`, `lpc:h`, `admin:h` and `(localdb)\x` each throw `ArgumentException` whose message names the form.
- `ConnectionStringTests::Unsupported_keywords_throw` (A35): `Failover Partner=x`, `AttachDBFilename=x`, `User Instance=true`, `Bogus=1` each throw `ArgumentException` naming the keyword; `MultipleActiveResultSets=true`, `Authentication=ActiveDirectoryIntegrated`, `Enlist=true`, `ConnectRetryCount=1`, `Application Intent=ReadOnly`, `Column Encryption Setting=Enabled`, `MultiSubnetFailover=true` each throw naming the keyword and the value kind; their harmless values parse.
- `ConnectionStringTests::Values_checked` : `Packet Size=511` and `32769` throw naming `Packet Size`, `512` and `32768` parse; `Connect Timeout=0` and `Command Timeout=0` give `TimeSpan.Zero`; `Encrypt=true`/`yes` → `Mandatory`, `false`/`no` → `Optional`, `strict` → `Strict`; `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` naming both; `Integrated Security=true;User ID=u` throws; a missing `Data Source` throws naming it; a missing `User ID` without `Integrated Security=true` throws naming it.
- `ConnectionStringTests::No_secret_in_messages` (A6, A35): for each throwing case above with `Password=s3cr3t-Pw` added, the exception message does not contain `s3cr3t-Pw`; `ToString()` of parsed options contains `Password=***` and not the password; `Persist Security Info=true` parses and changes nothing.
- `ConnectionStringTests::Defaults` : `Data Source=h;User ID=u` gives `Encrypt=Mandatory`, `PacketSize=8000`, `ConnectTimeout=15 s`, `CommandTimeout=30 s`, `MaxPoolSize=100`, `ConnectionIdleTimeout=300 s`, `CancellationTimeout=2 s`, `ApplicationName="Darkraise.Data"`, `Limits.MaxColumns=4096`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Read the current Microsoft.Data.SqlClient release tag (C-11); record it in this plan's Assumptions through `scripts/plan-amend` and in `THIRD-PARTY-NOTICES.md` (§Microsoft.Data.SqlClient, MIT notice).
2. `KeywordTable.cs` adapted from SqlClient's keyword and synonym table with the three-line origin header; keyword matching ignores case and spaces (a superset of SqlClient's synonyms). The driver's own keywords (`Root Certificate`, `Cancellation Timeout`, `Connection Idle Timeout`, `Connection Pruning Interval`, `Include Error Detail`, `Log Parameters`) are marked as such for the README.
3. `ConnectionStringParser.cs` written from SqlClient's grammar (not adapted): quotes, doubled quotes, trimming, last occurrence wins; failures name the keyword only.
4. `SqlServerSourceOptions` (C-2, every member except the internal `AuthenticatorFactory`, whose type `IIntegratedAuthenticator` Task 11 creates and which Task 11 adds to this file) with `Parse`, validation in one `Validate()` both construction paths call, `ToString()` with `Password=***`; `[Experimental("DRDATA001")]` and XML documentation on every public member.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests|FullyQualifiedName~Darkraise.Tests.Data.Guards" --timeout 1200`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer THIRD-PARTY-NOTICES.md
git add -f docs/dforge/plans/2026-12-12-data-sqlserver-driver.md
git commit -m "feat(data): parse SQL Server connection strings"
```
````
### New
````text
- Modify: `THIRD-PARTY-NOTICES.md`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerConnectionStringTarget.cs` (C-8's connstring target, moved from Task 20)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Create: `tests/assets/verification/fuzz/data-sqlserver-connstring/campaigns.jsonl` (empty), `repros/.gitkeep` and `corpus/` seeds
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ConnectionStringTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: C-2 (`SqlServerEncrypt`, `SqlServerSourceOptions` and `Parse`), C-11, C-8's `data-sqlserver-connstring` target and its `fuzz.data-sqlserver-connstring` register asset (moved from Task 20 so that `DriverFuzzGuardTests.Every_driver_namespace_has_a_fuzz_target` holds from the commit that creates `Darkraise.Data.Drivers.SqlServer`)

**Items:** 4

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

All unit tests over `SqlServerSourceOptions.Parse`:

- `ConnectionStringTests::Canonical_and_aliases_agree` (A35): `Data Source=h,1500;Initial Catalog=d;User ID=u;Password=p;Integrated Security=false` and `Server=h,1500;Database=d;UID=u;PWD=p;Trusted_Connection=false` parse to options equal in every property, and `DataSource=h` parses as `Data Source=h`; fails today because the parser does not exist.
- `ConnectionStringTests::Value_grammar` (S22): `Password='a;b''c'` gives `a;b'c`, `Password="x""y"` gives `x"y`, `Data Source = h ` gives `h`, a repeated keyword's last value wins.
- `ConnectionStringTests::Server_forms` (spec §3.2, asserting `options.Address`, C-2): `h` → `(h, 1433, null)`; `tcp:h,1500` → `(h, 1500, null)`; `h\inst,1500` → `(h, 1500, inst)`; `.` and `(local)` → `(localhost, 1433, null)`; `[::1],1500` → `(::1, 1500, null)` and `::1` → `(::1, 1433, null)`; `h\inst` (no port), `np:h`, `lpc:h`, `admin:h` and `(localdb)\x` each throw `ArgumentException` whose message names the form.
- `ConnectionStringTests::Unsupported_keywords_throw` (A35): `Failover Partner=x`, `AttachDBFilename=x`, `User Instance=true`, `Bogus=1` each throw `ArgumentException` naming the keyword; `MultipleActiveResultSets=true`, `Authentication=ActiveDirectoryIntegrated`, `Enlist=true`, `ConnectRetryCount=1`, `Application Intent=ReadOnly`, `Column Encryption Setting=Enabled`, `MultiSubnetFailover=true` each throw naming the keyword and the value kind; their harmless values parse.
- `ConnectionStringTests::Values_checked` : `Packet Size=511` and `32769` throw naming `Packet Size`, `512` and `32768` parse; `Connect Timeout=0` and `Command Timeout=0` give `TimeSpan.Zero`; `Encrypt=true`/`yes` → `Mandatory`, `false`/`no` → `Optional`, `strict` → `Strict`; `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` naming both; `Integrated Security=true;User ID=u` throws; a missing `Data Source` throws naming it; a missing `User ID` without `Integrated Security=true` throws naming it.
- `ConnectionStringTests::No_secret_in_messages` (A6, A35): for each throwing case above with `Password=s3cr3t-Pw` added, the exception message does not contain `s3cr3t-Pw`; `ToString()` of parsed options contains `Password=***` and not the password; `Persist Security Info=true` parses and changes nothing.
- `ConnectionStringTests::Defaults` : `Data Source=h;User ID=u` gives `Encrypt=Mandatory`, `PacketSize=8000`, `ConnectTimeout=15 s`, `CommandTimeout=30 s`, `MaxPoolSize=100`, `ConnectionIdleTimeout=300 s`, `CancellationTimeout=2 s`, `ApplicationName="Darkraise.Data"`, `Limits.MaxColumns=4096`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Read the current Microsoft.Data.SqlClient release tag (C-11); record it in this plan's Assumptions through `scripts/plan-amend` and in `THIRD-PARTY-NOTICES.md` (§Microsoft.Data.SqlClient, MIT notice).
2. `KeywordTable.cs` adapted from SqlClient's keyword and synonym table with the three-line origin header; keyword matching ignores case and spaces (a superset of SqlClient's synonyms). The driver's own keywords (`Root Certificate`, `Cancellation Timeout`, `Connection Idle Timeout`, `Connection Pruning Interval`, `Include Error Detail`, `Log Parameters`) are marked as such for the README.
3. `ConnectionStringParser.cs` written from SqlClient's grammar (not adapted): quotes, doubled quotes, trimming, last occurrence wins; failures name the keyword only.
4. `SqlServerSourceOptions` (C-2, every member except the internal `AuthenticatorFactory`, whose type `IIntegratedAuthenticator` Task 11 creates and which Task 11 adds to this file) with `Parse`, validation in one `Validate()` both construction paths call, `ToString()` with `Password=***`; `[Experimental("DRDATA001")]` and XML documentation on every public member.
5. C-8's `data-sqlserver-connstring` target, moved here from Task 20 because `DriverFuzzGuardTests.Every_driver_namespace_has_a_fuzz_target` requires a `fuzz.data-sqlserver-*` register asset as soon as this namespace exists. `SqlServerConnectionStringTarget` mirrors `MySqlConnectionStringTarget`: id `data-sqlserver-connstring`, prefix `PostgresMessagesTarget.Prefix`, `MaxInputBytes` 16,384, budgets `PostgresMessagesTarget.Budgets(65_536)`, no dictionary, and `Run` decodes UTF-8, calls `context.MarkIdentifyDone()`, then `SqlServerSourceOptions.Parse(text).ToString()`. Only exactly `ArgumentException` is expected. Its source paths are the target file, `src/Darkraise/Data/Drivers/SqlServer/ConnectionStrings`, `SqlServerSourceOptions.cs`, `SqlServerEncrypt.cs`, `src/Darkraise/Data/Drivers/DatabaseLimits.cs` and the three shared `FuzzTarget.cs`, `FuzzOracle.cs` and `FuzzVerdict.cs`. Add it to `FuzzTargets.All` right after `MySqlAuthTarget.Target`, and add `"data-sqlserver-connstring"` in the same position (after `"data-mysql-auth"`) to the id lists in `PngDecodeTargetTests.cs` and `fuzz-harness.acceptance.cs`. Add the register asset `fuzz.data-sqlserver-connstring` in the shape of `fuzz.data-mysql-connstring` (kind `corpus`, `requirementIds` `["R4"]`, `owningDoc` `fuzz/README.md`, `pathGlob` `fuzz/data-sqlserver-connstring/**`, `storage` `git`, `gate` `commit`), placed after the `fuzz.data-mysql-auth` entry. Create its store under `tests/assets/verification/fuzz/data-sqlserver-connstring/`: an empty `campaigns.jsonl`, `repros/.gitkeep`, and `corpus/` seeds named by the SHA-1 of their content as the MySQL store's are, at least one per keyword of `KeywordTable` plus the strings of Step 1. Task 20 then creates the tokens and values targets and leaves this one in place. No campaign runs here; Task 22 runs all three.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests|FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~Darkraise.Tests.Imaging.Fuzzing" --timeout 1200`
Expected: PASS, including `DriverFuzzGuardTests.Every_driver_namespace_has_a_fuzz_target` and `FuzzStoreTests`

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerConnectionStringTarget.cs tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer THIRD-PARTY-NOTICES.md tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Imaging/Fuzzing tests/assets/verification/register.json tests/assets/verification/fuzz/data-sqlserver-connstring
git add -f docs/dforge/plans/2026-12-12-data-sqlserver-driver.md
git commit -m "feat(data): parse SQL Server connection strings"
```
````

## A32 — Task 16
Reason: the batch reader and `DatabaseBatch`'s remarks must allow for a response that ends after a batch-aborting call (Task 9 notes, item 1).
Cost if wrong: one Files line.
### Old
````text
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerRowReader.cs`
````
### New
````text
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerRowReader.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseBatch.cs` (the SQL Server paragraph of the remarks, corrected for batch-aborting errors)
````

## A33 — Task 16
Reason: the scripted lost-state test must use the token sequence the servers send (Task 9), and must pin the rollback request that turns `IMPLICIT_TRANSACTIONS` off when the descriptor already reads 0.
Cost if wrong: one scripted case more than needed.
### Old
````text
- `BatchTests::Wrap_lost_states` (S8, scripted): a batch during which the server rolled back throws the causing error after the rollback request; one during which a caller's statement committed sends the rollback request and throws `DatabaseException` naming the statement index with `OutcomeUnknown` true and `IsTransient` false; with a raw transaction open (descriptor not 0) a batch is one message with no wrap.
````
### New
````text
- `BatchTests::Wrap_lost_states` (S8, scripted): a server rollback is scripted as Task 9 observed it on 2022 and 2025. For a three-call batch, the response is the first call's `DONEPROC` with `More`, then `ERROR(1205) ENVCHANGE(10, new descriptor 0) DONEPROC(Error)` for the second call, and nothing for the third: no begin `ENVCHANGE` 8, and fewer `DONEPROC`s than calls. Such a batch throws the causing 1205 with `StatementIndex` 1 after the rollback request. The write hook shows that rollback request is sent even though the tracked descriptor already reads 0, because it is what turns `IMPLICIT_TRANSACTIONS` off for the session. The same with the error in the first call (`ERROR(2627) ENVCHANGE(10) DONEPROC(Error)` alone, one `DONEPROC` for three calls) throws the 2627 with `StatementIndex` 0, also after the rollback request. A batch during which a caller's statement committed sends the rollback request and throws `DatabaseException` naming the statement index with `OutcomeUnknown` true and `IsTransient` false. With a raw transaction open (descriptor not 0), a batch is one message with no wrap.
````

## A34 — Task 16
Reason: under `XACT_ABORT ON`, a 2627 inside an explicit transaction ends the request and the server rolls the transaction back (Task 9), so A17's "third row present" clause cannot hold there.
Cost if wrong: one test clause to restate if the owner reads A23 differently.
### Old
````text
- `Batches.User_options` (A23, integration, `admin` role, restored in `finally`): with `user options` 2 opening fails naming `user options`; with 512 it fails naming `NOCOUNT`; with 16384 (`XACT_ABORT`) `Batches.Duplicate_key`'s and `Batches.Deadlock_outside_transaction`'s outcomes hold.
````
### New
````text
- `Batches.User_options` (A23, integration, `admin` role, restored in `finally`): with `user options` 2, opening fails naming `user options`; with 512, it fails naming `NOCOUNT`. These two clauses stand until the owner rules on Task 9's `user options` findings (notes item 2). With 16384 (`XACT_ABORT`), `Batches.Duplicate_key`'s outside-transaction outcome (no row committed, `StatementIndex` 1) and `Batches.Deadlock_outside_transaction`'s outcome hold. Inside an explicit transaction, the 2627 ends the request and the server rolls the transaction back (Task 9: `ERROR(2627) ENVCHANGE(10) DONEPROC(Error)`, later calls not run). So the row asserts A18's transaction-half outcome instead of the third row being present: the next command throws `InvalidOperationException` naming rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false, and no row of the transaction is committed.
````

## A35 — Task 16
Reason: after a batch-aborting error the response holds fewer `DONEPROC`s than calls; the reader and the remarks must not assume one per call.
Cost if wrong: two sentences of implementation guidance.
### Old
````text
1. `SqlServerBatch`: one RPC message of `sp_executesql` calls separated by `0xFF` (never `0x80` or `0xFE`); the response read to its end before an error surfaces; `StatementIndex` from the first failing call's `DONEPROC` position.
````
### New
````text
1. `SqlServerBatch`: one RPC message of `sp_executesql` calls separated by `0xFF` (never `0x80` or `0xFE`); the response read to its end before an error surfaces; `StatementIndex` from the first failing call's `DONEPROC` position. The response ends at the first `DONEPROC` without `More`, whatever the number of calls. After a batch-aborting error (any error under `XACT_ABORT ON`, 1205, 245; Task 9), the calls behind it never run and send no `DONEPROC` and no result. A short count is therefore not a protocol error: results are counted from the tokens that arrived, and a reader's `NextResultAsync` returns false at that `DONEPROC`. Correct the SQL Server paragraph of `DatabaseBatch`'s remarks (written by Task 2) to say three things: statements behind a statement-level error still run; a batch-aborting error ends the request, so the statements behind it never run; and inside an explicit transaction such an error rolls the transaction back (Task 15's rolled-back-by-the-server state). Outside a transaction the wrap still makes the batch all-or-nothing.
````

## A36 — Task 22
Reason: the README must not repeat spec §3.4's "every later call runs", which Task 9 disproved for batch-aborting errors.
Cost if wrong: one parenthesis in the README.
### Old
````text
1. README §SQL Server driver: the sample; encryption modes and validation (and that SqlClient's `Encrypt=Optional` does not validate); keywords with the driver's own marked; scope (parameterless at session scope, parameterized and batch statements in `sp_executesql`'s scope, 266); multi-statement commands not atomic outside a transaction; batches and the wrap, scripts and 226; transactions, isolation, the lost states; declarations follow the kind and the `CAST` cure; `AddNull()` and 257; collations; the reset's effects, what it keeps, and that an idle connection keeps session locks and `#temp` tables until its next use; read the server's log for 18456; integrated authentication on Linux (`libgssapi_krb5`, `gss-ntlmssp`) and that Kerberos against a domain is untested; 2016 and 2019 allowed and untested; revocation not checked.
````
### New
````text
1. README §SQL Server driver: the sample; encryption modes and validation (and that SqlClient's `Encrypt=Optional` does not validate); keywords with the driver's own marked; scope (parameterless at session scope, parameterized and batch statements in `sp_executesql`'s scope, 266); multi-statement commands not atomic outside a transaction; batches and the wrap (statements behind a statement-level error still run; a batch-aborting error, meaning any error under `XACT_ABORT ON`, 1205 or 245, ends the request so the statements behind it never run, and inside an explicit transaction the server rolls the transaction back), scripts and 226; transactions, isolation, the lost states; declarations follow the kind and the `CAST` cure; `AddNull()` and 257; collations; the reset's effects, what it keeps, and that an idle connection keeps session locks and `#temp` tables until its next use; read the server's log for 18456; integrated authentication on Linux (`libgssapi_krb5`, `gss-ntlmssp`) and that Kerberos against a domain is untested; 2016 and 2019 allowed and untested; revocation not checked.
````

## A37 — Header
Reason: the `darkraise_admin` login has no user in the test database (4060 on both images), so `Admin` must open `master`.
Cost if wrong: a later `admin` test needing the test database names it in its SQL.
### Old
````text
**C-5 Behaviour tests:** SQL Server behaviour tests live in `tests/Darkraise.Data.Testing/Behaviour/SqlServer/`, namespace `Darkraise.Data.Testing.Behaviour.SqlServer`, each `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered in `BehaviourSuite.All` with provider `"sqlserver"` under `#if DATA_DRIVER_SQLSERVER`, referred to as `Behaviour.SqlServer.<Class>.<Method>` with no `using`. This plan writes a test as `<Class>.<Rest>`; its method name is `Sqlserver_<class in snake case>_<Rest with a lower-case first letter>`, so `DARKRAISE_DATA_TESTS=Sqlserver_<class in snake case>` selects the class. `SqlServerServers.Options(DatabaseServer server, string? role = null, SqlServerEncrypt encrypt = SqlServerEncrypt.Mandatory)` returns options for the server's default user or a named role: with `server.Ca` set it sets `RootCertificate` to it; without (the Express entry) it sets `TrustServerCertificate=true`, and under `Strict` the test skips. With `server.Integrated` and `role == "integrated"` it sets `IntegratedSecurity=true` and no `UserId`. `SqlServerServers.Admin(DatabaseServer server, CancellationToken cancellationToken = default)` opens a connection as the `admin` role. `SqlServerServers.RequiresCa(DatabaseServer server)` returns whether the test may run (false for an entry without `ca`), so A2, A3 and A5 skip in both hosts alike.
````
### New
````text
**C-5 Behaviour tests:** SQL Server behaviour tests live in `tests/Darkraise.Data.Testing/Behaviour/SqlServer/`, namespace `Darkraise.Data.Testing.Behaviour.SqlServer`, each `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered in `BehaviourSuite.All` with provider `"sqlserver"` under `#if DATA_DRIVER_SQLSERVER`, referred to as `Behaviour.SqlServer.<Class>.<Method>` with no `using`. This plan writes a test as `<Class>.<Rest>`; its method name is `Sqlserver_<class in snake case>_<Rest with a lower-case first letter>`, so `DARKRAISE_DATA_TESTS=Sqlserver_<class in snake case>` selects the class. `SqlServerServers.Options(DatabaseServer server, string? role = null, SqlServerEncrypt encrypt = SqlServerEncrypt.Mandatory)` returns options for the server's default user or a named role: with `server.Ca` set it sets `RootCertificate` to it; without (the Express entry) it sets `TrustServerCertificate=true`, and under `Strict` the test skips. With `server.Integrated` and `role == "integrated"` it sets `IntegratedSecurity=true` and no `UserId`. `SqlServerServers.Admin(DatabaseServer server, CancellationToken cancellationToken = default)` opens an unpooled connection as the `admin` role with `InitialCatalog = "master"`. The `darkraise_admin` login has no user in the test database, which refuses it with 4060 (Task 9); `sp_configure` and the server-state views work from `master`, and an `admin` test that needs the test database names it in its SQL. Task 16 makes this change. `SqlServerServers.RequiresCa(DatabaseServer server)` returns whether the test may run (false for an entry without `ca`), so A2, A3 and A5 skip in both hosts alike.
````

## A38 — Task 16
Reason: Task 16's `Batches.User_options` is the first `admin`-role row, so the `Admin` fix lands in its Files.
Cost if wrong: one Files line.
### Old
````text
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Batches.cs`
````
### New
````text
- Modify: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/SqlServerServers.cs` (`Admin` sets `InitialCatalog = "master"` after `Options(server, "admin")`, C-5)
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Batches.cs`
````

## A39 — Task 16
Reason: Task 9 showed `user options` 2 never reaches a TDS login on 2022 and 2025, so the "opening fails" clause cannot be produced; the ruling keeps the login-time NOCOUNT refusal and allows XACT_ABORT.
Cost if wrong: one test row's first clause to restate, and no driver code.
### Old
````text
- `Batches.User_options` (A23, integration, `admin` role, restored in `finally`): with `user options` 2, opening fails naming `user options`; with 512, it fails naming `NOCOUNT`. These two clauses stand until the owner rules on Task 9's `user options` findings (notes item 2). With 16384 (`XACT_ABORT`), `Batches.Duplicate_key`'s outside-transaction outcome (no row committed, `StatementIndex` 1) and `Batches.Deadlock_outside_transaction`'s outcome hold. Inside an explicit transaction, the 2627 ends the request and the server rolls the transaction back (Task 9: `ERROR(2627) ENVCHANGE(10) DONEPROC(Error)`, later calls not run). So the row asserts A18's transaction-half outcome instead of the third row being present: the next command throws `InvalidOperationException` naming rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false, and no row of the transaction is committed.
````
### New
````text
- `Batches.User_options` (A23 as ruled on Task 9's `user options` findings, notes item 2; integration, `admin` role, restored in `finally`): the `admin` connection is opened before the first change and kept open through the restore, because a new login is refused while `user options` is 512. Each case opens a new physical connection through a source of its own, so no session logged in earlier is handed out. With `user options` 2, opening succeeds and `SELECT @@OPTIONS & 2` on the new connection returns 0: `IMPLICIT_TRANSACTIONS` does not reach a TDS login on 2022 and 2025, so there is nothing to refuse. With 512, opening fails with `DatabaseConnectionException` naming `user options` and `NOCOUNT`. With 16384 (`XACT_ABORT`), opening succeeds, and `Batches.Duplicate_key`'s outside-transaction outcome (no row committed, `StatementIndex` 1) and `Batches.Deadlock_outside_transaction`'s outcome hold. Inside an explicit transaction, the 2627 ends the request and the server rolls the transaction back (Task 9: `ERROR(2627) ENVCHANGE(10) DONEPROC(Error)`, later calls not run). So the row asserts A18's transaction-half outcome instead of the third row being present: the next command throws `InvalidOperationException` naming rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false, and no row of the transaction is committed.
````

## A40 — Task 22
Reason: the ruling accepts an unchecked NOCOUNT after a reset as a documented limitation, so the README must state it and the register must record how A23 now reads.
Cost if wrong: one README paragraph and one register note.
### Old
````text
3. The guards (A32): `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Guards"` and `tools/warnings.sh core src/Darkraise/Data/Drivers/SqlServer` showing no added warning.
````
### New
````text
3. The guards (A32): `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Guards"` and `tools/warnings.sh core src/Darkraise/Data/Drivers/SqlServer` showing no added warning.
4. README §SQL Server driver, a `user options` paragraph (the ruling on Task 9's findings, notes item 2): the driver reads `@@OPTIONS` once per physical connection, after login, and not again after a reset. `IMPLICIT_TRANSACTIONS` in `user options` (2) does not reach the driver's sessions on SQL Server 2022 and 2025; `NOCOUNT` (512) is refused at login with a message naming it; `XACT_ABORT` (16384) is allowed. A reset applies the server's current `user options`, so a change made while a pool is live reaches each pooled session at its next use, unchecked: once `NOCOUNT` is turned on, pooled sessions report `RecordsAffected` -1, so callers that compare counts fail (the ORM's saves among them), while new connections are refused. The cure is to clear the bit with `sp_configure 'user options'` and then recreate the `SqlServerSource` or restart the host, so that no session opened under the old value is left; `Connection Lifetime` bounds how long such a session lives. The register row that holds A23 records the same: spec A23's first clause (opening fails with `user options` 2) cannot be produced, spec §3.5's no-repeat condition failed for `NOCOUNT` and is accepted as this documented limitation, and the evidence is `Batches.User_options` and `ProbeTests.User_options`.
````

## A41 — Task 10
Reason: the bench rows read and write bool, decimal, double, DateTime and Guid, which arrive only in Task 13, so no ratio can be measured here.
Cost if wrong: the 2x check runs three tasks later, still before any hot-path task (14 to 19).
### Old
````text
3. The early speed check, under the memory cap: `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o "$SCRATCH/bench" -m:2`; `python3 tools/data/servers.py up sqlserver-2022 --out "$SCRATCH/servers.json"`; `python3 tools/benchmarks/run.py --managed "$SCRATCH/bench/darkraise-bench" --out "$SCRATCH/bench-report" --rows data.sqlserver.driver.bykey,data.sqlserver.driver.list --servers "$SCRATCH/servers.json"` (it builds the `efcore-bench` reference as the bench job does); `servers.py down`. Record each row's ratio from the report and the commands in the task notes; a ratio above 2x stops the plan for a ruling (spec §3.8). If `run.py` refuses a local run (its CPU-flags preflight), record the refusal and run the same rows through `tools/ci-dispatch.sh bench=true bench_rows=data.sqlserver.driver.bykey,data.sqlserver.driver.list` after a push, which Global Constraints' push rule then allows for this one dispatch.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_bench_run -v`
Expected: PASS; both ratios recorded and at most 2x
````
### New
````text
3. Build the benchmark project under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -m:2 --disable-build-servers`, with no warnings or errors. The rows are not run here: their checksum reads bool, decimal, double, DateTime and Guid columns, which the reader and parameter writer support only from Task 13. The early speed check (spec §3.8) is Task 13's Step 3 item 5.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_bench_run -v`
Expected: PASS; the benchmark project builds
````

## A42 — Task 13
Reason: the early speed check moves here from Task 10, as the first task whose reader reads every bench column.
Cost if wrong: one extra publish and bench run in this task; a ratio above 2x stops the plan before Tasks 14 to 19.
### Old
````text
4. Reader: unsupported types skipped (Task 5's framing), their getters throwing.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CodecTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_values tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing THIRD-PARTY-NOTICES.md
````
### New
````text
4. Reader: unsupported types skipped (Task 5's framing), their getters throwing.
5. The early speed check (spec §3.8, moved from Task 10 because the rows read every column type of item 1), under the memory cap, after items 1 to 4: `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o "$SCRATCH/bench" -m:2`; `python3 tools/data/servers.py up sqlserver-2022 --out "$SCRATCH/servers.json"`; `python3 tools/benchmarks/run.py --managed "$SCRATCH/bench/darkraise-bench" --out "$SCRATCH/bench-report" --rows data.sqlserver.driver.bykey,data.sqlserver.driver.list --servers "$SCRATCH/servers.json"` (it builds the `efcore-bench` reference as the bench job does); `servers.py down`. Record each row's ratio from the report and the commands in the task notes; a ratio above 2x stops the plan for a ruling (spec §3.8). A fault in Task 10's `SqlServerDriverRows` that this first run exposes is fixed here. If `run.py` refuses a local run (its CPU-flags preflight), record the refusal and run the same rows through `tools/ci-dispatch.sh bench=true bench_rows=data.sqlserver.driver.bykey,data.sqlserver.driver.list` after a push, which Global Constraints' push rule then allows for this one dispatch.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CodecTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_values tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS; Step 3 item 5's `bykey` and `list` ratios recorded and both at most 2x

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing tests/Darkraise.Benchmarks
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing tests/Darkraise.Benchmarks THIRD-PARTY-NOTICES.md
````

## A43 — Task 13
Reason: the speed check this task now runs uses Task 10's rows.
Cost if wrong: none (sequential order already satisfies it).
### Old
````text
**Depends on:** Task 8
````
### New
````text
**Depends on:** Task 8, Task 10
````

## A44 — Task 10
Reason: the list row's SQL needs a SQL Server shape in the shared `DriverRows.cs`, which the Files list omits.
Cost if wrong: one Files line.
### Old
````text
- Modify: `tests/Darkraise.Benchmarks/rows.json`
````
### New
````text
- Modify: `tests/Darkraise.Benchmarks/rows.json`
- Modify: `tests/Darkraise.Benchmarks/Rows/DriverRows.cs`
````

## A45 — Task 10
Reason: the shared `ListAsync` emits `LIMIT`, which SQL Server rejects; the reference uses `TOP (n)` for provider sqlserver.
Cost if wrong: one optional parameter to reshape if another dialect needs a third form.
### Old
````text
1. `SqlServerDriverRows` as `MySqlDriverRows` (C-9): `bykey` (one row by key), `list` (the reference's list query), `insert` (one parameterized insert), each an `AsyncRowRunner` over `SqlServerSource` with `Encrypt=Optional;TrustServerCertificate=true` (spec §3.8).
````
### New
````text
1. `SqlServerDriverRows` as `MySqlDriverRows` (C-9): `bykey` (one row by key), `list` (the reference's list query), `insert` (one parameterized insert), each an `AsyncRowRunner` over `SqlServerSource` with `Encrypt=Optional;TrustServerCertificate=true` (spec §3.8). `DriverRows.ListAsync` gains a last parameter `bool top = false`; when true its SQL is `"SELECT TOP (" + rows + ") " + Columns + " FROM bench_customer WHERE id >= " + placeholder(1) + " ORDER BY id"` (the sqlserver shape of `tools/benchmarks/efcore/DriverRows.cs` `ListQuery`), else the current `LIMIT` form unchanged; `SqlServerDriverRows` passes `top: true`, the PostgreSQL and MySQL rows pass nothing.
````

## A46 — Header
Reason: the bench-dispatch push fallback goes with the speed check, which now runs in Task 13.
Cost if wrong: a push rule that names the wrong task, so either a needed push is refused or the session asks for a ruling.
### Old
````text
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 12 (the one early `windows=true` dispatch, spec decision 10), Task 10's bench fallback (only if `run.py` refuses a local run) and Task 22 push `feat/data-sqlserver-driver`, with `ALLOW_PUSH=1` (spec §5.3 exception).
````
### New
````text
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 12 (the one early `windows=true` dispatch, spec decision 10), Task 13's bench fallback (the early speed check, only if `run.py` refuses a local run) and Task 22 push `feat/data-sqlserver-driver`, with `ALLOW_PUSH=1` (spec §5.3 exception).
````

## A47 — Header
Reason: the 2x measurement moves to Task 13, the first task whose reader reads every bench column.
Cost if wrong: the assumption list points at the wrong task.
### Old
````text
- The 2x speed stop: unverified — Task 10 measures `bykey` and `list` against `sqlserver-2022`; above 2x the plan stops for a ruling.
````
### New
````text
- The 2x speed stop: unverified — Task 10 adds the `bykey`, `list` and `insert` rows, and Task 13 (the first task whose reader reads every column the rows check) measures `bykey` and `list` against `sqlserver-2022` before Tasks 14 to 19 build on the hot path; above 2x the plan stops for a ruling.
````

## A48 — Task 19
Reason: Ruling reset-isolation restates the spec's §3.5 and A21 and records the deviation in the epic register, so Task 19 touches two files its Files list omits.
Cost if wrong: two lines in a Files list.
### Old
````text
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Pooling.cs`
````
### New
````text
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Pooling.cs`
- Modify: `docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md` (§3.5 and A21, ruling reset-isolation)
- Modify: `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md` (row 1's Note, ruling reset-isolation)
````

## A49 — Task 19
Reason: SQL Server's `RESETCONNECTION` does not restore an isolation level set by a raw `SET TRANSACTION ISOLATION LEVEL`. The session observed this on 2022 and 2025, so the row cannot assert the login's level.
Cost if wrong: one assertion flips back to the login's level if the owner orders a driver-side restore.
### Old
````text
- `Pooling.Session_restored` (A21, integration): a parameterless command creating `#t` and `SET LANGUAGE French`, then a second parameterless command on the same connection, sees both; after return and re-rent, `#t` is gone, and the language, database, `@@OPTIONS` and isolation level are the login's, and a session `sp_getapplock` is free.
````
### New
````text
- `Pooling.Session_restored` (A21 as restated by ruling reset-isolation, integration): a parameterless command creating `#t`, running `SET LANGUAGE French`, `SET ANSI_NULLS OFF`, `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE`, a session `sp_getapplock` and `USE master`, then a second parameterless command on the same connection, sees all of them. After the return and a re-rent of the same connection, `#t` is gone; the language, the database and `@@OPTIONS` are the login's; a session `sp_getapplock` is free; and `sys.dm_exec_sessions.transaction_isolation_level` for the session is still 4 (serializable). The reset keeps a raw session-scope level, and the row pins this so that a server that starts restoring the level turns the row red. The row's comment says so.
````

## A50 — Task 19
Reason: The spec's §3.5 and A21 state a reset effect that SQL Server does not have. Under ruling reset-isolation they are restated in this task, as ruling strict-2022 did for A3.
Cost if wrong: one spec commit and one register note to revert if the owner orders a driver-side restore.
### Old
````text
2. The idle rule at return (spec §3.5): drain up to `MaxDrainBytes` and `Cancellation Timeout`, then `ATTENTION`, else break; roll back an open driver or raw transaction with the rollback request; close on a failed rollback.
````
### New
````text
2. The idle rule at return (spec §3.5): drain up to `MaxDrainBytes` and `Cancellation Timeout`, then `ATTENTION`, else break; roll back an open driver or raw transaction with the rollback request; close on a failed rollback.
3. Ruling reset-isolation, as its own commit before Step 5's. The driver adds no isolation restore of its own. Edit the epic spec `docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md` in two places, rewrapping the paragraph. (a) In §3.5's "The reset" paragraph, "The reset restores the login's database, language, `SET` options and isolation level, drops `#temp` tables, releases session application locks, and closes cursors;" becomes "The reset restores the login's database, language and `SET` options, drops `#temp` tables, releases session application locks, and closes cursors; it keeps an isolation level a caller set with a raw `SET TRANSACTION ISOLATION LEVEL` at session scope (SQL Server's `RESETCONNECTION` does not restore it, observed on 2022 and 2025, ruling reset-isolation, 2026-12-12), while a driver transaction's end request restores `READ COMMITTED` itself (§3.4);". (b) In A21, "`#t` is gone, the language, the database, `@@OPTIONS` and the isolation level are the login's," becomes "`#t` is gone, the language, the database and `@@OPTIONS` are the login's, the isolation level a raw `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` set is still serializable (the reset keeps it, §3.5),". In `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md`, row 1's Note (now `-`) becomes: "A21 restated (ruling reset-isolation, 2026-12-12): SQL Server's `RESETCONNECTION` keeps an isolation level set by a raw `SET TRANSACTION ISOLATION LEVEL` on 2022 and 2025, so the reset does not restore it and `Pooling.Session_restored` pins that. Open for the owner: whether the driver should restore it itself, at one round trip per affected return (R16)." Record the ruling with `scripts/auto-run ruling add`. Commit: `git add -f docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md docs/dforge/registers/2026-12-12-data-sqlserver-driver.md`, then `git commit -m "docs(specs): reset keeps raw isolation level"`.
````

## A51 — Task 22
Reason: Under ruling reset-isolation the README's list of what the reset keeps must name the raw session-scope isolation level and its cure.
Cost if wrong: one parenthesis in the README.
### Old
````text
1. README §SQL Server driver: the sample; encryption modes and validation (and that SqlClient's `Encrypt=Optional` does not validate); keywords with the driver's own marked; scope (parameterless at session scope, parameterized and batch statements in `sp_executesql`'s scope, 266); multi-statement commands not atomic outside a transaction; batches and the wrap (statements behind a statement-level error still run; a batch-aborting error, meaning any error under `XACT_ABORT ON`, 1205 or 245, ends the request so the statements behind it never run, and inside an explicit transaction the server rolls the transaction back), scripts and 226; transactions, isolation, the lost states; declarations follow the kind and the `CAST` cure; `AddNull()` and 257; collations; the reset's effects, what it keeps, and that an idle connection keeps session locks and `#temp` tables until its next use; read the server's log for 18456; integrated authentication on Linux (`libgssapi_krb5`, `gss-ntlmssp`) and that Kerberos against a domain is untested; 2016 and 2019 allowed and untested; revocation not checked.
````
### New
````text
1. README §SQL Server driver: the sample; encryption modes and validation (and that SqlClient's `Encrypt=Optional` does not validate); keywords with the driver's own marked; scope (parameterless at session scope, parameterized and batch statements in `sp_executesql`'s scope, 266); multi-statement commands not atomic outside a transaction; batches and the wrap (statements behind a statement-level error still run; a batch-aborting error, meaning any error under `XACT_ABORT ON`, 1205 or 245, ends the request so the statements behind it never run, and inside an explicit transaction the server rolls the transaction back), scripts and 226; transactions, isolation, the lost states; declarations follow the kind and the `CAST` cure; `AddNull()` and 257; collations; the reset's effects, what it keeps (among it an isolation level set by a raw `SET TRANSACTION ISOLATION LEVEL` in a parameterless command, which SQL Server's reset does not restore, so such a caller sets `READ COMMITTED` again before returning the connection; driver transactions restore it themselves; ruling reset-isolation), and that an idle connection keeps session locks and `#temp` tables until its next use; read the server's log for 18456; integrated authentication on Linux (`libgssapi_krb5`, `gss-ntlmssp`) and that Kerberos against a domain is untested; 2016 and 2019 allowed and untested; revocation not checked.
````
