# Verification: SQL Server dialect and provider

**Plan:** `docs/dforge/plans/2026-12-17-data-sqlserver-provider.md` · **Source head:** `d4548f52f` on `feat/data-sqlserver-provider`; later commits change only tests, the benchmark ledger and this report. Pushed with the owner's word · **Date:** 2026-12-17

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | One CI leg per SQL Server version | Should both versions share one leg, as D13 has it? Their rows take about 9 minutes as a native binary, which with the publish does not fit a job's 12 minutes | One shared leg; a longer bound | D13, A1, A12, `portable-tests.yml`. With the sample's own job (a review fix) it is seven more hosted jobs per push, where D13 counted four | Merge the two matrix entries and raise the job's bound |
| 2 | Raw texts run in a transaction | May `ExecuteSqlAsync` with parameters, outside a transaction, wrap its text in one of the driver's, where EF Core lets each statement commit alone? `SET NOCOUNT ON` hides a committed part, and a retry then applied it twice | Reporting the failure as an unknown outcome, which ends the retry of a single deadlocked `UPDATE`; a note in the documents | Asked item 1, D7, `RawSqlExecutor`, `SqlServerBatch`, README, porting guide. Statements refused in a transaction fail with 226, and a procedure that rolls back by itself fails the call | Have `SqlServerSqlDialect.RawTextMayCommitInParts` return false, and mark the command with `MayCommitUnseen` instead |

Found after choice 2, on the same subject: `SqlQuery` and `FromSql` with nothing composed had the same double write. They run in no transaction. Their failures now carry `OutcomeUnknown` and are not retried once the text was sent. A deadlocked plain `SELECT` sent this way is therefore not retried on SQL Server, where EF Core retries it; composing an operator brings the retry back.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | The dialect and provider pass the behaviour suite on SQL Server 2022 and 2025 | done and checked | On the dev host 315 of 315 results pass on each version under the JIT, and 624 of 624 for both as a native binary. No shared row is left out for SQL Server; where it differs, the row asserts what it does. The sample's 11 scenarios pass natively on both versions. On hosted runners (push run 49964359672) both versions pass 315 of 315 under the JIT and natively, none skipped, and `data-agree` finds the same counts. On Windows (49961883136) SQL Server Express 2022, PostgreSQL 17 and MySQL 8.4 pass 979 of 979 both ways, and the sample's 11 scenarios pass on all three |
| 2 | Job storage runs on SQL Server | done and checked | All 67 `Jobs_` rows pass on both versions, JIT and native, sixteen concurrent fetchers among them |
| 3 | The `data.sqlserver.orm.*` benchmark rows run | done and checked | Bench dispatch 49961966632: all seven rows ran, at 0.06 to 0.69 of EF Core's time; the stop line is 2. Recorded in `results.jsonl` |
| 4 | Carried rows mysql-provider 17 and 30 and sqlserver 20 are closed | done and checked | 17: the rows moved to the shared block, and each provider's own native build passes its rows (PostgreSQL 18: 356, MySQL 8.4: 324, SQL Server: 624). 30: `DatabaseSchema` is split, with no member that throws for the other mode. 20: `Sqlserver_tls_strict_not_transient` passes. `data-selection` and `data-agree` passed on CI (PostgreSQL 698, MySQL 640, SQL Server 315 and 315) |

Acceptance lines: A1 to A14 are done and checked; A10's repeat on CI is extra.

- **A2:** 1,652 PostgreSQL and 1,709 MySQL statement texts were captured again at the head. PostgreSQL's equal those from before the epic. One MySQL text differs, a test's own `CREATE TABLE` that phase 3 qualified with its schema.
- **A3 to A9, A14:** each named test passes on both versions, JIT and native. A5's bulk statement cancelled after its commit is tested against a scripted server, because a real one leaves no moment to cancel in.

**First push run (49961866952, `a5fac1585`):** red on `test (3/4)` alone. Two guards from the MySQL epic (`QaGuardTests` A44 and A45) list the files that may name a database product or create a server user, and did not know SQL Server's. Fixed in `d313a2442`. The local offline gate had not run them, because its filter left out the namespace `Darkraise.Tests.Data.Acceptance`; with every data test of both assemblies selected, they pass.

**Second push run (49964359672, `c11cec5f8`, the branch head):** green on its second attempt. The first was red on `Framework coverage` alone: A38 of the Jobs reliability tests overwrites `jobs.json` while its server runs, and the server read the file while it was empty. This plan changes neither the test nor the file store. Only that job was run again.

**Windows (49961883136, `a5fac1585`):** every data step passed on the second attempt. On the first, the download of SQL Server Express was reset (curl exit 56), so no data test ran. The `windows` job stays red on `Core tests` and `Win32UI tests`, 13 failures in all:

- The two guards fixed in `d313a2442`, after this run's commit.
- Nine that the serving programme's Windows run of 2026-12-14 (49323882544) also had: A21, A22, A25, `SimpleFormatsQaAcceptanceTests` a29, four TIFF metadata tests and `AnimCorpusIndexTests`.
- Two that passed on the first attempt: `WindowsProcessLauncherTests` could not delete its folder, and the `sqlserver` row of `DataCiServicesAcceptanceTests` A8 timed out connecting to a closed port. That probe had sent nothing yet, and its 6 s limit took 11.7 s to fire, so a stalled runner is the likely cause (inferred, not reproduced).

**Nightly on the branch (49964428963, `c11cec5f8`):** green. The branch's driver changes had voided the ledger lines of nine data fuzz targets; their nine campaigns, 61 minutes each with no finding, are taken into the ledger, and the 20,081 replay rows pass with the new corpora.

Times of the new jobs in the second push run against their 720 s: `data-selection` 612 s, `data-aot` 514 s (2025) and 439 s (2022), `data-jit` 440 s (2025) and 408 s (2022), `data-sample` 281 s.

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| Rows, SQL Server 2022 | `artifacts/ss/suite.sh sqlserver-2022` | pass, 315 | 204 s |
| Rows, SQL Server 2025 | `artifacts/ss/suite.sh sqlserver-2025` | pass, 315 | 257 s |
| Rows, PostgreSQL 18 | `artifacts/ss/suite.sh postgres-18` | pass, 356 | 38 s |
| Rows, MySQL 8.4 | `artifacts/ss/suite.sh mysql-8.4` | pass, 324 | 57 s |
| Offline data tests | `tools/test.sh --project core "<data filters>" -c Release --no-build` | pass; driver acceptance tests that need a server skip | 58 s |
| Touched tool tests | `python3 tools/tool-tests.py` | pass, 358 | 35 s |
| Native builds and driver selection | `artifacts/ss/selection.sh` | pass, four builds | 294 s |
| Native rows, both SQL Server versions | `artifacts/ss/native.sh` | pass, 624 | 599 s with two publishes |
| 1 Contains master | `docs/dforge/gates.md` | pass | under 1 s |
| 2 No new project | `docs/dforge/gates.md` | pass | under 1 s |
| 3 Conformance pending | `conformance_pending.py` | pass | under 1 s |
| 11 Start gate | `start_gate.py` | not applicable: no file of the framework-improvement roadmap changes | - |
| 12 Ratchet held | `ratchet_held.py` | pass | under 1 s |
| 7, 8, 9 | by review | pass; 7 after the fuzz target reached the decimal rounding | - |
| 5, 15, 16 | push run 49964359672 | pass, on the second attempt of one job | - |
| 13 Scene budgets | `scene_budgets.py` | pass, `within`; a separate dispatch, 49984948832, was within too | - |
| 4 Fuzz floor | `fuzz_floor.py` | pass, 38 targets, with the nine ledger lines taken from the nightly | - |
| 6, 10 | branch nightly 49964428963 | pass | - |
| 14 Last sweep green | `sweep_green.py` | pass, through the branch nightly at the head | - |

## UI

None: the plan has no user interface.

## Review

Six `dforge:judge-opus` reviewers and one judge; the owner's global rule prefers Opus for reviews, where the risk lens would name judge-fable. 38 findings, all confirmed: 1 High, 7 Medium, 30 Low.

- **Fixed in `ce13e9988`:** the High (a raw text applied twice by a retry), the seven Mediums, and two Lows (the `money` average, the fuzz target). The judge confirmed all ten.
- **Found by that confirmation, fixed in `3be861f15`:** the same double write through `SqlQuery` and `FromSql` (High), a rounding the first fix introduced in a `CASE` or `COALESCE` over decimals of two store types (Medium), and a wrong sentence in the porting guide (Low). The judge confirmed all three. With the fixes disabled the new checks failed: the insert was sent twice (2627), and a sum gave 4.0000 for 4.000026666.
- **Found by the second confirmation, fixed in `d4548f52f`:** a stopped raw query said a statement's work stands when the driver cannot know (Low). The judge has not seen this commit; its test passes on both versions.

**Low, listed and not fixed** (line numbers as reviewed; some have moved a little):

Behaviour:

- `SqlServerSqlDialect.cs:148`: comparing a `datetime` or `smalldatetime` column with a value outside its range fails (242) instead of matching nothing; the porting guide does not say so.
- `SqlServerSqlDialect.cs:567`: a managed database whose second step is cut off keeps `READ_COMMITTED_SNAPSHOT` off, with no warning (found twice).
- `SqlDialect.cs:1410`: the default of a nested `FirstOrDefault` reads its subquery twice, so a concurrent delete could give NULL; not reproduced.
- `SqlDialect.cs:1756`: a `CASE` that mixes a `DateTimeOffset`'s date with another `DateTime` reads as `Utc`, and loses the time of day when the date comes first and the value is read through a derived table.
- `SqlServerSqlDialect.cs:88`: arithmetic between two `float` columns mapped as `decimal` keeps six decimals, so 0.0001 × 0.0001 is 0; the porting guide does not say so.
- `README.md:447`: a declared trigger that moves the saved row reads as a conflict.

Documentation and messages:

- `PropertyBuilder.cs:65`: `UseCollation` says queries are unchanged, which is wrong on SQL Server.
- `SqlDialect.cs:402`: the refusal for reserved characters does not name the third one.
- `README.md:833`: says a savepoint name over 128 characters is refused; any length is accepted.
- `PORTING.md:482`: omits that a timeout or a cancel inside a transaction ends it.
- `README.md:678`: three statements this change made stale.
- `README.md:1417`: gives PostgreSQL's outcome of a bulk update race for every provider; SQL Server keeps the other session's change.
- `CLAUDE.md:103`: says the server-less checks always run, while some are left out without PostgreSQL.

Tests and guards:

- `Savepoints.cs:63`: A7's "every command is refused" is tried with three commands only.
- `SqlServer/Querying.cs:68`: the long-list row skips non-text kinds in the case-insensitive database.
- `SqlServer/SchemaCreation.cs:125`: a 1-second timeout also covers a create and a delete that must succeed.
- `Strings.cs:211`: `KeysAsync` ignores the row's cancellation token.
- `Scope.cs:85`: the check for leftover logins cannot see another login.
- `BulkStatements.cs:452`: no row updates a computed key on SQL Server.
- `BulkStatements.cs:746`: three two-way provider branches remain.
- `JobStoreWrites.cs:384`: a read count was loosened for every provider.
- `ProviderChoiceGuardTests.cs:38`: the guard misses a `switch`, a reversed comparison and a source type test.
- `BehaviourIsolationTests.cs:24`: scans two folders, not SQL Server's.
- `SqlServerExpressionTests.cs:42`: no text holds the `WHEN NOT` form.
- `SqlServerVersionTests.cs:18`: the version refusal is tested without a connection.
- `PostgresOnlyRows.cs:46`: the reasons compare with MySQL only.
- `data-linq-queries.acceptance.cs:2647`: an edited workflow check is weaker than before.
- `capture_statements.py:25`: also hides numbers of 12 or more digits.
- `ci.yml:286`: the Express download does not retry a reset connection, because `--retry 3` leaves curl's exit 56 out; `--retry-all-errors` would. The MySQL download (lines 255 and 258) has the same gap.

**Refuted:** none.

## Not checked

- `Contains` over an enum stored as text in a long list, and `OPENJSON` below compatibility level 130.
- A lone save whose trigger wrote rows and then failed: no row asserts its `OutcomeUnknown`.
- The porting guide's error 3952 comes from knowledge, not from a run.
- `CLAUDE.md`'s count of the whole core suite (33,139) was not recounted.

## Not in scope, noticed

- A38 of `jobs-reliability.acceptance.cs` can fail at random: it should replace `jobs.json` with a rename, as the store does.
- `DataContextSavingAcceptance.a14_a_token_cancelled_during_a_retry_delay_ends_the_wait` failed once in a full local run and passed five times alone and on CI. It races a 300 ms cancel against a random retry delay. Neither the test nor the retry code changed here; it belongs with the timing-dependent tests of the programme's phase 3.
- **MySQL has the same double write** for a raw text that calls a procedure of several statements, through `ExecuteSqlAsync` and, by reading the code, through `SqlQuery` and `FromSql`. It predates this plan.
- Without `READ_COMMITTED_SNAPSHOT`, sixteen fetchers claiming 200 jobs met 82 to 129 deadlocks and took about 25 s; with it, none and about 5 s. Every job was claimed once either way. It is documented, but nothing in the code warns a host.
- MySQL's refusal of a generated column without a default suggests PostgreSQL's `gen_random_uuid()`; it predates this plan.
- Phase 5 left the NativeAOT publish broken until phase 8, because no phase in between ran one.
- `/p1.py`, at the root of the dev host's file system, is an empty file a phase 3 command left by mistake. The harness refused its deletion; the owner can remove it.
