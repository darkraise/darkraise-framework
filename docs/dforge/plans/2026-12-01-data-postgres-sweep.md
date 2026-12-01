# PostgreSQL driver sweep Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

<!-- DRAFT (2026-12-01, auto run, plan phase). Done: header lines, Global Constraints, task decomposition with Items
and Acceptance per task. Remaining: read writing-plans references test-step-forms, assignment-procedure,
register-rows (rows already set planned), lint-and-review, execution-handoff (Contracts C1-C7 and Assumptions are written); expand each task into Files / Interfaces / Items / Depends on / Steps 1-5 with test
contracts from the spec's §2 and Acceptance and the triage reports .dforge/sweep4-triage-{A,B,C,D}-report.md; score
the tasks; plan-lint; plan review; auto-run attach; switch.
Rule S (reference/ladder.md; spec = 2 on a Claude plan, so files + coupling <= 3; files: 2-3 shapes = 1, 4-6 = 2,
7+ = 3) forces these splits when expanding, renumbering the index: Task 1 -> (a) extended BEGIN through the reader's
NextAsync/FailAsync path, A1, A2, A3, A32 count, A35; (b) the refusal after a failed BEGIN or a statement that ended
the transaction, A36. Task 7 -> (a) SQLSTATE validation, break on every parse path, notices always parsed (A12, A14);
(b) size bounds (A10, A11); (c) condition names (A15). Task 8 -> (a) authentication: #50, #58/#23, #62, #64 README
(A16-A18); (b) options and writer: #19, #21, #45, #61, #17, #24 (A19-A22). Task 9 -> (a) driver unit tests #20, #26,
#34, #51, #52, #53, #54; (b) behaviour and helper tests #27, #29, #43, #49, #55. Task 10 -> (a) Debug skips and the
behaviour filter (#73, #48); (b) bench (#33, #40, #56); (c) tooling (#44, #60, #63). Risk 3: Tasks 1a, 1b, 2, 3, 5,
6, 7a, 7b. -->

**Goal:** Resolve the 52 open rows of the PostgreSQL driver register and the failed-BEGIN defect (#74).

**Spec:** docs/dforge/specs/2026-12-01-data-postgres-sweep-design.md

**Architecture:** Fixes in place across the driver (`src/Darkraise/Data/Drivers/Postgres`), the pool
(`Drivers/Pooling`), their tests, the behaviour suite and a few tools. No new public API; `DatabaseLimits` setters
gain range checks, and one internal helper (`LogText`) is added.

**Tech Stack:** .NET 10 (BCL only), xUnit v3 (`Darkraise.Tests`), the data behaviour suite against PostgreSQL 14 and 18
(`tools/data/servers.py`), Python 3 standard library (`tools/`), NativeAOT.

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (untrusted server input, concurrency in the write pump and the pool, transaction correctness)

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Early CI:** none — owner rule 2026-11-29: CI runs once per epic, on the pushed branch at its end

**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-postgres-sweep`


**Parallelism:** sequential — inline execution

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL; the driver references only `Darkraise.Data.Drivers`, `Darkraise.Logging` and the BCL (guard G5, architecture §3.10); no third-party package anywhere in `src/Darkraise`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`, gate 8). Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn` other than `CS1591` (`DataArchitectureAcceptanceTests.a9_the_core_project_turns_warnings_into_errors`). Consumers add `DRDATA001` to their own `NoWarn`.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`), no reflection invoke (G3), no `UnconditionalSuppressMessage` (G4) in the driver.
- R5: the password and parameter values never reach a log line, an exception message or `ToString` unless `Log Parameters=true` (logs) or `Include Error Detail=true` (server error text).
- R4: every length, count and iteration number read from the server is checked against `DatabaseLimits` before the allocation or work it sizes; malformed input fails only with a `DatabaseException` subclass (plus §3.5's `InvalidCastException` for a well-formed value the CLR type cannot hold).
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` shut the build server down themselves).
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.
- /tmp is a RAM-backed 8 GB tmpfs that was 97% full on 2026-12-01 (other sessions' scratch). Before a NativeAOT publish, check `df -h /tmp`; give `mktemp -d` a directory under the scratchpad or the worktree's `obj` when /tmp has under 2 GB free.
- A behaviour test is written once in `tests/Darkraise.Data.Testing/Behaviour` and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`.

## Contracts

- **C1 BEGIN pipeline.** `WritePipeline` writes, in order: the reset Query (when pending), the Closes, a pending BEGIN
  as `Parse("", <begin text>, no types)`, `Bind("", "", no formats, no values, no result formats)`, `Execute("", 0)`,
  the statements, one `Sync`. `RunAsync` passes `1 + (reset ? 1 : 0)` to `SendAsync` as the ReadyForQuery count.
- **C2 refusal after a failed BEGIN.** `ExecuteAsync` and `ExecuteBatchAsync`, while the connection's transaction
  exists, its BEGIN was sent and `TransactionStatus` is `I`, throw `InvalidOperationException` with the message
  `The transaction is not open on the server: its BEGIN failed or a statement ended it. Call RollbackAsync before running another command.`
  and write nothing.
- **C3 `LogText`.** `internal static class LogText` in `Darkraise.Data.Drivers.Postgres`, file
  `src/Darkraise/Data/Drivers/Postgres/LogText.cs`: `public static void Append(StringBuilder line, string value, int maxChars)`.
  Escapes per spec §2.2 #66; past `maxChars` appends `…(+<N> chars)` with N the characters left out.
- **C4 caps.** SQL in `Executing` 4,096; a logged text parameter 256; `S` or an unrecognised `V` 32; each object name
  128; `Message` and `Detail` under Include Error Detail 4,096; a refused SQLSTATE 16; a getter failure's column name 128.
- **C5 size bounds.** `MessageReader.MaxStartupMessageBytes = 64 * 1024` (until the first ReadyForQuery) and
  `PostgresConnection.MaxServerParameterBytes = 256 * 1024`, both `internal const int`.
- **C6 log events.** `DriverLog.StatementsRolledBack` (Warning): `The statements' implicit transaction was rolled back
  when the reader was disposed with its connection: <SQLSTATE> (<condition>).`; `DriverLog.PasswordNotNormalised`
  (Warning): `The SCRAM password is not ASCII and this runtime cannot normalise it; it is sent unnormalised, which
  fails unless it is already in SASLprep form.`
- **C7 buffered check.** `MessageReader.HasBufferedMessage` (`internal bool`): a whole message (header and body) is in
  the buffer.

## Assumptions (evidence)

- An error in any extended-query message makes the server discard messages until Sync, and a BEGIN inside an
  extended segment opens an explicit block (PostgreSQL protocol docs, Extended Query,
  https://www.postgresql.org/docs/current/protocol-flow.html#PROTOCOL-FLOW-EXT-QUERY; not fetched): unverified —
  Task 1 verifies it (A2, A35 against PostgreSQL 14 and 18).
- A batch ends with one Sync (`PostgresConnection.WritePipeline`, read 2026-12-01).
- /tmp had 279 MB free of 8 GB on 2026-12-01 (`df -h /tmp`); see Global Constraints.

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

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`RunAsync`, `WritePipeline`, the `_begin` comments)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`StartAsync`, remove `ReadBeginAsync`, `FailAsync`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs`
- Test: the behaviour suite's PostgreSQL transaction file under `tests/Darkraise.Data.Testing/Behaviour/Postgres/`

**Interfaces:**
- Produces: C1 (Task 2 relies on the ReadyForQuery count).

**Items:** 74, 36

**Depends on:** none

- [ ] **Step 1: Write the failing tests**

- `TransactionTests.cs::A_begin_error_surfaces_on_the_first_command` (unit, rewritten): given a pending BEGIN with one
  evicted prepared statement and a scripted answer `Error("25001")`, `Ready('I')`, asserts the single write holds, in
  order, the Close, `Parse` of `BEGIN ISOLATION LEVEL REPEATABLE READ`, `Bind`, `Execute`, the statement's messages and
  one `Sync`, and the caller gets `DatabaseServerException` 25001 with `OutcomeUnknown == false`; in a batch its
  `StatementIndex` is null; fails today because BEGIN is a simple Query `Q` written before the Closes.
- `TransactionTests.cs::The_send_counts_only_the_statements_ready` (unit): given a pending BEGIN with and without a
  pending reset, asserts the ReadyForQuery count passed to `SendAsync` is `1` and `2` (C1); fails today because the
  count adds the BEGIN's term.
- `CancellationTests.cs::A_cancel_answering_the_pipelined_begin_is_a_timeout` (unit, a theory over timeout and token):
  given a scripted server that waits for the CancelRequest and answers the BEGIN with `Error("57014")`, `Ready('I')`,
  asserts `DatabaseTimeoutException` (timeout) or `OperationCanceledException` (token), and that the connection is not
  broken; fails today because the BEGIN failure skips `AnsweredAsync` and breaks the connection.
- Behaviour (PostgreSQL 14 and 18), `Transactions` file: `Begin_commits_only_on_commit` (A2: an insert inside a
  transaction is invisible to a second connection until `CommitAsync`, absent after `RollbackAsync`, at every accepted
  isolation level) and `A_refused_begin_runs_no_statement` (A35: an internal seam substitutes `BEGIN ISOLATION LEVEL
  NOPE`; the caller gets the server's 42601 and the first command's INSERT is absent from a second connection).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/test.sh --project core "FullyQualifiedName~TransactionTests|FullyQualifiedName~CancellationTests"` and the
behaviour rows with `DARKRAISE_DATA_TESTS=Begin_ DARKRAISE_DATA_SERVERS=<file>` (servers up first).
Expected: the three unit tests and `A_refused_begin_runs_no_statement` fail; `Begin_commits_only_on_commit` passes
today and must still pass after Step 3.

- [ ] **Step 3: Implement**

1. `WritePipeline`: write the reset Query, then the Closes, then a pending BEGIN through `WriteParse`, `BeginBind` /
   `EndBind` with no values and `WriteExecute("", 0)`, then the statements and one `Sync` (C1). `RunAsync` passes
   `1 + (reset ? 1 : 0)`.
2. `PostgresRowReader`: remove `ReadBeginAsync`; `StartAsync` reads the BEGIN's ParseComplete, BindComplete and
   CommandComplete through `NextAsync`. A flag marks the BEGIN's answer as pending; while it is, `FailAsync` passes
   `statementIndex: null` and skips `StaleEntry`, and `StaleStatement` stays false. A BEGIN error then follows
   `FailAsync` (read to ReadyForQuery, `AnsweredAsync`, break on FATAL, `Finish`).
3. Correct the comments that count the BEGIN's ReadyForQuery; the internal seam for A35 is an `internal` hook on the
   connection that replaces the BEGIN text, used only by the behaviour suite through `InternalsVisibleTo` if it
   already reaches the driver, or else a test-only `PostgresSourceOptions` internal property.

- [ ] **Step 4: Run the tests to verify they pass**

Run the Step 2 commands. Expected: all pass, and `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"` passes.

- [ ] **Step 5: Commit**

`git commit -m "fix(data): send BEGIN in the statements' segment"` with the files above.

### Task 1b: Refuse commands after a failed BEGIN

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`CheckReady` or the command entry points)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`

**Interfaces:**
- Consumes: C1. Produces: C2.

**Items:** 74

**Depends on:** Task 1

- [ ] **Step 1: Write the failing test**

- `TransactionTests.cs::Commands_are_refused_until_the_failed_transaction_ends` (unit, a theory over "begin failed"
  (`Error("25001")`, `Ready('I')`) and "a statement ended it" (BEGIN ok, a statement answering `CommandComplete
  "COMMIT"`, `Ready('I')`)): asserts a following `ExecuteAsync` and `ExecuteBatchAsync` throw
  `InvalidOperationException` with C2's message and add no write; after `RollbackAsync` (no write) the next command
  runs; a `CommitAsync` that throws also ends the refusal; fails today because `CheckReady` ignores the transaction.

- [ ] **Step 2: Run the test to verify it fails**

Run: `tools/test.sh --project core Commands_are_refused_until_the_failed_transaction_ends`. Expected: FAIL.

- [ ] **Step 3: Implement**

Before a write, when `_transaction` is set, its BEGIN was sent and `TransactionStatus` is `I`, throw C2's
`InvalidOperationException`. `EndTransactionAsync`'s no-round-trip path at status `I` and `ForgetTransaction` end it.

- [ ] **Step 4: Run the test to verify it passes**

Run the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`. Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "fix(data): refuse commands after a failed BEGIN"`.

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
