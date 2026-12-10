# Review record: 2026-12-09-data-mysql-driver

Plan: docs/dforge/plans/2026-12-09-data-mysql-driver.md
Retained: 2026-12-10

Review depth: full (spec,task-risk:6)
Final review: reports in — judge-opus final-review-report.md (ready with fixes: 3 Important — MySqlConnection.cs:154 command timeout above ~49.7 days throws mid-read and desyncs a pooled connection; ServerErrors.cs:32 DDL failing after its implicit commit in a wrapped batch gets OutcomeUnknown false and transient 1205 so a retry replays committed work; CancellationTests Kill_outcomes flaky under load with no root cause — and 6 Minor); lens-test-quality (6 Important: untested NUL-in-UserId refusal, Connect Timeout path, 1040 transient flag, connection-string doubled-quote and syntax errors; two duplicate tests); lens-silent-failures (1 Important: early dispose of a wrapped batch reader swallows a later statement error, spec §3.4 may allow; 3 Minor); lens-security (2 Minor); lens-code-quality (6 Minor); external panel lists=0; QA still running. Fix wave not started: the next session reads the five reports and acceptance-report.md, then runs the one fix wave (gate 5 red, rows 8 and 9, stays the owner's)
Acceptance QA: complete — 29 pass, 1 fail, 0 flaky, 17 cannot-test, 0 demo
Final review: QA findings for the fix wave — [qa] A20: fail — LAST_INSERT_ID() is 0 for the next renter (the spec's A19 last sentence and A20 still describe the clean reset; the Task 10 ruling moved the design to §3.5's fallback and the plan amendments replaced those clauses, so the spec text, not the code, is out of step: reword or park); [qa] cannot-test: no-surface for A5, A11, A12, A13, A16, A21, A22, A23, A24, A25, A26, A29, A31, A32, A36, A39, A45 (scripted-server, hook, fuzz or CI evidence; CI ids are in this ledger). QA commits f0eaddcf1 and 63420c6ec (data-mysql-driver.acceptance.cs, 30 tests; the whole file not re-run after the A20 split)
Final review: fix wave committed 40dfc6a4e..0cac1d404 on QA head 63420c6ec (one list, no dedupe judge): every Important fixed (command timeout clamp and negative refusal, Arm inside try; wrap probe DO 0 with TransactionState so DDL failing after its implicit commit is OutcomeUnknown and not transient; Kill_outcomes root cause = 500 ms Cancellation Timeout bounding the kill connection's open, now 20 s / 2 s for NoAnswer; lens tests NUL, Connect Timeout, 1040, parser; redundant tests trimmed; early-dispose warning log); most Minors fixed; rejected: RollbackAsync throwing, ColumnParses pin, Debug skip, Trust+SslCa, A20 and A19 write-hook half (plan amendments A19/A20) — report final-fix-report.md; verified: MySQL unit 237/0 failed, Database behaviour 740 passed (four servers), acceptance 29/30 (a20 only), Kill_outcomes x8 concurrent 48/48, tools map_check 11 OK and data_servers 40 OK
Final review: scoped re-review dispatched (judge-opus, 7049bedfa..0cac1d404) -> final-rereview-report.md
Final review: scoped re-review (judge-opus) fix round addressed, open 0 — every finding addressed or rejection upheld (A19, A20 included); 7 new Minors in final-rereview-report.md (drain kill-bound break unlogged; Erase not in finally; 1213/1205-with-rollback DDL residual for the README; a20 test still committed red; no tests for minor fixes 4-7 and DrainSettled; two stale comments MySqlConnection.cs:29, PoolDriverTests.cs:151; a46/a42 subset) — next session: park A20 (register add "A20: ..." --state deferred --note upheld rejection, skip a20_last_insert_id_survives_a_clean_reset naming the row, commit), Retained lines (lens lines + Test ratio), integration check via suite-run, then Final review: clean (commits d6493844d..<head>) and finishing; gate 5 stays red on register rows 8-9 (owner)
Final review: parked A20 — QA fail, rejection upheld by the scoped re-review (no clean reset under spec §3.5's fallback) — register row 10 deferred, a20_last_insert_id_survives_a_clean_reset skipped naming it, commit 794d33202 (file csharpier-formatted by the commit hook)
final review lens test-quality — 0 Critical, 6 Important, 4 Minor; fixed 8, rejected 2
final review lens silent-failures — 0 Critical, 1 Important, 3 Minor; fixed 4, rejected 0
final review lens security — 0 Critical, 0 Important, 2 Minor; fixed 1, rejected 1
final review lens code-quality — 0 Critical, 0 Important, 6 Minor; fixed 6, rejected 0; parts docs-comments=3,lang-csharp=1,type-design=2
Test ratio: 14545 test / 9945 code lines (d649384..794d332)
Final review: minor (deferred): QA's a18 counts the server-wide Threads_connected, so any concurrent MySQL test perturbs it; count the source's own sessions (processlist by program_name) instead
Final review: progress: pushed 794d33202 to feat/data-mysql-driver; push run 48401309140; dispatched 60-min fuzz at 794d33202: data-mysql-packets 48401330473, data-mysql-values 48401365271, data-mysql-auth 48401394083
Final review: progress: took campaigns data-mysql-packets 48401330473, data-mysql-values 48401365271, data-mysql-auth 48401394083 (3600 s each at 794d33202, 0 findings) in c8c8bf468; fuzz_floor.py -> fuzz floor: met (20 targets) (gate 4 green again); fuzz replay (tools/test.sh FullyQualifiedName~Fuzz, .superpowers/run/test-core-20261210-044948.log) 13850 run, 1 failed = SimpleFormatsQa a25 on unfetched LFS BMP seeds (known class)
Final review: clean (commits d649384..c8c8bf4, 1 parked)
Final review: minor (deferred): AuthenticationFlow erases the cleartext-password writer only after send returns; a send that throws returns the pooled buffer still holding the password — move Erase into finally (judge rated it Important; a fix re-voids the data-mysql-auth, -packets and -values campaigns)
Final review: minor (deferred): MySqlConnection Break comment says the reason reaches the next command's message, but CheckReady throws the fixed text; BatchWrap's catch filter omits DatabaseTimeoutException so Wrap stays set (connection already broken)
Final review: progress: took 61-min campaigns connstring 48465282412, packets 48465286324, values 48465290132, auth 48465294580 (about 3661 s each at d1b2d596c, 0 findings); fuzz floor met (20 targets); WebP and GIF a24 + FuzzSeed pass locally (7); committed and pushed to feat/data-mysql-driver

## Amendments

## A1 — Task 9
Reason: The test defines "inside a transaction" by the server flag, which Task 16's wrap also sets, so the spec's whole-batch re-run is lost.
Cost if wrong: One re-run inside a caller's raw transaction, which is safe because 1243/1615 means the statement never ran.
### Old
````text
- `PreparedStatementTests::Unknown_handler_reruns_once_outside_transactions` (unit, scripted 1243 and 1615): outside a transaction the command re-prepares and succeeds; inside a transaction (scripted `SERVER_STATUS_IN_TRANS`) the 1243 surfaces as `DatabaseServerException` 1243 (A13 last clause).
````
### New
````text
- `PreparedStatementTests::Unknown_handler_reruns_once_outside_transactions` (unit, scripted 1243 and 1615): with no driver transaction open the command re-prepares and succeeds once, also when the scripted answers carry `SERVER_STATUS_IN_TRANS`; a second 1243 on the re-run surfaces as `DatabaseServerException` 1243. "Inside an explicit transaction" (Step 3 item 1) is a flag on the connection that Task 18's `MySqlTransaction` sets, never the server's `SERVER_STATUS_IN_TRANS`, which Task 16's batch wrap also sets; the inside half of A13's last clause is Task 18's `TransactionTests::Inside_a_driver_transaction`.
````

## A2 — Task 16
Reason: The inside-transaction round trips cannot be tested before Task 18, and the whole-batch 1243 re-run under the wrap has no test.
Cost if wrong: One extra scripted unit row.
### Old
````text
- `BatchTests::Round_trips` (unit, `WriteObserver`): three parameterized `INSERT`s outside a transaction: three writes cold, two warm; inside an explicit transaction two cold, one warm; each statement's `RecordsAffected` is 1 (A11 first half).
````
### New
````text
- `BatchTests::Round_trips` (unit, `WriteObserver`): three parameterized `INSERT`s outside a transaction: three writes cold, two warm; each statement's `RecordsAffected` is 1 (A11 first half; the inside-a-transaction counts are Task 18's `TransactionTests::Inside_a_driver_transaction`, since the driver transaction exists only from Task 18).
- `BatchTests::Unknown_handler_reruns_a_wrapped_batch_once` (unit, scripted, no driver transaction open: the wrap's `START TRANSACTION` answered with `SERVER_STATUS_IN_TRANS`, then 1243 on the second statement's execute): the driver reads every answer, sends the wrap's `ROLLBACK; SET autocommit=1`, re-prepares and re-runs the whole batch once under a new wrap, which commits; a 1243 on the re-run surfaces as `DatabaseServerException` 1243 (spec §3.4 Prepared statements: "for a batch, the whole batch").
````

## A3 — Task 17
Reason: The inside-a-transaction script round trip cannot be tested before Task 18.
Cost if wrong: The clause is tested one task later.
### Old
````text
- `ScriptTests::Script_toggles_multi_statements` (unit, `WriteObserver`): `ExecuteScriptAsync` writes `COM_SET_OPTION` on, `COM_QUERY`, `COM_SET_OPTION` off in one write; one round trip inside a transaction, two outside (the wrap).
````
### New
````text
- `ScriptTests::Script_toggles_multi_statements` (unit, `WriteObserver`): `ExecuteScriptAsync` writes `COM_SET_OPTION` on, `COM_QUERY`, `COM_SET_OPTION` off in one write; two round trips outside a transaction (the wrap); the one round trip inside a transaction is Task 18's `TransactionTests::Inside_a_driver_transaction`.
````

## A4 — Task 18
Reason: Receives the inside-a-transaction clauses moved out of Tasks 9, 16 and 17 (A11, A13, spec §3.4 scripts).
Cost if wrong: One extra unit row in Task 18.
### Old
````text
- `TransactionTests::Begin_is_not_a_round_trip` (unit, `WriteObserver`): `SET autocommit=0`, `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` (no `SESSION`) and `START TRANSACTION` lead the first command's write; `Snapshot` throws `NotSupportedException` with no write; `CommitAsync` writes `COMMIT; ROLLBACK; SET autocommit=1`.
````
### New
````text
- `TransactionTests::Begin_is_not_a_round_trip` (unit, `WriteObserver`): `SET autocommit=0`, `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` (no `SESSION`) and `START TRANSACTION` lead the first command's write; `Snapshot` throws `NotSupportedException` with no write; `CommitAsync` writes `COMMIT; ROLLBACK; SET autocommit=1`.
- `TransactionTests::Inside_a_driver_transaction` (unit, `WriteObserver`, scripted): inside a driver transaction a batch of three parameterized `INSERT`s is two writes cold and one warm, with no wrap statements, each `RecordsAffected` 1 (A11's inside half, from Task 16); `ExecuteScriptAsync` is one write and one round trip (from Task 17); a scripted 1243 on a command's execute surfaces as `DatabaseServerException` 1243 with no re-prepare written (A13's inside half, from Task 9).
````

## A5 — Task 4
Reason: Task 4 changes C# under `tests/Darkraise.Imaging.Testing`, which its csharpier line skips (Global Constraint).
Cost if wrong: csharpier runs over one folder with nothing to change.
### Old
````text
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
````
### New
````text
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Imaging.Testing
````

## A6 — Task 10
Reason: Step 3 adds the probe hooks to `MySqlConnection.cs`, which the Files list does not name.
Cost if wrong: One redundant Files line.
### Old
````text
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/ResetProbe.cs`
````
### New
````text
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/ResetProbe.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlConnection.cs` (the internal probe hooks `LastSessionState` and `SendRawForTestAsync`)
````

## A7 — Task 13
Reason: The `AuthenticationTests` unit case Step 3 requires for a found defect is neither formatted nor staged.
Cost if wrong: Both lines name a folder with no changes.
### Old
````text
csharpier format tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql
git add tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql
````
### New
````text
csharpier format tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git add tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
````

## A8 — Task 24
Reason: `DriverDocumentationTests.cs` is not formatted, and a G5 guard row under `tests/Darkraise.Tests/Data/Guards` would not be staged.
Cost if wrong: csharpier and git touch folders with no changes.
### Old
````text
csharpier format tests/Darkraise.Data.Testing
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Drivers tests/assets/verification tests/Darkraise.Benchmarks/results.jsonl .github/workflows/portable-tests.yml tools/tests
````
### New
````text
csharpier format tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Drivers tests/Darkraise.Tests/Data/Guards
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Drivers tests/Darkraise.Tests/Data/Guards tests/assets/verification tests/Darkraise.Benchmarks/results.jsonl .github/workflows/portable-tests.yml tools/tests
````

## A9 — Header
Reason: Under spec §3.5's fallback (Item 1), Task 11 must measure the per-rent reset, not the clean reset's statements.
Cost if wrong: The seam is renamed and redefined once more.
### Old
````text
**C-3 Public types** (`Darkraise.Data.Drivers.MySql`): `MySqlSource : DatabaseSource` (`MySqlSource(MySqlSourceOptions options)`, `MySqlSource(string connectionString)`); `MySqlSourceOptions` with `Server`, `Port` (3306), `Database`, `UserId`, `Password`, `SslMode` (`MySqlSslMode.Required`), `SslCa` (PEM path), `TrustServerCertificate`, `ConnectTimeout` (15 s), `DefaultCommandTimeout` (30 s), `CancellationTimeout` (2 s), `ApplicationName`, `Pooling` (true), `MinimumPoolSize` (0), `MaximumPoolSize` (100), `ConnectionIdleTimeout` (180 s), `ConnectionPruningInterval` (10 s), `ConnectionReset` (true), `AllowPublicKeyRetrieval` (false), `ServerRsaPublicKeyFile`, `GuidFormat` (`MySqlGuidFormat.Char36`), `UseAffectedRows` (false), `MaxAutoPrepare` (64), `IncludeErrorDetail` (false), `LogParameters` (false), `Limits`, `static MySqlSourceOptions Parse(string connectionString)`, `ToString()` printing `Password=***`; `enum MySqlSslMode { None, Preferred, Required, VerifyCA, VerifyFull }`; `enum MySqlGuidFormat { Char36, Binary16 }`. Internal seams on the options: `Action<ReadOnlyMemory<byte>>? WriteObserver` (every socket write, as `PostgresSourceOptions.WriteObserver`), `Func<ValueTask>? BeforeKillForTest` (holds a `KILL QUERY`), `bool ForceTextProtocolForTest`, `bool PrependCleanResetForTest` (Task 11's measurement: every command's write is led by the clean reset's four statements as pipelined `COM_QUERY` packets whose OK answers are read and ignored; Task 21 deletes it once the real reset exists).
````
### New
````text
**C-3 Public types** (`Darkraise.Data.Drivers.MySql`): `MySqlSource : DatabaseSource` (`MySqlSource(MySqlSourceOptions options)`, `MySqlSource(string connectionString)`); `MySqlSourceOptions` with `Server`, `Port` (3306), `Database`, `UserId`, `Password`, `SslMode` (`MySqlSslMode.Required`), `SslCa` (PEM path), `TrustServerCertificate`, `ConnectTimeout` (15 s), `DefaultCommandTimeout` (30 s), `CancellationTimeout` (2 s), `ApplicationName`, `Pooling` (true), `MinimumPoolSize` (0), `MaximumPoolSize` (100), `ConnectionIdleTimeout` (180 s), `ConnectionPruningInterval` (10 s), `ConnectionReset` (true), `AllowPublicKeyRetrieval` (false), `ServerRsaPublicKeyFile`, `GuidFormat` (`MySqlGuidFormat.Char36`), `UseAffectedRows` (false), `MaxAutoPrepare` (64), `IncludeErrorDetail` (false), `LogParameters` (false), `Limits`, `static MySqlSourceOptions Parse(string connectionString)`, `ToString()` printing `Password=***`; `enum MySqlSslMode { None, Preferred, Required, VerifyCA, VerifyFull }`; `enum MySqlGuidFormat { Char36, Binary16 }`. Internal seams on the options: `Action<ReadOnlyMemory<byte>>? WriteObserver` (every socket write, as `PostgresSourceOptions.WriteObserver`), `Func<ValueTask>? BeforeKillForTest` (holds a `KILL QUERY`), `bool ForceTextProtocolForTest`, `bool PrependResetForTest` (Task 11's measurement of spec §3.5's fallback, ruled for Task 10: before every command the statement cache is cleared, and the command's first write is led by the per-rent reset's packets (`COM_RESET_CONNECTION`, the session setup's write of §3.2, `COM_INIT_DB` with the options' database when one is set, `SET ROLE DEFAULT`), whose answers are read and ignored; Task 21 deletes it once the real reset exists). Task 4's mention of `PrependCleanResetForTest` means this seam.
````

## A10 — Task 10
Reason: Item 1's ruled outcomes: four caller changes are untracked, and the fallback reset must be shown to clear them.
Cost if wrong: The probe asserts the server behaviour it observed, and a later server that changes it fails loudly.
### Old
````text
- `ResetProbe.Caller_changes_are_tracked`: `SET SESSION sql_mode=''`, `SET @v=1`, `SELECT @v := 1`, `CREATE TEMPORARY TABLE t(a INT)`, `USE mysql`, `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE`, `HANDLER … OPEN`, `SET ROLE darkraise_extra`, SQL `PREPARE s FROM 'SELECT 1'`, `SET NAMES latin1`, `SET SESSION session_track_state_change=OFF`, `SET SESSION session_track_system_variables='*'`, a `CALL` doing `SET @v`, and a `CALL` doing `SET @v=1` then `SIGNAL SQLSTATE '45000'` (a state change then an ERR: the ERR is recorded and the next answer's entries read), each yield `SESSION_TRACK_STATE_CHANGE` "1" (or a schema entry for `USE`).
- `ResetProbe.Reset_connection_effects`: after `COM_RESET_CONNECTION`, the character set is the global one, the default database is kept, `@@autocommit` equals the global, the active role and a `LOCK INSTANCE FOR BACKUP` (admin) state are reported.
````
### New
````text
- `ResetProbe.Caller_changes_are_tracked`: `SET SESSION sql_mode=''`, `SET @v=1`, `CREATE TEMPORARY TABLE t(a INT)`, `USE mysql`, SQL `PREPARE s FROM 'SELECT 1'`, `SET NAMES latin1`, `SET SESSION session_track_system_variables='*'` and a `CALL` doing `SET @v` each yield a `SESSION_TRACK_STATE_CHANGE` entry whose data is the single byte `0x31` (or a schema entry for `USE`). `SELECT @v := 1` (prepared and through `COM_QUERY`), `HANDLER … OPEN` on a temporary and on a regular table, a one-shot `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` and `SET SESSION session_track_state_change=OFF` each carry no state-change entry, asserted and written to standard error (the untracked cases that send the design to spec §3.5's fallback, ruled for Task 10, Item 1). `SET ROLE darkraise_extra` and a `CALL` doing `SET @v=1` then `SIGNAL SQLSTATE '45000'` (the ERR asserted as 45000, the next answer's entries written to standard error) are recorded.
- `ResetProbe.Reset_connection_effects`: after `COM_RESET_CONNECTION`, the character set is the global one, the default database is kept, `@@autocommit` equals the global, `CURRENT_ROLE()` is still the role set before it and is `NONE` after a following `SET ROLE DEFAULT`, and a `LOCK INSTANCE FOR BACKUP` (admin) is released (another session's DDL with `lock_wait_timeout=1` succeeds). After `COM_RESET_CONNECTION` followed by the session setup's write: `@v` set by `SELECT @v := 1` is NULL; a `HANDLER` opened on a regular table is closed (`HANDLER <table> READ FIRST` ends in a server error, 1109); the next `START TRANSACTION` after a one-shot `SERIALIZABLE` runs at `@@session.transaction_isolation` (`events_transactions_current`); `@@session_track_state_change` is 1 after it was set OFF; and `LAST_INSERT_ID()` is 0 after an insert into an `AUTO_INCREMENT` table. A case that survives goes up the ruling ladder before Task 11.
````

## A11 — Task 10
Reason: The brief must name the ruled outcomes the probe now asserts in place of the spec's original assumptions.
Cost if wrong: One sentence.
### Old
````text
Each test except `Caller_start_transaction_inside_driver_transaction` asserts the outcome the spec assumes; all fail today because `ResetProbe` does not exist.
````
### New
````text
Each test except `Caller_start_transaction_inside_driver_transaction` asserts the outcome the spec assumes or, where the probe found otherwise, the outcome ruled in `.dforge/sdd/2026-12-09-data-mysql-driver/rulings-blocked-plan-10-report.md`: the four untracked caller changes, the per-rent reset clearing them, `UNLOCK INSTANCE` ending in 1227 for an account without `BACKUP_ADMIN`, and the state-change entry's data being the raw byte `1`. All fail today because `ResetProbe` does not exist.
````

## A12 — Task 11
Reason: The seam is renamed for the fallback's per-rent reset (Item 1, A1).
Cost if wrong: Two renamed references.
### Old
````text
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (the `PrependCleanResetForTest` seam of C-3)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlCommand.cs`
- Create: `tests/Darkraise.Tests/Benchmarks/MySqlDriverRowsTests.cs` (the shape of `PostgresDriverRowsTests.cs`)
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`

**Interfaces:**
- Consumes: Task 9's driver, C-10
- Produces: C-10, the `PrependCleanResetForTest` seam (C-3)
````
### New
````text
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (the `PrependResetForTest` seam of C-3)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlCommand.cs`
- Create: `tests/Darkraise.Tests/Benchmarks/MySqlDriverRowsTests.cs` (the shape of `PostgresDriverRowsTests.cs`)
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`

**Interfaces:**
- Consumes: Task 9's driver, C-10
- Produces: C-10, the `PrependResetForTest` seam (C-3)
````

## A13 — Task 11
Reason: Under the fallback the measured rent is the per-rent reset plus a cold prepare, and `UNLOCK INSTANCE` is out (Items 1 and 2).
Cost if wrong: One unit row rewritten.
### Old
````text
- `PreparedStatementTests::Prepended_reset_leads_each_write` (unit, `WriteObserver`): with `PrependCleanResetForTest=true` a warm execute's one write is four `COM_QUERY` packets (`UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT`) then the `COM_STMT_EXECUTE`, and the command's result is the execute's; fails today because the seam does not exist.
````
### New
````text
- `PreparedStatementTests::Prepended_reset_leads_each_write` (unit, `WriteObserver`): with `PrependResetForTest=true`, a command executed for the second time on a connection is still prepared cold. Its first write is `COM_RESET_CONNECTION`, the session setup's packets, `COM_INIT_DB` with the options' database, `SET ROLE DEFAULT` (no `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()` or `UNLOCK INSTANCE`) and the `COM_STMT_PREPARE`; its second write is the `COM_STMT_EXECUTE`; the command's result is the execute's. Fails today because the seam does not exist.
````

## A14 — Task 11
Reason: The 2x reading and the owner report now concern the fallback's per-rent reset (spec §3.5: "reported to the owner with the measured `bykey` ratio").
Cost if wrong: The measurement is labelled differently.
### Old
````text
2. The `PrependCleanResetForTest` seam (C-3) in `MySqlCommand`. `Darkraise.Benchmarks` cannot see internals, so the measurement has two parts. (a) `python3 tools/benchmarks/run.py` with the `bykey` and `list` row ids against `mysql-8.4` gives each row's ratio against the reference, `MySql.Data` with no `Prepare` and no reset on rent. (b) A scratch, uncommitted xUnit test in `tests/Darkraise.Tests` (which sees internals), run in Release, times 10,000 warm `bykey` executes on one connection with and without the seam; the reset factor is the time with ÷ the time without. The reading the 2x stop applies to is (a)'s ratio × (b)'s factor; record the commands, both parts and the product in the task notes (Riskiest assumption, second part).
3. A ratio above 2x stops the plan for a ruling (auto run: the ladder).
````
### New
````text
2. The `PrependResetForTest` seam (C-3) in `MySqlCommand`. `Darkraise.Benchmarks` cannot see internals, so the measurement has two parts. (a) `python3 tools/benchmarks/run.py` with the `bykey` and `list` row ids against `mysql-8.4` gives each row's ratio against the reference, `MySql.Data` with no `Prepare` and no reset on rent. (b) A scratch, uncommitted xUnit test in `tests/Darkraise.Tests` (which sees internals), run in Release, times 10,000 `bykey` executes on one connection with the seam (each one the per-rent reset, a cold prepare and the execute: spec §3.5's fallback) and without it (warm executes); the reset factor is the time with ÷ the time without. The reading the 2x stop applies to is (a)'s ratio × (b)'s factor. Record the commands, both parts and the product in the task notes (Riskiest assumption, second part) as "fallback bykey ratio", the figure spec §3.5 reports to the owner (Task 24).
3. A ratio above 2x stops the plan for a ruling (auto run: the ladder).
````

## A15 — Task 21
Reason: Under the fallback no `DO 0` is needed, and the seam's name changed (A1).
Cost if wrong: The Files list is out of date.
### Old
````text
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (delete `PrependCleanResetForTest`)
- Modify: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs` (delete `Prepended_reset_leads_each_write`)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlPoolDriver.cs`, `MySqlCommand.cs` (`DO 0` behind prepares and closes when Task 10 found the mark)
````
### New
````text
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (delete `PrependResetForTest`)
- Modify: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs` (delete `Prepended_reset_leads_each_write`)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlPoolDriver.cs`, `MySqlCommand.cs` (the per-rent reset pipelined with the next command)
````

## A16 — Task 21
Reason: Spec §3.5's fallback (Item 1) replaces the dirty rule and the clean reset; the four untracked cases and the backup lock need next-renter tests; A19's one-round-trip clauses and A20's `LAST_INSERT_ID()` clause cannot hold under the fallback.
Cost if wrong: Task 21's tests are rewritten back to clean/dirty if the owner reverses the fallback.
### Old
````text
- `ResetTests::Dirty_rule` (unit, scripted, theory): a caller OK with `SESSION_TRACK_STATE_CHANGE` "1" → dirty; a `SESSION_TRACK_SCHEMA` entry → dirty; a caller ERR → dirty; the status flag `SERVER_SESSION_STATE_CHANGED` alone, or entries on the driver's own answers → clean.
- `ResetTests::Reset_writes` (unit, `WriteObserver`): a clean reset is `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT` (or `SET ROLE ALL` when the cached value is 1) leading the next command's write; a dirty reset is `COM_RESET_CONNECTION`, the session setup, `COM_INIT_DB <database>`, the role statement and `UNLOCK INSTANCE`, and empties the cache; with no options database a tracked schema change closes the connection at return with its reason logged; `ConnectionReset=false` writes neither; an ERR in the reset prefix fails the command with `DatabaseConnectionException`, `OutcomeUnknown` true; the C-11 counter records `clean` and `full`; a dirty reset logs exactly one debug line naming the statement index and the tracker entry (or the ERR number) that made the session dirty.
- Behaviour `Resetting.Next_renter_sees_defaults` (integration, both servers, globals restored in `finally`): the A19 cases: session variable, user variable, temporary table, `USE`, `GET_LOCK`, `LOCK TABLES`, `SET ROLE darkraise_extra`, a procedure that sets `@v`, creates a temporary table and signals; with `activate_all_roles_on_login` on, reused and fresh connections have the same roles; with the global character sets `latin1`, a non-ASCII string round-trips after a dirty reset; a set role followed by a failed statement leaves only default roles; the backup-lock outcome Task 10 settled; an open `XA START` closes the connection at return and the next renter succeeds (A19).
- Behaviour `Resetting.Warm_rents_stay_one_round_trip` (integration): after cached DML, after a committed driver transaction, after a wrapped batch, after cold prepares, and on the second rent after a dirty one, the next cached execute is one write with no `COM_RESET_CONNECTION` and no `COM_STMT_PREPARE` (A19 last clauses).
- Behaviour `Resetting.Documented_carry_over` (integration): an idle connection holding `GET_LOCK('a', 0)` holds it until its next use, then it is free; after a clean reset `LAST_INSERT_ID()` returns the previous session's value (A20); with global `autocommit=0`, a lone `INSERT` on the rent after a dirty reset is visible from another session (A41 last clause).
````
### New
````text
- `ResetTests::Reset_rule` (unit, scripted, theory): a connection that ran any caller statement since its last reset (an OK with or without session-state entries, or an ERR) gets the reset pipelined with its next command; one returned having run nothing since its last reset gets none and keeps its statement cache; with no options database, a caller OK carrying a `SESSION_TRACK_SCHEMA` entry closes the connection at return with its reason logged. A scripted state-change entry carries the raw byte `0x31`.
- `ResetTests::Reset_writes` (unit, `WriteObserver`): the reset is `COM_RESET_CONNECTION`, the session setup, `COM_INIT_DB <database>` (none without an options database) and `SET ROLE DEFAULT` (or `SET ROLE ALL` when the cached value is 1), leading the next command's write, with no `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()` or `UNLOCK INSTANCE`. It empties the statement cache, so that command's statement is prepared in the same write and executed in the next. `ConnectionReset=false` writes none; an ERR in the reset prefix fails the command with `DatabaseConnectionException`, `OutcomeUnknown` true; the C-11 counter records `full` for every reset and never `clean`; each reset logs exactly one debug line naming its reason (spec §3.5's per-rent fallback) and, where one was seen, the statement index and tracker entry or ERR number.
- Behaviour `Resetting.Next_renter_sees_defaults` (integration, both servers, globals restored in `finally`): the A19 cases: session variable, user variable, temporary table, `USE`, `GET_LOCK`, `LOCK TABLES`, `SET ROLE darkraise_extra`, a procedure that sets `@v`, creates a temporary table and signals; with `activate_all_roles_on_login` on, reused and fresh connections have the same roles; with the global character sets `latin1`, a non-ASCII string round-trips after a reset; a set role followed by a failed statement leaves only default roles; an open `XA START` closes the connection at return and the next renter succeeds (A19). The four untracked cases of Task 10's ruling, each on its own rent: after `SELECT @v := 1` the next renter's `@v` is NULL; after `HANDLER <regular table> OPEN` the next renter's `HANDLER <table> READ FIRST` ends in a server error (1109); after a one-shot `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` the next renter's driver transaction at the default level reads the server default from `events_transactions_current`; after `SET SESSION session_track_state_change=OFF` then `SET @v=1` the next renter reads `@@session_track_state_change` 1 and `@v` NULL. A `LOCK INSTANCE FOR BACKUP` (admin) left on a returned connection is held while it idles (another session's DDL with `lock_wait_timeout=1` ends in 1205) and is free after the next rent's first command.
- Behaviour `Resetting.Rent_costs` (integration): after a session that ran any statement, the next rent's first write leads with `COM_RESET_CONNECTION` and carries a `COM_STMT_PREPARE` for a statement the previous rent had cached (the cache lives one rent), and its command takes two round trips; a connection returned having run nothing since its last reset is rented with no `COM_RESET_CONNECTION`, and a statement it cached before is executed in one write with no `COM_STMT_PREPARE`. This replaces A19's one-round-trip clauses under spec §3.5's fallback, reported to the owner in Task 24.
- Behaviour `Resetting.Documented_carry_over` (integration): an idle connection holding `GET_LOCK('a', 0)` holds it until its next use, then it is free; after a session that inserted into an `AUTO_INCREMENT` table, the next rent's `LAST_INSERT_ID()` is 0, the value Task 10's probe recorded after `COM_RESET_CONNECTION` (A20's clean-reset clause cannot arise under the fallback); with global `autocommit=0`, a lone `INSERT` on the rent after a reset is visible from another session (A41 last clause).
````

## A17 — Task 21
Reason: The implementation steps follow the fallback, drop `UNLOCK INSTANCE` (Item 2), and delete the renamed seam.
Cost if wrong: The steps contradict Step 1.
### Old
````text
1. `SessionReset` per spec §3.5: the dirty rule over caller answers only; clean and dirty resets pipelined with the next command; the role statement by the cached `activate_all_roles_on_login`; `COM_INIT_DB` only with an options database; reasons logged at debug once per reset; C-11's `kind` tag.
2. `DO 0` behind prepares and closes when Task 10 found their mark; a `COM_STMT_CLOSE` never trails a caller statement in a write.
3. Apply Task 10's rulings (fallbacks) where they changed §3.5.
4. Delete Task 11's `PrependCleanResetForTest` seam and its unit row `Prepended_reset_leads_each_write`; `ResetTests::Reset_writes` covers the real reset's write.
````
### New
````text
1. `SessionReset` per spec §3.5's fallback (ruled for Task 10, Item 1): every connection that ran anything since its last reset gets, pipelined with its next command, `COM_RESET_CONNECTION`, the session setup of §3.2, `COM_INIT_DB` only with an options database, and the role statement by the cached `activate_all_roles_on_login`. No clean reset and no `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()` or `UNLOCK INSTANCE`: `COM_RESET_CONNECTION` releases table, `GET_LOCK` and backup locks, and `UNLOCK INSTANCE` needs `BACKUP_ADMIN`. The statement cache is emptied (`PreparedStatements.Clear()`). With no options database, a schema entry on a caller answer closes the connection at return. The reason is logged at debug once per reset, and C-11's `kind` is `full`.
2. No `DO 0` (a driver statement's mark no longer decides anything); a `COM_STMT_CLOSE` never trails a caller statement in a write.
3. The rulings of `.dforge/sdd/2026-12-09-data-mysql-driver/rulings-blocked-plan-10-report.md` are applied above.
4. Delete Task 11's `PrependResetForTest` seam and its unit row `Prepended_reset_leads_each_write`; `ResetTests::Reset_writes` covers the real reset's write.
````

## A18 — Task 24
Reason: Spec §3.5 and §Riskiest assumption require the fallback to be reported to the owner with the measured `bykey` ratio.
Cost if wrong: One register note.
### Old
````text
3. Registers: benchmark-rows row 10 note; this epic's rows set by the finish flow.
````
### New
````text
3. Registers: benchmark-rows row 10 note; this epic's rows set by the finish flow. The owner report of spec §3.5's fallback goes into this epic's register notes and the end-of-epic summary: the four untracked caller changes (`SELECT @v := 1`, `HANDLER … OPEN`, the one-shot `SET TRANSACTION ISOLATION LEVEL`, `session_track_state_change=OFF`), the reset on every next use with a one-rent statement cache, Task 11's fallback `bykey` ratio and the A29 bench result, and A19's one-round-trip clauses and A20's `LAST_INSERT_ID()` clause replaced by `Resetting.Rent_costs` and `Resetting.Documented_carry_over`.
````

## A19 — Task 10
Reason: `UNLOCK INSTANCE` ends in 1227 for the probe's default account (Item 2), so it is not among the driver statements probed.
Cost if wrong: One statement fewer in the probe.
### Old
````text
- `ResetProbe.Driver_statements_leave_no_mark`: after each of a cold `COM_STMT_PREPARE` + first `COM_STMT_EXECUTE` + `COM_STMT_CLOSE`; `SET autocommit=0`/`START TRANSACTION`/`COMMIT`/`SET autocommit=1`; `ROLLBACK`; `COM_SET_OPTION` on then off; the session setup's `SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci` and `SET SESSION` write; and the clean reset's four statements (`UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT`), the next caller `DO 1`'s OK packet holds no `SESSION_TRACK_STATE_CHANGE` entry, or one that a pipelined `DO 0` absorbs.
````
### New
````text
- `ResetProbe.Driver_statements_leave_no_mark`: after each of a cold `COM_STMT_PREPARE` + first `COM_STMT_EXECUTE` + `COM_STMT_CLOSE`; `SET autocommit=0`/`START TRANSACTION`/`COMMIT`/`SET autocommit=1`; `ROLLBACK`; `COM_SET_OPTION` on then off; the session setup's `SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci` and `SET SESSION` write; and `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `SET ROLE DEFAULT` (no `UNLOCK INSTANCE`, which ends in 1227 for this account), the next caller `DO 1`'s OK packet holds no `SESSION_TRACK_STATE_CHANGE` entry (data compared as the raw byte `1`), or one that a pipelined `DO 0` absorbs.
````

## A20 — Task 10
Reason: The precondition asserts the outcome §3.5 states for an account without the privilege (Item 2).
Cost if wrong: One assertion inverted.
### Old
````text
- `ResetProbe.Preconditions`: the admin login can set `activate_all_roles_on_login`, `autocommit`, `init_connect` and the character-set globals; `LOCK INSTANCE FOR BACKUP` succeeds for `admin`; `UNLOCK INSTANCE` succeeds for `darkraise_sha2_plain` over `None` (an account without `BACKUP_ADMIN`); the performance schema's `transaction` instrument and `events_transactions_current` consumer are on and `PS_CURRENT_THREAD_ID()` finds the session's row. (That `Caching_sha2_password_rsa_public_key` is readable over TLS is checked by Task 13, which reads it.)
````
### New
````text
- `ResetProbe.Preconditions`: the admin login can set `activate_all_roles_on_login`, `autocommit`, `init_connect` and the character-set globals; `LOCK INSTANCE FOR BACKUP` and `UNLOCK INSTANCE` succeed for `admin`; `UNLOCK INSTANCE` ends in 1227 for `darkraise_sha2_plain` over `None` (an account without `BACKUP_ADMIN`: spec §3.5's stated outcome, so `UNLOCK INSTANCE` leaves both resets); the performance schema's `transaction` instrument and `events_transactions_current` consumer are on and `PS_CURRENT_THREAD_ID()` finds the session's row. (That `Caching_sha2_password_rsa_public_key` is readable over TLS is checked by Task 13, which reads it.)
````

## A21 — Task 18
Reason: The probe found a tracker signal for a caller's `START TRANSACTION`/`BEGIN` after a read or a write (Item 4b), so Task 18 must test it.
Cost if wrong: One unit row.
### Old
````text
- `TransactionTests::Lost_states` (unit, scripted, theory): 1213 → rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false; 1205 with cached `innodb_rollback_on_timeout=1` → the same; OK without `SERVER_STATUS_IN_TRANS` after a successful statement → ended by the caller, `InvalidOperationException` names index 0, `CommitAsync` `OutcomeUnknown` true; ERR 1050 then an OK whose tracker shows an implicit transaction → ended, outcome unknown; a caller DDL followed in one batch by `INSERT`s → stays "ended by the caller"; an ERR 1206 followed by an OK without `SERVER_STATUS_IN_TRANS` → ended, outcome unknown (1206 is not on the server-rollback list); each refuses commands until `RollbackAsync`.
````
### New
````text
- `TransactionTests::Lost_states` (unit, scripted, theory): 1213 → rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false; 1205 with cached `innodb_rollback_on_timeout=1` → the same; OK without `SERVER_STATUS_IN_TRANS` after a successful statement → ended by the caller, `InvalidOperationException` names index 0, `CommitAsync` `OutcomeUnknown` true; ERR 1050 then an OK whose tracker shows an implicit transaction → ended, outcome unknown; a caller DDL followed in one batch by `INSERT`s → stays "ended by the caller"; an ERR 1206 followed by an OK without `SERVER_STATUS_IN_TRANS` → ended, outcome unknown (1206 is not on the server-rollback list); an OK with `SERVER_STATUS_IN_TRANS` (status 0x4001) whose transaction-state entry is `T_______`, after an earlier answer of the same driver transaction showed `T___W___` → ended by the caller at that statement's index, `CommitAsync` `OutcomeUnknown` true; the same `T_______` with no earlier entry other than `T_______` → no state, the transaction continues; each lost state refuses commands until `RollbackAsync`.
````

## A22 — Task 18
Reason: The partial signal of Item 4b needs a real-server check on both versions.
Cost if wrong: One more clause in a behaviour test that already exists.
### Old
````text
- Behaviour `Transactions.Deadlock_and_lost` (integration): a real deadlock inside a driver transaction used as `SaveExecutor.RunInTransactionAsync` uses one commits no row of its batch, refuses commands, `CommitAsync` throws saying rolled back, `@@autocommit` is 1 after `RollbackAsync` (A12); a caller's `ALTER TABLE` ends the transaction (A43 first clause); `CREATE TABLE` of an existing table between two `INSERT`s makes `CommitAsync` throw with `OutcomeUnknown` true and the first row visible from another session (A43).
````
### New
````text
- Behaviour `Transactions.Deadlock_and_lost` (integration): a real deadlock inside a driver transaction used as `SaveExecutor.RunInTransactionAsync` uses one commits no row of its batch, refuses commands, `CommitAsync` throws saying rolled back, `@@autocommit` is 1 after `RollbackAsync` (A12); a caller's `ALTER TABLE` ends the transaction (A43 first clause); `CREATE TABLE` of an existing table between two `INSERT`s makes `CommitAsync` throw with `OutcomeUnknown` true and the first row visible from another session (A43); a caller's `BEGIN` after an `INSERT` inside a driver transaction ends it: the next command throws `InvalidOperationException` naming the `BEGIN`'s index, and `CommitAsync` throws with `OutcomeUnknown` true.
````

## A23 — Task 18
Reason: Task 10 recorded a partial signal; the step must say exactly how to use it (Item 4b).
Cost if wrong: The implementer reads the conditional step one way or the other.
### Old
````text
3. When Task 10 recorded a signal for a caller's `START TRANSACTION` or `BEGIN`, it classifies as "ended by the caller"; otherwise nothing is added.
````
### New
````text
3. Task 10 found a partial signal for a caller's `START TRANSACTION` or `BEGIN`. Keep the last transaction-state string seen on any answer since the driver's `START TRANSACTION`, the driver's own answers included. A caller statement's OK whose transaction-state entry is exactly `T_______`, after a kept string with any character other than `_` past the first, is "ended by the caller" at that statement's index. That covers `START TRANSACTION`, `BEGIN` and `COMMIT AND CHAIN` after a read or a write. With no earlier read or write nothing is detected, and Task 24's README names that case.
````

## A24 — Task 24
Reason: The README must state the outcomes of Items 1, 2 and 4: the per-rent reset, the backup lock, and a caller's `START TRANSACTION` inside a driver transaction.
Cost if wrong: The README is out of step with the driver.
### Old
````text
1. README MySQL driver section: sample, limits table, keywords and the refused MySqlConnector keywords, TLS (`Required` validates; MySqlConnector's does not), `DateTimeOffset` in `DATETIME`, the `FLOAT` text reading, the differences from PostgreSQL of spec §3.4 to §3.6 (statements after a failure, the wrap's locks, DDL commits, `LAST_INSERT_ID()`, `GET_LOCK`/`LOCK TABLES` carry-over, XA, direct connection, sizing `Max Auto Prepare` against `max_prepared_stmt_count`), and what an unsupported caller `START TRANSACTION` does if Task 10 found no signal.
````
### New
````text
1. README MySQL driver section: sample, limits table, keywords and the refused MySqlConnector keywords, TLS (`Required` validates; MySqlConnector's does not), `DateTimeOffset` in `DATETIME`, the `FLOAT` text reading, the differences from PostgreSQL of spec §3.4 to §3.6 (statements after a failure, the wrap's locks, DDL commits, XA, direct connection, sizing `Max Auto Prepare` against `max_prepared_stmt_count`). The reset: a connection that ran anything is reset with `COM_RESET_CONNECTION` on its next use, because the server does not report four session changes (`SELECT @v := 1`, `HANDLER … OPEN`, the one-shot `SET TRANSACTION ISOLATION LEVEL`, `session_track_state_change=OFF`); prepared statements therefore last one rent, and `LAST_INSERT_ID()` does not carry over to the next renter. Carry-over: `GET_LOCK`, `LOCK TABLES` and `LOCK INSTANCE FOR BACKUP` stay held by an idle connection until its next use, so release a backup lock before returning the connection. With no options database, a renter that turns `session_track_schema` off and then changes the database leaves that database selected for the next renter. A caller's `START TRANSACTION`, `BEGIN` or `COMMIT AND CHAIN` inside a driver transaction ends it ("ended by the caller") once the transaction has read or written; as its first statement it silently replaces the driver's transaction with one at the session's default isolation level, which is unsupported.
````

## A25 — Task 11
Reason: The rows decode five column types that Task 8 left throwing, so Task 11 now changes the codecs and the reader.
Cost if wrong: Two redundant Files lines.
### Old
````text
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`
````
### New
````text
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/Types/BinaryCodecs.cs`, `src/Darkraise/Data/Drivers/MySql/MySqlRowReader.cs` (the five binary read decoders the bench columns need, ahead of Task 14)
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ReaderTests.cs`
````

## A26 — Task 11
Reason: The early decoders need a unit row, so the code is not left untested until Task 14.
Cost if wrong: One unit row that Task 14's `CodecTests` would cover anyway.
### Old
````text
- `PreparedStatementTests::Prepended_reset_leads_each_write` (unit, `WriteObserver`): with `PrependResetForTest=true`, a command executed for the second time on a connection is still prepared cold. Its first write is `COM_RESET_CONNECTION`, the session setup's packets, `COM_INIT_DB` with the options' database, `SET ROLE DEFAULT` (no `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()` or `UNLOCK INSTANCE`) and the `COM_STMT_PREPARE`; its second write is the `COM_STMT_EXECUTE`; the command's result is the execute's. Fails today because the seam does not exist.
````
### New
````text
- `PreparedStatementTests::Prepended_reset_leads_each_write` (unit, `WriteObserver`): with `PrependResetForTest=true`, a command executed for the second time on a connection is still prepared cold. Its first write is `COM_RESET_CONNECTION`, the session setup's packets, `COM_INIT_DB` with the options' database, `SET ROLE DEFAULT` (no `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()` or `UNLOCK INSTANCE`) and the `COM_STMT_PREPARE`; its second write is the `COM_STMT_EXECUTE`; the command's result is the execute's. Fails today because the seam does not exist.
- `ReaderTests::Decodes_the_bench_columns_in_binary` (unit, `MySqlScriptedStream`, column definitions `TINYINT(1)`, `DECIMAL(18,2)`, `DOUBLE`, `DATETIME(6)`, `CHAR(36)` with a non-binary collation, and 1,000 identical binary rows holding 1, `1234.50`, 0.25, `2026-12-09 10:11:12.345678` and a `D`-form GUID): `GetBoolean(0)`, `GetDecimal(1)`, `GetDouble(2)`, `GetDateTime(3)` (`Kind` `Unspecified`) and `GetGuid(4)` return those values; the allocation difference across rows 2 to 1,000 with the five getters is exactly 0; a `DATETIME` value of 5 bytes throws `DatabaseProtocolException`. Fails today because the getters throw `NotSupportedException`.
````

## A27 — Task 11
Reason: Step 3 must say which decoders are added early and where their scope ends, so they do not overlap Task 14.
Cost if wrong: The implementer writes slightly more or less than Task 14 later replaces.
### Old
````text
1. `MySqlDriverRows` mirroring `PostgresDriverRows` (C-10): each unit on a newly opened connection; `bykey` one parameterized `SELECT` by key, `list` the list query, `insert` one `INSERT` of the batch's rows; `SslMode=None`, `AllowPublicKeyRetrieval=true`, as `tools/benchmarks/efcore/BenchContext.cs` connects.
````
### New
````text
1. `MySqlDriverRows` mirroring `PostgresDriverRows` (C-10): each unit on a newly opened connection; `bykey` one parameterized `SELECT` by key, `list` the list query, `insert` one `INSERT` of the batch's rows; `SslMode=None`, `AllowPublicKeyRetrieval=true`, as `tools/benchmarks/efcore/BenchContext.cs` connects. The rows read the reference's eleven columns with their getters, so ahead of Task 14 `BinaryCodecs` gets five read decoders, reached from `MySqlRowReader`'s getters for these server types only: `GetBoolean` on `TINYINT` (non-zero is true), `GetDecimal` on `NEWDECIMAL` (its ASCII digits parsed with `Utf8Parser`), `GetDouble` on `DOUBLE` (8 bytes little-endian), `GetDateTime` on `DATETIME` (the 0-, 4-, 7- or 11-byte binary forms, `Kind` `Unspecified`) and `GetGuid` on a 36-byte `CHAR` (the `D` form through `Utf8Parser`). Each decoder allocates nothing and checks the length before reading. A length the type does not allow throws `DatabaseProtocolException`; text that does not parse as the getter's type throws `InvalidCastException` naming the column and server type, never the value. Other server types for these getters, the text protocol and every parameter kind other than Int32, Int64 and String keep Task 8's `NotSupportedException` until Task 14, so `data.mysql.driver.insert` is registered but first runs after Task 14 (Task 24's dispatch).
````

## A28 — Task 11
Reason: Step 4's run must include the new reader row.
Cost if wrong: The new row runs only in the next full suite.
### Old
````text
Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDriverRowsTests|FullyQualifiedName~Prepended_reset_leads_each_write" --timeout 900`
Expected: PASS; the measurement recorded
````
### New
````text
Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDriverRowsTests|FullyQualifiedName~Prepended_reset_leads_each_write|FullyQualifiedName~Data.Drivers.MySql.ReaderTests" --timeout 900`
Expected: PASS; the measurement recorded
````

## A29 — Task 14
Reason: Task 14 must take over Task 11's five decoders rather than write them a second time, and the insert row starts running here.
Cost if wrong: One sentence.
### Old
````text
1. The table of spec §3.6 in `BinaryCodecs` and `TextCodecs`: write types, read types, range checks, the `Decimal` trailing-zero rule, `Guid` by value, `DateTime` `Unspecified` on read, `DateTimeOffset` as the UTC wall clock, sub-microsecond truncation; every decoder checks the length before reading.
````
### New
````text
1. The table of spec §3.6 in `BinaryCodecs` and `TextCodecs`: write types, read types, range checks, the `Decimal` trailing-zero rule, `Guid` by value, `DateTime` `Unspecified` on read, `DateTimeOffset` as the UTC wall clock, sub-microsecond truncation; every decoder checks the length before reading. Task 11's five binary read decoders (`TINYINT` as Boolean, `NEWDECIMAL` as Decimal, `DOUBLE` as Double, `DATETIME` as DateTime, `CHAR(36)` as Guid) are kept and brought under these rules, not written again. From this task on, `data.mysql.driver.insert` binds its Boolean, Decimal, Double, DateTime and Guid parameters.
````

## A30 — Task 21
Reason: Spec A14's next-rent clause is checked only on a new unpooled connection (Task 18), so the pooled case needs a row once the pool exists.
Cost if wrong: One redundant clause in an existing behaviour row.
### Old
````text
- Behaviour `Resetting.Next_renter_sees_defaults` (integration, both servers, globals restored in `finally`): the A19 cases: session variable, user variable, temporary table, `USE`, `GET_LOCK`, `LOCK TABLES`, `SET ROLE darkraise_extra`, a procedure that sets `@v`, creates a temporary table and signals; with `activate_all_roles_on_login` on, reused and fresh connections have the same roles; with the global character sets `latin1`, a non-ASCII string round-trips after a reset; a set role followed by a failed statement leaves only default roles; an open `XA START` closes the connection at return and the next renter succeeds (A19). The four untracked cases of Task 10's ruling, each on its own rent: after `SELECT @v := 1` the next renter's `@v` is NULL; after `HANDLER <regular table> OPEN` the next renter's `HANDLER <table> READ FIRST` ends in a server error (1109); after a one-shot `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` the next renter's driver transaction at the default level reads the server default from `events_transactions_current`; after `SET SESSION session_track_state_change=OFF` then `SET @v=1` the next renter reads `@@session_track_state_change` 1 and `@v` NULL. A `LOCK INSTANCE FOR BACKUP` (admin) left on a returned connection is held while it idles (another session's DDL with `lock_wait_timeout=1` ends in 1205) and is free after the next rent's first command.
````
### New
````text
- Behaviour `Resetting.Next_renter_sees_defaults` (integration, both servers, globals restored in `finally`): the A19 cases: session variable, user variable, temporary table, `USE`, `GET_LOCK`, `LOCK TABLES`, `SET ROLE darkraise_extra`, a procedure that sets `@v`, creates a temporary table and signals; with `activate_all_roles_on_login` on, reused and fresh connections have the same roles; with the global character sets `latin1`, a non-ASCII string round-trips after a reset; a set role followed by a failed statement leaves only default roles; an open `XA START` closes the connection at return and the next renter succeeds (A19). The four untracked cases of Task 10's ruling, each on its own rent: after `SELECT @v := 1` the next renter's `@v` is NULL; after `HANDLER <regular table> OPEN` the next renter's `HANDLER <table> READ FIRST` ends in a server error (1109); after a one-shot `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE` the next renter's driver transaction at the default level reads the server default from `events_transactions_current`; after `SET SESSION session_track_state_change=OFF` then `SET @v=1` the next renter reads `@@session_track_state_change` 1 and `@v` NULL. A `LOCK INSTANCE FOR BACKUP` (admin) left on a returned connection is held while it idles (another session's DDL with `lock_wait_timeout=1` ends in 1205) and is free after the next rent's first command.
- A14's next-rent clause, pooled (in `Resetting.Next_renter_sees_defaults`): with `Pooling=true`, `MaximumPoolSize=1` and `ConnectionReset=false` (so the one-shot isolation statement is what is checked, not the reset), for each isolation level of §3.4 a driver transaction that ran one statement is committed on one rent and, separately, rolled back on another; on the next rent `CONNECTION_ID()` equals the previous rent's (the same session) and `@@session.transaction_isolation` equals the server default read once on a fresh connection.
````
