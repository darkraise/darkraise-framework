# PostgreSQL driver sweep Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

<!-- DRAFT (2026-12-01, auto run, plan phase): task decomposition only. Before lint and review: read the
writing-plans references (task-check-line, execution-line, ci-line, test-step-forms, assignment-procedure,
register-rows, lint-and-review, execution-handoff), write the header lines, Contracts and Assumptions, and expand
each task into Files / Interfaces / Items / Steps 1-5 with test contracts from the spec's §2 and Acceptance. -->

**Goal:** Resolve the 52 open rows of the PostgreSQL driver register and the failed-BEGIN defect (#74).

**Spec:** docs/dforge/specs/2026-12-01-data-postgres-sweep-design.md

**Parallelism:** sequential — inline execution

## Task index

1. Extended-protocol BEGIN and the failed-transaction guard
2. Write pump read-ahead for writes that do not complete at once
3. Cancellation timer, caller token and drain source
4. Errors left by an undisposed reader and by the return to idle
5. Pool disposal awaits its background work
6. Escaped and capped text in messages and log lines
7. Server input: SQLSTATE, notices, condition names and size bounds
8. Authentication and options fixes
9. Driver test-quality rows
10. Debug allocation skips, behaviour filter, bench and tooling
11. Documentation and register close-out

---

### Task 1: Extended-protocol BEGIN and the failed-transaction guard

Items: 74, 36. Acceptance: A1, A2, A3, A35, A36, part of A32 (the ReadyForQuery count `1 + (reset ? 1 : 0)`).
Spec §2.1 #74 and #36. Files: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`RunAsync`,
`WritePipeline`, `CheckReady`, the `_begin` comments), `PostgresRowReader.cs` (`StartAsync`, remove `ReadBeginAsync`,
`NextAsync`/`FailAsync` with a BEGIN-pending flag: `statementIndex: null`, no `StaleEntry`), `Protocol/MessageWriter.cs`
if a BEGIN writer helper is needed; tests `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`
(rewrite `A_begin_error_surfaces_on_the_first_command`; refusal after a failed BEGIN and after a statement ended the
transaction), `CancellationTests.cs` (57014 on BEGIN: timeout and token), behaviour
`tests/Darkraise.Data.Testing/Behaviour/Postgres/Transactions*.cs` (A2 isolation levels; A35 refused BEGIN through an
internal seam substituting an invalid BEGIN text). Riskiest assumption: A2 and A35 against PostgreSQL 14 and 18 run
first (`python3 tools/data/servers.py up`).

### Task 2: Write pump read-ahead for writes that do not complete at once

Items: 32. Acceptance: A8, A32. Spec §2.1 #32. Files: `WritePump.cs` (`SendAsync` hands a non-synchronous single write
to `PumpAsync`, which accepts an already-started write), `PostgresConnection.cs` (`StartAsync` passes
`expectedReady: 0`); tests `BatchTests.cs` (48-64 KiB pipeline, 2 MiB answer, 4 KiB buffers, `Command Timeout=0`,
10 s; fails at `2c92ba388`), A32 count check with and without a pending reset.

### Task 3: Cancellation timer, caller token and drain source

Items: 59, 35, 41, 42. Acceptance: A4, A5, A9. Spec §2.1 #59, #35, #41. Files: `Cancellation.cs` (`OnTimer` returns
when the wait has no timeout; internal seam), `PostgresRowReader.cs` (entry token check keyed on a draining flag;
drain source created at the first unbuffered message, bytes still counted toward `MaxDrainBytes`),
`Protocol/MessageReader.cs` (whole-message-buffered query); tests `CancellationTests.cs`, `ReaderTests.cs`
(`Disposing_a_fully_read_reader_allocates_nothing`), `PoolDriverTests.cs` (`Idle_rule_order` case "slow").

### Task 4: Errors left by an undisposed reader and by the return to idle

Items: 46, 47, 37. Acceptance: A6, A7, A33. Spec §2.1 #46, #47, #37, Decision 5. Files: `PostgresConnection.cs`
(`ReturnToIdleAsync`: catch only `reader.DisposeAsync()`, `DatabaseServerException` when not broken, keep the
connection; unpooled `DisposeAsync` disposes a fully read active reader first), `DriverLog.cs` (rolled-back Warning
with SQLSTATE and condition; `ReturnFailed` names SQLSTATE and condition), `Drivers/RowReader.cs` remarks,
`src/Darkraise/Data/README.md` (new Readers paragraph); tests `PoolDriverTests.cs`, `ReaderTests.cs`
(`Next_result_surfaces_the_statements_end_error`), `ConnectionPoolTests` or `PoolDriverTests` for A33.

### Task 5: Pool disposal awaits its background work

Items: 38. Acceptance: A34. Spec §2.1 #38. Files: `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs` (tracked
task set under `_gate`; `BringToIdleAsync` awaits its close; `DisposeAsync` awaits a snapshot before
`_metrics.Dispose()`), `tests/Darkraise.Tests/Data/Drivers/Pooling/FakeDriver.cs` (close gate),
`ConnectionPoolTests.cs` (`Disposal`).

### Task 6: Escaped and capped text in messages and log lines

Items: 66 and the text half of 65. Acceptance: A13. Spec §2.2 #66, #65 (text caps), Decision 9. Files: new
`src/Darkraise/Data/Drivers/Postgres/LogText.cs` (`LogText.Append(StringBuilder, string, int maxChars)`),
`DriverLog.cs` (`Executing`: SQL 4,096), `PostgresParameterWriter.cs` (`AppendForLog`: text 256, `'` doubled),
`ServerErrors.cs` (S/unknown V 32, object names 128, Message/Detail 4,096), `PostgresRowReader.cs` (getter column
name 128), README Logging paragraph; tests `ServerErrorTests.cs`, a `LogTextTests` class.

### Task 7: Server input: SQLSTATE, notices, condition names and size bounds

Items: 65 (validation and break), 67, 31, 30. Acceptance: A10, A11, A12, A14, A15. Spec §2.2. Files:
`Protocol/ErrorFields.cs` (SQLSTATE `[0-9A-Z]{5}`, refused value escaped and capped at 16; unknown `V` not refused),
every ErrorResponse parse path breaks the connection on refusal (`FailAsync`, reset read, simple query, `StartAsync`,
`Authenticator.ReadRequestAsync`), `Protocol/MessageReader.cs` (`MaxStartupMessageBytes` 64 KiB until the first
ReadyForQuery, fixed-bound message), `PostgresConnection.cs` (`RecordParameter`: `MaxServerParameterBytes` 256 KiB),
`DriverLog.cs` (`Notice` parses before the level check), `ErrorCodes.cs` (codes from `errcodes.txt` of
`REL_18_STABLE`), `ServerErrors.cs` (class fallback), README limits table; tests `ServerErrorTests.cs`,
`MessageReaderTests.cs`, `ConnectionTests.cs`, a startup seed in the `data-postgres-messages` fuzz corpus.

### Task 8: Authentication and options fixes

Items: 50, 58, 23, 19, 21, 45, 61, 17, 24, 62, 64. Acceptance: A16 (README), A17-A22. Spec §2.3, Decisions 4, 7, 11,
15, 16. Files: `Authentication/ScramSha256.cs`, `Authentication/Authenticator.cs` (header, `PasswordNotNormalised`),
`DriverLog.cs`, `PostgresSourceOptions.cs` (`=` quoting, `Math.Ceiling` seconds, `NotNegative` idle lifetime),
`Drivers/DatabaseLimits.cs` (setters reject below 1), `Protocol/MessageWriter.cs` (comment, `Clear` ends a Bind,
`TextBytes` drops the inner exception), README (TLS exposure paragraph, NFKC-only sentence); tests
`AuthenticationTests.cs`, `ConnectionStringTests.cs`, `MessageWriterTests.cs`.

### Task 9: Driver test-quality rows

Items: 20, 26, 27, 29, 34, 43, 49, 51, 52, 53, 54, 55. Acceptance: A23, A24, A38. Spec §2.4. Files: the tests each row
names (triage reports C and D give the exact assertion), `ScriptedServer.cs` (`DisposeAsync` swallows only shutdown
exceptions; exposed script failures fixed or registered), the driver spec §3.3 and plan Task 16 wording for #34.

### Task 10: Debug allocation skips, behaviour filter, bench and tooling

Items: 73, 48, 33, 40, 56, 44, 60, 63. Acceptance: A25-A29, A37. Spec §2.4, Decisions 6, 13, 14. Files: `ReaderTests.cs`
and `data-postgres-driver.acceptance.cs` (a21 compares first, then `Assert.SkipWhen`), `tests/Darkraise.Data.Testing/BehaviourRows.cs`,
`tests/Darkraise.Benchmarks/BenchCommand.cs`, the three bench insert setups (`TRUNCATE TABLE`),
`tests/Darkraise.Tests/Benchmarks/PostgresDriverRowsTests.cs`, `tools/warnings.sh`, `CLAUDE.md`, `tools/data/servers.py`
and `tools/tests/test_data_servers.py`.

### Task 11: Documentation and register close-out

Items: 18, 22, 25, 28, 39, 57 (closures with §1 evidence). Acceptance: A30, A31. README paragraphs checked together,
the driver spec's §3.2/§3.3 sentences, the register rows set done or closed with notes, the end-of-epic push and pool
run (A30), the bench dispatch (A29).
