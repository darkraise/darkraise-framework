# SQL Server Driver Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `Darkraise.Data.Drivers.SqlServer`, a BCL-only, NativeAOT-clean asynchronous SQL Server 2022 and 2025 client speaking TDS under the driver contract, with its pool reset, fuzz targets, behaviour tests, benchmark runners, CI servers and SQL Server Express on the Windows dispatch.

**Architecture:** The driver lives in `src/Darkraise/Data/Drivers/SqlServer` (`ConnectionStrings/`, `Protocol/`, `Authentication/`, `Types/`, and the connection, command, batch, reader, parameter writer, transaction, attention and pool driver). Every parameterized command is one `sp_executesql` RPC, a parameterless one a SQL batch, a batch one RPC request whose calls are separated by `0xFF`; a batch or script outside a transaction runs in a driver transaction with implicit transactions on (the wrap); the pool reset is the `RESETCONNECTION` bit on the next request; cancellation is `ATTENTION` on the same connection. Tests without a server run against a scripted in-memory TDS stream and a loopback scripted server; behaviour tests in `Darkraise.Data.Testing` run against SQL Server 2022 and 2025 under the JIT and NativeAOT, and against SQL Server 2022 Express on the Windows dispatch.

**Tech Stack:** .NET 10 BCL (`Socket`, `NetworkStream`, `SslStream`, `System.Net.Security.NegotiateAuthentication`, `System.Text.CodePagesEncodingProvider`, `System.Diagnostics.Metrics`), xUnit v3 on Microsoft Testing Platform, Python 3 tools, Docker Compose, OpenSSL, SharpFuzz/libFuzzer, GitHub Actions (`windows-latest`).

**Spec:** docs/dforge/specs/2026-12-12-data-sqlserver-driver-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8, with risk-3 tasks (credentials, TLS, untrusted input, transactions, cancellation, pooling)

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash (dispatch only), macOS (dispatch only) — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-12 — dforge:judge-opus — executability 11 / coherence 13 / coverage 16 / assumptions 11 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL; the SQL Server driver references only `Darkraise.Data.Drivers`, `Darkraise.Logging` and the BCL, and nothing in `Darkraise.Data.Drivers.Postgres` or `Darkraise.Data.Drivers.MySql` (guard G5, architecture §3.10, spec §3.1). It reuses `CertificateValidation`, `LogText` and `DatabaseBuffers` from `Drivers`, and never `BoundedSend`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`). Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`), no reflection invoke (G3), no `UnconditionalSuppressMessage` (G4) in the driver; `Darkraise.csproj` gains no `NoWarn`; the driver never calls `Encoding.RegisterProvider`.
- R5: the password and parameter values never reach a log line, an exception message or `ToString` unless `Log Parameters=true` (logs) or `Include Error Detail=true` (server error text); the password is sent as UTF-16 in `LOGIN7`'s obfuscation and never logged; no SSPI token is logged.
- R4: every packet length, token length, column count, `PLP` length, collation, `ENVCHANGE` value, pre-login offset and `SSPI` token read from the server is checked against `DatabaseLimits` (or the fixed 64 KiB cap for `SSPI` and `FEATUREEXTACK`) before the allocation or work it sizes, as spec §3.7's table maps them; malformed input fails only with a `DatabaseException` subclass (plus §3.6's `InvalidCastException` for a value the CLR type cannot hold or the driver does not read).
- No login ever leaves the client without TLS: under every `Encrypt` mode a server that cannot encrypt fails the connection before `LOGIN7` is written (spec §3.2).
- Supported servers: SQL Server 2022 (16) and 2025 (17), tested; 2016 (13) and 2019 (15) allowed and untested; a product major version below 13 or a `LOGINACK` TDS version other than the one `LOGIN7` asked for is refused at connect.
- An adapted Microsoft.Data.SqlClient file opens with the three-line header `// Origin: https://github.com/dotnet/SqlClient/blob/<tag>/<path>`, `// Version: Microsoft.Data.SqlClient <version>, adapted for Darkraise.Data.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, `<tag>` being the release tag Task 3 records (C-11). Only the keyword and alias table, the collation LCID and sort-id to code-page table and copied `LOGIN7` flag constants are adapted; packet, token and type layouts are written from MS-TDS, a behavioural reference with no header.
- No test file adapts SqlClient; token and value vectors come from MS-TDS and captured server answers.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout (`tools/test.sh` caps itself); a raw `dotnet` build in this linked worktree takes `--disable-build-servers` instead of a `dotnet build-server shutdown`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Server tests start only the services they need: `python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json"` (two SQL Server containers at 2,560 MiB each do not fit beside the other servers and a capped build), then `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json"`; stop them with `python3 tools/data/servers.py down --out "$SCRATCH/servers.json"` before the task ends. `$SCRATCH` is a directory on the root disk, made once per session with `export SCRATCH=$(mktemp -d -p /var/tmp)` (not `/tmp`, a small shared tmpfs).
- A test that changes a server setting (`sp_configure 'user options'`) uses the `admin` role and restores the value in `finally`; behaviour rows run one after another in both hosts, so no group is needed.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 12 (the one early `windows=true` dispatch, spec decision 10), Task 10's bench fallback (only if `run.py` refuses a local run) and Task 22 push `feat/data-sqlserver-driver`, with `ALLOW_PUSH=1` (spec §5.3 exception).
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C-1 Contract documentation** (`Darkraise.Data.Drivers`, spec §3.1; no signature changes): `ParameterWriter` (placeholders `$1`, `?`, `@p0`…; `AddNull()` on SQL Server declares `nvarchar(4000)` and fails with 257 against `binary`, `varbinary`, `rowversion`; `AddArray<T>` throws `NotSupportedException` on SQL Server); `DatabaseServerException` (SQL Server's `ErrorNumber`, `SqlState` from spec §3.3's table else `HY000`, `Severity` `FATAL` for class ≥ 20 else `ERROR`, the other fields null; `MessageText`'s SQL Server redaction rule); `RowReader.LastInsertId` (0 on SQL Server); `RowReader.RecordsAffected` (-1 for a result without a count); `DatabaseConnection.BeginTransactionAsync` (`Snapshot` supported by SQL Server); `DatabaseBatch` remarks (the SQL Server paragraph of spec §3.1); `DatabaseException.IsTransient` (the 1222 sentence). Architecture §3.2 carries the same text.

**C-2 Public types** (`Darkraise.Data.Drivers.SqlServer`): `SqlServerSource : DatabaseSource` (`SqlServerSource(SqlServerSourceOptions options)`, `SqlServerSource(string connectionString)`); `enum SqlServerEncrypt { Mandatory, Optional, Strict }`; `SqlServerSourceOptions` with `DataSource` (required), `InitialCatalog`, `UserId`, `Password`, `IntegratedSecurity` (false), `Encrypt` (`Mandatory`), `TrustServerCertificate` (false), `HostNameInCertificate`, `ServerCertificate` (file path), `RootCertificate` (PEM path), `ServerSpn`, `ConnectTimeout` (15 s; zero = none), `CommandTimeout` (30 s; zero = none), `ApplicationName` (`Darkraise.Data`), `WorkstationId` (machine name), `CurrentLanguage`, `PacketSize` (8000, 512 to 32,768), `Pooling` (true), `MinPoolSize` (0), `MaxPoolSize` (100), `ConnectionLifetime` (zero = none), `CancellationTimeout` (2 s), `ConnectionIdleTimeout` (300 s), `ConnectionPruningInterval` (10 s), `IncludeErrorDetail` (false), `LogParameters` (false), `Limits` (`MaxColumns` 4,096 by default), `static SqlServerSourceOptions Parse(string connectionString)`, `ToString()` printing `Password=***`. Internal: `ServerAddress Address` (the parsed `DataSource`: `readonly record struct ServerAddress(string Host, int Port, string? Instance)`, host without brackets, port 1433 by default, `.`/`(local)` resolved to `localhost`), which Tasks 6, 11 and 19 read for the connect, `INSTOPT`, the SPN and the pool name. Internal seams: `Action<ReadOnlyMemory<byte>>? WriteObserver` (every socket write, as `MySqlSourceOptions.WriteObserver`), `Func<string, IIntegratedAuthenticator>? AuthenticatorFactory` (C-12), `int? SocketBufferSizeForTest`, `TimeProvider? TimeForTest` (passed to `ConnectionPool`'s `TimeProvider` and read by the pool driver's connection-age check, so one fake clock drives both), `SslProtocols? TlsProtocolsForTest` (replaces the offered TLS versions, Task 7's 1.3 probe).

**C-3 Protocol** (`Darkraise.Data.Drivers.SqlServer.Protocol`, internal): `PacketType` constants (`SqlBatch` 0x01, `Rpc` 0x03, `TabularResult` 0x04, `Attention` 0x06, `Login7` 0x10, `Sspi` 0x11, `PreLogin` 0x12); `PacketStatus` (`EndOfMessage` 0x01, `Ignore` 0x02, `ResetConnection` 0x08); `TdsPacketWriter` (frames a message into packets of the negotiated size, sets `ResetConnection` on the first packet when asked, ends with `EndOfMessage` or `EndOfMessage|Ignore`); `TdsPacketReader` (asynchronous, header checks, message reassembly); `PreLoginMessage` (`Write(...)`, `Parse(ReadOnlySpan<byte>)` returning `PreLoginAnswer(Version, Encryption, InstanceAcknowledged)`); `EncryptionOption` (`Off` 0, `On` 1, `NotSupported` 2, `Required` 3); `TokenType` constants; `TokenReader` (asynchronous over `TdsPacketReader`: `LOGINACK`, `ENVCHANGE`, `ERROR`, `INFO`, `DONE`/`DONEPROC`/`DONEINPROC`, `RETURNSTATUS`, `RETURNVALUE`, `ORDER`, `FEATUREEXTACK`, `SSPI`, `COLMETADATA`, `ROW`, `NBCROW`; a row is stepped with `ValueTask<bool> NextRowAsync()` and its fields read as `ReadOnlySpan<byte> Field(int ordinal)` and `bool IsNull(int ordinal)`); `DoneStatus` (`More` 0x01, `Error` 0x02, `Count` 0x10, `Attention` 0x20); `EnvChangeType` (`Database` 1, `Language` 2, `PacketSize` 4, `Collation` 7, `BeginTransaction` 8, `CommitTransaction` 9, `RollbackTransaction` 10, `TransactionEnded` 17, `ResetAck` 18, `Routing` 20); `ColumnMetadata` (per column: type byte, length, precision, scale, collation, name; framing for every TDS 7.4 type); `ErrorToken` (`Number`, `State`, `Class`, `Message`, `ServerName`, `ProcedureName`, `LineNumber`). Limit violations throw `DatabaseProtocolException` naming the limit as spec §3.7's table says, its value, the declared size and the token.

**C-4 Scripted peers** (`tests/Darkraise.Tests/Data/Drivers/SqlServer/`): `SqlServerScriptedStream` (in-memory stream of scripted packets, for reader and fuzz tests); `TdsTokenBuilder` (builds token streams: `LoginAck(tdsVersion, major)`, `EnvChange(type, newValue, oldValue)`, `Done(status, count, curCmd, kind)`, `ColMetadata(params ColumnSpec[])`, `Row(params object?[])`, `Error(number, state, class, message)`, `Info(…)`, `Sspi(bytes)`, `ReturnStatus(int)`, `FeatureExtAck(…)`, `Raw(bytes)`); `SqlServerScriptedServer.StartAsync(Func<SqlServerScriptedSession, CancellationToken, Task> script, SqlServerScriptedServerOptions? options = null)` (loopback 127.0.0.1, ephemeral `Port`); `SqlServerScriptedSession` with `ReadMessageAsync()` (returns `ScriptedMessage(byte Type, byte Status, ReadOnlyMemory<byte> Payload)`), `SendPreLoginAnswerAsync(EncryptionOption encryption, uint version = 0x10000000)`, `StartTlsAsync()` (the server side of TLS inside pre-login packets, with the test CA's certificate), `AcceptLoginAsync()` (pre-login, `LOGIN7`, `LOGINACK` 7.4, the login `ENVCHANGE`s, `DONE`, then answer the session check's `@@OPTIONS` read), `SendAsync(TdsTokenBuilder tokens)`; options carry `SocketBufferSize` (A46) and `NeverRead`.

**C-5 Behaviour tests:** SQL Server behaviour tests live in `tests/Darkraise.Data.Testing/Behaviour/SqlServer/`, namespace `Darkraise.Data.Testing.Behaviour.SqlServer`, each `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered in `BehaviourSuite.All` with provider `"sqlserver"` under `#if DATA_DRIVER_SQLSERVER`, referred to as `Behaviour.SqlServer.<Class>.<Method>` with no `using`. This plan writes a test as `<Class>.<Rest>`; its method name is `Sqlserver_<class in snake case>_<Rest with a lower-case first letter>`, so `DARKRAISE_DATA_TESTS=Sqlserver_<class in snake case>` selects the class. `SqlServerServers.Options(DatabaseServer server, string? role = null, SqlServerEncrypt encrypt = SqlServerEncrypt.Mandatory)` returns options for the server's default user or a named role: with `server.Ca` set it sets `RootCertificate` to it; without (the Express entry) it sets `TrustServerCertificate=true`, and under `Strict` the test skips. With `server.Integrated` and `role == "integrated"` it sets `IntegratedSecurity=true` and no `UserId`. `SqlServerServers.Admin(DatabaseServer server, CancellationToken cancellationToken = default)` opens a connection as the `admin` role. `SqlServerServers.RequiresCa(DatabaseServer server)` returns whether the test may run (false for an entry without `ca`), so A2, A3 and A5 skip in both hosts alike.

**C-6 Servers file:** each container `sqlserver` entry gains `"ca"` (absolute path of the CA PEM), `"certificate"` (absolute path of the shared server certificate PEM, for `ServerCertificate`) and `"roles"`: `"admin"` (`darkraise_admin`, granted `ALTER SETTINGS` and `VIEW SERVER STATE`) → `{"user","password"}`; the test database has `ALLOW_SNAPSHOT_ISOLATION ON`. The Windows Express entry carries `"integrated": true`, no `ca`, and the runner's account as its integrated login. `DatabaseServer` gains `public string? Certificate { get; init; }` and `public bool Integrated { get; init; }`, read by `DatabaseServers.ReadExtras`.

**C-7 Build switch:** MSBuild property `DataDrivers` (default `postgres,mysql,sqlserver`), defining `DATA_DRIVER_SQLSERVER` when it contains `sqlserver`; passed as `-p:DataDrivers=sqlserver`.

**C-8 Fuzz targets:** ids `data-sqlserver-tokens`, `data-sqlserver-values`, `data-sqlserver-connstring`; register assets `fuzz.data-sqlserver-<name>`; classes `SqlServerTokensTarget`, `SqlServerValuesTarget`, `SqlServerConnectionStringTarget` in `tests/Darkraise.Imaging.Testing/Fuzzing/`, added to `FuzzTargets.All`; the values target's `Expected` admits `InvalidCastException`.

**C-9 Benchmark runners:** `tests/Darkraise.Benchmarks/Rows/SqlServerDriverRows.cs`, `BenchCommand` rows `data.sqlserver.driver.bykey`, `.list`, `.insert` as `AsyncRowRunner`s reading the connection file `run.py` writes (`SqlServerDriverRows.Options(byte[] connectionFile)`), connecting with `Encrypt=Optional;TrustServerCertificate=true`; their `managed` keys removed from `rows.json`.

**C-10 Server errors** (`Darkraise.Data.Drivers.SqlServer`, internal): `static class ServerErrors` with `DatabaseServerException ToException(ErrorToken error, SqlServerSourceOptions options, int? statementIndex, bool afterCountedStatement = false)`; `afterCountedStatement` true (outside a transaction, another statement of the command finished with a count) gives `OutcomeUnknown` true and `IsTransient` false. Task 6 creates it mapping `ErrorNumber`, `SqlState` (`HY000` for every number), `Severity` by class, with `Message` holding the number, class and state and `MessageText` null unless `IncludeErrorDetail`; Task 14 adds the SQLSTATE table, the allowlist, line and procedure, and the transient and outcome rules behind the same signature; Task 17 passes `afterCountedStatement`.

**C-11 SqlClient tag:** the Microsoft.Data.SqlClient release tag Task 3 reads from `https://github.com/dotnet/SqlClient/releases` and records in the plan's Assumptions and in `THIRD-PARTY-NOTICES.md` (§Microsoft.Data.SqlClient, the form of §MySqlConnector).

**C-12 Authenticator seam** (`Darkraise.Data.Drivers.SqlServer.Authentication`, internal): `interface IIntegratedAuthenticator : IDisposable { ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status); }` (an empty `serverToken` asks for the first token); production `NegotiateAuthenticator` over `NegotiateAuthentication` (package `Negotiate`, target name the SPN); `SqlServerSourceOptions.AuthenticatorFactory` replaces it in tests.

**C-13 Probe hooks** (`SqlServerConnection`, internal, test use only): `ValueTask<IReadOnlyList<ProbeToken>> SendRawForTestAsync(byte packetType, ReadOnlyMemory<byte> payload, byte firstPacketStatus, CancellationToken cancellationToken)` (writes a caller-built message with the current `ALL_HEADERS` already in `payload`, returns every token of the response as `ProbeToken(byte Type, ReadOnlyMemory<byte> Bytes)`), `long TransactionDescriptor`, and `static ReadOnlyMemory<byte> AllHeadersForTest(long descriptor)`.

**C-14 Request accounting:** the write hook (`WriteObserver`) sees each socket write; tests count requests as messages whose last packet carries `EndOfMessage`, through the test helper `TdsWrites.Messages(IReadOnlyList<ReadOnlyMemory<byte>> writes)` returning `(byte Type, byte FirstStatus, byte LastStatus, ReadOnlyMemory<byte> Payload)` per message.

## Assumptions (evidence)

- The driver contract, the pool and both earlier drivers exist; `src/Darkraise/Data/Drivers/MySql` holds the shape this driver mirrors (`MySqlConnection.cs`, `MySqlPoolDriver.cs`, `ServerErrors.cs`, `ConnectionStrings/KeywordTable.cs`), and `MySqlSourceOptions.WriteObserver` is an internal seam (`MySqlSourceOptions.cs:113`) (ls and rg, 2026-12-12).
- The internal contract members exist: `DatabaseConnection.IsBroken` (`DatabaseConnection.cs:44`), `ExecuteScriptAsync` (`DatabaseConnection.cs:51`), `DatabaseTransaction.IsLost` (`DatabaseTransaction.cs:13`), `ParameterWriter.AddNull()` (`ParameterWriter.cs:84`), `AddArray<T>` (`ParameterWriter.cs:97`); `ValueSlots.Write` calls `writer.AddNull()` for a null raw-SQL hole (`src/Darkraise/Data/Query/ValueSlots.cs:569-570`) (rg, 2026-12-12).
- `tools/data/compose.yml` has a `sqlserver-2022` service pinned by digest (`compose.yml:169-170`); `servers.py` has `TLS_PROVIDERS = ("postgres", "mysql")` (`servers.py:34`), `SQLSERVER_MAJOR_VERSIONS = {"2022": 16, "2019": 15}` (`servers.py:45`) and one shared server certificate with `subjectAltName=IP:127.0.0.1` (`servers.py:389`) (rg, 2026-12-12).
- `Darkraise.Data.Testing.csproj` defaults `DataDrivers` to `postgres,mysql` (line 14); `DatabaseServer` has `Ca` and `Roles` (`DatabaseServer.cs:21,24`) (rg, 2026-12-12).
- The Linux job publishes `-p:DataDrivers=postgres` and `-p:DataDrivers=mysql` (`portable-tests.yml:241,248`) and requires `postgres-14,postgres-18,mysql-8.4,mysql-9.7,sqlserver-2022` with `--minimum-expected-tests 1330` (`portable-tests.yml:282-297`); the Windows dispatch requires `postgres-17,mysql-8.4` with 672 (`ci.yml:208-218`) (rg, 2026-12-12).
- `docs/dforge/gates.md` declares no `Tier: task` gate (rg, 2026-12-12), so the Task check is rule 3.
- The spec's `Early CI: none` writes no Early CI line; spec decision 10's single early `windows=true` dispatch is Task 12's own step, consented 2026-12-12.
- The image check (spec Riskiest assumption, third risk) runs first, in Task 1, before any server test.
- The spec's riskiest assumption (the wrap, the `ENVCHANGE` sequence, the descriptor) and the protocol probes of spec S26: unverified — Task 9 verifies them on 2022 and 2025. They need TDS execution, so Task 9 is the first task after login (Task 6) and commands (Task 8) exist; Task 6 is the first server task and proves only connect, login and the session check. A probe that contradicts spec §3.4 goes up the ruling ladder before Task 10, and the `user options` results go to the owner with A23 (spec decision 8).
- The `Strict` pre-login answer and `LOGINACK` bytes: unverified — Task 7 records them on both images (spec S3).
- The 2x speed stop: unverified — Task 10 measures `bykey` and `list` against `sqlserver-2022`; above 2x the plan stops for a ruling.
- The SqlClient release tag: unverified — Task 3 (the first porting task) reads it (C-11).
- The integrated login on a hosted Windows runner (SPN, `LOGIN7` SSPI fields, the Express installer flags): unverified — Task 12's early dispatch runs it.
- Plan review round 1 (2026-12-12, `dforge:judge-opus` after the panel returned no list) scored executability 11 and assumptions 11, borderline: all 10 Important and 5 Minor findings were fixed in place (dispatch order, Express setup and roles, the bench command, opt-in asserting probes, red steps with servers up, the pool driver file, the clock and address seams, exact allocation bounds, file lists, the missing transience cases); with no Critical finding and no score of 8 or below, no second round runs (cap rule).
- Fuzz campaigns run as `ci.yml` dispatches `fuzz=<id> fuzz_minutes=<1-300>` and merge with `tools/fuzz/run.py take`; gate 4 counts only campaigns whose `codeHash` matches the final code, so they run last (Task 22).

## Task index

1. SQL Server 2025 service, certificate and image check
2. Contract documentation, build switch and servers-file fields
3. Connection strings and options
4. Packet framing, pre-login message and scripted peers
5. Token stream, type framing and limits
6. Login over TDS 7.4 framing
7. Encryption modes and certificate validation
8. Commands, results and first codecs
9. Protocol probes on both servers
10. Benchmark runners and early speed check
11. Integrated authentication
12. SQL Server Express on the Windows dispatch
13. Values, collations and unsupported types
14. Server errors, redaction and logging
15. Transactions and lost states
16. Batches and the wrap
17. Scripts and multi-statement commands
18. Timeout and cancellation
19. Pool driver, reset and the idle rule
20. Fuzz targets
21. One provider of three and the Linux CI steps
22. Documentation, registers and end-of-epic verification

---

### Task 1: SQL Server 2025 service, certificate and image check

**Files:**
- Modify: `tools/data/compose.yml`
- Modify: `tools/data/servers.py`
- Modify: `tools/tests/test_data_servers.py`
- Modify: `docs/dforge/specs/2026-11-28-data-module-design.md`
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md`

**Interfaces:**
- Consumes: nothing
- Produces: C-6 (the container entries' `ca`, `certificate`, `admin` role and snapshot database)

**Items:** 2

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_data_servers.py::SqlServerServicesTests::test_sqlserver_2025_service_pinned` (unit): given `compose.yml`, asserts a `sqlserver-2025` service exists whose image is `mcr.microsoft.com/mssql/server:2025-latest@sha256:<64 hex>` with label `darkraise.provider: sqlserver` and a `mem_limit` of `2560m`, equal to `sqlserver-2022`'s; fails today because the service does not exist.
- `tools/tests/test_data_servers.py::SqlServerServicesTests::test_sqlserver_is_a_tls_provider` (unit): asserts `"sqlserver" in servers.TLS_PROVIDERS` and `servers.SQLSERVER_MAJOR_VERSIONS["2025"] == 17`; fails today because neither holds.
- `tools/tests/test_data_servers.py::SqlServerServicesTests::test_entry_carries_ca_certificate_and_admin` (unit, over the existing fake-compose fixture the file's other entry tests use): given an `up` of `sqlserver-2022`, asserts the written entry has `ca` and `certificate` ending in `ca.crt` and `server.crt` under the certificate directory and `roles.admin` with user `darkraise_admin`; fails today because sqlserver entries carry no `ca`.
- `tools/tests/test_data_servers.py::SqlServerServicesTests::test_setup_sql_grants_and_snapshot` (unit): asserts `_sqlserver_setup(service)` contains `ALLOW_SNAPSHOT_ISOLATION ON`, `CREATE LOGIN darkraise_admin`, `GRANT ALTER SETTINGS TO darkraise_admin` and `GRANT VIEW SERVER STATE TO darkraise_admin`; fails today because none is written.
- `tools/tests/test_data_servers.py::SqlServerServicesTests::test_connection_prints_sqlclient_string` (unit): given a servers file with a sqlserver entry, asserts `servers.py connection --out FILE sqlserver-2022` prints `Data Source=127.0.0.1,<port>;Initial Catalog=<db>;User ID=<user>;Password=<password>;Root Certificate=<ca path>`; fails today because `connection` refuses the provider.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_data_servers -v`
Expected: FAIL on the five new tests

- [ ] **Step 3: Implement**

1. `compose.yml`: add `sqlserver-2025` as a copy of `sqlserver-2022`'s shape, image `mcr.microsoft.com/mssql/server:2025-latest` pinned by digest (`docker buildx imagetools inspect mcr.microsoft.com/mssql/server:2025-latest --format '{{json .Manifest}}'`), its own host port; both services mount the certificate directory read-only and set `MSSQL_` environment or an `mssql.conf` with `network.tlscert`, `network.tlskey`, `network.forceencryption=0` and `network.tlsprotocols=1.2,1.3`.
2. `servers.py`: `TLS_PROVIDERS` gains `sqlserver`; `SQLSERVER_MAJOR_VERSIONS` gains `"2025": 17`; a prepare step before `docker compose up` copies the shared server certificate and key (the existing `IP:127.0.0.1` certificate, reused, spec S11) into a directory with modes the image's `mssql` user (uid 10001) can read, and writes `mssql.conf`; `_sqlserver_setup` adds `ALTER DATABASE … SET ALLOW_SNAPSHOT_ISOLATION ON`, the `darkraise_admin` login with `ALTER SETTINGS` and `VIEW SERVER STATE`; the entry gains `ca`, `certificate` and `roles.admin` (C-6); `connection` learns `sqlserver` and prints the SqlClient-keyword string above.
3. The image check (spec third risk), by hand on the dev host and recorded in the task notes: `python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json"`; for each, `openssl s_client -connect 127.0.0.1:<port> -alpn tds/8.0 -CAfile <ca> -verify_return_error -verify_ip 127.0.0.1 </dev/null` ends in `Verify return code: 0 (ok)` (the `Strict` handshake against the test CA), and `docker exec <container> /opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -P "$MSSQL_SA_PASSWORD" -N m -C -Q "select encrypt_option from sys.dm_exec_connections where session_id=@@spid"` prints `TRUE` (a `Mandatory` login with the copied certificate loaded); `docker stats --no-stream` shows 2025 below 2,560 MiB after both are healthy. A failure stops the plan for a ruling.
4. Programme spec: R35 and the D5 stage exit read "SQL Server 2022 and 2025" (spec decision 2). Programme register row 23's note gains spec §3.11's hand-over list (the casts, no `RELEASE SAVEPOINT`, the 2,098 limit per statement, `OUTPUT … INTO`, savepoints and their 32-character names, trigger counts, `SCOPE_IDENTITY()` as `numeric(38, 0)`, `ALLOW_SNAPSHOT_ISOLATION`, the null raw-SQL hole, the job storage rows), in this same change as R35's amendment (spec S24).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_data_servers -v && python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS; the image check recorded green for both images

- [ ] **Step 5: Commit**

```bash
git add tools/data/compose.yml tools/data/servers.py tools/tests/test_data_servers.py
git add -f docs/dforge/specs/2026-11-28-data-module-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "chore(data): add SQL Server 2025 and TLS for sqlserver"
```

### Task 2: Contract documentation, build switch and servers-file fields

**Files:**
- Modify: `src/Darkraise/Data/Drivers/ParameterWriter.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseServerException.cs`
- Modify: `src/Darkraise/Data/Drivers/RowReader.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseBatch.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseException.cs`
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md`
- Modify: `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj`
- Modify: `tests/Darkraise.Data.Testing/DatabaseServer.cs`
- Modify: `tests/Darkraise.Data.Testing/DatabaseServers.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs`

**Interfaces:**
- Consumes: C-6's entry fields (Task 1)
- Produces: C-1, C-7, C-6's `DatabaseServer.Certificate` and `DatabaseServer.Integrated`

**Items:** 1

**Depends on:** Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs::Reads_ca_and_roles`**

- Added row (unit): given a servers file whose `sqlserver` entry has `"certificate": "/x/server.crt"` and `"integrated": true`, asserts the parsed `DatabaseServer.Certificate == "/x/server.crt"` and `Integrated == true`, and an entry without them reads `null` and `false`; fails today because `DatabaseServer` has neither property.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Behaviour.DatabaseServersTests" --timeout 900`
Expected: build FAIL (no `Certificate` or `Integrated`)

- [ ] **Step 3: Implement**

1. The C-1 documentation in `ParameterWriter.cs` (class remarks and `AddNull()`, `AddArray<T>`), `DatabaseServerException.cs` (`ErrorNumber`, `SqlState`, `Severity`, `MessageText`), `RowReader.cs` (`LastInsertId`, `RecordsAffected`), `DatabaseConnection.cs` (`BeginTransactionAsync`), `DatabaseBatch.cs` (remarks) and `DatabaseException.cs` (`IsTransient`), in spec §3.1's words; the same text in `docs/dforge/specs/2026-11-29-data-architecture-design.md` §3.2.
2. `Darkraise.Data.Testing.csproj`: `DataDrivers` defaults to `postgres,mysql,sqlserver` and defines `DATA_DRIVER_SQLSERVER` (C-7).
3. `DatabaseServer`: `Certificate` and `Integrated` (C-6); `DatabaseServers.ReadExtras` reads them, a non-string `certificate` or non-boolean `integrated` failing as the existing extras fail.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Behaviour.DatabaseServersTests|FullyQualifiedName~Darkraise.Tests.Data.Guards" --timeout 1200`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Behaviour
git add src/Darkraise/Data/Drivers tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Behaviour
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "docs(data): amend driver contract for SQL Server"
```

### Task 3: Connection strings and options

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerEncrypt.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerSourceOptions.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/ConnectionStrings/KeywordTable.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/ConnectionStrings/ConnectionStringParser.cs`
- Modify: `THIRD-PARTY-NOTICES.md`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ConnectionStringTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: C-2 (`SqlServerEncrypt`, `SqlServerSourceOptions` and `Parse`), C-11

**Items:** 4

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

All unit tests over `SqlServerSourceOptions.Parse`:

- `ConnectionStringTests::Canonical_and_aliases_agree` (A35): `Data Source=h,1500;Initial Catalog=d;User ID=u;Password=p;Integrated Security=false` and `Server=h,1500;Database=d;UID=u;PWD=p;Trusted_Connection=false` parse to options equal in every property, and `DataSource=h` parses as `Data Source=h`; fails today because the parser does not exist.
- `ConnectionStringTests::Value_grammar` (S22): `Password='a;b''c'` gives `a;b'c`, `Password="x""y"` gives `x"y`, `Data Source = h ` gives `h`, a repeated keyword's last value wins.
- `ConnectionStringTests::Server_forms` (spec §3.2, asserting `options.Address`, C-2): `h` → `(h, 1433, null)`; `tcp:h,1500` → `(h, 1500, null)`; `h\inst,1500` → `(h, 1500, inst)`; `.` and `(local)` → `(localhost, 1433, null)`; `[::1],1500` → `(::1, 1500, null)` and `::1` → `(::1, 1433, null)`; `h\inst` (no port), `np:h`, `lpc:h`, `admin:h` and `(localdb)\x` each throw `ArgumentException` whose message names the form.
- `ConnectionStringTests::Unsupported_keywords_throw` (A35): `Failover Partner=x`, `AttachDBFilename=x`, `User Instance=true`, `Bogus=1` each throw `ArgumentException` naming the keyword; `MultipleActiveResultSets=true`, `Authentication=ActiveDirectoryIntegrated`, `Enlist=true`, `ConnectRetryCount=1`, `Application Intent=ReadOnly`, `Column Encryption Setting=Enabled`, `MultiSubnetFailover=true` each throw naming the keyword and the value kind; their harmless values parse.
- `ConnectionStringTests::Values_checked` : `Packet Size=511` and `32769` throw naming `Packet Size`, `512` and `32768` parse; `Connect Timeout=0` and `Command Timeout=0` give `TimeSpan.Zero`; `Encrypt=true`/`yes` → `Mandatory`, `false`/`no` → `Optional`, `strict` → `Strict`; `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` naming both; `Integrated Security=true;User ID=u` throws; a missing `Data Source` throws naming it; a missing `User ID` without `Integrated Security=true` throws naming it.
- `ConnectionStringTests::No_secret_in_messages` (A6, A35): for each throwing case above with `Password=s3cr3t-Pw` added, the exception message does not contain `s3cr3t-Pw`; `ToString()` of parsed options contains `Password=***` and not the password; `Persist Security Info=true` parses and changes nothing.
- `ConnectionStringTests::Defaults` : `Data Source=h;User ID=u` gives `Encrypt=Mandatory`, `PacketSize=8000`, `ConnectTimeout=15 s`, `CommandTimeout=30 s`, `MaxPoolSize=100`, `ConnectionIdleTimeout=300 s`, `CancellationTimeout=2 s`, `ApplicationName="Darkraise.Data"`, `Limits.MaxColumns=4096`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Read the current Microsoft.Data.SqlClient release tag (C-11); record it in this plan's Assumptions through `scripts/plan-amend` and in `THIRD-PARTY-NOTICES.md` (§Microsoft.Data.SqlClient, MIT notice).
2. `KeywordTable.cs` adapted from SqlClient's keyword and synonym table with the three-line origin header; keyword matching ignores case and spaces (a superset of SqlClient's synonyms). The driver's own keywords (`Root Certificate`, `Cancellation Timeout`, `Connection Idle Timeout`, `Connection Pruning Interval`, `Include Error Detail`, `Log Parameters`) are marked as such for the README.
3. `ConnectionStringParser.cs` written from SqlClient's grammar (not adapted): quotes, doubled quotes, trimming, last occurrence wins; failures name the keyword only.
4. `SqlServerSourceOptions` (C-2) with `Parse`, validation in one `Validate()` both construction paths call, `ToString()` with `Password=***`; `[Experimental("DRDATA001")]` and XML documentation on every public member.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ConnectionStringTests|FullyQualifiedName~Darkraise.Tests.Data.Guards" --timeout 1200`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer THIRD-PARTY-NOTICES.md
git add -f docs/dforge/plans/2026-12-12-data-sqlserver-driver.md
git commit -m "feat(data): parse SQL Server connection strings"
```

### Task 4: Packet framing, pre-login message and scripted peers

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/PacketType.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TdsPacketWriter.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TdsPacketReader.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/PreLoginMessage.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/SqlServer/SqlServerScriptedStream.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TdsTokenBuilder.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TdsWrites.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/PacketTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: C-3 (`PacketType`, `PacketStatus`, `TdsPacketWriter`, `TdsPacketReader`, `PreLoginMessage`, `EncryptionOption`), C-4 (`SqlServerScriptedStream`, `TdsTokenBuilder`), C-14 (`TdsWrites`)

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Unit tests in `PacketTests`:

- `Writer_frames_at_packet_size`: a 20,000-byte SQL batch payload at packet size 8,000 becomes three packets of lengths 8,000, 8,000 and 4,024 (+ headers counted inside the length), type 0x01, packet ids 1, 2, 3, status 0, 0, `EndOfMessage`; with `resetConnection: true` the first packet's status has 0x08 and the others do not; ended with ignore, the last status is 0x03.
- `Reader_reassembles_and_checks_headers`: three scripted packets reassemble into the payload; a header length of 7, and one of 8,001 at negotiated size 8,000, each throw `DatabaseProtocolException` naming `Packet Size`, its value and the declared length; a packet of the wrong type mid-message throws.
- `PreLogin_round_trip`: the written request carries options `VERSION`, `ENCRYPTION`, `INSTOPT` (`inst\0`), `THREADID`, `MARS` (0) and `TRACEID` in that order with offsets inside the payload; `Parse` of a server answer with `VERSION` 16.0 and `ENCRYPTION` 1 returns `Encryption=On`, `Version` 16.0.
- `PreLogin_rejects_bad_answers`: an option offset outside the payload, a repeated option, and (under 7.4 framing) an answer without `ENCRYPTION` each throw `DatabaseProtocolException`; an encryption byte of 4 throws naming the byte; an `INSTOPT` answer of 1 reports the instance not acknowledged.

Each fails today because the types do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.PacketTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `PacketType`/`PacketStatus` constants (C-3); `TdsPacketWriter` writing into a `DatabaseBuffers` rented buffer, header big-endian length, SPID 0, packet id wrapping at 255, window 0.
2. `TdsPacketReader` over a `Stream` and the connection's read buffer: reads headers, checks length bounds and type, hands payload segments to the token reader without copying whole messages; checks the token and deadline once per packet.
3. `PreLoginMessage.Write` and `Parse` (C-3), the 7.4-only `ENCRYPTION` requirement taking a `strict` flag.
4. Test helpers `SqlServerScriptedStream` and `TdsTokenBuilder` (C-4), and `TdsWrites.Messages` (C-14), which `Writer_frames_at_packet_size` uses to read its own output back; the builder's token encodings come from MS-TDS.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.PacketTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git commit -m "feat(data): add TDS packet framing and pre-login"
```

### Task 5: Token stream, type framing and limits

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TokenType.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TokenReader.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/ColumnMetadata.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/EnvChange.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/ErrorToken.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TokenReaderTests.cs`

**Interfaces:**
- Consumes: C-3's packet reader, C-4's builder (Task 4)
- Produces: C-3 (`TokenType`, `TokenReader`, `DoneStatus`, `EnvChangeType`, `ColumnMetadata`, `ErrorToken`)

**Items:** 1

**Depends on:** Task 4

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Unit tests in `TokenReaderTests`, over `SqlServerScriptedStream`:

- `Reads_login_tokens`: `LOGINACK` (TDS 0x74000004, product 16.0.x), `ENVCHANGE` database/language/packet size/collation, `INFO`, `DONE` — each surfaces with its fields; `FEATUREEXTACK` with `UTF8_SUPPORT` reads; a `FEATUREEXTACK` of 65,537 bytes throws `DatabaseProtocolException` naming the 64 KiB cap.
- `Reads_done_family`: `DONE`, `DONEPROC`, `DONEINPROC` with `Count`, `Error`, `Attention`, `More` and their current-command and row-count fields.
- `Frames_every_type` (S5): a `COLMETADATA` holding one column of each TDS 7.4 type (fixed-length, nullable `INTN`/`FLTN`/`BITN`/`MONEYN`/`DATETIMN`, `DECIMALN`/`NUMERICN`, `GUID`, `DATEN`/`TIMEN`/`DATETIME2N`/`DATETIMEOFFSETN`, `BIGVARCHR`/`BIGCHAR`/`NVARCHAR`/`NCHAR` with collation, `BIGVARBIN`/`BIGBINARY`, `(max)` as PLP, `TEXT`/`NTEXT`/`IMAGE` with table names and text pointers, `XML` with schema info, `SSVARIANT`, `UDT` with assembly info) followed by a `ROW` and an `NBCROW` with the null bitmap, steps both rows to the following `DONE` with every column's bytes located; fails today because the reader does not exist.
- `Limits` (A30, spec §3.7 table): a column count above `MaxColumns`, a row whose summed fields exceed `MaxRowBytes` (checked as the row accumulates), a field and a PLP total (declared, and summed over chunks of unknown total) above `MaxFieldBytes`, and an `SSPI` token above 64 KiB each throw `DatabaseProtocolException` naming that limit, its value and the declared size, and no `DatabaseBuffers` rent of that size happens (a counting buffer hook); an unknown token type throws naming the byte.
- `Envchange_types` (S25): types 11, 12, 15 and 16 surface as "unsupported" to the caller (the connection breaks them in Task 15), type 19 with a valid length is skipped and the next token reads, type 18 surfaces as the reset acknowledgement, type 20 surfaces as routing.
- `Rows_allocate_nothing_after_the_first` (A31, first half): stepping 1,000 rows of three `int` columns with `TokenReader.NextRowAsync` and reading each field with `Field(ordinal)` into `BinaryPrimitives.ReadInt32LittleEndian` allocates 0 bytes between the end of the first row and the end of the last (`GC.GetAllocatedBytesForCurrentThread` delta 0).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TokenReaderTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `TokenType`, `DoneStatus`, `EnvChangeType` constants (C-3).
2. `ColumnMetadata`: per-type framing tables for every TDS 7.4 type (length kind: fixed, byte/short/long length, PLP; collation presence; precision and scale; the extra metadata of `TEXT`, `XML` and `UDT`), so any row can be stepped.
3. `TokenReader`: a pull reader over `TdsPacketReader` that decodes tokens in place in the read buffer, checks every length against spec §3.7's table before work, and treats an unknown token type as malformed; `ENVCHANGE` values are surfaced, never acted on here.
4. `ErrorToken` parse for `ERROR` and `INFO`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TokenReaderTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git commit -m "feat(data): read the TDS token stream"
```

### Task 6: Login over TDS 7.4 framing

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerSource.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TlsPreLoginStream.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/Login7.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/ServerErrors.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerPoolDriver.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/SqlServer/SqlServerScriptedServer.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/SqlServerServers.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/LoginTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Connecting.cs`

**Interfaces:**
- Consumes: C-2 (Task 3), C-3 (Tasks 4 and 5), C-6 (Tasks 1 and 2)
- Produces: C-2's `SqlServerSource`, C-4's `SqlServerScriptedServer`, C-5's `SqlServerServers`, C-10 (first form), the session check

**Items:** 1

**Depends on:** Task 3, Task 5

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `LoginTests::Login7_fields` (unit, scripted server): the `LOGIN7` message carries TDS version 0x74000004, `fODBC`, the user, the obfuscated password (each byte nibble-swapped and XORed with 0xA5, checked against a vector for `Pässwört_1`), host from `Workstation ID`, application `Darkraise.Data`, library `Darkraise.Data`, `Initial Catalog`, `Current Language`, and the `UTF8_SUPPORT` feature extension only; it arrives inside TLS (the scripted server's `StartTlsAsync` decrypts it).
- `LoginTests::Version_and_routing_refused` (A10): a `LOGINACK` naming TDS 7.3, or product major 12, fails with `DatabaseConnectionException` naming the version before any query (write hook: no request after login); a routing `ENVCHANGE` fails naming routing; `host\inst,port` sends `inst` in `INSTOPT` and an answer not acknowledging it fails naming the instance.
- `LoginTests::Session_check` (spec §3.5, scripted): after login the driver sends one SQL batch reading `@@OPTIONS`; an answer with bit 2 (`IMPLICIT_TRANSACTIONS`) fails with `DatabaseConnectionException` naming `user options` and `IMPLICIT_TRANSACTIONS`; bit 512 (`NOCOUNT`) fails naming `NOCOUNT`; bit 16384 (`XACT_ABORT`) connects.
- `LoginTests::Connect_timeout_across_addresses` (spec §3.2, unit): with a resolver seam returning two addresses whose first never accepts, the connection reaches the second inside `Connect Timeout`; with both silent it fails with `DatabaseConnectionException` and `IsTransient` true after `Connect Timeout`.
- `LoginTests::Login_errors_wrapped` (A7, scripted): an `ERROR` 18456 before `LOGINACK` raises `DatabaseConnectionException` whose inner `DatabaseServerException` has `ErrorNumber` 18456, and the message holds no password.
- `Connecting.Opens_and_selects` (A1, integration, both containers): options from `SqlServerServers.Options` and the same server as a SqlClient-style string the test builds from the `DatabaseServer` fields in `servers.py connection`'s form (`Data Source=<host>,<port>;Initial Catalog=…;User ID=…;Password=<quoted>`, plus `TrustServerCertificate=true` until Task 7 and `Root Certificate=<ca>` after it) both open a connection and `SELECT 1` returns 1. (Until Task 7 the options use `TrustServerCertificate=true`; Task 7 switches C-5 to `Root Certificate`.)
- `Connecting.Wrong_password_and_database` (A7, integration): a wrong password raises `DatabaseConnectionException` with inner `ErrorNumber` 18456 and `IsTransient` false; an unknown `Initial Catalog` with 4060.

Each fails today because the source does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.LoginTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `SqlServerSource` (C-2), opening connections through the pool (`Drivers/Pooling`, with `TimeForTest` as its `TimeProvider`) and `SqlServerPoolDriver` in its first form, which opens and closes only (Task 19 adds reset, test and the idle rule to the same file).
2. `SqlServerConnection.OpenAsync`: TCP connect over each resolved address inside `Connect Timeout`; pre-login; under `Mandatory`/`Optional` the TLS handshake through `TlsPreLoginStream` (TLS records wrapped in type-0x12 packets until the handshake ends) with `TrustServerCertificate` honoured and validation through `CertificateValidation` (full mode rules arrive in Task 7, but no path sends `LOGIN7` without TLS); `Login7` writer (C-3) with the obfuscation; read to `LOGINACK` and the login's `DONE`; refuse versions and routing; keep the login `ENVCHANGE`s; apply the acknowledged packet size; run the session check.
3. `ServerErrors.ToException` (C-10 first form); every failure before the login's `DONE` is a `DatabaseConnectionException`.
4. `SqlServerScriptedServer` (C-4) and `SqlServerServers` (C-5) with `Options`, `Admin` and `RequiresCa`; register `Connecting` in `BehaviourSuite.All` under `DATA_DRIVER_SQLSERVER`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.LoginTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_connecting tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): log in to SQL Server over TDS 7.4"
```

### Task 7: Encryption modes and certificate validation

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerTls.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Modify: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/SqlServerServers.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TlsTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Tls.cs`

**Interfaces:**
- Consumes: Task 6's connect path, C-5, C-6
- Produces: the three `Encrypt` modes; C-5's options using `Root Certificate` from here on

**Items:** 1

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `TlsTests::Mandatory_refuses_plaintext_answers` (A4, scripted): under `Mandatory`, an answer of `ENCRYPT_OFF` and one of `ENCRYPT_NOT_SUP` each fail with `DatabaseConnectionException` naming `Encrypt`, the write hook showing no `LOGIN7` (no message of type 0x10).
- `TlsTests::Optional_login_only` (A4, scripted): under `Optional`, an answer of `ENCRYPT_OFF` gives a `LOGIN7` inside TLS and the next request (a SQL batch) in plaintext on the socket; `ENCRYPT_NOT_SUP` fails naming `Encrypt` with no `LOGIN7`; `ENCRYPT_ON` encrypts the whole session.
- `TlsTests::Bad_encryption_byte` (A4): an encryption byte of 7 fails with `DatabaseConnectionException` under each mode.
- `TlsTests::Strict_ignores_answer_and_offers_alpn` (S3, scripted): under `Strict` the client's first bytes are a TLS ClientHello carrying ALPN `tds/8.0`, the pre-login answer's encryption value (any of the four) is ignored, and `LOGIN7` asks for TDS 8.0; a `LOGINACK` naming 7.4 under `Strict` fails naming the version.
- `TlsTests::Strict_with_trust_throws` (A3): `Encrypt=Strict;TrustServerCertificate=true` throws `ArgumentException` before any I/O (no socket accepted by the scripted server).
- `TlsTests::Tls_versions` (S33): under 7.4 framing the ClientHello offers TLS 1.2 only (or 1.2 and 1.3 if Step 3 item 2's probe ruled so); under `Strict` it offers 1.2 and 1.3.
- `Tls.Validation` (A2, integration, `RequiresCa`): with no `Root Certificate` and no trust, connecting fails with `DatabaseConnectionException` whose message names `RemoteCertificateChainErrors`, `Root Certificate` and `TrustServerCertificate`; with `Root Certificate` the CA, connecting by `127.0.0.1` succeeds; with `Data Source=localhost` it fails naming `RemoteCertificateNameMismatch` and succeeds again with `HostNameInCertificate=127.0.0.1`; `TrustServerCertificate=true` connects without `Root Certificate`.
- `Tls.Strict_connects` (A3, integration, `RequiresCa`): `Encrypt=Strict` with the CA connects to both versions and `SELECT 1` returns 1.
- `Tls.Server_certificate_pinning` (A5, integration, `RequiresCa`): `ServerCertificate` naming the entry's `certificate` file connects without the CA; naming the CA file instead fails naming `ServerCertificate`.

Each fails today because only the trusted 7.4 path exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TlsTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `SqlServerTls`: the mode rules of spec §3.2 (the `Mandatory` answer rule before `LOGIN7`; `Optional`'s login-only encryption, after which the session's stream returns to the raw socket; `Strict` TLS first with ALPN `tds/8.0`, `LOGIN7` version 8.0, answer value ignored), `SslClientAuthenticationOptions` with protocols per framing, validation through `CertificateValidation` with `Root Certificate`, `HostNameInCertificate`, `ServerCertificate` byte equality, and the failure message naming the `SslPolicyErrors`, `Root Certificate` and `TrustServerCertificate` and SqlClient's non-validating `Encrypt=Optional`.
2. Record, in the task notes, the pre-login answer and `LOGINACK` bytes of a `Strict` login on both images (S3). Then the spec's 1.3 probe: with `TlsProtocolsForTest = Tls13` under 7.4 framing (`Mandatory`, and `Optional` against `forceencryption=0`), log in and run 100 `SELECT 1` on each image. If both images negotiate 1.3 and every query succeeds, the 7.4 offer becomes 1.2 and 1.3 and `Tls_versions` asserts that; otherwise it stays 1.2 only. Either outcome is recorded as a ruling (`scripts/auto-run ruling add`).
3. `SqlServerServers.Options` switches to `RootCertificate = server.Ca` when set (C-5).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TlsTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_ tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): add SQL Server encryption modes"
```

### Task 8: Commands, results and first codecs

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerCommand.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerParameterWriter.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerRowReader.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Protocol/RequestWriter.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Types/Codecs.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/CommandTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Executing.cs`

**Interfaces:**
- Consumes: Task 6's connection, C-3, C-4
- Produces: the execute path (RPC to `sp_executesql` and SQL batch with `ALL_HEADERS`), `SqlServerRowReader` with spec §3.4's result rule, C-13

**Items:** 1

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CommandTests::Request_shapes` (A16 first half, scripted, C-14): a command with two parameters is one message of type 0x03 whose RPC names procedure id 10, carries the SQL text, the declaration `@p0 int,@p1 nvarchar(4000)` and the two values; a parameterless command is one message of type 0x01; both begin with `ALL_HEADERS` holding the transaction descriptor (0) and outstanding request count 1.
- `CommandTests::Declaration_allocates_nothing` (A31 second half): after one warm-up, `RequestWriter.WriteRpc` writing a two-parameter `sp_executesql` request (`int`, `nvarchar`) into a rented buffer allocates 0 bytes (`GC.GetAllocatedBytesForCurrentThread` delta across the write alone).
- `CommandTests::Last_insert_id_is_zero` (spec §3.1): after an `INSERT` result read to its end, `RowReader.LastInsertId` is 0.
- `CommandTests::Result_rule` (S1, scripted): for one call, tokens `DONEINPROC(count 3, cur cmd UPDATE)` then `COLMETADATA`, rows, `DONEINPROC(count 2, SELECT)`, `COLMETADATA`, rows, `DONEPROC` give two results: the first `RecordsAffected` 3 with its rows, the second -1 with its rows; a call with no `COLMETADATA` and `DONEINPROC(count 2, UPDATE)` gives one result of `FieldCount` 0 and `RecordsAffected` 2; a `DONE` without `Count` gives -1; `ExecuteAsync` returns 0 for -1; `RETURNSTATUS` and `RETURNVALUE` are consumed.
- `CommandTests::Parameter_limit` (A39 scripted half): 2,099 parameters throw `ArgumentException` naming 2,098 before any write.
- `Executing.Results_by_statement` (A42 single-command part, integration): `SET NOCOUNT OFF; UPDATE t SET v = v` over two rows yields one result with `RecordsAffected` 2; `SELECT 1; SELECT 2` yields two results; `DECLARE @t TABLE(id int); INSERT INTO t2 OUTPUT inserted.id INTO @t VALUES (1); SELECT id FROM @t` yields one result holding the row with `RecordsAffected` 1.
- `Executing.First_codecs` (A13 subset, integration): `int`, `bigint`, `nvarchar` and NULL round-trip through a parameter and a column, read back by a parameterless command and by a parameterized one.

Each fails today because no command exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CommandTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `RequestWriter`: `ALL_HEADERS` (transaction descriptor header), the RPC to procedure id 10 with the text, the declaration encoded straight into the buffer from the kinds, lengths and decimal scales (no string, no cache, spec S15) and each value's `TYPE_INFO` + data, and the SQL batch form; the 2,098 limit check before any write.
2. `SqlServerParameterWriter`: positional `@p0`… (decision 7); `Int32`, `Int64`, `String` (`nvarchar(4000)` / `nvarchar(max)`), `AddNull(kind)`; others throw `NotSupportedException` until Task 13.
3. `SqlServerCommand` and `SqlServerRowReader`: spec §3.4's result rule for a call; `ReadAsync` synchronous while whole rows remain; `ExecuteAsync` counts -1 as 0; the command waits and reads only (timeouts in Task 18).
4. `Types/Codecs.cs` for `int`/`bigint`/`smallint`/`tinyint` and `nvarchar`/`nchar` reads; the probe hooks (C-13) on `SqlServerConnection`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CommandTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_executing tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): execute SQL Server commands"
```

### Task 9: Protocol probes on both servers

**Files:**
- Create: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ProbeTests.cs`

**Interfaces:**
- Consumes: Task 8's execute path, C-5, C-13
- Produces: the probe findings in the task notes; any failing assertion goes up the ruling ladder before Task 10; the `user options` findings go to the owner with A23

**Items:** 1

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Integration tests in `ProbeTests` (an xUnit class in `Darkraise.Tests`, not a `BehaviourSuite.All` row, so it adds nothing to the `Category=Database` counts; each test skips unless `DARKRAISE_DATA_PROBES=1` and `DARKRAISE_DATA_SERVERS` lists `sqlserver` servers, and runs on every listed one), each sending caller-built messages through `SendRawForTestAsync` (C-13) and reading every token of the response. Each asserts the value given below and writes the observed token sequence to standard error (kept in the `tools/test.sh` log) for the task notes; where the spec has no expected value, the assertion is the one the spec's design needs, so a failure is a finding to rule:

- `ProbeTests.Begin_order`: `SET IMPLICIT_TRANSACTIONS ON; BEGIN TRANSACTION; SELECT @@TRANCOUNT` returns 2; `BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON; SELECT @@TRANCOUNT` returns 1 with one begin `ENVCHANGE` (8).
- `ProbeTests.Mid_request_rollback`: in a driver-ordered transaction, one RPC message of three `sp_executesql` calls separated by `0xFF` whose first fails under `SET XACT_ABORT ON` (a 2627), and the same with the first a real deadlock victim (two sessions), shows a rollback `ENVCHANGE` (10) then a begin (8) for the implicit transaction opened by the later calls; after the driver's rollback request (`IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION`) no row of the batch remains.
- `ProbeTests.Stale_descriptor`: after that rollback, a request carrying descriptor 0 succeeds (the driver's choice, spec §3.4); a request carrying the old descriptor is recorded and asserted to either succeed or fail with a server error without breaking the connection (`SELECT 1` runs next).
- `ProbeTests.Implicit_inside_sp_executesql`: with implicit transactions on and descriptor 0, a parameterized `INSERT` through `sp_executesql` opens an implicit transaction (begin `ENVCHANGE`) with no 266.
- `ProbeTests.Parameter_limit`: 2,098 caller parameters execute and 2,099 fail.
- `ProbeTests.Count_tokens`: inside `sp_executesql`, the `UPDATE` matching two rows ends in a `DONEINPROC` with `Count` and count 2 whose current command is not `SELECT`; the `INSERT … OUTPUT` sends `COLMETADATA`, one row and a `DONEINPROC` with count 1; the `SAVE TRANSACTION` sends no `COLMETADATA` and its `DONE` status is recorded (A42's expected `RecordsAffected` is -1 when it carries no `Count`; a `Count` changes A42 through plan-amend).
- `ProbeTests.Batch_aborting_errors`: in one RPC message of three calls, the third call's `INSERT` row exists after a 245 in the second call (statement-level error; later calls run, advisor finding 4); after a 1205 in the second call the response still ends with the message's last `DONEPROC` (the driver reads to the end) and the outcome of the third call is recorded.
- `ProbeTests.Reset_ack_position`: a request with the `ResetConnection` bit shows `ENVCHANGE` 18 before the request's own first token.
- `ProbeTests.User_options` (S13; `admin` role, restores in `finally`): for `user options` at 2, 512 and 16384, a new login's `@@OPTIONS` has that bit set (the session check can see it), and a `ResetConnection` request on a session logged in before the change leaves the bit clear (the reset restores the login's options; spec §3.5's no-repeat condition). Both results go to the owner with A23 whatever they are.
- `ProbeTests.Ignore_and_attention` (S18): a two-packet message whose second packet carries `EndOfMessage|Ignore`, then an `ATTENTION`, are answered by exactly one `DONE` carrying `Attention` and nothing after it within 2 s, and the connection runs `SELECT 1` next (the count Task 18's `IGNORE` rule relies on).
- `ProbeTests.Snapshot_restore`: inside a `Snapshot` transaction, `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` before `COMMIT TRANSACTION` is accepted (spec §3.4's end-request order).
- `ProbeTests.Prepare_across_reset`: an `sp_prepare` handle used with `sp_execute` after a `ResetConnection` request fails with a server error (handles are session state the reset drops), recorded for the `sp_prepexec` candidate row.

All fail today because `ProbeTests` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_PROBES=1 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ProbeTests" --timeout 900`
Expected: FAIL — no test matches the filter (the platform's zero-tests exit)

- [ ] **Step 3: Implement**

1. The twelve tests above; the message builders are test code over `RequestWriter`'s pieces (C-13 takes a complete payload). The class stays opt-in after this task: the assertions spec §3.4 relies on are pinned for good by the driver's own tests (A42, A22, A25, A49, Tasks 15 to 19).
2. For a failing design assumption, record the finding and take it up the ruling ladder (auto run): the documented fallbacks are spec §3.4's `IGNORE` fallback (break the connection), A42's `SAVE TRANSACTION` count as recorded, A27/S27's reset acknowledgement position, and, for the wrap or the descriptor, a ruling before Task 15. Amend the plan through `scripts/plan-amend` when a ruling changes a later task. The `user options` results go on the decision list for the owner with A23.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_PROBES=1 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ProbeTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS on both servers, or every failing case ruled and the plan amended

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Data/Drivers/SqlServer
git add tests/Darkraise.Tests/Data/Drivers/SqlServer
git commit -m "test(data): probe SQL Server transaction tokens"
```

### Task 10: Benchmark runners and early speed check

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/SqlServerDriverRows.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs`
- Modify: `tests/Darkraise.Benchmarks/rows.json`
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: Task 8's execute path
- Produces: C-9

**Items:** 5

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_bench_run.py::RowTableTests::test_real_table_holds_the_png_and_data_rows`**

- Added rows (unit): asserts `rows.json`'s `data.sqlserver.driver.bykey`, `.list` and `.insert` have no `managed` key and `BenchCommand` lists all three ids; fails today because they carry `managed` and are not registered.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_bench_run -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `SqlServerDriverRows` as `MySqlDriverRows` (C-9): `bykey` (one row by key), `list` (the reference's list query), `insert` (one parameterized insert), each an `AsyncRowRunner` over `SqlServerSource` with `Encrypt=Optional;TrustServerCertificate=true` (spec §3.8).
2. Register them in `BenchCommand`; remove the `managed` keys.
3. The early speed check, under the memory cap: `dotnet publish tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj -c Release -r linux-x64 -o "$SCRATCH/bench" -m:2`; `python3 tools/data/servers.py up sqlserver-2022 --out "$SCRATCH/servers.json"`; `python3 tools/benchmarks/run.py --managed "$SCRATCH/bench/darkraise-bench" --out "$SCRATCH/bench-report" --rows data.sqlserver.driver.bykey,data.sqlserver.driver.list --servers "$SCRATCH/servers.json"` (it builds the `efcore-bench` reference as the bench job does); `servers.py down`. Record each row's ratio from the report and the commands in the task notes; a ratio above 2x stops the plan for a ruling (spec §3.8). If `run.py` refuses a local run (its CPU-flags preflight), record the refusal and run the same rows through `tools/ci-dispatch.sh bench=true bench_rows=data.sqlserver.driver.bykey,data.sqlserver.driver.list` after a push, which Global Constraints' push rule then allows for this one dispatch.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_bench_run -v`
Expected: PASS; both ratios recorded and at most 2x

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Benchmarks
git add tests/Darkraise.Benchmarks tools/tests/test_bench_run.py
git commit -m "feat(bench): add SQL Server driver rows"
```

### Task 11: Integrated authentication

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/IIntegratedAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/NegotiateAuthenticator.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Authentication/ServicePrincipalName.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/Protocol/Login7.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/IntegratedAuthenticationTests.cs`

**Interfaces:**
- Consumes: Task 6's login, C-2, C-4
- Produces: C-12

**Items:** 3

**Depends on:** Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Unit tests over the scripted server with a scripted authenticator in `AuthenticatorFactory` (A9):

- `IntegratedAuthenticationTests::Token_exchange`: `Integrated Security=true` sends `LOGIN7` with `fIntSecurity` set, no user or password, and the authenticator's first token in the SSPI field; each server `SSPI` token (0xED) is handed to the authenticator and its answer sent as a type-0x11 message, until `LOGINACK`.
- `IntegratedAuthenticationTests::Failure_status`: an authenticator returning `UnknownCredentials` fails the connection with `DatabaseConnectionException` naming `UnknownCredentials` and `Integrated Security`; a captured log holds no token bytes (base64 or hex of either token).
- `IntegratedAuthenticationTests::Spn`: the factory receives `MSSQLSvc/<canonical name>:1433` for `Data Source=127.0.0.1` (the name `Dns.GetHostEntry` returns), the machine's DNS name for `.`, `(local)` and `localhost`, and the `Server SPN` value when set.
- `IntegratedAuthenticationTests::User_with_integrated_throws`: `Integrated Security=true;User ID=u` throws `ArgumentException` before any I/O.

Each fails today because `fIntSecurity` is never sent.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.IntegratedAuthenticationTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `IIntegratedAuthenticator` (C-12); `NegotiateAuthenticator` over `NegotiateAuthentication` (`Package = "Negotiate"`, `TargetName = spn`), disposed after the login.
2. `ServicePrincipalName.For(options)`: spec §3.2's default and `Server SPN`.
3. `Login7` integrated form and the SSPI loop in the login reader; the 64 KiB cap on each server token (Task 5's check); no token logged.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.IntegratedAuthenticationTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer
git commit -m "feat(data): add SQL Server integrated login"
```

### Task 12: SQL Server Express on the Windows dispatch

**Files:**
- Modify: `.github/workflows/ci.yml`
- Modify: `tools/data/servers.py`
- Create: `tools/data/sqlserver/windows-2022-express.json`
- Modify: `tools/tests/test_workflows.py`
- Modify: `tools/tests/test_data_servers.py`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Authenticating.cs`

**Interfaces:**
- Consumes: C-5, C-6 (`Integrated`), C-12
- Produces: the Windows dispatch's `sqlserver-express` entry and suite rows

**Items:** 3, 7

**Depends on:** Task 11

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::WindowsDispatchTests::test_express_step` (unit): asserts the Windows dispatch job has a step `Start SQL Server Express` that runs `servers.py native-up --provider sqlserver --installer <cached path>` after an `actions/cache` step keyed on the pinned SHA-256 of `tools/data/sqlserver/windows-2022-express.json`, that both `DARKRAISE_DATA_REQUIRE` values read `postgres-17,mysql-8.4,sqlserver-express`, and that `Installed server unchanged` follows the stop; fails today because no such step exists.
- `tools/tests/test_data_servers.py::NativeSqlServerTests::test_express_entry` (unit, over a fake installer runner): `native-up --provider sqlserver` runs setup with `/IACCEPTSQLSERVERLICENSETERMS` and `/SAPWD=<generated>` among its arguments (the password never printed), writes an entry `sqlserver-express` with `"integrated": true`, no `ca`, port 1433, the runner account and `roles.admin`, and its setup SQL contains `ALLOW_SNAPSHOT_ISOLATION ON` and the C-6 grants to `darkraise_admin`; fails today because the provider is refused.
- `Authenticating.Integrated_login` (A8, integration, runs only for an entry with `Integrated`): `SqlServerServers.Options(server, "integrated")` connects and `SELECT SUSER_SNAME()` returns the current Windows account (`Environment.UserDomainName + "\\" + Environment.UserName`); skips elsewhere.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_workflows tools.tests.test_data_servers -v`
Expected: FAIL on the new tests

- [ ] **Step 3: Implement**

1. `windows-2022-express.json`: the full offline media `SQLEXPR_x64_ENU.exe` URL and SHA-256 (spec S12; not the download bootstrapper).
2. `servers.py native-up --provider sqlserver`: verifies the hash, extracts and runs setup quietly (`/Q /IACCEPTSQLSERVERLICENSETERMS /ACTION=Install /FEATURES=SQLEngine /INSTANCENAME=SQLEXPRESS /SECURITYMODE=SQL /SAPWD=<generated, kept in the entry's directory, never logged> /TCPENABLED=1 /SQLSYSADMINACCOUNTS=<runner account>`), sets the instance's TCP port to 1433 and restarts it, runs the same setup SQL as the containers (test database with `ALLOW_SNAPSHOT_ISOLATION ON`, SQL login, `darkraise_admin` with the C-6 grants), and writes the entry with `roles.admin`; `native-down` stops and removes the instance. So every SQL Server behaviour row runs on Express except those `RequiresCa` skips.
3. `ci.yml`'s Windows dispatch: cache, start, the require lists (C-6), the minimum counts raised to the measured totals after the run; the `Installed server unchanged` step covers the new service.
4. The early dispatch (spec decision 10): commit, then `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver` and `tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true`; on a red step, debug through dforge:systematic-debugging with the run's logs (`gh run view --log-failed`) and dispatch again after the fix.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_workflows tools.tests.test_data_servers -v`
Expected: PASS; the dispatch green with `Authenticating.Integrated_login` passed in both the `data` and `data-aot` suites (`tools/ci-wait.sh` and the job summary)

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing
git add .github/workflows/ci.yml tools/data tools/tests tests/Darkraise.Data.Testing
git commit -m "ci(data): run SQL Server Express on Windows"
```

### Task 13: Values, collations and unsupported types

**Files:**
- Modify: `src/Darkraise/Data/Drivers/SqlServer/Types/Codecs.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/Types/Collations.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerParameterWriter.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerRowReader.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/CodecTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Values.cs`

**Interfaces:**
- Consumes: Task 8's parameter writer and reader, C-3's `ColumnMetadata`
- Produces: every `ScalarKind` of spec §3.6

**Items:** 1

**Depends on:** Task 8

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `CodecTests::Decimal_reads` (S31, unit): `decimal(38, 30)` holding `1.5` reads as `1.5m` (trailing zeros past scale 28 dropped); a value needing scale 29 with a non-zero digit there, and `decimal(38, 0)` above `decimal.MaxValue`, throw `InvalidCastException` naming the column; never rounded.
- `CodecTests::Collation_code_pages` (S19, unit): a collation with sort id 0x52 (CP437) decodes `varchar` bytes as code page 437; LCID 1041 with sort id 0 as 932; an unknown code page and bytes invalid in 932 each throw `InvalidCastException` naming the column and the collation; `Encoding.GetEncodings()` is unchanged after decoding (no provider registered).
- `CodecTests::Parameter_checks` (A14 parameter half, unit): a `DateTimeKind.Local` `DateTime` throws `ArgumentException` naming the kind, a `TimeSpan` of one day throws, an array throws `NotSupportedException` naming table-valued parameters — each before any write (write hook empty).
- `Values.Round_trips` (A13, integration): each kind of spec §3.6 and NULL for each round-trips through a parameter and a column of its declared type, read back by a parameterless and by a parameterized command; each "getter reads" type reads through its getter; `AddNull()` writes NULL into `int`, `datetime2`, `uniqueidentifier` and `nvarchar` columns.
- `Values.Rejections` (A14, integration): a getter whose kind does not read the column's type and a typed getter on NULL throw `InvalidCastException` naming the column and the server type; `AddNull()` into a `varbinary` column fails with `DatabaseServerException` `ErrorNumber` 257.
- `Values.Large_and_collated` (A15, integration): 10 MiB `nvarchar(max)` and `varbinary(max)` round-trip whole; `varchar` columns under `Latin1_General_100_CI_AS_SC_UTF8`, `Latin1_General_CI_AS`, `SQL_Latin1_General_CP437_CI_AS` and `Japanese_CI_AS` read back equal to what was written; on 2025, a `json` column reads through `GetString`.
- `Values.Unsupported_types_skipped` (A45, integration): a row of `int`, `xml`, `sql_variant`, `geography` and `text` reads the `int`; every getter on the others throws `InvalidCastException` naming the column and the server type; the connection runs `SELECT 1` next.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CodecTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `Codecs.cs`: every row of spec §3.6's table, read and write; `PLP` reassembly up to `MaxFieldBytes`; `uniqueidentifier` as `new Guid(bytes)`; date and time scales; `money`/`smallmoney`.
2. `Collations.cs` adapted (origin header) from SqlClient's LCID and sort-id table: code page from the sort id when not 0, else the LCID; UTF-8 collations as UTF-8; `CodePagesEncodingProvider.Instance.GetEncoding(int)` with an exception fallback, never `RegisterProvider`.
3. Parameter writer: every kind's declaration (`decimal(29, s)`, `nvarchar(4000)`/`(max)`, `varbinary(8000)`/`(max)`, …), `AddNull()` as `nvarchar(4000)`, the `TimeSpan` and `DateTimeKind` checks, arrays `NotSupportedException`.
4. Reader: unsupported types skipped (Task 5's framing), their getters throwing.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CodecTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_values tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing THIRD-PARTY-NOTICES.md
git commit -m "feat(data): add SQL Server value codecs"
```

### Task 14: Server errors, redaction and logging

**Files:**
- Modify: `src/Darkraise/Data/Drivers/SqlServer/ServerErrors.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/DriverLog.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ServerErrorTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Errors.cs`

**Interfaces:**
- Consumes: C-10 (first form, Task 6)
- Produces: C-10 (full form)

**Items:** 1

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ServerErrorTests::SqlState_table` (A11, unit): 2627, 2601, 547, 515 → `23000`; 1205, 3960 → `40001`; 2628, 8152 → `22001`; 8115 → `22003`; 245 → `22018`; 8134 → `22012`; 50000 → `HY000`; class 20 → `Severity` `FATAL`, class 16 → `ERROR`.
- `ServerErrorTests::Redaction` (A12, unit): with `IncludeErrorDetail=false`, a 2627 whose text holds `(42)` has `MessageText` null and an `Exception.Message` holding the number, class, state, SQLSTATE, line and procedure and not `42`; 208, 207, 2714, 3701, 4902, 1913, 547 and 515 carry their text; 102 and 245 do not; with `IncludeErrorDetail=true` 2627 carries its text.
- `ServerErrorTests::Transience` (unit): 1205, 3960 and 1222 set `IsTransient`; at login 17142 and 18401 set it and 18456 and 4060 do not; a socket-level connect failure (scripted server closed) sets it; class 20 after the write sets `OutcomeUnknown`.
- `ServerErrorTests::First_error_wins` (A11, scripted): `ERROR` 2627 then 3621 raises 2627.
- `ServerErrorTests::Info_dropped` (spec §3.3, scripted): an `INFO` (`PRINT`) is not an error and is logged at debug only with `IncludeErrorDetail=true`.
- `ServerErrorTests::No_secrets_logged` (A6, unit): connecting with a wrong password, parsing a bad string, executing and failing a parameterized command with value `v@lue-9` and password `s3cr3t-Pw` produce no log line, message or `ToString` holding either, unless `Log Parameters=true` (value in the log) or `Include Error Detail=true` (server text).
- `Errors.Duplicate_key` (A11, A12, integration): a real duplicate insert raises 2627, `23000`, no key value in the message under the default.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ServerErrorTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `ServerErrors` full form (C-10): spec §3.3's table, allowlist (with the plan's additions checked against `sys.messages` of 2022 and 2025 and listed in the file), message composition, `IsTransient` and `OutcomeUnknown` rules, and `afterCountedStatement` (C-10; Task 17 passes it); the lost-state outcomes are raised by Task 15's transaction code, not here.
2. `DriverLog`: connection, TLS, authentication and eviction logging through `ISimpleLogger` with `LogText`, never a credential or token.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ServerErrorTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_errors tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): map and redact SQL Server errors"
```

### Task 15: Transactions and lost states

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerTransaction.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/TransactionState.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/TransactionTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Transactions.cs`

**Interfaces:**
- Consumes: Task 8's execute path, Task 9's findings, C-10
- Produces: the begin, commit and rollback requests, the descriptor tracking and the lost states that Tasks 16 to 19 use

**Items:** 1

**Depends on:** Task 9, Task 14

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `TransactionTests::Request_order` (unit, write hook): the begin request is `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON` (no `SET TRANSACTION` for `Unspecified`); the commit request is `SET IMPLICIT_TRANSACTIONS OFF; SET TRANSACTION ISOLATION LEVEL READ COMMITTED; COMMIT TRANSACTION`, the rollback `SET IMPLICIT_TRANSACTIONS OFF; SET TRANSACTION ISOLATION LEVEL READ COMMITTED; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION` (the restore only when a level was set); every later request carries the begin `ENVCHANGE`'s descriptor in `ALL_HEADERS`.
- `TransactionTests::Interrupted_end_and_begin` (A44, scripted): an end request answered without its last `DONE` (a timeout mid-response) is followed by one rollback request; if the descriptor stays not 0 the connection is broken; a begin request ended by an `ERROR` or `DONE_ATTN` before its last statement is followed by one rollback request; a commit response carrying the commit `ENVCHANGE` while the timeout fires returns normally.
- `TransactionTests::Lost_states` (S6, S25, scripted): an unasked rollback `ENVCHANGE` marks rolled back by the server (next command `InvalidOperationException` naming the state and index; `CommitAsync` `DatabaseException`, `OutcomeUnknown` false); an unasked commit `ENVCHANGE` marks committed by the caller (`CommitAsync` `OutcomeUnknown` true, `IsTransient` false); `ENVCHANGE` 17 marks ended by the server (`OutcomeUnknown` true); types 11, 12, 15 and 16 break the connection naming the type; each lost state sets `IsLost`.
- `TransactionTests::Begin_refusals` (S8, unit): `Chaos` throws `NotSupportedException`, and with the tracked descriptor not 0 `BeginTransactionAsync` throws `InvalidOperationException`, each before any write.
- `Transactions.Isolation_levels` (A20, integration): each supported level's transaction shows that level in `sys.dm_exec_sessions` for the session (`Snapshot` on the snapshot database); after it ends and on the next rent the level is `READ COMMITTED`.
- `Transactions.Caller_commit_and_nesting` (A19, integration): a raw `COMMIT` inside a driver transaction makes the next command throw `InvalidOperationException` naming the statement index and `CommitAsync` throw with `OutcomeUnknown` true and `IsTransient` false; a raw `BEGIN TRANSACTION` leaving `@@TRANCOUNT` at 2 makes `CommitAsync` throw saying nothing was committed, and no row is committed; with a raw transaction open `BeginTransactionAsync` throws before any I/O.
- `Transactions.Deadlock_and_snapshot_conflict` (A11 rest, A18 transaction half, integration): a real deadlock victim's next command throws naming rolled back by the server, its `CommitAsync` has `OutcomeUnknown` false, the 1205 `IsTransient`, and no row is committed; a `Snapshot` update conflict raises 3960 with `40001` and `IsTransient`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TransactionTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `TransactionState`: descriptor tracking from `ENVCHANGE` 8, 9, 10 and 17; the lost states and their outcomes (spec §3.4 Lost); unknown distributed types break.
2. `SqlServerTransaction`: begin, commit and rollback requests in spec §3.4's order; the follow-up rollback and break rules; the commit-raced rule; `IsLost`; dispose sends the rollback request.
3. `SqlServerConnection.BeginTransactionAsync` with the refusals.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.TransactionTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_transactions tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): add SQL Server transactions"
```

### Task 16: Batches and the wrap

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/SqlServerBatch.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/BatchWrap.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerRowReader.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/BatchTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Batches.cs`

**Interfaces:**
- Consumes: Task 15's transaction requests and states, Task 8's request writer and result rule
- Produces: `SqlServerBatch` and `BatchWrap` (reused by Task 17's scripts)

**Items:** 1

**Depends on:** Task 15

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `BatchTests::Request_counts` (A16, write hook): three parameterized `INSERT`s are one type-0x03 message whose calls are separated by `0xFF` inside an explicit transaction, and three messages (begin, batch, commit) outside one; a one-statement batch outside a transaction is one message.
- `BatchTests::Wrap_lost_states` (S8, scripted): a batch during which the server rolled back throws the causing error after the rollback request; one during which a caller's statement committed sends the rollback request and throws `DatabaseException` naming the statement index with `OutcomeUnknown` true and `IsTransient` false; with a raw transaction open (descriptor not 0) a batch is one message with no wrap.
- `BatchTests::Reader_wrap_failure` (S20, scripted): under `ExecuteReaderAsync`, a failed wrap commit surfaces from the `NextResultAsync` that reads the last result's end as `DatabaseException`, `OutcomeUnknown` false, after a rollback request; when every result had been read, from `DisposeAsync`.
- `Batches.Duplicate_key` (A17, integration): outside a transaction, a three-insert batch whose second hits a duplicate key commits no row and throws with `StatementIndex` 1; inside an explicit transaction the third row is present until the caller rolls back.
- `Batches.Deadlock_outside_transaction` (A18 batch half, integration): a batch whose statement is a real deadlock victim commits no row of the batch.
- `Batches.Results` (A42 batch part, integration): `SAVE TRANSACTION s`, an `UPDATE` matching two rows and a `SELECT` give three results, the first two `FieldCount` 0 with the `SAVE TRANSACTION`'s `RecordsAffected` equal to Task 9's recorded value and the `UPDATE`'s 2, the third its rows; the `INSERT … OUTPUT … INTO @t; SELECT` entry gives one result with `RecordsAffected` 1.
- `Batches.Reader_disposed_early` (A47, integration): a wrapped two-statement batch read through `ExecuteReaderAsync` and disposed after the first row commits both when neither failed, and rolls both back, `DisposeAsync` throwing nothing, when the second failed.
- `Batches.User_options` (A23, integration, `admin` role, restored in `finally`): with `user options` 2 opening fails naming `user options`; with 512 it fails naming `NOCOUNT`; with 16384 (`XACT_ABORT`) `Batches.Duplicate_key`'s and `Batches.Deadlock_outside_transaction`'s outcomes hold.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.BatchTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `SqlServerBatch`: one RPC message of `sp_executesql` calls separated by `0xFF` (never `0x80` or `0xFE`); the response read to its end before an error surfaces; `StatementIndex` from the first failing call's `DONEPROC` position.
2. `BatchWrap`: the wrap only while the descriptor is 0; begin, batch, commit or rollback; the lost-state outcomes; under a reader the closing request at the last result's end or at `DisposeAsync`, an early dispose draining under the idle rule's bounds (Task 19 supplies the bounds' values; here the drain reads to the end).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.BatchTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_batches tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): add SQL Server batches and the wrap"
```

### Task 17: Scripts and multi-statement commands

**Files:**
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerCommand.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/ScriptTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Scripts.cs`

**Interfaces:**
- Consumes: Task 16's `BatchWrap`, C-10
- Produces: `ExecuteScriptAsync` (spec decision 9) and the multi-statement outcome rule

**Items:** 1

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ScriptTests::Script_wrap` (A49, write hook): outside a transaction `ExecuteScriptAsync` is three messages (begin, a type-0x01 script, commit or rollback) whatever its statement count; inside one it is one message; it returns the sum of its counts, a count-less statement adding 0.
- `ScriptTests::Multi_statement_outcome` (S9, A43 second half, scripted): outside a transaction a lone command whose response has `DONE(count 1, INSERT)` then `ERROR 1205` throws with `OutcomeUnknown` true and `IsTransient` false; with no counted statement before the error the 1205 keeps `IsTransient` true.
- `Scripts.All_or_nothing` (A49, integration): a three-statement script whose second hits a duplicate key commits no row and throws 2627; a script holding `CREATE DATABASE x` fails with `ErrorNumber` 226.
- `Scripts.Scopes` (A40, integration): a parameterized `CREATE TABLE #t` is gone in the next command; a parameterized `BEGIN TRANSACTION` fails with 266 as a `DatabaseServerException`; a parameterless `CREATE TABLE #t` is visible to the next parameterless command.
- `Scripts.Parameter_limit` (A39, integration): 2,099 caller parameters throw `ArgumentException` naming the limit before any I/O, 2,098 execute.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ScriptTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `SqlServerConnection.ExecuteScriptAsync`: a SQL batch at session scope, through `BatchWrap` while the descriptor is 0 (spec §3.4 Scripts).
2. The command's outcome rule: outside a transaction, an error after another statement finished with a count is raised through `ServerErrors.ToException(…, afterCountedStatement: true)` (C-10).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.ScriptTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_scripts tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): run SQL Server scripts in the wrap"
```

### Task 18: Timeout and cancellation

**Files:**
- Create: `src/Darkraise/Data/Drivers/SqlServer/Attention.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/Protocol/TdsPacketWriter.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/CancellationTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Cancelling.cs`

**Interfaces:**
- Consumes: Tasks 15 and 16's states and wrap, Task 9's `IGNORE` finding
- Produces: the timeout, cancellation and write-bound rules Task 19's idle rule reuses

**Items:** 1

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `CancellationTests::Attention_acknowledged` (scripted): a timeout sends a type-0x06 message and, on a `DONE` with `Attention`, throws `DatabaseTimeoutException` with `IsTransient` and `OutcomeUnknown` false; a token throws `OperationCanceledException`; the connection runs the next command.
- `CancellationTests::No_acknowledgement` (A25 second half): no `DONE_ATTN` within `Cancellation Timeout` breaks the connection, the timeout carrying `OutcomeUnknown` true and a token's exception a `DatabaseConnectionException` inner with `OutcomeUnknown` true.
- `CancellationTests::Finished_statement_before_attention` (A43 first half): a response holding `DONE(count 1, INSERT)` then `DONE_ATTN`, outside a transaction, throws `DatabaseTimeoutException` with `OutcomeUnknown` true; the same inside the wrap throws with `OutcomeUnknown` false and the wrap rolls back.
- `CancellationTests::Cancel_during_write` (A25 third half): a cancel while a multi-packet request is being written ends the message with `EndOfMessage|Ignore` before the `ATTENTION` (C-14) — or, if Task 9 ruled the `IGNORE` answer unpinnable, breaks the connection (the test asserts the ruled branch).
- `CancellationTests::Write_bound` (A46): against a scripted server with `NeverRead` and small socket buffers, a request larger than the buffers fails with `DatabaseTimeoutException` at the command timeout and the connection is closed.
- `CancellationTests::Broken_socket` (A38): a socket broken after the request was written yields `DatabaseConnectionException` with `OutcomeUnknown` true and `IsTransient` false; broken before the write completed, `IsTransient` true.
- `CancellationTests::Interrupted_transaction` (A24 transaction half, scripted): an acknowledged attention inside an explicit transaction marks it interrupted; the next command throws `InvalidOperationException`, `CommitAsync` throws `DatabaseException` saying a timeout or cancellation interrupted it.
- `Cancelling.Waitfor` (A24, integration): `WAITFOR DELAY '00:00:10'` with a 1-second timeout throws `DatabaseTimeoutException` within 5 seconds, with a cancelled token `OperationCanceledException`; the connection runs `SELECT 1` next.
- `Cancelling.Batch_timeout` (A25 first half, integration): a batch whose first call waits 4 seconds and whose next two insert rows, with a 2-second timeout, throws `DatabaseTimeoutException` and neither row exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CancellationTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `Attention`: send `ATTENTION` on the same connection for the request in flight only; read and discard to `DONE_ATTN` within `Cancellation Timeout`; the outcome rules of spec §3.4 from the tokens before it.
2. Every write bounded by the command's deadline and token; an abandoned write breaks the connection unless the `IGNORE` rule (as Task 9 ruled) applies; `TdsPacketWriter` ends a message with `Ignore`.
3. A command ends only after its timer and token registration are disposed.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.CancellationTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_cancelling tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): cancel SQL Server requests"
```

### Task 19: Pool driver, reset and the idle rule

**Files:**
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerPoolDriver.cs`
- Create: `src/Darkraise/Data/Drivers/SqlServer/SessionReset.cs`
- Modify: `src/Darkraise/Data/Drivers/SqlServer/SqlServerConnection.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/PoolDriverTests.cs`
- Test: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Pooling.cs`

**Interfaces:**
- Consumes: Tasks 15, 16 and 18 (rollback request, drain, attention), the pool (`Drivers/Pooling`, unchanged)
- Produces: `SqlServerPoolDriver` (open, reset, test, close), `IsBroken` with the lifetime reason

**Items:** 1

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `PoolDriverTests::Reset_bit` (A22, write hook): the first request after a rent of a used connection carries 0x08 on its first packet and no extra message; an unused connection's first request does not; a scripted response without `ENVCHANGE` 18 before the request's own first token breaks the connection and fails the command with `DatabaseConnectionException`, `OutcomeUnknown` true.
- `PoolDriverTests::Idle_rule` (A26, scripted): each case — a cancellation and a timeout in the middle of a result, a disposal with an unread reader, a disposal inside a transaction, a reader disposed early followed by a command on the same connection inside a transaction, and a caller's raw `BEGIN TRANSACTION` left open at return — with an unread result under and over `MaxDrainBytes`, ends with the connection idle and reusable (the next command sees only its own results) or closed; an open transaction is rolled back at return.
- `PoolDriverTests::Lifetime` (S28, A28 part): with `Connection Lifetime` 1 s and a `ManualTimeProvider : TimeProvider` (written in the test file; no package) in `TimeForTest` (C-2) advanced past it, `IsBroken` reports `connection lifetime` for an older connection, which closes at return and is not handed out at rent.
- `PoolDriverTests::Readable_while_idle`: a connection readable while idle (end of stream, or an unsolicited token) is discarded at rent with its reason logged.
- `Pooling.Session_restored` (A21, integration): a parameterless command creating `#t` and `SET LANGUAGE French`, then a second parameterless command on the same connection, sees both; after return and re-rent, `#t` is gone, and the language, database, `@@OPTIONS` and isolation level are the login's, and a session `sp_getapplock` is free.
- `Pooling.Idle_holds_session_lock` (A48, integration): an idle pooled connection whose session took a session-owned `sp_getapplock` holds it (a second session's `sp_getapplock` with timeout 0 fails) until the connection's next use, after which it is free.
- `Pooling.Stress` (A27, integration): sixteen tasks renting and returning from a pool of maximum 4 for 2,000 operations end correct, never above 4 open, the pool idle, and the four `db.client.connection.*` counters at zero used, zero pending and at most 4 idle.
- `Pooling.Wait_timeout_and_pruning` (A28, integration): a rent waiting past the timeout throws `DatabaseTimeoutException` naming host, database, maximum size, in use and waiters; idle connections past the idle lifetime close down to the minimum.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.PoolDriverTests" --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `SqlServerPoolDriver`: open (Task 6's connect), reset (`SessionReset` marks the next request to carry 0x08 for a used connection; the acknowledgement check), test (`Socket.Poll`), close; `IsBroken` for any break and for the lifetime; pool name `host:port/database` and the PostgreSQL counters.
2. The idle rule at return (spec §3.5): drain up to `MaxDrainBytes` and `Cancellation Timeout`, then `ATTENTION`, else break; roll back an open driver or raw transaction with the rollback request; close on a failed rollback.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.PoolDriverTests" --timeout 900 && python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_pooling tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/SqlServer tests/Darkraise.Tests/Data/Drivers/SqlServer tests/Darkraise.Data.Testing
git commit -m "feat(data): pool and reset SQL Server connections"
```

### Task 20: Fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerTokensTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerValuesTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerConnectionStringTarget.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Test: `tests/Darkraise.Tests/Data/Drivers/SqlServer/FuzzSeedTests.cs`

**Interfaces:**
- Consumes: the token reader, codecs and parser (Tasks 3, 5, 13)
- Produces: C-8

**Items:** 1

**Depends on:** Task 19

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `FuzzSeedTests::Seeds_run_clean` (A29, unit): each of the three targets runs its committed seeds (at least one per token type of spec §3.7's list, including the framed-but-unread type layouts, for the tokens target; one per codec and collation for the values target; one per keyword for the connstring target) with no exception other than a `DatabaseException` subclass (and `InvalidCastException` for the values target only), no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the target's cap; fails today because the targets do not exist.
- `FuzzSeedTests::Registered`: `FuzzTargets.All` lists the three ids and `register.json` holds the three `fuzz.data-sqlserver-<name>` assets.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.FuzzSeedTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. The three targets (C-8), each driving the asynchronous reader over an in-memory stream as the MySQL targets do; seeds from Tasks 4, 5 and 13's vectors and captured server answers.
2. Register them in `FuzzTargets.All` and `register.json`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Drivers.SqlServer.FuzzSeedTests|FullyQualifiedName~Fuzz" --timeout 1200`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Data/Drivers/SqlServer
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/Darkraise.Tests/Data/Drivers/SqlServer tests/assets/verification/register.json
git commit -m "test(data): add SQL Server fuzz targets"
```

### Task 21: One provider of three and the Linux CI steps

**Files:**
- Modify: `tools/data/map_check.py`
- Modify: `tools/tests/test_map_check.py`
- Modify: `tools/tests/test_workflows.py`
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/publish.yml`

**Interfaces:**
- Consumes: C-7, the behaviour suite with its SQL Server rows
- Produces: the third single-driver publish and the CI servers

**Items:** 6

**Depends on:** Task 20

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_map_check.py::MapCheckTests::test_three_drivers` (unit, over fixture maps): `map_check.py` fails unless the default map holds `PostgresSource`, `MySqlSource` and `SqlServerSource`; a `sqlserver` map holding any `Darkraise.Data.Drivers.Postgres` or `.MySql` symbol (or `Darkraise.Data.Providers.Postgres`/`.MySql`) fails naming it; a `postgres` or `mysql` map holding `Darkraise.Data.Drivers.SqlServer` fails; the default binary must be larger than each single-driver one; fails today because only two drivers are known.
- `tools/tests/test_workflows.py::LinuxDataTests::test_sqlserver_steps` (unit): the Linux job publishes `-p:DataDrivers=sqlserver` before the servers start, `Data driver selection` passes all three maps, `servers.py up` names `sqlserver-2025`, and both `DARKRAISE_DATA_REQUIRE` values read `postgres-14,postgres-18,mysql-8.4,mysql-9.7,sqlserver-2022,sqlserver-2025`; `publish.yml` matches; fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_map_check tools.tests.test_workflows -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `map_check.py`: the three-driver rule (spec §3.9, A34).
2. Workflows: the third publish, `sqlserver-2025` in the data steps, the require lists, `--minimum-expected-tests` raised to the measured `Category=Database` total with both SQL Server containers announced (measured locally: `DARKRAISE_DATA_SERVERS` naming all six Linux servers, recorded in the task notes).
3. Run the xUnit host and then the NativeAOT app against the same local servers, as CI does (A41), and compare their total and skipped counts with `tools/ci-summary.py --same-counts` (A33 Linux half).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools.tests.test_map_check tools.tests.test_workflows -v`
Expected: PASS; both local runs green with equal counts

- [ ] **Step 5: Commit**

```bash
git add tools/data/map_check.py tools/tests .github/workflows
git commit -m "ci(data): select one of three data drivers"
```

### Task 22: Documentation, registers and end-of-epic verification

**Files:**
- Modify: `src/Darkraise/Data/README.md`
- Modify: `CLAUDE.md`
- Create: `tests/Darkraise.Data.Testing/Behaviour/SqlServer/Readme.cs`
- Modify: `docs/dforge/registers/2026-12-12-data-sqlserver-driver.md`
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md`

**Interfaces:**
- Consumes: every earlier task
- Produces: the README section, the register states, the end-of-epic CI and fuzz evidence

**Items:** 1, 5, 6, 7

**Depends on:** Task 21

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `Readme.Sample_matches` (A36, integration and gate 8): the test body between `// README:sqlserver-driver` and `// README:end` equals the sample in the README's SQL Server driver section, and runs against both servers; fails today because the section does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_readme tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 900; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: FAIL — the filter's "matches no behaviour test" row (servers are announced, so the filter applies)

- [ ] **Step 3: Implement**

1. README §SQL Server driver: the sample; encryption modes and validation (and that SqlClient's `Encrypt=Optional` does not validate); keywords with the driver's own marked; scope (parameterless at session scope, parameterized and batch statements in `sp_executesql`'s scope, 266); multi-statement commands not atomic outside a transaction; batches and the wrap, scripts and 226; transactions, isolation, the lost states; declarations follow the kind and the `CAST` cure; `AddNull()` and 257; collations; the reset's effects, what it keeps, and that an idle connection keeps session locks and `#temp` tables until its next use; read the server's log for 18456; integrated authentication on Linux (`libgssapi_krb5`, `gss-ntlmssp`) and that Kerberos against a domain is untested; 2016 and 2019 allowed and untested; revocation not checked.
2. `CLAUDE.md`: the `Drivers.SqlServer` namespace, the CI paragraph (sqlserver-2025, the third single-driver publish, SQL Server Express on the Windows dispatch), suite counts. Architecture §3.13's note, the benchmark-rows register row 10 note, data-ci-services row 4 and data-aot-test-app row 5 notes for the SQL Server half.
3. The guards (A32): `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Guards"` and `tools/warnings.sh core src/Darkraise/Data/Drivers/SqlServer` showing no added warning.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up sqlserver-2022 sqlserver-2025 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Sqlserver_readme tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests|FullyQualifiedName~Readme" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Data.Testing
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/registers
git commit -m "docs(data): document the SQL Server driver"
```

- [ ] **Step 6: Push, dispatch and record**

In this order, each dispatch on the pushed HEAD (`tools/ci-dispatch.sh` refuses an unpushed one):

1. `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver`.
2. The fuzz campaigns: one dispatch per target, `tools/ci-dispatch.sh fuzz=data-sqlserver-<name> fuzz_minutes=60` for `tokens`, `values` and `connstring`; merge each with `tools/fuzz/run.py take` and run `python3 tools/gates/fuzz_floor.py` (green: a clean hour per target on the current `codeHash`).
3. The bench dispatch (A37): `tools/ci-dispatch.sh bench=true bench_rows='data.sqlserver.driver.*'`; record each row's ratio and allocations from artifact `bench-report` (a ratio above 1.2x is recorded, not failed).
4. The Windows dispatch (A8, A33 Windows half): `tools/ci-dispatch.sh --expect-step "Start SQL Server Express" --expect-step "Data runs agree" windows=true`.
5. Register rows 1 to 7 to `done` or `verify` with their acceptance evidence (`scripts/register set`); commit the fuzz records and the register (`git add -f docs/dforge/registers tests/assets/verification`, `git commit -m "docs(registers): record SQL Server epic evidence"`), neither of which changes the fuzzed code's `codeHash`.
6. `ALLOW_PUSH=1 git push origin feat/data-sqlserver-driver`: this push's run is the epic's gate run; `tools/ci-wait.sh` until every job is green.

Expected: the fuzz floor, bench, Windows and gate runs all green.
