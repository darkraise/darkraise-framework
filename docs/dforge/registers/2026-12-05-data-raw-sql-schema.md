# Data raw SQL and schema creation — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 14, R27; register 2026-11-29-data-gates row 9 (raw SQL half); entity model spec (docs/dforge/specs/2026-12-02-data-entity-model-design.md) critic Nit on index names past 63 bytes
**Covers:** docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R27 FromSql, SqlQuery<T> and ExecuteSqlAsync take interpolated strings whose holes become parameters | docs/dforge/plans/2026-12-05-data-raw-sql-schema.md | A1, A2, A6, A7, A10, A20, A23, A24, A25, A26 | done | - |
| 2 | R27 raw SQL rows map to entities or to row types registered with the model | docs/dforge/plans/2026-12-05-data-raw-sql-schema.md | A1, A5, A8, A9, A21, A28, A30 | done | - |
| 3 | R27 Database.EnsureCreatedAsync and EnsureDeletedAsync create and drop tables, keys and indexes from the model | docs/dforge/plans/2026-12-05-data-raw-sql-schema.md | A11-A19, A22, A27, A29 | done | - |
| 4 | Data gates register row 9: every value from the raw SQL API is a parameter, and only dialect-quoted identifiers are spliced into SQL: machine checks | docs/dforge/plans/2026-12-05-data-raw-sql-schema.md | A3 | done | - |
| 5 | Entity model spec Nit: index names past 63 bytes: epic 14 shortens them | docs/dforge/plans/2026-12-05-data-raw-sql-schema.md | A19 | done | - |
| 6 | Script tests run over the fixed-answer ScriptedStream, not ScriptedServer as A33's brief says (ScriptTests.cs) | - | - | open | - |
| 7 | TransactionConnection.ExecuteScriptAsync prepends a pending RELEASE SAVEPOINT to the script, and no test covers that path (ContextConnection.cs) | - | - | open | - |
| 8 | The reset, the BEGIN and the script each get the full command timeout, so one ExecuteScriptAsync can take up to three times CommandTimeout (PostgresConnection.cs) | - | - | open | - |
| 9 | A reset or BEGIN step that completes despite a fired cancel breaks the connection, and the script is still sent on it, possibly surfacing an unwrapped exception (PostgresConnection.ExecuteScriptAsync; unverified) | - | - | open | - |
| 10 | RawClassificationTests.Inside_user_transaction does not assert source.InUse == 0 | - | - | open | - |
| 11 | RawClassificationTests.Composed_keeps_read_classification does not assert the exception flags or that no wrapper reached the caller | - | - | open | - |
| 12 | RawSqlExecutor marks the savepoint sent before the driver's own cancellation check, so a narrow cancellation race can mark the transaction failed | - | - | open | - |
| 13 | GateCheckTests.Every_value_is_a_parameter was not extended for raw SQL; the separate test covers fewer hole types than the brief asks | - | - | open | - |
| 14 | ServerProbeTests.A_wrong_peer_is_named_by_what_it_sent(sqlserver) timed out at 500 ms once under a filtered run's load | - | - | open | - |
| 15 | SchemaManager swallows a failing ROLLBACK in catch (Exception) { } with no trace | - | - | open | - |
| 16 | SchemaManager's some-tables-exist message lists dialect-quoted names (Existing: "Loan", "Shelf") | - | - | open | - |
| 17 | SchemaManager throws the database-name refusal alone, before the K15 checks run | - | - | open | - |
| 18 | SchemaManager's maintenance! and database! depend on an unstated invariant of RunAsync | - | - | open | - |
| 19 | K15's messages hard-code "over PostgreSQL's 63" in the provider-neutral root | - | - | done | epic data-mysql-provider Task 5/18: the messages name the provider's own limit (PostgreSQL's 63 bytes, MySQL's 64 characters) |
| 20 | Task 2 parked cv-1: discarded script rows bounded by DatabaseLimits | - | - | deferred | ruling: met, MessageReader.CheckHeader caps before the body is read; no change |
| 21 | Task 2 parked cv-2: pruning and MinimumSize after ClearIdle | - | - | deferred | ruling: met, nothing reopens connections to the minimum; no change |
| 22 | Task 2 parked cv-3: no warnings.sh or csharpier run quoted | - | - | deferred | ruling: met, a TreatWarningsAsErrors build has nothing for warnings.sh to report; no change |
| 23 | Task 2 minor: png-apng clean suite shown only by fetched objects, not a run | - | - | deferred | superseded: the full integration check passed on merged master 52de34b18 with the commit-gate LFS objects |
| 24 | Task 8 minor: FromSql read the table until Task 10 | - | - | deferred | intermediate state closed by Task 10; no work remains |
| 25 | Task 15 minor: ExecuteSqlTests has no recorded RED run | - | - | deferred | process record only; the tests exist and pass |
| 26 | Task 19 minor: unused using System.Diagnostics.CodeAnalysis in SchemaManager | - | - | deferred | parked ruling: the using is needed for [Experimental]; no change |
