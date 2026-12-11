# MySQL Dialect and Provider Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add `Darkraise.Data.Providers.MySql` and `UseMySql`, the data module's second provider over the MySQL driver, passing the provider-neutral behaviour suite on MySQL 8.4 and 9.7 under the JIT and NativeAOT, with the job store, the sample, the benchmark rows and the Windows dispatch on MySQL.

**Architecture:** The shared SQL writer keeps one tree and one generator; every PostgreSQL form becomes a `SqlDialect` member that `PostgresSqlDialect` answers with today's text, and `MySqlSqlDialect` answers with MySQL's. The provider (`Providers/MySql`) supplies the dialect, the store-type mapping, the schema part and the per-connection-string source; saving, schema creation and bulk updates gain the MySQL paths the spec names (no `RETURNING`, non-transactional DDL, the setter order). The ORM behaviour rows move to a provider-neutral folder over a `ServerScope`, each registered for every compiled provider.

**Tech Stack:** .NET 10 BCL, the data module's MySQL driver (`Darkraise.Data.Drivers.MySql`), xUnit v3 on Microsoft Testing Platform, `Darkraise.Data.Testing` behaviour rows, NativeAOT, Python 3 tools, Docker Compose, GitHub Actions.

**Spec:** docs/dforge/specs/2026-12-10-data-mysql-provider-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8 (Tasks 13 to 18 and 21), with risk-3 tasks (data loss on save and schema creation, concurrency in the job store)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash (dispatch only), macOS (dispatch only) — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-10 — dforge:judge-opus — executability 14 / coherence 12 / coverage 16 / assumptions 16 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. `Providers/MySql` references `Drivers/MySql` and nothing of `Providers/Postgres` or `Drivers/Postgres`, and the reverse (spec §3.1); the data guards G1-G8 (`tests/Darkraise.Tests/Data/Guards`) hold for the new folder.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). No G1 construct, reflection invoke (G3) or `UnconditionalSuppressMessage` (G4); `Darkraise.csproj` gains no `NoWarn`.
- PostgreSQL's generated SQL does not change: no expected SQL text of an existing PostgreSQL unit test is edited (A4); a PostgreSQL text that a hook moves keeps its bytes.
- Supported MySQL servers: 8.4 and 9.7 (both in the Linux job; 8.4 alone on the Windows dispatch, decision 16). MariaDB and MySQL 8.0 are out of scope.
- Every refusal the spec calls "before any I/O" is thrown before the first statement of the operation is sent; a test proves it with no server (an offline context: C-12 on MySQL, the existing `Offline()` factories on PostgreSQL) or by asserting no row and no statement on the server.
- R5: with sensitive logging off, no parameter value reaches an exception message or a log line.
- Owner decisions bind every task: server-default collation with no `COLLATE` unless the model asks (3); the row version is an ORM-bumped `int unsigned` counter (4); `Contains` is a padded `IN` list (5); `DateTime` is UTC on `datetime(6)` (6); one writer, more dialect hooks (8); Windows runs MySQL 8.4 only (16).
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout (`tools/test.sh` caps itself); a raw `dotnet` build in this linked worktree takes `--disable-build-servers` instead of a `dotnet build-server shutdown`.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Server tests need the containers: `python3 tools/data/servers.py up postgres-18 mysql-8.4 mysql-9.7 --out "$SCRATCH/servers.json"` once per task (add `postgres-14` for a full-suite run), then `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json"`; stop them with `python3 tools/data/servers.py down --out "$SCRATCH/servers.json"` before the task ends. `$SCRATCH` is a directory on the root disk, made once per session with `export SCRATCH=$(mktemp -d -p /var/tmp)` (not `/tmp`, a small shared tmpfs). The disk holding the worktree had 11% free on 2026-12-10: delete `$SCRATCH` publish outputs after each NativeAOT check.
- A behaviour row changes nothing server-wide: no `SET GLOBAL`, `SET PERSIST`, `CREATE USER`, or database outside its scope (A45). A MySQL row uses a `drt_` database from its `ServerScope`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`. Commits are local; only Task 27 pushes `feat/data-mysql-provider` (spec §5.3 exception).
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C-1 Dialect hooks** (`Darkraise.Data.Sql.SqlDialect`, internal, spec §3.4): new members, each answered by `PostgresSqlDialect` with the text the writer emits today: `SqlPlaceholderMode PlaceholderMode` (`enum SqlPlaceholderMode { Numbered, PerOccurrence }`); `string NullSafeEquals(string left, string right)`; `string Concat(IReadOnlyList<string> operands)`; `string NullOrdering(bool descending, bool nullable)` (the suffix after an ordering key, empty on MySQL); `string Divide(string left, string right, bool integer)`; `int Precedence(SqlOperatorKind kind)` with `bool NonAssociative(SqlOperatorKind kind)`, where `internal enum SqlOperatorKind { None, Or, And, Not, Is, Comparison, Like, In, Other, Additive, Multiplicative, At, Unary, Cast, … }` replaces the private nested `enum Precedence` of `SqlDialect` (its members kept, `In` split out of the level it shares today) and `PostgresSqlDialect.Precedence` returns today's order; MySQL's gives `Comparison`, `Is`, `Like` and `In` one non-associative level; `bool SupportsReturning`; `string IdentityClause`; `string EmptyInsertValues`; `string ColumnDefault(string storeType, string sql)`; `string Collate(string collation)`; `IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed)` (identity on PostgreSQL; MySQL's ordering and refusals, §3.7). Existing abstract members (`Quote`, `Placeholder`, `Cast`, `StringFunction`, `Like`, `DatePart`, `DateTruncate`, `AtUtc`, `SetOperator`, `SetOperand`, `Paging`, `KeyedUpdate`, `KeyedDelete`, savepoint texts) keep their signatures.

*Recorded at the final review (rulings of Tasks 13, 14, 16 and the fix wave):* `SqlDialect` also gained `LastInsertedKey`, `SetColumn`, `KeyedSourceBeforeSet`, `SavepointReplacesItsName`, `SupportsArrayParameters`, `FoldsUnquotedAliases` and `StringFunctionOccurrences` (the argument behind each operand of a string function's text, so per-occurrence placeholders bind in text order); `KeyedDelete` takes the target's quoted alias as a parameter; the bulk row-version bump is `CASE WHEN v = 4294967295 THEN 0 ELSE CAST(v AS SIGNED) + 1 END`, not spec §3.7's `IF(v = 4294967295, 0, v + 1)` (Task 14 ruling).

**C-2 Public API** (spec §3.2): `MySqlDbContextOptionsExtensions.UseMySql<TContext>(this DbContextOptionsBuilder<TContext>, string connectionString, Action<MySqlContextOptionsBuilder>? configure = null)` and `UseMySql<TContext>(this DbContextOptionsBuilder<TContext>, MySqlSource source, Action<MySqlContextOptionsBuilder>? configure = null)` with `UsePostgres`'s constraint and null checks; `MySqlContextOptionsBuilder` (sealed, internal constructor) with `ManageDatabase()` and `UseQuerySplittingBehavior(QuerySplittingBehavior)`, each returning `this`; `ModelBuilder UseCollation(string collation)` and `PropertyBuilder<TProperty> UseCollation(string collation)`. Every public type `[Experimental("DRDATA001")]`.

**C-3 Provider types** (`Darkraise.Data.Providers.MySql`, internal): `MySqlProvider : DatabaseProvider` (`ModelKey` = `(typeof(MySqlProvider), GuidFormat)`, `ChainedSaves` false, `ManagesDatabase` from `ManageDatabase()`), `MySqlSqlDialect : SqlDialect`, `MySqlStoreTypeMapping : StoreTypeMapping`, `MySqlSchema : DatabaseSchema`, `MySqlSources` (one `MySqlSource` per connection string, process-wide, as `PostgresSources`), `MySqlTypeNames` (store-type normalisation and cast targets), `MySqlServerSettings` (record: `string SqlMode`, `int LowerCaseTableNames`; read once per source with `SELECT @@SESSION.sql_mode, @@lower_case_table_names`, only a passing read cached). `DatabaseProvider` gains `virtual bool ManagesDatabase => MaintenanceDatabase is not null` and `virtual ValueTask CheckServerAsync(DatabaseConnection connection, CancellationToken cancellationToken)` (no-op on PostgreSQL).

**C-4 Mapping members** (`Darkraise.Data.Sql.StoreTypeMapping`): `StoreType(ScalarKind kind, int? maxLength, bool keyed)` (replaces the two-argument form; PostgreSQL ignores `keyed`); `int MaxIdentifierLength` and `string IdentifierLimitText` (`"PostgreSQL's 63 bytes"`, `"MySQL's 64 characters"`), replacing `MaxIdentifierBytes`; `RowVersionColumn` gains `bool ClientBumped`; `string? DefaultCollationRule` is not added (decision 3).

**C-5 Schema members** (`Darkraise.Data.Providers.DatabaseSchema`): `bool TransactionalDdl` (PostgreSQL true); `string AcquireLock(string name, int waitSeconds)` and `string ReleaseLocks` (MySQL `GET_LOCK`, `RELEASE_ALL_LOCKS()`; PostgreSQL keeps `LockStatement`); `StringComparer TableNameComparer(object? serverSettings)` (ordinal on PostgreSQL; on MySQL ordinal at `lower_case_table_names` 0, `StringComparer.OrdinalIgnoreCase` otherwise).

**C-6 Behaviour suite** (`tests/Darkraise.Data.Testing`): `Behaviour/Orm/ServerScope.cs` — `abstract class ServerScope : IAsyncDisposable` with `static Task<ServerScope> OpenAsync(DatabaseServer server, CancellationToken cancellationToken)`, `string Provider` (`"postgres"` or `"mysql"`), `DbContextOptions<TContext> Options<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext>(Action<DbContextOptionsBuilder<TContext>>? configure = null) where TContext : DbContext` (the annotation `SchemaScope.Options` and `UsePostgres` carry), `DatabaseSource Source`, `DatabaseSource CreateSource(Action<SourceSettings> configure)` (`SourceSettings`: `MaximumPoolSize`, `ConnectionReset`, `IncludeErrorDetail`), `Task ExecuteAsync(string sql, CancellationToken cancellationToken)`, `Task<IReadOnlyList<object?[]>> ReadAsync(string sql, CancellationToken cancellationToken)`, `string Ddl(string postgres, string mysql)`, `string DatabaseName`; `PostgresServerScope` (today's `SchemaScope` behaviour) and `MySqlServerScope` (database `drt_` + 16 lower-case hexadecimal digits, `DEFAULT COLLATE utf8mb4_0900_bin`, dropped in `DisposeAsync`). Neutral rows: namespace `Darkraise.Data.Testing.Behaviour.Orm`, `public static Task <Name>(DatabaseServer server, CancellationToken cancellationToken)`, registered with `BehaviourSuite.Neutral(<method>)`, which yields one row per provider compiled in (`DATA_DRIVER_POSTGRES` → `postgres`, `DATA_DRIVER_MYSQL` → `mysql`). `Behaviour/Postgres/PostgresOnlyRows.cs` — `static IReadOnlyDictionary<string, string> Reasons` (row name → reason). MySQL-only rows: `Behaviour/MySql/`, method names `Mysql_<class in snake case>_<rest>` (the driver plan's C-6 rule). **Move rule:** a task moves a row to `Behaviour/Orm` only when every MySQL feature the row uses exists by that task's end: a row using a scalar kind other than `Boolean`, the integers, `String` and `Bytes` moves in Task 10 or later; a row using a list `Contains` moves in Task 12 or later; a row seeded by `EnsureCreatedAsync` moves in Task 17 or later; a row using raw SQL (`FromSql*`, `SqlQuery*`, `ExecuteSql*`) moves in Task 19 or later; a row calling a PostgreSQL function (`current_setting`, …) stays PostgreSQL-only with that reason; a row's move is otherwise its feature's task. A moved row that asserts SQL text holds one expected text per provider through `scope.Provider`, or is split into a PostgreSQL-only and a MySQL-only row. A task that moves rows lists their names in its ledger note and runs them by name on `postgres-18`, `mysql-8.4` and `mysql-9.7` in its Step 4.

**C-7 Servers and grants:** `tools/data/mysql/init-8.4.sql` and `init-9.7.sql` grant the suite user all privileges on databases matching `drt\_%` and on `darkraise_sample` (wildcard grant; if a version refuses it, global privileges on these throwaway servers, recorded in Assumptions). `servers.py native-up --provider mysql --version 8.4 --zip FILE --out FILE` (Task 25) writes the same entry shape as `up`.

**C-8 Probe rows:** `tests/Darkraise.Data.Testing/Behaviour/MySql/ProviderProbes.cs` (class `ProviderProbes`, method names `Mysql_provider_probes_<rest>`), registered for `mysql`; each asserts the outcome the spec's Riskiest assumption expects and its message names the fallback when it fails. A failing expectation is recorded as a ruling with the fallback taken, and the probe is rewritten to assert the observed outcome. `ProviderProbes` creates and drops its own `drt_` databases in `finally` (it predates `ServerScope`); the isolation guard (Task 8) exempts it by class name with that reason.

**C-9 Setter-order refusal:** `NotSupportedException` whose message contains `"<Type>.<AssignedProperty>"` and `"<Type>.<ReadProperty>"` and the word `MySQL` (spec §3.7 Message).

**C-10 Command-text capture:** `tools/data/capture_statements.py --container <name> --out FILE` — reads the PostgreSQL container's log (`docker logs`), keeps the `statement:` and `execute <name>:` texts, replaces random schema and database names (`s_[0-9a-f]+`, `drt_[0-9a-f]+`, `darkraise_test_[0-9a-f]+`) with `<scope>`, and writes the sorted distinct texts; the server runs with `log_statement = 'all'` set by `docker exec <container> psql -U postgres -c "ALTER SYSTEM SET log_statement = 'all'" -c "SELECT pg_reload_conf()"`.

**C-11 Driver state seams** (`Darkraise.Data.Drivers`, internal): `internal virtual bool IsBroken` on `DatabaseConnection` (false by default; the PostgreSQL driver returns its connection's existing broken flag; the MySQL driver its own) and `internal virtual bool IsLost` on `DatabaseTransaction` (false by default; MySQL returns its lost state). `ContextLog` and the save path read these, never a driver's concrete type.

**C-12 Offline MySQL context** (`tests/Darkraise.Tests/Data/Sql/MySqlOffline.cs`): `static DbContextOptions<TContext> Options<TContext>(MySqlGuidFormat guidFormat = MySqlGuidFormat.Char36)` over `UseMySql("Server=offline.invalid;Database=offline;User ID=u;Guid Format=<format>")`; generation and model tests use it and open no connection.

## Assumptions (evidence)

- The dialect already has abstract members for quoting, placeholders, casts, string functions, `LIKE`, `ANY`, date parts, truncation, set operations, paging and the keyed forms (`src/Darkraise/Data/Sql/SqlDialect.cs:13-99`, 2026-12-10); `DatabaseProvider` has `MaintenanceDatabase`, `ChainedSaves`, `SplitQuery` (`Providers/DatabaseProvider.cs`); `DatabaseSchema` has `LockStatement`, `ExistingTablesStatement`, `DatabaseExistsStatement` (`Providers/DatabaseSchema.cs`); `StoreTypeMapping` has `StoreType(ScalarKind, int?)`, `MaxIdentifierBytes`, `TryRowVersion`, `ComparesForEquality` (`Sql/StoreTypeMapping.cs`).
- `ContextLog.cs:141` sets `MayBeBroken` from `Severity` other than `ERROR` (read 2026-12-10).
- `Darkraise.Data.Testing.csproj` defaults `DataDrivers` to `postgres,mysql` (line 14); `Behaviour/MySql` holds the driver's rows and `MySqlServers.cs`; `Behaviour/Postgres` holds 55 files, 29 `UsePostgres(` calls in 13 files; `BehaviourSuite.All` registers 364 `Test(` rows (2026-12-10).
- Behaviour rows build their own context options in 29 places, so the A4 capture reads PostgreSQL's statement log (C-10) instead of the context log the spec's §3.4 names: the server log sees every statement, including those sent outside a context. Recorded as a ruling.
- The data steps' `--minimum-expected-tests` values are 741 (`portable-tests.yml:283,295`) and the Windows ones in `ci.yml:115,146,155` (read 2026-12-10).
- The core suite's last passing runs took 609 s to 1,033 s (`.dforge/suites.tsv`), above 300 s, and no gate has `Tier: task`, so the Task check is rule 4.
- The spec's MySQL facts marked [K] and its "still unverified" list: unverified — Task 1 verifies them on 8.4, 9.7 and an 8.4 server at `lower_case_table_names=1`; a probe that fails takes the fallback the spec names, and one with no fallback stops the plan for a ruling.
- `RowReader` exposes no column server type: its members are `GetFieldName`, `GetOrdinal`, `FieldCount` and typed getters (`src/Darkraise/Data/Drivers/RowReader.cs:37-79`, 2026-12-10), so a raw `TIMESTAMP` read carries the session time zone's wall clock (spec §3.9's second branch).
- `tools/data/servers.py` builds each MySQL entry's `roles` from `mysql_roles(version)` (plan review round 1), so a new role needs `servers.py` as well as the init scripts.
- Plan review round 2 (the cap) scored coherence 12, borderline: the remaining move-order risk is held by C-6's move rule and each moving task's by-name run; a row that still fails on MySQL after its move goes up the ruling ladder rather than back to a feature task.
- The 2x benchmark stop: unverified — Task 24 measures; the dispatch runs after the push (Task 27).

## Task index

1. Provider probes on MySQL servers
2. Command-text capture tool
3. Dialect hooks with PostgreSQL text unchanged
4. Provider-neutral messages
5. MySQL provider types and UseMySql
6. Server settings and first save
7. Server scope and neutral registration
8. Neutral inventory and isolation guards
9. Collations
10. Store types and model rules
11. Expression forms and querying rows
12. Padded IN lists
13. Inserts, generated keys and graphs
14. Row-version counter
15. Transactions, failures and retries
16. Bulk statements and setter order
17. Schema creation without transactions
18. Schema creation recovery and case rules
19. Raw SQL on MySQL
20. Suite move completion and counts
21. Job storage on MySQL
22. Single-provider builds and the map check
23. Sample on MySQL
24. ORM benchmark rows
25. MySQL in the Windows dispatch
26. Documentation and registers
27. End-of-epic verification

---

### Task 1: Provider probes on MySQL servers

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/ProviderProbes.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (register the probes for `mysql`), `tools/data/mysql/init-8.4.sql`, `tools/data/mysql/init-9.7.sql` (C-7's grants)

**Interfaces:**
- Consumes: the MySQL driver (`MySqlSource`, `MySqlServers.Options`)
- Produces: C-7 (grants), C-8

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Each probe runs hand-written SQL through the driver in a throwaway database and asserts the outcome the spec expects; each fails today because no row of that name exists (`BehaviourRows.For` finds none).
- `ProviderProbes.Grouping_with_having` (integration): given a grouped select with `HAVING`, a grouped subquery and a per-group element written as the translator writes them, asserts each runs under the server's `ONLY_FULL_GROUP_BY` and returns the expected rows (none raises 1055).
- `ProviderProbes.Captured_value_in_group_key` (integration): `SELECT x DIV ? FROM t GROUP BY x DIV ?`, a `DISTINCT` with `ORDER BY` over `?` and a `HAVING` over `?`, each with two placeholders bound to the same value; asserts each returns the rows (no error 1055 or 3065). On failure the fallback is the derived-table form (`SELECT k FROM (SELECT x DIV ? AS k FROM t) AS d GROUP BY k`), which Task 11 then writes for every group key, `DISTINCT` ordering and `HAVING` holding a parameter.
- `ProviderProbes.Collections_and_split_include` (integration): a collection projection and a split-query include in the forms the translator writes; asserts the rows.
- `ProviderProbes.Date_parts` (integration): `YEAR`, `MONTH`, `DAY`, `DAYOFYEAR`, `DAYOFWEEK(x) - 1`, `HOUR`, `MINUTE`, `SECOND` and `CAST(DATE(x) AS DATETIME(6))` on a `datetime(6)` value; asserts C#'s values.
- `ProviderProbes.Duplicate_names_in_derived_table` (integration): a derived table whose select list holds two columns named `Id`; asserts error 1060, which fixes the writer rule "alias duplicate names in a derived table".
- `ProviderProbes.Paging_forms` (integration): `LIMIT ? OFFSET ?`, `LIMIT 18446744073709551615 OFFSET ?`, and a negative `LIMIT` placeholder; asserts the first two return the rows and the third fails.
- `ProviderProbes.Date_extremes` (integration): inserting `0001-01-01 00:00:00`, `9999-12-31 23:59:59.999999` into `datetime(6)` and `date`; asserts `0001-01-01` and `0001-01-01 00:00:00` are stored and read back unchanged under strict mode, and so are the two maxima (on failure the binder refuses values outside 1000-9999 before any I/O and the porting guide names the range).
- `ProviderProbes.Integer_division_by_zero` (integration): `SELECT 7 DIV 0`; asserts NULL.
- `ProviderProbes.Update_assigns_left_to_right` (integration): `UPDATE t SET B = A + 1, A = 10`, a chain whose reader reads through a correlated subquery, and a self-read `SET A = A + 1, B = A`; asserts each column holds the value left-to-right evaluation gives.
- `ProviderProbes.Subquery_over_update_target` (integration): an `UPDATE t AS a SET a.V = (SELECT COUNT(*) FROM t)`; asserts error 1093.
- `ProviderProbes.Trim_by_regexp` (integration): `REGEXP_REPLACE(a, ?, '')` with `^[set]+|[set]+\z` built from C#'s `Trim()` set over a value holding a tab, a line feed and U+3000, on a `utf8mb4_0900_bin` column; asserts the trimmed value.
- `ProviderProbes.Decimal_result_scale` (integration): a division and an `AVG` over a `decimal(65,28)` column whose result does not terminate, each cast to `DECIMAL(65,28)`; asserts the driver reads them.
- `ProviderProbes.Comparisons_without_a_column` (integration): `? = ?` with `'bob'` and `'BOB'`, and `CAST(x AS CHAR) = col`, on a `utf8mb4_0900_bin` database and a `utf8mb4_general_ci` one; asserts `'bob' = 'BOB'` is true on both databases (the connection collation `utf8mb4_0900_ai_ci`) and `CAST(x AS CHAR) = col` compares under the column's collation without error 1267 (on failure, Task 11 writes `COLLATE utf8mb4_0900_bin` on such comparisons, the spec's fallback).

- [ ] **Step 2: Run test to verify it fails**

Run: `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_provider_probes tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL — no row matches `Mysql_provider_probes`

- [ ] **Step 3: Implement**

1. Add C-7's grants to both init scripts (if a version refuses the wildcard grant, grant global privileges on these throwaway servers and record it with `scripts/auto-run ruling add`), and restart the MySQL containers so the scripts run.
2. Write the rows in `ProviderProbes` (C-8), each in its own `drt_` database created and dropped by the row, using `MySqlServers.Options(server)`; register them in `BehaviourSuite.All` for `mysql` under `#if DATA_DRIVER_MYSQL`.
3. Run them against `mysql-8.4` and `mysql-9.7`. Then start a case-insensitive server by hand: `docker run -d --rm --name drlctn` from the `mysql-8.4` image digest in `tools/data/compose.yml`, with `--lower-case-table-names=1` and the service's other arguments and init script; write a servers file holding one `mysql-8.4-lctn` entry copied from the `up` entry with that container's port; run the probes against it; stop it.
4. For each probe, record its result with `scripts/auto-run ruling add "Task 1 probe: <probe> — <result> — <fallback taken or none>"`. A result that requires a fallback the spec names takes it in the task the spec names; a result with no fallback in the spec goes up the ruling ladder before Task 3.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then the same against the case-insensitive servers file.
Expected: PASS on all three servers

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing/Behaviour/MySql/ProviderProbes.cs tests/Darkraise.Data.Testing/BehaviourSuite.cs tools/data/mysql
git commit -m "test(data): probe MySQL forms for the provider"
```

### Task 2: Command-text capture tool

**Files:**
- Create: `tools/data/capture_statements.py`
- Create: `tools/tests/test_capture_statements.py`

**Interfaces:**
- Consumes: none
- Produces: C-10

**Items:** 1

**Depends on:** none

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_capture_statements.py::test_extracts_and_normalises` (unit): given a log text holding `LOG:  statement: SELECT 1`, `LOG:  execute s1: SELECT * FROM "s_0a1b"."T"` and `LOG:  statement: CREATE SCHEMA "s_ff00"`, asserts the output lines are `CREATE SCHEMA "<scope>"`, `SELECT * FROM "<scope>"."T"`, `SELECT 1`, sorted and distinct; fails today because the script does not exist.
- `test_capture_statements.py::test_multiline_statement` (unit): a statement continued on tab-indented lines is joined into one line with single spaces.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_capture_statements.py -v`
Expected: FAIL — module `capture_statements` not found

- [ ] **Step 3: Implement**

1. C-10: `--container` reads `docker logs <container>` (stderr included), `--log FILE` reads a saved log instead (the tests use it); keeps the `statement:` and `execute <name>:` texts; joins continuation lines; replaces the random scope names; writes sorted distinct lines to `--out`.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools/tests/test_capture_statements.py -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/data/capture_statements.py tools/tests/test_capture_statements.py
git commit -m "test(data): capture PostgreSQL statement texts"
```

### Task 3: Dialect hooks with PostgreSQL text unchanged

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`, `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/Sql/DdlOperations.cs`
- Create: `tests/Darkraise.Tests/Data/Sql/DialectHookTests.cs`

**Interfaces:**
- Consumes: C-10
- Produces: C-1

**Items:** 1

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/DialectHookTests.cs::Postgres_hooks_return_todays_forms` (unit): given `PostgresSqlDialect`, asserts `OrderSetters` returns the setters of a three-setter update unchanged, `Collate("c") == "COLLATE \"c\""` and `NonAssociative` is false for every kind (the forms no golden test covers; the rest is covered by the existing goldens and the capture); fails today because the members do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~DialectHookTests"`
Expected: FAIL — `PlaceholderMode` not defined

- [ ] **Step 3: Implement**

1. Before any source change: start `postgres-18`, find its container with `docker ps --filter name=postgres-18 --format '{{.Names}}'`, set `log_statement = 'all'` (C-10), run `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_REQUIRE=postgres-18 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`, and write `capture_statements.py`'s output to `.dforge/sdd/2026-12-10-data-mysql-provider/capture-baseline.txt` (kept for Task 20).
2. Add C-1's members to `SqlDialect` and implement them in `PostgresSqlDialect` with the text the writer emits today; replace each inline PostgreSQL form in the writer (`SqlDialect`'s generation methods, `SaveCommandBuilder`'s `RETURNING`, identity and `DEFAULT VALUES`, `DdlOperations`' identity and default clauses) with the hook. The placeholder mode keeps PostgreSQL's numbering shared by equal parameters.
3. Restart `postgres-18` (a fresh log), repeat step 1's run into `$SCRATCH/capture-after.txt`; `diff` against the baseline must be empty.
4. Confirm with `git diff --stat tests/` that no existing test's expected SQL text changed.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data" && diff .dforge/sdd/2026-12-10-data-mysql-provider/capture-baseline.txt "$SCRATCH/capture-after.txt"`
Expected: PASS, and `diff` prints nothing

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/Sql/SqlDialect.cs src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs src/Darkraise/Data/SaveCommandBuilder.cs src/Darkraise/Data/Sql/DdlOperations.cs tests/Darkraise.Tests/Data/Sql/DialectHookTests.cs
git commit -m "refactor(data): move PostgreSQL forms into hooks"
```

### Task 4: Provider-neutral messages

**Files:**
- Modify: `src/Darkraise/Data/Providers/DatabaseProvider.cs` and `Providers/Postgres/PostgresProvider.cs` (`ProductName`, `UseCall`), the provider-neutral files whose messages name PostgreSQL (`ContextConnection.cs`, `SaveCommandBuilder.cs`, `ModelTable.cs`, `DbContextOptionsBuilder.cs`, `ContextTransaction.cs`, `DbContext.cs`, `SchemaManager.cs`, `SchemaOperations.cs`, `Query/ExpressionTranslator.cs`, `Query/RawBinder.cs`, `ModelConventions.cs`, `RetryingExecutionStrategy.cs`)
- Create: `tests/Darkraise.Tests/Data/Guards/ProductNameGuardTests.cs`

**Interfaces:**
- Consumes: none
- Produces: `DatabaseProvider.ProductName` and `DatabaseProvider.UseCall` (`"PostgreSQL"`, `"UsePostgres"`)

**Items:** 1

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Guards/ProductNameGuardTests.cs::Neutral_files_name_no_database_product` (unit): scans every `.cs` file under `src/Darkraise/Data` outside `Providers/*` and `Drivers/*` for string literals containing `PostgreSQL`, `Postgres`, `MySQL`, `SQL Server` or `SQLite` (case-sensitive), and the provider-specific root files `*DbContextOptionsExtensions.cs` and `*ContextOptionsBuilder.cs`, excepting `"characters that PostgreSQL text cannot store"` in `src/Darkraise/Jobs`; asserts none; fails today because `SchemaManager.cs`, `RawBinder.cs` and the others hold such literals.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ProductNameGuardTests"`
Expected: FAIL — literals listed

- [ ] **Step 3: Implement**

1. Each listed message takes its provider's wording from the provider (`DatabaseProvider.ProductName`, `DatabaseProvider.UseCall`) or names none; `RawBinder`'s advice names the dialect's quoting (`Quote("name")`); the identifier-limit text moves in Task 10.
2. `ContextLog.cs` is not changed here (Task 15).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data
git commit -m "refactor(data): take product wording from providers"
```

### Task 5: MySQL provider types and UseMySql

**Files:**
- Create: `src/Darkraise/Data/Providers/MySql/MySqlProvider.cs`
- Create: `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs`
- Create: `src/Darkraise/Data/Providers/MySql/MySqlStoreTypeMapping.cs`
- Create: `src/Darkraise/Data/Providers/MySql/MySqlSchema.cs`
- Create: `src/Darkraise/Data/Providers/MySql/MySqlSources.cs`
- Create: `src/Darkraise/Data/Providers/MySql/MySqlTypeNames.cs`
- Create: `src/Darkraise/Data/MySqlDbContextOptionsExtensions.cs`
- Create: `src/Darkraise/Data/MySqlContextOptionsBuilder.cs`
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlStatementTests.cs`
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlOffline.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/LayerTable.cs` (the new folder's row)

**Interfaces:**
- Consumes: C-1
- Produces: C-2 (`UseMySql`, `MySqlContextOptionsBuilder`), C-3, C-12

**Items:** 7

**Depends on:** Task 3, Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/MySqlStatementTests.cs::Select_insert_update_delete_texts` (unit, offline context): a `Where(p => p.Name == name && p.Age > age)` query writes `` SELECT `p`.`Id`, … FROM `People` AS `p` WHERE `p`.`Name` = ? AND `p`.`Age` > ? `` with two parameters; a captured value used twice binds two parameters; an insert of an `AUTO_INCREMENT` entity has no `RETURNING`; fails today because `UseMySql` does not exist.
- `MySqlStatementTests::Use_affected_rows_is_refused` (unit): `UseMySql("Server=x;Use Affected Rows=true")` and `UseMySql(new MySqlSource(new MySqlSourceOptions { UseAffectedRows = true, … }))` each throw `ArgumentException` whose message contains `Use Affected Rows`, before any I/O.
- `MySqlStatementTests::Sources_are_shared_and_not_disposed` (unit): two `UseMySql` calls with one connection string give contexts whose provider holds the same `MySqlSource`; two sources differing only in `Guid Format` give different `ModelKey`s and so two cached models; disposing a context built with `UseMySql(source)` leaves `source` usable.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlStatementTests"`
Expected: FAIL — `UseMySql` not found (compile error)

- [ ] **Step 3: Implement**

1. C-2 and C-3: `UseMySql` overloads mirror `PostgresDbContextOptionsExtensions`; `MySqlSources` keeps one source per connection string; both overloads refuse `Use Affected Rows`.
2. `MySqlSqlDialect`: backtick quoting, `PerOccurrence` placeholders (`?`, one parameter per occurrence, raw SQL holes the same), `<=>`, `CONCAT`, no null ordering, paging per spec §3.4, `SupportsReturning` false, `AUTO_INCREMENT`, `() VALUES ()`; the other members throw `NotSupportedException` naming MySQL until their task.
3. `MySqlStoreTypeMapping`: §3.3's table for `Boolean`, the integer kinds, `String` and `Bytes` (the rest in Task 10); `MaxIdentifierBytes` returns 64 until Task 10 replaces the member.
4. `MySqlProvider.ProductName` `"MySQL"`, `UseCall` `"UseMySql"`.
5. Add the layer row for `Providers/MySql` (references `Drivers/MySql`, not `Providers/Postgres` or `Drivers/Postgres`).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlStatementTests|FullyQualifiedName~Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data
git commit -m "feat(data): add the MySQL provider and UseMySql"
```

### Task 6: Server settings and first save

**Files:**
- Create: `src/Darkraise/Data/Providers/MySql/MySqlServerSettings.cs`
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlServerSettingsTests.cs`
- Modify: `src/Darkraise/Data/Providers/MySql/MySqlProvider.cs`, `src/Darkraise/Data/Providers/DatabaseProvider.cs`, `src/Darkraise/Data/ContextConnection.cs`, `src/Darkraise/Data/SaveExecutor.cs` (the `LastInsertId` key read), `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/ProviderBasics.cs`

**Interfaces:**
- Consumes: C-3
- Produces: C-3 (`MySqlServerSettings`, `CheckServerAsync`)

**Items:** 1

**Depends on:** Task 5

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MySqlServerSettingsTests::Strict_flags` (unit): `MySqlServerSettings.Check("STRICT_ALL_TABLES")` and `Check("ONLY_FULL_GROUP_BY,STRICT_TRANS_TABLES")` pass; `Check("")` and `Check("NO_ZERO_DATE")` throw `InvalidOperationException` whose message contains `sql_mode` and `STRICT_TRANS_TABLES`; fails today because the type does not exist.
- `MySqlServerSettingsTests::Refused_source_is_read_again` (unit, scripted reader): the first read returns `''` and refuses; the second returns `STRICT_TRANS_TABLES` and passes; a third operation reads nothing (cached).
- `ProviderBasics.Save_find_and_query` (integration, `mysql`): creates `People (Id int AUTO_INCREMENT PRIMARY KEY, Name varchar(100), Age int)` by hand, saves two entities, asserts their generated keys are 1 and 2, `FindAsync(2)` returns the second, and `Where(p => p.Age > 30).ToListAsync()` returns the LINQ to Objects rows (A1); fails today because no row of that name exists.
- `ProviderBasics.Non_strict_session_is_refused` (integration, `mysql`): a `MySqlSource` with `Maximum Pool Size=1;Connection Reset=false`, its one connection runs `SET SESSION sql_mode=''` and is returned; a context through `UseMySql(source)` adding an entity throws `InvalidOperationException` naming `sql_mode` on `SaveChangesAsync`, and the table holds no row (A41).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlServerSettingsTests"`
Expected: FAIL — type not found

- [ ] **Step 3: Implement**

1. `DatabaseProvider.CheckServerAsync` runs on the first connection a context rents for an operation; `MySqlProvider` reads `SELECT @@SESSION.sql_mode, @@lower_case_table_names`, caches only a passing result per source, and throws as the test asserts before the operation's first statement.
2. The `lower_case_table_names` value is kept on the cached settings for Task 18.
3. A save reads an `AUTO_INCREMENT` key from `RowReader.LastInsertId` of its own statement (the minimum for this row; the full rules in Task 13); register `ProviderBasics` for `mysql`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlServerSettingsTests" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_provider_basics tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Sql/MySqlServerSettingsTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): refuse a non-strict MySQL sql_mode"
```

### Task 7: Server scope and neutral registration

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Orm/ServerScope.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Orm/PostgresServerScope.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Orm/MySqlServerScope.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (`Neutral` helper)
- Create: `tests/Darkraise.Data.Testing/Behaviour/Orm/Scope.cs` (the first neutral row)

**Interfaces:**
- Consumes: C-2, C-7
- Produces: C-6 (`ServerScope`, `BehaviourSuite.Neutral`)

**Items:** 1

**Depends on:** Task 6, Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `Scope.Round_trip_through_scope` (integration, neutral): creates a table of `int` and `string` columns with `scope.Ddl(postgres, mysql)`, saves and reads an entity through `scope.Options<TContext>()`; on MySQL `scope.DatabaseName` matches `^drt_[0-9a-f]{16}$`, the database's default collation is `utf8mb4_0900_bin`, and after `DisposeAsync` the database no longer exists; fails today because `ServerScope` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"` (build only)
Expected: FAIL — `ServerScope` not found (compile error)

- [ ] **Step 3: Implement**

1. C-6's scope types: `PostgresServerScope` wraps today's `SchemaScope`; `MySqlServerScope` creates its `drt_` database with `DEFAULT COLLATE utf8mb4_0900_bin` (or the server default when asked) and drops it in `DisposeAsync`; `CreateSource` builds a second source with the stated settings.
2. `BehaviourSuite.Neutral(method)` yields `Test(method, "postgres")` under `DATA_DRIVER_POSTGRES` and `Test(method, "mysql")` under `DATA_DRIVER_MYSQL`; row names stay unique.
3. No existing row moves here (C-6's move rule); `Behaviour/Postgres/Model.cs` moves in Task 10.

- [ ] **Step 4: Run test to verify it passes**

Run: `DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Round_trip_through_scope tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on `postgres-18`, `mysql-8.4`, `mysql-9.7`

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing
git commit -m "test(data): run ORM rows over a server scope"
```

### Task 8: Neutral inventory and isolation guards

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/PostgresOnlyRows.cs`
- Create: `tests/Darkraise.Tests/Data/Behaviour/NeutralInventoryTests.cs`
- Modify: `tests/Darkraise.Tests/Data/Behaviour/BehaviourIsolationTests.cs`

**Interfaces:**
- Consumes: C-6
- Produces: C-6 (`PostgresOnlyRows.Reasons`)

**Items:** 1

**Depends on:** Task 7

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `NeutralInventoryTests::Every_neutral_row_has_every_provider` (unit): every public static method of a class in namespace `Darkraise.Data.Testing.Behaviour.Orm` with the row signature is registered in `BehaviourSuite.All` once per compiled provider, and no neutral row is registered for one provider by hand (A3); a fixture registry holding a neutral method registered for `postgres` alone is convicted naming the method; fails today because the guard does not exist.
- `NeutralInventoryTests::Postgres_orm_rows_are_listed_with_reasons` (unit): every row registered for `postgres` from `Behaviour/Postgres` whose class uses `DbContext` is a key of `PostgresOnlyRows.Reasons` with a non-empty reason; a reason of the form `"moves in Task <n>"` is accepted while the move is in progress (A3); a fixture registry holding a `Behaviour/Postgres` ORM row absent from `Reasons` is convicted naming the row; fails today because the type does not exist.
- Extend `BehaviourIsolationTests`: the scan covers `Behaviour/Orm` and `Behaviour/MySql`, accepts `await using var scope = await ServerScope.OpenAsync(…)`, and convicts `SET GLOBAL`, `SET PERSIST`, `CREATE USER` and `CREATE DATABASE` outside a scope in a MySQL row; a fixture holding `SET GLOBAL x = 1` in a MySQL row fails the scan; a leftover check for `drt_` databases runs beside the schema one (A45).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~NeutralInventoryTests|FullyQualifiedName~BehaviourIsolationTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `PostgresOnlyRows.Reasons` lists every ORM row still under `Behaviour/Postgres`, each `"moves in Task <n>"` naming the task that moves it (Tasks 11-20) or its permanent reason (`xmin`, `citext`, chain probes, PostgreSQL raw SQL and DDL probes, the driver).
2. The guards as the tests state; the driver's own MySQL rows (Task 1's probes, `Behaviour/MySql` from the driver epic) pass the isolation scan or carry a listed exception with its reason (the driver's admin rows restore globals in `finally`); `ProviderProbes` is exempted by class name (C-8).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Behaviour"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Behaviour
git commit -m "test(data): guard the neutral behaviour rows"
```

### Task 9: Collations

**Files:**
- Modify: `src/Darkraise/Data/ModelBuilder.cs`, `src/Darkraise/Data/Metadata/Builders/PropertyBuilder.cs`, the runtime property metadata under `src/Darkraise/Data/Metadata/`, `src/Darkraise/Data/Sql/DdlOperations.cs`
- Create: `tests/Darkraise.Tests/Data/Model/CollationTests.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/Collations.cs`

**Interfaces:**
- Consumes: C-1 (`Collate`), C-6
- Produces: C-2 (`UseCollation`)

**Items:** 1

**Depends on:** Task 7

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `CollationTests::Property_and_model_collations` (unit, offline DDL for both providers): `Property(p => p.Name).UseCollation("c1")` writes `COLLATE "c1"` on PostgreSQL and `COLLATE c1` on MySQL after that column's type; `ModelBuilder.UseCollation("c2")` adds it to every other string column; with neither, no DDL contains `COLLATE` (A8); fails today because `UseCollation` does not exist.
- `CollationTests::Refusals_and_inheritance` (unit): a collation on an `int` property fails model building naming the property; a MySQL collation name with a space fails naming it; a foreign-key string column with no collation under a principal column with `c1` gets `COLLATE c1` on MySQL; both set and different fails model building naming both properties (A7, A8).
- `Collations.Default_is_case_insensitive` (integration, `mysql`, a scope database created with the server default collation): `Where(p => p.Name == "bob")` returns the row named `"Bob"`; on a column with `UseCollation("utf8mb4_0900_bin")` it does not (A9).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~CollationTests"`
Expected: FAIL — `UseCollation` not found

- [ ] **Step 3: Implement**

1. C-2's `UseCollation` on both builders (a property's wins); the runtime property carries its collation; DDL writes `Collate(name)` after the type.
2. MySQL checks the name is letters, digits and underscores; the foreign-key inheritance and the both-set check run in MySQL model building.
3. `MySqlServerScope` gains an option to create its database with the server default collation, used by `Collations`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~CollationTests" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_collations tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model/CollationTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): add UseCollation for both providers"
```

### Task 10: Store types and model rules

**Files:**
- Modify: `src/Darkraise/Data/Providers/MySql/MySqlStoreTypeMapping.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs` (`DateTimeKindOf`, `Reads`, `ReadType`, `WrittenType`), `src/Darkraise/Data/Sql/StoreTypeMapping.cs` (`keyed`, `MaxIdentifierLength`, `IdentifierLimitText`), `src/Darkraise/Data/Providers/Postgres/PostgresStoreTypeMapping.cs`, the identifier shortening and explicit-name check (`ModelTable.cs`), `src/Darkraise/Data/ModelConventions.cs` (MySQL model failures); move the ORM rows of `Behaviour/Postgres/Model.cs` that need no PostgreSQL feature to `Behaviour/Orm/` (C-6 move rule)
- Create: `tests/Darkraise.Tests/Data/Model/MySqlStoreTypeTests.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/StoreTypes.cs`

**Interfaces:**
- Consumes: C-3, C-4
- Produces: C-4

**Items:** 9, 13

**Depends on:** Task 9

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MySqlStoreTypeTests::Default_store_types` (unit, C-12): each kind maps to §3.3's type (`decimal(65,28)`, `char(36)` / `binary(16)` by `GuidFormat`, `time(6)`, `datetime(6)` for `DateTime` and `DateTimeOffset`); an unbounded string in a key, index or foreign key is `varchar(255)`, any other `longtext`; `HasMaxLength(16383)` is `varchar(16383)` and `HasMaxLength(16384)` `longtext`; bytes `varbinary(255)`, `longblob`, `varbinary(65535)`, and `longblob` at 65,536 (A6); fails today because the mapping lacks these rules.
- `MySqlStoreTypeTests::Model_failures` (unit): an identity on a `Guid`, on a composite key column, on two properties; a non-`AUTO_INCREMENT` database-generated key; a `timestamp` column type; and a row version with a refused configuration each fail model building naming the property; `HasColumnName` on a row version is accepted (A7).
- `MySqlStoreTypeTests::Identifier_limits` (unit): a 65-character convention name is shortened to 64 characters on MySQL; an explicit 65-character name fails before any statement with a message containing `over MySQL's 64 characters`; an explicit 64-byte name on PostgreSQL fails with `over PostgreSQL's 63 bytes` (A28, register 13).
- `MySqlStoreTypeTests::DateTime_kinds` (unit, offline save): a `Local` and an `Unspecified` `DateTime` on a `datetime(6)` column throw the `timestamptz` rule's exception before any I/O (A10).
- The moved `Model` rows (integration, neutral) pass on `postgres-18`, `mysql-8.4` and `mysql-9.7` (C-6 move rule).
- `StoreTypes.Every_kind_round_trips` (integration, `mysql`): every scalar kind round-trips through save, `FindAsync` and a query, `Guid` under both `GuidFormat` values, `decimal` at 28 digits, `DateTimeOffset` with offset zero, every `DateTime` read with `Kind` `Utc`; an `int` property over `int unsigned`, arithmetic over it with a negative difference returning C#'s value, and a `bigint unsigned` above `long.MaxValue` failing the read naming the column (A10, A11).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlStoreTypeTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `StoreType(kind, maxLength, keyed)` across both mappings (PostgreSQL ignores `keyed`); the model passes whether the column is in a key, index or foreign key. `MaxIdentifierLength` and `IdentifierLimitText` replace `MaxIdentifierBytes` (C-4); shortening counts in the mapping's unit; explicit-name failures read `over <IdentifierLimitText>`.
2. MySQL's table, thresholds, `DateTimeKindOf("datetime…") == Utc`, the binder's `Utc` kind on reads, `Decimal`'s written, read and cast type `decimal(65,28)`, unsigned types accepted with arithmetic cast to `SIGNED` by the `ArithmeticOperand` rule.
3. The model failures run only under the MySQL provider; messages name the property and MySQL's requirement.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlStoreTypeTests|FullyQualifiedName~Darkraise.Tests.Data.Model" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_store_types,<the moved Model rows' names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model tests/Darkraise.Data.Testing
git commit -m "feat(data): map MySQL store types and model rules"
```

### Task 11: Expression forms and querying rows

**Files:**
- Modify: `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs`, `src/Darkraise/Data/Drivers/MySql/Types/` (the `Boolean` getter in both protocols), `tests/Darkraise.Imaging.Testing/Fuzzing/MySqlValuesTarget.cs`; move `Behaviour/Postgres/Querying*.cs`, `GroupingQueries.cs`, `CollectionQueries.cs`, `RelationshipQueries.cs` ORM rows that seed by hand-written DDL to `Behaviour/Orm/` (C-6 move rule; rows seeded by `EnsureCreatedAsync`, `ReadmeQueries.cs` among them, move in Task 17)
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlExpressionTests.cs`

**Interfaces:**
- Consumes: C-1, C-6
- Produces: none

**Items:** 5

**Depends on:** Task 10, Task 1

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MySqlExpressionTests::Forms` (unit, C-12): integer `/` writes `DIV`, a decimal `/` writes `/` and its outer select item `CAST(… AS DECIMAL(65,28))`; `a == b` over a nullable writes `<=>`; `string.Concat` writes `CONCAT`; `x.Name.Contains(y)` writes `LOCATE(?, …) > 0`; `Trim()` writes `REGEXP_REPLACE(…, ?, '')` with the pattern parameter; `LIKE` writes an `ESCAPE` clause independent of `NO_BACKSLASH_ESCAPES`; `a = b LIKE c` is parenthesised; date parts and `Date` as §3.4; `Sum` over `int` writes `CAST(COALESCE(SUM(x), 0) AS SIGNED)`; set operations parenthesise each operand; a derived table with two columns of one name gets distinct aliases (Task 1's probe); no `IN (subquery)` is ever written; one test per precedence pair of comparison, `IS`, `LIKE`, `IN`; fails today because the MySQL dialect throws `NotSupportedException` for these members.
- `MySqlExpressionTests::Json_column_refused` (unit): equality, `GroupBy` and `Distinct` on a `json` column fail translation naming the column (A30).
- Extend the driver's value tests (`tests/Darkraise.Tests/Data/Drivers/MySql`): `GetBoolean` over `INT` and `BIGINT` returns `false` for 0 and `true` for 2 in the text and binary protocols (A22); fails today because the getter refuses those types.
- Moved querying rows (integration, `postgres` and `mysql`): every row moved under C-6's move rule (no list `Contains`, raw SQL or PostgreSQL function) passes on both providers; a new neutral row `QueryingValues.Arithmetic_and_aggregates` asserts integer division, `Sum` and `Average` over integers return C#'s values and types, `Select(p => p.Age > 30)` reads `bool`, and a decimal division and decimal `Average` with a non-terminating result return C#'s values to 28 digits (A21); `QueryingValues.Trim_removes_csharp_whitespace` (A30).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlExpressionTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The remaining MySQL dialect members of §3.4, with Task 1's recorded fallbacks applied (group keys holding a captured value, duplicate derived-table names, paging, date extremes).
2. The driver's `Boolean` getter reads every integer type in both protocols; the `data-mysql-values` target's inputs cover integer columns read as `Boolean`; amend the driver spec's §3.6 row and the driver README's value table.
3. Move the querying rows to `Behaviour/Orm` over `ServerScope`; remove them from `PostgresOnlyRows`' "moves in" entries; rows that depend on `citext`, `jsonb` or PostgreSQL functions stay with a permanent reason.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlExpressionTests|FullyQualifiedName~Drivers.MySql|FullyQualifiedName~Darkraise.Tests.Data.Query" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Quer tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on `postgres-18`, `mysql-8.4`, `mysql-9.7`

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data tests/Darkraise.Data.Testing tests/Darkraise.Imaging.Testing/Fuzzing/MySqlValuesTarget.cs docs/dforge/specs/2026-12-09-data-mysql-driver-design.md
git commit -m "feat(data): translate queries for MySQL"
```

(`docs/dforge/...` is staged with `git add -f`.)

### Task 12: Padded IN lists

**Files:**
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs` (`Contains` over a parameter), `src/Darkraise/Data/QueryExecutor.cs` (finishing the text per bucket sizes), `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs`
- Create: `tests/Darkraise.Tests/Data/Query/PaddedListTests.cs`

**Interfaces:**
- Consumes: C-1 (`PlaceholderMode`)
- Produces: none

**Items:** 6

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `PaddedListTests::Bucket_sizes` (unit, C-12): lists of length 0 writes `FALSE`; lengths 1 to 1,024 produce exactly the 11 texts of bucket sizes 1, 2, 4, …, 1,024, the extra places repeating the last value; 1,025 pads to 2,048; the per-shape cache holds at most 16 texts, least recently used evicted; a list whose padding alone would pass 65,535 placeholders is written at its exact length; a list of 65,536 throws `NotSupportedException` naming 65,535 before any I/O (A18, A19); fails today because MySQL's `Contains` throws.
- Neutral row `Querying.Contains_lists` (integration, both providers): lists of lengths 0 to 1,024 with and without nulls over nullable and non-nullable columns return the LINQ to Objects rows; a query with two lists does too; a `Contains` inside `ExecuteDeleteAsync` deletes the LINQ to Objects rows (A18).
- Neutral row `Querying.Captured_value_twice` (integration): a captured value used twice returns the LINQ to Objects rows (A20).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PaddedListTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The shape cache keeps one translation; on MySQL the text is finished at execution for the arguments' bucket sizes and cached on the shape keyed by those sizes (at most 16, LRU).
2. PostgreSQL keeps `= ANY($n)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PaddedListTests|FullyQualifiedName~Darkraise.Tests.Data.Query" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Contains_lists,Captured_value_twice tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Query/PaddedListTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): pad MySQL IN lists to bucket sizes"
```

### Task 13: Inserts, generated keys and graphs

**Files:**
- Modify: `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs`, `src/Darkraise/Data/SaveLevels.cs`; move the ORM rows of `Behaviour/Postgres/Saving.cs`, `SavingEntities.cs` and `Relationships.cs` that seed by hand-written DDL to `Behaviour/Orm/` (C-6 move rule; `ReadmeSaving.cs`, `ReadmeRelationships.cs` and rows seeded by `EnsureCreatedAsync` move in Task 17)
- Create: `tests/Darkraise.Tests/Data/Saving/MySqlSaveTests.cs`

**Interfaces:**
- Consumes: C-1 (`SupportsReturning`, `EmptyInsertValues`, `ColumnDefault`), C-6
- Produces: none

**Items:** 4

**Depends on:** Task 10

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `MySqlSaveTests::Read_back_pair` (unit, C-12): an insert of an entity with a `HasDefaultValueSql` column writes the `INSERT` followed by `SELECT <columns> FROM t WHERE <key> = LAST_INSERT_ID()` in one batch; with a client key, the key's parameter; a lone such insert does not take `RunAloneAsync`; a `longtext` default writes `DEFAULT (<sql>)`; fails today because MySQL saves have no read-back.
- `MySqlSaveTests::One_batch_per_level` (unit, recorded batches): a graph of 3 principals and 6 dependents on MySQL sends 2 batches, the second carrying the principals' generated keys as parameters.
- Neutral row `SavingEntities.Graph_with_generated_keys` (integration): saving the graph succeeds, the dependents hold the generated keys, a column with a database default not written holds the database's value afterwards, a `longtext` column with `HasDefaultValueSql` among them (A14).
- MySQL row `Mysql_saving_failed_read_back_commits_nothing` (integration): a lone insert whose read-back `SELECT` fails (a column dropped between model and table) commits no row (A14).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlSaveTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. With `SupportsReturning` false: generated keys from `RowReader.LastInsertId` of the insert's own statement; other generated values through the paired `SELECT` in the same batch, read as PostgreSQL's `RETURNING` row; such a pair runs in the save's transaction, never alone.
2. One `DatabaseBatch` per dependency level; `ChainedSaves` false on MySQL.
3. Move the saving and relationship rows to `Behaviour/Orm`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlSaveTests|FullyQualifiedName~Darkraise.Tests.Data.Saving" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Saving,Relationship tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on all three servers

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving tests/Darkraise.Data.Testing
git commit -m "feat(data): save graphs on MySQL without RETURNING"
```

### Task 14: Row-version counter

**Files:**
- Modify: `src/Darkraise/Data/Sql/StoreTypeMapping.cs` (`ClientBumped`), `src/Darkraise/Data/Providers/MySql/MySqlStoreTypeMapping.cs`, `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs` (apply after commit); move `Behaviour/Postgres/ConcurrencyTokens.cs` and `ConflictResolution.cs` ORM rows to `Behaviour/Orm/`
- Create: `tests/Darkraise.Tests/Data/Saving/RowVersionCounterTests.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/RowVersions.cs`

**Interfaces:**
- Consumes: C-4 (`ClientBumped`), C-6
- Produces: none

**Items:** 1

**Depends on:** Task 13

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `RowVersionCounterTests::Statements` (unit, C-12): a `uint` row version's column is `int unsigned NOT NULL DEFAULT 0`; an insert writes the property's value with no read-back; an update writes `Version = ?` (original + 1, `uint.MaxValue` + 1 written as 0) and `AND Version = ?`; a delete writes only `AND Version = ?` (A12); fails today because MySQL refuses a `uint` row version.
- `RowVersionCounterTests::Applied_after_commit` (unit, scripted failure): a save that fails on its last statement leaves the tracker's version at its original value, and a replay writes the same original value again (A15, A17).
- `RowVersions.Counter_bumps_and_conflicts` (integration, `mysql`): each save of a change increments the stored version; a concurrent change makes the second save throw `DbUpdateConcurrencyException`; `ExecuteUpdateAsync` on a row-versioned entity increments the stored version, from `uint.MaxValue` to 0 (A12).
- `RowVersions.Raw_update_is_not_detected` (integration, `mysql`): a raw `UPDATE` that leaves the counter unchanged is not detected by the next save (A13).
- `RowVersions.Reload_in_repeatable_read` (integration, `mysql`): inside a user transaction at the default level, `ReloadAsync` after a conflict returns the snapshot and the next save fails again; begun at `READ COMMITTED` the reload sees the other session's row and the save succeeds (A43).
- Moved neutral concurrency rows pass on both providers.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~RowVersionCounterTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `TryRowVersion(typeof(uint))` on MySQL gives a client-bumped column named after the property; `EnsureCreatedAsync` creates it only for the client flavour; `HasColumnName` accepted.
2. The bumped value is carried like a read-back value and applied to the tracker only after the commit.
3. Move the neutral concurrency rows; rows that read `xmin` stay PostgreSQL-only with that reason.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~RowVersionCounterTests|FullyQualifiedName~Darkraise.Tests.Data.Saving" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Concurrency,Conflict,Mysql_row_versions tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving tests/Darkraise.Data.Testing
git commit -m "feat(data): bump the MySQL row-version counter"
```

### Task 15: Transactions, failures and retries

**Files:**
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`, `src/Darkraise/Data/Drivers/DatabaseTransaction.cs` and their PostgreSQL and MySQL overrides (C-11), `src/Darkraise/Data/SaveExecutor.cs`, `src/Darkraise/Data/ContextTransaction.cs`, `src/Darkraise/Data/ContextLog.cs`, `tests/Darkraise.Data.Testing/Behaviour/MySql/Transactions.cs` (`Deadlock_and_lost` through `SaveChangesAsync`); move `Behaviour/Postgres/ContextTransactions.cs`, `UserSavepoints.cs`, `SavingFailures.cs` ORM rows to `Behaviour/Orm/`
- Create: `tests/Darkraise.Tests/Data/Saving/MySqlTransactionTests.cs`

**Interfaces:**
- Consumes: C-6
- Produces: C-11

**Items:** 3, 11, 15

**Depends on:** Task 14

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `MySqlTransactionTests::Lost_transaction` (unit, scripted driver): inside a user transaction, a save whose statement fails with 1213 throws `DbUpdateException` saying the transaction was rolled back, and the next command throws `InvalidOperationException` until `RollbackAsync` (A16); fails today because the save rolls back to its savepoint.
- `MySqlTransactionTests::Broken_session_from_connection_state` (unit): an error the driver reports with `Severity "ERROR"` on a connection the driver marks broken sets `MayBeBroken`; disposal sends no `ROLLBACK` (A38).
- Neutral row `SavingFailures.Failed_last_statement_commits_nothing` (integration): a save failing on its last statement outside a user transaction commits none of its rows; a row-versioned entity in it keeps its original version (A15, register 11).
- Neutral row `ContextTransactions.Constraint_failure_keeps_transaction` (integration): a constraint failure inside a user transaction leaves it usable and the next save commits (A16).
- MySQL rows: `Mysql_transactions_deadlock_and_lost` runs its deadlock through a context's `SaveChangesAsync` (A39, register 15); `Mysql_saving_retried_deadlock` replays a deadlocked save under the retrying strategy, including a row-versioned entity ending one version above its original (A17); `Mysql_saving_sensitive_logging` shows no parameter value with logging off and the value with it on, and a server-ended session inside a context transaction disposes without throwing and logs no unsent `ROLLBACK` (A38).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlTransactionTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. A save outside a user transaction opens one and rolls it back whole on failure; inside one it takes its savepoint; a transaction the driver reports lost turns the save's failure into `DbUpdateException` and leaves the driver's refusal in place.
2. C-11's seams; `ContextLog` reads `DatabaseConnection.IsBroken`, not `Severity`, and the save path reads `DatabaseTransaction.IsLost`.
3. The retrying strategy replays saves failing with `IsTransient` (1213, 1205) outside a user transaction.
4. Rewrite the driver's `Transactions.Deadlock_and_lost` to use a MySQL context; move the neutral rows.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlTransactionTests|FullyQualifiedName~Darkraise.Tests.Data.Saving" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Transaction,Savepoint,SavingFailures,Mysql_saving tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Saving tests/Darkraise.Data.Testing
git commit -m "feat(data): handle MySQL transaction failures"
```

### Task 16: Bulk statements and setter order

**Files:**
- Modify: `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs` (`KeyedUpdate`, `KeyedDelete`, `OrderSetters`), `src/Darkraise/Data/BulkExecutor.cs` (`Prepare` calls `OrderSetters`), `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs` (row-version bump setter; provider wording of "which the database writes"); move `Behaviour/Postgres/BulkStatements.cs` and `BulkExecution.cs` ORM rows to `Behaviour/Orm/`
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlSetterOrderTests.cs`

**Interfaces:**
- Consumes: C-1 (`OrderSetters`), C-6
- Produces: C-9

**Items:** 1

**Depends on:** Task 14

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `MySqlSetterOrderTests::Orders_and_refusals` (unit, C-12): a three-setter chain written assigner first is reordered so each reader precedes the assignment it reads; a self-read (`x.A = x.A + 1`) beside other setters keeps the caller's order; a swap and a three-column rotation throw `NotSupportedException` naming both properties as `Type.Property` and `MySQL` (C-9); a keyed update whose setter reads another setter's column throws the same; a keyed setter reading the row version throws naming the row-version property; the bump setter is last; `PostgresSqlDialect.OrderSetters` returns the input unchanged; fails today because MySQL bulk updates throw `NotSupportedException` for the keyed forms and no ordering exists.
- `MySqlSetterOrderTests::Keyed_texts` (unit): keyed update `UPDATE t AS a INNER JOIN (source) AS s ON keys SET a.c = …`, keyed delete `DELETE a FROM t AS a INNER JOIN (source) AS s ON keys`, bump `` `u`.`Version` = IF(`u`.`Version` = 4294967295, 0, `u`.`Version` + 1) ``.
- Neutral rows (integration, both providers): `BulkStatements.Chained_setters` (`SetProperty(x => x.A, x => x.A + 1).SetProperty(x => x.B, x => x.A)` leaves `B` holding the old `A`); `BulkStatements.Self_read_beside_others`; `BulkStatements.Keyed_self_read_and_joined_column`; the moved bulk rows return the counts PostgreSQL returns for the same seed (A23).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlSetterOrderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `OrderSetters` (spec §3.7): reads computed on the SQL tree after `KeyedUpdate`'s rebinding (target-alias column references, outer references in subqueries included, `s` columns excluded, a setter's own column excluded); direct form: repeatedly write the earliest setter in the caller's order whose column no unwritten setter reads, refuse when none qualifies; keyed form: refuse any cross-read; the bump setter takes part as an ordinary setter.
2. `BulkExecutor.Prepare` calls it before `RawSqlExecutor.RunAsync`; a refusal is never cached.
3. If Task 1's left-to-right probe disagreed, the direct form refuses every cross-read instead (the spec's fallback).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlSetterOrderTests|FullyQualifiedName~Bulk" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Bulk tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on all three servers

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Sql/MySqlSetterOrderTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): order MySQL bulk-update setters"
```

### Task 17: Schema creation without transactions

**Files:**
- Modify: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSchema.cs`, `src/Darkraise/Data/SchemaManager.cs`, `src/Darkraise/Data/Providers/MySql/MySqlProvider.cs` (`ManagesDatabase`); move the ORM rows of `Behaviour/Postgres/SchemaCreation.cs`, `ReadmeQueries.cs`, `ReadmeSaving.cs`, `ReadmeRelationships.cs` and every other row seeded by `EnsureCreatedAsync` to `Behaviour/Orm/` (C-6 move rule)
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlDdlTests.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/SchemaCreation.cs`

**Interfaces:**
- Consumes: C-3, C-4, C-6
- Produces: C-5

**Items:** 8

**Depends on:** Task 14, Task 9

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `MySqlDdlTests::Golden_ddl` (unit, C-12): the golden model's DDL on MySQL writes every §3.3 type, `AUTO_INCREMENT`, keys, indexes, foreign keys and `DEFAULT (…)` where needed (A5, as PostgreSQL's a18); fails today because MySQL's schema part throws.
- `MySqlDdlTests::Lock_names` (unit): lock names start `darkraise_schema_`, fit 64 characters, differ for two databases holding the same model, and one per named schema precedes the tables' lock (A46).
- `SchemaCreation.Create_twice_and_concurrently` (integration, `mysql`): `EnsureCreatedAsync` creates every table, index and foreign key; a second call runs no DDL and returns false; two concurrent calls complete, one true and one false; while another session holds the lock past the command timeout the call throws `DatabaseTimeoutException` naming the lock and runs no DDL (A24).
- `SchemaCreation.Two_databases_do_not_wait` (integration, `mysql`): concurrent calls for one model in two scope databases do not wait on each other (A46).
- `SchemaCreation.Managed_database_and_schemas` (integration, `mysql`): with `ManageDatabase()` a missing database is created with its tables and dropped by `EnsureDeletedAsync`; without it neither call creates or drops one; a table mapped with a schema is created in that database, created if missing, never dropped (A26, A27).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDdlTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. C-5 on both schemas; `SchemaManager` takes the transaction on PostgreSQL as today and, when `TransactionalDdl` is false, takes the same locks in the same order through `AcquireLock` (name: `darkraise_schema_` + a hash of the lock key and `DATABASE()`), runs the DDL without a transaction and releases with `RELEASE_ALL_LOCKS()` in `finally`; wait = command timeout − 1 s (≥ 1 s), `-1` for zero; 0 or NULL throws `DatabaseTimeoutException`.
2. The existing tables come from one `information_schema.TABLES` query over the model's schemas; matching uses `TableNameComparer` (Task 18 tests the case rules).
3. `ManageDatabase()`: create and drop through a connection naming no database; `ClearIdle()` before the drop.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlDdlTests|FullyQualifiedName~Schema" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Schema tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on all three servers

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Sql/MySqlDdlTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): create MySQL schemas under a lock"
```

### Task 18: Schema creation recovery and case rules

**Files:**
- Modify: `src/Darkraise/Data/SchemaManager.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSchema.cs`, `tests/Darkraise.Data.Testing/Behaviour/MySql/SchemaCreation.cs`, `tools/data/mysql/init-8.4.sql`, `tools/data/mysql/init-9.7.sql` (a `CREATE`-without-`DROP` role), `tools/data/servers.py` (`mysql_roles`: the role `create_only`), `tools/tests/test_data_servers.py`
- Create: `tests/Darkraise.Tests/Data/Sql/TableNameMatchTests.cs`

**Interfaces:**
- Consumes: C-5, C-6
- Produces: none

**Items:** 8

**Depends on:** Task 17

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `TableNameMatchTests::By_lower_case_table_names` (unit): at 0 `Jobs` and `jobs` differ; at 1 and 2 they match with `OrdinalIgnoreCase`; fails today because matching is ordinal.
- `TableNameMatchTests::Retry_rules` (unit, scripted failures): under the retrying strategy, a failure whose cleanup succeeded is replayed from an empty set; one whose cleanup failed is not replayed and throws the original exception; the cleanup runs with no cancellation token.
- `SchemaCreation.Failed_create_cleans_up` (integration, `mysql`): a `CREATE` failing on the second table (a bad default) drops the tables created in that call and leaves pre-existing ones; for the role holding `CREATE` and not `DROP`, the cleanup is denied, the original exception is thrown, a Warning names the tables left, and the next call refuses the partial set with no DDL and a message holding the `DROP TABLE IF EXISTS` text; a partial set made by hand-written DDL is refused the same way (A25).
- `SchemaCreation.Case_insensitive_server` (integration, every `mysql` server, asserting only where `lower_case_table_names` is not 0): a second `EnsureCreatedAsync` for a model whose table names hold capitals returns false and runs no DDL (A42).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TableNameMatchTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `TableNameComparer` from the cached `MySqlServerSettings`.
2. The failure path of spec §3.8: classified as a lone statement written; one `DROP TABLE IF EXISTS` of the tables created in the call, never a schema; failed cleanup logs a Warning naming the tables and rethrows the original; the partial-set refusal's MySQL message holds the exact `DROP TABLE IF EXISTS …` text.
3. Add the `create_only` role to both init scripts and to `mysql_roles`, with a `test_data_servers.py` case that the MySQL entry announces it.
4. Run `Case_insensitive_server` and the probe container of Task 1 (re-created by hand) once.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~TableNameMatchTests" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Mysql_schema_creation tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`, then the same against the case-insensitive servers file
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Sql/TableNameMatchTests.cs tests/Darkraise.Data.Testing tools/data/mysql tools/data/servers.py tools/tests/test_data_servers.py
git commit -m "feat(data): recover MySQL schema creation"
```

### Task 19: Raw SQL on MySQL

**Files:**
- Modify: `src/Darkraise/Data/RawSqlExecutor.cs`, `src/Darkraise/Data/Query/RawBinder.cs`, `src/Darkraise/Data/Providers/MySql/MySqlSqlDialect.cs`; move `Behaviour/Postgres/RawQuerying.cs` and `RawExecuting.cs` ORM rows to `Behaviour/Orm/`
- Create: `tests/Darkraise.Tests/Data/Sql/MySqlRawSqlTests.cs`

**Interfaces:**
- Consumes: C-1 (`PlaceholderMode`), C-6
- Produces: none

**Items:** 1

**Depends on:** Task 12

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `MySqlRawSqlTests::Holes_and_arrays` (unit, C-12): `FromSql($"… {a} … {b} … {a}")` sends three `?` parameters in text order; an array-valued hole throws before any I/O with a message containing `IN (?, …)`; `ExecuteSqlRawAsync` with no argument uses the script path; fails today because MySQL raw SQL is not wired.
- Neutral rows (integration, both providers, raw texts per provider through `scope.Provider`): `FromSql`, `FromSqlRaw`, `SqlQuery`, `ExecuteSqlAsync`, `ExecuteSqlRawAsync`; a composed raw root returns what LINQ to Objects returns; a two-statement script runs (A29).
- MySQL row `Mysql_raw_datetime_kinds` (integration): `SqlQuery<DateTime>` over a `DATETIME` column gives `Kind` `Utc`; over a `TIMESTAMP` column it gives the session time zone's wall clock with `Kind` `Unspecified` (`RowReader` exposes no server type, Assumptions), which the porting guide states (A29).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlRawSqlTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Raw holes become `?` per occurrence; array holes refused on MySQL; the binder gives a `DATETIME` read `Utc`.
2. Move the raw rows; PostgreSQL's raw DDL probes stay PostgreSQL-only with their reason.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~MySqlRawSqlTests|FullyQualifiedName~Raw" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Raw tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Sql/MySqlRawSqlTests.cs tests/Darkraise.Data.Testing
git commit -m "feat(data): run raw SQL on MySQL"
```

### Task 20: Suite move completion and counts

**Files:**
- Modify: the remaining ORM row files under `tests/Darkraise.Data.Testing/Behaviour/Postgres/` (moved to `Behaviour/Orm/` or given a permanent reason), `Behaviour/Postgres/PostgresOnlyRows.cs`, `tests/Darkraise.Tests/Data/Behaviour/NeutralInventoryTests.cs`, `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml`, `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: C-6
- Produces: none

**Items:** 1

**Depends on:** Task 19, Task 18, Task 16, Task 15

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Behaviour/NeutralInventoryTests.cs::Postgres_orm_rows_are_listed_with_reasons`**

- The test accepts no `"moves in Task <n>"` reason except `"moves in Task 21"` (the job store rows, which Task 21 moves and whose guard it tightens to none), and asserts the set of row names registered for `postgres` equals the set recorded before Task 7 (`tests/Darkraise.Tests/Data/Behaviour/PostgresRowNames.txt`, written from `git show <Task 7's parent>:tests/Darkraise.Data.Testing/BehaviourSuite.cs` at the start of this task) plus the rows this epic adds by name (A2, A3); fails today because "moves in" reasons remain.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~NeutralInventoryTests"`
Expected: FAIL — rows still marked "moves in"

- [ ] **Step 3: Implement**

1. Move every remaining ORM row that needs no PostgreSQL feature; give each that stays a permanent reason (`xmin`, `citext`, chain probes, PostgreSQL raw SQL and DDL probes, the driver).
2. Run the whole behaviour suite against `postgres-14`, `postgres-18`, `mysql-8.4`, `mysql-9.7` under xUnit, then against the case-insensitive 8.4 container once.
3. Raise the data steps' timeouts in proportion to the measured run time and update `test_workflows.py`'s pins; the `--minimum-expected-tests` counts are set in Task 26, after the last task that adds rows.
4. Repeat Task 3's capture against `postgres-18` into `$SCRATCH/capture-final.txt`; `comm -23 .dforge/sdd/2026-12-10-data-mysql-provider/capture-baseline.txt "$SCRATCH/capture-final.txt"` must print nothing (both files are sorted), and each line `comm -13` prints is traced in the ledger to a row this epic added or to `COLLATE` written for `UseCollation`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Behaviour" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_REQUIRE=postgres-14,postgres-18,mysql-8.4,mysql-9.7 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests" && python3 -m unittest discover -s tools/tests`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests .github/workflows tools/tests
git commit -m "test(data): finish the provider-neutral suite"
```

### Task 21: Job storage on MySQL

**Files:**
- Modify: `src/Darkraise/Jobs/Storage/Database/DatabaseJobStorage.cs` (error-code checks), `src/Darkraise/Jobs/Storage/Database/README.md`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs`; move every store row of `Behaviour/Postgres/JobStore*.cs` except the four PostgreSQL-only ones to `Behaviour/Orm/` over `ServerScope`, registered with `BehaviourSuite.Neutral` (one row per store row and provider)
- Create: `tests/Darkraise.Data.Testing/Behaviour/MySql/JobStore.cs`
- Create: `tests/Darkraise.Tests/Data/Jobs/JobStoreErrorCodeTests.cs`

**Interfaces:**
- Consumes: C-2, C-6
- Produces: none

**Items:** 2

**Depends on:** Task 20

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

- `JobStoreErrorCodeTests::Codes` (unit): a `DatabaseServerException` with SQLSTATE `42S02` is a missing table, `42S22` a missing column, `23000` with `ErrorNumber` 1062 a unique violation, `23000` with another number not; PostgreSQL's `42P01`, `42703`, `23505` still match; fails today because only PostgreSQL's codes match.
- The moved store rows (integration, neutral, per row): `JobStorageContract.Cases` and every store row except the four PostgreSQL-only ones pass on both providers, MySQL through `UseDatabaseStorage(db => db.UseMySql(…))`, including `Jobs_sixteen_fetchers_claim_each_job_once`, `Jobs_two_sweeps_return_each_abandoned_job_once`, `Jobs_of_two_advances_with_one_expectation_one_wins`; over same-named tables without the claim columns the store throws its documented `InvalidOperationException` (A31).
- MySQL rows: `Mysql_job_store_golden_ddl` (the three tables' DDL), `Mysql_job_store_bounded_reads_use_indexes` (`EXPLAIN` of `OldestEnqueued`, `DueScheduled`, `ReadyForRetry`, `Abandoned` and the purge candidates names their index), `Mysql_job_store_ids_follow_collation` (two ids differing only in case are one row under the default collation, two under a binary one) (A31).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreErrorCodeTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The store's code checks only (no statement or table change); `JobStoreGuardTests` still passes.
2. README: MySQL beside PostgreSQL 14 and 18; the isolation rule; the serialization-failure sentence for PostgreSQL and the deadlock-1213 sentence for MySQL; ids compare under the database collation and the binary-collation advice; the MySQL table shape frozen from this epic.
3. The four PostgreSQL-only rows stay in `Behaviour/Postgres` with their reasons in `PostgresOnlyRows`; `NeutralInventoryTests::Postgres_orm_rows_are_listed_with_reasons` now accepts no `"moves in Task <n>"` reason at all. A row failing for any other reason stops the plan for a ruling.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~JobStoreErrorCodeTests|FullyQualifiedName~Darkraise.Tests.Data.Jobs" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Jobs tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS on all three servers

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Storage/Database tests/Darkraise.Tests/Data/Jobs tests/Darkraise.Data.Testing
git commit -m "feat(jobs): run the database job store on MySQL"
```

### Task 22: Single-provider builds and the map check

**Files:**
- Modify: `tools/data/map_check.py`, `tools/tests/test_map_check.py`, `.github/workflows/portable-tests.yml` (the `Data driver selection` step's matchers), `tests/Darkraise.Data.AotTests/` (MySQL servers announced)

**Interfaces:**
- Consumes: C-3
- Produces: none

**Items:** 12

**Depends on:** Task 20

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_map_check.py::MapCheckTests`**

- A map holding a `Darkraise.Data.Providers.MySql` symbol fails the `postgres` check; one holding `Darkraise.Data.Providers.Postgres` fails the `mysql` check; a default map with only one provider fails (A32); fails today because no MySQL provider matcher exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_map_check.py -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The matchers of spec §3.13 Map check.
2. Publish `darkraise-data-tests` three times under the memory cap (default, `-p:DataDrivers=postgres`, `-p:DataDrivers=mysql`) into `$SCRATCH`, run `map_check.py` on each, run the default build against the four servers and compare its totals with a fresh xUnit run of the same servers; delete the publish outputs.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`, then the three `map_check.py` invocations the `Data driver selection` step runs, on Step 3's three maps
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/data/map_check.py tools/tests/test_map_check.py .github/workflows/portable-tests.yml tests/Darkraise.Data.AotTests
git commit -m "test(data): check MySQL provider trimming"
```

### Task 23: Sample on MySQL

**Files:**
- Modify: `samples/Darkraise.Data.Sample/Program.cs`, `Scenarios.cs`, `README.md`, `tests/Darkraise.Tests/Data/Porting/SampleUsageTests.cs`, `tools/data/servers.py` (the leftover-database check on MySQL), `.github/workflows/portable-tests.yml` (`Data sample (linux-x64)`), `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: C-2
- Produces: none

**Items:** 1

**Depends on:** Task 20

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `SampleUsageTests::Provider_switch` (unit): `Program` accepts `--provider mysql` and `DARKRAISE_SAMPLE_PROVIDER=mysql`, rejects any other value with exit 2, and its raw SQL scenarios quote identifiers per provider; fails today because the option does not exist.
- `tools/tests/test_workflows.py` (unit): the `Data sample (linux-x64)` step runs the sample against `mysql-8.4` and `mysql-9.7` after PostgreSQL and checks with `servers.py` that no `darkraise_sample` database is left.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~SampleUsageTests" && python3 -m unittest tools/tests/test_workflows.py -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The `--provider` option and environment variable (default `postgres`); `UseMySql` through `AddDbContext`.
2. `servers.py` gains a check command for a database's absence on a MySQL server.
3. Publish the sample with NativeAOT under the memory cap, run it against both MySQL servers: each run ends on `11 scenarios passed` and leaves no `darkraise_sample` database (A33); delete the publish output.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 commands and the two sample runs
Expected: PASS; `11 scenarios passed` twice

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Data.Sample tests/Darkraise.Tests/Data/Porting tools/data/servers.py .github/workflows/portable-tests.yml tools/tests/test_workflows.py
git commit -m "feat(data): run the data sample on MySQL"
```

### Task 24: ORM benchmark rows

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/MySqlOrmRows.cs`
- Modify: `tests/Darkraise.Benchmarks/BenchCommand.cs`, `tests/Darkraise.Benchmarks/rows.json` (remove `managed: pending` from the seven rows), `tools/tests/test_data_benchmark_rows_acceptance.py` (the pins of those keys)

**Interfaces:**
- Consumes: C-2
- Produces: none

**Items:** 14

**Depends on:** Task 20

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_data_benchmark_rows_acceptance.py::RowTable`**

- The seven `data.mysql.orm.*` rows (`coldstart`, `bykey`, `list`, `list-tracked`, `page`, `projection`, `insert`) carry no `managed` key and each has a Darkraise runner in `BenchCommand` (A34); fails today because the rows are `managed: pending`.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Runners over `UseMySql` mirroring `PostgresOrmRows`.
2. Run the rows locally once against `mysql-8.4` with `python3 tools/benchmarks/run.py data.mysql.orm.*` (the README's local form) and record the ratios in the ledger; a ratio above 2x on any row stops the plan for a ruling.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks tools/tests
git commit -m "test(bench): add MySQL ORM benchmark runners"
```

### Task 25: MySQL in the Windows dispatch

**Files:**
- Modify: `tools/data/servers.py` (`native-up --provider mysql`, `native-down`), `.github/workflows/ci.yml` (the Windows data steps), `tools/tests/test_data_servers.py`, `tools/tests/test_workflows.py`
- Create: `tools/data/mysql/windows-8.4.json` (zip URL, archive URL, SHA-256, patch version)

**Interfaces:**
- Consumes: C-7
- Produces: C-7 (`native-up --provider mysql`)

**Items:** 1

**Depends on:** Task 20

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_data_servers.py::test_native_up_mysql_arguments` (unit, process launch recorded): `native-up --provider mysql --version 8.4 --zip FILE` verifies the zip's SHA-256 against `windows-8.4.json` and refuses a mismatch; initialises with `--initialize-insecure` into a directory beside the servers file; starts `mysqld` with `--no-defaults`, `--mysqlx=OFF`, the test CA's TLS files and a free port, as a process whose PID is recorded (never a service); applies the init script and C-7's grants; writes a `mysql-8.4` entry of `up`'s shape; `native-down` ends the process tree and deletes the directory; fails today because `native-up` knows only PostgreSQL.
- `tools/tests/test_workflows.py`: the Windows job downloads the pinned 8.4 zip through the Actions cache, starts it beside the PostgreSQL cluster, adds `mysql-8.4` to `DARKRAISE_DATA_REQUIRE`, runs `Category=Database`, `data-aot` and the sample against it, stops it, and the `Installed server state`/`unchanged` steps also record any installed MySQL service and its configuration file (A35).

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_data_servers.py tools/tests/test_workflows.py -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The pin file: the noinstall zip of the same 8.4 patch version as the Linux image, its download and archive URLs, its SHA-256 (download once to read it).
2. `servers.py` and `ci.yml` as the tests state; `lower_case_table_names` stays at Windows' default of 1.
3. The Windows dispatch itself runs in Task 27.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -v`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add tools/data tools/tests .github/workflows/ci.yml
git commit -m "ci(data): start MySQL 8.4 in the Windows dispatch"
```

### Task 26: Documentation and registers

**Files:**
- Modify: `src/Darkraise/Data/README.md`, `src/Darkraise/Data/PORTING.md`, `src/Darkraise/Data/Drivers/MySql/README.md`, `CLAUDE.md`, `tests/Darkraise.Data.Testing/Behaviour/Orm/Readme.cs` (or a MySQL `// README:` row), `tests/Darkraise.Tests/Data/Porting/PortingRules.cs`; registers `docs/dforge/registers/2026-12-10-data-mysql-provider.md`, the programme register row 21, data-benchmark-rows row 10, raw-sql-schema row 19, data-ci-services row 4, data-aot-test-app row 5, the MySQL driver register row 20

**Interfaces:**
- Consumes: every earlier task
- Produces: none

**Items:** 10

**Depends on:** Task 25, Task 24, Task 23, Task 22, Task 21

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs::The_committed_guide_marks_the_named_rows`**

- `PortingRules` lists each MySQL difference of spec §3.14 (the `varchar(255)` rule, strict `sql_mode` and its blind spots, the setter order and its remedies, the stale reload, 1093, `TimeSpan` range, identity rules, `Guid` keys, cascades and the counter, 65,535 placeholders, division by zero, `char(n)`, `DROP DATABASE` and 1046, `Trim()`, length thresholds and the row limit, the 3,072-byte key limit, connection collation, `REPEATABLE READ`, `Max Auto Prepare`, `DateTimeOffset` and fractional seconds, the raw `TIMESTAMP` read) and the guide names each (A37); a README `// README:` row for the MySQL section passes against `mysql-8.4` (A36); fails today because the guide has no MySQL rows.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PortingGuideTests|FullyQualifiedName~Readme"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. README MySQL section (sample held by the `// README:` row, store types, §3.3-§3.9 differences, the `sql_mode` check's limits, padding and the prepared-statement cache); PORTING.md rows; the driver README's `Boolean` row.
2. Set the two `portable-tests.yml` data steps' `--minimum-expected-tests` to the exact counts of a fresh full run against the four Linux servers, and the two `ci.yml` (Windows) values to the exact counts of a run announcing one PostgreSQL server and `mysql-8.4` (`DARKRAISE_DATA_REQUIRE=postgres-18,mysql-8.4`), the Windows dispatch's set (PostgreSQL 17 and MySQL 8.4); raise the `13` of `data-aot-no-server` only if server-less checks were added; update `test_workflows.py`'s pins.
3. `CLAUDE.md`: the provider in the Data module entry and the namespace list, `UseMySql` in the jobs sample comment, the sample's MySQL runs and the Windows MySQL 8.4 server in the CI paragraph, the new suite counts.
4. Registers: set each row this plan discharged to `done` or `verify` per its acceptance with `scripts/register set`; the hand-over rows of the other registers likewise.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PortingGuideTests|FullyQualifiedName~Readme" && DARKRAISE_DATA_SERVERS="$SCRATCH/servers.json" DARKRAISE_DATA_TESTS=Readme tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data CLAUDE.md tests .github/workflows tools/tests
git add -f docs/dforge/registers
git commit -m "docs(data): document the MySQL provider"
```

### Task 27: End-of-epic verification

**Files:**
- Modify: `tests/Darkraise.Benchmarks/results.jsonl` (kept baselines of the bench dispatch)

**Interfaces:**
- Consumes: every earlier task
- Produces: none

**Items:** 1

**Depends on:** Task 26

**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: No new test, because the task runs the existing suites and CI gates; its faults are caught by `Data runs agree`, the `--minimum-expected-tests` gates and the dispatch steps named below**

- [ ] **Step 2: Run the integration check**

Run: `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`
Expected: PASS

- [ ] **Step 3: Push and dispatch**

1. `ALLOW_PUSH=1 git push -u origin feat/data-mysql-provider`; `tools/ci-wait.sh` for the push run: the data suites, `Data runs agree`, `Data driver selection`, `Data sample (linux-x64)` green.
2. `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Data sample (win-x64)" windows=true` (A35).
3. `tools/ci-dispatch.sh bench=true bench_rows='data.mysql.orm.*'` (A34); keep the baselines in `results.jsonl`; a ratio above 2x stops for a ruling.

- [ ] **Step 4: Verify**

Run: `tools/ci-wait.sh <sha>`
Expected: every job and expected step `success`

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/results.jsonl
git commit -m "test(bench): record MySQL ORM baselines"
```
