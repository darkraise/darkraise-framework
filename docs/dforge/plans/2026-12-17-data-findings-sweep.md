# Data findings sweep

**Asked:** 1. Timing-dependent tests and test memory 2. Credentials left in buffers 3. Defects 4. Test and tool gaps 5. Every row carried to phase 3 is fixed, or closed with its evidence — phase 3 of `docs/dforge/plans/2026-12-17-data-programme.md`
**Panel:** requirements, design, feasibility, verification, risk (judge-fable); judge judge-opus; 13 confirmed and fixed (2 of them in part), 0 refuted
**Approved:** 2026-12-17, decisions 1-6 as recommended

## What reading the code found (2026-12-17, at ba27c5ccb)

Every row was checked against the code; `2026-12-17-data-findings-sweep.rows.md` holds the verdict, evidence and proposed fix of each. The carried rows split into 220 findings, 11 of them new: this plan fixes 100 and closes 120. A row closes because the code already fixed it, because it was never true, or because its fix costs more than it returns.

The findings that matter, each reproduced on a real server with the public API (probe output of 2026-12-17):

| Finding | What happens | Grade |
|---|---|---|
| new 1 | On an entity the context already tracks: `child.Parent = null; db.Update(child); SaveChangesAsync()` puts the parent back and leaves the old key in the row, with no error. The same after `Children.Remove(child)`, and with `Entry(child).State = Modified`; on an `Added` child a changed `ParentId` is overwritten by the old parent's | High |
| verify MySQL double write, new 7 | With `EnableRetryOnFailure`, a raw `CALL` is sent again although part of it was committed: two rows for one call. On MySQL for any procedure of several writes that then deadlocks, through `ExecuteSqlAsync` and `SqlQuery`; on MySQL and PostgreSQL for one that runs its own `COMMIT` first | High |
| new 5 | SQL Server only: a command kept after its connection was disposed still runs, inside the next renter's transaction. The other two drivers refuse it | Medium |
| relations 39 | `Entry(e).State = Unchanged` after an edit discards nothing: a changed navigation is still saved, a changed value stays in memory as if it were the row's | Medium |
| new 2, relations 29 | A deleted entity stays in its principal's collection after the save, or comes back into it before; a removed `Added` one stays too | Medium |
| new 3 | `Update` of a disconnected graph silently writes no row for a new many-to-many link | Medium |
| verify SqlDialect.cs:1756 | SQL Server only: `flag ? x.Seen.Date : x.At`, paged, returns `At` at midnight; with a captured UTC value it is refused | Medium |
| new 6 | A procedure that fails after its first result set returns its rows and no error: on MySQL always, on SQL Server when a second result set had started | Medium |

On timing: eleven local runs of the data acceptance tests, between half a CPU and eight, failed three times on `a14` (two of them at eight CPUs) and once on `a3`. The other named tests did not fail; they are judged by reading: each has a short bound whose expiry proves nothing.

On memory: with two PostgreSQL versions and MySQL announced, the data tests of `Darkraise.Tests` peak at 0.85 GB and those of `Darkraise.Acceptance.Tests` at 1.36 GB (Release). The 5 to 5.9 GB of mysql-provider 29 no longer holds, so the row closes.

EF Core's side of each change-tracking finding was read in its `release/10.0` source, not run.

## Design decisions

- D1 **Change tracking follows EF Core.** A state change of an entity the context already tracks (`Update`, `Attach`, `Add`, `Entry(e).State`), an `Added` one included, copies no key from a principal, runs no navigation fix-up and refiles no foreign key. A pending change so stays visible to the next detection, which applies it. Only an entry that is new, or that newly enters the key index, is connected; connecting can throw, so the restore stays for that one case (relations 32) and gets its test. The risk is code that relied on the second fix-up: join rows re-attached by `CollectionChanged`, an `Added` entry whose key was assigned between two calls, and an entry that waits for a principal's key. Phase 2 tests these first.
- D2 **Deleted entities leave the graph.** A deleted dependent is not connected again (relations 29). A saved delete, and the detaching of an `Added` entity, take it out of its principal's navigation and out of both ends of a join, and clear its dependents' references to it, as EF Core does. `ReloadAsync` of a vanished row takes the same path.
- D3 **Outside a user transaction, a raw `CALL` is never retried once it was sent.** The provider cannot know what a procedure committed, and neither a transaction of the driver nor the error code tells. On PostgreSQL and MySQL, a raw text whose first word after white space and comments is `CALL`, with or without holes, through `ExecuteSql…`, `SqlQuery` or `FromSql`: its failure carries `OutcomeUnknown` and is not transient, and MySQL's own re-run after 1615 is skipped. The driver sets both, for a script too, so the exception keeps its type and error number. Nothing else about the call changes: no new transaction and no new round trip. `RawTextMayCommitInParts` becomes two dialect questions, because SQL Server keeps its driver transaction for `ExecuteSqlAsync`. Two constraints, which the README states: a `CALL` that is not the first word of a text without holes is not recognised; and inside an application's own transaction on MySQL, a procedure that runs `COMMIT` commits that transaction too, which a later deadlock hides, so a retrying strategy repeats the delegate. Procedures that commit by themselves belong outside both.
- D4 **Late failures surface.** An uncomposed raw query reads the results after the first before it returns, on every provider, so their error is thrown. A stream does so at its end.
- D5 **One way to erase credentials.** In all three drivers the writer reserves the whole message before its first secret byte, the send is in a `try`, and `Erase()` in its `finally`; an array the driver made from a password is zeroed. This covers LOGIN7, SSPI answers, MySQL's cleartext, scramble and handshake answers, and PostgreSQL's password arrays.
- D6 **Bounds in tests.** A wait ends on the event it waits for. A bound that must not expire is 20 s or more; one that must expire starts late enough to outlast a starved host (3 s or more when something has to arrive first). A wall-clock bound used as proof is raised only where the path it excludes takes at least twice as long. An expected refusal has no elapsed-time check at all. No test moves to `Category=Timing`, because CI does not run that category.
- D7 **One fuzz bill.** Every driver and fuzz-target source change lands before the branch nightly, which re-runs all campaigns once. The seeds of the `data-` targets, and only theirs, are passed to the campaigns before that (sqlserver 39); imaging's `avif-encode` is left to its programme.
- D8 **Rows and counts.** New server checks go into existing behaviour rows, so the suite's minimum counts stay; a new row is added only where no existing one fits, and then every count in `portable-tests.yml`, `ci.yml` and `CLAUDE.md` moves with it.
- Interfaces: no new public member. The two raw-text questions on `SqlDialect`, `Erase()` and `Reserve(int)` on `TdsPacketWriter`, `Reserve(int)` on MySQL's `PacketWriter` (PostgreSQL's writer already reserves a whole message), and `SqlServerConnection.Lease`/`CheckLease(int)` are internal.
- Out of scope: pg-driver 16 and 75-79 (phase 9), the Git pipe tests of pg-driver 80 (framework improvement), the rows listed as closed, and every performance row.
- Rules: `CLAUDE.md`, `docs/dforge/gates.md`, guards G1-G8 in `src/Darkraise/Data/README.md`.

## Decisions for the owner

1. Fix the eleven new findings here, beside the carried rows, and one test of another programme? — recommended: yes. Three of them lose, misplace or duplicate data without an error, and they sit in files the carried rows change anyway. The test is A38 of the Jobs reliability suite (framework improvement), whose race turned the last data push red; it is a two-line fix. The alternative leaves the findings for phase 9. **Decided 2026-12-17: yes.**
2. Should `Entry(e).State = Unchanged` on a modified entity restore its original values, as EF Core does? — recommended: yes. It is EF Core's usual way to discard an edit, and the porting guide lists `State` as supported without a note. It changes what the README's state table describes today; `Attach` on a tracked entity keeps accepting the current values, as in EF Core, and so does `Unchanged` on a deleted one, as today. Only the entity itself is restored: a child moved in its collection keeps its own pending change. The alternative is a porting note, with the pending navigation change dropped. **Decided 2026-12-17: yes, restore.**
3. Should `Update` add the link rows of many-to-many collections it reaches? — recommended: yes, as EF Core does, against this module's earlier ruling R14, which took EF Core to do otherwise. A link that already exists then fails with a duplicate key, which is loud; today a new link is lost, which is silent. The alternative keeps R14 and documents it. **Decided 2026-12-17: yes, add them; R14 is reversed.**
4. Stop retrying a raw `CALL` on MySQL and PostgreSQL (D3)? — recommended: yes. The cost: a `CALL` that deadlocks now fails and the application decides, where today `EnableRetryOnFailure` repeats it, and every failure of such a call, a duplicate key included, reports `OutcomeUnknown`. A procedure that does not commit by itself keeps its retries when the application calls it in its own transaction inside `CreateExecutionStrategy().ExecuteAsync`. The alternative runs a MySQL `CALL` in a transaction of the driver and keeps the retry, as SQL Server does for `ExecuteSqlAsync`; a procedure with its own `COMMIT` is then still applied twice. **Decided 2026-12-17: yes, stop retrying.**
5. Should disposing a user transaction stop throwing when its rollback finds the connection dead, and log a Warning instead? — recommended: yes. Today the rollback's error replaces the exception that ended the `await using` body; nothing is lost, because the server rolls back with the session, and the context's own disposal already behaves this way. **Decided 2026-12-17: yes, log a Warning.**
6. May the wall-clock bounds of acceptance tests be raised under D6? — recommended: yes; earlier epics left these tests alone because acceptance tests are not weakened without your word. `a30`'s "within a second" becomes 10 s: what it excludes is 2.1 billion hash iterations, which take minutes. **Decided 2026-12-17: yes.**

## Phases

Each phase works from its section of the rows file. A fix starts with the failing test the row names; a test-only row is checked by breaking the code it guards once.

### Phase 1: Tests under load (done)
Delivers: asked 1 · Changes: `tests/Darkraise.Tests/Data`, `tests/Darkraise.Acceptance.Tests/Data`, `Darkraise.Data.Testing`, `jobs-reliability.acceptance.cs`
- Add `tools/data/load_run.sh`: the data tests in a scope with a CPU quota, printing failures and the memory peak. It is the check of this phase and of Verify.
- Apply D6 to the rows of the section.
- Check: `tools/data/load_run.sh --quota 100 --runs 1` has no failure.

### Phase 2: Change tracking (done)
Delivers: asked 3, 4 · Changes: `StateManager`, `NavigationFixer`, `DeleteBehaviors`, `GraphWalker`, `SaveExecutor`'s detach path, README §States and §Fix-up, PORTING, the relationships spec's §3.3 ruling
- First, tests for the three risks of D1, green before the change.
- Then new 1 with relations 32, `Added` entries included; new 2 with relations 29; relations 30 and 41; relations 39 (decision 2); new 3 with relations 35 (decision 3); new 4; saving 17.
- The test-only rows relations 15, 16 (the three-type cycle), 43 and 53.
- Check: `tools/test.sh --project core Data.Saving`, then the `Orm` relationship rows on `postgres-18`.

### Phase 3: Raw SQL and transactions (done)
Delivers: asked 3 · Changes: `RawSqlExecutor`, `QueryExecutor`, `QueryStream`, `SqlDialect`, the three dialects, the MySQL and PostgreSQL command, connection and reader classes, `ContextTransaction`, README, PORTING
- D3 (both rows), then D4 (which needs D3, or the surfaced deadlock would be retried), decision 5, linq 13 and raw-sql 7.
- Check: the raw SQL rows on `mysql-8.4`, `postgres-18` and `sqlserver-2022`, with the procedures that fail once, commit first, and fail late.

### Phase 4: Drivers (done)
Delivers: asked 2, 3, 4 · Changes: `Drivers/SqlServer`, `Drivers/MySql`, `Drivers/Postgres`, the data fuzz targets, `ci.yml`'s seeds step and the fuzz README
- The lease check of new 5 with one test per driver (mysql-driver 16i); D5; the remaining driver rows; then the fuzz target rows and the seeds.
- Check: `tools/test.sh --project core Data.Drivers`, and the fuzz replay rows of the data targets.

### Phase 5: Queries and messages (done)
Delivers: asked 3 · Changes: `SqlDialect`, `SqlServerSqlDialect`, `EntityMaterializer`, `MySqlSetterOrder`, `ColumnMappingRules`
- The date branch (casting it to `datetime2(7)`, direct and captured), `ISNULL` for a nested default, and the four messages.
- Check: `tools/test.sh --project core Data.Sql`, and the SQL Server query rows on `sqlserver-2022`. No expected text of a PostgreSQL or MySQL test changes.

### Phase 6: Test gaps and documents
Delivers: asked 4, 5 · Changes: tests, `ci.yml`'s downloads, README, PORTING, `CLAUDE.md`, two XML comments, the programme plan
- The section's rows. In the programme plan, mark phase 3 done and point "Carried findings" at the rows file.
- Check: the documentation and porting tests, `python3 tools/tool-tests.py` on the touched files, and the isolation scan.

## Sessions

Session 1: phase 1 · Session 2: phase 2 · Session 3: phase 3 · Session 4: phase 4 · Session 5: phases 5-6 · Session 6, with the owner's push rule: Verify, CI dispatches, merge into local `master` — each ends with a handoff note.

No parallel phases: the data work has one worktree, and phases 3 and 4 change the same driver files. Branch: `feat/data-findings-sweep`, cut from `master`. Memory: a build may take 6 GB and each SQL Server container 2.5 GB while imaging builds on the same 18 GB host, so a phase's check runs one SQL Server version at a time and never beside a load run.

## Acceptance

- A1 (asked 1): three load runs at one CPU and one at half a CPU, with `postgres-14`, `postgres-18` and `mysql-8.4` announced (the acceptance tests require two PostgreSQL versions), have no failure — `tools/data/load_run.sh`, its table in the report.
- A2 (asked 1): the memory peak of each of those runs is under 2 GB — the same table.
- A3 (asked 3): for an optional and a required relationship, these changes end in the saved row, with the reference and both collections in agreement: a changed reference, collection or foreign key followed by `Update` or `State = Modified`, from `Unchanged` and `Modified`; a changed reference or collection followed by `Attach`; and, on an `Added` entity, any of the three followed by `Update` or `Add`. With the fix reverted each fails, on the row or on the navigations — tests in `FixupTests`, and one row on every provider.
- A4 (asked 3): after a saved delete, and after removing an `Added` entity, the principal's collection, reference and join collections no longer hold the entity, and a pending delete does not come back — `FixupTests`, `DeleteBehaviorTests`.
- A5 (asked 3): `State = Unchanged` on a modified entity restores its values, foreign keys and reference navigations, and the next save writes nothing for it; a changed child of its collection still saves; `Attach` keeps the values; `Update` of a disconnected graph writes the new link and reports an existing one as a duplicate key — tests and one row on every provider.
- A6 (asked 3): with retries on, a procedure that writes and then deadlocks once, and one that commits by itself and then fails once, are each sent once through `ExecuteSqlAsync` (with and without holes), `SqlQuery` and `FromSql`, and fail with `OutcomeUnknown`; a deadlocked plain statement is still retried — raw SQL rows on PostgreSQL and MySQL. A failure after the first result set is thrown by a list and by a stream — rows on MySQL and SQL Server. All on every version, JIT and native.
- A7 (asked 3): in each driver a command and a batch kept from an earlier rent throw `ObjectDisposedException` and write nothing — `PoolDriverTests` of the three drivers.
- A8 (asked 2): after a successful and after a failed login, the bytes the writer sent for LOGIN7, an SSPI answer, MySQL's cleartext password and scramble, and PostgreSQL's password are zero in the pooled buffer; and a credential message longer than the writer's first buffer never moves to a larger one once a secret byte is written — `LoginTests`, `AuthenticationTests`.
- A9 (asked 3): on SQL Server the date expression keeps its time of day direct, paged, distinct and with a captured value — a query row on 2022 and 2025.
- A10 (asked 5): every row of the rows file is in a commit or has its closing reason, and the programme plan's "Carried findings" names no open phase 3 row — review against the file.
- A11 (asked 4): each test added for a gap was seen to fail with its guarded code broken — the phase Logs name each.

## Gates

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus` · **CI:** `ci.yml`

- Dev host: gates 1, 2, 3, 11 and 12 of `docs/dforge/gates.md` — 10 s together; A1's runs — 1,200 s.
- By review: 7, 8 and 9.
- On CI: the push run for 5, 15 and 16 — 900 s; 13 — 720 s; a Windows dispatch — 3,600 s, whose steps `Data tests`, `Data tests (NativeAOT)`, `Data runs agree` and `Data sample (win-x64)` must pass and whose `Core tests` failures may name no data test; a nightly dispatched on the branch for 4, 6, 10 and 14 — 9,000 s (38 campaigns of 61 minutes, 20 at a time), with its campaigns taken into the ledger.
- Known: the Windows job's `Core tests` and `Win32UI tests` steps and `master`'s nightly are red for other programmes.
- `feat/imaging-wave-a` changes the same workflow files, the seeds step included: whichever branch merges second takes `master` in first.

## Log

- 2026-12-17, approval: the owner approved the plan with decisions 1-6 as recommended.
- Owner's files: .superpowers/
- Phase 1, decisions: `a14` waits in an injected retry delay that only the token ends, instead of cancelling on the log line, because the default delay of about a second could still pass first on a starved host. `a17` and `a18` count sessions in `session_account_connect_attrs`, which needs no grant, so no init script changes. The probe tests prove "ended by itself" by the message (no "no answer within"), not by a clock. `A13`'s second test, which the rows do not name, blocks pool threads the same way and got its own threads too. `tools/data/load_run.sh` is in `CLAUDE.md`'s command list now, not in phase 6.
- Phase 1, check: `load_run.sh --quota 100 --runs 1` with `postgres-14`, `postgres-18` and `mysql-8.4`: 4,196 and 947 tests, none failed, 142 s and 114 s, memory peaks 0.94 GB and 1.27 GB. Apart from it: `sqlserver-2022`'s schema creation rows, 6 passed; the Jobs reliability tests, 46 passed.
- Phase 1, breaks seen to fail: a retry delay without its token (`a14`); the drain without its timeout, the cancel without its bound, no drain limit (`Idle_rule_order`: `slow` and `notice`, `closed`, `cancelled`); MySQL without the bound after the kill (`Kill_outcomes`, `NoAnswer`); a pruning that ignores the minimum (`a18`); a wrong in-use count (`a17`, `a16_and_a28`); a probe that reads past a whole answer (both probe test files); a build that waits on itself (`A17`) or is not shared (`A13`'s waiter test, `A16`, `ModelTableTests`); a second source for one string (`A19`); an allocation per column (`Repeated_prepared_executions_allocate_alike`); a send without its timeout (`A_server_that_never_reads_times_out`). Not broken once, because only a bound or a wait changed: `a30` and its twin, `a3`, the TLS cancel, `BehaviourRowsTests`, the two reader disposals of `CancellationTests`, `Kill_without_an_answer`, `A13`'s waiting callers, the MySQL deadlock row, the SQL Server schema row and the Jobs A38.
- Phase 2, decisions: `State = Unchanged` restores without detecting first, because a detection would delete a required `Cascade` orphan before the edit could be discarded; an edit a detection already turned into a deletion is not restored, since `Unchanged` on a deleted entity keeps its values (decision 2), and README §States says so. It restores a changed key too. A tracked entry that waits for a principal's key takes it at its next state change once the key is known. "Enters the key index" includes an `Added` entry whose key changed, which is connected under the new one. Entities deleted or removed together keep their navigations to each other, so the order of the save does not show; a navigation that refuses to let a deleted entity go keeps it, because the save has committed. `Update` of a tracked identifying dependent whose principal changed no longer throws at once: the next detection does, and `FixupTests` was changed to that.
- Phase 2, found on the way and fixed, each with a test: a dependent severed while it waited for a new principal's key went back to its old principal at the next detection; `Remove` of an untracked graph whose root has no key yet left its dependents `Added`; a snapshot refused during `Attach` left a copied foreign key in the entity (as new 4).
- Phase 2, PORTING.md is unchanged: its `State` and `Update` rows say "supported" without a note, which is true only now.
- Phase 2, seen, not changed: the fix-up fills the other side of a many-to-many pair only once both keys are known, so after `Add(post)` with a generated key `tag.Posts` lacks the post until the save.
- Phase 2, check: 586 saving tests and 3,344 data tests of `Darkraise.Tests` in Debug; in Release with `postgres-14`, `postgres-18` and `mysql-8.4`, 1,014 database rows and 947 acceptance tests (31 skipped, no SQL Server announced); on `sqlserver-2022` the 24 relationship rows; none failed. The three risk tests of D1 passed on the code before the change.
- Phase 2, breaks seen to fail: the join row not attached again, the entered key not connected, the waiting key ignored (D1's three risks); the savepoint prefix subtracted from every batch (relations 15), the cycle not reversed (16e), `ClientNoAction` refused (43), an update that does not release (53); the restored array shared with the snapshot; a severed dependent left unfiled; deleted entities emptying each other's navigations. Of A3's cases, 30 of the 86 in `A_state_change_keeps_a_pending_relationship_change` already passed before the fix: a move to another principal by reference or collection of a settled entity, and by collection of an `Added` one; the other 56 failed. Guards that also passed before: the read-only collection on a saved delete, and a settled entry waiting for a key.
- Phase 3, decisions: the drivers mark a failure only once the text was sent, so a refused `COM_STMT_PREPARE` on MySQL keeps its known outcome; PostgreSQL prepares and runs in one round trip, so there every error of a `CALL` is marked. "Never retried once it was sent" also covers MySQL's second run after 1243 and PostgreSQL's after a stale prepared statement (26000, or 0A000 of `RevalidateCachedQuery`), because a procedure can raise each of them itself; the plan named only 1615. A command timeout the server answered takes the mark too. A `DatabaseProtocolException` does not carry it: it was never transient, and no raw text does. `/*!CALL p() */` counts as a `CALL` on MySQL, which runs it.
- Phase 3, decision 5: the context's own disposal and the execution strategy keep their own messages, through `ContextTransaction.DisposeOrThrowAsync`.
- Phase 3, rows (D8): the procedures and the late failure run inside `RawExecuting.Failure_keeps_transaction_usable`, from `RawProcedures.cs`, so no count moves. SQL Server's late failure is a raw text of two selects and a `THROW`, not a procedure: a scope's login may not create one.
- Phase 3, README corrected: it said that an uncomposed raw query is retried only for a failure before it was sent; a deadlocked plain statement always was, and still is.
- Phase 3, seen, not changed: a PostgreSQL `DO` block without holes that commits and then fails is still retried, so its committed part is applied twice. D3 names `CALL` only; the README states it. Recognising `DO` would be one more word in `ProcedureCall`, but it is the owner's to decide.
- Phase 3, breaks seen to fail: the release dropped ahead of a script (raw-sql 7); the mark ignored by a script in both drivers; the second run kept in both drivers; a timeout without the mark in both; a text marked inside a transaction; a stream that does not read the later results. Before the change these failed: the server rows on all three servers, the disposal and the warning test. Not seen to fail: `A_refused_prepare_keeps_its_outcome`, because the break chosen for it had no effect.
- Phase 3, check: in Release with `postgres-18`, `mysql-8.4` and `sqlserver-2022`, 4,362 data tests of `Darkraise.Tests`, the database rows included, none failed, 12 skipped (the SQL Server probes); with `postgres-14`, `postgres-18` and `mysql-8.4`, 947 acceptance tests, none failed, 31 skipped, and the raw SQL failure row on all three.
- Phase 4, decisions: MySQL's message after a failed kill says "its KILL QUERY failed" and not "could not be sent", because a kill that was sent and not answered within the bound fails the same way; the kill's own failure is inside, and the log line has its message. A connection the server drops before the command ended has its own text, so only a wait that ran out names the Cancellation Timeout. A COMMIT that outlasts the command timeout is a timeout on both paths, a kill the server answered and a send it did not take.
- Phase 4, D5 beyond the rows: `AuthenticationFlow.SendAsync` zeroes the payload it sent (password, scramble or RSA block) and not only the buffer; the SCRAM password bytes are wiped too when the exchange ends before the proof is derived; MySQL's handshake response reserves its whole rest before the scramble, because the database and application names behind it could outgrow the buffer.
- Phase 4, mysql-driver 15b: a driver statement keeps 16 rows at most; the largest answer any test or driver statement reads has one.
- Phase 4, fuzz: the new selectors take over a few committed inputs (E0 to EF in `data-mysql-packets`, F0 and above in `data-postgres-messages`), which all still pass. Each of the two targets got one seed that runs its new path to the end, so the campaigns start inside it. Only `data-` targets' `seeds/` are passed on; `avif-encode`'s are not (D7).
- Phase 4, breaks seen to fail: before the change, 28 test cases, among them the lease (new 5), every credential case of SQL Server and the failed sends of MySQL, the handshake response, the late script step, the kill and COMMIT texts, the unsettled batch failure, the kept rows and the three connection strings. Guards that passed before were broken once: the lease check of MySQL and PostgreSQL (mysql-driver 16i), PostgreSQL's wipe, the SSPI answer's reservation; and a throw at the end of each new fuzz path, which its seed reached. Not shown by a test: the arrays zeroed outside a buffer (new 9, the SCRAM password, MySQL's payloads), which nothing can observe, `NotSupportedException` for a key file without a length, and the decimal and date settings the MySQL values target now reads both ways.
- Phase 4, check: 918 driver, guard and fuzz-store tests in Debug, the fuzz replay rows included, none failed, 16 skipped; the workflow tests, 64 passed; in Release with `postgres-18`, `mysql-8.4` and `sqlserver-2022`, 4,400 data tests of `Darkraise.Tests`, none failed, 12 skipped; with `postgres-14`, `postgres-18` and `mysql-8.4`, 947 acceptance tests, none failed, 31 skipped.
- Phase 5, decisions: the date branch's result takes the other branch's type: `datetime2(7)` beside a `datetime2` or a value, and `datetime`, which keeps `Unspecified`, beside a `datetime` or `smalldatetime`. Beside a null value it stays the date, as before. A captured value there is checked against no column, so any Kind but `Local` is accepted; before, only `Unspecified` was. Comparing the result with a value now asks for `Utc` where it is a `datetime2`.
- Phase 5, `ISNULL` is written also where the subquery is cast inside the default. A default the application writes itself (`?? 0`) is a parameter and stays `COALESCE`.
- Phase 5, the row version's refusal in MySQL's keyed updates still names the plain filter, which works, beside tracked entities and raw SQL.
- Phase 5, seen to fail before the change: the date row on `sqlserver-2022` (3 of 5 values kept their time) and its golden, the `ISNULL` golden. The tests of the messages and of the join row's name were written with the fixes and not run before them.
