# PostgreSQL driver sweep — design

**Written 2026-12-01.** Resolves every open row of `docs/dforge/registers/2026-11-30-data-postgres-driver.md`
(#17-#67 and #73, 52 rows) and the defect found while triaging them (#74). darkraise-framework at `2c92ba388`
(`master`), worktree `/root/repositories/darkraise-framework-ef`, branch `feat/data-postgres-sweep` cut from it.
Evidence: four read-only triage reports, `.dforge/sweep4-triage-{A,B,C,D}-report.md` (git-ignored), each row checked
against the code at that commit; the BEGIN finding was re-read in `PostgresConnection.WritePipeline` and
`TransactionTests.A_begin_error_surfaces_on_the_first_command`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Drafted 2026-12-01 while the owner was away; Decisions 4, 5 and 6 were answered at the spec review the same day.

1. **Process.** Architectural, depth full: rows #64-#67 change what the driver sends a server and logs (risk), and
   #64 and #74 had more than one defensible approach. Fast mode is not offered for data work (owner rule 2026-11-29).
2. **Scope.** One branch resolves all 52 rows: each is fixed, or closed with its evidence. Rows #15 and #16 stay
   deferred to the owner. The `m2-web-formats-serving` register's rows are the imaging programme's and stay with its
   worktree.
3. **#74, a failed BEGIN lets the first command commit (new, Important).** BEGIN is a simple Query ahead of the
   statements' extended-protocol messages; its error ends with its own ReadyForQuery, so the statements then run in
   autocommit while the caller is told the command failed. Recommended: **send BEGIN as Parse/Bind/Execute in the
   statements' Sync segment**, so an error skips them. Rejected: keep the simple Query and mark the failure
   `OutcomeUnknown` (honest, but the write still commits).
4. **#64, the server chooses the password method.** Asked whether to refuse a cleartext password when certificate
   validation is off, the owner asked why a root certificate should be needed just to use the driver, noting that other
   drivers send the password regardless of TLS. Answer (2026-12-01): **"Keep today's rule (Recommended)"**: cleartext
   is sent over any TLS, validated or not, and refused only without TLS (unchanged). The only change is a README
   paragraph on what `Disable`, `Prefer` and `Trust Server Certificate=true` expose. `Require Auth`, `Channel Binding`
   (SCRAM-SHA-256-PLUS) and a SCRAM iteration floor go to D8 as deferred rows #76-#78. (libpq's and Npgsql's behaviour,
   as described in the question, is from memory, not checked.)
5. **#46, a fully read reader left undisposed loses the commit-time error.** Answer (2026-12-01): **"Keep and log
   (Recommended)"**: **keep the connection,
   log the SQLSTATE at Warning, document** that a reader is disposed before its connection. Alternative: rethrow the
   server error from the lease's `DisposeAsync` (changes `DatabaseConnection.DisposeAsync`'s contract, and the
   unpooled path would need the same drain).
6. **#73, zero-allocation assertions fail in Debug.** Answer (2026-12-01): **"Skip in Debug (Recommended)"**: **skip in Debug** (`Assert.SkipWhen` on the
   measured assembly's `DebuggableAttribute`, as `FrameAnalysisTimingTests` does), with a21 running its
   1-versus-10-column comparison first and then calling `Assert.SkipWhen`, so a Debug run executes the comparison and
   reports a21 skipped (if the comparison itself fails in Debug, all of a21 is skipped there). Rejected: running core in Release by default
   (`tools/test.sh:20` keeps Debug-only facts running).
7. **#61, DatabaseLimits range.** Validate in the `init` setters, 1 to `int.MaxValue` each; 0 and negatives, accepted
   today, throw `ArgumentOutOfRangeException` at the assignment. No cross-property rule.
8. **#65-#67, server text and sizes.** Bounds are `internal const` values, not `DatabaseLimits` properties: they come
   from the protocol and PostgreSQL's identifier length, not from a deployment (as `MaxServerParameters` already is).
9. **#66, log escaping.** Escape SQL as well as parameter values. Rejected: values only (keeps the forging path for an
   application that builds SQL from input).
10. **#32, small pipelines.** Start the read-ahead when the single write does not complete synchronously. Rejected:
    documenting the 64 KiB assumption (a hang with `Command Timeout=0` stays reachable through small buffers).
11. **#50, normalisation fallback.** A Warning log line with no password text, and the README sentence corrected.
    Rejected: failing closed (breaks already-normalised passwords that work today).
12. **SASLprep (new #75).** `ScramSha256` applies NFKC only; SASLprep also maps table B.1 to nothing and C.1.2 to
    space, and falls back to the raw password on prohibited or bidirectional failures. A full SASLprep needs the
    RandALCat/LCat tables (no BCL API exposes bidirectional categories). Deferred to D8 (programme register row 28).
13. **#40, bench tmpfs.** `TRUNCATE` in the three bench setups. Rejected: a larger tmpfs (it counts toward the
    containers' 512 MiB memory limit).
14. **#63, a second `servers.py up` with another `--out`.** Refuse before the handler that tears servers down.
    Rejected: recreating the running servers under new certificates.
15. **#45.** Accept any non-negative `Connection Idle Lifetime`; only `Connection Pruning Interval` reaches a timer.
16. **#21.** Round sub-second timeouts up to whole seconds in `ToString`. Rejected: fractional seconds (not Npgsql's
    integer grammar) and refusing sub-second values (breaks options built in code).
17. **#31.** Parse every NoticeResponse, logger or not (spec §3.6: malformed bytes always break the connection).

Early CI: none (owner rule 2026-11-29: CI runs once per epic, at its end on the pushed branch).

Finish: merge

Worktree: in-place

`Finish: merge` and `Worktree: in-place` are owner rules (2026-11-29): a data branch is merged into local `master`
once its pool run is green, and all data work runs in this worktree.

## 1. Rows closed with no code change

| Row | Ruling | Evidence |
|---|---|---|
| #18 | Not a defect: the writer's sizes come from the caller, `ArrayPool` rounds to a power of two anyway, and `SendAsync` resets the buffer after each send | `MessageWriter.cs:302-321`, `PostgresConnection.cs:796` |
| #22 | Not a defect: the branch is reached through `serverFinal.IsEmpty` and tested | `AuthenticationTests.cs:107` |
| #23 | Already fixed; the silent pass it left is #58 | `AuthenticationTests.cs:271-274` |
| #25 | Fixed by Task 16: the `UsesTls` and `RemoteEndPoint` comments' cancel promises now hold | `Cancellation.cs:19-40`, `TlsTests.cs:191` |
| #28 | Not a defect: the 19 PSD tests are `Category=Corpus` and read LFS pointer files on this checkout | `PsdCodecTests.cs:17`, `tools/test.sh:22` |
| #39 | Already fixed: no `Read(Func<int>)` exists; the counts take the lock directly | `ConnectionPool.cs:82-124` |
| #57 | By design: the driver tests are white-box, and the `_dr` prefix is behaviour (it keeps the driver's statements apart from SQL `PREPARE` names) | `PreparedStatementTests.cs:43` |

## 2. Design

### 2.1 Transactions and cancellation

- **#74.** `WritePipeline` writes the reset Query, then the Closes, then a pending BEGIN as `Parse("", begin)`,
  `Bind("", "")`, `Execute("", 0)`, then the statements and one Sync. The Closes go first so a failed BEGIN cannot skip
  them (the driver spec's invariant: an evicted statement's Close leads the next pipeline). `RunAsync` passes
  `1 + (reset ? 1 : 0)` ReadyForQuery messages to `SendAsync`: the BEGIN no longer has one of its own, and a count one
  too high makes the write pump's last read-ahead wait past the final ReadyForQuery. The reader reads the BEGIN's
  ParseComplete, BindComplete and CommandComplete `BEGIN` through its `NextAsync` path, so an ErrorResponse there takes
  the statement-error path (`FailAsync`: read to ReadyForQuery, `Cancellation.AnsweredAsync`, break on FATAL,
  `Finish`), with `OutcomeUnknown == false`, correct now because the server skipped every statement, and
  `StaleStatement` false. While the BEGIN's answer is pending the reader knows it, and `FailAsync` then passes
  `statementIndex: null` and skips `StaleEntry`. `ReadBeginAsync` is removed; the comments that count the BEGIN's
  ReadyForQuery are corrected, and the driver spec's §3.3 sentence "the BEGIN is a simple Query" is amended.
  While the connection's transaction exists, its BEGIN was sent and `TransactionStatus` is `I` (the BEGIN failed or a
  statement ended the transaction), `ExecuteAsync` and `ExecuteBatchAsync` throw `InvalidOperationException` naming
  `RollbackAsync`, without a write, until the transaction ends (rolled back, disposed, or a `CommitAsync` that
  throws). The README and the driver spec's 25P02 sentence say this refusal is what a caller meets after a failed or
  cancelled BEGIN. Rejected: re-arming the BEGIN
  for the next command (a hidden retry, wrong when a statement ended the transaction). This is the guard the server
  gives a failed statement (25P02) and the README's Cancellation paragraph already promises.
  `TransactionTests.A_begin_error_surfaces_on_the_first_command` is rewritten to the new answer.
- **#36.** Resolved by #74: a 57014 answering the BEGIN goes through `FailAsync`'s `AnsweredAsync`, so it surfaces as
  `DatabaseTimeoutException` or `OperationCanceledException`, the connection is not broken, and after the transaction
  ends it runs the next command (A3).
- **#59.** `Cancellation.OnTimer` returns at once when the current wait has no timeout, so a callback queued for the
  previous wait cannot cancel it. (`_deadline = long.MaxValue` is not used: the re-arm path would hand `Timer.Change`
  an out-of-range value inside a timer callback.)
- **#35.** `PostgresRowReader.ReadAsync` and `NextResultAsync` check the caller's token at entry when no drain is in
  progress; the drain's own cancel path is untouched.
- **#46.** In `ReturnToIdleAsync` only `reader.DisposeAsync()` gets the new catch, filtered on
  `DatabaseServerException` while the connection is not broken; the transaction check and `ForgetTransaction` that
  follow still run. The connection is kept (it is at ReadyForQuery and the implicit transaction has ended), and
  `DriverLog` writes a Warning that the statements' implicit transaction was rolled back, with the SQLSTATE and
  condition. The unpooled `DisposeAsync` disposes an active reader whose last result was read to its end the same way
  before it sends Terminate; any other active reader is left to Terminate, as today. A new Readers paragraph in the
  README and `RowReader`'s remarks say a reader is disposed before its connection.
- **#38.** The pool tracks the background tasks it starts (`EvictAsync`, `BringToIdleAsync`, `Release`'s
  `CloseAsync`, `Prune`'s `CloseAllAsync`) under `_gate`; `DisposeAsync` awaits a snapshot of them before it disposes
  the metrics. `BringToIdleAsync` awaits the close its `Release` starts, so a reset still running at disposal is
  awaited through to its close. Work started by a rent that returns after disposal is not awaited (driver spec §3.4). A reset in
  progress is bounded by Cancellation Timeout, and unbounded only when that is 0.
- **#37.** `DriverLog.ReturnFailed` names the SQLSTATE and condition of a `DatabaseServerException` (server codes carry
  no values) and keeps the type name for any other exception.
- **#47.** `RowReader.DisposeAsync`'s remarks and the README's Readers paragraph say that inside `await using` a rethrown statements'-end
  error replaces an exception the block threw, and that calling `NextResultAsync` until it returns false raises it
  inside the block instead.
- **#32.** `WritePump` hands a single write that did not complete synchronously to the read-ahead path
  (`PumpAsync` takes an already-started write); a write that completed stays allocation-free. This applies to
  pipelines, `SimpleQueryAsync` and `RefuseCopyAsync`; `StartAsync` passes `expectedReady: 0`, so the startup
  message never reads ahead (its reads rely on the connect token, which an adopted read does not observe).
- **#41.** `MessageReader` reports whether a whole message is buffered. `PostgresRowReader`'s dispose consumes
  buffered messages with no `CancellationTokenSource` and creates the source, with `CancelAfter`, at the first message
  that is not buffered; bytes consumed before that still count toward `MaxDrainBytes`, and a separate draining flag
  (not `_drain` being set) marks the drain for #35's entry check. (Reusing one source through
  `TryReset` was rejected: a `CancelAfter` callback already running could cancel the next drain, the race #59 fixes for
  the command timer.)

### 2.2 Server input: sizes, codes and text

- **#67.** `MessageReader` refuses a message above `MaxStartupMessageBytes` (64 KiB) until the first ReadyForQuery (a peer can
  send AuthenticationOk first, unauthenticated), with
  a message that names it as a fixed protocol bound (not a `DatabaseLimits` property, which the user could raise).
  `RecordParameter` sums retained ParameterStatus names and values and refuses past
  `MaxServerParameterBytes` (256 KiB) with `DatabaseProtocolException`, as the count cap does. Both constants join
  the README's limits table.
- **#65.** `ErrorFields.Parse` requires `C` to be five characters of `0-9A-Z`; anything else is a
  `DatabaseProtocolException` whose message carries the refused value through the #66 helper, capped at 16
  characters. An unrecognised `V` is not refused: it is treated as not fatal unless `S` reads `FATAL` or `PANIC`, and
  is written like `S`. A refused ErrorResponse or NoticeResponse breaks the connection on every path that parses one
  (`FailAsync`, which now also reads the BEGIN's answer, the reset read, the simple-query path, `StartAsync` and
  `Authenticator.ReadRequestAsync`), since its ReadyForQuery is still
  unread. The localised `S` severity and an unrecognised `V` (capped at 32 characters), the four object names (128
  each) and, under Include Error Detail, `Message` and `Detail` (4,096 each) enter exception messages and log lines
  through the #66 helper, as does the column name in the three getter failures (128). Structured properties keep
  the raw values. No proxy or compatible server is checked here;
  row #79 defers a check against pgbouncer and Pgpool-II to D8.
- **#66.** One internal helper, `LogText.Append(StringBuilder, string, int maxChars)`, escapes `\`, CR, LF and TAB as
  `\\ \r \n \t`, every other control character, U+2028, U+2029, U+202A-U+202E and U+2066-U+2069 as `\uXXXX`, and
  doubles `'` inside a quoted parameter value (SQL quotes are left as written); it stops at `maxChars` without splitting a surrogate pair and appends
  `…(+N chars)`. `DriverLog.Executing` applies it to SQL (4,096 characters) and `AppendForLog` to text values (256). A new Logging paragraph in the README states both caps; SQL was logged whole before.
- **#31.** `DriverLog.Notice` parses the notice before the level check.
- **#30.** `ErrorCodes` gains the codes PostgreSQL 14-18 emit that it lacks, checked against `errcodes.txt` of
  `REL_18_STABLE`, and `ServerErrors.Condition` renders an unknown code of a known class as `<code> (<class name>
  class)`.

### 2.3 Authentication and options

- **#64.** No behaviour change (Decision 4). A README paragraph says that with `Disable`, `Prefer` or
  `Trust Server Certificate=true` whoever answers chooses the password method: a cleartext password goes to any TLS
  endpoint when validation is off, MD5 is answered without TLS, and a SCRAM exchange can be relayed or guessed
  offline; `Require` with a validated certificate avoids all three, and `Require Auth` (#76) and `Channel Binding`
  (#77) are the later fix.
- **#50.** `ScramSha256` records when it fell back to the raw password because the runtime could not normalise;
  `Authenticator` then logs `DriverLog.PasswordNotNormalised` at Warning, with no password text. The README sentence
  claiming the server falls back too is corrected: an unnormalised password works only when it already equals its
  SASLprep form, and the driver applies NFKC only, so a password SASLprep would change otherwise (a soft hyphen, a
  non-ASCII space) does not authenticate until #75.
- **#58.** The NFKC assertion moves to its own test, which skips with a reason when the runtime cannot normalise.
- **#19.** `PostgresSourceOptions.ToString` quotes a value that starts with `=`.
- **#21.** `ToString` writes timeouts as `Math.Ceiling` of their seconds.
- **#45.** `Connection Idle Lifetime` is checked with `NotNegative`, not `TimerBound`.
- **#61.** `DatabaseLimits`' seven setters throw `ArgumentOutOfRangeException` below 1.
- **#17, #24, #62.** `MessageWriter`'s comment names the Bind exception and `Clear()` ends an open Bind;
  `TextBytes` drops the encoder's inner exception, as `Authenticator.Encode` does; `Authenticator`'s header names
  `DatabaseProtocolException` for a NegotiateProtocolVersion or a malformed message.

### 2.4 Tests and tooling

- Test-only rows: #20 (an expected-password column replaces the try/catch), #26 (unreadable and empty Root
  Certificate), #27 (the URI form connects with `sslmode=verify-full&sslrootcert=`), #29 (bool and name reads without
  casts), #34 (the spec and plan text state the real guarantee, and the test asserts that some cancel fired), #42
  (a drain bounded only by Cancellation Timeout), #43 (the watch task is awaited when a worker fails), #51 (a
  counting resolver), #52 (the reader's shrink), #53 (the address order), #54 (the NULL message names column, type
  and getter), #55 (a wider permanent-object scan), #56 (the duplicated "listed" half deleted; a
  deletion, covered by A30).
- #49: `ScriptedServer.DisposeAsync` swallows only shutdown exceptions (`OperationCanceledException`,
  `ObjectDisposedException`, `IOException`, `SocketException`); a script failure it exposes is fixed in this branch when
  the test was wrong; one that shows a driver defect gets a register row and is fixed or ruled on before the merge.
- #48: a `DARKRAISE_DATA_TESTS` filter that names no behaviour test yields one failing row.
- #33: `darkraise-bench` reports `aot` from `RuntimeFeature.IsDynamicCodeCompiled`.
- #40: the three bench setups empty the insert table with `TRUNCATE TABLE`.
- #44: `tools/warnings.sh` falls back to `$ROOT` where `cygpath` is missing, as `tools/lib.sh` does.
- #60: CLAUDE.md's CI paragraph names PostgreSQL 14 and 18.
- #63: `servers.py up` refuses, before touching any container, when a PostgreSQL server of the project runs and
  `<out>.certs` lacks its certificate files.
- #73: Decision 6.

## Acceptance

A1. [test, neg, high] When the pipelined BEGIN answers an ErrorResponse, the scripted server sees the pending Closes, then BEGIN, the statements and one Sync in one write, answers the error and ReadyForQuery, and the caller gets the BEGIN's `DatabaseServerException`, whose `StatementIndex` is null in a batch; the evicted statements' Closes were sent ahead of the BEGIN.
A2. [test, high] Against PostgreSQL 14 and 18, with the extended-protocol BEGIN, a transaction's insert is invisible to another connection until `CommitAsync` and absent after `RollbackAsync`, at every isolation level the driver accepts, and the behaviour suite's transaction tests pass.
A3. [test, high] A 57014 answering the pipelined BEGIN surfaces as `DatabaseTimeoutException` (timeout) or `OperationCanceledException` (token); a command sent before the transaction is rolled back is refused without a write; after `RollbackAsync` (no round trip) the next command succeeds on the same connection.
A4. [test, neg, high] `OnTimer` invoked after the next command, run without a timeout, armed its wait sends no CancelRequest; the test fails at `2c92ba388`.
A5. [test, high] After the caller's token is cancelled, `ReadAsync` throws `OperationCanceledException` even when the next row is already buffered, sends no CancelRequest, and the connection runs a command after the reader is disposed.
A6. [test, high] Disposing a pooled connection whose fully read reader was left undisposed, when the statements' end carries 23505, throws nothing, logs a Warning containing 23505 and saying the statements were rolled back, and the next rent runs on the same session; an unpooled connection in the same state logs the same Warning before it closes.
A7. [test, high] After `ReadAsync` returns false, `NextResultAsync` throws the statements'-end `DatabaseServerException`, and the reader's dispose then throws nothing.
A8. [test, high] A pipeline of 48 to 64 KiB, larger than both 4 KiB socket buffers together, whose first statement's scripted answer is 2 MiB, with `Command Timeout=0`, completes within 10 s; the test fails at `2c92ba388`.
A9. [test, high] Disposing a fully read reader allocates nothing after one warm-up command (Release), over a scripted stream whose ReadyForQuery is buffered with the CommandComplete.
A10. [test, high] A message above 64 KiB is refused with `DatabaseProtocolException` naming the startup bound before AuthenticationOk and between AuthenticationOk and the first ReadyForQuery, and is read after that ReadyForQuery.
A11. [test, high] Retained ParameterStatus names and values past 256 KiB in total fail the connection with `DatabaseProtocolException`.
A12. [test, high] An ErrorResponse, during startup or a command, whose SQLSTATE is not five characters of `0-9A-Z` is a `DatabaseProtocolException` whose message holds the value escaped and capped at 16 characters, and the connection is broken: a pooled rent afterwards gets a different session. An unrecognised `V` with `S` `ERROR` is an ordinary server error.
A13. [test, neg, high] Text from the server, a SQL text or a logged parameter value carries no CR, LF, U+2028 or bidirectional control into `DatabaseServerException.Message`, the connect-failure message, the refused-SQLSTATE message, the notice line, the `Executing` line, the return-failed and #46 Warnings, or the getter failures' column name; a 10,000-character text value logs at most 256 characters plus the omitted count, with `'` doubled.
A14. [test, high] A malformed NoticeResponse breaks the connection with `DatabaseProtocolException` when no logger is attached.
A15. [test, high] SQLSTATE 25P04, 2203G, 428C9 and 55P04 render with their condition names, and an unknown code in a known class renders that class's name.
A16. [demo, high] The README's TLS section states what `Disable`, `Prefer` and `Trust Server Certificate=true` expose (cleartext to any TLS endpoint without validation, MD5 without TLS, a relayable SCRAM exchange) and names `Require` with validation as the safe choice (#64).
A17. [test, high] On a runtime that cannot normalise, a non-ASCII SCRAM password produces one Warning that contains no character of the password.
A18. [test, high] The NFKC assertion runs in its own test, reported skipped (not passed) when the runtime cannot normalise.
A19. [test, high] `ToString` output with an option value starting with `=` parses back to the same value, and a 500 ms timeout prints as `1`, never `0`.
A20. [test, high] `Connection Idle Lifetime=5000000` is accepted; `Connection Pruning Interval` above the timer range is still refused.
A21. [test, high] Setting any `DatabaseLimits` property to 0 or -1 throws `ArgumentOutOfRangeException` naming it; 1 and `int.MaxValue` are accepted.
A22. [test, high] A `MessageWriter` cleared after a refused Bind value has no open Bind, and a refused SQL text's exception has no inner exception.
A23. [test, high] The tests of rows #20, #26, #27, #29, #34, #42, #51, #52, #53, #54 and #55 fail against a mutation of the behaviour each pins (each named in its task), and pass at the branch's head; each task names its mutation.
A24. [test, high] `ScriptedServer.DisposeAsync` rethrows a script's own failure and swallows a shutdown exception, and every driver test passes with it.
A25. [test, high] A `DARKRAISE_DATA_TESTS` value naming no behaviour test gives one failing row in both hosts, and an unannounced server still gives the skip row.
A26. [test, high] `servers.py up` with a second `--out` while a PostgreSQL server of the project runs exits 1 with the refusal on stderr, runs no `down`, and creates no certificate directory.
A27. [test, high] With `-c Debug`, `tools/test.sh --project core 'Reading_rows_allocates|a21_reading_rows'` reports both tests skipped, naming the Release command, and a21's column-count comparison ran before its skip; with `-c Release` both pass.
A28. [test, high] `dotnet darkraise-bench.dll`, started as a child process from the bench's build output, reports `aot` false; the published NativeAOT binary reports true in the A29 dispatch's JSON.
A29. [demo, high] A `bench=true` dispatch of the PostgreSQL insert rows on the pool completes with every row present, after the `TRUNCATE` change.
A30. [test, high] The end-of-epic pool run on `feat/data-postgres-sweep` is green: core, `core-tests` (JIT and AOT), AOT tests, and the `data` and `data-aot` suites against PostgreSQL 14 and 18, MySQL 8.4 and SQL Server 2022.
A31. [demo, high] The README states the reader-before-connection rule (#46, #47), the corrected normalisation sentence (#50) and the two new size constants (#67), the Readers and Logging paragraphs; CLAUDE.md names PostgreSQL 14 and 18; the comments of #17, #62, the spec and plan text of #34 and the driver spec's §3.3 BEGIN sentence state what the code does.
A32. [test, high] A transaction's first command sent through the write pump with 4 KiB socket buffers completes, and the ReadyForQuery count `RunAsync` passes to `SendAsync` equals the number the scripted server sends, with and without a pending reset.
A33. [test, high] A ROLLBACK that fails with a server error during the return to the pool logs a line naming its SQLSTATE and condition.
A34. [test, high] `pool.DisposeAsync()` does not complete while an eviction, or a reset followed by its close, started before it is still running (a gated fake driver), and completes with `Open == 0` once the gate opens.
A35. [test, neg, high] Against PostgreSQL 14 and 18, when the server refuses the pipelined BEGIN (an internal seam substitutes an invalid BEGIN text), the caller gets the server's error and the first command's INSERT is absent from another connection afterwards.
A36. [test, neg, high] After a BEGIN that failed with an ordinary server error, and after a statement that ended the transaction (status `I` with the transaction still held), a command sent before `RollbackAsync` throws `InvalidOperationException` naming `RollbackAsync` and writes nothing.
A37. [demo, high] On Linux, `tools/warnings.sh core` prints no `cygpath: command not found` and keeps a warning that names a path outside the repository (#44).
A38. [demo, high] With one worker of the pool stress made to throw, the watch task has completed before the method's disposals run (#43).

## Riskiest assumption

That a BEGIN sent as Parse/Bind/Execute inside the statements' Sync segment opens the transaction exactly as the
simple-Query BEGIN did on PostgreSQL 14-18, and that its error discards the rest of the segment. Evidence: the
protocol documentation's Extended Query section says that on an error in any extended-query message the backend sends
ErrorResponse, then reads and discards messages until a Sync
(https://www.postgresql.org/docs/current/protocol-flow.html#PROTOCOL-FLOW-EXT-QUERY, read from memory, not fetched this
session), and that a BEGIN inside an extended segment turns its implicit transaction into an explicit block. The
running servers are unverified — the plan's first task verifies it: the behaviour suite's transaction tests against
PostgreSQL 14 and 18 with the new BEGIN (A2), and a BEGIN the server refuses (A35).

## CI

`.github/workflows/portable-tests.yml` (pool, on push to `feat/**`), `ci.yml` (`workflow_dispatch`: `windows`,
`macos`, `aot`, `bench`), `publish.yml`. Uncovered here: Windows Git Bash and macOS; their jobs need hosted runners,
which GitHub refuses until the owner's billing is fixed (register row #15). The pool run at the end covers Linux; the
bench dispatch of A29 is the one extra dispatch.

## Register rows added

- #74 A failed pipelined BEGIN lets the transaction's first command run and commit in autocommit — this spec.
- #75 SASLprep: B.1 and C.1.2 mapping, prohibited output and the bidirectional rule — deferred, D8.
- #76 `Require Auth` (Npgsql's keyword; libpq `require_auth`) — deferred, D8.
- #77 `Channel Binding` with SCRAM-SHA-256-PLUS over `tls-server-end-point` — deferred, D8.
- #78 A minimum SCRAM iteration count — deferred, D8.
- #79 Check the strict SQLSTATE rule against pgbouncer and Pgpool-II error responses — deferred, D8.

## Critic findings

Critic round 2026-12-01 (`dforge:judge-opus`): 0 Blocker, 2 High, 5 Medium, 4 Nit; every finding fixed in the spec.

- [High, fixed] #74 left `RunAsync`'s ReadyForQuery count at `1 + begin + reset`; with #32's read-ahead the pump could
  wait past the last ReadyForQuery. §2.1 #74 sets `1 + reset`; A32.
- [High, fixed] An ErrorResponse refused while a command runs did not break the connection, so a pooled renter met the
  previous command's ReadyForQuery. §2.2 #65 breaks it on every parsing path; A12.
- [Medium, fixed] BEGIN before the Closes let a failed BEGIN skip them. The Closes now lead; A1.
- [Medium, fixed] #46's catch placement, the Warning's wording and the unpooled path. §2.1 #46; A6.
- [Medium, fixed] #65 hid the refused value and refused unknown `V` values a proxy may send. The value is carried
  escaped (16 characters), an unknown `V` is not refused, and #79 defers a proxy check.
- [Medium, fixed] #37 closed on wrong evidence (`ReturnFailed` logs only the type). Moved to §2.1; A33.
- [Medium, superseded] #64 had no migration hint and overstated its protection. The owner kept today's rule
  (Decision 4), so no refusal ships; the README paragraph says MD5 and SCRAM remain exposed until #76 and #77.
- [Nit, fixed] Read the BEGIN through `NextAsync`/`FailAsync`, which also resolves #36.
- [Nit, fixed] #41's `TryReset` reuse could race like #59; the source is now created only when the drain waits.
- [Nit, fixed] #66: SQL quotes are not doubled, and the README states the caps.
- [Nit, fixed] #67's refusal names a fixed protocol bound, not a `DatabaseLimits` property.

## Review rulings

Fable round 1 (`dforge:judge-fable`, 2026-12-01): 18 rulings, 0 undecided, 1 Blocker and 1 High, both applied.

- Decisions 4, 5 and 6 (Q): Fable recommended the spec's choices; the owner chose 5 and 6 as recommended and, for 4,
  kept today's cleartext rule.
- Decision 6: a21 runs its column comparison, then skips in Debug, instead of passing with the zero assertion left out.
- #38 (Blocker: the row was missing): fixed as triage C proposed; A34.
- #74 (High): commands after a failed BEGIN are refused until the transaction is rolled back; A3, A36.
- #74: a BEGIN error read through `FailAsync` carries `statementIndex: null` and skips `StaleEntry`; A1.
- #74: real-server proof that a refused BEGIN keeps the first command from committing; A35.
- #67: the startup cap lasts until the first ReadyForQuery, not AuthenticationOk; A10.
- #65/#66: the getter failures' column name goes through `LogText`; A13 lists its sinks.
- #32: the read-ahead hand-off applies to pipelines, `SimpleQueryAsync` and `RefuseCopyAsync`, not the startup message.
- #41: a buffered-whole-message check, bytes still counted, and a separate draining flag; A9 names its stream.
- A4 and A8 fail at `2c92ba388`; A28 runs the JIT case as a child process.
- #43 and #44 get demo rows (A37, A38); #56 is covered by A30.
- #49: an exposed script failure is fixed when the test was wrong, or becomes a register row when it shows a driver defect.
- Documentation: the driver spec's §3.3 BEGIN sentence, new README Readers and Logging paragraphs, two size constants,
  and the NFKC-only sentence until #75.
- The seven §1 closures and the critic's eleven fixes stand.

Fable round 2 (2026-12-01): the Blocker and the High are answered; 0 open. Applied: `BringToIdleAsync` awaits its
close and A34 covers a reset at disposal; A36 covers a statement that ended the transaction; the refusal lasts until
the transaction ends (a throwing `CommitAsync` included); the README and driver spec's 25P02 sentence name the refusal;
#36's wording matches A3.
