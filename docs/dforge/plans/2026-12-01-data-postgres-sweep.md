# PostgreSQL driver sweep Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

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

**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-postgres-sweep`


**Parallelism:** sequential — inline execution
**Plan review:** 2026-12-01 — dforge:judge-opus — executability 14 / coherence 17 / coverage 18 / assumptions 16 (round 2)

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
- Behaviour rows run in the xUnit host after a Release build of `tests/Darkraise.Tests` (under the memory cap):
  `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-trait "Category=Database"`;
  a new behaviour test is registered in `tests/Darkraise.Data.Testing/BehaviourSuite.cs` as `Test(<Class>.<Method>, "postgres")`.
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
  `src/Darkraise/Data/Drivers/Postgres/LogText.cs`: `public static void Append(StringBuilder line, string value, int maxChars)`
  and `public static void AppendQuoted(StringBuilder line, string value, int maxChars)` (the value between `'`, its `'`
  doubled). Escapes per spec §2.2 #66; past `maxChars` appends `…(+<N> chars)` with N the characters left out.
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

- **C8 BEGIN seam.** `PostgresConnection.BeginTextForTests` (`internal string?`, default null): when set, the next
  `BeginTransactionAsync` on that connection records this text instead of the isolation level's BEGIN. Only the A35
  behaviour test sets it, on an unpooled connection (`Darkraise.Data.Testing` already has `InternalsVisibleTo`).

- **C9 count seam.** `PostgresConnection.LastExpectedReadyForTests` (`internal int`): the ReadyForQuery count the
  last `SendAsync` passed to the write pump, set before the send.
- **C10 normaliser seam.** `PostgresSourceOptions.ScramNormaliserForTests` (`internal Func<string, string?>?`, default
  null): copied by `PostgresSourceOptions.Snapshot()` like the other internal seams, and passed by `Authenticator` to
  `new ScramSha256(...)` as its `normaliser` argument when set.
- **C11 fake driver gates.** `FakeDriver.CloseGate` and `FakeDriver.ResetGate` (`TaskCompletionSource?`, default
  null): `CloseAsync` and `ResetAsync` await the gate's task when it is set.

## Assumptions (evidence)

- An error in any extended-query message makes the server discard messages until Sync, and a BEGIN inside an
  extended segment opens an explicit block (PostgreSQL protocol docs, Extended Query,
  https://www.postgresql.org/docs/current/protocol-flow.html#PROTOCOL-FLOW-EXT-QUERY; not fetched): unverified —
  Task 1 verifies it (A2, A35 against PostgreSQL 14 and 18).
- A batch ends with one Sync (`PostgresConnection.WritePipeline`, read 2026-12-01).
- The pool has no idle-count limit: `Release` closes a connection only once `_disposed` is set, and otherwise adds it
  to `_idle` (`ConnectionPool.cs:268-291`, read 2026-12-01); Task 5's reset case goes through disposal for that reason.
- `ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value)` names `value`; the property is named only through its
  `paramName` argument (`ThrowIfNegativeOrZero<T>(T value, string paramName)`, whose `paramName` defaults to the
  argument expression: `/usr/share/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.10/ref/net10.0/System.Runtime.xml:2011`,
  read 2026-12-01); Task 14 passes `nameof(<property>)`.
- `ScramSha256`'s constructor takes `Func<string, string?>? normaliser = null` (`ScramSha256.cs:55`) and `Authenticator`
  passes none (`Authenticator.cs:129-132`); C10 is the seam Task 13 adds.
- `Darkraise.Benchmarks.csproj:15` sets `<PublishAot>true</PublishAot>`, whose build runtimeconfig sets
  `IsDynamicCodeSupported` false (triage D, read 2026-12-01), and `BenchCommand.cs:211` writes
  `!RuntimeFeature.IsDynamicCodeSupported`; Task 20's child-process test verifies it.
- ROLLBACK and COMMIT go through `SimpleQueryAsync` (`PostgresConnection.cs:271`), so Task 9 drives the simple-query
  path with `RollbackAsync`.
- /tmp had 279 MB free of 8 GB on 2026-12-01 (`df -h /tmp`); see Global Constraints.

## Task index

1. Extended-protocol BEGIN in the statements' segment
2. Refuse commands after a failed BEGIN
3. Write pump read-ahead for writes that do not complete at once
4. Cancellation timer, caller token and drain source
5. Pool disposal awaits its background work
6. LogText escaping helper
7. Escaped and capped SQL and parameter values in log lines
8. Escaped and capped server text in exception messages
9. SQLSTATE validation, refused errors break the connection, notices always parsed
10. Startup message and server-parameter size bounds
11. Condition names for current SQLSTATEs
12. Errors left by an undisposed reader and by the return to idle
13. SCRAM normalisation warning and authentication documentation
14. Connection-string output and limit ranges
15. MessageWriter comment, cleared Bind and encoder exception
16. Driver test assertions: TLS roots, cancellation and address order
17. Reader test assertions and scripted-server failures
18. Behaviour-suite and isolation-scan tests
19. Debug allocation skips and an empty behaviour filter
20. Bench fixes
21. Tooling and CLAUDE.md
22. Closures, documentation check and end-of-epic CI

---

### Task 1: Extended-protocol BEGIN in the statements' segment

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`RunAsync`, `WritePipeline`, the `_begin` comments)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`StartAsync`, remove `ReadBeginAsync`, `FailAsync`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Transactions.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (registration)

**Interfaces:**
- Produces: C1 (Tasks 2 and 3 rely on it), C8 and C9 (C8 used only by this task's behaviour test; C9 by Tasks 1 and 3).

**Items:** 74, 36

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs::A_begin_error_surfaces_on_the_first_command` (unit): rewritten; given a pending BEGIN with one
  evicted prepared statement and a scripted answer `Error("25001")`, `Ready('I')`, asserts the single write holds, in
  order, the Close, `Parse` of `BEGIN ISOLATION LEVEL REPEATABLE READ`, `Bind`, `Execute`, the statement's messages and
  one `Sync`, and the caller gets `DatabaseServerException` 25001 with `OutcomeUnknown == false`; in a batch its
  `StatementIndex` is null; fails today because BEGIN is a simple Query `Q` written before the Closes.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs::The_send_counts_only_the_statements_ready` (unit): given a pending BEGIN with and without a
  pending reset, asserts `LastExpectedReadyForTests` (C9) after the send is `1` and `2` (C1); fails today because the
  count adds the BEGIN's term.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs::A_cancel_answering_the_pipelined_begin_is_a_timeout` (unit): a theory over timeout and token;
  given a scripted server that waits for the CancelRequest and answers the BEGIN with `Error("57014")`, `Ready('I')`,
  asserts `DatabaseTimeoutException` (timeout) or `OperationCanceledException` (token), and that the connection is not
  broken; fails today because the BEGIN failure skips `AnsweredAsync` and breaks the connection.
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/Transactions.cs::Begin_commits_only_on_commit` (integration): against
  PostgreSQL 14 and 18, at every isolation level the driver accepts, asserts an insert inside a transaction is invisible
  to a second connection until `CommitAsync` and absent after `RollbackAsync`; it passes today and must still pass after
  Step 3 (A2).
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/Transactions.cs::A_refused_begin_runs_no_statement` (integration):
  against PostgreSQL 14 and 18, with C8 set to `BEGIN ISOLATION LEVEL NOPE`, asserts the transaction's first command (an
  INSERT) throws `DatabaseServerException` with `SqlState == "42601"` and a second connection counts zero inserted rows;
  fails today because the simple-Query BEGIN fails alone and the INSERT commits in autocommit (A35).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TransactionTests|FullyQualifiedName~CancellationTests"` and the
behaviour rows with `DARKRAISE_DATA_TESTS=Begin_commits_only_on_commit,A_refused_begin_runs_no_statement DARKRAISE_DATA_SERVERS=<file>` (servers up first).
Expected: the test projects do not compile, since C8 and C9 do not exist yet. Add C8 and C9 as bare properties first
(C9 set where the count is passed, C8 read nowhere yet), then run again: the three unit tests and
`A_refused_begin_runs_no_statement` fail; `Begin_commits_only_on_commit` passes today and must still pass after Step 3.

- [ ] **Step 3: Implement**

1. `WritePipeline`: write the reset Query, then the Closes, then a pending BEGIN through `WriteParse`, `BeginBind` /
   `EndBind` with no values and `WriteExecute("", 0)`, then the statements and one `Sync` (C1). `RunAsync` passes
   `1 + (reset ? 1 : 0)`.
2. `PostgresRowReader`: remove `ReadBeginAsync`; `StartAsync` reads the BEGIN's ParseComplete, BindComplete and
   CommandComplete through `NextAsync`. A flag marks the BEGIN's answer as pending; while it is, `FailAsync` passes
   `statementIndex: null` and skips `StaleEntry`, and `StaleStatement` stays false. A BEGIN error then follows
   `FailAsync` (read to ReadyForQuery, `AnsweredAsync`, break on FATAL, `Finish`).
3. Correct the comments that count the BEGIN's ReadyForQuery. Add C9's `LastExpectedReadyForTests`, set in the private
   `SendAsync` before it calls the pump. Add C8's `BeginTextForTests`; the A35 test opens an
   unpooled source, casts the connection to `PostgresConnection`, sets `BEGIN ISOLATION LEVEL NOPE`, and registers
   both behaviour tests in `BehaviourSuite.cs`.

- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 commands. Expected: all pass, and `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"` passes.

- [ ] **Step 5: Commit**

`git commit -m "fix(data): send BEGIN in the statements' segment"` with the files above.

### Task 2: Refuse commands after a failed BEGIN

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`CheckReady` or the command entry points, `EndTransactionAsync`, `ForgetTransaction`)
- Modify: `src/Darkraise/Data/README.md` (the **Cancellation.** paragraph)
- Modify: `docs/dforge/specs/2026-11-30-data-postgres-driver-design.md` (§3.3's "the BEGIN is a simple Query" sentence and the 25P02 sentence)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`

**Interfaces:**
- Consumes: C1. Produces: C2.

**Items:** 74

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs::Commands_are_refused_until_the_failed_transaction_ends` (unit): a theory over
  "begin failed" (the BEGIN answered `Error("25001")`, `Ready('I')`), "begin cancelled" (a 1 s command timeout; the
  server waits for the CancelRequest and answers `Error("57014")`, `Ready('I')`; the caller got
  `DatabaseTimeoutException`) and "a statement ended it" (BEGIN answered, the statement answered
  `CommandComplete "COMMIT"`, `Ready('I')`); asserts a following `ExecuteAsync` and
  `ExecuteBatchAsync` each throw `InvalidOperationException` whose message equals C2's text and that the scripted
  server received no further bytes; after `RollbackAsync` (no write) the next command runs; in a second connection the
  same state ended by a `CommitAsync` that throws also lets the next command run; fails today because `CheckReady`
  ignores the transaction and the command runs in autocommit (A3, A36).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Commands_are_refused_until_the_failed_transaction_ends`
Expected: FAIL (no exception is thrown).

- [ ] **Step 3: Implement**

1. Before any write of `ExecuteAsync` and `ExecuteBatchAsync`: when `_transaction` is set, its BEGIN was sent, and
   `TransactionStatus` is `I`, throw C2's `InvalidOperationException`. Nothing is written and the connection is not
   broken.
2. The refusal ends when the transaction ends: `EndTransactionAsync`'s no-round-trip path at status `I` (rollback, or a
   commit that throws) and `ForgetTransaction` clear the transaction, as today.
3. README **Cancellation.** paragraph: after "until the transaction is rolled back", add that a transaction whose BEGIN
   failed or was cancelled, or which a statement ended, refuses every command with `InvalidOperationException` until
   `RollbackAsync`. Driver spec §3.3: replace "the BEGIN is a simple Query" with the C1 order (reset Query, Closes,
   BEGIN as Parse/Bind/Execute, statements, one Sync), and add the refusal to its 25P02 sentence.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core Commands_are_refused_until_the_failed_transaction_ends`, then
`tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs
git add -f docs/dforge/specs/2026-11-30-data-postgres-driver-design.md
git commit -m "fix(data): refuse commands after a failed BEGIN"
```

### Task 3: Write pump read-ahead for writes that do not complete at once

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/WritePump.cs` (`SendAsync`, `PumpAsync`, the header comment)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (the startup message's `SendAsync` call in `StartAsync`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/BatchTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`

**Interfaces:**
- Consumes: C1 (the ReadyForQuery count `RunAsync` passes), C9.

**Items:** 32

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/BatchTests.cs::A_small_pipeline_with_a_large_answer_does_not_deadlock` (unit): given a
  scripted server with `ReceiveBufferSize = SendBufferSize = 4096`, a client with `SocketBufferSize = 4096` and
  `Command Timeout=0`, and a batch whose pipeline is 48 to 64 KiB (assert the size inside the test from the writer's
  byte count) and whose first statement's scripted answer is 2 MiB of DataRows, asserts the batch and the reading of
  every row complete within 10 s (`Task.WhenAny` against a 10 s delay; the delay winning fails the test); fails today
  (and at `2c92ba388`) because a write of at most 64 KiB gets no read-ahead and both sides block on their sends (A8).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs::A_transaction_first_command_completes_through_the_pump` (unit): a theory over
  "no reset" and "reset pending" (a pooled connection returned once, so its next pipeline carries the reset Query):
  with 4 KiB buffers on both sides and a pending BEGIN, the transaction's first command is a batch of two
  statements: the first small, the second carrying one 56 KiB text parameter (so the pipeline is 56 to 60 KiB, larger
  than both buffers together); the script sends the first statement's 2 MiB answer as soon as it has read that
  statement's Execute, before reading the rest of the pipeline; asserts the command completes within 10 s and `LastExpectedReadyForTests` (C9) equals the
  `1 + reset` ReadyForQuery messages the script sends; fails today because the write blocks without read-ahead (A32;
  a count one too high would make the read-ahead wait past the last ReadyForQuery and hang).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~A_small_pipeline_with_a_large_answer|FullyQualifiedName~A_transaction_first_command_completes"`
Expected: FAIL on the 10 s bound.

- [ ] **Step 3: Implement**

1. `WritePump.SendAsync`, the `bytes.Length <= PartSize` branch: start the single write as today; when it completed
   synchronously, return as today (no allocation). When it did not and `expectedReady > 0`, hand the started write to
   `PumpAsync`, which runs its read-ahead loop while that write is pending, with the same stop rule
   (`ReadyAhead >= expectedReady || !CanReadAhead`), and bound the result with `BoundAsync` as the large path does.
   `expectedReady == 0` keeps `BoundAsync(write.AsTask(), ...)`.
2. `PumpAsync` accepts an already-started write for its first part; the multi-part path is unchanged.
3. `StartAsync` sends the startup message with `expectedReady: 0`: its reads rely on the connect token, which an
   adopted read does not observe. Pipelines, `SimpleQueryAsync` and `RefuseCopyAsync` keep their counts.
4. Rewrite the header comment's cannot-deadlock claim so it holds for a write of any size.

- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`.
Expected: PASS, including `BatchTests`' existing pump tests.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/WritePump.cs src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs tests/Darkraise.Tests/Data/Drivers/Postgres/BatchTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs
git commit -m "fix(data): read ahead when a small write blocks"
```

### Task 4: Cancellation timer, caller token and drain source

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/Cancellation.cs` (`CommandCancellation.OnTimer`, made `internal`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`ReadAsync`, `NextResultAsync`, `DisposeAsync`'s drain)
- Modify: `src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs` (C7)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs`

**Interfaces:**
- Produces: C7 (used only inside this task).

**Items:** 59, 35, 41, 42

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs::A_stale_timer_callback_does_not_cancel_a_wait_without_timeout` (unit): given a
  `CommandCancellation` with `Begin(10 ms)`, `Arm`, an immediate `Disarm` (the timer stops before it fires), a 20 ms
  wait so the old deadline passes, then `Begin(Timeout.InfiniteTimeSpan)`, `Arm`, and a direct call of `OnTimer()`, asserts the options' `BeforeCancelSend` hook was never invoked; fails today
  (and at `2c92ba388`) because `OnTimer` compares the previous wait's `_deadline` and fires (A4).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs::A_cancelled_token_stops_a_read_served_from_the_buffer` (unit): given three
  DataRows, CommandComplete and ReadyForQuery scripted in one chunk, one row read, then the caller's token cancelled,
  asserts the next `ReadAsync(token)` throws `OperationCanceledException`, no CancelRequest reached the server, and
  after the reader is disposed the connection runs `SELECT 1`; fails today because a buffered message never consults
  the token (A5).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs::Disposing_a_fully_read_reader_allocates_nothing` (unit): given one warm-up
  command whose reader is disposed, then a second command read until `ReadAsync` returns false over a scripted stream
  whose ReadyForQuery arrives in the same chunk as the CommandComplete, asserts
  `GC.GetAllocatedBytesForCurrentThread()` around `await reader.DisposeAsync()` differs by 0; the test starts with
  `Assert.SkipWhen` on `typeof(DatabaseSource).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true`,
  naming `tools/test.sh --project core -c Release Disposing_a_fully_read_reader_allocates_nothing`; fails today because
  every dispose allocates a `CancellationTokenSource` (A9).

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs::Idle_rule_order`**

- Add the case `"slow"`: the server sends one DataRow, then waits for a CancelRequest, then sends `Error("57014")` and
  `Ready('I')`; `Cancellation Timeout = 500 ms`, default `MaxDrainBytes`, command `Timeout = TimeSpan.Zero`; asserts
  what the "cancelled" case asserts (the reader is disposed in under 2 s, exactly one cancel arrived, the same session
  runs `SELECT 1`, no session was replaced). It passes today; it pins the drain's time bound (#42) and must still pass
  after Step 3 moves the source's creation. Mutation it catches: deleting `CancelAfter(bound)` makes it time out.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core -c Release "FullyQualifiedName~A_stale_timer_callback|FullyQualifiedName~A_cancelled_token_stops|FullyQualifiedName~Disposing_a_fully_read_reader|FullyQualifiedName~Idle_rule_order"`
Expected: the three new tests FAIL; every `Idle_rule_order` case passes.

- [ ] **Step 3: Implement**

1. `CommandCancellation.OnTimer`: return at once when `_timeout == Timeout.InfiniteTimeSpan`. Do not set `_deadline` to
   `long.MaxValue`: the re-arm path would pass `Timer.Change` an out-of-range value inside the callback.
2. `MessageReader.HasBufferedMessage` (C7): true when the header and the whole body of the next message are in the
   buffer.
3. `PostgresRowReader`: a `_draining` flag set for the duration of the dispose's drain. `ReadAsync` and
   `NextResultAsync` call `cancellationToken.ThrowIfCancellationRequested()` at entry when `_draining` is false; the
   drain's own cancel path is unchanged.
4. `DisposeAsync`'s drain consumes buffered messages without a `CancellationTokenSource`; at the first message that is
   not buffered it creates the source and calls `CancelAfter(bound)`. Bytes consumed before that still count toward
   `MaxDrainBytes`. No source is reused (`TryReset` races like #59).

- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`.
Expected: PASS in Release; in Debug the allocation test reports skipped.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Cancellation.cs src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs
git commit -m "fix(data): stale timer, buffered token and drain source"
```

### Task 5: Pool disposal awaits its background work

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs` (`Return`, `Release`, `Prune`, `BringToIdleAsync`, `DisposeAsync`)
- Modify: `tests/Darkraise.Tests/Data/Drivers/Pooling/FakeDriver.cs` (a close gate)
- Test: `tests/Darkraise.Tests/Data/Drivers/Pooling/ConnectionPoolTests.cs`

**Interfaces:**
- Produces: C11 (used only inside this task).

**Items:** 38

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Pooling/ConnectionPoolTests.cs::Disposal_awaits_background_closes` (unit): a theory over two cases,
  each with `FakeDriver.CloseGate` (C11) set. "Eviction": a rented connection marked broken and returned, so `Return`
  starts `EvictAsync`, whose close waits on the gate. "Reset then close": `FakeDriver.ResetGate` set, a rented
  connection returned so `BringToIdleAsync` waits on the reset; `pool.DisposeAsync()` starts, then the reset gate opens,
  so `Release` sees `_disposed` and starts the gated close. In both, with the idle list empty, assert the disposal task
  is not completed 200 ms after the close is pending, and after the close gate opens it completes with
  `driver.Open == 0` and `pool.Open == 0`; fails today because `DisposeAsync` awaits only its own idle-list closes,
  and the idle list is empty (A34).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Disposal_awaits_background_closes`
Expected: FAIL (disposal completes while the close is held).

- [ ] **Step 3: Implement**

1. `FakeDriver.CloseGate` and `ResetGate` (C11).
2. `ConnectionPool`: a `HashSet<Task>` under `_gate` holds each task `Return` (`EvictAsync`, `BringToIdleAsync`),
   `Release` (`CloseAsync`) and `Prune` (`CloseAllAsync`) start; each task removes itself when it completes.
3. `BringToIdleAsync` awaits the close its `Release` starts instead of discarding it.
4. `DisposeAsync`: after closing the idle connections, await `Task.WhenAll` of a snapshot of the set, then dispose the
   metrics. Work started by a rent that returns after disposal is not tracked (driver spec §3.4).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Pooling"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs tests/Darkraise.Tests/Data/Drivers/Pooling/FakeDriver.cs tests/Darkraise.Tests/Data/Drivers/Pooling/ConnectionPoolTests.cs
git commit -m "fix(data): await background closes on pool disposal"
```

### Task 6: LogText escaping helper

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/LogText.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs`

**Interfaces:**
- Produces: C3.

**Items:** 66

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs::Escapes_line_breaks_controls_and_bidi_marks` (unit): a theory; given
  `"a\\b"`, `"a\rb"`, `"a\nb"`, `"a\tb"`, `"\u0001"`, `"\u007f"`, `"\u0085"`, `"\u2028"`, `"\u2029"`, `"\u202E"`, `"\u2066"`,
  `"it's"`, asserts `Append(line, value, 100)` appends `a\\b`, `a\rb`, `a\nb`, `a\tb`, `\u0001`, `\u007F`, `\u0085`,
  `\u2028`, `\u2029`, `\u202E`, `\u2066` (backslash and four upper-case hex digits) and `it's` unchanged; fails today
  because `LogText` does not exist.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs::Caps_without_splitting_a_surrogate_pair` (unit): given 10,000 `x` with
  `maxChars` 256, asserts the output is 256 `x` followed by `…(+9744 chars)`; given 255 `x` then `"😀"` with `maxChars`
  256, asserts the output is the 255 `x` then `…(+2 chars)`; fails today because `LogText` does not exist.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs::Quoted_values_double_their_quotes` (unit): asserts the quoted form used for a
  parameter value turns `it's` into `it''s`, while `Append` (SQL) leaves `'` as written; fails today because `LogText`
  does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core LogTextTests`
Expected: build FAIL (`LogText` is not defined).

- [ ] **Step 3: Implement**

1. `internal static class LogText` per C3, file-scoped namespace `Darkraise.Data.Drivers.Postgres`, with
   `Append(StringBuilder line, string value, int maxChars)` and `AppendQuoted(StringBuilder line, string value, int maxChars)`
   (writes `'`, the value with `'` doubled, `'`).
2. Escapes per spec §2.2 #66: `\` → `\\`; CR, LF, TAB → `\r`, `\n`, `\t`; every other `char.IsControl` character,
   U+2028, U+2029, U+202A-U+202E and U+2066-U+2069 → `\uXXXX`. `maxChars` counts input characters; the cut never
   splits a surrogate pair, and N in `…(+N chars)` is the number of input characters left out.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core LogTextTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/LogText.cs tests/Darkraise.Tests/Data/Drivers/Postgres/LogTextTests.cs
git commit -m "feat(data): add an escaping helper for log text"
```

### Task 7: Escaped and capped SQL and parameter values in log lines

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/DriverLog.cs` (`Executing`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs` (`AppendForLog`)
- Modify: `src/Darkraise/Data/README.md` (a new **Logging.** paragraph after **Limits.**)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- Consumes: C3, C4.

**Items:** 66

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::Logged_values_and_sql_cannot_forge_lines` (unit): given `Log Parameters=true`,
  a Debug-level capturing logger, SQL `"SELECT $1,\n$2"` and text parameters `"x'\r\n2026-12-01 [ERR] forged\u2028\u202E"`
  and a 10,000-character value, asserts the `Executing` line contains no CR, LF, U+2028 or U+202E, contains `\n` and
  `x''\r\n2026-12-01`, and that the long value appears as at most 256 characters plus `…(+9744 chars)`; and that a
  5,000-character SQL logs as 4,096 characters plus `…(+904 chars)`; fails today because SQL and values are appended raw
  and whole (A13, its `Executing` sink).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Logged_values_and_sql_cannot_forge_lines`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `DriverLog.Executing`: append the SQL through `LogText.Append(line, sql, 4096)` (C4).
2. `PostgresParameterWriter.AppendForLog`: append a text value through `LogText.AppendQuoted(line, value, 256)`; other
   kinds keep their bounded forms.
3. README **Logging.** paragraph: SQL and text parameter values are escaped (line breaks, controls, bidirectional marks)
   and capped at 4,096 and 256 characters, with the omitted count; SQL was logged whole before.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServerErrorTests|FullyQualifiedName~LogTextTests"`
Expected: PASS, including `Logs_carry_no_secret`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/DriverLog.cs src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs
git commit -m "fix(data): escape and cap SQL and values in logs"
```

### Task 8: Escaped and capped server text in exception messages

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs` (`Build`, `ConnectFailure`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (the three getter failures' column name)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- Consumes: C3, C4.

**Items:** 65

**Depends on:** Task 6

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::Server_text_in_messages_is_escaped_and_capped` (unit): a theory over a
  command error and a connect failure; given an ErrorResponse with `S` of 10,000 characters holding `\r\n`, no `V`, a
  constraint name `"c\r\nforged"`, a table name of 300 characters, and, under `Include Error Detail=true`, `M` and `D`
  of 10,000 characters holding `\u2028`, asserts `DatabaseServerException.Message` (and the connect failure's message)
  contains no CR, LF, U+2028 or bidirectional control, the severity shows 32 characters plus `…(+`, the table name 128
  plus `…(+`, the message and detail 4,096 plus `…(+`, while `ConstraintName`, `MessageText` and `Detail` keep the raw
  values; fails today because the fields enter the message raw (A13).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::Getter_failures_escape_the_column_name` (unit): given a RowDescription whose
  column name is `"a\r\nb"` followed by 200 `x`, asserts the `InvalidCastException` of `GetInt32` on a NULL, of
  `GetString` on an `int4`, and of an out-of-range read carry `a\r\nb` escaped and the name capped at 128 characters;
  fails today because the name is written raw.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Server_text_in_messages|FullyQualifiedName~Getter_failures_escape"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `ServerErrors`: write `S` and an unrecognised `V` (32), the schema, table, column and constraint names (128 each)
   and, under Include Error Detail, `Message` and `Detail` (4,096 each) through `LogText.Append` (C4). Structured
   properties keep the raw values.
2. `PostgresRowReader`: the three getter failures write the column name through `LogText.Append(…, 128)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~ServerErrorTests|FullyQualifiedName~ReaderTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs
git commit -m "fix(data): escape and cap server text in messages"
```

### Task 9: SQLSTATE validation, refused errors break the connection, notices always parsed

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/Protocol/ErrorFields.cs` (`Parse`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`FailAsync`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (the reset read, the simple-query path, `StartAsync`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs` (`ReadRequestAsync`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/DriverLog.cs` (`Notice`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- Consumes: C3, C4.

**Items:** 65, 31

**Depends on:** Task 1, Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::A_malformed_sqlstate_is_a_protocol_error_that_breaks_the_connection` (unit):
  a theory over the codes `"4"`, `"42P0\n"`, `"abcde"` and 40 `x`, and over the phases startup (`OpenAsync`, the
  error before AuthenticationOk), command (`ExecuteAsync`, `FailAsync`), reset read (a pooled connection's second
  rent's `ExecuteAsync`), simple query (`RollbackAsync` of a transaction whose BEGIN was sent), and a NoticeResponse
  with the same malformed `C` between two DataRows; asserts `DatabaseProtocolException` whose message holds the value
  escaped (`42P0\n` as the characters `\` `n`) and capped at 16 characters, and that the connection is broken: pooled,
  a second rent gets a different session; unpooled, `IsBroken` is true (startup: the open fails); fails today because
  `Parse` accepts any code.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::An_unknown_v_severity_is_an_ordinary_server_error` (unit): given
  `S` `ERROR`, `V` `BOGUS`, `C` `42601`, asserts `DatabaseServerException` with `SqlState == "42601"` and the connection
  is not broken; given `S` `FATAL` and `V` `BOGUS`, asserts the connection is broken; fails today if `V` decides fatality
  alone (assert it fails at Step 2; if it passes, keep it as the guard of this rule and say so in the commit body).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::A_malformed_notice_breaks_the_connection_without_a_logger` (unit): given
  `Logger = null` and a NoticeResponse with no terminator between two DataRows, asserts `ReadAsync` throws
  `DatabaseProtocolException` and the connection `IsBroken`; fails today because `Notice` parses only under a Debug
  logger (A14).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::The_notice_line_escapes_its_severity` (unit): given a Debug
  capturing logger and a well-formed notice whose `S` is `"WARN\r\nforged"` with no `V`, asserts exactly one notice
  line, containing `WARN\r\nforged` as escaped characters and no CR or LF; fails today because the severity is
  written raw (A13, its notice sink).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~A_malformed_sqlstate|FullyQualifiedName~An_unknown_v_severity|FullyQualifiedName~A_malformed_notice|FullyQualifiedName~The_notice_line_escapes"`
Expected: FAIL for all but possibly `An_unknown_v_severity_is_an_ordinary_server_error`.

- [ ] **Step 3: Implement**

1. `ErrorFields.Parse`: `C` must be five characters of `0-9A-Z`; otherwise throw `DatabaseProtocolException` whose
   message carries the value through `LogText.Append(…, 16)`. An unrecognised `V` is accepted: it is not fatal unless
   `S` reads `FATAL` or `PANIC`.
2. Every path that parses an ErrorResponse or NoticeResponse breaks the connection when the parse throws:
   `FailAsync` (which reads the BEGIN's answer since Task 1), the reset read, the simple-query path, `StartAsync`, and
   `Authenticator.ReadRequestAsync`.
3. `DriverLog.Notice`: call `ReadErrorFields()` before the level check (Decision 17), and write `S` or an
   unrecognised `V` through `LogText.Append(…, 32)` (C4).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Protocol/ErrorFields.cs src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs src/Darkraise/Data/Drivers/Postgres/DriverLog.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs
git commit -m "fix(data): validate SQLSTATE and always parse notices"
```

### Task 10: Startup message and server-parameter size bounds

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs` (`CheckHeader`, a startup flag, `MaxStartupMessageBytes`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`StartAsync` clears the flag at its ReadyForQuery; `RecordParameter`, `MaxServerParameterBytes`)
- Modify: `src/Darkraise/Data/README.md` (the **Limits.** paragraph)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs`

**Interfaces:**
- Produces: C5 (used only inside this task and the README).

**Items:** 67

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs::A_large_message_before_the_first_ready_is_refused` (unit): a theory over a
  65 KiB ErrorResponse sent before AuthenticationOk and a 65 KiB ParameterStatus sent between AuthenticationOk and the
  first ReadyForQuery; asserts `DatabaseProtocolException` whose message names `MaxStartupMessageBytes` as a fixed
  protocol bound (not a `DatabaseLimits` property); fails today because `CheckHeader` applies only `MaxMessageBytes`.
- `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs::The_startup_bound_ends_at_the_first_ready` (unit): given a reader in its
  startup phase, a ReadyForQuery, then a 65 KiB DataRow, asserts the DataRow is read; and before the ReadyForQuery a
  65 KiB message is refused; fails today because there is no startup phase (A10).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs::Retained_server_parameters_are_bounded_in_bytes` (unit): a theory; given
  a startup that sends, besides the scripted server's own parameters, 33 ParameterStatus messages named `p00`..`p32`
  with 8,192-byte ASCII values (270,435 bytes of names and values), asserts the open fails with
  `DatabaseProtocolException` naming the retained server parameters' size; given 30 such messages (245,850 bytes),
  asserts the open succeeds; the count cap (1,024) is not reached; fails today because only the count is capped (A11).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~A_large_message_before_the_first_ready|FullyQualifiedName~The_startup_bound_ends|FullyQualifiedName~Retained_server_parameters_are_bounded"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `MessageReader.MaxStartupMessageBytes` (C5) and a startup flag, set when the reader is created and cleared by
   `StartAsync` where it reads ReadyForQuery; `CheckHeader` refuses a larger message while the flag is set, through
   `BackendMessage.LimitExceeded` with a message naming the fixed bound.
2. `PostgresConnection.MaxServerParameterBytes` (C5): `RecordParameter` sums the retained names' and values' lengths
   (UTF-8 bytes as received on the wire) and throws `DatabaseProtocolException` past
   it, as the count cap does.
3. README **Limits.**: name both constants and their values as fixed protocol bounds.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs
git commit -m "fix(data): bound startup and server parameter sizes"
```

### Task 11: Condition names for current SQLSTATEs

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/ErrorCodes.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs` (`Condition`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- None.

**Items:** 30

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs::Current_codes_have_condition_names` (unit): a theory; asserts
  `ServerErrors.Condition` renders `25P04` as `transaction_timeout`, `2203G` as
  `sql_json_item_cannot_be_cast_to_target_type`, `428C9` as `generated_always`, `55P04` as
  `unsafe_new_enum_value_usage`, and `2203Z` as `2203Z (data_exception class)`; fails today because the table lacks
  them and an unknown code renders `unknown condition` (A15).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Current_codes_have_condition_names`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Fetch `src/backend/utils/errcodes.txt` of `REL_18_STABLE`
   (https://raw.githubusercontent.com/postgres/postgres/REL_18_STABLE/src/backend/utils/errcodes.txt) and add every
   code it lists that `ErrorCodes` lacks, with its condition name; record the fetch date in the commit body. Triage B's
   list (class 22 SQL/JSON codes, `22013`, `2200H`, `25P03`, `25P04`, `428C9`, `55P04`, `58P03`) is the expected set,
   to be confirmed against the file.
2. `ServerErrors.Condition`: an unknown code whose class (`code[..2] + "000"`) is known renders
   `<code> (<class name> class)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core ServerErrorTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/ErrorCodes.cs src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs
git commit -m "fix(data): name current SQLSTATEs and unknown codes"
```

### Task 12: Errors left by an undisposed reader and by the return to idle

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs` (`ReturnToIdleAsync`, the unpooled `DisposeAsync`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/DriverLog.cs` (`StatementsRolledBack`, `ReturnFailed`)
- Modify: `src/Darkraise/Data/Drivers/RowReader.cs` (`DisposeAsync` remarks)
- Modify: `src/Darkraise/Data/README.md` (a new **Readers.** paragraph)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs`

**Interfaces:**
- Consumes: `ServerErrors.Condition` (Task 11). Produces: C6 `StatementsRolledBack`.

**Items:** 46, 47, 37

**Depends on:** Task 9, Task 11

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs::An_undisposed_fully_read_reader_keeps_its_connection` (unit): a theory over
  pooled (`MaximumPoolSize = 1`) and unpooled; the server answers `SELECT many` with rows, `CommandComplete "INSERT 0 1"`,
  `Error("23505")`, `Ready('I')`; the client reads until `ReadAsync` returns false and disposes the connection without
  disposing the reader; asserts the dispose throws nothing and the capturing logger holds one Warning equal to C6's
  `StatementsRolledBack` text with `23505 (unique_violation)`; pooled: the next rent runs `SELECT 1` and
  `server.Sessions.Count == 1`; unpooled: the capturing logger and the scripted server append to one shared list, and the Warning's index is
  below the Terminate's; fails today because the pooled path logs
  only the type and breaks the connection, and the unpooled path never reads the error (A6).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs::A_failed_rollback_on_return_names_its_sqlstate` (unit): given a pooled
  connection returned inside a transaction whose ROLLBACK the server answers with `Error("57P01")`, asserts the
  `ReturnFailed` log line contains `57P01 (admin_shutdown)`; fails today because the line names only the exception type
  (A33).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs::Next_result_surfaces_the_statements_end_error` (unit): with the answer of
  `Dispose_throws_a_server_error_read_after_every_result`, after `ReadAsync` returns false asserts `NextResultAsync`
  throws `DatabaseServerException` with `SqlState == "23505"` and the reader's `DisposeAsync` then throws nothing; it
  pins the README's advice (A7). It passes today; Step 2 confirms it, and the mutation it catches is a dispose that
  rethrows an error already surfaced.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~An_undisposed_fully_read_reader|FullyQualifiedName~A_failed_rollback_on_return|FullyQualifiedName~Next_result_surfaces"`
Expected: the first two FAIL; `Next_result_surfaces_the_statements_end_error` passes.

- [ ] **Step 3: Implement**

1. `ReturnToIdleAsync`: wrap only `reader.DisposeAsync()` in a catch filtered on `DatabaseServerException` while the
   connection is not broken; log `DriverLog.StatementsRolledBack` (C6, the SQLSTATE and `ServerErrors.Condition`) and
   keep the connection. The transaction check and `ForgetTransaction` that follow still run.
2. The unpooled `DisposeAsync`: an active reader whose last result was read to its end is disposed the same way before
   Terminate; any other active reader is left to Terminate.
3. `DriverLog.ReturnFailed`: for a `DatabaseServerException` write its SQLSTATE and condition; keep the type name for
   any other exception.
4. `RowReader.DisposeAsync` remarks and the README **Readers.** paragraph: dispose a reader before its connection (an
   undisposed reader's statements'-end error is only logged); inside `await using` a rethrown statements'-end error
   replaces an exception the block threw; calling `NextResultAsync` until it returns false raises it inside the block.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers"`
Expected: PASS, including `DriverDocumentationTests`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs src/Darkraise/Data/Drivers/Postgres/DriverLog.cs src/Darkraise/Data/Drivers/RowReader.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs
git commit -m "fix(data): keep and log an undisposed reader's error"
```

### Task 13: SCRAM normalisation warning and authentication documentation

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs` (`Normalise`, an internal `NotNormalised` flag)
- Modify: `src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs` (the SCRAM path; the header comment, #62)
- Modify: `src/Darkraise/Data/Drivers/Postgres/DriverLog.cs` (`PasswordNotNormalised`)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs` (C10)
- Modify: `src/Darkraise/Data/README.md` (the **TLS.** paragraph, #64; the normalisation sentence, #50)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs`

**Interfaces:**
- Produces: C6 `PasswordNotNormalised` and C10 (both used only inside this task).

**Items:** 50, 58, 23, 62, 64

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs::An_unnormalisable_password_is_logged_without_its_text` (unit): given the
  scripted SCRAM server, the password `"ﬁü"` (only non-ASCII characters), C10 set to a normaliser that throws
  `PlatformNotSupportedException`, and a capturing logger, asserts exactly one Warning whose text equals C6's
  `PasswordNotNormalised` and contains neither `ﬁ` nor `ü`; fails today because the fallback logs nothing (A17).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs::Non_ascii_passwords_are_normalised_to_nfkc` (unit): starts with
  `Assert.SkipUnless(CanNormalise(), "this runtime cannot normalise (InvariantGlobalization)")`, then makes the NFKC
  assertion now guarded inside `Non_ascii_passwords_are_normalised_when_possible`; the original test keeps its fallback
  assertions unconditionally; fails today because the test does not exist, and on an invariant host the old test
  reports a pass (A18).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~An_unnormalisable_password|FullyQualifiedName~Non_ascii_passwords"`
Expected: build FAIL or FAIL for the new tests.

- [ ] **Step 3: Implement**

1. `ScramSha256`: set `NotNormalised` when `Normalise` falls back for `PlatformNotSupportedException` or a null result
   (not for invalid UTF-16, which `Encode` refuses). Add C10 and pass it from `Authenticator` to the constructor.
2. `Authenticator`: after the exchange starts, when `NotNormalised`, call `DriverLog.PasswordNotNormalised` (Warning,
   C6 text, no password content). Header comment: every failure is a `DatabaseConnectionException` with `IsTransient`
   false, except a server error PostgreSQL defines as passing, and a NegotiateProtocolVersion or a malformed message,
   which are `DatabaseProtocolException` (#62).
3. README: correct the sentence claiming the server falls back to the unnormalised password: an unnormalised password
   works only when it already equals its SASLprep form, and the driver applies NFKC only, so a password SASLprep would
   change otherwise (a soft hyphen, a non-ASCII space) does not authenticate until #75. Add the #64 paragraph after
   **TLS.**: with `Disable`, `Prefer` or `Trust Server Certificate=true` whoever answers chooses the password method;
   a cleartext password goes to any TLS endpoint when validation is off, MD5 is answered without TLS, and a SCRAM
   exchange can be relayed or guessed offline; `Require` with a validated certificate avoids all three; `Require Auth`
   (#76) and `Channel Binding` (#77) are the later fix (A16).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core AuthenticationTests`
Expected: PASS (the NFKC test passes on this host, which can normalise).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs src/Darkraise/Data/Drivers/Postgres/DriverLog.cs src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs
git commit -m "fix(data): warn when a SCRAM password is not normalised"
```

### Task 14: Connection-string output and limit ranges

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs` (`Append`'s quote rule, `Format`, `Validate`)
- Modify: `src/Darkraise/Data/Drivers/DatabaseLimits.cs` (the seven `init` setters)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs`

**Interfaces:**
- None.

**Items:** 19, 21, 45, 61, 20

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs::ToString_never_prints_a_sub_second_timeout_as_zero` (unit): given
  `CommandTimeout = 500 ms`, asserts `ToString()` contains `Command Timeout=1` and the re-parsed `CommandTimeout` is
  1 s; fails today because the seconds are truncated to 0 (A19).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs::Connection_idle_lifetime_is_not_a_timer` (unit): asserts
  `Connection Idle Lifetime=5000000` parses and validates, and `Connection Pruning Interval=5000000` still throws
  `ArgumentException`; fails today because the idle lifetime is checked against the timer range (A20).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs::Limits_refuse_values_below_one` (unit): a theory over the seven
  `DatabaseLimits` properties and the values 0 and -1; asserts `ArgumentOutOfRangeException` whose `ParamName` equals
  the property's name, and that 1 and `int.MaxValue` are accepted; fails today because the
  setters accept anything (A21).

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs::ToString_round_trips_every_other_option`**

- Add `Search Path="=s"` and `Application Name="=x"`; asserts the re-parsed `SearchPath == "=s"` and
  `ApplicationName == "=x"`; fails today because `ToString` writes `Search Path==s`, which parses as a keyword (A19).

- [ ] **Step 1c: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs::A_uri_password_holding_a_delimiter_is_not_echoed`**

- Add an `expectedPassword` column: row 1 (`postgresql://u:S3c?r3t=1@h/app`) expects `"S3c?r3t=1"`, rows 2-4 expect
  null; a null row asserts `ArgumentException` whose message does not contain `r3t`, a non-null row parses and asserts
  `Password` equals it; the try/catch goes. It passes today; the mutation it catches is a parser that refuses row 1
  (#20).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ConnectionStringTests`
Expected: the three new tests and the `=` rows FAIL; the URI test passes.

- [ ] **Step 3: Implement**

1. `PostgresSourceOptions.Append`: also quote a value whose first character is `=`.
2. `Format`: write `(long)Math.Ceiling(span.TotalSeconds)`; the `ToString` XML documentation says sub-second timeouts
   round up to whole seconds (Decision 16).
3. `Validate`: `Connection Idle Lifetime` uses `NotNegative`, not `TimerBound` (Decision 15).
4. `DatabaseLimits`: each of the seven setters is
   `init { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(<property>)); field = value; }` with its current default
   (Decision 7); no cross-property rule.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers"`
Expected: PASS (no existing test sets a limit below 1).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs src/Darkraise/Data/Drivers/DatabaseLimits.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs
git commit -m "fix(data): round-trip options and range-check limits"
```

### Task 15: MessageWriter comment, cleared Bind and encoder exception

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/Protocol/MessageWriter.cs` (the class comment, `Clear`, `TextBytes`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageWriterTests.cs`

**Interfaces:**
- None.

**Items:** 17, 24

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageWriterTests.cs::A_cleared_writer_has_no_open_bind` (unit): given `BeginBind` with one
  parameter and `WriteBindValue(-1)` throwing, then `Clear()`, asserts `WriteBindNull()` throws
  `InvalidOperationException`; fails today because `Clear` leaves the Bind open (A22).

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageWriterTests.cs::Rejects_what_the_wire_cannot_carry`**

- Add `Assert.Null(failure.InnerException)` to every row; fails today for the lone-surrogate row because `TextBytes`
  attaches the `EncoderFallbackException` (A22).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core MessageWriterTests`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `Clear()` ends an open Bind (`_bindStart = -1`, as `Reset()` does).
2. `TextBytes` throws without the inner exception, as `Authenticator.Encode` does.
3. The class comment: a refused message leaves the buffer as it was, except a Bind, where a value or `EndBind` refused
   after `BeginBind` leaves the partial message and the caller clears the buffer.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core MessageWriterTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Drivers/Postgres/Protocol/MessageWriter.cs tests/Darkraise.Tests/Data/Drivers/Postgres/MessageWriterTests.cs
git commit -m "fix(data): end a cleared Bind and drop encoder detail"
```

### Task 16: Driver test assertions: TLS roots, cancellation and address order

**Files:**
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TlsTests.cs` (#26)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs` (#34, #51)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs` (#53)
- Modify: `docs/dforge/specs/2026-11-30-data-postgres-driver-design.md` and `docs/dforge/plans/2026-11-30-data-postgres-driver.md` (the #34 guarantee)

**Interfaces:**
- None.

**Items:** 26, 34, 51, 53

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Each test in this task pins behaviour the code already has: it fails only under the mutation it names, which Step 2
applies and reverts.


- `tests/Darkraise.Tests/Data/Drivers/Postgres/TlsTests.cs::A_root_certificate_that_cannot_be_read_fails_before_the_handshake` (unit): a
  theory over a missing path, an empty file and a non-PEM file as `Root Certificate`, `SslMode=VerifyFull`, a scripted
  server that answers `S`; asserts `DatabaseConnectionException` with `IsTransient == false`, a message containing
  `Root Certificate` and not the path, and that the server received only the SSLRequest. It covers branches no test
  reaches today; mutation: replacing either branch's throw with an empty store makes it fail (A23).

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs::No_cancel_after_the_command_ended`**

- After the loop, assert that some cancel fired: `Assert.True(!cancels.IsEmpty || closedAfter.Any(c => c), "no command's timeout fired; the race was not exercised")`.
  Mutation: a timer that never fires makes it fail (#34).

- [ ] **Step 1c: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs::Timeout_sends_cancel_to_the_same_endpoint`**

- `Host = "db.invalid"` with a resolver that counts calls and answers `[Loopback]` first and `[IPv6Loopback]` after;
  assert `resolves == 1` beside the existing `Assert.Single(cancels)`. Mutation: re-resolving the host for the cancel
  makes it fail (#51).

- [ ] **Step 1d: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs::Every_resolved_address_is_tried_in_order`**

- Assert the connection's `RemoteEndPoint` address is `IPAddress.Loopback`; add a reversed case with a
  `TcpListener(IPAddress.IPv6Loopback, server.Port)` counting accepts and a resolver answering
  `[Loopback, IPv6Loopback]`: assert zero IPv6 accepts and an IPv4 `RemoteEndPoint`; skip with a reason when
  `!Socket.OSSupportsIPv6` or binding `::1` on the port fails. Mutation: trying IPv6 first makes it fail (#53).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TlsTests|FullyQualifiedName~CancellationTests|FullyQualifiedName~ConnectionTests"`
Expected: PASS (these pin behaviour the code has). Then apply each named mutation by hand, run the same command,
confirm the matching test fails, and revert the mutation (`git diff --stat src` empty afterwards).

- [ ] **Step 3: Implement**

1. Driver spec §3.3 and driver plan Task 16 (the "send no CancelRequest after their ReadyForQuery" brief): state the
   guarantee the code gives: a cancel fired for a command reaches that command, which answers 57014 and keeps its
   connection, or a connection already closed; it never reaches a later command (A31).

- [ ] **Step 4: Run test to verify it passes**

Run the Step 2 command without mutations.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Drivers/Postgres/TlsTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs
git add -f docs/dforge/specs/2026-11-30-data-postgres-driver-design.md docs/dforge/plans/2026-11-30-data-postgres-driver.md
git commit -m "test(data): pin TLS roots, cancel target and order"
```

### Task 17: Reader test assertions and scripted-server failures

**Files:**
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs` (#52), `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs` (#54)
- Modify: `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs` (`DisposeAsync`, #49)
- Create: `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServerTests.cs`
- Modify: the driver tests whose script failures #49 exposes (not enumerable before the change)

**Interfaces:**
- None.

**Items:** 52, 54, 49

**Depends on:** none

**Evaluation:** files 3 - spec 2 - coupling 0 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs::Shrinks_its_buffer_once_nothing_is_left_unread` (unit): with the
  `DatabaseBuffers.RequestedForTests` seam, read a 50,000-byte message followed by a buffered `Z`; `Reset()` while the
  `Z` is unread requests nothing; after reading the `Z`, `Reset()` requests `MessageReader.InitialBufferSize`; one
  more message then reads. Mutation: dropping the `_filled == _position` guard or the shrink makes it fail (#52).
- `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServerTests.cs::Dispose_rethrows_a_script_failure_only` (unit): a script that throws
  `InvalidOperationException` makes `DisposeAsync` throw it; a script cancelled by the dispose, or ending in
  `IOException`, makes `DisposeAsync` return; fails today because every exception is swallowed (A24).

- [ ] **Step 1b: Extend the test `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs::Getter_mismatches_and_nulls_throw_invalid_cast`**

- The NULL read asserts the message contains `Column b (int4)` and `GetInt32`; the mismatch assertion becomes
  `Assert.Contains("Column a has", mismatch.Message, StringComparison.Ordinal)`. Mutation: a bare NULL message makes it
  fail (#54).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MessageReaderTests|FullyQualifiedName~ReaderTests|FullyQualifiedName~ScriptedServerTests"`
Expected: `Dispose_rethrows_a_script_failure_only` FAILS; the others pass and fail under their named mutations
(apply, run, revert).

- [ ] **Step 3: Implement**

1. `ScriptedServer.DisposeAsync`: swallow only `OperationCanceledException`, `ObjectDisposedException`, `IOException`
   and `SocketException`; dispose `_stop` in a `finally`.
2. Run `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`. For each newly failing test: when the
   script or test was wrong, fix it here; when it shows a driver defect, add a register row with
   `scripts/register add docs/dforge/registers/2026-11-30-data-postgres-driver.md "<defect>"` and stop for a ruling
   before the merge.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres"`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Drivers/Postgres
git commit -m "test(data): surface script failures and pin reader"
```

### Task 18: Behaviour-suite and isolation-scan tests

**Files:**
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Connecting.cs` (#27), `tests/Darkraise.Data.Testing/Behaviour/Postgres/Tls.cs` (#29), `tests/Darkraise.Data.Testing/Behaviour/Postgres/Pooling.cs` (#43)
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourIsolationTests.cs` (#55)

**Interfaces:**
- None.

**Items:** 27, 29, 43, 55

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Behaviour/BehaviourIsolationTests.cs::The_scan_convicts_permanent_objects`**

- One conviction each for `CREATE UNLOGGED TABLE t`, `CREATE USER u`, `CREATE SEQUENCE s`, `CREATE VIEW v`, and one
  acquittal for `CREATE TEMP VIEW v`; fails today for the four convictions because `Forbidden()` knows only ROLE,
  SYSTEM and DATABASE (#55).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core The_scan_convicts_permanent_objects`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `Forbidden()`: `\b(?:CREATE\s+(?:ROLE|USER|GROUP|DATABASE|TABLESPACE|EXTENSION|PUBLICATION|SUBSCRIPTION|UNLOGGED\s+TABLE|SEQUENCE|VIEW|TYPE|DOMAIN|FUNCTION|PROCEDURE)|ALTER\s+(?:SYSTEM|ROLE|USER|DATABASE))\b`.
2. `Connecting.cs`: the URI form ends `?sslmode=verify-full&sslrootcert={Uri.EscapeDataString(server.Ca!)}` (#27).
3. `Tls.cs`: drop the `::text` casts; read `ssl` and the md5 check with `GetBoolean` and `Check.True`, and
   `current_user` with `GetString` (#29), through a small typed query helper in the same file.
4. `Pooling.cs`: in the stress method's `finally`, after `await stop.CancelAsync()`, add
   `await ((Task)watch).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);`; keep `int most = await watch` after
   the block (#43, A38).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Behaviour"`, then the behaviour rows
`Opens_from_options_string_and_uri`, the `Tls` rows and the pool stress against the servers (Global Constraints'
behaviour command, `DARKRAISE_DATA_TESTS=Opens_from_options_string_and_uri,Prefer_validates_when_tls_is_used,Default_mode_rejects_an_untrusted_certificate,Verification_modes,Password_methods,Concurrent_stress`).
For A23, apply each mutation, run its row against the servers, confirm it fails, and revert: #27, make the URI
parser ignore `sslrootcert` (the URI row then fails certificate validation); #29, make `GetBoolean` return the
negation for `bool` (the `Tls` rows then fail). For A38, make one worker throw by hand, run the stress row, confirm the watch task had completed before the
disposals (a breakpoint-free check: the worker's exception is the only failure and no `UnobservedTaskException`
follows), then revert.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing/Behaviour/Postgres tests/Darkraise.Tests/Data/Behaviour/BehaviourIsolationTests.cs
git commit -m "test(data): widen isolation scan and fix suite rows"
```

### Task 19: Debug allocation skips and an empty behaviour filter

**Files:**
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs`, `tests/Darkraise.Tests/Data/Drivers/data-postgres-driver.acceptance.cs` (#73)
- Modify: `tests/Darkraise.Data.Testing/BehaviourRows.cs` (`For`, #48)
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs`

**Interfaces:**
- None.

**Items:** 73, 48

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Filter_keeps_named_tests`**

- `BehaviourRows.For(postgres, all, "No_such_test")` equals the single row `("-", "-", null, "DARKRAISE_DATA_TESTS matches no behaviour test")`
  with a failing outcome; `For(unannounced, all, "No_such_test")` stays the skip row; fails today because `For`
  returns an empty list (A25).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Filter_keeps_named_tests`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `BehaviourRows.For`: after the two announcement guards, when the filter names at least one value and no test of
   the full list matches any of them, return the one failing row of Step 1.
2. `ReaderTests.Reading_rows_allocates_nothing_per_row` starts with
   `Assert.SkipWhen(IsDebugBuild, "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates")`,
   with `IsDebugBuild` as in Task 4 (`typeof(DatabaseSource).Assembly`'s `DebuggableAttribute`).
3. a21 (`a21_reading_rows_allocates_nothing_per_row_and_a_prepared_query_ignores_its_column_count`): run its
   1-versus-10-column comparison first, then `Assert.SkipWhen(IsDebugBuild, …)` with the same Release command, then the
   zero assertion (Decision 6).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core Filter_keeps_named_tests`, then
`tools/test.sh --project core 'Reading_rows_allocates|a21_reading_rows'` (Debug: both reported skipped, naming the
Release command) and `tools/test.sh --project core -c Release 'Reading_rows_allocates|a21_reading_rows'` (both pass)
(A27). Then the NativeAOT host with `DARKRAISE_DATA_TESTS=No_such_test` and the servers file: one failing row, exit
non-zero; without `DARKRAISE_DATA_SERVERS`: the skip rows, exit 0 (A25).
Expected: as stated.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing/BehaviourRows.cs tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs tests/Darkraise.Tests/Data/Drivers/data-postgres-driver.acceptance.cs
git commit -m "test(data): skip allocation gates in Debug"
```

### Task 20: Bench fixes

**Files:**
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs` (#33), `tools/benchmarks/efcore/Program.cs` (the same expression)
- Modify: `tests/Darkraise.Benchmarks/Rows/PostgresDriverRows.cs`, `tools/benchmarks/efcore/DriverRows.cs`, `tools/benchmarks/efcore/OrmRows.cs` (#40, one shape)
- Test: `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs`, `tests/Darkraise.Tests/Benchmarks/PostgresDriverRowsTests.cs` (#56)

**Interfaces:**
- None.

**Items:** 33, 40, 56

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs::The_jit_build_reports_aot_false` (integration): starts
  `dotnet <path>/darkraise-bench.dll run png.decode --warmup 0 --passes 1 --options {} <file>` as a child process, `<file>` being the PNG the class's
  constructor writes (`_file`), with
  `<path>` `tests/Darkraise.Benchmarks/bin/<the test assembly's configuration>/net10.0` (built through the test
  project's reference), a 60 s timeout and the process killed on timeout; asserts exit 0 and the JSON's `aot` is
  `false`; fails today because the build's runtimeconfig sets `IsDynamicCodeSupported` false (A28).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core The_jit_build_reports_aot_false`
Expected: FAIL (`aot` is true).

- [ ] **Step 3: Implement**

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

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tools/benchmarks/efcore
git commit -m "fix(bench): report aot from compiled code, truncate"
```

### Task 21: Tooling and CLAUDE.md

**Files:**
- Modify: `tools/warnings.sh` (#44)
- Modify: `CLAUDE.md` (#60)
- Modify: `tools/data/servers.py` (`up`, #63)
- Test: `tools/tests/test_data_servers.py` (`ServersUpTests`)

**Interfaces:**
- None.

**Items:** 44, 60, 63

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_data_servers.py::ServersUpTests::test_second_up_with_other_out_refuses_without_certificates` (unit): with
  `self.scenario(running=SERVICES)`, `up --out <second>` whose `<second>.certs` does not exist; asserts return code 1,
  stderr containing `is running with certificates not found in`, no `down` call in `self.calls()`, and no
  `<second>.certs` directory; fails today because `up` regenerates a CA the running server does not use (A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_data_servers.ServersUpTests.test_second_up_with_other_out_refuses_without_certificates -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `servers.py up`: in the first `try` (whose `Failure` handler does not tear servers down), after
   `_running_services`, when a PostgreSQL service of the project is running and `<out>.certs` lacks any of
   `CERTIFICATE_FILES`, raise `Failure("a postgres server of project <project> is running with certificates not found in <dir>; run servers.py down with the same --out, or use the original --out")`
   (Decision 14).
2. `tools/warnings.sh`: `-v root="$(cygpath -m "$ROOT" 2>/dev/null || printf '%s' "$ROOT")/"`, as `tools/lib.sh`
   does (#44).
3. CLAUDE.md's CI paragraph: "starts PostgreSQL 14 and 18, MySQL 8.4 and SQL Server 2022" (#60).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`, then `tools/warnings.sh core` under the memory cap.
Expected: PASS; `warnings.sh` prints no `cygpath: command not found`, and a warning naming a path outside the
repository is kept (A37: confirm with a temporary `#warning` in a file the build reads from outside `src/`, or with a
warning the SDK targets raise; revert it).

- [ ] **Step 5: Commit**

```bash
git add tools/warnings.sh CLAUDE.md tools/data/servers.py tools/tests/test_data_servers.py
git commit -m "fix(tools): refuse stale certs, guard cygpath"
```

### Task 22: Closures, documentation check and end-of-epic CI

**Files:**
- Modify: `docs/dforge/registers/2026-11-30-data-postgres-driver.md` (every row of this plan)
- Modify: `src/Darkraise/Data/README.md` (only if the A31 check finds a gap)

**Interfaces:**
- Consumes: every earlier task's result.

**Items:** 18, 22, 25, 28, 39, 57

**Depends on:** Task 1, Task 2, Task 3, Task 4, Task 5, Task 6, Task 7, Task 8, Task 9, Task 10, Task 11, Task 12, Task 13, Task 14, Task 15, Task 16, Task 17, Task 18, Task 19, Task 20, Task 21

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the closures change no code and the README check is prose no script reads; `tests/Darkraise.Tests/Data/Drivers/DriverDocumentationTests.cs` keeps checking the documented API**

- [ ] **Step 2: Close the rows**

For #18, #22, #25, #28, #39 and #57, set the row `closed` with the spec §1 ruling and evidence as its note
(`scripts/register set <register> <id> closed --note "<ruling; evidence>"`). Set every other row of this plan `done`
or `verify` per its acceptance cell once its task's commit exists.

- [ ] **Step 3: Check the documentation (A31)**

Read the README's Cancellation, Readers, Logging, Limits and TLS paragraphs and the normalisation sentence, CLAUDE.md's
CI paragraph, the #17 and #62 comments, the #34 spec and plan text, and the driver spec's §3.3 BEGIN and 25P02
sentences against the code; fix any sentence that does not state what the code does.

- [ ] **Step 4: Run the integration check**

Run the header's Integration check, and the behaviour suite against the servers in both hosts (the xUnit
`Category=Database` run of Global Constraints and the NativeAOT `darkraise-data-tests`, published under the memory cap
after `df -h /tmp`).
Expected: PASS.

- [ ] **Step 5: Commit, push and run the end-of-epic CI**

```bash
git add -f docs/dforge/registers/2026-11-30-data-postgres-driver.md
git add src/Darkraise/Data/README.md
git commit -m "docs(dforge): close the driver sweep rows"
ALLOW_PUSH=1 git push -u origin feat/data-postgres-sweep
```

Then `tools/ci-wait.sh` for the push run: core, `core-tests` (JIT and AOT), AOT tests, and `data` and `data-aot`
against PostgreSQL 14 and 18, MySQL 8.4 and SQL Server 2022 are green (A30). Then
`tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.*'`: every PostgreSQL row is present in `bench-report` and
the managed side reports `aot` true (A28, A29). A red step is debugged with dforge:systematic-debugging, fixed on the
branch and pushed again.
