# Review record: 2026-11-30-data-postgres-driver

Plan: docs/dforge/plans/2026-11-30-data-postgres-driver.md
Retained: 2026-12-01

Review depth: full (spec,task-risk:2)
Acceptance QA: complete — 36 pass, 0 fail, 0 flaky, 0 cannot-test, 0 demo
Final review: clean (commits 2d5e6b0..e51b334)

## Amendments

## A1 — Task 2
Reason: A21's zero-allocation row read and Task 19's request cap both depend on the message type's shape and the buffer growth rule, which Task 2 leaves open.
Cost if wrong: one constraint on a choice the implementer was free to make.
### Old
````text
2. `MessageReader`: owns one read buffer (8 KiB initial, grown up to `MaxRowBytes`, shrunk on `Reset()`); checks every declared length and count against the limits before requesting a buffer; checks the token and a deadline (`long` timestamp, passed by the caller) once per message; parses error/notice fields (`S`,`V`,`C`,`M`,`D`,`H`,`P`,`s`,`t`,`c`,`n`,`R`) into `ErrorFields`. Strict UTF-8 (`new UTF8Encoding(false, true)`), decoding failures become `DatabaseProtocolException`.
````
### New
````text
2. `MessageReader`: owns one read buffer (8 KiB initial, grown up to `MaxRowBytes`, shrunk on `Reset()`); checks every declared length and count against the limits before requesting a buffer; checks the token and a deadline (`long` timestamp, passed by the caller) once per message; parses error/notice fields (`S`,`V`,`C`,`M`,`D`,`H`,`P`,`s`,`t`,`c`,`n`,`R`) into `ErrorFields`. Strict UTF-8 (`new UTF8Encoding(false, true)`), decoding failures become `DatabaseProtocolException`. `BackendMessage` is a `readonly struct` (type byte, body offset and length into the reader's buffer), never a class, so reading a `DataRow` allocates nothing (A21, asserted in Task 6). The buffer grows by doubling, clamped to the size the current message needs, and no `DatabaseBuffers` request ever exceeds `max(MaxRowBytes, MaxMessageBytes) + 5` (the type byte and the length word), the bound Task 19's fuzz budgets use.
````

## A2 — Header
Reason: Tasks 6 and 14 execute commands over a `ScriptedStream` and measure zero allocation, which C-6's read-only, unspecified stream cannot support.
Cost if wrong: the clause states what the first failing allocation test would have forced.
### Old
````text
**C-6 Scripted server:** `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs`, an `IAsyncDisposable` loopback TCP listener on 127.0.0.1 with an ephemeral port: `ScriptedServer.StartAsync(Func<ScriptedSession, CancellationToken, Task> script, ScriptedServerOptions? options = null)`, `int Port`; `ScriptedSession` reads frontend messages (`ReadStartupAsync`, `ReadMessageAsync` returning type byte and body), writes backend messages (`SendAsync(byte type, ReadOnlyMemory<byte> body)`, helpers `SendAuthenticationOkAsync`, `SendReadyForQueryAsync(byte status)`, `SendErrorAsync(IReadOnlyDictionary<char,string> fields)`), `CloseAsync()`, `AbortAsync()` (reset), and records every received message in `Received`. `ScriptedServerOptions.ReceiveBufferSize`/`SendBufferSize` set small socket buffers. Scripted streams for pure protocol tests: `ScriptedStream` (a `Stream` over a fixed byte sequence, optionally split into reads of given sizes).
````
### New
````text
**C-6 Scripted server:** `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs`, an `IAsyncDisposable` loopback TCP listener on 127.0.0.1 with an ephemeral port: `ScriptedServer.StartAsync(Func<ScriptedSession, CancellationToken, Task> script, ScriptedServerOptions? options = null)`, `int Port`; `ScriptedSession` reads frontend messages (`ReadStartupAsync`, `ReadMessageAsync` returning type byte and body), writes backend messages (`SendAsync(byte type, ReadOnlyMemory<byte> body)`, helpers `SendAuthenticationOkAsync`, `SendReadyForQueryAsync(byte status)`, `SendErrorAsync(IReadOnlyDictionary<char,string> fields)`), `CloseAsync()`, `AbortAsync()` (reset), and records every received message in `Received`. `ScriptedServerOptions.ReceiveBufferSize`/`SendBufferSize` set small socket buffers. Scripted streams for pure protocol tests: `ScriptedStream` (a `Stream` over a fixed byte sequence, optionally split into reads of given sizes; it accepts writes and keeps them, and overrides `ReadAsync(Memory<byte>, CancellationToken)` to complete synchronously without allocating, so A21's measurement sees only the driver). `PostgresConnection` has an internal factory over an already-connected `Stream` in the post-startup state (as after `ReadyForQuery`), created in Task 6 and used by Tasks 6 and 14 with a `ScriptedStream`.
````

## A3 — Task 3
Reason: from Task 9 on the behaviour host's URI must carry the CA, and the step's key list reads as refusing every key it names.
Cost if wrong: one more entry in the query-key table, which spec §3.2 already asks for.
### Old
````text
2. `ConnectionStringParser` handles `key=value;` (quoted values with `"` or `'`, `;;` escapes as Npgsql) and the two URI schemes (percent-decoding, query keys `sslmode`, `application_name`, `connect_timeout`, `options` refused); `allow` maps to an `ArgumentException` naming `Prefer`; the driver reads no environment variable and no password file.
````
### New
````text
2. `ConnectionStringParser` handles `key=value;` (quoted values with `"` or `'`, `;;` escapes as Npgsql) and the two URI schemes (percent-decoding; the query keys `sslmode` → `SslMode`, `sslrootcert` → `RootCertificate`, `application_name` → `ApplicationName` and `connect_timeout` → `Timeout` (seconds) map to their options, while `options` and every other query key throw `ArgumentException` naming the key); `allow` maps to an `ArgumentException` naming `Prefer`; the driver reads no environment variable and no password file. Task 5's `Connecting` URI form carries `sslmode` and `sslrootcert` once Task 9 switches the behaviour host to `VerifyFull`.
````

## A4 — Task 6
Reason: Task 6's own tests assert on `WriteObserver`, which Task 3 declares unused until Tasks 13 and 16.
Cost if wrong: the line restates what Task 6's tests force.
### Old
````text
- Consumes: Task 5's connection, Task 2's reader/writer
````
### New
````text
- Consumes: Task 5's connection, Task 2's reader/writer, C-4's `WriteObserver` (declared in Task 3; wired here into the connection's socket write, called once per write with the bytes written)
````

## A5 — Task 12
Reason: authentication-time server errors are built in Task 4 and never routed through the redaction that Task 12 adds, and no test would notice.
Cost if wrong: one test case that passes at once.
### Old
````text
2. `ServerErrors.ToException` per spec §3.2 redaction; transient classification per §3.1; `FATAL`/`PANIC` closes the connection and sets `OutcomeUnknown` once the command was written.
````
### New
````text
2. `ServerErrors.ToException` per spec §3.2 redaction; transient classification per §3.1; `FATAL`/`PANIC` closes the connection and sets `OutcomeUnknown` once the command was written. Task 4's `Authenticator` (modify `src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs`) and Task 5's connect path build their inner `DatabaseServerException` through it too; a `ServerErrorTests` case pins it: a scripted `ErrorResponse` before `ReadyForQuery` with `C=28P01`, `D=detail S3cr3t` gives an inner exception whose `Detail` is null by default and whose message, and the outer message, lack `S3cr3t`.
````

## A6 — Task 7
Reason: the reference rows open a pooled connection per unit, read eleven typed columns into a verified checksum, and list by `id >= @start ORDER BY id`; Task 7's skeleton has three codecs and no pool.
Cost if wrong: the probe's ratio carries a known bias in each direction, which the ledger states; the real figure arrives in Task 18 and Task 23.
### Old
````text
1. Runners per the data benchmark rows spec §3.1 units of work: bykey = `lookups` lookups of `bench_customer` by key through one prepared-shape command; list = `queries` queries of `rows` rows by `(country, created)`; both through `BenchProtocol.TimeAsync`, checksums with `RowChecksum`, `AllocBytesPerOp` measured as the README requires.
2. Early measurement (riskiest assumption): read `tests/Darkraise.Benchmarks/README.md` §Dispatching and `python3 tools/benchmarks/run.py --help`, start `postgres-18`, run the two rows locally against `efcore-bench`, and record the command, the ratios and `allocBytesPerOp` in the ledger. Report the ratios to the owner in the task's notes. A ratio above 2x on either row stops the plan: add it to the auto run's pending list with the measurement and wait for the ruling (decision 6).
````
### New
````text
1. Runners doing the reference's units of work (`tools/benchmarks/efcore/DriverRows.cs`, whose SQL decides because the ratio compares against it): bykey = `lookups` lookups, each opening a connection through `PostgresSource.OpenConnectionAsync` and running `SELECT <BenchContext.Columns> FROM bench_customer WHERE id = $1`; list = `queries` queries, each on a newly opened connection, `SELECT <BenchContext.Columns> FROM bench_customer WHERE id >= $1 ORDER BY id LIMIT <rows>`; all eleven columns read with their typed getters (`GetInt64`, `GetString`, `GetBoolean`, `GetInt32`, `GetDecimal`, `GetDouble`, `GetDateTime`, `GetGuid`), checksums with `RowChecksum` over the same values the reference uses, through `BenchProtocol.TimeAsync`, `AllocBytesPerOp` measured as the README requires. These runners read correctly only once Task 10's codecs exist and are representative only with Task 18's pool; Task 18 runs them with checksums verified.
2. Early measurement (riskiest assumption), a probe rather than the rows, because the rows need codecs and a pool that do not exist yet: read `tests/Darkraise.Benchmarks/README.md` §Dispatching and `python3 tools/benchmarks/run.py --help`, start `postgres-18`, run the reference's two rows locally (`efcore-bench`), and time a scratch, uncommitted copy of the two runners that holds one connection for the whole pass and selects `is_active`, `balance`, `score`, `created` and `external_id` cast `::text` (read with `GetString`, checksum not compared). Record in the ledger the command, both timings, the ratios, `allocBytesPerOp`, and the probe's differences from the rows (no prepared statements, one held connection instead of a pooled open per unit, five text casts), and report them to the owner in the task's notes. A probe ratio above 2x on either row stops the plan: add it to the auto run's pending list with the measurement and wait for the ruling (decision 6).
````

## A7 — Task 10
Reason: Task 6 already reads int2/int4/int8 with range checks; a separate reading `Int16Codec` would duplicate that block.
Cost if wrong: none; the file only writes `int2`.
### Old
````text
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/Int16Codec.cs`
````
### New
````text
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/Int16Codec.cs` (writes `int2`; reads through the integer read and range check Task 6 already has, moved into one helper the three integer codecs share, with no second copy)
````

## A8 — Task 18
Reason: after A6, the driver rows first become complete and representative here, and otherwise first run in Task 23's pool dispatch.
Cost if wrong: one local bench run.
### Old
````text
Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS
````
### New
````text
Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900`
Then, with the servers still up and every codec and the pool in place, run `data.postgres.driver.bykey`, `.list` and `.insert` locally against `postgres-18` with the command Task 7 recorded in the ledger, checksums verified; record the ratios and `allocBytesPerOp` in the ledger and report them to the owner (recorded, not failed, decision 6). Then `python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`.
Expected: PASS, and the three rows' checksums verified.
````

## A9 — Task 8
Reason: `pg_hba.conf` is first-match, so a loopback-sourced connection would authenticate the test roles by `trust`, and A4's connect-only assertions would still pass.
Cost if wrong: the reorder changes nothing.
### Old
````text
1. `pg_hba.conf`: `local all all trust`, the image's loopback `trust` lines, `host all darkraise 0.0.0.0/0 scram-sha-256` (and `::/0`), `hostssl all darkraise_scram,darkraise_scram_nfkc all scram-sha-256`, `hostssl all darkraise_password all password`, `host all darkraise_md5 all md5`. `darkraise-roles.sql` creates the four roles with `LOGIN` and their passwords, `darkraise_md5` under `SET password_encryption = 'md5'`, and grants them the test database.
````
### New
````text
1. `pg_hba.conf`, in this order (first match wins): `hostssl all darkraise_scram,darkraise_scram_nfkc all scram-sha-256`, `hostssl all darkraise_password all password`, `host all darkraise_md5 all md5`, then `local all all trust`, the image's loopback `trust` lines, and `host all darkraise 0.0.0.0/0 scram-sha-256` (and `::/0`), so the role lines win even for a connection arriving from loopback; `test_data_servers.py` asserts that every role line precedes every `trust` line. `darkraise-roles.sql` creates the four roles with `LOGIN` and their passwords, `darkraise_md5` under `SET password_encryption = 'md5'`, and grants them the test database.
````

## A10 — Task 19
Reason: `is ArgumentException` accepts parser bugs (`ArgumentOutOfRangeException`, `ArgumentNullException`); a 1 MiB `MaxRequest` flags a valid 1 MiB message; the oracle test's file is not named.
Cost if wrong: a derived argument exception is reported as a crash, the safer direction.
### Old
````text
1. `FuzzTarget.Expected` (C-11); the oracle uses it when set, installs `DatabaseBuffers.RequestedForTests` beside `CodecBuffers.AcquiredForTests` on its worker thread.
2. Four targets in `FuzzTargets.All`: messages (reader over an in-memory stream of the input, covering startup, auth, row description, data rows, errors, `ParameterStatus`, `NoticeResponse`, `NotificationResponse`, `NegotiateProtocolVersion`, copy responses), values (first byte selects the kind; `Expected` also allows `InvalidCastException`), scram (server-first and server-final parser), connstring (`PostgresSourceOptions.Parse`, `Expected` = `ArgumentException`). Each drives the async reader over an in-memory stream so awaits complete on the oracle's thread; `SourcePaths` lists each target's own file and the driver folders it reaches. Each target sets `DatabaseLimits` with `MaxMessageBytes = MaxRowBytes = MaxFieldBytes = 1 MiB` (and `MaxColumns = 1,664`, `MaxScramIterations = 4,096`), `FuzzBudgets.MaxRequest` = 1 MiB for messages and values and 64 KiB for scram and connstring, and `IdentifyBudget`, `BufferBudget` and `HeapCeiling` in the same ratios to `MaxRequest` as `PngDecodeTarget.Target`.
````
### New
````text
1. `FuzzTarget.Expected` (C-11); the oracle uses it when set, installs `DatabaseBuffers.RequestedForTests` beside `CodecBuffers.AcquiredForTests` on its worker thread. `FuzzOracleTests::Expected_family_is_honoured` goes into the existing `tests/Darkraise.Tests/Imaging/Fuzzing/FuzzOracleTests.cs`.
2. Four targets in `FuzzTargets.All`: messages (reader over an in-memory stream of the input, covering startup, auth, row description, data rows, errors, `ParameterStatus`, `NoticeResponse`, `NotificationResponse`, `NegotiateProtocolVersion`, copy responses; `Expected = e => e is DatabaseException`), values (first byte selects the kind; `Expected = e => e is DatabaseException or InvalidCastException`), scram (server-first and server-final parser; `Expected = e => e is DatabaseException`), connstring (`PostgresSourceOptions.Parse`, `Expected = e => e.GetType() == typeof(ArgumentException)`: exact type, so an `ArgumentOutOfRangeException` or `ArgumentNullException` from a parser bug stays a crash; spec §3.2 makes `ArgumentException` the parser's refusal, which A19's "a `DatabaseException` subclass" does not anticipate). Each drives the async reader over an in-memory stream so awaits complete on the oracle's thread; `SourcePaths` lists each target's own file and the driver folders it reaches. Each target sets `DatabaseLimits` with `MaxMessageBytes = MaxRowBytes = MaxFieldBytes = 1 MiB` (and `MaxColumns = 1,664`, `MaxScramIterations = 4,096`), `FuzzBudgets.MaxRequest` = 1 MiB + 5 bytes for messages and values (Task 2's largest request for a 1 MiB message: the type byte and the length word) and 64 KiB for scram and connstring, and `IdentifyBudget`, `BufferBudget` and `HeapCeiling` in the same ratios to `MaxRequest` as `PngDecodeTarget.Target`.
````

## A11 — Task 3
Reason: the `sslrootcert` mapping that A3 adds needs a unit test before Task 9 depends on it.
Cost if wrong: one extra assertion.
### Old
````text
- `ConnectionStringTests::Uri_forms_map_to_the_same_options` (unit): `postgresql://u%40x:p%3Aw@db.example:6543/app?sslmode=verify-full&application_name=a%20b` and the `postgres://` scheme give `Username="u@x"`, `Password="p:w"`, `Host="db.example"`, `Port=6543`, `Database="app"`, `SslMode=VerifyFull`, `ApplicationName="a b"`.
````
### New
````text
- `ConnectionStringTests::Uri_forms_map_to_the_same_options` (unit): `postgresql://u%40x:p%3Aw@db.example:6543/app?sslmode=verify-full&sslrootcert=%2Fcerts%2Fca.crt&application_name=a%20b` and the `postgres://` scheme give `Username="u@x"`, `Password="p:w"`, `Host="db.example"`, `Port=6543`, `Database="app"`, `SslMode=VerifyFull`, `RootCertificate="/certs/ca.crt"`, `ApplicationName="a b"`; a URI with `?options=-c%20x%3Dy` throws `ArgumentException` naming `options`.
````

## A12 — Task 13
Reason: 64 MiB of responses exceeds the 16 MiB drain bound of Step 3, so the deadlock test deadlocks under the natural design; `Timeout` names the connect option.
Cost if wrong: 2 MiB of responses still exercises reading concurrently with the write through 8 KiB socket buffers.
### Old
````text
- `BatchTests::Large_batches_do_not_deadlock` (unit, scripted server with 8 KiB socket buffers that answers each `Execute` as it arrives with a 1 MiB `DataRow` stream before reading on): a batch of 64 statements whose requests total over 1 MiB completes and returns every row (A36).
- `BatchTests::A_server_that_never_reads_times_out` (unit, scripted server that accepts and never reads): with `Timeout = 1 s` a 16 MiB batch throws `DatabaseTimeoutException` within 3 seconds and the connection is broken (A36).
````
### New
````text
- `BatchTests::Large_batches_do_not_deadlock` (unit, scripted server with 8 KiB socket buffers that answers each `Execute` as it arrives with a 32 KiB `DataRow` stream before reading on): a batch of 64 statements whose requests total over 1 MiB and whose responses total 2 MiB (over A36's 1 MiB, under `MaxDrainBytes`) completes and returns every row (A36).
- `BatchTests::A_server_that_never_reads_times_out` (unit, scripted server that accepts and never reads): with `DatabaseCommand.Timeout = 1 s` (the command timeout, not C-4's connect `Timeout`) a 16 MiB batch throws `DatabaseTimeoutException` within 3 seconds and the connection is broken (A36).
````

## A13 — Task 16
Reason: C-4's `Timeout` is the connect timeout; these tests mean the command timeout.
Cost if wrong: a wording change only.
### Old
````text
- `CancellationTests::Timeout_sends_cancel_to_the_same_endpoint` (unit, scripted): with `Timeout = 200 ms` the scripted server receives a `CancelRequest` (code 80877102) carrying the backend key on a second connection to the same port; it answers `57014`; the command throws `DatabaseTimeoutException` with both flags false and the connection's next command succeeds.
- `CancellationTests::A_command_completing_despite_cancel_closes_its_connection` (unit, scripted, `BeforeCancelSend` holding the cancel until the command's `ReadyForQuery` was read): the command returns its result and the connection reports closed.
- `CancellationTests::No_ready_within_cancellation_timeout_breaks` (unit, scripted that ignores the cancel): `DatabaseTimeoutException` with `OutcomeUnknown == true` after `Timeout + CancellationTimeout`; a token-cancelled variant throws `OperationCanceledException` whose inner exception is a `DatabaseConnectionException` with `OutcomeUnknown == true`.
- `CancellationTests::No_cancel_after_the_command_ended` (unit): 1,000 commands with a timeout equal to their scripted latency send no `CancelRequest` after their `ReadyForQuery` was read (registration disposed first).
- `CancellationTests::Timeout_bounds_each_wait_not_caller_pauses` (unit): a caller pausing 2 s between `ReadAsync` calls with `Timeout = 1 s` on buffered rows does not time out (F7).
- Behaviour test `Cancelling.Sleep_timeout_and_token` (integration): `SELECT pg_sleep(10)` with `Timeout = 1 s` throws `DatabaseTimeoutException` within 8 seconds; a token cancelled after 1 s throws `OperationCanceledException`; in both cases a next command on the same source returns only its own `SELECT 2` result (A14).
````
### New
````text
- `CancellationTests::Timeout_sends_cancel_to_the_same_endpoint` (unit, scripted): with `DatabaseCommand.Timeout = 200 ms` the scripted server receives a `CancelRequest` (code 80877102) carrying the backend key on a second connection to the same port; it answers `57014`; the command throws `DatabaseTimeoutException` with both flags false and the connection's next command succeeds.
- `CancellationTests::A_command_completing_despite_cancel_closes_its_connection` (unit, scripted, `BeforeCancelSend` holding the cancel until the command's `ReadyForQuery` was read): the command returns its result and the connection reports closed.
- `CancellationTests::No_ready_within_cancellation_timeout_breaks` (unit, scripted that ignores the cancel): `DatabaseTimeoutException` with `OutcomeUnknown == true` after the command timeout plus `CancellationTimeout`; a token-cancelled variant throws `OperationCanceledException` whose inner exception is a `DatabaseConnectionException` with `OutcomeUnknown == true`.
- `CancellationTests::No_cancel_after_the_command_ended` (unit): 1,000 commands with a `DatabaseCommand.Timeout` equal to their scripted latency send no `CancelRequest` after their `ReadyForQuery` was read (registration disposed first).
- `CancellationTests::Timeout_bounds_each_wait_not_caller_pauses` (unit): a caller pausing 2 s between `ReadAsync` calls with `DatabaseCommand.Timeout = 1 s` on buffered rows does not time out (F7).
- Behaviour test `Cancelling.Sleep_timeout_and_token` (integration): `SELECT pg_sleep(10)` with `DatabaseCommand.Timeout = 1 s` throws `DatabaseTimeoutException` within 8 seconds; a token cancelled after 1 s throws `OperationCanceledException`; in both cases a next command on the same source returns only its own `SELECT 2` result (A14). (C-4's `Timeout` is the connect timeout and is not what these tests set.)
````

## A14 — Task 21
Reason: both publishes share the project's intermediate directory, where ILC writes the map, so the second publish overwrites the first one's map.
Cost if wrong: the copy finds no file on the first local publish, and the implementer corrects the path.
### Old
````text
3. Workflow edits and their pins; run both publishes locally under the memory cap and the check on their maps; record the sizes in the ledger (A24).
````
### New
````text
3. Workflow edits and their pins. ILC writes the map into the project's intermediate `native/` directory (expected `tests/Darkraise.Data.AotTests/obj/Release/net10.0/linux-x64/native/darkraise-data-tests.map.xml`; confirm the path after the first local publish), which both publishes share, so the second overwrites the first: right after the default publish, copy its map to `$RUNNER_TEMP/data-aot.map.xml`, and right after the `none` publish copy its map to `$RUNNER_TEMP/data-aot-none.map.xml`; `Data driver selection` reads those two copies and the two `-o` binaries, and `DataAotStepsTests` pins both copy lines. Run both publishes locally under the memory cap the same way, run the check on the two copies, and record the sizes in the ledger (A24).
````

## A15 — Task 22
Reason: only `BehaviourSuiteTests` may carry `Category=Database`, so a sample test in `Darkraise.Tests` that "skips without servers" never runs in any CI suite.
Cost if wrong: the sample runs in the data suites, whose minimum-count checks tolerate one more test.
### Old
````text
- `DriverDocumentationTests::Readme_sample_equals_the_test_body` (unit): the code block under the README's driver section equals the body of `Readme_sample_runs` between `// README:postgres-driver` and `// README:end` (as `CodecDocumentationTests` compares), and `Readme_sample_runs` compiles (it skips without servers) (A26).
````
### New
````text
- `DriverDocumentationTests::Readme_sample_equals_the_test_body` (unit): the code block under the README's driver section equals the body of the behaviour test `Readme.Sample` in a new `tests/Darkraise.Data.Testing/Behaviour/Postgres/Readme.cs`, between `// README:postgres-driver` and `// README:end` (as `CodecDocumentationTests` compares). `Readme.Sample` is a postgres behaviour test per C-7 (registered in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES`, its file wrapped in the symbol, temp tables only, so Task 20's isolation scan passes), so the `data` and `data-aot` suites run it against every postgres server; a test outside `BehaviourSuiteTests` may not carry `Category=Database` and would skip in every CI suite. Format the new file with csharpier and add `tests/Darkraise.Data.Testing` to this task's `git add` (A26).
````

## A16 — Task 23
Reason: the worktree's branch is `auto/data-postgres-driver`, while the push and `tools/ci-dispatch.sh` need the current branch to be `feat/data-postgres-driver`; a fuzz fix lands after the CI run and changes other targets' code hashes.
Cost if wrong: the rename is a no-op if the branch already has the name; a controller that needs the old name recovers it with `git branch auto/data-postgres-driver feat/data-postgres-driver`.
### Old
````text
`ALLOW_PUSH=1 git push -u origin feat/data-postgres-driver` (programme spec §5.3 exception for `feat/**`), then `tools/ci-wait.sh --event push`.
Expected: every job green, including `Data tests`, `Data tests (NativeAOT)`, `Data runs agree` and `Data driver selection` (A1, A23, A24).
Then `tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.driver.*'` and read the `bench-report` artifact: the three rows report ratio and `allocBytesPerOp`; report them to the owner (a ratio above 1.2x is recorded, not failed, decision 6) (A27).

- [ ] **Step 4: Fuzz campaigns to the floor**

For each of the four ids: `tools/ci-dispatch.sh --expect-step "Fuzz campaign" fuzz=<id> fuzz_minutes=65`, download the run's artifact, `python3 tools/fuzz/run.py take <artifact dir> --store tests/assets/verification/fuzz`; a finding becomes a repro and a fix (systematic-debugging), then the campaign reruns. Then `python3 tools/gates/fuzz_floor.py`.
````
### New
````text
If `git symbolic-ref --short HEAD` is not `feat/data-postgres-driver`, rename the branch first with `git branch -m feat/data-postgres-driver`: CI's push trigger and the `ALLOW_PUSH` exception cover only `feat/**`, and `tools/ci-dispatch.sh` dispatches on the current branch's name. Then `ALLOW_PUSH=1 git push -u origin feat/data-postgres-driver` (programme spec §5.3 exception for `feat/**`), then `tools/ci-wait.sh --event push`.
Expected: every job green, including `Data tests`, `Data tests (NativeAOT)`, `Data runs agree` and `Data driver selection` (A1, A23, A24).
Then `tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.driver.*'` and read the `bench-report` artifact: the three rows report ratio and `allocBytesPerOp`; report them to the owner (a ratio above 1.2x is recorded, not failed, decision 6) (A27).

- [ ] **Step 4: Fuzz campaigns to the floor**

For each of the four ids: `tools/ci-dispatch.sh --expect-step "Fuzz campaign" fuzz=<id> fuzz_minutes=65`, download the run's artifact, `python3 tools/fuzz/run.py take <artifact dir> --store tests/assets/verification/fuzz`; a finding becomes a repro and a fix (systematic-debugging). A fix is committed and pushed (`ALLOW_PUSH=1 git push`), Step 3's CI wait is repeated for the new HEAD, and then every target whose `SourcePaths` include a file the fix changed reruns its campaign, not only the one that found it, since gate 4 counts only campaigns whose `codeHash` matches the final code. Then `python3 tools/gates/fuzz_floor.py`.
````

## A17 — Header
Reason: every server step writes to `"$SCRATCH/servers.json"`, and neither the header nor any task defines `SCRATCH`.
Cost if wrong: one redundant sentence.
### Old
````text
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends.
````
### New
````text
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. The tasks' commands use `"$SCRATCH/servers.json"`: set `SCRATCH` to the session's scratchpad directory in the same shell command that runs them (start the command line with `export SCRATCH=<the session's scratchpad directory> &&`), because a variable set in an earlier tool call may be gone; it must never be empty, or the servers file and what is written beside it land in `/`.
````

## A18 — Header
Reason: a count limit's declared size is not in bytes, and `MaxArrayLength` is a caller-side write cap that the server never declares; the spec (§3.6, A20) fixes the message's content, not a unit.
Cost if wrong: one wording change in a later task's limit message; no test matches the unit.
### Old
````text
**C-3 Limits and buffers:** `public sealed class DatabaseLimits` (`Darkraise.Data.Drivers`), settable `init` properties with defaults `MaxFieldBytes = 64 MiB (67,108,864)`, `MaxRowBytes = 65 MiB (68,157,440)`, `MaxMessageBytes = 65 MiB (68,157,440)`, `MaxArrayLength = 10,000,000`, `MaxDrainBytes = 16 MiB (16,777,216)`, `MaxColumns = 1,664`, `MaxScramIterations = 100,000`. `internal static class DatabaseBuffers` (`Darkraise.Data.Drivers`): `byte[] Rent(int length)`, `void Return(byte[] buffer)`, `[ThreadStatic] internal static Action<long>? RequestedForTests`, invoked with every requested length before the array is taken. A limit violation's message is `"<Property> is <value>; the server declared <size> bytes in <message type>"`.
````
### New
````text
**C-3 Limits and buffers:** `public sealed class DatabaseLimits` (`Darkraise.Data.Drivers`), settable `init` properties with defaults `MaxFieldBytes = 64 MiB (67,108,864)`, `MaxRowBytes = 65 MiB (68,157,440)`, `MaxMessageBytes = 65 MiB (68,157,440)`, `MaxArrayLength = 10,000,000`, `MaxDrainBytes = 16 MiB (16,777,216)`, `MaxColumns = 1,664`, `MaxScramIterations = 100,000`. `internal static class DatabaseBuffers` (`Darkraise.Data.Drivers`): `byte[] Rent(int length)`, `void Return(byte[] buffer)`, `[ThreadStatic] internal static Action<long>? RequestedForTests`, invoked with every requested length before the array is taken. A violation of a limit on what the server sends has the message `"<Property> is <value>; the server declared <size> <unit> in <message type>"` (the text Task 2's `BackendMessage.LimitExceeded` builds), where `<unit>` is what the limit counts: `bytes` for the byte limits, `columns` or `fields` for `MaxColumns`, `iterations` for `MaxScramIterations`. `MaxArrayLength` limits what the caller writes, so its `ArgumentException` names `MaxArrayLength`, its value and the array's length, without "the server declared".
````

## A19 — Task 3
Reason: Step 3.2 says every unknown query key is named and that `;;` is an escape, but spec §3.2/R5 forbids quoting URI text that can be part of a password, and Npgsql's grammar skips `;;` as an empty pair.
Cost if wrong: the step describes the code as it already is, so the only risk is wording.
### Old
````text
2. `ConnectionStringParser` handles `key=value;` (quoted values with `"` or `'`, `;;` escapes as Npgsql) and the two URI schemes (percent-decoding; the query keys `sslmode` → `SslMode`, `sslrootcert` → `RootCertificate`, `application_name` → `ApplicationName` and `connect_timeout` → `Timeout` (seconds) map to their options, while `options` and every other query key throw `ArgumentException` naming the key); `allow` maps to an `ArgumentException` naming `Prefer`; the driver reads no environment variable and no password file. Task 5's `Connecting` URI form carries `sslmode` and `sslrootcert` once Task 9 switches the behaviour host to `VerifyFull`.
````
### New
````text
2. `ConnectionStringParser` handles `key=value;` with the `DbConnectionStringBuilder` grammar Npgsql uses (quoted values with `"` or `'`, the quote doubled inside; `==` in a keyword for `=`; an empty pair such as `;;` is skipped, so a value holding `;` must be quoted) and the two URI schemes (percent-decoding; the query keys `sslmode` → `SslMode`, `sslrootcert` → `RootCertificate`, `application_name` → `ApplicationName` and `connect_timeout` → `Timeout` (seconds) map to their options, while `options` and every other query key throw `ArgumentException`: a key that is one of libpq's own connection parameters (a fixed list in the parser) is named, and any other key gets a message that lists the four supported keys without quoting the key, because in a malformed URI the query can hold part of a password (spec §3.2, R5)); `allow` maps to an `ArgumentException` naming `Prefer`; the driver reads no environment variable and no password file. Task 5's `Connecting` URI form carries `sslmode` and `sslrootcert` once Task 9 switches the behaviour host to `VerifyFull`.
````

## A20 — Task 23
Reason: a push runs only the Linux pool, so the TLS unit tests' PKCS#12-reloaded certificate (and every new data unit test) is never run on Windows or macOS in this epic.
Cost if wrong: one extra `windows=true macos=true` dispatch run at the end of the epic.
### Old
````text
Then `tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.driver.*'` and read the `bench-report` artifact: the three rows report ratio and `allocBytesPerOp`; report them to the owner (a ratio above 1.2x is recorded, not failed, decision 6) (A27).
````
### New
````text
Then `tools/ci-dispatch.sh windows=true macos=true` and `tools/ci-wait.sh --event workflow_dispatch` for that run. Expected: every job green. The core suite's `Darkraise.Tests.Data` unit tests run on Windows and macOS, including `TlsTests`, whose scripted server reloads its ECDsa certificate through `X509CertificateLoader.LoadPkcs12` so that SChannel can use the key; the behaviour tests skip there because no server is announced. A failure on either platform becomes a repro and a fix (systematic-debugging): commit it, push it (`ALLOW_PUSH=1 git push`), and repeat the push wait and this dispatch for the new HEAD.
Then `tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.driver.*'` and read the `bench-report` artifact: the three rows report ratio and `allocBytesPerOp`; report them to the owner (a ratio above 1.2x is recorded, not failed, decision 6) (A27).
````
