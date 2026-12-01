# PostgreSQL Driver Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Compile the `Darkraise.Data.Drivers` contract for the first time and build `Darkraise.Data.Drivers.Postgres`, a BCL-only, NativeAOT-clean asynchronous PostgreSQL client with its pool, fuzz targets, behaviour tests, benchmark runners and CI servers.

**Architecture:** Contract types and the one pool live in `src/Darkraise/Data/Drivers`; the driver in `src/Darkraise/Data/Drivers/Postgres` (protocol, authentication, codecs, connection, command, reader). Tests without a server run against scripted streams and a loopback scripted server; behaviour tests in `Darkraise.Data.Testing` run against PostgreSQL 14 and 18 under the JIT and NativeAOT. Built bottom-up, with a walking skeleton (connect, `SELECT 1`, three codecs) and the early speed measurement before the remaining codecs, the pool and TLS.

**Tech Stack:** .NET 10 BCL (`Socket`, `NetworkStream`, `SslStream`, `System.Security.Cryptography`, `System.Diagnostics.Metrics`), xUnit v3 on Microsoft Testing Platform, Python 3 tools, Docker Compose, OpenSSL, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-11-30-data-postgres-driver-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8, with risk-3 tasks (untrusted input, credentials, TLS, concurrency)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-11-30 — dforge:judge-opus — executability 15 / coherence 14 / coverage 16 / assumptions 16 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL; the driver references only `Darkraise.Data.Drivers`, `Darkraise.Logging` and the BCL (guard G5, architecture §3.10); no third-party package anywhere in `src/Darkraise`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`, gate 8). Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn` other than `CS1591` (`DataArchitectureAcceptanceTests.a9_the_core_project_turns_warnings_into_errors`). Consumers add `DRDATA001` to their own `NoWarn`.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`), no reflection invoke (G3), no `UnconditionalSuppressMessage` (G4) in the driver.
- R5: the password and parameter values never reach a log line, an exception message or `ToString` unless `Log Parameters=true` (logs) or `Include Error Detail=true` (server error text).
- R4: every length, count and iteration number read from the server is checked against `DatabaseLimits` before the allocation or work it sizes; malformed input fails only with a `DatabaseException` subclass (plus §3.5's `InvalidCastException` for a well-formed value the CLR type cannot hold).
- An adapted Npgsql file opens with the three-line header `// Origin: https://github.com/npgsql/npgsql/blob/<tag>/<path>`, `// Version: Npgsql <version>, adapted for Darkraise.Data.`, `// Licence: PostgreSQL License (THIRD-PARTY-NOTICES.md).`, with `<tag>` the Npgsql 10.0 release tag current when the first porting task runs; `THIRD-PARTY-NOTICES.md` gains `[Npgsql](https://github.com/npgsql/npgsql) <version>` in the first change that adapts. No file under `tests/` adapts Npgsql.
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

## Contracts

**C-1 Contract types** (`src/Darkraise/Data/Drivers/`, namespace `Darkraise.Data.Drivers`, architecture §3.2 as amended by spec §3.1). Abstract classes with `private protected` constructors: `DatabaseSource : IAsyncDisposable` (`DatabaseLimits Limits { get; }`, `abstract ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)`); `DatabaseConnection : IAsyncDisposable` (`abstract DatabaseCommand CreateCommand(string sql)`, `abstract DatabaseBatch CreateBatch()`, `abstract ValueTask<DatabaseTransaction> BeginTransactionAsync(System.Data.IsolationLevel isolationLevel, CancellationToken cancellationToken = default)`); `DatabaseCommand` (`abstract ParameterWriter Parameters { get; }`, `TimeSpan? Timeout { get; set; }` — null uses the source default, `TimeSpan.Zero` means none; `abstract ValueTask<long> ExecuteAsync(CancellationToken)`, `abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken)`); `ParameterWriter` (one `Add` overload per `ScalarKind` CLR type, `AddNull(ScalarKind kind)`, `AddArray<T>(ReadOnlySpan<T> values)`); `RowReader : IAsyncDisposable` (`ValueTask<bool> ReadAsync(CancellationToken)`, `ValueTask<bool> NextResultAsync(CancellationToken)`, `int FieldCount`, `string GetFieldName(int ordinal)`, `int GetOrdinal(string name)`, `long RecordsAffected`, `bool IsNull(int ordinal)`, one getter per kind: `GetBoolean`, `GetInt16`, `GetInt32`, `GetInt64`, `GetSingle`, `GetDouble`, `GetDecimal`, `GetString`, `GetBytes`, `GetGuid`, `GetDateOnly`, `GetTimeOnly`, `GetDateTime`, `GetDateTimeOffset`, `GetTimeSpan`); `DatabaseBatch` (`ParameterWriter Add(string sql)`, `abstract ValueTask<long> ExecuteAsync(CancellationToken)` returning the sum of counts, `abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken)`); `DatabaseTransaction : IAsyncDisposable` (`CommitAsync`, `RollbackAsync`). `enum ScalarKind { Boolean, Int16, Int32, Int64, Single, Double, Decimal, String, Bytes, Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan }`.

**C-2 Exceptions** (`Darkraise.Data.Drivers`): `DatabaseException : Exception` with `bool IsTransient { get; }`, `bool OutcomeUnknown { get; }` (both settable through protected/internal constructors); subclasses `DatabaseProtocolException`, `DatabaseConnectionException`, `DatabaseTimeoutException`, `DatabaseServerException` (`SqlState`, `Severity`, `MessageText`, `Detail`, `Hint`, `Position` (int?), `SchemaName`, `TableName`, `ColumnName`, `ConstraintName`, `StatementIndex` (int?)). Cancellation is `OperationCanceledException`, never wrapped.

**C-3 Limits and buffers:** `public sealed class DatabaseLimits` (`Darkraise.Data.Drivers`), settable `init` properties with defaults `MaxFieldBytes = 64 MiB (67,108,864)`, `MaxRowBytes = 65 MiB (68,157,440)`, `MaxMessageBytes = 65 MiB (68,157,440)`, `MaxArrayLength = 10,000,000`, `MaxDrainBytes = 16 MiB (16,777,216)`, `MaxColumns = 1,664`, `MaxScramIterations = 100,000`. `internal static class DatabaseBuffers` (`Darkraise.Data.Drivers`): `byte[] Rent(int length)`, `void Return(byte[] buffer)`, `[ThreadStatic] internal static Action<long>? RequestedForTests`, invoked with every requested length before the array is taken. A limit violation's message is `"<Property> is <value>; the server declared <size> bytes in <message type>"`.

**C-4 Options:** `public sealed class PostgresSourceOptions` (`Darkraise.Data.Drivers.Postgres`): `Host`, `Port` (5432), `Database`, `Username`, `Password`, `SslMode` (`PostgresSslMode.Require`), `TrustServerCertificate`, `RootCertificate` (PEM path), `Timeout` (15 s), `CommandTimeout` (30 s), `CancellationTimeout` (2 s), `ApplicationName`, `SearchPath`, `Pooling` (true), `MinimumPoolSize` (0), `MaximumPoolSize` (100), `ConnectionIdleLifetime` (300 s), `ConnectionPruningInterval` (10 s), `MaxAutoPrepare` (64), `AutoPrepareMinUsages` (2), `NoResetOnClose` (false), `IncludeErrorDetail` (false), `LogParameters` (false), `Logger` (`ISimpleLogger?`), `Limits` (`DatabaseLimits`); `static PostgresSourceOptions Parse(string connectionString)` for keyword strings and `postgresql://`/`postgres://` URIs; `ToString()` prints keywords with `Password=***`. Internal test seams on the options: `internal Action<ReadOnlyMemory<byte>>? WriteObserver` (called once per socket write with the bytes written) and `internal Func<CancellationToken, Task>? BeforeCancelSend` (awaited before a `CancelRequest` is sent). `public enum PostgresSslMode { Disable, Prefer, Require, VerifyCA, VerifyFull }`. `public sealed class PostgresSource : DatabaseSource` with constructors `(PostgresSourceOptions options)` and `(string connectionString)`.

**C-5 Internals granted:** `Darkraise.csproj` adds `InternalsVisibleTo Include="Darkraise.Data.Testing"`. Consumers of the public types (`Darkraise.Tests`, `Darkraise.Data.Testing`, `Darkraise.Data.AotTests`, `Darkraise.Benchmarks`, `Darkraise.Imaging.Testing`) add `DRDATA001` to `NoWarn`.

**C-6 Scripted server:** `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs`, an `IAsyncDisposable` loopback TCP listener on 127.0.0.1 with an ephemeral port: `ScriptedServer.StartAsync(Func<ScriptedSession, CancellationToken, Task> script, ScriptedServerOptions? options = null)`, `int Port`; `ScriptedSession` reads frontend messages (`ReadStartupAsync`, `ReadMessageAsync` returning type byte and body), writes backend messages (`SendAsync(byte type, ReadOnlyMemory<byte> body)`, helpers `SendAuthenticationOkAsync`, `SendReadyForQueryAsync(byte status)`, `SendErrorAsync(IReadOnlyDictionary<char,string> fields)`), `CloseAsync()`, `AbortAsync()` (reset), and records every received message in `Received`. `ScriptedServerOptions.ReceiveBufferSize`/`SendBufferSize` set small socket buffers. Scripted streams for pure protocol tests: `ScriptedStream` (a `Stream` over a fixed byte sequence, optionally split into reads of given sizes).

**C-7 Behaviour tests:** postgres behaviour tests live in `tests/Darkraise.Data.Testing/Behaviour/Postgres/`, namespace `Darkraise.Data.Testing.Behaviour.Postgres`, each `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered in `BehaviourSuite.All` with provider `"postgres"` under `#if DATA_DRIVER_POSTGRES`. `PostgresServers.Options(DatabaseServer server, string? role = null)` (same folder) builds `PostgresSourceOptions` for a server; until Task 9 it sets `SslMode = Disable`, from Task 9 on `SslMode = VerifyFull`, `RootCertificate = server.Ca`, host `127.0.0.1`. Every test uses temporary tables, or a schema `drt_<random 8 hex>` it creates and drops in `finally`; roles come only from the init script; server-wide state changed by a test is restored.

**C-8 Servers file:** each entry gains `"ca"` (absolute path of the CA PEM, or null) and `"roles"` (object: `"scram"`, `"password"`, `"md5"`, `"scram_nfkc"` → `{"user","password"}`, empty for non-postgres). Role users: `darkraise_scram`, `darkraise_password`, `darkraise_md5`, `darkraise_scram_nfkc` (password `Pässwört_1`, already NFKC). `DatabaseServer` gains `string? Ca` and `IReadOnlyDictionary<string, DatabaseRole> Roles` with `record DatabaseRole(string User, string Password)`. Certificate directory: `<servers file>.certs/` (CA `ca.crt`, `server.crt`, `server.key`, SAN `IP:127.0.0.1` only). Compose service `postgres-14` (labels `darkraise.provider=postgres`, `darkraise.version=14`, `darkraise.port=5432`, tmpfs at `/var/lib/postgresql/data`). Container paths `/etc/darkraise/{server.crt,server.key,pg_hba.conf}`, init script `/docker-entrypoint-initdb.d/darkraise-roles.sql`.

**C-9 Build switch:** MSBuild property `DataDrivers` (default `postgres`), defining `DATA_DRIVER_POSTGRES` when it contains `postgres`; passed on the command line as `-p:DataDrivers=none`.

**C-10 Test filter:** `DARKRAISE_DATA_TESTS`, comma-separated substrings; `BehaviourRows.For` keeps tests whose name contains one of them; unset or empty keeps all.

**C-11 Fuzz targets:** ids `data-postgres-messages`, `data-postgres-values`, `data-postgres-scram`, `data-postgres-connstring` (pattern `^[a-z0-9-]+$`); register assets `fuzz.<id>`. `FuzzTarget` gains `Func<Exception, bool>? Expected` (null keeps today's rule: `FileFormatException` and not `CodecFaultException`).

**C-13 Pool construction:** `internal sealed record ConnectionPoolOptions(string PoolName, int MinimumSize = 0, int MaximumSize = 100, TimeSpan? IdleLifetime = null /* 300 s */, TimeSpan? PruningInterval = null /* 10 s */, TimeSpan? WaitTimeout = null /* 15 s */, ISimpleLogger? Logger = null, TimeProvider? Time = null /* TimeProvider.System */)`; `new ConnectionPool<TConnection>(ConnectionPoolOptions options, PooledConnectionDriver<TConnection> driver)`; `PoolName` is `host:port/database`; tests pass a hand-written `TimeProvider` subclass (no package).

**C-12 Benchmark runners:** `BenchCommand` rows `data.postgres.driver.bykey`, `data.postgres.driver.list`, `data.postgres.driver.insert` as `AsyncRowRunner`s reading `connection-postgres.json`, connecting with `SSL Mode=Disable`, returning `RowResult` with `AllocBytesPerOp`.

## Assumptions (evidence)

- The data module holds no type today; `src/Darkraise/Data` has only `README.md` and `.editorconfig` (CS1591 error) — Explore fact sheet, 2026-11-30.
- Fuzz target ids must match `^[a-z0-9-]+$` (`tools/fuzz/run.py:41`, `.github/workflows/ci.yml:345`, `tools/tests/test_workflows.py:572`), so the spec's `fuzz.data.postgres.*` names become `fuzz.data-postgres-*` (C-11); the guard of A35 matches `fuzz.data-<name>-`. A forced rename, not a choice.
- `BehaviourRegistration` finds tests only in namespace `Darkraise.Data.Testing.Behaviour`; Task 5 widens it to that namespace and its sub-namespaces so `Behaviour/Postgres/` is found (C-7). The spec's `tests/Darkraise.Data.Testing/Postgres/` path becomes `Behaviour/Postgres/` for that reason.
- `Darkraise.Data.Testing.csproj` has no reference to `Darkraise.csproj` today; Task 5 adds it (`DataTestingProjectTests` forbids only `PackageReference`).
- `test_workflows.py`, `test_data_servers.py`, `test_data_ci_services_acceptance.py` (`SERVICES`, `ENTRY_KEYS`) and `test_data_aot_test_app_acceptance.py` pin exact CI and compose lines; Task 8 edits the compose pins and the `DARKRAISE_DATA_REQUIRE` lines of `portable-tests.yml` with their pins; Task 21 edits the publish, map-check, openssl and suite-size lines with theirs.
- `.dforge/suites.tsv` holds no passing run of the core suite with a duration, so the Task check is rule 4 (full suite every 3 tasks).
- `initdb` refuses a non-empty data directory and a file copied under a created container's tmpfs mount point is hidden: unverified — Task 8 verifies both images on the dev host.
- `openssl` is `/usr/bin/openssl`, OpenSSL 3.5.6 on the dev host (spec, 2026-11-30); on the pool hosts unverified — the end-of-epic push (Task 23) verifies it, and `tools/ci-tool-check.sh` names it if missing.
- The local command for the driver benchmark rows against `postgres-18`: unverified — Task 7 reads `tests/Darkraise.Benchmarks/README.md` §Dispatching and `tools/benchmarks/run.py --help` and records the command it ran.
- Npgsql 10.0's exact release tag: unverified — Task 3 (the first porting task) reads it from `https://github.com/npgsql/npgsql/releases` and writes it into the headers and notices.
- Fuzz campaigns run as `ci.yml` dispatches `fuzz=<id> fuzz_minutes=<1-300>` on the pool, and `tools/fuzz/run.py take <artifact> --store tests/assets/verification/fuzz` merges a campaign into the store (`tools/fuzz/run.py` docstring); gate 4 counts only campaigns whose `codeHash` matches the final code, so they run last (Task 23).

## Task index

1. Driver contract and exceptions
2. Protocol messages and limits
3. Options and connection strings
4. Authentication exchanges
5. Connection open and behaviour host
6. Commands, reader and first codecs
7. Benchmark runners and early speed check
8. CI servers: PostgreSQL 14, certificates, roles
9. TLS modes and certificate validation
10. Remaining scalar codecs
11. Array parameters
12. Server errors, redaction and logging
13. Batches and streamed writes
14. Prepared statement cache
15. Transactions
16. Timeout and cancellation
17. Connection pool
18. Driver on the pool: reset and idle rule
19. Fuzz targets
20. Behaviour test filter and second-run rule
21. One-provider build proof
22. Documentation and register write-backs
23. End-of-epic verification and fuzz campaigns

---

### Task 1: Driver contract and exceptions

**Files:**
- Create: `src/Darkraise/Data/Drivers/DatabaseSource.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseCommand.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseBatch.cs`
- Create: `src/Darkraise/Data/Drivers/ParameterWriter.cs`
- Create: `src/Darkraise/Data/Drivers/RowReader.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseTransaction.cs`
- Create: `src/Darkraise/Data/Drivers/ScalarKind.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseException.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseProtocolException.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseConnectionException.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseTimeoutException.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseServerException.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/ContractTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C-1, C-2

**Items:** 9

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Drivers/ContractTests.cs::Every_scalar_kind_has_one_parameter_overload_and_one_getter` (unit): given `Enum.GetValues<ScalarKind>()`, asserts exactly 15 members in the C-1 order, and that `ParameterWriter` declares exactly one public `Add` overload whose parameter type is each kind's CLR type (`bool, short, int, long, float, double, decimal, string, byte[], Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan`) and `RowReader` a `Get<Kind>(int)` returning it; fails today because the types do not exist.
- `ContractTests::ParameterWriter_takes_no_store_type` (unit): asserts no public member of `ParameterWriter` has a `string` parameter named like `storeType`/`dataTypeName` and `AddNull` has exactly one parameter of type `ScalarKind` (register row 9, decision 5); fails today for the same reason.
- `ContractTests::Exception_flags_default_to_false_and_carry_through` (unit): a `DatabaseConnectionException` built through its internal constructor with `isTransient: true, outcomeUnknown: false` reports `IsTransient == true`, `OutcomeUnknown == false`; the public message-only constructor reports both false; `DatabaseServerException` exposes the eleven C-2 properties, `StatementIndex` null by default.
- The existing `ModuleGuardTests::DataModule_HasNoViolation` and `NamespaceGuardTests::DataFolder_DeclaresOnlyDataNamespaces` now bind on real types (G1-G6, G8); they must pass with the new files.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Darkraise.Tests.Data --timeout 900`
Expected: build FAIL (`ScalarKind` not found).

- [ ] **Step 3: Implement**

1. Declare the C-1 abstract classes exactly as Contracts states, each with `[Experimental("DRDATA001")]`, `private protected` constructor and XML documentation on every public member (what the member does, its exceptions). `ParameterWriter`'s `Add` overloads and `RowReader`'s getters are `public abstract`; `AddArray<T>` documents which `T` it accepts (spec §3.5).
2. Declare the C-2 exceptions: base `DatabaseException(string message, Exception? inner = null)` public, plus an `internal` constructor taking `isTransient` and `outcomeUnknown`; `DatabaseServerException` gets an internal constructor taking every field. Document in `IsTransient`'s XML comment the spec §3.1 rule (true only when the server did not apply the work and the cause can clear by itself; inside a transaction a retry replays the whole transaction) and in `OutcomeUnknown`'s the "may have run" rule.
3. `DatabaseCommand.Timeout` is `TimeSpan?` (null: the source's `Command Timeout`; zero: none).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core Darkraise.Tests.Data --timeout 900`
Expected: PASS, including the guard tests.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git commit -m "feat(data): add the driver contract types"
```

### Task 2: Protocol messages and limits

**Files:**
- Create: `src/Darkraise/Data/Drivers/DatabaseLimits.cs`
- Create: `src/Darkraise/Data/Drivers/DatabaseBuffers.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Protocol/MessageWriter.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Protocol/MessageReader.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Protocol/BackendMessage.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Protocol/ErrorFields.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedStream.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageReaderTests.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/MessageWriterTests.cs`

**Interfaces:**
- Consumes: C-2
- Produces: C-3; internal `MessageReader` (async, over a `Stream`, one growable buffer from `DatabaseBuffers`, `ValueTask<BackendMessage> ReadAsync(CancellationToken)`, `ReadOnlySpan<byte>` field access for `DataRow`), `MessageWriter` (frontend messages into one buffer: `StartupMessage`, `SSLRequest`, `CancelRequest`, `Parse`, `Bind`, `Describe`, `Execute`, `Sync`, `Query`, `Close`, `PasswordMessage`, `SASLInitialResponse`, `SASLResponse`, `CopyFail`, `Terminate`)

**Items:** 7

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `MessageReaderTests::Reads_every_backend_message_type` (unit): given a `ScriptedStream` holding one each of `R` (Ok, MD5, SASL, SASLContinue, SASLFinal), `K`, `S`, `Z`, `T` (two columns), `D` (two fields, one NULL), `C`, `E`, `N`, `1`, `2`, `3`, `n`, `s`, `t`, `A`, `v`, `G`, `H`, `W`, split into 1-byte reads, asserts each `BackendMessage` type and decoded fields (`T` column names `a`,`b`, type OIDs 23 and 25; `D` field 0 bytes `00 00 00 01`, field 1 null; `C` tag `SELECT 1`); fails today because `MessageReader` does not exist.
- `MessageReaderTests::Rejects_a_declared_size_above_its_cap_before_requesting_it` (unit, theory over message length, row length, field length, column count): with `DatabaseLimits` set to cap N, a message declaring N+1 throws `DatabaseProtocolException` whose message contains the property name (`MaxMessageBytes`, `MaxRowBytes`, `MaxFieldBytes`, `MaxColumns`), the value N and the declared size, and `DatabaseBuffers.RequestedForTests` saw no request ≥ N+1 (A20).
- `MessageReaderTests::Rejects_malformed_bytes` (unit, theory: a length below 4, a negative field length other than -1, a `T` whose column count overruns the body, an unknown message type, a C-string without terminator, invalid UTF-8 in a column name): each throws `DatabaseProtocolException`, never another type.
- `MessageReaderTests::Checks_the_token_once_per_message` (unit): a cancelled token after the first of three messages makes the second `ReadAsync` throw `OperationCanceledException`.
- `MessageWriterTests::Writes_the_documented_layouts` (unit): `Parse("", "SELECT $1", [23])`, `Bind` with one binary int4 parameter and result-format binary, `Describe('P', "")`, `Execute("", 0)`, `Sync` produce byte-for-byte the layouts of the PostgreSQL 18 protocol documentation §55.7 (vectors written inline in the test).
- `MessageWriterTests::Rejects_what_the_wire_cannot_carry` (unit): a message length of `int.MaxValue + 1L` passed to the writer's internal length check (`MessageWriter.CheckLength(long)`), 65,536 parameters, and U+0000 in SQL text, a statement name or a startup value, each throw `ArgumentException` naming the limit (`65535 parameters`, `U+0000`) before anything is written.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core Darkraise.Tests.Data.Drivers --timeout 900`
Expected: build FAIL (`MessageReader` not found).

- [ ] **Step 3: Implement**

1. `DatabaseLimits` per C-3 (public, documented, `[Experimental]`); `DatabaseBuffers` per C-3, backed by `ArrayPool<byte>.Shared`, the hook invoked before every rent.
2. `MessageReader`: owns one read buffer (8 KiB initial, grown up to `MaxRowBytes`, shrunk on `Reset()`); checks every declared length and count against the limits before requesting a buffer; checks the token and a deadline (`long` timestamp, passed by the caller) once per message; parses error/notice fields (`S`,`V`,`C`,`M`,`D`,`H`,`P`,`s`,`t`,`c`,`n`,`R`) into `ErrorFields`. Strict UTF-8 (`new UTF8Encoding(false, true)`), decoding failures become `DatabaseProtocolException`.
3. `MessageWriter`: one growable buffer (same grow/shrink rule) with big-endian writes; rejects the limits of spec §3.3 Writing before writing.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core Darkraise.Tests.Data.Drivers --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git commit -m "feat(data): read and write PostgreSQL messages"
```

### Task 3: Options and connection strings

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresSourceOptions.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresSslMode.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/ConnectionStrings/ConnectionStringParser.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/ConnectionStrings/Keywords.cs`
- Modify: `THIRD-PARTY-NOTICES.md` (Npgsql section)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionStringTests.cs`

**Interfaces:**
- Consumes: C-3
- Produces: C-4 (options, `Parse`, `ToString`, `PostgresSslMode`; the internal seams declared here)

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `ConnectionStringTests::Every_keyword_and_alias_sets_its_option` (unit, theory with one row per canonical keyword of spec §3.2 (`Host`, `Port`, `Database`, `Username`, `Password`, `SSL Mode`, `Trust Server Certificate`, `Root Certificate`, `Timeout`, `Command Timeout`, `Cancellation Timeout`, `Application Name`, `Search Path`, `Pooling`, `Minimum Pool Size`, `Maximum Pool Size`, `Connection Idle Lifetime`, `Connection Pruning Interval`, `Max Auto Prepare`, `Auto Prepare Min Usages`, `No Reset On Close`, `Include Error Detail`, `Log Parameters`) and one per alias: `Server`→Host, `DB`→Database, `User Name`/`UserId`/`User Id`/`UID`→Username, `PSW`/`PWD`→Password, `MinPoolSize`→MinimumPoolSize, `MaxPoolSize`→MaximumPoolSize; the session confirms each alias against Npgsql 10.0's builder, and an alias Npgsql lacks is dropped from the theory and the table together, noted in the ledger): `Parse("<alias>=<value>")` sets the C-4 property to the value; keyword matching ignores case and spaces (`sslmode`, `SSL Mode`).
- `ConnectionStringTests::Uri_forms_map_to_the_same_options` (unit): `postgresql://u%40x:p%3Aw@db.example:6543/app?sslmode=verify-full&application_name=a%20b` and the `postgres://` scheme give `Username="u@x"`, `Password="p:w"`, `Host="db.example"`, `Port=6543`, `Database="app"`, `SslMode=VerifyFull`, `ApplicationName="a b"`.
- `ConnectionStringTests::Refusals_name_the_keyword_and_never_echo_values` (unit, theory): an unknown keyword `Colour=red`, `Multiplexing=true`, `Load Balance Hosts=true`, `Host=a,b`, `Host=/tmp`, `Host=@abstract`, `sslmode=allow` (message names `Prefer`), `Trust Server Certificate=true;SSL Mode=VerifyFull`, `Trust Server Certificate=true;SSL Mode=VerifyCA`, a string without `Host`, and one without `Username` each throw `ArgumentException` whose message names the keyword and does not contain `S3cr3t!` when the string also holds `Password=S3cr3t!` (A25, F16).
- `ConnectionStringTests::ToString_masks_the_password` (unit): `Parse("Host=h;Username=u;Password=S3cr3t!").ToString()` contains `Password=***` and not `S3cr3t!`.
- `ConnectionStringTests::Defaults_match_the_spec` (unit): a parsed `Host=h;Username=u` has `SslMode == Require`, `Port == 5432`, `Timeout == 15 s`, `CommandTimeout == 30 s`, `CancellationTimeout == 2 s`, `MaximumPoolSize == 100`, `MaxAutoPrepare == 64`, `AutoPrepareMinUsages == 2`, `IncludeErrorDetail == false`, `LogParameters == false`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ConnectionStringTests --timeout 900`
Expected: build FAIL (`PostgresSourceOptions` not found).

- [ ] **Step 3: Implement**

1. Read the current Npgsql 10.0 release tag; adapt the keyword and alias table from Npgsql's `NpgsqlConnectionStringBuilder` into `Keywords.cs` with the three-line origin header (Global Constraints) and add the Npgsql notice to `THIRD-PARTY-NOTICES.md`. A keyword of spec §3.2 that Npgsql 10.0 lacks stays as the driver's own (listed later in the README, Task 22).
2. `ConnectionStringParser` handles `key=value;` (quoted values with `"` or `'`, `;;` escapes as Npgsql) and the two URI schemes (percent-decoding, query keys `sslmode`, `application_name`, `connect_timeout`, `options` refused); `allow` maps to an `ArgumentException` naming `Prefer`; the driver reads no environment variable and no password file.
3. Every exception message names the keyword only; `ToString` re-emits keywords with `Password=***`; the internal seams of C-4 exist on the options (unused until Tasks 13 and 16).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core ConnectionStringTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers THIRD-PARTY-NOTICES.md
git commit -m "feat(data): parse PostgreSQL connection strings"
```

### Task 4: Authentication exchanges

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/Authentication/ScramSha256.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Authentication/Md5Password.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Authentication/Authenticator.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/AuthenticationTests.cs`

**Interfaces:**
- Consumes: Task 2's `MessageReader`/`MessageWriter`, C-3, C-4
- Produces: C-6; internal `Authenticator.RunAsync(MessageReader, MessageWriter, Stream, PostgresSourceOptions, bool overTls, CancellationToken)` completing at `AuthenticationOk`

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `AuthenticationTests::Scram_matches_the_rfc_7677_vector` (unit): with client nonce `rOprNGfwEbeRWgbNEkqO`, user `user`, password `pencil`, salt `W22ZaJ0SNY7soEsUEjb6gQ==`, 4096 iterations, the client-final message equals `c=biws,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,p=dHzbZapWIk4jUhN+Ute9ytag9zjfMHgsqmmiz7AndVQ=` and the expected server signature is `6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4=`.
- `AuthenticationTests::Scram_rejects_a_wrong_server_signature` (unit, scripted server): a server-final `v=` of 32 zero bytes base64 fails with `DatabaseConnectionException` naming `server signature` (A5).
- `AuthenticationTests::Scram_rejects_a_foreign_nonce` (unit, scripted server): a server-first `r=` not starting with the client nonce fails with `DatabaseConnectionException` naming `nonce` (A5).
- `AuthenticationTests::Scram_refuses_an_iteration_count_above_the_cap_quickly` (unit, scripted server): `i=2147483647` fails with `DatabaseConnectionException` naming `MaxScramIterations` within 1 second, before `Pbkdf2` runs (A30).
- `AuthenticationTests::Cleartext_is_never_sent_without_tls` (unit, scripted server): a server sending `AuthenticationCleartextPassword` with `overTls: false` receives no `p` message (`Received` holds only the startup message) and the exception names the refusal (`cleartext password over a connection without TLS`) (A4 scripted half).
- `AuthenticationTests::Md5_answers_the_documented_digest` (unit): user `postgres`, password `secret`, salt `01 02 03 04` gives `md5` + hex(md5(hex(md5("secretpostgres")) + salt)), computed in the test from `MD5.HashData`.
- `AuthenticationTests::Unsupported_methods_name_themselves` (unit, theory over GSS 7, SSPI 9, SASL listing only `SCRAM-SHA-256-PLUS`): `DatabaseConnectionException` naming `GSS`, `SSPI`, `SCRAM-SHA-256-PLUS`, `IsTransient == false`.
- `AuthenticationTests::Non_ascii_passwords_are_normalised_when_possible` (unit): password `ﬁ` (U+FB01) is sent as `fi` when `string.Normalize(NormalizationForm.FormKC)` succeeds, and unchanged when it throws `PlatformNotSupportedException` (seam: an internal `Func<string,string?>` normaliser).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core AuthenticationTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `ScriptedServer` per C-6.
2. `ScramSha256` adapted from Npgsql's SCRAM exchange (three-line header): nonce from `RandomNumberGenerator`, iteration count checked against `MaxScramIterations` before `Rfc2898DeriveBytes.Pbkdf2`, nonce prefix check, server signature check with `CryptographicOperations.FixedTimeEquals`, NFKC normalisation for non-ASCII passwords when the runtime can.
3. `Md5Password` and `Authenticator`: dispatch on the authentication request; cleartext only when `overTls`; unsupported methods and every failure here are `DatabaseConnectionException` with `IsTransient` false; a server `ErrorResponse` during authentication becomes the inner `DatabaseServerException` (redaction applied in Task 12; until then `MessageText` is not copied into the outer message).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core AuthenticationTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git commit -m "feat(data): authenticate with SCRAM, MD5 and cleartext"
```

### Task 5: Connection open and behaviour host

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresSource.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `src/Darkraise/Darkraise.csproj` (InternalsVisibleTo `Darkraise.Data.Testing`)
- Modify: `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj` (ProjectReference to core; NoWarn DRDATA001)
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj`
- Modify: `tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj`
- Modify: `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`
- Modify: `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj` (`NoWarn` `DRDATA001`)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistrationTests.cs` (registration scan widened)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/PostgresServers.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Connecting.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ConnectionTests.cs`

**Interfaces:**
- Consumes: C-1 to C-4, C-6, `Authenticator`
- Produces: C-5, C-7; `PostgresSource.OpenConnectionAsync` returning an open `PostgresConnection` (no pool yet: open per call, close on dispose)

**Items:** 1

**Depends on:** Task 4

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ConnectionTests::Startup_sends_protocol_3_0_and_the_session_settings` (unit, scripted server): with `SslMode=Disable`, `ApplicationName="app"`, `SearchPath="s"`, the startup message has protocol `196608`, `user`, `database`, `client_encoding=UTF8`, `DateStyle=ISO, MDY`, `application_name=app`, `search_path=s` and no other key.
- `ConnectionTests::A_server_error_before_ready_is_a_connection_exception` (unit, scripted server): `ErrorResponse` `C=28P01` after startup throws `DatabaseConnectionException` with `IsTransient == false` and an inner `DatabaseServerException` with `SqlState == "28P01"`; `C=53300`, `C=57P01` and `C=57P03` give `IsTransient == true`; `C=3D000` gives false (C1).
- `ConnectionTests::NegotiateProtocolVersion_is_a_protocol_error` (unit, scripted server): throws `DatabaseProtocolException`.
- `ConnectionTests::Every_resolved_address_is_tried_in_order` (unit): an internal resolver seam returning `[::1 (no listener), 127.0.0.1 (scripted server)]` connects to the second (F17).
- `ConnectionTests::Dns_failure_and_connect_timeout_are_transient` (unit): the resolver seam throwing `SocketException(HostNotFound)`, and a scripted listener that accepts but never answers with `Timeout = 200 ms`, each fail with `DatabaseConnectionException`, `IsTransient == true`, within 2 seconds.
- `ConnectionTests::A_refused_connect_is_transient` (unit): a closed port fails with `DatabaseConnectionException`, `IsTransient == true`, message naming host and port and not the password.
- `BehaviourRegistrationTests::The_suite_lists_every_behaviour_test_once` (extended): now scans `Darkraise.Data.Testing.Behaviour` and sub-namespaces and finds `Connecting.Opens_from_options_string_and_uri` registered with provider `postgres`; `The_skeleton_suite_holds_only_the_opening_exchange_for_every_provider` is replaced by `The_opening_exchange_runs_for_every_provider` (the opening exchange keeps empty `Providers`).
- Behaviour test `Connecting.Opens_from_options_string_and_uri` (integration, every postgres server): `PostgresSource` built from `PostgresServers.Options(server)`, from its `ToString()`-equivalent keyword string with the password, and from a `postgresql://` URI each opens a connection and disposes it without error (A1, `SELECT 1` added in Task 6).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900`
Expected: build FAIL (`PostgresSource` not found).

- [ ] **Step 3: Implement**

1. Project plumbing of C-5; `Darkraise.Data.Testing` references core; `BehaviourSuite.All` adds the postgres rows (the `#if DATA_DRIVER_POSTGRES` guard arrives with the property in Task 21; until then the rows are unconditional).
2. `PostgresConnection.OpenAsync`: resolve the host (`Dns.GetHostAddressesAsync`), try each address within the connect `Timeout`, `Socket` + `NetworkStream` (TLS handled in Task 9: `Disable` only for now, other modes throw `NotSupportedException("TLS arrives in a later task")` — removed in Task 9), startup, `Authenticator.RunAsync`, then read `ParameterStatus`, `BackendKeyData` (4-byte key under protocol 3.0) and `ReadyForQuery`; classify failures per spec §3.1/§3.2.
3. Behaviour host: `PostgresServers.Options(server)` per C-7 with `SslMode=Disable` and the `darkraise` role.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS, `BehaviourSuiteTests.Runs` rows for `Opens_from_options_string_and_uri(postgres-18)` passed.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise tests/Darkraise.Tests tests/Darkraise.Data.Testing tests/Darkraise.Data.AotTests tests/Darkraise.Benchmarks tests/Darkraise.Imaging.Testing
git commit -m "feat(data): open PostgreSQL connections"
```

### Task 6: Commands, reader and first codecs

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/Int32Codec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/Int64Codec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/TextCodec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/TypeOids.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Executing.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs`

**Interfaces:**
- Consumes: Task 5's connection, Task 2's reader/writer
- Produces: the execute path every later task extends: `PostgresCommand.ExecuteAsync`/`ExecuteReaderAsync` (unnamed `Parse`/`Bind`/`Describe`/`Execute`/`Sync` in one write), `PostgresRowReader` decoding fields from the connection's read buffer through codecs `Write(ParameterWriter slot)`/`Read(ReadOnlySpan<byte>, uint oid)`; `TypeOids` constants

**Items:** 2, 3

**Depends on:** Task 5

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ReaderTests::Decodes_int4_int8_and_text_from_scripted_rows` (unit, scripted server answering `ParseComplete`, `BindComplete`, `RowDescription` (int4, int8, text), two `DataRow`s, `CommandComplete SELECT 2`, `ReadyForQuery`): `GetInt32(0)`, `GetInt64(1)`, `GetString(2)` return `7`, `9000000000`, `"é"`; `GetInt64(0)` returns 7 (widening); `RecordsAffected == 2` after the result is read; one socket write observed by `WriteObserver` for the whole command.
- `ReaderTests::Getter_mismatches_and_nulls_throw_invalid_cast` (unit): `GetString(0)` on int4 throws `InvalidCastException` whose message contains the column name `a`, `int4` and `GetString`; `GetInt32` on a NULL field throws `InvalidCastException`; `GetInt16` on int4 value 70000 throws `InvalidCastException` whose message does not contain `70000` (A9, C6).
- `ReaderTests::Starting_a_command_while_a_reader_is_open_throws` (unit): `InvalidOperationException`.
- `ReaderTests::Reading_rows_allocates_nothing_per_row` (unit, `ScriptedStream` holding 1,000 rows of three int4 columns with refills of 4 KiB): `GC.GetAllocatedBytesForCurrentThread()` difference across rows 2 to 1,000 with the three `GetInt32` calls is exactly 0 (A21 first clause).
- `ReaderTests::Strings_are_strict_both_ways` (unit): a lone surrogate parameter throws `ArgumentException` before any write (no `WriteObserver` call); invalid UTF-8 in a text field throws `DatabaseProtocolException` (F21).
- Behaviour test `Executing.Select_one_and_parameters` (integration): `SELECT 1` reads `1`; `SELECT $1::int8 + 1, $2` with `Add(41L)`, `Add("ü")` reads `42`, `"ü"`; `GetFieldName(1)` is `?column?`, `GetOrdinal("?column?") == 1` (A1).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ReaderTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `PostgresCommand`: builds the extended-query sequence into the connection's `MessageWriter` and sends it in one write when it fits (streamed writes arrive in Task 13); every parameter in binary with its codec's OID; every result column requested in binary.
2. `PostgresRowReader`: `ReadAsync` completes synchronously while whole rows remain buffered; getters decode straight from the buffer; mismatch and NULL messages name column, server type and getter, never the value; `NextResultAsync` steps `CommandComplete`; `RecordsAffected` from the tag.
3. Codecs `int4`, `int8`, `text` (reading `text`, `varchar`, `bpchar`, `name`, `unknown`; `json`/`jsonb`/`xml` in Task 10), with range-checked widening/narrowing between `int2`/`int4`/`int8`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): execute PostgreSQL commands and read rows"
```

### Task 7: Benchmark runners and early speed check

**Files:**
- Create: `tests/Darkraise.Benchmarks/Data/PostgresDriverRows.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs` (register the rows)
- Modify: `tests/Darkraise.Benchmarks/rows.json` (remove the managed key from the driver bykey and list rows)
- Modify: `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` (reference core if absent)
- Test: `tests/Darkraise.Tests/Benchmarks/PostgresDriverRowsTests.cs`

**Interfaces:**
- Consumes: Task 6's execute path, C-4
- Produces: C-12 (bykey, list; insert in Task 13)

**Items:** 2

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `PostgresDriverRowsTests::Runners_are_registered_and_rows_lose_managed` (unit): `BenchCommand` lists `data.postgres.driver.bykey` and `data.postgres.driver.list` as `AsyncRowRunner` rows taking options, and `rows.json` has no `managed` key on those two rows while `.insert` keeps `"managed": "pending"`.
- `PostgresDriverRowsTests::Connection_file_maps_to_disable` (unit): a `connection-postgres.json` of `{"id":"postgres-18","provider":"postgres","host":"127.0.0.1","port":5555,"user":"u","password":"p","database":"d","tls":"off"}` yields options with `SslMode == Disable`, `Port == 5555`; `"tls":"on"` exits the runner with code 2 (benchmark README, Connection file).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PostgresDriverRowsTests --timeout 900`
Expected: FAIL (rows not registered)

- [ ] **Step 3: Implement**

1. Runners per the data benchmark rows spec §3.1 units of work: bykey = `lookups` lookups of `bench_customer` by key through one prepared-shape command; list = `queries` queries of `rows` rows by `(country, created)`; both through `BenchProtocol.TimeAsync`, checksums with `RowChecksum`, `AllocBytesPerOp` measured as the README requires.
2. Early measurement (riskiest assumption): read `tests/Darkraise.Benchmarks/README.md` §Dispatching and `python3 tools/benchmarks/run.py --help`, start `postgres-18`, run the two rows locally against `efcore-bench`, and record the command, the ratios and `allocBytesPerOp` in the ledger. Report the ratios to the owner in the task's notes. A ratio above 2x on either row stops the plan: add it to the auto run's pending list with the measurement and wait for the ruling (decision 6).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core PostgresDriverRowsTests --timeout 900`
Expected: PASS, and the measurement recorded.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks
git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks
git commit -m "feat(bench): add the PostgreSQL driver rows"
```

### Task 8: CI servers: PostgreSQL 14, certificates, roles

**Files:**
- Modify: `tools/data/compose.yml` (`postgres-14`; both postgres services' pinned `command`)
- Modify: `tools/data/servers.py` (certificates, create/cp/start, servers-file ca and roles, down removes the certificate directory)
- Create: `tools/data/postgres/pg_hba.conf`
- Create: `tools/data/postgres/darkraise-roles.sql`
- Modify: `tools/tests/test_data_servers.py`
- Modify: `tools/tests/test_data_ci_services_acceptance.py` (SERVICES, ENTRY_KEYS, compose pins)
- Modify: `.github/workflows/portable-tests.yml` (DARKRAISE_DATA_REQUIRE gains postgres-14 in both data steps)
- Modify: `tools/tests/test_workflows.py`
- Modify: `tools/tests/test_data_aot_test_app_acceptance.py`
- Modify: `tests/Darkraise.Data.Testing/DatabaseServer.cs`
- Modify: `tests/Darkraise.Data.Testing/DatabaseServers.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C-8

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_data_servers.py::ServersUpTests::test_postgres_gets_certificates_and_files_before_start` (unit, fake docker): `up` runs `openssl` to create `ca.crt`, `server.crt` (SAN `IP:127.0.0.1` only) and `server.key` in `<out>.certs/`, then `docker compose create`, then `docker compose cp` of `server.crt`, `server.key`, `pg_hba.conf` to `<svc>:/etc/darkraise/` and `darkraise-roles.sql` to `<svc>:/docker-entrypoint-initdb.d/` for `postgres-14` and `postgres-18`, then starts them; the calls appear in that order.
- `test_data_servers.py::ServersUpTests::test_servers_file_announces_ca_and_roles` (unit): each postgres entry has `"ca"` equal to the absolute `ca.crt` path and `"roles"` with keys `scram`, `password`, `md5`, `scram_nfkc`; mysql and sqlserver entries have `"ca": null`, `"roles": {}`.
- `test_data_servers.py::ServersDownTests::test_down_removes_the_certificate_directory` (unit).
- `test_data_servers.py::ServersUpTests::test_cp_falls_back_to_docker_cp` (unit): when `docker compose cp` exits non-zero, `docker cp` with the id from `docker compose ps -a -q <svc>` is used.
- `test_data_ci_services_acceptance.py` and `ComposeRulesTests` (extended): `SERVICES` holds `postgres-14`; the compose check accepts `postgres-14` (pinned digest, labels version 14, tmpfs at `/var/lib/postgresql/data`); the pinned postgres commands are one `sh -c` line installing the key mode 0600 owned by `postgres` then `exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/etc/darkraise/server.crt -c ssl_key_file=/etc/darkraise/server.key -c hba_file=/etc/darkraise/pg_hba.conf -c max_wal_size=48MB -c min_wal_size=32MB`.
- `test_workflows.py::DatabaseServersTests::test_data_tests_run_only_against_started_servers`, `DataAotStepsTests` and `test_data_ci_services_acceptance.py::WorkflowTests::test_A10_the_required_ids_are_exactly_the_services_of_the_compose_file` (existing): pass with `DARKRAISE_DATA_REQUIRE: postgres-14,postgres-18,mysql-8.4,sqlserver-2022` in both data steps of `portable-tests.yml`, which this task sets.
- `DatabaseServersTests::Reads_ca_and_roles` (unit): an entry with `ca` and `roles` gives `DatabaseServer.Ca` and `Roles["md5"] == new DatabaseRole("darkraise_md5", "<pw>")`; an entry without them gives `Ca == null`, empty `Roles`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_data_servers tools.tests.test_data_ci_services_acceptance` and `tools/test.sh --project core DatabaseServersTests --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `pg_hba.conf`: `local all all trust`, the image's loopback `trust` lines, `host all darkraise 0.0.0.0/0 scram-sha-256` (and `::/0`), `hostssl all darkraise_scram,darkraise_scram_nfkc all scram-sha-256`, `hostssl all darkraise_password all password`, `host all darkraise_md5 all md5`. `darkraise-roles.sql` creates the four roles with `LOGIN` and their passwords, `darkraise_md5` under `SET password_encryption = 'md5'`, and grants them the test database.
2. `servers.py`: certificate generation with `openssl` (reused when the project's servers are already running), `create` → `cp` (fallback `docker cp`) → `start` for postgres services; the servers file gains `ca` and `roles`.
3. Prove on the dev host: `python3 tools/data/servers.py up --out "$SCRATCH/servers.json"` starts `postgres-14` and `postgres-18` healthy with `ssl=on` (`psql ... -c 'show ssl'` reads `on`) and `SELECT rolpassword LIKE 'md5%' FROM pg_authid WHERE rolname='darkraise_md5'` reads `t`; then `down`. Record the outcome in the ledger.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests && tools/test.sh --project core DatabaseServersTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/data tools/tests .github/workflows/portable-tests.yml tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data
git commit -m "feat(ci): add PostgreSQL 14, TLS and auth roles"
```

### Task 9: TLS modes and certificate validation

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/TlsNegotiation.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/PostgresServers.cs` (VerifyFull with the CA)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Tls.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TlsTests.cs`

**Interfaces:**
- Consumes: C-4, C-8, Task 5's connection
- Produces: TLS for every connection; `PostgresServers.Options` defaults of C-7 from this task on

**Items:** 1, 10

**Depends on:** Task 8

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `TlsTests::A_server_refusing_tls_under_require_names_disable` (unit, scripted server answering `N`): `DatabaseConnectionException` whose message contains `SSL Mode=Disable`; `Received` holds only the `SSLRequest` (no password) (A2).
- `TlsTests::Prefer_falls_back_to_plaintext_on_N` (unit, scripted): connects in plaintext.
- Behaviour test `Tls.Prefer_validates_when_tls_is_used` (integration): `Prefer` without `RootCertificate` against a TLS server fails naming `RemoteCertificateChainErrors`; with the CA it connects over TLS (`SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()` reads `true`).
- `TlsTests::An_answer_other_than_S_or_N_fails_without_echo` (unit, scripted answering `E` then text): `DatabaseProtocolException` whose message does not contain the text.
- `TlsTests::Ssl_request_answer_is_read_unbuffered` (unit, scripted sending `S` followed immediately by a TLS ServerHello byte): the `SslStream` receives the following byte (no read-ahead).
- Behaviour test `Tls.Default_mode_rejects_an_untrusted_certificate` (integration): options with no `SslMode` and no `RootCertificate` fail with `DatabaseConnectionException` naming `RemoteCertificateChainErrors`, `IsTransient == false` (A2).
- Behaviour test `Tls.Verification_modes` (integration): `VerifyFull` + CA to `127.0.0.1` connects; `VerifyFull` + CA to `localhost` fails naming `RemoteCertificateNameMismatch`; `VerifyCA` + CA to `localhost` connects; `TrustServerCertificate=true` without the CA connects (A3).
- Behaviour test `Tls.Password_methods` (integration): `scram`, `password` and `scram_nfkc` roles connect under `VerifyFull`; `md5` connects; `SELECT rolpassword LIKE 'md5%' FROM pg_authid WHERE rolname = 'darkraise_md5'` reads `true` (run as `darkraise`) (A4).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core TlsTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `TlsNegotiation`: `SSLRequest`, read exactly one byte from the socket, then `SslStream` (TLS 1.2/1.3 default protocols); validation callback: `TrustServerCertificate` accepts all; `Require`/`VerifyFull` chain + name; `VerifyCA` chain only (ignore `RemoteCertificateNameMismatch`); `Prefer` validates whenever TLS is used; `RootCertificate` replaces the system store (`X509ChainTrustMode.CustomRootTrust`, PEM loaded with `X509CertificateCollection.ImportFromPemFile`); no revocation check. Failure messages name the `SslPolicyErrors` and `Root Certificate`/`Trust Server Certificate`.
2. Remove Task 5's `NotSupportedException` for TLS modes; cleartext passwords pass `overTls: true` only over `SslStream`.
3. `PostgresServers.Options` switches to C-7's TLS defaults; existing behaviour tests keep passing.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): connect over verified TLS by default"
```

### Task 10: Remaining scalar codecs

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/BooleanCodec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/Int16Codec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/FloatCodecs.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/NumericCodec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/ByteaCodec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/UuidCodec.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/DateTimeCodecs.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/IntervalCodec.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/Types/TextCodec.cs` (json, jsonb version byte, xml)
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Values.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/CodecTests.cs`

**Interfaces:**
- Consumes: Task 6's codec shape
- Produces: every `ScalarKind` readable and writable per spec §3.5's table

**Items:** 3

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CodecTests::Each_kind_round_trips_its_binary_form` (unit, theory one row per kind with values including boundaries: `decimal.MaxValue`, `-0.0001m`, `DateOnly(1,1,1)`, `TimeOnly.MaxValue` truncated to microseconds, `TimeSpan.FromDays(-3)`, `DateTime(2026,11,30,1,2,3,DateTimeKind.Utc)`): encode then decode returns the value; the encoded bytes for `int2 -2` (`FF FE`), `bool true` (`01`), `uuid 00112233-4455-6677-8899-aabbccddeeff` (the 16 bytes in order), `date 2000-01-01` (`00 00 00 00`), `timestamptz 2000-01-01T00:00:00Z` (8 zero bytes) and `numeric 12.34` (`00 02 00 00 00 00 00 02 00 0C 0D 48`) match.
- `CodecTests::Unrepresentable_values_throw_invalid_cast_without_the_value` (unit, theory: numeric NaN, `Infinity`, a numeric beyond `decimal`, `date` infinity, `timestamp` year 10000, `time` 24:00:00, interval with months, an interval beyond `TimeSpan`, float8 into `GetSingle`): `InvalidCastException`, message names the server type and not the value (F18).
- `CodecTests::DateTime_kind_selects_the_type` (unit): `Utc` writes OID 1184, `Unspecified` 1114, `Local` throws `ArgumentException` naming `ToUniversalTime` before any write; `AddNull(ScalarKind.DateTime)` writes 1184 (C7); `DateTimeOffset` with offset +02:00 writes the UTC instant and reads back with offset zero.
- `CodecTests::Jsonb_version_byte_is_checked` (unit): version `1` decodes, version `2` throws `DatabaseProtocolException`.
- Behaviour test `Values.Every_kind_and_null_round_trip` (integration): for each kind, `SELECT $1` with the value and with `AddNull(kind)` returns it / `IsNull == true` from a result column of its written type; `String` reads from `varchar`, `bpchar`, `json`, `jsonb`; `Int64` reads from `int2` and `int4` (A8).
- Behaviour test `Values.Timestamps_ignore_the_session_time_zone` (integration): under `SET TIME ZONE 'America/New_York'`, `Utc` into a `timestamptz` temp column and `Unspecified` into `timestamp` read back equal (A31).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core CodecTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. One codec per kind per spec §3.5's table; widening reads only where the table says; every decoder checks the field length against the type's fixed or allowed size first.
2. `NumericCodec` adapted from Npgsql's numeric conversion (three-line header): scale beyond `decimal`'s follows the adapted codec; NaN, ±Infinity and overflow throw `InvalidCastException`.
3. Date/time: microsecond truncation on write; ±infinity throws `InvalidCastException`; `DateTime` OID chosen from `Kind`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): round-trip every scalar kind"
```

### Task 11: Array parameters

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/Types/ArrayWriter.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Arrays.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ArrayTests.cs`

**Interfaces:**
- Consumes: Task 10's codecs
- Produces: `AddArray<T>` per spec §3.5

**Items:** 3

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ArrayTests::Writes_one_dimension_with_nulls` (unit): `AddArray<int?>([1, null, 3])` writes OID 1007 and the array header `00 00 00 01` (ndim), `00 00 00 01` (has nulls), `00 00 00 17` (element OID 23), `00 00 00 03` (length), `00 00 00 01` (lower bound) followed by the three elements, the second with length -1.
- `ArrayTests::Rejects_unsupported_types_and_oversize` (unit): `AddArray<object>` throws `NotSupportedException`; with `MaxArrayLength = 2`, a three-element array throws `ArgumentException` naming `MaxArrayLength` before any write and the connection's next command succeeds (A20 clause, F20).
- `ArrayTests::DateTime_arrays_pick_their_type` (unit): all `Utc` and empty → OID 1185; all `Unspecified` → 1115; mixed or any `Local` → `ArgumentException` (C7, A9).
- Behaviour test `Arrays.Every_kind_through_unnest_and_any` (integration): for every kind, a two-element array (with a null where the element type allows one) returns its elements through `SELECT unnest($1)`; `int[]` and `string[]` (with a null element) select the matching rows of a temp table with `col = ANY($1)`; a `string` inserted into a `jsonb` temp column with `$1::jsonb` reads back equal (A10).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ArrayTests --timeout 900`
Expected: FAIL (`AddArray` throws `NotImplementedException` or does not compile)

- [ ] **Step 3: Implement**

1. `AddArray<T>`: `T` is each kind's CLR type or its `Nullable<T>`, resolved through a fixed table of `typeof` comparisons (no reflection invoke, G1/G3); element encoding through the kind's codec; array OIDs per kind.
2. `MaxArrayLength` checked before writing; the writer's buffer is left unchanged on refusal.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): send array parameters"
```

### Task 12: Server errors, redaction and logging

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/ServerErrors.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/ErrorCodes.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/DriverLog.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Errors.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- Consumes: Task 2's `ErrorFields`, C-2, C-4 (`Logger`, `IncludeErrorDetail`, `LogParameters`)
- Produces: `ServerErrors.ToException(ErrorFields, PostgresSourceOptions, int? statementIndex)`; `DriverLog` events used by Tasks 16-18

**Items:** 1, 6

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `ServerErrorTests::Message_holds_codes_and_names_only_by_default` (unit): fields `C=22P02`, `M=invalid input syntax for type integer: "S3cr3t"`, `D=detail S3cr3t`, `t=orders`, `n=orders_pk` give `Message` containing `22P02`, `invalid_text_representation`, `ERROR`, `orders`, `orders_pk` and not `S3cr3t`; `MessageText == null` (class 22), `Detail == null`, `Hint == null`; with `IncludeErrorDetail = true` all are filled; a class 42 error keeps `MessageText` by default (A6, A7).
- `ServerErrorTests::Transient_codes` (unit, theory): `40001`, `40P01` → `IsTransient == true`; `23505` → false (A7).
- `ServerErrorTests::Fatal_after_write_is_outcome_unknown` (unit, scripted server: command written, server sends `FATAL 57P01` and closes): `OutcomeUnknown == true`; the connection is broken.
- `ServerErrorTests::Socket_break_flags` (unit, scripted server): abort after reading the whole command → `DatabaseConnectionException`, `OutcomeUnknown == true`, `IsTransient == false`; abort while the client is still writing a 4 MiB parameter (server reads 1 byte then resets) → `IsTransient == true`, `OutcomeUnknown == false` (A29).
- `ServerErrorTests::Severity_comes_from_the_unlocalised_field` (unit): `S=FEHLER`, `V=ERROR` → `Severity == "ERROR"`.
- `ServerErrorTests::Logs_carry_no_secret` (unit): with a capturing `ISimpleLogger`, connecting, a failed connect, a command with parameter `"S3cr3t"` and a failed command emit lines none of which contain the password or `S3cr3t`; with `LogParameters = true` the debug line holds the parameter; SQL text appears at debug level; `NoticeResponse` logs severity and SQLSTATE only (A6, register row 6).
- Behaviour test `Errors.Unique_violation_and_cast_failure` (integration): a duplicate key reads `SqlState == "23505"`, `ConstraintName` set, `Detail == null`; `SELECT $1::jsonb` with `"{S3cr3t"` throws `DatabaseServerException` whose `Message` and `ToString()` lack `S3cr3t` (A6, A7).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ServerErrorTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `ErrorCodes`: the SQLSTATE-to-condition-name table adapted from Npgsql's `PostgresErrorCodes` (three-line header).
2. `ServerErrors.ToException` per spec §3.2 redaction; transient classification per §3.1; `FATAL`/`PANIC` closes the connection and sets `OutcomeUnknown` once the command was written.
3. Write/read failure classification on the connection: a write that did not complete → `IsTransient`; any failure after the write completed → `OutcomeUnknown`.
4. `DriverLog`: events of spec §3.4 Logging through `ISimpleLogger`, host/port/database/user only; parameters only with `LogParameters`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): map server errors without values"
```

### Task 13: Batches and streamed writes

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresBatch.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/WritePump.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `tests/Darkraise.Benchmarks/Data/PostgresDriverRows.cs` (insert runner)
- Modify: `tests/Darkraise.Benchmarks/rows.json` (remove `managed` from `.insert`)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Batches.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/BatchTests.cs`

**Interfaces:**
- Consumes: Task 6's execute path, Task 12's error mapping, C-4 `WriteObserver`
- Produces: `PostgresBatch`; `WritePump` used by every command (flush in parts with concurrent reading, deadline and token on writes); C-12 insert row

**Items:** 2

**Depends on:** Task 12

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `BatchTests::Large_batches_do_not_deadlock` (unit, scripted server with 8 KiB socket buffers that answers each `Execute` as it arrives with a 1 MiB `DataRow` stream before reading on): a batch of 64 statements whose requests total over 1 MiB completes and returns every row (A36).
- `BatchTests::A_server_that_never_reads_times_out` (unit, scripted server that accepts and never reads): with `Timeout = 1 s` a 16 MiB batch throws `DatabaseTimeoutException` within 3 seconds and the connection is broken (A36).
- `BatchTests::Copy_responses_are_refused` (unit, scripted): `CopyInResponse` makes the driver send `CopyFail` and throw `NotSupportedException`; `CopyOutResponse` breaks the connection with `DatabaseProtocolException`.
- Behaviour test `Batches.One_round_trip_and_statement_index` (integration): a batch of three inserts into a temp table produces exactly one `WriteObserver` call before the first response, `ExecuteAsync` returns 3, each result's `RecordsAffected` is 1; a batch whose second statement violates a unique key throws `DatabaseServerException` with `StatementIndex == 1` and the first insert is absent afterwards (A11).
- `PostgresDriverRowsTests::Runners_are_registered_and_rows_lose_managed` (extended): `.insert` registered, no `managed` key.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core BatchTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `WritePump`: a command or batch that fits the write buffer is one write; larger ones flush in parts while a read loop consumes responses into the reader's buffer (bounded by `MaxDrainBytes` until the caller reads), every write bounded by the deadline and token; an abandoned write breaks the connection.
2. `PostgresBatch`: per statement `Parse`/`Bind`/`Describe`/`Execute`, one `Sync`; `StatementIndex` set from the count of completed statements when an `ErrorResponse` arrives.
3. Insert runner per the benchmark rows spec (batch of `batch` inserts, `batches` times).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data|PostgresDriverRowsTests" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests tests/Darkraise.Data.Testing tests/Darkraise.Benchmarks
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests tests/Darkraise.Data.Testing tests/Darkraise.Benchmarks
git commit -m "feat(data): send batches and stream large writes"
```

### Task 14: Prepared statement cache

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PreparedStatements.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresBatch.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Preparing.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/PreparedStatementTests.cs`

**Interfaces:**
- Consumes: Task 13's batch and pump
- Produces: per-connection cache keyed by SQL text plus parameter OIDs

**Items:** 2

**Depends on:** Task 13

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `PreparedStatementTests::Prepares_on_the_second_use_and_evicts_lru` (unit, scripted): the second execution sends `Parse` with name `_dr<n>` and `Describe('S')`; the third sends only `Bind`, `Execute`, `Sync`; with `MaxAutoPrepare = 2`, a third distinct statement sends `Close('S', <lru name>)` as the first message of its pipeline; `MaxAutoPrepare = 0` never prepares; names are never reused.
- `PreparedStatementTests::Counts_only_after_parse_complete` (unit, scripted: an earlier statement errors so the server skips the `Parse`): the cache holds no entry for the skipped statement.
- `PreparedStatementTests::Recognises_0A000_by_routine` (unit, scripted: `C=0A000`, `R=RevalidateCachedQuery`, German `M`): outside a transaction the command is re-run once unprepared and succeeds; when a row already reached the caller the error surfaces (F9).
- `PreparedStatementTests::Repeated_prepared_executions_allocate_alike` (unit, `ScriptedStream`): repeated executions of a prepared one-row query allocate the same bytes for one column and for ten, beyond the values read (A21 second clause).
- Behaviour test `Preparing.Deallocate_and_alter_table` (integration): after `DEALLOCATE ALL`, and after an `ALTER TABLE` changing a prepared query's result type, the next execution outside a transaction succeeds, inside one throws `DatabaseServerException`, and the one after the rollback succeeds (A12).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PreparedStatementTests --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Usage counter per key; prepare at `AutoPrepareMinUsages`; cache the `RowDescription` with column names; LRU of `MaxAutoPrepare`; eviction `Close` queued for the next pipeline; entry committed on `ParseComplete`.
2. 26000 and 0A000 (`R=RevalidateCachedQuery`) drop the entry; re-run once outside a transaction only when nothing reached the caller.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): cache prepared statements per connection"
```

### Task 15: Transactions

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresTransaction.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Transactions.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/TransactionTests.cs`

**Interfaces:**
- Consumes: Task 13's pump (BEGIN prefixed to the first command)
- Produces: `PostgresTransaction`; the connection's transaction state used by Task 18's idle rule

**Items:** 2

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `TransactionTests::Begin_is_pipelined_with_the_first_command` (unit, scripted): `BeginTransactionAsync(ReadCommitted)` writes nothing; the first command's single write starts with `Query("BEGIN ISOLATION LEVEL READ COMMITTED")`; `Unspecified` writes `BEGIN`.
- `TransactionTests::A_begin_error_surfaces_on_the_first_command` (unit, scripted answering the `BEGIN` with `ErrorResponse 25001`): the first command throws `DatabaseServerException` with `SqlState == "25001"`.
- `TransactionTests::Unsupported_levels_throw_before_io` (unit): `Snapshot` and `Chaos` throw `NotSupportedException` and `WriteObserver` sees no call.
- `TransactionTests::Commit_of_a_failed_transaction_throws` (unit, scripted: `COMMIT` answered with tag `ROLLBACK`): `CommitAsync` throws `DatabaseException` whose message says `rolled back` (F12).
- Behaviour test `Transactions.Levels_rollback_and_dispose` (integration): each of the four levels shows the matching `current_setting('transaction_isolation')`; disposing an uncommitted transaction after an insert into a schema-scoped table leaves no row; `CommitAsync` after a failed statement throws (A13).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core TransactionTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Transaction state on the connection (none, pending begin, open, failed from `ReadyForQuery` status `E`); `COMMIT`/`ROLLBACK` as simple queries; dispose rolls back when open or failed.
2. A `BEGIN` error surfaces on the first command.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): run PostgreSQL transactions"
```

### Task 16: Timeout and cancellation

**Files:**
- Create: `src/Darkraise/Data/Drivers/Postgres/Cancellation.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/WritePump.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Cancelling.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/CancellationTests.cs`

**Interfaces:**
- Consumes: C-4 (`CommandTimeout`, `CancellationTimeout`, `BeforeCancelSend`), Task 9's TLS, Task 12's flags
- Produces: `Cancellation.SendAsync` (new socket to the connection's remote endpoint, same TLS and validation); the outcomes of spec §3.3 used by Task 18

**Items:** 2

**Depends on:** Task 15

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `CancellationTests::Timeout_sends_cancel_to_the_same_endpoint` (unit, scripted): with `Timeout = 200 ms` the scripted server receives a `CancelRequest` (code 80877102) carrying the backend key on a second connection to the same port; it answers `57014`; the command throws `DatabaseTimeoutException` with both flags false and the connection's next command succeeds.
- `CancellationTests::A_command_completing_despite_cancel_closes_its_connection` (unit, scripted, `BeforeCancelSend` holding the cancel until the command's `ReadyForQuery` was read): the command returns its result and the connection reports closed.
- `CancellationTests::No_ready_within_cancellation_timeout_breaks` (unit, scripted that ignores the cancel): `DatabaseTimeoutException` with `OutcomeUnknown == true` after `Timeout + CancellationTimeout`; a token-cancelled variant throws `OperationCanceledException` whose inner exception is a `DatabaseConnectionException` with `OutcomeUnknown == true`.
- `CancellationTests::No_cancel_after_the_command_ended` (unit): 1,000 commands with a timeout equal to their scripted latency; every cancel that fires reaches its own command, which answers 57014 and keeps its connection, or a connection already closed behind a command that completed despite it, never a later command (registration disposed first), and at least one cancel fires.
- `CancellationTests::Timeout_bounds_each_wait_not_caller_pauses` (unit): a caller pausing 2 s between `ReadAsync` calls with `Timeout = 1 s` on buffered rows does not time out (F7).
- Behaviour test `Cancelling.Sleep_timeout_and_token` (integration): `SELECT pg_sleep(10)` with `Timeout = 1 s` throws `DatabaseTimeoutException` within 8 seconds; a token cancelled after 1 s throws `OperationCanceledException`; in both cases a next command on the same source returns only its own `SELECT 2` result (A14).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core CancellationTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Deadline per wait from `CommandTimeout`/`DatabaseCommand.Timeout`; a timer and token registration per command, disposed (and awaited) before the command ends.
2. `Cancellation.SendAsync`: connect to `RemoteEndPoint` of the command's socket, `SSLRequest` + `SslStream` with the same validation exactly when the connection uses TLS, `CancelRequest`, then read to end within `CancellationTimeout`.
3. Outcomes of spec §3.3: 57014 → typed exception, connection usable; completion despite cancel → result returned, connection closed; no `ReadyForQuery` → broken, `OutcomeUnknown`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): time out and cancel PostgreSQL commands"
```

### Task 17: Connection pool

**Files:**
- Create: `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs`
- Create: `src/Darkraise/Data/Drivers/Pooling/PooledConnectionDriver.cs`
- Create: `src/Darkraise/Data/Drivers/Pooling/PoolMetrics.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Pooling/FakeDriver.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Pooling/ConnectionPoolTests.cs`

**Interfaces:**
- Consumes: C-2, C-3
- Produces: C-13; internal `ConnectionPool<TConnection>` (`RentAsync(CancellationToken)`, `Return(TConnection)`, `DisposeAsync`), internal `PooledConnectionDriver<TConnection>` (`OpenAsync`, `ResetAsync`/`IsIdle`, `IsBroken`, `CloseAsync`, `PoolName`), `PoolMetrics` (per-pool `Meter` named `Darkraise.Data` with the four instruments of spec §3.4)

**Items:** 4, 6, 8

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `ConnectionPoolTests::Sizes_fifo_and_idle_lifetime` (unit, `FakeDriver`, fake clock): `MinimumSize = 1`, `MaximumSize = 2` (C-13); three renters: the third waits and is served first-in-first-out on return; idle connections past `IdleLifetime` close down to 1 at the pruning tick.
- `ConnectionPoolTests::Wait_timeout_message` (unit): with `MaximumSize = 1` held and `WaitTimeout = 100 ms`, `RentAsync` throws `DatabaseTimeoutException` whose message contains `host:5432/db`, `maximum size 1`, `1 in use` and `1 waiting`, and `IsTransient == true` (A17).
- `ConnectionPoolTests::Hand_off_races` (unit, 10,000 iterations): a rent whose timeout or token fires as a connection is handed over leaves the connection in the pool, in-use 0 and every slot rentable; an open that fails for a waiter releases its slot (F25).
- `ConnectionPoolTests::Broken_connections_are_evicted` (unit): a returned connection with `IsBroken` is closed and not handed out.
- `ConnectionPoolTests::Concurrent_stress` (unit): 16 tasks × 2,000 rent/use/return against max size 4 end with no fake connection ever above 4 open, in-use 0, waiters 0 (A16 fake half).
- `ConnectionPoolTests::Metrics_report_state` (unit, `MeterListener`): after the stress, `db.client.connection.count` reports `used` 0 and `idle` ≤ 4, `pending_requests` 0, `timeouts` equals the forced timeouts, `wait_time` recorded in seconds, every measurement tagged `db.client.connection.pool.name` (A28).
- `ConnectionPoolTests::Disposal` (unit): disposing closes idle connections, fails waiters with `ObjectDisposedException`, and closes rented connections on return; the pool's `Meter` is disposed (F29).
- `ConnectionPoolTests::Pool_events_are_logged_without_secrets` (unit): opened, closed, evicted (with reason) and pool timeout are logged with the pool name only (register row 6).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ConnectionPoolTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `ConnectionPool`: idle stack, FIFO waiter queue of `TaskCompletionSource` with `RunContinuationsAsynchronously`, a lock-protected count of open connections, hand-off that re-pools a connection whose waiter already completed; pruning timer; no static registry.
2. `PoolMetrics`: a `Meter("Darkraise.Data")` per pool with the observable count and pending instruments, the timeouts counter and the wait-time histogram.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core ConnectionPoolTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data
git commit -m "feat(data): add the connection pool"
```

### Task 18: Driver on the pool: reset and idle rule

**Files:**
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresSource.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresCommand.cs`
- Create: `src/Darkraise/Data/Drivers/Postgres/PostgresPoolDriver.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Pooling.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/PoolDriverTests.cs`

**Interfaces:**
- Consumes: Task 17's pool, Task 16's cancellation, Task 15's transaction state
- Produces: `PostgresSource.OpenConnectionAsync` renting from the pool (`Pooling=false` opens per rent)

**Items:** 4, 5

**Depends on:** Task 17, Task 16

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `PoolDriverTests::Reset_is_pipelined_before_the_next_command` (unit, scripted): after a used connection returns, the next command's single write starts with `Query("SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP")`; `NoResetOnClose = true` omits it; prepared statements survive.
- `PoolDriverTests::Pooling_false_opens_per_rent` (unit, scripted): with `Pooling = false`, two sequential open/dispose cycles produce two TCP connections and each dispose sends `Terminate` and closes the socket.
- `PoolDriverTests::A_failed_reset_breaks_the_connection` (unit, scripted erroring on the reset): the command fails with `DatabaseConnectionException`, `OutcomeUnknown == true`; the connection is evicted (F10).
- `PoolDriverTests::A_readable_idle_socket_is_discarded_at_rent` (unit, scripted closing the idle connection): the next rent succeeds with no exception reaching the caller and the eviction is logged with reason `closed by the server` (A17, F11).
- `PoolDriverTests::Idle_rule_order` (unit, scripted): an unread result under `MaxDrainBytes` is drained; above it a `CancelRequest` is sent and `ReadyForQuery` awaited for `CancellationTimeout`; with neither, the connection is closed, never handed out.
- Behaviour test `Pooling.Idle_rule_cases` (integration): the five cases of architecture §3.9 (cancellation mid-result, timeout mid-result, disposal with an unread reader, disposal inside a transaction, early-disposed reader then a command in the same transaction) plus the over-cap variant of the fifth (25P02 or a broken connection) and the sixth case of A15, each followed by `SELECT <marker>` on whatever connection the pool hands out, which reads only its own marker and no 57014 (A15).
- Behaviour test `Pooling.Concurrent_stress` (integration): 16 tasks × 2,000 operations on `MaximumPoolSize = 4`, each checking its own result; `pg_stat_activity` for the application name never shows more than 4; the pool ends idle (A16).
- Behaviour test `Pooling.Reset_and_advisory_lock` (integration): after `SET search_path = pg_catalog` and return, the next renter reads the default `search_path` and its prepared statement is still prepared (A18); an idle connection that took `pg_advisory_lock(1)` still holds it (seen from another source) until its next use, after which it is free (A32).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PoolDriverTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `PostgresPoolDriver`: open, reset (marks the connection for a pipelined reset prefix), idle check (`Socket.Poll(0, SelectRead)` discard), close; drain/cancel/rollback idle rule of spec §3.4 on return.
2. `PostgresSource` owns one pool and its metrics; disposing the source disposes the pool.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-14 postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing
git commit -m "feat(data): pool PostgreSQL connections"
```

### Task 19: Fuzz targets

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PostgresMessagesTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PostgresValuesTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PostgresScramTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/PostgresConnectionStringTarget.cs`
- Create: `tests/assets/verification/fuzz/data-postgres-messages/corpus/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-messages/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-messages/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/data-postgres-values/corpus/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-values/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-values/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/data-postgres-scram/corpus/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-scram/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-scram/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/data-postgres-connstring/corpus/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-connstring/repros/.gitkeep`
- Create: `tests/assets/verification/fuzz/data-postgres-connstring/campaigns.jsonl` and committed seeds under each `corpus/`
- Modify: `tests/assets/verification/register.json` (four `fuzz.data-postgres-*` assets)
- Test: `tests/Darkraise.Tests/Data/Guards/DriverFuzzGuardTests.cs` (existing FuzzStoreTests and FuzzReplayTests also run)

**Interfaces:**
- Consumes: Task 2's reader, Task 10's codecs, Task 4's SCRAM parser, Task 3's parser, C-3 hook
- Produces: C-11

**Items:** 7, 14

**Depends on:** Task 18

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `DriverFuzzGuardTests::Every_driver_namespace_has_a_fuzz_target` (unit): for each `Darkraise.Data.Drivers.<Name>` namespace in `Darkraise.dll` (excluding `Pooling`), `register.json` holds an asset whose id starts with `fuzz.data-<name lowercased>-`; with a fixture list missing `postgres` the check reports `Darkraise.Data.Drivers.Postgres` (A35).
- `FuzzStoreTests::Every_target_has_its_store` (existing, now covering four new targets; requirement ids `["R4"]`).
- `FuzzReplayTests::Committed_inputs_pass` (existing, `Category=Fuzz`): every committed seed of the four targets passes the oracle (A19).
- `FuzzOracleTests::Expected_family_is_honoured` (unit): a target with `Expected = e => e is DatabaseException` reports a thrown `DatabaseProtocolException` as pass and a thrown `IndexOutOfRangeException` as crash; a `DatabaseBuffers.RequestedForTests` request above `MaxRequest` reports overcap.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "DriverFuzzGuardTests|FuzzStoreTests|FuzzOracleTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `FuzzTarget.Expected` (C-11); the oracle uses it when set, installs `DatabaseBuffers.RequestedForTests` beside `CodecBuffers.AcquiredForTests` on its worker thread.
2. Four targets in `FuzzTargets.All`: messages (reader over an in-memory stream of the input, covering startup, auth, row description, data rows, errors, `ParameterStatus`, `NoticeResponse`, `NotificationResponse`, `NegotiateProtocolVersion`, copy responses), values (first byte selects the kind; `Expected` also allows `InvalidCastException`), scram (server-first and server-final parser), connstring (`PostgresSourceOptions.Parse`, `Expected` = `ArgumentException`). Each drives the async reader over an in-memory stream so awaits complete on the oracle's thread; `SourcePaths` lists each target's own file and the driver folders it reaches. Each target sets `DatabaseLimits` with `MaxMessageBytes = MaxRowBytes = MaxFieldBytes = 1 MiB` (and `MaxColumns = 1,664`, `MaxScramIterations = 4,096`), `FuzzBudgets.MaxRequest` = 1 MiB for messages and values and 64 KiB for scram and connstring, and `IdentifyBudget`, `BufferBudget` and `HeapCeiling` in the same ratios to `MaxRequest` as `PngDecodeTarget.Target`.
3. Stores, seeds (one valid message sequence, one value per kind, the RFC 7677 messages, three connection strings), register assets `{"id":"fuzz.data-postgres-<x>","kind":"corpus","requirementIds":["R4"],"owningDoc":"fuzz/README.md","pathGlob":"fuzz/data-postgres-<x>/**","storage":"git","gate":"commit"}`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "DriverFuzzGuardTests|FuzzStoreTests|FuzzOracleTests|FuzzReplayTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Data
git add tests/Darkraise.Imaging.Testing tests/Darkraise.Tests tests/assets/verification
git commit -m "test(data): add the PostgreSQL fuzz targets"
```

### Task 20: Behaviour test filter and second-run rule

**Files:**
- Modify: `tests/Darkraise.Data.Testing/BehaviourRows.cs`
- Modify: `tools/tests/test_workflows.py` (no workflow sets `DARKRAISE_DATA_TESTS`)
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourIsolationTests.cs`

**Interfaces:**
- Consumes: C-7
- Produces: C-10

**Items:** 12, 13

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `BehaviourRowsTests::Filter_keeps_named_tests` (unit): names stay bare method names; with `DARKRAISE_DATA_TESTS = "Every_kind_through_unnest,Verification_modes"` (passed through an overload taking the value), rows hold only `Every_kind_through_unnest_and_any` and `Verification_modes`; unset and empty keep every test (A34).
- `test_workflows.py::DataFilterTests::test_no_workflow_sets_the_test_filter` (unit): no file under `.github/workflows` contains `DARKRAISE_DATA_TESTS`.
- `BehaviourIsolationTests::Postgres_tests_create_no_permanent_objects` (unit, source scan of `tests/Darkraise.Data.Testing/Behaviour/Postgres/*.cs`): every `CREATE TABLE` is `CREATE TEMP TABLE` or qualified by a `drt_` schema created in the same method with a `DROP SCHEMA ... CASCADE` in a `finally`; no `CREATE ROLE`, `ALTER SYSTEM` or `CREATE DATABASE` (register row 12).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "BehaviourRowsTests|BehaviourIsolationTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `BehaviourRows.For` reads `DARKRAISE_DATA_TESTS` through an injectable value (the public entry reads the environment), splitting on commas and trimming.
2. Fix any behaviour test the isolation scan convicts.
3. Second run on the dev host: start the servers, run `BehaviourSuiteTests` twice in succession through `tools/test.sh` (`--filter-trait` equivalent: text `BehaviourSuiteTests`), both green; record in the ledger (A33 dev-host half).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "BehaviourRowsTests|BehaviourIsolationTests" --timeout 900 && python3 -m unittest tools.tests.test_workflows`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data
git add tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data tools/tests
git commit -m "test(data): filter behaviour tests and keep reruns clean"
```

### Task 21: One-provider build proof

**Files:**
- Modify: `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj` (DataDrivers property defining the DATA_DRIVER_POSTGRES symbol)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (`#if DATA_DRIVER_POSTGRES`)
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/*.cs` (wrapped in the symbol)
- Modify: `tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj` (`IlcGenerateMapFile`)
- Create: `tools/data/map_check.py`
- Modify: `.github/workflows/portable-tests.yml` (second publish with `-p:DataDrivers=none` to `$RUNNER_TEMP/data-aot-none` before the servers start, the map-check step; `--minimum-expected-tests` and timeouts for the grown suite; `tools/ci-tool-check.sh openssl` before `servers.py up`)
- Modify: `.github/workflows/ci.yml` (bench job: openssl check before its `servers.py up`)
- Modify: `tools/tests/test_workflows.py`
- Modify: `tools/tests/test_data_aot_test_app_acceptance.py`
- Modify: `tools/tests/test_data_ci_services_acceptance.py`
- Test: `tools/tests/test_map_check.py`

**Interfaces:**
- Consumes: C-7, C-8, C-9
- Produces: CI step `Data driver selection` running `python3 tools/data/map_check.py --default <map> --none <map> --default-binary <file> --none-binary <file>`

**Items:** 11

**Depends on:** Task 20

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_map_check.py::test_passes_when_postgres_only_in_default` (unit, fixture maps): a default map containing a mangled `PostgresSource` symbol and a none map without any `Darkraise_Data_Drivers_Postgres` symbol, default binary larger → exit 0, prints `driver selection: postgres removed`.
- `test_map_check.py::test_fails_vacuously_matching_maps` (unit): a default map without `PostgresSource` → exit 1, `matcher found PostgresSource in neither map` (positive control).
- `test_map_check.py::test_fails_when_none_holds_the_driver` and `test_fails_when_default_not_larger` (unit): exit 1 with the reason.
- `test_workflows.py::DataAotStepsTests` (extended): the none publish line is exactly `dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -p:DataDrivers=none -o "$RUNNER_TEMP/data-aot-none" -m:2` and runs before `Start database servers`; `Data driver selection` runs after it; the openssl tool check precedes every `servers.py up`.
- `DataCiServicesAcceptanceTests` / `DataAotTestAppAcceptanceTests` keep passing with the project changes (the AOT app references only `Darkraise.Data.Testing`).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_map_check tools.tests.test_workflows`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `DataDrivers` defaults to `postgres` in `Darkraise.Data.Testing.csproj`; `DATA_DRIVER_POSTGRES` defined when it contains `postgres`; postgres behaviour files and `BehaviourSuite.All` rows under the symbol.
2. `map_check.py`: the ILC map's mangled names matched with one regex (`Darkraise_Data_Drivers_Postgres`, and `PostgresSource` for the positive control); size comparison of the two binaries.
3. Workflow edits and their pins; run both publishes locally under the memory cap and the check on their maps; record the sizes in the ledger (A24).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests && tools/test.sh --project core "Darkraise.Tests.Data" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing tests/Darkraise.Data.AotTests tools .github/workflows
git commit -m "feat(ci): prove the one-provider data build"
```

### Task 22: Documentation and register write-backs

**Files:**
- Modify: `src/Darkraise/Data/README.md` (driver section: sample, TLS defaults, limits table with worst-case memory, reset-before-next-use difference, 25P02 note, prepared defaults vs Npgsql, keywords the driver owns, normalisation, revocation, `MessageText` sample)
- Modify: `CLAUDE.md` (the "no types yet" lines of the Data entry and the namespace list)
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.2 amendments, §3.15 rows 12 and 13 dated notes)
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md` (rows 12 and 13 notes)
- Modify: `docs/dforge/registers/2026-11-29-data-benchmark-rows.md` (row 9 note)
- Test: `tests/Darkraise.Tests/Data/Drivers/DriverDocumentationTests.cs`

**Interfaces:**
- Consumes: every public type
- Produces: the gate 8 sample

**Items:** 1, 2, 3, 4

**Depends on:** Task 21

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `DriverDocumentationTests::Readme_sample_equals_the_test_body` (unit): the code block under the README's driver section equals the body of `Readme_sample_runs` between `// README:postgres-driver` and `// README:end` (as `CodecDocumentationTests` compares), and `Readme_sample_runs` compiles (it skips without servers) (A26).
- A26's documentation half is the build itself: CS1591 is an error under `src/Darkraise/Data/.editorconfig`, so an undocumented public member fails every earlier task's build.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core DriverDocumentationTests --timeout 900`
Expected: FAIL (no driver section)

- [ ] **Step 3: Implement**

1. README driver section per the list under Files; no sample statement that the code does not run.
2. Architecture §3.2 gains the amendments of spec §3.1; §3.15 rows 12 and 13 gain dated (2026-11-30) notes with the epic-12 flags and the epic-13 cast obligations of spec §3.5; programme register rows 12 and 13 notes the same; benchmark register row 9 stays deferred with "driver rows done 2026-11-30".
3. `CLAUDE.md`: the Data entry names `Darkraise.Data.Drivers` and `Darkraise.Data.Drivers.Postgres` instead of "holds no types yet".

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "Darkraise.Tests.Data|PortedFileHeaderTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Tests/Data
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/registers/2026-11-28-data-programme.md docs/dforge/registers/2026-11-29-data-benchmark-rows.md
git commit -m "docs(data): document the PostgreSQL driver"
```

### Task 23: End-of-epic verification and fuzz campaigns

**Files:**
- Modify: `tests/assets/verification/fuzz/data-postgres-*/campaigns.jsonl` (merged campaigns), committed corpus additions

**Interfaces:**
- Consumes: every earlier task
- Produces: gate 4 evidence; the pool run of A1, A23, A33

**Items:** 1

**Depends on:** Task 22

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because this task adds no code: it runs the earlier tasks' tests on the pool (where a Docker, `openssl` or git difference the dev host did not show would surface) and records the fuzz campaigns gate 4 counts**

- [ ] **Step 2: Run the local end-to-end checks**

Run under the memory cap: the Integration check; then `tools/data/servers.py up`, `BehaviourSuiteTests` through `tools/test.sh`, then the NativeAOT app published from `tests/Darkraise.Data.AotTests` run against the same servers (`--minimum-expected-tests` from Task 21); `python3 tools/ci-summary.py --same-counts` over both result sets; `down`.
Then `tools/warnings.sh core src/Darkraise/Data` lists no warning (A22).
Expected: all green, equal total and skipped counts (A23, A33 dev-host), no warning.

- [ ] **Step 3: Push and run CI**

`ALLOW_PUSH=1 git push -u origin feat/data-postgres-driver` (programme spec §5.3 exception for `feat/**`), then `tools/ci-wait.sh --event push`.
Expected: every job green, including `Data tests`, `Data tests (NativeAOT)`, `Data runs agree` and `Data driver selection` (A1, A23, A24).
Then `tools/ci-dispatch.sh bench=true 'bench_rows=data.postgres.driver.*'` and read the `bench-report` artifact: the three rows report ratio and `allocBytesPerOp`; report them to the owner (a ratio above 1.2x is recorded, not failed, decision 6) (A27).

- [ ] **Step 4: Fuzz campaigns to the floor**

For each of the four ids: `tools/ci-dispatch.sh --expect-step "Fuzz campaign" fuzz=<id> fuzz_minutes=65`, download the run's artifact, `python3 tools/fuzz/run.py take <artifact dir> --store tests/assets/verification/fuzz`; a finding becomes a repro and a fix (systematic-debugging), then the campaign reruns. Then `python3 tools/gates/fuzz_floor.py`.
Expected: `fuzz floor: met (N targets)` with the four data targets counted.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz
git commit -m "test(data): record the PostgreSQL fuzz campaigns"
```
