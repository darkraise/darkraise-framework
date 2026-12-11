# MySQL Driver Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `Darkraise.Data.Drivers.MySql`, a BCL-only, NativeAOT-clean asynchronous MySQL 8.4 and 9.7 client under the driver contract, with its pool reset, fuzz targets, behaviour tests, benchmark runners and CI servers.

**Architecture:** The driver lives in `src/Darkraise/Data/Drivers/MySql` (`Protocol/`, `Authentication/`, `ConnectionStrings/`, `Types/`, and the connection, command, batch, reader, transaction, cancellation and pool driver); two PostgreSQL pieces (certificate validation, the bounded send) are first extracted into `Drivers`. Every caller statement the server accepts is prepared and read through the binary protocol; `COM_QUERY` carries only the driver's own statements, scripts and statements the server refuses to prepare. Tests without a server run against scripted streams and a loopback scripted server; behaviour tests in `Darkraise.Data.Testing` run against MySQL 8.4 and 9.7 under the JIT and NativeAOT.

**Tech Stack:** .NET 10 BCL (`Socket`, `NetworkStream`, `SslStream`, `System.Security.Cryptography` (SHA-1, SHA-256, RSA-OAEP), `System.Diagnostics.Metrics`), xUnit v3 on Microsoft Testing Platform, Python 3 tools, Docker Compose, OpenSSL, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-12-09-data-mysql-driver-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 (Task 16), with risk-3 tasks (credentials, TLS, untrusted input, transactions, concurrency)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash (dispatch only), macOS (dispatch only) — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-09 — dforge:judge-opus — executability 15 / coherence 15 / coverage 17 / assumptions 16 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL; the MySQL driver references only `Darkraise.Data.Drivers`, `Darkraise.Logging` and the BCL, and nothing in `Darkraise.Data.Drivers.Postgres` (guard G5, architecture §3.10, spec §3.1).
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`). Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`), no reflection invoke (G3), no `UnconditionalSuppressMessage` (G4) in the driver; `Darkraise.csproj` gains no `NoWarn`.
- R5: the password and parameter values never reach a log line, an exception message or `ToString` unless `Log Parameters=true` (logs) or `Include Error Detail=true` (server error text); the password is sent as UTF-8 and never logged.
- R4: every length, count and key size read from the server is checked against `DatabaseLimits` (or the fixed 16,384-bit RSA modulus bound) before the allocation or work it sizes; malformed input fails only with a `DatabaseException` subclass (plus §3.6's `InvalidCastException` for a well-formed value the CLR type cannot hold).
- Supported servers: MySQL 8.4 and 9.7 (tested); other 8.x and later allowed and untested; a version below 8 or a `MariaDB` version string is refused at connect.
- An adapted MySqlConnector file opens with the three-line header `// Origin: https://github.com/mysql-net/MySqlConnector/blob/<tag>/<path>`, `// Version: MySqlConnector <version>, adapted for Darkraise.Data.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, `<tag>` being the release tag current when Task 4 runs (C-12). Only the scrambles, the RSA exchange, the keyword and alias table and the error-number-to-symbol table are adapted; packet layouts, codecs and the reset are written from the MySQL protocol documentation.
- No test file adapts MySqlConnector; codec and packet vectors come from the MySQL protocol documentation and captured server answers.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout (`tools/test.sh` caps itself); a raw `dotnet` build in this linked worktree takes `--disable-build-servers` instead of a `dotnet build-server shutdown`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Server tests need the containers: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json"` once (add `postgres-18` when a task touches PostgreSQL), then `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json"`; stop them with `python3 tools/data/servers.py down --out "$SCRATCH/servers.json"` before the task ends. `$SCRATCH` is a directory on the root disk, made once per session with `export SCRATCH=$(mktemp -d -p /var/tmp)` (not `/tmp`, a small shared tmpfs).
- A test that changes a server global (`init_connect`, `autocommit`, `activate_all_roles_on_login`, the character sets) or runs `FLUSH PRIVILEGES` uses the `admin` login and restores the value in `finally`. No group is needed: both hosts run behaviour rows one after another (`BehaviourSuiteTests` is one theory in the `DataServers` collection; `SuiteHost` runs a sequential `foreach`).
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 24 pushes `feat/data-mysql-driver` (spec §5.3 exception).
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C-1 Contract amendments** (`Darkraise.Data.Drivers`, spec §3.1): `DatabaseServerException.ErrorNumber` (`int?`, null for PostgreSQL); `RowReader.LastInsertId` (`long`, abstract on `RowReader`; PostgreSQL returns 0; MySQL the current statement's OK-packet value, 0 before the statement's result is read to its end, `InvalidCastException` naming `LastInsertId` above `long.MaxValue`). Documentation of `DatabaseBatch`, `DatabaseConnection.CreateBatch`, `DatabaseServerException.MessageText` and `DatabaseException.IsTransient` as spec §3.1 words them. `MySqlSource`'s default `DatabaseLimits` sets `MaxColumns = 4096`.

**C-2 Shared extraction** (`Darkraise.Data.Drivers`, internal, spec §3.1): `CertificateValidation` (static: `LoadRoots(string? pemPath)` returning the trust roots, `Validate(X509Certificate2 certificate, X509Chain chain, SslPolicyErrors errors, bool checkHostName, X509Certificate2Collection? roots, out SslPolicyErrors remaining)`) and `BoundedSend` (the write pump's bounded send over an `IPipelineReadAhead` abstraction whose `ReadAheadAsync` consumes answers while a large write is flushed; implemented by a struct per driver, so no interface dispatch or allocation per send). PostgreSQL keeps `TlsNegotiation`, its `SSLRequest`, `PostgresSslMode` and its `ReadyForQuery` count.

**C-3 Public types** (`Darkraise.Data.Drivers.MySql`): `MySqlSource : DatabaseSource` (`MySqlSource(MySqlSourceOptions options)`, `MySqlSource(string connectionString)`); `MySqlSourceOptions` with `Server`, `Port` (3306), `Database`, `UserId`, `Password`, `SslMode` (`MySqlSslMode.Required`), `SslCa` (PEM path), `TrustServerCertificate`, `ConnectTimeout` (15 s), `DefaultCommandTimeout` (30 s), `CancellationTimeout` (2 s), `ApplicationName`, `Pooling` (true), `MinimumPoolSize` (0), `MaximumPoolSize` (100), `ConnectionIdleTimeout` (180 s), `ConnectionPruningInterval` (10 s), `ConnectionReset` (true), `AllowPublicKeyRetrieval` (false), `ServerRsaPublicKeyFile`, `GuidFormat` (`MySqlGuidFormat.Char36`), `UseAffectedRows` (false), `MaxAutoPrepare` (64), `IncludeErrorDetail` (false), `LogParameters` (false), `Limits`, `static MySqlSourceOptions Parse(string connectionString)`, `ToString()` printing `Password=***`; `enum MySqlSslMode { None, Preferred, Required, VerifyCA, VerifyFull }`; `enum MySqlGuidFormat { Char36, Binary16 }`. Internal seams on the options: `Action<ReadOnlyMemory<byte>>? WriteObserver` (every socket write, as `PostgresSourceOptions.WriteObserver`), `Func<ValueTask>? BeforeKillForTest` (holds a `KILL QUERY`), `bool ForceTextProtocolForTest`, `bool PrependCleanResetForTest` (Task 11's measurement: every command's write is led by the clean reset's four statements as pipelined `COM_QUERY` packets whose OK answers are read and ignored; Task 21 deletes it once the real reset exists).

**C-4 Packets** (`Darkraise.Data.Drivers.MySql.Protocol`, internal): `PacketReader` (asynchronous, over the connection's read buffer: logical packets with 16 MiB − 1 continuation, sequence-id check, length-encoded integers and strings), `PacketWriter`, `OkPacket` (`AffectedRows`, `LastInsertId` as `ulong`, `StatusFlags`, `Warnings`, session-state entries as `SessionStateEntry(byte Type, ReadOnlyMemory<byte> Data)`), `ErrPacket` (`ErrorNumber`, `SqlState`, `Message`), `ColumnDefinition`, `ServerStatus` and `CapabilityFlags` constants, and `ColumnTypes` (`Protocol/ColumnTypes.cs`: the `MYSQL_TYPE_*` column-type codes as `public const byte` fields, plus `static string Describe(byte type)`; the fuzz guard of Task 22 reflects over its constants as the PostgreSQL guard does over `TypeOids`). Limit violations throw `DatabaseProtocolException` naming the `DatabaseLimits` property, its value, the declared size and the packet kind.

**C-5 Scripted server** (`tests/Darkraise.Tests/Data/Drivers/MySql/MySqlScriptedServer.cs`): a loopback listener on 127.0.0.1 with an ephemeral port, `MySqlScriptedServer.StartAsync(Func<MySqlScriptedSession, CancellationToken, Task> script, MySqlScriptedServerOptions? options = null)`, `int Port`; `MySqlScriptedSession` has `SendHandshakeAsync(string version = "8.4.3", uint capabilities = <the five required plus CLIENT_SSL>, string plugin = "caching_sha2_password", byte[]? nonce = null)`, `ReadPacketAsync()`, `SendPacketAsync(ReadOnlyMemory<byte>)`, `SendOkAsync(ushort status = SERVER_STATUS_AUTOCOMMIT, ulong affected = 0, ulong lastInsertId = 0, IReadOnlyList<(byte, byte[])>? sessionState = null)`, `SendErrAsync(ushort code, string sqlState, string message)`, `AcceptLoginAsync()` (handshake, read the response, fast-auth OK, answer the session setup); options carry `SocketBufferSize` (A36). `MySqlScriptedStream` (in-memory stream of scripted packets) for reader and fuzz tests.

**C-6 Behaviour tests:** MySQL behaviour tests live in `tests/Darkraise.Data.Testing/Behaviour/MySql/`, namespace `Darkraise.Data.Testing.Behaviour.MySql`, each `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered in `BehaviourSuite.All` with provider `"mysql"` under `#if DATA_DRIVER_MYSQL`. **Names:** a behaviour test's name is its method name, which must be unique across every provider (`BehaviourRegistration` guards it) and is what `DARKRAISE_DATA_TESTS` matches by substring (`BehaviourRows.For`). This plan writes a MySQL test as `<Class>.<Rest>`; its method name is `Mysql_<class in snake case>_<Rest with a lower-case first letter>`, so `ResetProbe.Driver_statements_leave_no_mark` is the method `Mysql_reset_probe_driver_statements_leave_no_mark` and `DARKRAISE_DATA_TESTS=Mysql_reset_probe` selects the class. `BehaviourSuite.cs` refers to them as `Behaviour.MySql.<Class>.<Method>` with no `using` of the namespace, because `Connecting`, `Tls`, `Pooling` and `Readme` also exist for PostgreSQL. **Servers:** `MySqlServers.Options(DatabaseServer server, string? role = null, MySqlSslMode sslMode = MySqlSslMode.None)` returns `MySqlSourceOptions` for the server's default user or a named role (C-7): with `None` it sets `AllowPublicKeyRetrieval=true` (a plaintext `caching_sha2_password` login after a cache flush needs the RSA exchange); with any other mode it sets `SslCa` to the server's `Ca`. The default stays `None` after Task 12, so a test asks for TLS by passing a mode; the `sha2` role (REQUIRE SSL) is used only from Task 12 on. `MySqlServers.Admin(DatabaseServer server)` opens a connection as the `admin` role over `None`.

**C-7 Servers file and init scripts:** each MySQL entry gains `"ca"` (absolute path of the CA PEM) and `"roles"`: `"sha2"` (REQUIRE SSL), `"sha2_plain"`, `"native"` (8.4 only), `"sha2_utf8"` (password `Pässwört_1`), `"admin"` (`SYSTEM_VARIABLES_ADMIN`, `RELOAD`, `BACKUP_ADMIN` (for `LOCK INSTANCE FOR BACKUP`), `ROLE_ADMIN` if Task 10 finds it needed, never `CONNECTION_ADMIN`) and `"role_user"` (granted role `darkraise_extra` holding `SELECT` on `darkraise.*`, not set as default) → `{"user","password"}`; users `darkraise_sha2`, `darkraise_sha2_plain`, `darkraise_native`, `darkraise_sha2_utf8`, `darkraise_admin`, `darkraise_role_user`. Init scripts `tools/data/mysql/init-8.4.sql` and `tools/data/mysql/init-9.7.sql`; the test users get `SELECT` on `performance_schema.events_transactions_current`. The existing `darkraise` user stays plaintext-capable for the bench reference.

**C-8 Build switch:** MSBuild property `DataDrivers` (default `postgres,mysql`), defining `DATA_DRIVER_POSTGRES` and `DATA_DRIVER_MYSQL` for the names it contains; passed as `-p:DataDrivers=postgres` or `-p:DataDrivers=mysql`.

**C-9 Fuzz targets:** ids `data-mysql-packets`, `data-mysql-values`, `data-mysql-auth`, `data-mysql-connstring`; register assets `fuzz.data-mysql-<name>`; classes `MySqlPacketsTarget`, `MySqlValuesTarget`, `MySqlAuthTarget`, `MySqlConnectionStringTarget` in `tests/Darkraise.Imaging.Testing/Fuzzing/`, added to `FuzzTargets.All`; the values target's `Expected` admits `InvalidCastException`.

**C-10 Benchmark runners:** `tests/Darkraise.Benchmarks/Rows/MySqlDriverRows.cs`, `BenchCommand` rows `data.mysql.driver.bykey`, `.list`, `.insert` as `AsyncRowRunner`s reading the connection file `run.py` writes (as `PostgresDriverRows.Options(byte[] connectionFile)`), connecting with `SslMode=None` and `AllowPublicKeyRetrieval=true`; their `managed` keys removed from `rows.json`.

**C-11 Reset metric:** counter `darkraise.data.connection.resets` on the pool's `PoolMetrics.Meter`, created by `MySqlPoolDriver`, tags `db.client.connection.pool.name` and `kind` (`clean` or `full`).

**C-13 Server errors** (`Darkraise.Data.Drivers.MySql`, internal): `static class ServerErrors` with `DatabaseServerException ToException(ErrPacket error, MySqlSourceOptions options, int? statementIndex)` (the PostgreSQL `ServerErrors.ToException` shape). Task 7 creates it mapping `ErrorNumber`, `SqlState` and `Severity "ERROR"`, with `Message` holding the number and SQLSTATE and `MessageText` null unless `IncludeErrorDetail` (R5 holds from the start; no allowlist yet); Task 15 adds the symbol, the redaction allowlist and the transient and outcome rules behind the same signature. Every ERR a task raises goes through it.

**C-12 MySqlConnector tag:** the release tag Task 4 reads from `https://github.com/mysql-net/MySqlConnector/releases` and records in the plan's Assumptions and in `THIRD-PARTY-NOTICES.md` (§MySqlConnector, the same form as §Npgsql).

## Assumptions (evidence)

- The driver contract, the pool and the PostgreSQL driver exist; `src/Darkraise/Data/Drivers/Postgres` holds `TlsNegotiation.cs`, `WritePump.cs`, `PostgresPoolDriver.cs` and `PostgresSourceOptions.WriteObserver` (`PostgresSourceOptions.cs:98`), and `LogText.cs` is already in `Drivers` (ls, 2026-12-09).
- `tools/data/compose.yml` already has a `mysql-8.4` service (image pinned by digest, tmpfs data, `--disable-log-bin`) and `servers.py` knows the `mysql` provider (`compose.yml:85`, `servers.py:31`, 2026-12-09); no `mysql-9.7` service exists. `DARKRAISE_DATA_REQUIRE` lists `postgres-14,postgres-18,mysql-8.4,sqlserver-2022` (`portable-tests.yml:271,283`).
- `Darkraise.Data.Testing.csproj` defines `DATA_DRIVER_POSTGRES` from `DataDrivers` (default `postgres`, line 14); `DatabaseServer` has `Ca` and `Roles` (`DatabaseServer.cs:21,24`).
- The Linux job publishes `-p:DataDrivers=none` and runs `tools/data/map_check.py --default … --none …` (`portable-tests.yml:241,248`); `tools/tests/test_map_check.py` and `test_workflows.py` pin those lines.
- The core suite's last passing runs took 609 s to 1,033 s (`.dforge/suites.tsv`), above 300 s, and no gate has `Tier: task`, so the Task check is rule 4.
- The Riskiest assumption's probe needs statement execution, so it runs in Task 10, the first task after commands and the statement cache exist; Task 7 (the first server task) proves only connect and session setup. The image check (its third part) runs first, in Task 1.
- MySQL protocol facts marked [K] in the spec review (the tracker's behaviour, `COM_RESET_CONNECTION`'s effects, `SLEEP` under a kill, XA and `SERVER_STATUS_IN_TRANS`, the text protocol's `FLOAT` digits, the admin grants, the performance-schema instruments): unverified — Task 10 verifies them on 8.4 and 9.7, and a finding against the design goes up the ruling ladder before Task 11.
- The 2x speed stop: unverified — Task 11 measures `bykey` and `list` against `mysql-8.4`; above 2x the plan stops for a ruling.
- The MySqlConnector release tag: unverified — Task 4 (the first porting task) reads it (C-12).
- The local command for the driver rows: as for PostgreSQL, `python3 tools/benchmarks/run.py` with the row ids (`tests/Darkraise.Benchmarks/README.md` §Dispatching); Task 11 records the command it ran.
- Fuzz campaigns run as `ci.yml` dispatches `fuzz=<id> fuzz_minutes=<1-300>` and merge with `tools/fuzz/run.py take`; gate 4 counts only campaigns whose `codeHash` matches the final code, so they run last (Task 24).

## Task index

1. MySQL 9.7 service, TLS files and init scripts
2. Contract amendments
3. Shared TLS validation and bounded send
4. Connection strings and options
5. Packet framing and protocol messages
6. Authentication exchanges
7. Handshake and session setup
8. Commands, reader and first codecs
9. Prepared statement cache and refused statements
10. Reset probe on both servers
11. Benchmark runners and early speed check
12. TLS modes and certificate validation
13. Authentication against the servers
14. Remaining codecs, both protocols
15. Server errors, redaction and logging
16. Batches, the wrap and streamed writes
17. Scripts, multiple results and generated keys
18. Transactions and lost states
19. Timeout and cancellation
20. Pool driver and the idle rule
21. State reset
22. Fuzz targets
23. One provider of two and CI steps
24. Documentation, registers and end-of-epic verification

---

### Task 1: MySQL 9.7 service, TLS files and init scripts

**Files:**
- Modify: `tools/data/compose.yml` (the mysql-8.4 service; add mysql-9.7)
- Modify: `tools/data/servers.py`
- Create: `tools/data/mysql/init-8.4.sql`
- Create: `tools/data/mysql/init-9.7.sql`
- Modify: `docs/dforge/specs/2026-11-28-data-module-design.md`
- Modify: `docs/dforge/registers/2026-11-28-data-programme.md` (row 21 note)
- Test: `tools/tests/test_data_servers.py`
- Test: `tools/tests/test_data_ci_services_acceptance.py`

**Interfaces:**
- Consumes: none
- Produces: C-7 (servers file entries, users, init scripts); the `mysql-9.7` service

**Items:** 2

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_data_servers.py`**

- `test_data_servers.py::test_mysql_entries_announce_ca_and_roles` (unit): given a fake `docker compose` that reports `mysql-8.4` and `mysql-9.7` running, the servers file's two MySQL entries carry `"ca"` equal to the CA path written for PostgreSQL and `"roles"` with the keys `sha2`, `sha2_plain`, `sha2_utf8`, `admin`, `role_user`, plus `native` for `mysql-8.4` only; fails today because MySQL entries carry no roles.
- `test_data_servers.py::test_mysql_services_copy_tls_files_and_version_init_script` (unit): the planned `docker compose` and `docker cp` calls for `mysql-9.7` copy the server certificate and key to `/etc/darkraise/` and `init-9.7.sql` to `/docker-entrypoint-initdb.d/`; `mysql-8.4` gets `init-8.4.sql`; fails today because nothing is copied for MySQL.
- `test_data_ci_services_acceptance.py::SERVICES` gains `mysql-9.7` with its image pinned by digest, tmpfs data, the same memory limit, and both MySQL commands keep `--disable-log-bin`; `mysql-8.4`'s command carries `--mysql-native-password=ON` and `mysql-9.7`'s does not.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_data_servers tools.tests.test_data_ci_services_acceptance -v`
Expected: FAIL on the new assertions

- [ ] **Step 3: Implement**

1. `compose.yml`: a `mysql-9.7` service beside `mysql-8.4` (digest from `docker buildx imagetools inspect mysql:9.7 --format '{{json .Manifest}}'`, one refresh per commit); both commands install the copied key readable by `mysql` and start `mysqld` with `--ssl-ca`, `--ssl-cert`, `--ssl-key`, `--disable-log-bin`, and on 8.4 `--mysql-native-password=ON`.
2. `servers.py`: reuse the throwaway CA and server certificate made for PostgreSQL; copy certificate, key and the version's init script into each created MySQL container; announce `ca` and the roles of C-7.
3. Init scripts: the users, role, grants and `performance_schema` grant of C-7 (no `mysql_native_password` statement in `init-9.7.sql`).
4. Programme spec: R33 and the D4 stage exit read "MySQL 8.4 and 9.7" (spec decision 2); programme register row 21's note gains the list of spec §3.11.
5. Prove both images on the dev host (Riskiest assumption, third part): `servers.py up mysql-8.4 mysql-9.7` reaches healthy, then `mysql --ssl-mode=VERIFY_CA --ssl-ca=<ca>` logs in as `darkraise_sha2` on each, and `SELECT @@version` reads 8.4.x and 9.7.x.

- [ ] **Step 4: Run test to verify it passes**

Run, in order: `timeout 600 python3 -m unittest discover -s tools/tests -v`; `timeout 900 python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json"`; item 5's login on each server (`mysql --ssl-mode=VERIFY_CA --ssl-ca=<ca> -h 127.0.0.1 -P <port> -u darkraise_sha2 -p<password> -e 'SELECT @@version'`, the port, password and CA read from the servers file; through `docker compose exec` with the CA copied in when the host has no `mysql` client); `python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS; both services healthy; the logins print 8.4.x and 9.7.x

- [ ] **Step 5: Commit**

```bash
git add tools/data tools/tests
git add -f docs/dforge/specs/2026-11-28-data-module-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "test(data): add MySQL 9.7 and the driver test users"
```

### Task 2: Contract amendments

**Files:**
- Modify: `src/Darkraise/Data/Drivers/DatabaseServerException.cs`
- Modify: `src/Darkraise/Data/Drivers/RowReader.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseBatch.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`
- Modify: `src/Darkraise/Data/Drivers/DatabaseException.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs`
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.2)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ReaderTests.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ServerErrorTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C-1

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Extend the test `ReaderTests::Decodes_int4_int8_and_text_from_scripted_rows`**

- Added assertion: `reader.LastInsertId` is `0` after the scripted `Complete("SELECT 2")` result is read (A34 last clause); fails today because `RowReader` has no `LastInsertId`.
- `ServerErrorTests::Message_holds_codes_and_names_only_by_default` gains the assertion `redacted.ErrorNumber == null` on the exception `ServerErrors.ToException` builds from its scripted fields; fails today because the property does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `DatabaseServerException.ErrorNumber` (`int?`, constructor parameter defaulting to null); `RowReader.LastInsertId` abstract, `PostgresRowReader` returns 0.
2. Documentation per spec §3.1: `DatabaseBatch` and `CreateBatch` "as few round trips as the protocol allows" and each driver's semantics after a failed statement; `MessageText` each driver's redaction rule; the `IsTransient` sentence's MySQL exception (1205 with `innodb_rollback_on_timeout` off).
3. Architecture spec §3.2 gets the same amendments, and `MaxColumns = 4096` for MySQL with `MaxScramIterations` and `MaxArrayLength` not applying.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1500`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add src/Darkraise/Data/Drivers tests/Darkraise.Tests/Data/Drivers
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "feat(data): add ErrorNumber and LastInsertId"
```

### Task 3: Shared TLS validation and bounded send

**Files:**
- Create: `src/Darkraise/Data/Drivers/CertificateValidation.cs`
- Create: `src/Darkraise/Data/Drivers/BoundedSend.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/TlsNegotiation.cs`
- Modify: `src/Darkraise/Data/Drivers/Postgres/WritePump.cs`

**Interfaces:**
- Consumes: none
- Produces: C-2

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: No new test, because the extraction changes no behaviour: `TlsTests` catches a broken validation, and `BatchTests::Large_batches_do_not_deadlock`, `BatchTests::A_small_pipeline_with_a_large_answer_does_not_deadlock` and `BatchTests::A_server_that_never_reads_times_out` catch a broken send. The spec's "no interface call and no allocation per send" is held by the design (a generic method constrained to the struct) and checked by Step 3 item 3's before-and-after PostgreSQL row readings, not by a unit test**

- [ ] **Step 2: Run the existing tests before the change**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.Postgres" --timeout 900`
Expected: PASS (baseline)

- [ ] **Step 3: Implement**

1. Move the certificate validation and trust-root loading out of `TlsNegotiation` into `CertificateValidation` (C-2); `TlsNegotiation` keeps `SSLRequest`, its one-byte answer, the `PostgresSslMode` switch and PostgreSQL's keyword names in messages, and calls the shared code.
2. Move the bounded send out of `WritePump` into `BoundedSend` over a per-driver read-ahead struct; PostgreSQL's struct counts `ReadyForQuery`. No interface call and no allocation per send (a generic method constrained to the struct).
3. Re-measure the three PostgreSQL driver rows locally against `postgres-18` (the Task 11 command form) before and after; record both readings in the task's notes and report a ratio change beyond run-to-run noise.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up postgres-18 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS, the same counts as the baseline

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers
git add src/Darkraise/Data/Drivers
git commit -m "refactor(data): share TLS validation and bounded send"
```

### Task 4: Connection strings and options

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlSslMode.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlGuidFormat.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/ConnectionStrings/KeywordTable.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/ConnectionStrings/ConnectionStringParser.cs`
- Modify: `THIRD-PARTY-NOTICES.md`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MySqlConnectionStringTarget.cs`
- Create: `tests/assets/verification/fuzz/data-mysql-connstring/corpus/` (seeds)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Create: `tests/Darkraise.Tests/Data/Drivers/MySql/FuzzSeedTests.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ConnectionStringTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C-3 (options, enums), C-12, the first C-9 target (`data-mysql-connstring`), and `FuzzSeedTests`

**Items:** 1, 3

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ConnectionStringTests::Parses_every_keyword_and_alias` (unit, a theory row per keyword and alias of spec §3.2): `Server`/`Host`/`Data Source`/`Address`, `Port`, `User ID`/`Uid`/`Username`, `Password`/`Pwd`, `Database`, `SslMode`, `SslCa`, `Connect Timeout`, `Default Command Timeout`, `Cancellation Timeout`, `Application Name`, `Pooling`, `Minimum Pool Size`, `Maximum Pool Size`, `Connection Idle Timeout`, `Connection Reset`, `Allow Public Key Retrieval`, `Server RSA Public Key File`, `GuidFormat`, `Use Affected Rows`, `Trust Server Certificate`, `Max Auto Prepare`, `Include Error Detail`, `Log Parameters`, `Connection Pruning Interval`; case and spaces ignored; each sets the C-3 property to the parsed value; defaults equal C-3's.
- `ConnectionStringTests::Refuses_unknown_and_unsupported_keywords` (unit): `Foo=1`, `Compress=true`, `Allow Load Local Infile=true`, `Server=a,b`, `Server=/var/run/mysqld.sock`, `GuidFormat=LittleEndianBinary16` each throw `ArgumentException` whose message contains the keyword (`GuidFormat` for the last); `Password=s3cr3t;Foo=1` throws a message not containing `s3cr3t` (A27).
- `FuzzSeedTests::Every_mysql_target_runs_its_seeds` (unit, theory with one row `data-mysql-connstring` now; Task 22 adds the other three): the target from `FuzzTargets.Find` runs every seed under `fuzz/<id>/corpus` and `repros` through `FuzzOracle` with no finding, as the PostgreSQL acceptance test `a19_every_fuzz_target_runs_its_committed_seeds_without_a_finding` does. It keeps `DriverFuzzGuardTests.Every_driver_namespace_has_a_fuzz_target` green once the `Darkraise.Data.Drivers.MySql` namespace exists; fails today because the target does not exist.
- `ConnectionStringTests::Requires_server_and_user_and_masks_password` (unit): a string without `Server` or without `User ID` throws `ArgumentException` naming it; `ToString()` of options with password `s3cr3t` contains `Password=***` and not `s3cr3t`; `TrustServerCertificate=true` with `SslMode=VerifyFull` throws `ArgumentException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.MySql" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Read the MySqlConnector release tag (C-12); adapt its keyword and alias table into `KeywordTable` with the three-line header; `THIRD-PARTY-NOTICES.md` gains §MySqlConnector (MIT notice, tag, the four adapted parts).
2. The parser: case-insensitive, spaces ignored; values parsed per type; MySqlConnector keywords the driver lacks are refused by name; failures name only the keyword.
3. `MySqlSourceOptions` of C-3 with XML docs; the internal seams of C-3 except `PrependCleanResetForTest`, which Task 11 adds.
4. The `data-mysql-connstring` fuzz target (the input as UTF-8, parsed with `MySqlSourceOptions.Parse`, `ArgumentException` expected), its `FuzzTargets.All` entry, the `fuzz.data-mysql-connstring` asset and a seed per keyword family; without it `DriverFuzzGuardTests` fails as soon as the namespace exists.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1500`
Expected: PASS, `DriverFuzzGuardTests` included

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Imaging.Testing tests/assets/verification THIRD-PARTY-NOTICES.md
git commit -m "feat(data): parse MySQL connection strings"
```

### Task 5: Packet framing and protocol messages

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/PacketReader.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/PacketWriter.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/OkPacket.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/ErrPacket.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/ColumnDefinition.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/ProtocolConstants.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Protocol/ColumnTypes.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/MySql/MySqlScriptedStream.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PacketReaderTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C-4, `MySqlScriptedStream` (C-5)

**Items:** 1

**Depends on:** none

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `PacketReaderTests::Reassembles_continued_packets` (unit): a logical packet of 16,777,215 + 10 bytes split into two physical packets with sequence ids 0 and 1 is read as one payload of 16,777,225 bytes equal to the input.
- `PacketReaderTests::Wrong_sequence_id_breaks` (unit): ids 0 then 2 throw `DatabaseProtocolException` whose message names the expected and received ids.
- `PacketReaderTests::Limits_are_checked_before_allocation` (unit, theory): a packet length, field length, column count and row length each one above `DatabaseLimits.MaxMessageBytes`, `MaxFieldBytes`, `MaxColumns`, `MaxRowBytes` (set small) throw `DatabaseProtocolException` whose message names the property, its value and the declared size, and the `DatabaseBuffers` test hook records no request of that size (A22).
- `PacketReaderTests::Parses_ok_err_eof_and_session_state` (unit, vectors from the protocol documentation): an OK with affected rows 3, last insert id 7, status `SERVER_STATUS_IN_TRANS | SERVER_SESSION_STATE_CHANGED` and entries `SESSION_TRACK_STATE_CHANGE` "1" and `SESSION_TRACK_SCHEMA` "other" reads those values; an ERR `#23000` 1062 reads `ErrorNumber 1062`, `SqlState "23000"`; an ERR without the `#` marker reads `SqlState "HY000"`; a `0xFB` result header is reported as a local-infile request.
- `PacketReaderTests::Length_encoded_integers` (unit, theory): `0xFA`, `0xFC 0x01 0x02`, `0xFD` 3-byte, `0xFE` 8-byte forms decode to 250, 513, the 3-byte and the 8-byte values; `0xFF` as a length is a protocol error.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PacketReaderTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `PacketReader` over the connection's read buffer: header parse, sequence check, continuation reassembly into a `DatabaseBuffers` rental, length-encoded readers; every size checked against `DatabaseLimits` before the rental; the token and deadline checked once per packet.
2. `OkPacket`/`ErrPacket` parsing under `CLIENT_PROTOCOL_41`, `CLIENT_DEPRECATE_EOF`, `CLIENT_SESSION_TRACK`; `ColumnDefinition` (catalog to decimals; name and type kept as bytes until asked).
3. `PacketWriter` sets sequence ids per command and splits payloads at 16 MiB − 1.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core PacketReaderTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git commit -m "feat(data): read and write MySQL packets"
```

### Task 6: Authentication exchanges

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/Authentication/CachingSha2.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Authentication/NativePassword.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Authentication/RsaPublicKey.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Authentication/AuthenticationFlow.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/AuthenticationTests.cs`

**Interfaces:**
- Consumes: C-4
- Produces: `AuthenticationFlow` (plugin selection, auth switch, fast and full `caching_sha2_password`, RSA, `mysql_native_password`), used by Task 7

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `AuthenticationTests::Scrambles_match_their_definitions` (unit): for password `secret` and a fixed 20-byte nonce, `CachingSha2.Scramble` equals `SHA256(pw) XOR SHA256(SHA256(SHA256(pw)) ‖ nonce)` computed in the test, and `NativePassword.Scramble` equals `SHA1(pw) XOR SHA1(nonce ‖ SHA1(SHA1(pw)))`; an empty password yields an empty response; a 19-byte nonce throws `DatabaseProtocolException`.
- `AuthenticationTests::Rsa_block_is_oaep_of_password_xor_nonce` (unit): with a test RSA key, decrypting the produced block with OAEP-SHA1 yields `UTF8("pässwort") ‖ 0` XORed with the repeated nonce.
- `AuthenticationTests::Refuses_bad_keys_and_plugins` (unit, theory): a malformed PEM and a 16,385-bit modulus throw `DatabaseConnectionException`; plugins `mysql_clear_password`, `sha256_password`, `auth_socket`, `x` throw `DatabaseConnectionException` naming the plugin, and the flow produces no bytes for them (A5 first two clauses).
- `AuthenticationTests::Full_auth_without_key_sends_nothing_further` (unit): `0x04` (full authentication) over plaintext with neither `AllowPublicKeyRetrieval` nor `ServerRsaPublicKeyFile` throws `DatabaseConnectionException` naming `Allow Public Key Retrieval` and `Server RSA Public Key File`, with no packet written after the scramble.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core AuthenticationTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. Adapt the scrambles and the RSA exchange from MySqlConnector (C-12 header); the PEM parser reads `-----BEGIN PUBLIC KEY-----` (SPKI) through `RSA.ImportFromPem` after a size check of the base64 body and the modulus bound.
2. `AuthenticationFlow` as spec §3.2: plugin from the handshake or an auth switch; fast-auth success `0x03`; full auth sends the NUL-terminated password under TLS, else RSA with the file key or a retrieved key (`0x02` request) when allowed; refusals name the plugin and send nothing for it; the password never enters a message.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core AuthenticationTests --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql
git commit -m "feat(data): MySQL authentication exchanges"
```

### Task 7: Handshake and session setup

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlSource.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlConnection.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Handshake.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/SessionSetup.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/ServerErrors.cs`
- Create: `tests/Darkraise.Tests/Data/Drivers/MySql/MySqlScriptedServer.cs`
- Modify: `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/MySqlServers.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Connecting.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ConnectionTests.cs`

**Interfaces:**
- Consumes: C-3, C-4, Task 6's `AuthenticationFlow`
- Produces: C-5 (scripted server), C-6, C-8, C-13 (the basic mapping); `MySqlConnection` (open, handshake, session setup values `RollbackOnTimeout`, `MaxAllowedPacket`, `ActivateAllRolesOnLogin`, connection id)

**Items:** 1

**Depends on:** Task 6

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ConnectionTests::Refuses_mariadb_and_old_versions` (unit, scripted server): handshakes `5.5.5-10.11.6-MariaDB` and `5.7.44` each fail with `DatabaseConnectionException` whose message contains the version, and the scripted session receives no handshake response (A40).
- `ConnectionTests::Requires_capabilities_and_sets_flags` (unit): a handshake lacking `CLIENT_SESSION_TRACK` fails naming it; one lacking `CLIENT_SECURE_CONNECTION` connects; the client's flags contain `CLIENT_MULTI_RESULTS`, `CLIENT_PS_MULTI_RESULTS`, `CLIENT_FOUND_ROWS` and never `CLIENT_MULTI_STATEMENTS`, `CLIENT_LOCAL_FILES`, `CLIENT_COMPRESS`; with `UseAffectedRows=true` `CLIENT_FOUND_ROWS` is absent; collation byte 255; the response's connect attributes hold `_client_name=Darkraise.Data`, a `_client_version` and `program_name` equal to `Application Name`; a source built from options without `Limits` has `Limits.MaxColumns == 4096`.
- `ConnectionTests::First_packet_err_is_inner_exception` (unit): an ERR 1040 as the first packet yields `DatabaseConnectionException` whose inner `DatabaseServerException` has `ErrorNumber 1040`, `SqlState "HY000"`.
- `ConnectionTests::Session_setup_is_one_write` (unit, `WriteObserver`): after authentication exactly one write carries `SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci`, the `SET SESSION` with `session_track_state_change=ON`, `session_track_schema=ON`, `session_track_transaction_info=STATE`, `autocommit=1`, `completion_type=NO_CHAIN`, and the `SELECT @@innodb_rollback_on_timeout, @@max_allowed_packet, @@activate_all_roles_on_login`; the scripted values `1`, `4194304`, `0` are kept on the connection.
- Behaviour `Connecting.Select_one_from_options_and_string` (integration, both servers, `darkraise` user over `SslMode=None`): a source built from options and one from the equivalent string each read `SELECT 1` as 1 (A1, plaintext half; TLS in Task 12).
- Behaviour `Connecting.Init_connect_autocommit_is_overridden` (integration, both servers, restores `init_connect` in `finally`): the admin login sets `init_connect='SET autocommit=0'`; a lone `INSERT` through a new connection is visible from another session after it closes; `@@completion_type` reads `NO_CHAIN` (A41 first clause).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ConnectionTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlScriptedServer` of C-5 (a copy of the PostgreSQL one's shape, MySQL packets).
2. `MySqlSource`/`MySqlConnection.OpenAsync`: resolve and try each address within `ConnectTimeout`; `Handshake` reads `HandshakeV10` or ERR, checks version and capabilities, writes the response with connect attributes `_client_name=Darkraise.Data`, `_client_version`, `program_name`; runs `AuthenticationFlow`; `SessionSetup` sends the one write and reads three text-row values (a minimal text-row read, the full text codecs come in Task 14). Every failure before setup completes is `DatabaseConnectionException` with the server's error, built by `ServerErrors.ToException` (C-13, the basic mapping), as inner exception.
3. `DataDrivers` default `postgres,mysql` and `DATA_DRIVER_MYSQL` (C-8); `BehaviourSuite.All` registers the MySQL tests; `MySqlServers` of C-6.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): open MySQL connections"
```

### Task 8: Commands, reader and first codecs

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlCommand.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlParameterWriter.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlRowReader.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Types/BinaryCodecs.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/Types/TextCodecs.cs` (Int32, Int64, String first)
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Executing.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ReaderTests.cs`

**Interfaces:**
- Consumes: Task 7's connection, C-4, C-13
- Produces: the execute path (prepare, execute, close per command; the cache comes in Task 9), `MySqlRowReader` decoding binary and text rows in place, the codec shape every later codec follows

**Items:** 1

**Depends on:** Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ReaderTests::Decodes_binary_rows` (unit, scripted server answering a prepare with three columns `INT`, `BIGINT`, `VARCHAR` and an execute with two binary rows): `GetInt32(0)`, `GetInt64(1)`, `GetString(2)` return 7, 9000000000, `"é"`; `GetInt64(0)` returns 7; `RecordsAffected` is -1 for a row result.
- `ReaderTests::Getter_mismatches_and_nulls_throw` (unit): `GetString(0)` on `INT` throws `InvalidCastException` naming the column, `INT` and `GetString`; `GetInt32` on NULL throws `InvalidCastException`; `GetInt16` on 70000 throws a message not containing `70000`.
- `ReaderTests::Reading_rows_allocates_nothing_per_row` (unit, `MySqlScriptedStream` of 1,000 rows of three `INT`, once binary and once text): the allocation difference across rows 2 to 1,000 with three `GetInt32` calls is exactly 0 (A23).
- `ReaderTests::Strings_are_strict_and_local_infile_breaks` (unit): a lone surrogate parameter throws `ArgumentException` with no `WriteObserver` call; invalid UTF-8 in a field throws `DatabaseProtocolException`; a `0xFB` result header throws `DatabaseProtocolException` and the connection is broken (A5 last clause).
- `ReaderTests::Starting_a_command_while_a_reader_is_open_throws` (unit): `InvalidOperationException`.
- Behaviour `Executing.Select_and_parameters` (integration, both servers): `SELECT 1` reads 1; `SELECT ? + 1, ?` with 41L and `"ü"` reads 42 and `"ü"`; both commands send `COM_STMT_PREPARE` (`WriteObserver`).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.MySql.ReaderTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlCommand`: every caller command is `COM_STMT_PREPARE`d, then `COM_STMT_EXECUTE`d with each parameter's type and binary value (new-params-bound flag), then closed (`COM_STMT_CLOSE` leading the next write); the command never rewrites SQL.
2. `MySqlRowReader`: binary rows (null bitmap, per-type layout) and text rows decoded in place; `ReadAsync` synchronous while whole rows are buffered; messages name column, server type and getter, never the value; the read buffer starts at 8 KiB, grows to `MaxRowBytes`, shrinks on return.
3. Codecs for `Int32`, `Int64`, `String` in both protocols (any integer type, range-checked; `CHAR`/`VARCHAR`/`TEXT` with a non-binary collation).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): execute MySQL commands and read rows"
```

### Task 9: Prepared statement cache and refused statements

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/PreparedStatements.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlCommand.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Preparing.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`

**Interfaces:**
- Consumes: Task 8's execute path, C-13
- Produces: `PreparedStatements` (per connection: LRU of `MaxAutoPrepare` entries keyed by SQL text, each a prepared statement id with its parsed column definitions or a refused marker; `Clear()` for the dirty reset)

**Items:** 1, 7

**Depends on:** Task 8

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `PreparedStatementTests::Cached_statement_executes_alone` (unit, `WriteObserver`): a command run twice sends `COM_STMT_PREPARE` then `COM_STMT_EXECUTE` the first time and only `COM_STMT_EXECUTE` the second; with `MaxAutoPrepare=2`, a third distinct statement evicts the least recently used, whose `COM_STMT_CLOSE` leads the next write; with `MaxAutoPrepare=0` each execute is followed by a close (A13 first three clauses).
- `PreparedStatementTests::Unknown_handler_reruns_once_outside_transactions` (unit, scripted 1243 and 1615): outside a transaction the command re-prepares and succeeds; inside a transaction (scripted `SERVER_STATUS_IN_TRANS`) the 1243 surfaces as `DatabaseServerException` 1243 (A13 last clause).
- `PreparedStatementTests::Prepared_count_cap_halves_the_cache` (unit, scripted 1461 on a prepare): the cache closes its older half and the prepare is retried once and succeeds (A45 first clause).
- `PreparedStatementTests::Refused_statement_goes_through_com_query` (unit, scripted 1295 on preparing `SAVEPOINT a`): the first execution costs one refused prepare and one `COM_QUERY`; the second sends `COM_QUERY` alone; a parameterized refused statement surfaces `DatabaseServerException` 1295 (A39).
- `PreparedStatementTests::Column_definitions_are_reparsed_only_when_changed` (unit): two executes with identical definition bytes parse names once (a parse counter on the cache entry is 1); changed bytes raise it to 2.
- `PreparedStatementTests::Parameter_count_mismatch_throws_before_execute` (unit): a statement prepared with 2 parameters executed with 1 throws `ArgumentException`, no `COM_STMT_EXECUTE` written.
- Behaviour `Preparing.Every_statement_is_prepared` (integration, both servers): a parameterless and a parameterized `SELECT` are each prepared once and executed alone the second time; `SAVEPOINT` inside a transaction runs through `COM_QUERY` (A39).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PreparedStatementTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `PreparedStatements` per connection (spec §3.4 Prepared statements): LRU of `MaxAutoPrepare`; evictions write `COM_STMT_CLOSE` at the head of the next write; 1243/1615 drop the entry and re-run once only outside an explicit transaction and before any row reached the caller; 1461 evicts the older half and retries once; a parameterless 1295 is remembered as refused and sent through `COM_QUERY` from then on.
2. Column definitions cached parsed; re-parsed only when the bytes differ.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): cache MySQL prepared statements"
```

### Task 10: Reset probe on both servers

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/ResetProbe.cs`
- Modify: `tools/data/mysql/init-8.4.sql`
- Modify: `tools/data/mysql/init-9.7.sql`
- Modify: `tools/data/compose.yml` (only if a precondition below fails)

**Interfaces:**
- Consumes: Task 9's execute path, C-6, C-7
- Produces: the probe's findings, recorded in the task notes; any finding against spec §3.4 or §3.5 goes up the ruling ladder before Task 11

**Items:** 1

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Behaviour tests in `ResetProbe` (integration, both servers; each restores any global it changes in `finally`; connections over `SslMode=None` through `MySqlServers.Options`, since TLS arrives in Task 12), each reading the session-state entries of the OK packet that answers the next caller statement through an internal probe hook on `MySqlConnection` (`LastSessionState`):

- `ResetProbe.Driver_statements_leave_no_mark`: after each of a cold `COM_STMT_PREPARE` + first `COM_STMT_EXECUTE` + `COM_STMT_CLOSE`; `SET autocommit=0`/`START TRANSACTION`/`COMMIT`/`SET autocommit=1`; `ROLLBACK`; `COM_SET_OPTION` on then off; the session setup's `SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci` and `SET SESSION` write; and the clean reset's four statements (`UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT`), the next caller `DO 1`'s OK packet holds no `SESSION_TRACK_STATE_CHANGE` entry, or one that a pipelined `DO 0` absorbs.
- `ResetProbe.Caller_changes_are_tracked`: `SET SESSION sql_mode=''`, `SET @v=1`, `SELECT @v := 1`, `CREATE TEMPORARY TABLE t(a INT)`, `USE mysql`, `SET TRANSACTION ISOLATION LEVEL SERIALIZABLE`, `HANDLER … OPEN`, `SET ROLE darkraise_extra`, SQL `PREPARE s FROM 'SELECT 1'`, `SET NAMES latin1`, `SET SESSION session_track_state_change=OFF`, `SET SESSION session_track_system_variables='*'`, a `CALL` doing `SET @v`, and a `CALL` doing `SET @v=1` then `SIGNAL SQLSTATE '45000'` (a state change then an ERR: the ERR is recorded and the next answer's entries read), each yield `SESSION_TRACK_STATE_CHANGE` "1" (or a schema entry for `USE`).
- `ResetProbe.Reset_connection_effects`: after `COM_RESET_CONNECTION`, the character set is the global one, the default database is kept, `@@autocommit` equals the global, the active role and a `LOCK INSTANCE FOR BACKUP` (admin) state are reported.
- `ResetProbe.Transaction_tracker_strings`: under `autocommit=0`, after a real 1213 and after a failed `CREATE TABLE` (1050) inside `START TRANSACTION`, the tracker entry of the next OK packet is recorded and compared with spec §3.4's states; `XA START 'x'` sets `SERVER_STATUS_IN_TRANS`.
- `ResetProbe.Caller_start_transaction_inside_driver_transaction`: inside a driver transaction (`SET autocommit=0; START TRANSACTION`, one `INSERT`), a caller's `START TRANSACTION` and, separately, `BEGIN` each answer OK; the test asserts the OK arrived with its status flags and transaction-tracker entry read, and writes `SERVER_STATUS_IN_TRANS` and the entry to standard error (kept in the `tools/test.sh` log), from which the implementer copies them into the task notes. A signal that tells it from the driver's transaction feeds Task 18's "ended by the caller" rule; none means Task 24's README names it unsupported inside a driver transaction (spec §3.4).
- `ResetProbe.Sleep_forms`: `SELECT SLEEP(10)` killed after 1 s returns 1 with no error; `SELECT 1 FROM probe_one WHERE SLEEP(10) = 0` killed ends in 1317.
- `ResetProbe.Preconditions`: the admin login can set `activate_all_roles_on_login`, `autocommit`, `init_connect` and the character-set globals; `LOCK INSTANCE FOR BACKUP` succeeds for `admin`; `UNLOCK INSTANCE` succeeds for `darkraise_sha2_plain` over `None` (an account without `BACKUP_ADMIN`); the performance schema's `transaction` instrument and `events_transactions_current` consumer are on and `PS_CURRENT_THREAD_ID()` finds the session's row. (That `Caching_sha2_password_rsa_public_key` is readable over TLS is checked by Task 13, which reads it.)

Each test except `Caller_start_transaction_inside_driver_transaction` asserts the outcome the spec assumes; all fail today because `ResetProbe` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_TESTS=Mysql_reset_probe tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. The probe hooks on `MySqlConnection` (internal, test use only): `LastSessionState` and `ValueTask<IReadOnlyList<OkPacket>> SendRawForTestAsync(ReadOnlyMemory<byte> packets, CancellationToken cancellationToken)`, which writes caller-built packets (`COM_SET_OPTION`, the session setup's write, the clean reset's statements) in one write and returns their OK answers; and the seven tests above.
2. For a failing precondition, fix the init script or the service command (C-7) and rerun.
3. For a failing design assumption, record the finding and take it up the ruling ladder (auto run): the documented fallbacks are spec §3.5's `DO 0`, then the reset per rent with the measured `bykey` ratio; `UNLOCK INSTANCE` leaving the reset; the XA clause of A19 rewritten; the tracker strings of §3.4; the `SLEEP` form of A15. Amend the plan through `scripts/plan-amend` when a ruling changes a later task.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_reset_probe tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS on both servers, or every failing case ruled and the plan amended

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql
git add tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql tools/data
git commit -m "test(data): probe MySQL session-state tracking"
```

### Task 11: Benchmark runners and early speed check

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/MySqlDriverRows.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs`
- Modify: `tests/Darkraise.Benchmarks/rows.json`
- Modify: `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` (only if a reference is missing)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (the `PrependCleanResetForTest` seam of C-3)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlCommand.cs`
- Create: `tests/Darkraise.Tests/Benchmarks/MySqlDriverRowsTests.cs` (the shape of `PostgresDriverRowsTests.cs`)
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs`

**Interfaces:**
- Consumes: Task 9's driver, C-10
- Produces: C-10, the `PrependCleanResetForTest` seam (C-3)

**Items:** 5

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `MySqlDriverRowsTests::Runners_are_registered_and_rows_lose_managed` (unit, the shape of `PostgresDriverRowsTests::Runners_are_registered_and_rows_lose_managed`): `data.mysql.driver.bykey`, `.list` and `.insert` each have a runner in `BenchCommand` and no `managed` key in `rows.json`; fails today because `rows.json` marks them managed and no runner exists.
- `MySqlDriverRowsTests::Connection_file_maps_to_options` (unit, the shape of `PostgresDriverRowsTests::Connection_file_maps_to_disable`): a connection file with host `h`, port `3307`, user `u`, password `p` and database `d` maps to `MySqlSourceOptions` with those values, `SslMode == MySqlSslMode.None` and `AllowPublicKeyRetrieval == true`; fails today because `MySqlDriverRows` does not exist.
- `PreparedStatementTests::Prepended_reset_leads_each_write` (unit, `WriteObserver`): with `PrependCleanResetForTest=true` a warm execute's one write is four `COM_QUERY` packets (`UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT`) then the `COM_STMT_EXECUTE`, and the command's result is the execute's; fails today because the seam does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDriverRowsTests|FullyQualifiedName~Prepended_reset_leads_each_write" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlDriverRows` mirroring `PostgresDriverRows` (C-10): each unit on a newly opened connection; `bykey` one parameterized `SELECT` by key, `list` the list query, `insert` one `INSERT` of the batch's rows; `SslMode=None`, `AllowPublicKeyRetrieval=true`, as `tools/benchmarks/efcore/BenchContext.cs` connects.
2. The `PrependCleanResetForTest` seam (C-3) in `MySqlCommand`. `Darkraise.Benchmarks` cannot see internals, so the measurement has two parts. (a) `python3 tools/benchmarks/run.py` with the `bykey` and `list` row ids against `mysql-8.4` gives each row's ratio against the reference, `MySql.Data` with no `Prepare` and no reset on rent. (b) A scratch, uncommitted xUnit test in `tests/Darkraise.Tests` (which sees internals), run in Release, times 10,000 warm `bykey` executes on one connection with and without the seam; the reset factor is the time with ÷ the time without. The reading the 2x stop applies to is (a)'s ratio × (b)'s factor; record the commands, both parts and the product in the task notes (Riskiest assumption, second part).
3. A ratio above 2x stops the plan for a ruling (auto run: the ladder).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDriverRowsTests|FullyQualifiedName~Prepended_reset_leads_each_write" --timeout 900`
Expected: PASS; the measurement recorded

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/Darkraise.Tests/Data/Drivers/MySql src/Darkraise/Data/Drivers/MySql
git add tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/Darkraise.Tests/Data/Drivers/MySql src/Darkraise/Data/Drivers/MySql
git commit -m "test(data): MySQL driver benchmark runners"
```

### Task 12: TLS modes and certificate validation

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlTls.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/Handshake.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Tls.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/TlsTests.cs`

**Interfaces:**
- Consumes: C-2 `CertificateValidation`, Task 7's handshake
- Produces: TLS under every `MySqlSslMode`

**Items:** 1

**Depends on:** Task 3, Task 7

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** security

- [ ] **Step 1: Write the failing test**

- `TlsTests::Required_without_server_ssl_names_sslmode_none` (unit, scripted handshake without `CLIENT_SSL`): the default options fail with `DatabaseConnectionException` whose message contains `SslMode=None`, and the session receives no handshake response (A2 second half).
- `TlsTests::Preferred_falls_back_to_plaintext` (unit): `Preferred` against the same server connects without TLS.
- Behaviour `Tls.Default_mode_validates` (integration, both servers): no `SslMode` and no `SslCa` fails with `DatabaseConnectionException` containing `RemoteCertificateChainErrors` and the words naming MySqlConnector's non-validating modes (A2 first half).
- Behaviour `Tls.Modes` (integration, both servers): `VerifyFull` + `SslCa` connects; with host `127.0.0.1` replaced by a name the certificate lacks it fails naming `RemoteCertificateNameMismatch`; `VerifyCA` with that name connects; `TrustServerCertificate=true` connects without the CA; TLS 1.2 or 1.3 negotiated (A3).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core TlsTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlTls`: after the handshake, when TLS is used, send the short `SSLRequest` (capabilities with `CLIENT_SSL`), wrap the stream in `SslStream` (TLS 1.2 and 1.3, no revocation check), validate through `CertificateValidation` per mode, then send the full handshake response under TLS.
2. Messages per spec §3.2 (the `SslPolicyErrors`, `SslCa`, `Trust Server Certificate`, and that MySqlConnector's `Required` and `Preferred` do not validate).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL TLS modes and validation"
```

### Task 13: Authentication against the servers

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Authenticating.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/Authentication/AuthenticationFlow.cs` (only for defects the tests find)

**Interfaces:**
- Consumes: Task 12's TLS, Task 6's flow, C-7 users
- Produces: none

**Items:** 1

**Depends on:** Task 12

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** security

- [ ] **Step 1: Write the failing test**

- Behaviour `Authenticating.Full_authentication_paths` (integration, both servers, one test): the admin login runs `FLUSH PRIVILEGES`; then, each right after a flush, the `sha2` user over TLS (the `WriteObserver` shows the NUL-terminated password packet), `sha2_plain` over plaintext with `AllowPublicKeyRetrieval=true` (the public-key request `0x02` is written) and again with `ServerRsaPublicKeyFile` (a file the test writes from `Caching_sha2_password_rsa_public_key` read over TLS; an encrypted block of the key's length is written), `sha2_plain` with neither (fails naming both options), and `sha2_utf8` over TLS, each connect and read `SELECT CURRENT_USER()` as that user (A4).
- Behaviour `Authenticating.Fast_and_native` (integration): the `sha2` user's next connection authenticates with no full-auth packet; the `native` user connects on 8.4 (A4).

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_TESTS=Mysql_authenticating tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. The two behaviour tests; fix any defect in `AuthenticationFlow` they expose, adding a unit case to `AuthenticationTests` for it.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_authenticating tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql
git add tests/Darkraise.Data.Testing src/Darkraise/Data/Drivers/MySql
git commit -m "test(data): MySQL authentication on real servers"
```

### Task 14: Remaining codecs, both protocols

**Files:**
- Modify: `src/Darkraise/Data/Drivers/MySql/Types/BinaryCodecs.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/Types/TextCodecs.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlParameterWriter.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Values.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/CodecTests.cs`

**Interfaces:**
- Consumes: Task 8's codec shape, C-3 `GuidFormat`, `ForceTextProtocolForTest`
- Produces: every `ScalarKind` of spec §3.6 in both protocols

**Items:** 1, 4

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `CodecTests::Round_trips_each_kind_through_byte_vectors` (unit, theory per kind of spec §3.6, binary and text vectors from the protocol documentation): each writes the documented bytes and reads them back equal; `Decimal` `1.5` with thirty fractional zeros reads `1.5m`, one needing scale 29 throws `InvalidCastException`; `Guid` reads a 36-character `D` string and 16 bytes, and a 35-character string throws `InvalidCastException` without the value.
- `CodecTests::Refusals_before_io` (unit): a `Local` `DateTime` throws `ArgumentException` naming `ToUniversalTime`; a `TimeSpan` of 839 h throws `ArgumentException`; `AddArray<int>` throws `NotSupportedException` naming `IN (?, …)`; no `WriteObserver` call (A9 second half).
- `CodecTests::Read_refusals_name_column_and_type` (unit): a zero date, a `TIME` of 25 h read as `TimeOnly`, an unsigned `BIGINT` 2^63 read as `Int64`, and `GetDateTimeOffset` on `TIMESTAMP` (naming `time_zone`) each throw `InvalidCastException` naming the column and server type, never the value (A9 first half, A38).
- Behaviour `Values.Every_kind_both_protocols` (integration, both servers): each kind and NULL round-trips through a parameter and a column of its written type and reads equal through the binary codecs and through the text codecs (`ForceTextProtocolForTest`), including `TINYINT(1)`, `BIT(1)`, `YEAR`, `DATETIME(6)`, `TIME` beyond 24 h as `TimeSpan`, `JSON`, `ENUM`, unsigned `INT` as `Int64`; a `FLOAT` 1234567 reads 1234567 binary and 1234570 text; `DECIMAL(65,30)` as in the unit case (A8).
- Behaviour `Values.Guid_formats_and_offsets` (integration): default `GuidFormat` stores the `D` text in `CHAR(36)`; `Binary16` stores `UUID_TO_BIN(<text>)` in `BINARY(16)`; `GetGuid` reads both (A10); `2026-12-09T10:00+07:00` stored in `DATETIME` reads `2026-12-09T03:00+00:00` (A38).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core CodecTests --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The table of spec §3.6 in `BinaryCodecs` and `TextCodecs`: write types, read types, range checks, the `Decimal` trailing-zero rule, `Guid` by value, `DateTime` `Unspecified` on read, `DateTimeOffset` as the UTC wall clock, sub-microsecond truncation; every decoder checks the length before reading.
2. `ForceTextProtocolForTest` sends the statement through `COM_QUERY` (C-3).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL values in both protocols"
```

### Task 15: Server errors, redaction and logging

**Files:**
- Modify: `src/Darkraise/Data/Drivers/MySql/ServerErrors.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/ErrorCodes.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/DriverLog.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Errors.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ServerErrorTests.cs`

**Interfaces:**
- Consumes: C-1, C-4, C-13 (Task 7's basic mapping)
- Produces: C-13 complete (symbol, allowlist, `IsTransient`, `OutcomeUnknown`), which every later task raises through

**Items:** 1

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ServerErrorTests::Redacts_outside_the_allowlist` (unit): ERR 1062 `Duplicate entry 'v@x' for key 'u'` yields `MessageText == null` and a `Message` equal to `1062 ER_DUP_ENTRY 23000`; ERR 1146 keeps the server text in both; with `IncludeErrorDetail=true` 1062 carries its text (A37); `ErrorCodes.Allowlist` equals {1046, 1049, 1050, 1051, 1054, 1060, 1061, 1091, 1146, 1305} (the spec's list) plus the plan's additions {1048, 1205, 1213, 1364, 1451, 1452}, and 1064, 1062, 1366, 1292 and 3819 are not in it.
- `ServerErrorTests::Transient_and_outcome_flags` (unit, theory): 1213 and 1205 → `IsTransient` true; 1045, 1049 → false; a socket broken after the full write → `DatabaseConnectionException`, `OutcomeUnknown` true, `IsTransient` false; broken before the write completed → `IsTransient` true; 1053 and 4031 after the write → `OutcomeUnknown` true (A31).
- `ServerErrorTests::Nothing_leaks_a_secret` (unit): across connect failures, a failed parse, a failed command with parameter `"p4ss-v4lue"`, a 1062 quoting it, and the §3.6 exception messages, no log line (captured logger), message or `ToString` contains the password or the value unless `LogParameters` or `IncludeErrorDetail` is on (A6).
- Behaviour `Errors.Server_errors` (integration, both servers): a duplicate key reads `ErrorNumber 1062`, `SqlState "23000"`; a wrong password raises `DatabaseConnectionException`, `IsTransient` false, inner `ErrorNumber 1045`; a real deadlock between two sessions raises 1213 with `IsTransient` true on the victim (A7).
- Behaviour `Errors.Allowlisted_messages_hold_identifiers_only` (integration, both servers): each added number is provoked (1048 `NOT NULL` column given NULL; 1364 a column without a default omitted under strict mode; 1452 a child row with a missing parent; 1451 deleting a referenced parent; 1205 a row lock held by another session with `innodb_lock_wait_timeout=1`; 1213 a deadlock this test provokes between two sessions) and its `MessageText` equals the exact server text the test builds from its own identifiers only (no inserted value appears), with `IncludeErrorDetail=false`. A number whose text differs on 8.4 or 9.7 is removed from the allowlist and the unit row.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ServerErrorTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `ErrorCodes`: the number-to-symbol table adapted from MySqlConnector's `MySqlErrorCode` (C-12 header) and the identifier-only allowlist (the spec's ten plus 1048, 1205, 1213, 1364, 1451, 1452, each checked on both servers by `Allowlisted_messages_hold_identifiers_only`).
2. `ServerErrors` (C-13, completing Task 7's mapping): ERR to `DatabaseServerException` (`Severity "ERROR"`, the other PostgreSQL fields null); the redaction; the transient and outcome rules of spec §3.3.
3. `DriverLog`: the PostgreSQL driver's logging shape; parameters only under `LogParameters`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL server errors and redaction"
```

### Task 16: Batches, the wrap and streamed writes

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlBatch.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/BatchWrap.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Batches.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/BatchTests.cs`

**Interfaces:**
- Consumes: Task 9's cache, Task 15's errors, C-2 `BoundedSend`
- Produces: `MySqlBatch`, `BatchWrap` (the wrap's prefix and closing write, reused by scripts in Task 17), the pipelined-answer count rule

**Items:** 1

**Depends on:** Task 3, Task 15

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

**Lenses:** silent-failures

- [ ] **Step 1: Write the failing test**

- `BatchTests::Round_trips` (unit, `WriteObserver`): three parameterized `INSERT`s outside a transaction: three writes cold, two warm; inside an explicit transaction two cold, one warm; each statement's `RecordsAffected` is 1 (A11 first half).
- `BatchTests::Failed_statement_index_and_no_rows` (unit, scripted ERR on the second): `StatementIndex == 1`, the closing write is `ROLLBACK; SET autocommit=1`, the driver's statements not counted (A11 second half).
- `BatchTests::Implicit_commit_before_failure_is_outcome_unknown` (unit, scripted OK without `SERVER_STATUS_IN_TRANS` then ERR): `OutcomeUnknown` true, `IsTransient` false (A42 batch clause).
- `BatchTests::Early_disposed_reader_closes_the_wrap` (unit): disposing the reader after the first row drains, then writes `COMMIT; ROLLBACK; SET autocommit=1` when no statement failed and `ROLLBACK; SET autocommit=1` when the second failed, `DisposeAsync` throwing nothing (A46).
- `BatchTests::Streams_large_batches` (unit, scripted server with 8 KiB socket buffers): a batch whose requests and answers each exceed 1 MiB completes; against a server that never reads it throws `DatabaseTimeoutException` at the command timeout (A36).
- `BatchTests::Statements_beyond_the_cache_close_after_the_batch` (unit, `MaxAutoPrepare=2`, a four-statement batch): the two uncached statements' `COM_STMT_CLOSE`s lead the next write (A45 second clause).
- `BatchTests::Size_limits_before_io` (unit): 65,536 parameters and a parameter above the cached `max_allowed_packet` throw `ArgumentException` naming the limit, with no write and the connection usable (A47); a scripted ERR 1153 that still arrives marks the connection broken, and the commands pipelined behind it fail with `DatabaseConnectionException`.
- Behaviour `Batches.All_or_nothing` (integration, both servers): a batch whose second `INSERT` violates a key leaves none of its three rows; outside a transaction a two-statement batch whose first is `CREATE TABLE` and second fails reports `OutcomeUnknown` true (A11, A42).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Data.Drivers.MySql.BatchTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlBatch` per spec §3.4 Batches: one prepare write for the cold statements (a parameterless 1295 marked refused and sent through `COM_QUERY`), one execute write; answers read in order to the end; `StatementIndex` over the caller's statements only.
2. `BatchWrap`: `SET autocommit=0; START TRANSACTION` leading the execute write of a batch of two or more statements outside a transaction; the closing write as spec §3.4; under a reader at end of results or `DisposeAsync`; a drain past the idle bounds breaks with nothing committed; an error on the prefix breaks the connection with `OutcomeUnknown`.
3. Large writes through `BoundedSend` with MySQL's answer count (one final answer per command written; none for `COM_STMT_CLOSE`).

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL batches with an atomic wrap"
```

### Task 17: Scripts, multiple results and generated keys

**Files:**
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlConnection.cs` (ExecuteScriptAsync)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlRowReader.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Scripts.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ScriptTests.cs`

**Interfaces:**
- Consumes: Task 16's `BatchWrap`
- Produces: internal `ExecuteScriptAsync`, multi-result stepping, `LastInsertId` (C-1)

**Items:** 1

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ScriptTests::Script_toggles_multi_statements` (unit, `WriteObserver`): `ExecuteScriptAsync` writes `COM_SET_OPTION` on, `COM_QUERY`, `COM_SET_OPTION` off in one write; one round trip inside a transaction, two outside (the wrap).
- `ScriptTests::Call_results_and_out_parameters` (unit, scripted): two result sets then a trailing OK: `NextResultAsync` true once, then false; a `SERVER_PS_OUT_PARAMS` set is the last result.
- Behaviour `Scripts.Calls_and_scripts` (integration, both servers): a procedure returning two result sets reads both with no parameter and with one, `NextResultAsync` then false; a procedure with an `OUT` parameter surfaces it as the last result; `SELECT 1; SELECT 2` as a command fails with a server syntax error; a three-statement script returns the sum of its counts; outside a transaction a two-statement script whose second fails leaves no row of the first, and one whose first is DDL reports `OutcomeUnknown` true, `IsTransient` false (A33, A42).
- Behaviour `Scripts.Generated_keys_and_found_rows` (integration): an `INSERT` into an `AUTO_INCREMENT` table reports `LastInsertId` equal to the key for a command and per batch statement; an `UPDATE` setting a value to itself reports 1 by default and 0 with `UseAffectedRows=true` (A34, A35).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ScriptTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `ExecuteScriptAsync` per spec §3.4 (wrap outside a transaction, implicit-commit rule); multi-result stepping with `SERVER_MORE_RESULTS_EXISTS`; the trailing OK of a `CALL` feeds `RecordsAffected`; `LastInsertId` from each OK packet per C-1.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL scripts, results and keys"
```

### Task 18: Transactions and lost states

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlTransaction.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/TransactionState.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Transactions.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/TransactionTests.cs`

**Interfaces:**
- Consumes: Task 16's batch, Task 15's errors, Task 7's cached `innodb_rollback_on_timeout`
- Produces: `MySqlTransaction` and the three lost states, read by Task 19 (interrupted) and Task 21 (return-time rollback)

**Items:** 1

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** silent-failures

- [ ] **Step 1: Write the failing test**

- `TransactionTests::Begin_is_not_a_round_trip` (unit, `WriteObserver`): `SET autocommit=0`, `SET TRANSACTION ISOLATION LEVEL READ COMMITTED` (no `SESSION`) and `START TRANSACTION` lead the first command's write; `Snapshot` throws `NotSupportedException` with no write; `CommitAsync` writes `COMMIT; ROLLBACK; SET autocommit=1`.
- `TransactionTests::Lost_states` (unit, scripted, theory): 1213 → rolled back by the server, `CommitAsync` throws `DatabaseException` with `OutcomeUnknown` false; 1205 with cached `innodb_rollback_on_timeout=1` → the same; OK without `SERVER_STATUS_IN_TRANS` after a successful statement → ended by the caller, `InvalidOperationException` names index 0, `CommitAsync` `OutcomeUnknown` true; ERR 1050 then an OK whose tracker shows an implicit transaction → ended, outcome unknown; a caller DDL followed in one batch by `INSERT`s → stays "ended by the caller"; an ERR 1206 followed by an OK without `SERVER_STATUS_IN_TRANS` → ended, outcome unknown (1206 is not on the server-rollback list); each refuses commands until `RollbackAsync`.
- `TransactionTests::Prefix_error_breaks` (unit): an ERR on `START TRANSACTION` breaks the connection, the command failing with `DatabaseConnectionException`, `OutcomeUnknown` true.
- Behaviour `Transactions.Isolation_and_autocommit` (integration, both servers): each level's transaction reads that level from `performance_schema.events_transactions_current` for `PS_CURRENT_THREAD_ID()`; afterwards and on the next rent `@@session.transaction_isolation` is the server default; disposal rolls back; after commit and rollback `@@autocommit` is 1 and a later `INSERT` is visible from another session (A14).
- Behaviour `Transactions.Deadlock_and_lost` (integration): a real deadlock inside a driver transaction used as `SaveExecutor.RunInTransactionAsync` uses one commits no row of its batch, refuses commands, `CommitAsync` throws saying rolled back, `@@autocommit` is 1 after `RollbackAsync` (A12); a caller's `ALTER TABLE` ends the transaction (A43 first clause); `CREATE TABLE` of an existing table between two `INSERT`s makes `CommitAsync` throw with `OutcomeUnknown` true and the first row visible from another session (A43).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core TransactionTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlTransaction` per spec §3.4 Transactions: the prefix, `CommitAsync`/`RollbackAsync` writes, disposal rollback.
2. `TransactionState`: the three lost states with first-detected-wins, read from error numbers, `SERVER_STATUS_IN_TRANS` and the transaction tracker entry; refusals name the state and index. The server-rollback numbers are 1213 and 1205 (when the cached `innodb_rollback_on_timeout` is 1) only: the plan adds none of MySQL's other numbers (spec: "any the plan adds"), because none, 1206 included, can be produced on the test servers' default buffer pool within a test, and an unlisted rollback falls to "ended, outcome unknown", which reports `OutcomeUnknown` true and so never claims work was lost when it was not.
3. When Task 10 recorded a signal for a caller's `START TRANSACTION` or `BEGIN`, it classifies as "ended by the caller"; otherwise nothing is added.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL transactions and lost states"
```

### Task 19: Timeout and cancellation

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/Cancellation.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Cancelling.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/CancellationTests.cs`

**Interfaces:**
- Consumes: Task 7's connection id and options, Task 12's TLS, Task 18's transaction state
- Produces: `Cancellation` (the kill connection), used by Task 20's idle rule

**Items:** 1

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** silent-failures

- [ ] **Step 1: Write the failing test**

- `CancellationTests::Kill_outcomes` (unit, scripted, theory): 1317 after the kill → `DatabaseTimeoutException` (`IsTransient`, `OutcomeUnknown` false) or `OperationCanceledException`, connection usable; the command completes despite the kill → its result returned and the connection closed; no answer within `CancellationTimeout` → broken, `DatabaseTimeoutException` with `OutcomeUnknown` true, or `OperationCanceledException` with an inner `DatabaseConnectionException` `OutcomeUnknown` true.
- `CancellationTests::Kill_goes_to_the_same_address` (unit): the cancel connection opens to the first connection's remote endpoint with the same TLS mode and sends `KILL QUERY <id>` with the handshake's connection id; it is not pooled.
- Behaviour `Cancelling.Timeout_and_token` (integration, both servers): `SELECT 1 FROM probe_one WHERE SLEEP(10) = 0` with a 1-second timeout throws `DatabaseTimeoutException` within 8 s, and with a cancelled token `OperationCanceledException`; the next command on a pooled connection sees only its own result; a bare `SELECT SLEEP(10)` with a 1-second timeout returns 1 and its connection is closed (A15).
- Behaviour `Cancelling.Batch_timeouts` (integration): a batch of one 4-second killable statement and two instant ones, 2-second timeout, throws `DatabaseTimeoutException`, rolls the wrap back, the next command clean, an explicit transaction then refusing commands; three 4-second statements throw `DatabaseTimeoutException` with `OutcomeUnknown` true, the connection broken, no row committed, the next command (another connection) clean (A44).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core CancellationTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `Cancellation` per spec §3.4: on a timeout or the token, a second connection to the remote address with the same options, `KILL QUERY <id>`, closed within `CancellationTimeout`; the outcomes above; a kill reaches its own command or a closed connection, never a later command; timer and registration disposed before a command ends.
2. In a batch, after 1317 read the remaining answers within `CancellationTimeout`, else break; an explicit transaction is marked interrupted.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): MySQL timeouts and cancellation"
```

### Task 20: Pool driver and the idle rule

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlPoolDriver.cs`
- Create: `src/Darkraise/Data/Drivers/MySql/MySqlLease.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSource.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Pooling.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/PoolDriverTests.cs`

**Interfaces:**
- Consumes: `Drivers/Pooling` (unchanged), Task 19's `Cancellation`, Task 18's transaction state
- Produces: `MySqlPoolDriver` (open, test, close, the return path), the reset hook Task 21 fills, C-11's counter

**Items:** 1

**Depends on:** Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** silent-failures

- [ ] **Step 1: Write the failing test**

- `PoolDriverTests::Idle_connection_eviction` (unit, scripted server sending 4031 to an idle connection): the next rent succeeds with no exception and a log line names the eviction and its reason (A18 last clause).
- `PoolDriverTests::Return_rolls_back_and_xa_closes` (unit): returning a connection inside a transaction writes `ROLLBACK; SET autocommit=1` at return; a `ROLLBACK` answered with 1399 closes the connection.
- Behaviour `Pooling.Idle_rule_cases` (integration, both servers): the five idle-rule cases of architecture §3.9 (the fifth under and over `MaxDrainBytes`, a running query of the killable form) and a sixth with `BeforeKillForTest` holding the kill until the result was read, each leave the next command seeing only its own results and no 1317 (A16).
- Behaviour `Pooling.Stress` (integration): sixteen tasks, pool maximum 4, 2,000 operations: every operation correct, at most 4 open, pool idle at the end; the four `db.client.connection.*` counters read zero used, zero pending, at most 4 idle (A17, A30).
- Behaviour `Pooling.Rent_timeout_and_pruning` (integration): a rent waiting past `ConnectTimeout` throws `DatabaseTimeoutException` naming host, database, maximum size, in use and waiters; idle connections past the idle lifetime close down to the minimum (A18).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core PoolDriverTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `MySqlPoolDriver` on `Drivers/Pooling` with spec §3.5's defaults; pool name `host:port/database`; the idle rule (drain within `MaxDrainBytes` and `CancellationTimeout`, kill, else break; then the return-time rollback); at rent a connection readable while idle is discarded with its reason logged; C-11's counter created on `PoolMetrics.Meter`.
2. `MySqlSource` rents from the pool when `Pooling` is on.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): pool MySQL connections"
```

### Task 21: State reset

**Files:**
- Create: `src/Darkraise/Data/Drivers/MySql/SessionReset.cs`
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs` (delete `PrependCleanResetForTest`)
- Modify: `tests/Darkraise.Tests/Data/Drivers/MySql/PreparedStatementTests.cs` (delete `Prepended_reset_leads_each_write`)
- Modify: `src/Darkraise/Data/Drivers/MySql/MySqlPoolDriver.cs`, `MySqlCommand.cs` (`DO 0` behind prepares and closes when Task 10 found the mark)
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Resetting.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/ResetTests.cs`

**Interfaces:**
- Consumes: Task 20's reset hook, Task 9's `PreparedStatements.Clear()`, Task 7's session setup and cached `activate_all_roles_on_login`, Task 10's findings
- Produces: the clean and dirty resets and the dirty rule

**Items:** 1

**Depends on:** Task 10, Task 20

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

**Lenses:** security, silent-failures

- [ ] **Step 1: Write the failing test**

- `ResetTests::Dirty_rule` (unit, scripted, theory): a caller OK with `SESSION_TRACK_STATE_CHANGE` "1" → dirty; a `SESSION_TRACK_SCHEMA` entry → dirty; a caller ERR → dirty; the status flag `SERVER_SESSION_STATE_CHANGED` alone, or entries on the driver's own answers → clean.
- `ResetTests::Reset_writes` (unit, `WriteObserver`): a clean reset is `UNLOCK TABLES`, `DO RELEASE_ALL_LOCKS()`, `UNLOCK INSTANCE`, `SET ROLE DEFAULT` (or `SET ROLE ALL` when the cached value is 1) leading the next command's write; a dirty reset is `COM_RESET_CONNECTION`, the session setup, `COM_INIT_DB <database>`, the role statement and `UNLOCK INSTANCE`, and empties the cache; with no options database a tracked schema change closes the connection at return with its reason logged; `ConnectionReset=false` writes neither; an ERR in the reset prefix fails the command with `DatabaseConnectionException`, `OutcomeUnknown` true; the C-11 counter records `clean` and `full`; a dirty reset logs exactly one debug line naming the statement index and the tracker entry (or the ERR number) that made the session dirty.
- Behaviour `Resetting.Next_renter_sees_defaults` (integration, both servers, globals restored in `finally`): the A19 cases: session variable, user variable, temporary table, `USE`, `GET_LOCK`, `LOCK TABLES`, `SET ROLE darkraise_extra`, a procedure that sets `@v`, creates a temporary table and signals; with `activate_all_roles_on_login` on, reused and fresh connections have the same roles; with the global character sets `latin1`, a non-ASCII string round-trips after a dirty reset; a set role followed by a failed statement leaves only default roles; the backup-lock outcome Task 10 settled; an open `XA START` closes the connection at return and the next renter succeeds (A19).
- Behaviour `Resetting.Warm_rents_stay_one_round_trip` (integration): after cached DML, after a committed driver transaction, after a wrapped batch, after cold prepares, and on the second rent after a dirty one, the next cached execute is one write with no `COM_RESET_CONNECTION` and no `COM_STMT_PREPARE` (A19 last clauses).
- Behaviour `Resetting.Documented_carry_over` (integration): an idle connection holding `GET_LOCK('a', 0)` holds it until its next use, then it is free; after a clean reset `LAST_INSERT_ID()` returns the previous session's value (A20); with global `autocommit=0`, a lone `INSERT` on the rent after a dirty reset is visible from another session (A41 last clause).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core ResetTests --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. `SessionReset` per spec §3.5: the dirty rule over caller answers only; clean and dirty resets pipelined with the next command; the role statement by the cached `activate_all_roles_on_login`; `COM_INIT_DB` only with an options database; reasons logged at debug once per reset; C-11's `kind` tag.
2. `DO 0` behind prepares and closes when Task 10 found their mark; a `COM_STMT_CLOSE` never trails a caller statement in a write.
3. Apply Task 10's rulings (fallbacks) where they changed §3.5.
4. Delete Task 11's `PrependCleanResetForTest` seam and its unit row `Prepended_reset_leads_each_write`; `ResetTests::Reset_writes` covers the real reset's write.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 tools/data/servers.py up mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" tools/test.sh --project core "FullyQualifiedName~Data" --timeout 1800; python3 tools/data/servers.py down --out "$SCRATCH/servers.json"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git add src/Darkraise/Data/Drivers/MySql tests/Darkraise.Tests/Data/Drivers/MySql tests/Darkraise.Data.Testing
git commit -m "feat(data): reset pooled MySQL sessions"
```

### Task 22: Fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MySqlPacketsTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MySqlValuesTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MySqlAuthTarget.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/assets/verification/register.json`
- Create: seed files under `tests/assets/verification/fuzz/data-mysql-*/`
- Test: `tests/Darkraise.Tests/Data/Drivers/MySql/FuzzSeedTests.cs`
- Test: `tests/Darkraise.Tests/Data/Guards/DriverFuzzGuardTests.cs`

**Interfaces:**
- Consumes: C-4 (`ColumnTypes`), Task 6's flow, Task 14's codecs, Task 4's parser
- Produces: C-9

**Items:** 1

**Depends on:** Task 14

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing tests**

- `DriverFuzzGuardTests::The_mysql_values_target_serves_every_type_the_driver_names` (unit, new, the shape of `The_postgres_values_target_serves_every_type_the_driver_names`): every `public const byte` field of `ColumnTypes` (C-4), reflected as that test reflects `TypeOids`, is in `MySqlValuesTarget.Types`, and a missing one is reported through `ColumnTypes.Describe`; fails today because the target does not exist.
- `FuzzSeedTests::Every_mysql_target_runs_its_seeds` gains rows for the three new C-9 targets (and the connection-string one from Task 4) run their committed seeds with no exception other than a `DatabaseException` subclass (and `InvalidCastException` for `data-mysql-values`), no hang beyond the oracle's bound, and no `DatabaseBuffers` request above the limits set (A21); fails today because the targets do not exist. Seeds cover: framing with continuation, handshake, auth switch, auth-more-data, OK/ERR/EOF with session-state, column definitions, binary and text rows, prepare answers, the `0xFB` header, a first-packet ERR; every binary and text decoder; the `caching_sha2_password` exchanges and PEM; connection strings.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~FuzzSeedTests|FullyQualifiedName~DriverFuzzGuardTests" --timeout 900`
Expected: build FAIL

- [ ] **Step 3: Implement**

1. The three targets (the PostgreSQL targets' shape: selector byte, the asynchronous reader over an in-memory stream); `FuzzTargets.All` entries; `fuzz.data-mysql-<name>` assets in `register.json`; the seeds.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~FuzzSeedTests|FullyQualifiedName~DriverFuzzGuardTests" --timeout 900`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Testing tests/Darkraise.Tests
git add tests/Darkraise.Imaging.Testing tests/Darkraise.Tests tests/assets/verification
git commit -m "test(data): MySQL fuzz targets"
```

### Task 23: One provider of two and CI steps

**Files:**
- Modify: `tools/data/map_check.py`
- Modify: `.github/workflows/portable-tests.yml`
- Test: `tools/tests/test_map_check.py`
- Test: `tools/tests/test_workflows.py`
- Test: `tools/tests/test_data_aot_test_app_acceptance.py`

**Interfaces:**
- Consumes: C-8
- Produces: the two NativeAOT publishes and the map check of spec §3.9; CI steps with `mysql-9.7`

**Items:** 6

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `test_map_check.py`**

- Added cases: given map files, the check fails unless the default map holds `PostgresSource`, `PostgresProvider` and `MySqlSource`, the `postgres` map holds nothing of `Darkraise_Data_Drivers_MySql`, the `mysql` map nothing of `Darkraise_Data_Drivers_Postgres` or `Darkraise_Data_Providers_Postgres`, and the default binary is larger than each (A26).
- `test_workflows.py`: the Linux job publishes `-p:DataDrivers=postgres` and `-p:DataDrivers=mysql` into their own directories before the servers start (no `none` publish); both `DARKRAISE_DATA_REQUIRE` lists contain `mysql-9.7`; the `--minimum-expected-tests` of the `data` step (672 today) and of the `data-aot` run step (476 today) each equal the count measured before this test is written: `servers.py up postgres-14 postgres-18 mysql-8.4 mysql-9.7`, then the `Category=Database` xUnit run and the default-build `darkraise-data-tests` against that servers file, each suite's total being its minimum (neither count depends on this task's changes); the step timeouts are raised.
- `test_data_aot_test_app_acceptance.py::test_A9_the_run_step_has_a_timeout_a_results_file_and_the_minimum_of_476`: renamed for the measured `data-aot` count and asserting it; fails today because the workflow holds 476.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_map_check tools.tests.test_workflows tools.tests.test_data_aot_test_app_acceptance -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `map_check.py`: per-build exclusions replacing `--none`; both controls in the default map.
2. `portable-tests.yml`: the two publishes with map files, the map check, `mysql-9.7` in both require lists, the counts and timeouts.
3. Publish both builds locally under the memory cap and run the map check on them (`TMPDIR` on the root disk).
4. Task 24 re-measures after its `Readme` rows and amends both numbers.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -v`
Expected: PASS; the local map check passes

- [ ] **Step 5: Commit**

```bash
git add tools/data/map_check.py tools/tests .github/workflows/portable-tests.yml
git commit -m "ci(data): prove one driver of two in NativeAOT"
```

### Task 24: Documentation, registers and end-of-epic verification

**Files:**
- Modify: `src/Darkraise/Data/README.md`
- Modify: `CLAUDE.md`
- Modify: `tests/Darkraise.Tests/Data/Drivers/DriverDocumentationTests.cs`
- Modify: `docs/dforge/registers/2026-11-29-data-benchmark-rows.md`
- Modify: `docs/dforge/registers/2026-12-09-data-mysql-driver.md`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Readme.cs`
- Modify: `tests/assets/verification/fuzz/`
- Modify: `tests/Darkraise.Benchmarks/results.jsonl` (kept baselines)
- Modify: `.github/workflows/portable-tests.yml` (the two `--minimum-expected-tests` counts)
- Test: `tools/tests/test_workflows.py`
- Test: `tools/tests/test_data_aot_test_app_acceptance.py`

**Interfaces:**
- Consumes: everything above
- Produces: none

**Items:** 1, 5

**Depends on:** Task 23

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- Behaviour `Readme.Mysql_driver_sample` (integration, both servers): the body between `// README:mysql-driver` and `// README:end` runs against each server.
- `DriverDocumentationTests::Readme_mysql_sample_equals_the_test_body` (unit, the shape of `Readme_sample_equals_the_test_body`): the README's MySQL sample equals that body (gate 8); fails today because neither exists (A28).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core DriverDocumentationTests --timeout 900`
Expected: FAIL

- [ ] **Step 3: Implement**

1. README MySQL driver section: sample, limits table, keywords and the refused MySqlConnector keywords, TLS (`Required` validates; MySqlConnector's does not), `DateTimeOffset` in `DATETIME`, the `FLOAT` text reading, the differences from PostgreSQL of spec §3.4 to §3.6 (statements after a failure, the wrap's locks, DDL commits, `LAST_INSERT_ID()`, `GET_LOCK`/`LOCK TABLES` carry-over, XA, direct connection, sizing `Max Auto Prepare` against `max_prepared_stmt_count`), and what an unsupported caller `START TRANSACTION` does if Task 10 found no signal.
2. `CLAUDE.md`: the driver namespace in the Data entry and the namespace list, the MySQL servers and the two publishes in the CI paragraph, the suite counts.
3. Registers: benchmark-rows row 10 note; this epic's rows set by the finish flow.
4. Verification: the guard tests of architecture §3.10 (`tests/Darkraise.Tests/Data/Guards`) pass with the driver in `Darkraise.dll`, a guard row asserts no type of `Darkraise.Data.Drivers.MySql` references `Darkraise.Data.Drivers.Postgres` (added to the G5 guard if it does not already cover it), and `tools/warnings.sh core` reports no new warning (A24); the integration check; `servers.py up` all data services; the xUnit data run then the NativeAOT app against the same servers, same total and skipped counts (A25, A32); measure the grown counts for Task 23's two `--minimum-expected-tests` and, where one differs, amend it in `portable-tests.yml` and in the two pins (`test_workflows.py`, `test_data_aot_test_app_acceptance.py`); push `feat/data-mysql-driver` (`ALLOW_PUSH=1`), `tools/ci-wait.sh`; a `bench=true` dispatch with `bench_rows=data.mysql.driver.*` (A29); fuzz campaigns per target (`fuzz=<id> fuzz_minutes=60`) merged with `tools/fuzz/run.py take`, gate 4's clean hour per target; `dforge:running-gates`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`
Expected: PASS; CI green on the pushed branch; the bench report and fuzz campaigns recorded

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing
git add src/Darkraise/Data/README.md CLAUDE.md tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Drivers tests/assets/verification tests/Darkraise.Benchmarks/results.jsonl .github/workflows/portable-tests.yml tools/tests
git add -f docs/dforge/registers
git commit -m "docs(data): document the MySQL driver"
```
