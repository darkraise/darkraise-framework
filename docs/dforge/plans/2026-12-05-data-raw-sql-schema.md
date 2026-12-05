# Data raw SQL and schema creation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Raw SQL whose every hole is a parameter (`FromSql`, `FromSqlRaw`, `SqlQuery<T>`, `SqlQueryRaw<T>`, `ExecuteSql*`), mapped to entities, keyless entity types, ad hoc row types or scalars and composable with the linq operators, plus `EnsureCreatedAsync`/`EnsureDeletedAsync` for the model's tables (and, opted in, the database) on PostgreSQL 14 and 18, under the JIT and NativeAOT.

**Architecture:** A raw text enters the existing query pipeline as a new root (`RawQueryRootExpression<T>`) whose text is part of the shape and whose holes are value slots; the translator writes it as `(<text>) AS "t0"` when an operator is composed and alone when not, where a cached binder maps columns by exact name. Non-query text runs through `RawSqlExecutor` with the save's retry and savepoint rules. DDL is a set of provider-neutral operations in `Darkraise.Data.Sql` written by the dialect; `SchemaManager` in the root decides and orders them and runs them through the provider's `DatabaseSchema` (lock, existence, database create/drop, maintenance source).

**Tech Stack:** .NET 10 (BCL only), `System.Linq.Expressions`, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-05-data-raw-sql-schema-design.md

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (decision 19's retry classification, the script read loop, the ensure operations' transaction and lock, database drop)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-raw-sql-schema`

**Plan review:** 2026-12-05 — dforge:judge-opus — executability 13 / coherence 11 / coverage 16 / assumptions 14 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `Query` references only `Metadata`, `Sql`, `Drivers` and `ChangeTracking`; `Sql` only `Drivers`; `Metadata` only `Drivers`; `ChangeTracking` only `Metadata` and `Drivers`; `Providers`/`Providers.Postgres` may reference `Drivers`, `Sql`, `Metadata`, `Query`, `ChangeTracking`; the root `Darkraise.Data` references all of them, and only `PostgresDbContextOptionsExtensions` in the root may name `Providers.Postgres` or `Drivers.Postgres`. New `Query` code lives in `src/Darkraise/Data/Query/`, new root code directly in `src/Darkraise/Data/`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). The public types this plan adds are `Darkraise.Data.PostgresContextOptionsBuilder` and the members of K1, K3, K8 and K17.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); no G3 member outside G3's list (`PropertyInfo.GetValue`/`SetValue`, `MethodBase.Invoke`, `Delegate.DynamicInvoke`, `MethodInvoker.Invoke`, `ConstructorInvoker.Invoke`); this plan adds nothing to G3's list; `LambdaExpression.Compile` only in `Darkraise.Data.Query.ParameterEvaluator` (G2); no `UnconditionalSuppressMessage` in `src`. Code over a runtime `Type` reaches generic code only through the model's own per-type objects (`RuntimeEntityType.Accept(IEntityTypeVisitor)`, its binders) or through generic methods the query's own tree instantiates (`Queryable`'s), never by constructing a generic type or method.
- Every type parameter that reaches entity reflection is annotated `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]` and constrained `where TEntity : class`, except `SqlQuery<T>`/`SqlQueryRaw<T>` and `RowTypes.For<T>`, which carry the annotation and no constraint (spec §3.6: `SqlQuery<int>` must work).
- R5 / gate 9: with `EnableSensitiveDataLogging` off, no log line, exception message or `ToString` of this plan's types carries a parameter, row, key or query-constant value: subexpressions are printed by `QueryPrinter` (C6), never `Expression.ToString()`.
- Names and behaviour follow EF Core 10.0.15 (`EntityFrameworkQueryableExtensions`); no file adapts EF Core or Npgsql code, so no origin header is added.
- `OperationCanceledException` is never wrapped (architecture §3.8). A query's `DatabaseException` is classified through `SaveOutcome.Classify(SavePhase.Find, …)` and wrapped exactly as `DbSet.FindCoreAsync` wraps it, except an uncomposed raw text, whose phase K12 gives.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. Check `df -h /tmp` first; with under 2 GB free, give `mktemp -d` a directory under the worktree's `obj/`.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows) inside `#if DATA_DRIVER_POSTGRES`, and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so tracked files there are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

All types are `internal` unless stated public. Spec sections are cited as §n; spec rulings as "ruling: <first words>" (spec `## Review rulings`, which govern §3 where they amend it).

- **K1 Untyped NULL** (`Darkraise.Data.Drivers`). `ParameterWriter` gains `public abstract void AddNull()` (XML doc: a NULL whose type the server infers). `PostgresParameterWriter.AddNull()` sends type OID 0 in Parse and length -1 in Bind; its log text is `NULL`.
- **K2 Driver internals.** `DatabaseConnection` gains `internal abstract ValueTask<long> ExecuteScriptAsync(string sql, CancellationToken cancellationToken)`: simple-query protocol, the sum of every CommandComplete's count (a tag with no number counts 0). `ConnectionPool` gains `internal int ClearIdle()`: closes every idle pooled connection whatever the minimum size and returns how many; a connection returned while its reset runs is closed when the reset ends.
- **K3 Keyless metadata** (`Darkraise.Data.Metadata`). `RuntimeEntityType.Key` becomes `RuntimeKey?`; new members `bool IsKeyless` (Key is null), `string? View`, `string? ViewSchema`, `bool HasView` (`ToView` was called, a null name included), `bool HasTable` (`!HasView`). `EntityConfiguration` gains `bool Keyless`, `bool ViewSet`, `string? View`, `string? ViewSchema`. Public `EntityTypeBuilder<TEntity>` gains `HasNoKey()`, `ToView(string? name)`, `ToView(string? name, string? schema)`, each returning the builder. `RuntimeEntityType<TEntity>.HasCompositeKey`, `GetKey`, `GetCompositeKey` and `KeyIndexes` are reached only for keyed types.
- **K4 Identifier names.** `StoreTypeMapping` gains `public abstract int MaxIdentifierBytes { get; }` (PostgreSQL 63). `Darkraise.Data.Metadata.IdentifierNames.Shorten(string name, int maxBytes)`: the name itself when its UTF-8 length is at most `maxBytes`; otherwise its first bytes cut on a character boundary, `_`, and the first 8 lower-case hex digits of SHA-256 of the full name's UTF-8, total at most `maxBytes`. `IdentifierNames.ByteLength(string)`.
- **K5 Column rules** (`Darkraise.Data.Metadata.ColumnRules`, static): `string ColumnName(PropertyInfo property, string? configured)` (`configured`, else `[Column].Name`, else the property name); `string? ConfiguredStoreType(PropertyInfo property, string? configured)` (`configured`, else `[Column].TypeName`, else null: the caller maps the kind); `int? MaxLength(PropertyInfo property, int? configured)`. `ModelConventions` and `RowTypes` both call it; no rule is written twice.
- **K6 Raw text** (`Darkraise.Data.Sql`). `abstract record RawSegment`; `sealed record RawText(string Text) : RawSegment`; `sealed record RawHole(int Index) : RawSegment`. `sealed record RawSqlText(IReadOnlyList<RawSegment> Segments)` with `static RawSqlText Parse(string format, int argumentCount)`, throwing `ArgumentException` whose message names the character position: `"The SQL text has a hole with an alignment or format at position {p}; write {n} only."`, `"The SQL text refers to argument {n} at position {p}, but {count} were given."`, `"The SQL text has an unmatched '{' at position {p}; write {{ for a literal brace."` (and `'}'`/`}}`), `"Argument {n} is used by no hole of the SQL text; remove it. A string[] passed alone is spread over the holes by C#: pass (object)tags to send it as one array."`. `sealed record SqlRawSource(IReadOnlyList<RawSegment> Segments, IReadOnlyList<SqlParameter> Holes, string Alias) : SqlSource(Alias)`: hole `i` is `Holes[i]`, whose `StoreType` is `""`; the select writer numbers it through `Number()` and writes the bare placeholder, never `ParameterCast`. `GeneratedQuery SqlDialect.GenerateRaw(SqlRawSource source)`: the text alone with holes as placeholders numbered by first appearance.
- **K7 Raw root** (`Darkraise.Data.Query`). `enum RawOrigin { Set, FromSql, SqlQuery }`. `abstract class RawQueryRootExpression : QueryRootExpression` with `string Text`, `IReadOnlyList<Expression> Holes` (each a `ConstantExpression` typed by its value's runtime type, `object` for null, until `SlotWalker` replaces it by a `SlotExpression`), `RawOrigin Origin`, `abstract RawQueryRootExpression WithHoles(IReadOnlyList<Expression> holes)`; `sealed class RawQueryRootExpression<T>` with `EntityType` `typeof(T)` and `Type` `typeof(IQueryable<T>)`. `ShapeHasher` adds text (ordinal), origin and each hole's type; `ShapeComparer` compares the same four; `SlotWalker` walks the holes first, in argument order. `ParameterEvaluator.Build` returns `values => values[0]` for a bare `ConstantExpression` slot (no compile).
- **K8 Public raw surface.** `DataQueryableExtensions.FromSql<TEntity>(this DbSet<TEntity> source, FormattableString sql)` and `FromSqlRaw<TEntity>(this DbSet<TEntity> source, string sql, params object?[] parameters)` return `IQueryable<TEntity>` with origin `FromSql`. `DatabaseFacade.SqlQuery<T>(FormattableString sql)`, `SqlQueryRaw<T>(string sql, params object?[] parameters)` (origin `SqlQuery`); `ExecuteSqlAsync(FormattableString sql, CancellationToken cancellationToken = default)`, `ExecuteSqlRawAsync(string sql, CancellationToken cancellationToken = default)`, `ExecuteSqlRawAsync(string sql, params object?[] parameters)`, `ExecuteSqlRawAsync(string sql, IEnumerable<object?> parameters, CancellationToken cancellationToken = default)` return `Task<int>`; `EnsureCreatedAsync(CancellationToken cancellationToken = default)`, `EnsureDeletedAsync(CancellationToken cancellationToken = default)` return `Task<bool>`. `TEntity`/`T` carry `DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)`; null arguments throw `ArgumentNullException`.
- **K9 Hole plans** (`Darkraise.Data.Query.ValueSlots`). `ValueTransform` gains no member; `ParameterPlan` gains `bool IsRawHole` and `bool KeepsNullElements`. A raw scalar hole's plan has `Kind` from `ScalarTypes.TryClassify` of the hole type, `StoreType` `""`, `ColumnKind` null; a null hole writes `writer.AddNull()`; an array hole writes every element in order through the closed kind switch with `AddArray<T?>` (value kinds) or `AddArray<T>` (reference kinds), nulls kept, and its `Check` refuses a `Local` `DateTime` element and a mix of `Utc` and `Unspecified` elements before any rent. Refusal: `NotSupportedException` `"Hole {n} of the SQL text is a {TypeName}, which is not a supported parameter type; pass a scalar, an enum or an array of them (a List<T> as .ToArray())."`.
- **K10 Row types** (`Darkraise.Data.Query.RowTypes`, one per built model, held beside `QueryCache` in the built model). `NewProjection For<[DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)] T>(int firstOrdinal)` builds from `T`'s public settable properties (K5 rules, enum as number always, CLR nullability), cached per type on success only; refusal `InvalidOperationException` `"SqlQuery<{T}>: {reason}. Register the type with modelBuilder.Entity<{T}>().HasNoKey().ToView(null), or give it a public parameterless constructor and settable properties."` with reasons `"{T} has no public parameterless constructor"`, `"{T} is a value type that is not a scalar"`, `"the property {P} has the unsupported type {Type}"`.
- **K11 Uncomposed reads.** `QueryText` gains `bool UncomposedRaw` and `RawBinder? Binder`. `sealed class RawBinder(string[] columnNames, Func<int[], object> createShaper)`: `object ShaperFor(RowReader reader)` maps each name to its ordinal by ordinal string comparison with `RowReader.GetFieldName`, caches the shaper of the last ordinal array (thread-safe swap), throws `InvalidOperationException` `"The result has no column named {name}; PostgreSQL folds an unquoted alias to lower case, so write AS \"{name}\"."` or `"The result has the column {name} more than once."`. Shapers stay ordinal-fixed and shared.
- **K12 Raw classification.** `QueryExecutor.Classify(DatabaseException error, string operation, SavePhase phase)`; each attempt's phase: `Renting` until the rent returns, then for an `UncomposedRaw` text `UserTransaction` when `context.Connection.Transaction` is set else `LoneStatementWritten`, and `Find` for every other text; a stream's later steps keep its opening's phase.
- **K13 Raw execution** (`Darkraise.Data.RawSqlExecutor(DbContext context)`): `Task<int> ExecuteAsync(string format, object?[] arguments, CancellationToken cancellationToken)`. With holes: one extended-protocol command; without: `ExecuteScriptAsync`. Inside a user transaction: the save savepoint (`ContextTransaction.NextSavepoint()`), rolled back to on failure. Count above `int.MaxValue`: returns `int.MaxValue`, logs Warning `"ExecuteSqlAsync affected {count} rows, more than int.MaxValue; the result is int.MaxValue."`. Failures: the driver's `DatabaseException`, rewrapped only when the classification changes a flag; never `DbUpdateException`.
- **K14 DDL** (`Darkraise.Data.Sql`). `abstract record DdlOperation`; `CreateSchemaOperation(string Schema)`; `DdlColumn(string Name, string StoreType, bool Nullable, bool Identity, string? DefaultSql)`; `DdlKey(string Name, IReadOnlyList<string> Columns)`; `CreateTableOperation(SqlTable Table, IReadOnlyList<DdlColumn> Columns, DdlKey? PrimaryKey)`; `CreateIndexOperation(string Name, SqlTable Table, IReadOnlyList<string> Columns, bool Unique)`; `DropTableOperation(IReadOnlyList<SqlTable> Tables)`; `CreateDatabaseOperation(string Name)`; `DropDatabaseOperation(string Name)`. `string SqlDialect.Generate(DdlOperation operation)`; PostgreSQL forms: `CREATE SCHEMA IF NOT EXISTS "s"`; `CREATE TABLE "s"."T" ("Id" integer NOT NULL GENERATED BY DEFAULT AS IDENTITY, "Name" text, "Stamp" timestamp with time zone NOT NULL DEFAULT now(), CONSTRAINT "PK_T" PRIMARY KEY ("Id"))`; `CREATE UNIQUE INDEX "IX_T_Name" ON "s"."T" ("Name")`; `DROP TABLE IF EXISTS "a", "s"."b"`; `CREATE DATABASE "d"`; `DROP DATABASE "d"`.
- **K15 Model to DDL** (`Darkraise.Data.SchemaOperations`, static). `IReadOnlyList<SqlTable> Tables(RuntimeModel model)` (types with a table, model order); `IReadOnlyList<DdlOperation> Create(RuntimeModel model, int maxIdentifierBytes)`: schemas, tables, indexes; throws `InvalidOperationException` starting `"EnsureCreatedAsync cannot create the model's tables:"` followed by one line per problem: generated property (`"{Type}.{Property} is generated by the database, which has no default for it: configure HasDefaultValueSql (gen_random_uuid() for a Guid), or remove the generation."`), identifier over the limit (`"the {kind} name {name} is {n} bytes, over PostgreSQL's 63."`), two names colliding in a schema (`"the {kind} name {name} is used twice in schema {schema}."`).
- **K16 Provider schema** (`Darkraise.Data.Providers.DatabaseSchema`, abstract; `DatabaseProvider.Schema`). `string LockStatement` (`SELECT pg_advisory_xact_lock($1)`, one `long`), `string ExistingTablesStatement` (`SELECT n FROM unnest($1::text[]) AS n WHERE to_regclass(n) IS NOT NULL`, the quoted, optionally schema-qualified names as one `string[]`), `string DatabaseExistsStatement` (`SELECT 1 FROM pg_database WHERE datname = $1`), `string? DatabaseName`, `DatabaseSource CreateMaintenanceSource(string maintenanceDatabase)`, `bool IsAlreadyExists(DatabaseException error)` (42P04, or 23505 naming `pg_database_datname_index`), `bool IsMissingDatabase(DatabaseException error)` (3D000), `void ClearIdle()`.
- **K17 Database opt-in.** Public sealed `Darkraise.Data.PostgresContextOptionsBuilder` with `PostgresContextOptionsBuilder ManageDatabase(string maintenanceDatabase = "postgres")`. Both `UsePostgres` overloads gain a last parameter `Action<PostgresContextOptionsBuilder>? configure = null`. `DbContextOptions` gains `internal string? MaintenanceDatabase`; it is not part of the provider's `ModelKey`.
- **K18 Ensure operations** (`Darkraise.Data.SchemaManager(DbContext context)`): `Task<bool> EnsureCreatedAsync(CancellationToken)`, `Task<bool> EnsureDeletedAsync(CancellationToken)`; `static long LockKey(IEnumerable<SqlTable> tables)`: the quoted names sorted ordinally, joined by `\n`, SHA-256 of the UTF-8, first 8 bytes read big-endian. Refusals before I/O: `InvalidOperationException` `"EnsureCreatedAsync cannot run inside a transaction: commit or roll back the context's transaction first."` (and `EnsureDeletedAsync`), `"ManageDatabase needs a connection string that names a database."`, in database mode a database name over `MaxIdentifierBytes` (K15's message, line `"the database name {name} is {n} bytes, over PostgreSQL's 63."`), and for some tables `"EnsureCreatedAsync found only some of the model's tables. Existing: {a, b}. Missing: {c}. Drop the existing ones or create the missing ones."`.
- **K19 Raw test model** (`tests/Darkraise.Data.Testing/Query/RawModel.cs`, namespace `Darkraise.Data.Testing.Query`, public): `RawBookContext` over the linq `QueryModel` tables plus keyless `BookStat` (`ToView("book_stats")`, `Title` with `HasColumnName("title_text")`, `int Copies`), keyless `Unmapped` (`ToView(null)`, `string Name`), and the ad hoc row class `TitleYear { string Title; int Year }`; `SchemaModel` contexts for the ensure rows (`Shelf` with identity `int Id`, `Guid Ref` generated with `HasDefaultValueSql("gen_random_uuid()")`, a unique index and a composite-key `Loan`; keyless table `Note`).

## Assumptions (evidence)

- PostgreSQL infers a parameter sent with type OID 0 in Parse (protocol message formats, Parse; https://www.postgresql.org/docs/current/protocol-message-formats.html) — unverified against this driver; Task 1 verifies it on PostgreSQL 14 and 18 (spec Riskiest assumption).
- A derived table may be any `SELECT` (https://www.postgresql.org/docs/current/queries-table-expressions.html#QUERIES-SUBQUERIES); a data-modifying statement may not, so only the uncomposed form runs `INSERT … RETURNING` (spec ruling: "An uncomposed data-modifying raw query").
- `QueryRootExpression.VisitChildren` is sealed and returns the node (`src/Darkraise/Data/Query/QueryRootExpression.cs`, read 2026-12-05), so `SlotWalker` rebuilds a raw root with `WithHoles` (K7).
- `QueryExecutor.Classify` fixes `SavePhase.Find` today (`src/Darkraise/Data/QueryExecutor.cs`, "A query writes nothing", read 2026-12-05); `QueryStream.NextAsync` and `OpenAttemptAsync` call it (`src/Darkraise/Data/QueryStream.cs`, read 2026-12-05).
- `SaveExecutor` captures the user transaction before the rent and runs a save under `user.NextSavepoint()` with `RollBackToSavepointAsync` on failure (`src/Darkraise/Data/SaveExecutor.cs`, `SaveCoreAsync`/`RunInSavepointAsync`, read 2026-12-05); K13 reuses that pattern.
- `ModelConventions.Build` receives the `StoreTypeMapping` (`src/Darkraise/Data/ModelConventions.cs`, `Build(…, StoreTypeMapping mapping, …)`, read 2026-12-05) and names keys `"PK_" + table` and indexes `"IX_" + table + "_" + columns` (same file).
- `Metadata` may reference only `Drivers` (layer table, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`), so K5 returns a configured store type or null and the caller maps the kind.
- The data pool steps use `--minimum-expected-tests 188` (`.github/workflows/portable-tests.yml`, steps `Data tests` and `Data tests (NativeAOT)`, read 2026-12-05); Task 24 raises them by the rows added.
- Plan review round 1 scored executability 13 and coherence 11 (borderline): every Important finding behind them is fixed in this revision (header classification and constraint exceptions, K19 created by Tasks 3 and 17 before its first use, missing Files entries, Tasks 12 and 13 test expectations, the reset-race and database-name rows); no second round runs, since none was Critical and no score was 8 or below.
- Scripted fakes exist for the driver (`tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptedServer.cs`) and the ORM (`tests/Darkraise.Tests/Data/Saving/Fakes/ScriptedSource.cs`, `ScriptStep.Fail(Errors.Broken())` as `tests/Darkraise.Tests/Data/Query/QueryFailureTests.cs` uses it).

## Task index

1. Untyped NULL parameter
2. Script execution and idle clearing in the driver
3. Keyless entity types in the model
4. Keyless types are read only
5. Identifier limits and convention name shortening
6. Column rules shared from Metadata
7. Raw text parsing
8. Raw query root and its shape
9. Hole parameter plans
10. Raw translation and generation
11. Ad hoc row types and scalar results
12. Uncomposed reads by exact column name
13. Write classification of uncomposed raw queries
14. Gate check over raw SQL
15. ExecuteSql and its retries
16. DDL operations and their PostgreSQL text
17. Model to DDL operations
18. Provider schema and the database opt-in
19. EnsureCreated and EnsureDeleted, tables mode
20. Database mode
21. Behaviour rows: raw queries
22. Behaviour rows: ExecuteSql
23. Behaviour rows: schema creation
24. README, documents, NativeAOT rows and CI floors

---

### Task 1: Untyped NULL parameter

**Files:**
- Modify: `src/Darkraise/Data/Drivers/ParameterWriter.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresParameterWriter.cs`
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ParameterWriterTests.cs` (new file), `tests/Darkraise.Data.Testing/Behaviour/Postgres/Values.cs`

**Interfaces:**
- Produces: K1.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ParameterWriterTests::AddNull_sends_type_zero` (unit): given a command with `AddNull()` then `Add(5)`, asserts the Parse message's parameter type OIDs are `[0, 23]` and Bind's first value length is -1; fails today because `AddNull()` does not exist.
- `Values.cs::Untyped_null_is_inferred` (integration, postgres-14 and 18): `SELECT $1::int IS NULL` with one `AddNull()` returns `true`; `SELECT coalesce($1, 7)` with `AddNull()` returns `7` read as `int`; `SELECT * FROM (SELECT $1 AS v) t WHERE v IS NULL` with `AddNull()` returns one row; fails today because the method is missing.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ParameterWriterTests`; the behaviour row with `DARKRAISE_DATA_TESTS=Untyped_null_is_inferred`.
Expected: FAIL (compile error: no `AddNull()` overload without a kind).

- [ ] **Step 3: Implement**

1. Add the abstract `AddNull()` with XML doc to `ParameterWriter`; implement it in `PostgresParameterWriter` beside `AddNull(ScalarKind)`, OID 0, NULL value, log text `NULL`. Every other `ParameterWriter` subclass in tests (fakes) gains the override.
2. List the behaviour row in `BehaviourSuite.All` inside `#if DATA_DRIVER_POSTGRES`. If PostgreSQL 14 or 18 refuses an inferred NULL, stop and record the ruling: the spec's riskiest assumption failed.

- [ ] **Step 4: Run test to verify it passes**

Run: the same two runs.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): send a NULL parameter with no type"
```

### Task 2: Script execution and idle clearing in the driver

**Files:**
- Modify: `src/Darkraise/Data/Drivers/DatabaseConnection.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs`, `src/Darkraise/Data/Drivers/Pooling/ConnectionPool.cs`, `src/Darkraise/Data/Drivers/Postgres/PostgresRowReader.cs` (`RecordsFrom` becomes `internal`)
- Test: `tests/Darkraise.Tests/Data/Drivers/Postgres/ScriptTests.cs`, `tests/Darkraise.Tests/Data/Drivers/Pooling/ClearIdleTests.cs`

**Interfaces:**
- Produces: K2.

**Items:** 1, 3
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

Against `ScriptedServer` (A33):
- `ScriptTests::Sums_counts_of_every_result` (unit): server answers `UPDATE 2`, `RowDescription`+2 `DataRow`+`SELECT 2`, `INSERT 0 3`, `SET` then ReadyForQuery; asserts the result is 7 and the connection is usable for a next command.
- `ScriptTests::Sends_pending_reset_first` (unit): a connection returned with a pending state reset, rented again; asserts the first Query message on the wire is the reset and the script's Query follows as a separate message.
- `ScriptTests::Sends_pending_begin_first` (unit): with a pending `BEGIN` of a user transaction; asserts `BEGIN` is sent before the script.
- `ScriptTests::Refuses_copy_in` (unit): server answers CopyInResponse; asserts the client sends CopyFail, reads to ReadyForQuery, throws `DatabaseServerException` and the connection stays usable.
- `ScriptTests::Breaks_on_copy_out` (unit): CopyOutResponse; asserts `DatabaseProtocolException` and the connection is broken.
- `ScriptTests::Error_reads_to_ready` (unit): ErrorResponse 42601 after one CommandComplete; asserts `DatabaseServerException` with SqlState `42601` and a next command succeeds.
- `ScriptTests::Empty_query_counts_zero` (unit): EmptyQueryResponse; asserts 0.
- `ClearIdleTests::Closes_idle_below_minimum` (unit): a pool with minimum 2 and 2 idle connections; asserts `ClearIdle()` returns 2 and the fake driver saw two closes; a connection rented during the call is not closed.
- `ClearIdleTests::Closes_connection_returned_during_reset` (unit): a connection returned with a reset that the fake holds pending; `ClearIdle()` called while it runs; asserts the connection is not closed before the reset completes, is closed once it completes, and never reaches the idle list.
Fail today because neither method exists.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ScriptTests|ClearIdleTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. `ExecuteScriptAsync` is a new read loop in `PostgresConnection` (not `SimpleQueryAsync`, which accepts exactly one CommandComplete): under the command timeout and cancellation of an ordinary command, send a pending state reset first as its own Query and read it to ReadyForQuery, send a pending `BEGIN` first, then the script's Query; accept any number of results, discard rows within `DatabaseLimits`, answer CopyInResponse with CopyFail as `PostgresRowReader.RefuseCopyAsync` does, break on CopyOutResponse, read an error through to ReadyForQuery, sum counts with `PostgresRowReader.RecordsFrom` (made `internal`).
2. `ClearIdle()` in `ConnectionPool` closes idle entries outside the lock, decrements counts, and marks connections whose reset is running to close when it ends (as on disposal).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ScriptTests|ClearIdleTests|Pooling|Postgres`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): run scripts and clear idle connections"
```

### Task 3: Keyless entity types in the model

**Files:**
- Modify: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs`, `src/Darkraise/Data/Metadata/Builders/EntityTypeBuilder.cs`, `src/Darkraise/Data/Metadata/Builders/EntityConfiguration.cs`, `src/Darkraise/Data/ModelConventions.cs`
- Create: `tests/Darkraise.Data.Testing/Query/RawModel.cs` (K19's raw half, consumed by Tasks 4, 11, 12, 21)
- Test: `tests/Darkraise.Tests/Data/Model/KeylessModelTests.cs`

**Interfaces:**
- Produces: K3, K19 (raw half).

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `KeylessModelTests::Keyless_builds_without_key` (unit): `HasNoKey()` on a type with an `Id` property; asserts `IsKeyless`, `Key` null, `HasTable` true, table by convention.
- `KeylessModelTests::ToView_names_view_and_drops_table` (unit): `HasNoKey().ToView("v", "s")` plus `ToTable("x")` and `HasIndex`; asserts `View` `"v"`, `ViewSchema` `"s"`, `HasTable` false; `ToView(null)` gives `HasView` true, `View` null.
- `KeylessModelTests::Annotation_key_with_HasNoKey_is_keyless` (unit): `[Key]` plus `HasNoKey()`; asserts keyless.
- `KeylessModelTests::Build_failures` (unit, A21, theory): `HasKey` with `HasNoKey`; a generated property (`ValueGeneratedOnAdd`) on a keyless type; `ToView("v")` without `HasNoKey`; asserts `ModelBuildFailures` collects one failure each, the third naming `HasNoKey()`.
Fail today because the builder methods do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `KeylessModelTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. Builder methods set K3's configuration fields; `ToView` sets `ViewSet`.
2. `ModelConventions.BuildEntity`: a keyless type skips `KeyNames` (no `Missing` failure) and its key-nullability checks, gets `RuntimeKey` null, records the three failures above; `RuntimeEntityType<TEntity>`'s constructor computes `keyIndexes` empty when keyless; the duplicate-table check skips types with a view.
3. K19's raw half in `RawModel.cs`: `RawBookContext`, `BookStat`, `Unmapped`, `TitleYear` exactly as K19 states; a `KeylessModelTests` row builds `RawBookContext`'s model and asserts `BookStat` keyless with view `book_stats` and `Unmapped` with `HasView` and `View` null.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `KeylessModelTests|Model`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): map keyless entity types"
```

### Task 4: Keyless types are read only

**Files:**
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs`, `src/Darkraise/Data/DbSet.cs`, `src/Darkraise/Data/Query/EntityShaper.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Model/KeylessReadOnlyTests.cs`

**Interfaces:**
- Consumes: K3.

**Items:** 2
**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `KeylessReadOnlyTests::Writes_throw_before_io` (unit, A9, theory): on a keyless set, `Add`, `AddRange`, `Attach`, `Update`, `Remove`, `Entry`, `DbContext.AddRange(object[])` and `FindAsync`; asserts `InvalidOperationException` `"The entity type {T} has no key, so it is read only."` and the scripted source saw no rent.
- `KeylessReadOnlyTests::ToView_null_set_query_throws` (unit, A9): `context.Set<Unmapped>().ToListAsync()` on K19's `RawBookContext`; asserts `InvalidOperationException` `"The entity type Unmapped has no table or view (ToView(null)); read it with FromSql or Database.SqlQuery."` with no rent.
- `KeylessReadOnlyTests::Keyless_results_never_tracked` (unit, A30): a keyless set query without `AsNoTracking`, and `Select(x => new { x })` over it, against scripted rows; asserts the change tracker has no entry.
Fail today because nothing refuses or skips them.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `KeylessReadOnlyTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `StateManager.Track` (both overloads), `Entry` and `SetState` refuse a keyless type with the message above; `DbSet.FindAsync` refuses before the detector.
2. `EntityShaper` decides once in its constructor that a keyless type is never tracked.
3. The translator's set `Start` refuses a type with `HasView` and `View` null; a view type reads `SqlTable(ViewSchema, View)`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `KeylessReadOnlyTests|ChangeTracking|Query`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): refuse writes to keyless entity types"
```

### Task 5: Identifier limits and convention name shortening

**Files:**
- Create: `src/Darkraise/Data/Metadata/IdentifierNames.cs`
- Modify: `src/Darkraise/Data/Sql/StoreTypeMapping.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresStoreTypeMapping.cs`, `src/Darkraise/Data/ModelConventions.cs`
- Test: `tests/Darkraise.Tests/Data/Model/IdentifierNameTests.cs`

**Interfaces:**
- Produces: K4.

**Items:** 5
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `IdentifierNameTests::Short_name_unchanged` (unit): a 63-byte name returns itself.
- `IdentifierNameTests::Long_name_shortened` (unit, A19): a 70-character ASCII name gives 63 bytes ending `_` plus the first 8 hex digits of SHA-256 of the full name; a name of 3-byte characters is cut on a character boundary; the same input gives the same output twice.
- `IdentifierNameTests::Convention_names_shortened_at_build` (unit, A19): an entity whose table name is 60 characters with a 2-column index; asserts `Key.Name` and the index's `Name` are at most 63 bytes and an explicit `HasName` index name over 63 bytes is kept unchanged.
Fail today because `IdentifierNames` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `IdentifierNameTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. `IdentifierNames` per K4; `MaxIdentifierBytes` 63 in `PostgresStoreTypeMapping`.
2. `ModelConventions` shortens only convention-generated `PK_`/`IX_` names with `mapping.MaxIdentifierBytes`; collisions are not checked here (spec ruling: "Move the name-collision failure out of the model build").

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `IdentifierNameTests|Model`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): shorten long convention key names"
```

### Task 6: Column rules shared from Metadata

**Files:**
- Create: `src/Darkraise/Data/Metadata/ColumnRules.cs`
- Modify: `src/Darkraise/Data/ModelConventions.cs`

**Interfaces:**
- Produces: K5.

**Depends on:** none
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because the move changes no behaviour and `tests/Darkraise.Tests/Data/Model` already pins column names, `[Column]`, store types and maximum lengths of the model build**

- [ ] **Step 2: Run the existing tests**

Run: the filtered run with `Data.Model`.
Expected: PASS before the change.

- [ ] **Step 3: Implement**

1. Move the column-name, configured-store-type and maximum-length rules from `ModelConventions.PropertyFailures`/`Property` into `ColumnRules` (K5); `ModelConventions` calls it and maps a null store type through `StoreTypeMapping`.

- [ ] **Step 4: Run the existing tests again**

Run: the filtered run with `Data.Model|Guards`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "refactor(data): share column rules from Metadata"
```

### Task 7: Raw text parsing

**Files:**
- Create: `src/Darkraise/Data/Sql/RawSqlText.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/RawSqlTextTests.cs`

**Interfaces:**
- Produces: K6 (`RawSegment`, `RawText`, `RawHole`, `RawSqlText`).

**Items:** 1
**Depends on:** none
**Evaluation:** files 0 - spec 2 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

- `RawSqlTextTests::Parses_holes_and_braces` (unit, theory): `"a {0} b {1} {0}"` with 2 arguments gives `[Text "a ", Hole 0, Text " b ", Hole 1, Text " ", Hole 0]`; `"x {{y}} $1 '--{{'"` with 0 gives one text `"x {y} $1 '--{'"`.
- `RawSqlTextTests::Refusals` (unit, A7, theory): `"{0,5}"`, `"{0:N}"`, `"{2}"` with 1 argument, `"{0} }"`, `"{ 0"`, and `"{0}"` with 2 arguments; asserts `ArgumentException` with K6's message for each, positions included.
Fail today because `RawSqlText` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawSqlTextTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. One linear pass; nothing outside `{…}`, `{{` and `}}` is inspected (decision 11).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawSqlTextTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): parse raw SQL holes"
```

### Task 8: Raw query root and its shape

**Files:**
- Create: `src/Darkraise/Data/Query/RawQueryRootExpression.cs`
- Modify: `src/Darkraise/Data/Query/ShapeKey.cs`, `src/Darkraise/Data/Query/ValueSlots.cs`, `src/Darkraise/Data/DataQueryableExtensions.cs`, `src/Darkraise/Data/DatabaseFacade.cs`
- Test: `tests/Darkraise.Tests/Data/Query/RawShapeTests.cs`, `tests/Darkraise.Tests/Data/Query/SurfaceTests.cs`

**Interfaces:**
- Consumes: K6.
- Produces: K7, K8 (query half).

**Items:** 1
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `RawShapeTests::Equal_text_and_hole_types_share_shape` (unit, A6): two `FromSql` roots with the same text and `int` holes of different values; asserts equal `HashOf`, `TryMatch` true and slot values in argument order.
- `RawShapeTests::Different_text_or_hole_type_differs` (unit, A6, theory): one character of text changed; an `int` hole against a `long` hole; a null hole (`object`) against `int`; `FromSql` against `SqlQuery` origin; asserts `Matches` false.
- `RawShapeTests::Holes_are_slots_before_operators` (unit): `FromSql($"… {a}").Where(x => x.Year > b)`; asserts slot 0 is `a`, slot 1 is `b`, and the captured shape holds no hole value (the root's holes are `SlotExpression`s).
- `RawShapeTests::Constant_slot_compiles_nothing` (unit): asserts `ParameterEvaluator.Build` on a bare `ConstantExpression` slot returns the value without compiling (the G2 compile counter, as `ShapeKeyTests` reads it, stays unchanged).
- Extend `SurfaceTests` with the K8 query methods: null arguments throw `ArgumentNullException`; `FromSql` returns a queryable whose root is `RawQueryRootExpression<TEntity>` with origin `FromSql`.
Fail today because the root does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawShapeTests|SurfaceTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. K7's types; `FromSql`/`FromSqlRaw` and `SqlQuery`/`SqlQueryRaw` parse with `RawSqlText.Parse` (failing before any I/O), build one `ConstantExpression` per argument typed by its runtime type (`object` for null) and wrap in `ContextQueryable<T>` of the context's provider.
2. `SlotWalker.Visit`: a `RawQueryRootExpression` is rebuilt with `WithHoles`, each hole visited as a slot first; `ShapeHasher`/`ShapeComparer` gain the raw case; `ParameterEvaluator.Build` short-circuits a bare constant.
3. `ShapeKey.Tracking` stays `!AsNoTracking`; the origin is read later (Task 11).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawShapeTests|SurfaceTests|ShapeKeyTests|QueryCacheTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): add the raw SQL query root"
```

### Task 9: Hole parameter plans

**Files:**
- Modify: `src/Darkraise/Data/Query/ValueSlots.cs`
- Test: `tests/Darkraise.Tests/Data/Query/RawHoleTests.cs`

**Interfaces:**
- Consumes: K1, K7.
- Produces: K9.

**Items:** 1
**Depends on:** Task 1, Task 8
**Evaluation:** files 0 - spec 2 - coupling 2 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Against a recording `ParameterWriter` fake:
- `RawHoleTests::Scalar_holes_typed_by_value` (unit, theory): `int`, `long`, `string`, `Guid`, `DateOnly`, `decimal`, an integer enum (written as its number), `bool`; asserts the writer call of each kind and no cast text.
- `RawHoleTests::Null_hole_is_untyped` (unit, A6): asserts `AddNull()` (no kind) was called.
- `RawHoleTests::Array_hole_keeps_nulls` (unit, A23): `new int?[] { 1, null, 3 }` and `new string?[] { "a", null }`; asserts `AddArray` received the elements in order, nulls included.
- `RawHoleTests::Refusals_before_io` (unit, A7, theory): a `List<int>` hole, an object hole, a `DateTime` of Kind Local, an array with a Local `DateTime` element and one mixing Utc and Unspecified; asserts `NotSupportedException` (K9's message) or `ArgumentException` from `Check`, raised before any rent.
Fail today because no plan handles a raw hole.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawHoleTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. A factory `ParameterPlan.ForRawHole(int slot, Type holeType, string source)` returning K9's plan; arrays through the closed kind switch, no generic constructed at run time.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawHoleTests|ValueSlots`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): write raw SQL holes as parameters"
```

### Task 10: Raw translation and generation

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlTree.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/QueryExecutor.cs` (generation picks `GenerateRaw` for an uncomposed translation)
- Test: `tests/Darkraise.Tests/Data/Query/RawGoldenTests.cs`

**Interfaces:**
- Consumes: K6, K7, K9.
- Produces: K6 (`SqlRawSource`, `GenerateRaw`).

**Items:** 1
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Golden texts over the linq `QueryModel` (`Book`):
- `RawGoldenTests::Uncomposed_is_text_alone` (unit, A5): `FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {y} AND \"Year\" < {y}")` with `ToListAsync`; asserts SQL `SELECT * FROM "Books" WHERE "Year" > $1 AND "Year" < $1` and one parameter.
- `RawGoldenTests::Composed_wraps` (unit, A4, theory, one row per group): `Where`, `OrderBy`+`Skip`+`Take`, `Select`, `First`, `Count`, `Any`; asserts e.g. `SELECT "t0"."Id", … FROM (SELECT * FROM "Books" WHERE "Year" > $1) AS "t0" WHERE "t0"."Title" = $2`, the raw holes numbered before the operators' parameters.
- `RawGoldenTests::Raw_hole_has_no_cast` (unit): a `numeric`-mapped comparison composed on the raw root; asserts the hole placeholder carries no `::` while the operator's parameter keeps its cast.
- `RawGoldenTests::Paging_warning_names_T` (unit): `SqlQuery<int>(…).Take(1)` without `OrderBy`; asserts the Warning names `Int32`.
Fail today because the translator refuses the root.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawGoldenTests`.
Expected: FAIL (`NotSupportedException`).

- [ ] **Step 3: Implement**

1. `SqlRawSource` in `SqlTree.cs`; the select writer's `Source` writes `(` + segments with holes numbered by `Number()` + `) AS "t0"`; `GenerateRaw` writes the segments alone.
2. Translator `Start` for a raw root: source `SqlRawSource` with one `SqlParameter` per hole (key `(slot, 0)`, `StoreType` `""`); element: an entity's mapped columns as `"t0"."<column>"` (keyed or keyless, through the model), an ad hoc row type's columns (Task 11), a scalar's `"t0"."Value"`. Raw-source columns are `MayBeNull` when the property or `T` is a reference type or `Nullable<T>`. Record on the translation whether any operator other than `AsNoTracking` and a list, array or stream terminal was applied (`Composed`); `QueryExecutor`'s generation uses `GenerateRaw` when it was not (the `UncomposedRaw` flag on `QueryText` arrives in Task 12).
3. `Warn` names `T` for a raw root.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawGoldenTests|Golden|SelectGenerationTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): translate raw SQL roots"
```

### Task 11: Ad hoc row types and scalar results

**Files:**
- Create: `src/Darkraise/Data/Query/RowTypes.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/QueryExecutor.cs` (`Translate`: no tracking for origin `SqlQuery`)
- Test: `tests/Darkraise.Tests/Data/Query/RowTypeTests.cs`

**Interfaces:**
- Consumes: K5, K7.
- Produces: K10.

**Items:** 2
**Depends on:** Task 6, Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `RowTypeTests::Ad_hoc_type_by_convention` (unit, A8): `SqlQuery<TitleYear>` (K19, from Task 3; the `[Column]`, `[NotMapped]` and enum cases use a row class local to the test file) against scripted rows; asserts objects with the row's values, a `[Column("t")]` property read from column `t`, a `[NotMapped]` property left default, and an enum property read as its number.
- `RowTypeTests::Scalar_reads_Value` (unit, A8): `SqlQuery<int>` reads column `Value`; `SqlQuery<int>` over a NULL throws as linq's scalar reads do; `SqlQuery<int?>` returns null.
- `RowTypeTests::Registered_type_uses_model` (unit, A8): `SqlQuery<BookStat>` reads column `title_text` into `Title`.
- `RowTypeTests::Refusals` (unit, theory): a positional record, a non-scalar struct, a property of type `List<int>`; asserts K10's messages, and that a failed type is retried (not cached) on the next call.
- `RowTypeTests::Never_tracked` (unit, A30): `SqlQuery<Book>` over a keyed entity leaves the tracker empty.
Fail today because `RowTypes` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RowTypeTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `RowTypes` per K10, built through `NewShaper` and `InvokerBinding`/typed setters (G3's existing list); no `MakeGenericType`/`MakeGenericMethod`.
2. The translator resolves the raw root's `T`: a model entity (mapping), `ScalarTypes.TryClassify` (scalar), otherwise `RowTypes.For<T>` as a `NewElement`.
3. The executor's cached shaper tracks only when `key.Tracking` and the origin is not `SqlQuery` (set in `QueryExecutor.Translate`).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RowTypeTests|ProjectionShaperTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): read ad hoc row types and scalars"
```

### Task 12: Uncomposed reads by exact column name

**Files:**
- Create: `src/Darkraise/Data/Query/RawBinder.cs`
- Modify: `src/Darkraise/Data/Query/QueryCache.cs` (`QueryText`), `src/Darkraise/Data/QueryExecutor.cs`, `src/Darkraise/Data/QueryStream.cs`
- Test: `tests/Darkraise.Tests/Data/Query/RawBinderTests.cs`

**Interfaces:**
- Consumes: K10.
- Produces: K11.

**Items:** 2
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Against the scripted source:
- `RawBinderTests::Reordered_and_extra_columns` (unit, A5): uncomposed `FromSql` whose result lists `Year, Extra, Title, Id`; asserts the books are read correctly.
- `RawBinderTests::Missing_or_cased_column_fails` (unit, A5, A28): uncomposed only: a result without `Title`, and one with `title`; asserts K11's message naming `Title`. The composed half of A28 (the server's unknown-column error) is the server row `RawQuerying::Uncomposed_reads_by_name`, since a composed query reads by ordinal and a scripted source raises no server error.
- `RawBinderTests::Repeated_column_fails` (unit, A5): `Title` twice; asserts K11's repeated message.
- `RawBinderTests::Layout_change_rebinds` (unit): two executions with different column orders on one cached text; asserts both read correctly and the shared shaper is replaced, not mutated.
Fail today because uncomposed reads go by ordinal.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawBinderTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `QueryExecutor.Translate` sets `UncomposedRaw` and a `RawBinder` over the element's column names; after `ExecuteReaderAsync`, on every attempt, `RunAsync` and `QueryStream.OpenAttemptAsync` take the shaper from `Binder.ShaperFor(reader)`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawBinderTests|ExecutionTests|StreamTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): bind uncomposed raw reads by name"
```

### Task 13: Write classification of uncomposed raw queries

**Files:**
- Modify: `src/Darkraise/Data/QueryExecutor.cs`, `src/Darkraise/Data/QueryStream.cs`
- Test: `tests/Darkraise.Tests/Data/Query/RawClassificationTests.cs`

**Interfaces:**
- Consumes: K11.
- Produces: K12.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 0 - spec 2 - coupling 2 - risk 3 = 7
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

Scripted source, `EnableRetryOnFailure`, `ScriptStep.Fail(Errors.Broken())` after the send (A31):
- `RawClassificationTests::Buffered_sent_once` (unit, a): uncomposed `SqlQuery<int>("INSERT … RETURNING …")` `ToListAsync`; asserts one execution, the driver's exception unwrapped, `OutcomeUnknown` true.
- `RawClassificationTests::Stream_opening_sent_once` (unit, b): the same through `AsAsyncEnumerable`.
- `RawClassificationTests::Stream_later_step_keeps_flags` (unit, c): break on the second row; asserts `OutcomeUnknown` true and an enclosing `CreateExecutionStrategy().ExecuteAsync` delegate runs once.
- `RawClassificationTests::Inside_user_transaction` (unit, d): asserts `IsTransient` true, `OutcomeUnknown` false, sent once.
- `RawClassificationTests::Rent_failure_retried` (unit, e): the rent or send fails before the write; asserts it is retried and succeeds.
- `RawClassificationTests::Composed_keeps_read_classification` (unit, f): the same text with `.Where(…)` and the same break; asserts it is sent twice.
- `RawClassificationTests::Cancel_after_send` (unit): cancelled after the send; asserts `OperationCanceledException`, not wrapped.
Fail today because every query is classified as a find.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `RawClassificationTests`.
Expected: FAIL (a, b, c). (d), (e) and (f) pass today: inside a user transaction `UserTransaction` gives `Find`'s flags (spec ruling), so they guard regressions.

- [ ] **Step 3: Implement**

1. `Classify` takes the phase (K12); `RunAsync` and `OpenAttemptAsync` compute it from their own context before the rent; the stream keeps its opening's phase for `NextAsync`. `SaveOutcome`, `SavePhase` and `RetryingExecutionStrategy` are unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `RawClassificationTests|QueryFailureTests|StreamTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "fix(data): never resend an uncomposed raw query"
```

### Task 14: Gate check over raw SQL

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`

**Interfaces:**
- Consumes: K6, K8, K9.

**Items:** 4
**Depends on:** Task 10
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Extend the test `GateCheckTests::Every_value_is_a_parameter`**

- New rows (A3): every raw query API (`FromSql`, `FromSqlRaw`, `SqlQuery`, `SqlQueryRaw`, composed and not) with sentinel holes of each type (strings `"Z9q-<n>"`, numbers, dates, an array, an enum); asserts no sentinel in the command text and the only text added around the caller's is quoted identifiers, placeholders and the linq literals. Task 15 adds the `ExecuteSql*` rows.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `GateCheckTests`.
Expected: FAIL only if a raw path splices a value; if it passes at once, break `RawHole` writing temporarily to see the row fail, then restore.

- [ ] **Step 3: Implement**

1. Add the raw golden cases to the shared case lists the gate check enumerates.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `GateCheckTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "test(data): check raw SQL against gate 9"
```

### Task 15: ExecuteSql and its retries

**Files:**
- Create: `src/Darkraise/Data/RawSqlExecutor.cs`
- Modify: `src/Darkraise/Data/DatabaseFacade.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/ExecuteSqlTests.cs`, `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`

**Interfaces:**
- Consumes: K2, K6, K9.
- Produces: K8 (execute half), K13.

**Items:** 1, 4
**Depends on:** Task 2, Task 9, Task 14
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

Scripted source:
- `ExecuteSqlTests::Returns_rows_affected` (unit, A10): `ExecuteSqlAsync($"UPDATE … WHERE \"Id\" = {id}")`; asserts 3 from `UPDATE 3` and one `$1` parameter.
- `ExecuteSqlTests::Transient_retried_unknown_not` (unit, A10): under retries, a failure before the send is retried; a break after the send throws with `OutcomeUnknown` true and is sent once.
- `ExecuteSqlTests::User_transaction_savepoint` (unit, A26): inside a user transaction, a failing statement; asserts `SAVEPOINT darkraise_save_<n>` was sent first, `ROLLBACK TO SAVEPOINT` after, and a later `SaveChangesAsync` in the transaction succeeds.
- `ExecuteSqlTests::Holeless_runs_as_script` (unit, A24): `ExecuteSqlRawAsync("UPDATE a…; UPDATE b…")`; asserts the script path ran and the result is the sum.
- `ExecuteSqlTests::Token_overload_binds_token` (unit, A25): `ExecuteSqlRawAsync(sql, cancelledToken)`; asserts `OperationCanceledException` and no parameter sent.
- Extend `GateCheckTests::Every_value_is_a_parameter` (unit, A3): `ExecuteSqlAsync` and `ExecuteSqlRawAsync` with sentinel holes of each type; asserts no sentinel in the text the scripted source received.
- `ExecuteSqlTests::Saturates` (unit): a count of 3,000,000,000; asserts `int.MaxValue` and K13's Warning.
Fail today because the facade has no such methods.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ExecuteSqlTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. `RawSqlExecutor` per K13: enters the detector, checks hole plans before the rent, runs through `context.OperationRetries` classified as `SaveExecutor` does (`LoneStatementWritten` or `UserTransaction` after the rent), logs each command as a command, never `DbUpdateException`.
2. The four facade overloads; `IEnumerable<object?>` is materialized once.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ExecuteSqlTests|Saving`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): execute raw SQL statements"
```

### Task 16: DDL operations and their PostgreSQL text

**Files:**
- Create: `src/Darkraise/Data/Sql/DdlOperations.cs`
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/DdlGenerationTests.cs`

**Interfaces:**
- Produces: K14.

**Items:** 3
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `DdlGenerationTests::Golden` (unit, A18, theory): every K14 form exactly as written there, plus: a composite key `CONSTRAINT "PK_L" PRIMARY KEY ("A", "B")`, a keyless table with no constraint, a non-unique index, a `smallint` and `bigint` identity, a `uuid` column with `DEFAULT gen_random_uuid()`, a quoted identifier holding `"` doubled.
Fail today because the operations do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `DdlGenerationTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. K14's records and `Generate(DdlOperation)`, every identifier through `Quote`, default SQL verbatim.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `DdlGenerationTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): write DDL statements"
```

### Task 17: Model to DDL operations

**Files:**
- Create: `src/Darkraise/Data/SchemaOperations.cs`, `tests/Darkraise.Data.Testing/Model/SchemaModel.cs` (K19's schema half, consumed by Tasks 19 and 23)
- Test: `tests/Darkraise.Tests/Data/Saving/SchemaOperationsTests.cs`

**Interfaces:**
- Consumes: K3, K4, K14.
- Produces: K15, K19 (schema half).

**Items:** 3, 5
**Depends on:** Task 3, Task 5, Task 16
**Evaluation:** files 0 - spec 2 - coupling 2 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `SchemaOperationsTests::Operations_in_order` (unit, A18): the `SchemaModel`; asserts `CREATE SCHEMA` per named schema, then tables in model order (identity on the `OnAdd` int key, no default for a sole generated `Guid` key, `DEFAULT` for configured SQL, the keyless table without a key), then indexes; `ToView` types are absent from `Tables` and from the operations.
- `SchemaOperationsTests::Refusals` (unit, A19, A29, theory): a generated `string` property with no default SQL; an `OnAddOrUpdate` `int` with none; a table, column, schema, explicit index name and explicit key name over 63 bytes; two index names equal in one schema; asserts K15's message lists each problem.
- `SchemaOperationsTests::Empty_model` (unit): no table; asserts empty operations.
Fail today because `SchemaOperations` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `SchemaOperationsTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. K15; identity is an `OnAdd` property of `short`, `int` or `long` with no default SQL; any other generated property needs default SQL, the sole `Guid` key excepted.
2. K19's schema half in `SchemaModel.cs`, exactly as K19 states; the context takes its schema name from its options so the behaviour rows can scope it.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `SchemaOperationsTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): build DDL operations from the model"
```

### Task 18: Provider schema and the database opt-in

**Files:**
- Create: `src/Darkraise/Data/Providers/DatabaseSchema.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSchema.cs`, `src/Darkraise/Data/PostgresContextOptionsBuilder.cs`
- Modify: `src/Darkraise/Data/Providers/DatabaseProvider.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresProvider.cs`, `src/Darkraise/Data/PostgresDbContextOptionsExtensions.cs`, `src/Darkraise/Data/DbContextOptions.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/ProviderSchemaTests.cs`

**Interfaces:**
- Consumes: K2.
- Produces: K16, K17.

**Items:** 3
**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ProviderSchemaTests::Statements` (unit): asserts K16's three statements exactly.
- `ProviderSchemaTests::Maintenance_source_copies_options` (unit): a source with host, port, user, TLS and `Database=app`; asserts the maintenance source has `Database` `postgres` (or the configured name) and the other options equal; `DatabaseName` is `app`, null without one.
- `ProviderSchemaTests::Sqlstates` (unit, theory): 42P04 and 23505 on `pg_database_datname_index` are already-exists, 23505 on another index is not; 3D000 is missing.
- `ProviderSchemaTests::ManageDatabase_option` (unit): `UsePostgres(cs, o => o.ManageDatabase())` sets `MaintenanceDatabase` `postgres`; two contexts with and without it share one model (`ModelKey` equal).
Fail today because none exists.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `ProviderSchemaTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. K16 and K17; `PostgresSchema.ClearIdle` calls `PostgresSource`'s pool `ClearIdle()`; the root names no Postgres namespace outside `PostgresDbContextOptionsExtensions` and the new builder beside it.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `ProviderSchemaTests|Guards|SurfaceTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): add the provider schema and ManageDatabase"
```

### Task 19: EnsureCreated and EnsureDeleted, tables mode

**Files:**
- Create: `src/Darkraise/Data/SchemaManager.cs`
- Modify: `src/Darkraise/Data/DatabaseFacade.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/SchemaManagerTests.cs`

**Interfaces:**
- Consumes: K15, K16.
- Produces: K8 (ensure half), K18.

**Items:** 3
**Depends on:** Task 17, Task 18
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Write the failing test**

Scripted source answering the existence query, over K19's `SchemaModel` context (Task 17):
- `SchemaManagerTests::None_exist_creates` (unit, A11): asserts the commands in order `BEGIN`, the lock with `LockKey(tables)`, the existence query with the quoted names as one array, every DDL text of K15, `COMMIT`; returns `true`.
- `SchemaManagerTests::All_exist_returns_false` (unit, A11): asserts no DDL, `false`.
- `SchemaManagerTests::Some_exist_throws` (unit, A12): asserts K18's message naming both lists and no DDL.
- `SchemaManagerTests::Deleted_drops_one_statement` (unit, A13): asserts one `DROP TABLE IF EXISTS` naming every model table and no schema drop; `false` when none exists.
- `SchemaManagerTests::Refuses_transaction` (unit, A17): both throw K18's message before any rent while a transaction is open.
- `SchemaManagerTests::Transient_replays_whole` (unit): a transient failure before `COMMIT` under retries replays from `BEGIN`.
- `SchemaManagerTests::Lock_key_stable` (unit): `LockKey` of the same tables in another order is equal; a different table set differs.
- `SchemaManagerTests::Empty_model` (unit): no table; both return `false`, no command.
Fail today because the facade has no ensure methods.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `SchemaManagerTests`.
Expected: FAIL (compile errors).

- [ ] **Step 3: Implement**

1. `SchemaManager` per K18, provider-neutral: enters the detector, refuses a transaction, runs one transaction of its own at the default isolation level on one rented connection through the context's retrying strategy, each statement logged as a command; DDL checks (K15) run before any statement.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `SchemaManagerTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): create and drop the model's tables"
```

### Task 20: Database mode

**Files:**
- Modify: `src/Darkraise/Data/SchemaManager.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/SchemaManagerTests.cs`

**Interfaces:**
- Consumes: K16, K17, K18.

**Items:** 3
**Depends on:** Task 19
**Evaluation:** files 0 - spec 2 - coupling 2 - risk 3 = 7
**Lenses:** silent-failures, lang-csharp

- [ ] **Step 1: Extend the test `SchemaManagerTests`**

- `Database_absent_created` (unit, A15): maintenance source answers no row; asserts `CREATE DATABASE "app"` alone (no `BEGIN`), then the tables-mode creation on the context source; `true`.
- `Database_create_race_counts_present` (unit, A27): `CREATE DATABASE` fails 42P04, and in another row 23505 on `pg_database_datname_index`; asserts tables mode follows.
- `Database_deleted` (unit, A15): present; asserts `ClearIdle` was called, then `DROP DATABASE "app"` alone; `true`; 3D000 on the drop returns `false`; absent returns `false` without a drop.
- `Database_drop_refused_propagates` (unit, A16): 55006; asserts the server exception propagates.
- `No_database_name_refused` (unit): `ManageDatabase` with a source without `Database`; asserts K18's message before any I/O.
- `Long_database_name_refused` (unit, A19): `ManageDatabase` with a 64-byte database name; asserts K18's database-name line inside K15's message, before any I/O, and the same for a name of exactly 63 bytes passing that check.
- `Without_opt_in_no_database_statement` (unit, A16): asserts no `pg_database` query or database DDL in tables mode.
Fail today because database mode does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `SchemaManagerTests`.
Expected: FAIL for the new rows.

- [ ] **Step 3: Implement**

1. Database mode per §3.9 and its rulings: a maintenance source used for one operation and disposed; the advisory lock only in the tables part; a database created whose table creation then fails stays.
2. Before any I/O in database mode, the database name's UTF-8 length is checked against the mapping's `MaxIdentifierBytes` (K18), reported with K15's message.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `SchemaManagerTests|ProviderSchemaTests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(data): create and drop the database on request"
```

### Task 21: Behaviour rows: raw queries

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/RawQuerying.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: K19 (raw half, from Task 3).

**Items:** 1, 2
**Depends on:** Task 4, Task 13
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Integration, postgres-14 and 18, inside the scope schema of `SchemaScope`:
- `RawQuerying::FromSql_tracks_and_parameterizes` (A1): returns the matching books tracked, `$1` in the logged text; with `AsNoTracking` untracked.
- `RawQuerying::FromSqlRaw_orders_arguments_and_braces` (A2): `{0}`, `{1}` and `{{`/`}}` (a `'{x}'::text` literal reaches the server as `{x}`).
- `RawQuerying::Composed_matches_linq` (A4): each operator group of A4 over the raw root equals LINQ to Objects over the uncomposed rows.
- `RawQuerying::Uncomposed_reads_by_name` (A5, A28): a reordered list and an extra column work; `AS Value` fails naming `Value`, composed or not.
- `RawQuerying::Cache_and_null_hole` (A6): two values share one cached text (`QueryCache` counters); a null hole is inferred by the server.
- `RawQuerying::SqlQuery_types` (A8): ad hoc `TitleYear`, `BookStat` via `title_text`, `SqlQuery<int>` from `Value`; tracker empty.
- `RawQuerying::Keyless_view` (A9, A30): `book_stats` view read through its set, untracked.
- `RawQuerying::Array_hole_with_nulls` (A23): `SELECT unnest({arr}) AS "Value"` with `new int?[] {1, null, 3}` returns `1, null, 3` in order.
- `RawQuerying::Citext_needs_cast_uncomposed` (A32): a `citext` column read uncomposed fails naming the column and server type; composed it reads.
- `RawQuerying::Insert_returning_uncomposed` (spec §3.5): `SqlQuery<int>($"INSERT … RETURNING \"Id\" AS \"Value\"")` inserts once.
Fail today because the rows are not listed and the model does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows with `DARKRAISE_DATA_TESTS=` the names above.
Expected: FAIL (compile errors until K19 exists).

- [ ] **Step 3: Implement**

1. K19's raw half; the view and `citext` (`CREATE EXTENSION IF NOT EXISTS citext` where available; the row skips with a reason when the extension is missing) are created by the row's setup in the scope schema.
2. List every row in `BehaviourSuite.All` inside `#if DATA_DRIVER_POSTGRES`.

- [ ] **Step 4: Run test to verify it passes**

Run: the same behaviour rows, then `Category=Database`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git commit -m "test(data): run raw SQL queries on PostgreSQL"
```

### Task 22: Behaviour rows: ExecuteSql

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/RawExecuting.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: K19.

**Items:** 1
**Depends on:** Task 15, Task 21
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Integration, postgres-14 and 18:
- `RawExecuting::Rows_affected_and_rollback` (A10): `UPDATE` returns the count; inside a user transaction rolled back, the change is gone.
- `RawExecuting::Script_sums_and_holes_are_one_statement` (A24): a hole-less two-statement script returns the sum; the same text with a hole fails with SqlState 42601.
- `RawExecuting::Token_binds` (A25): `ExecuteSqlRawAsync("SELECT pg_sleep(5)", cts.Token)` cancelled after 100 ms throws `OperationCanceledException`.
- `RawExecuting::Failure_keeps_transaction_usable` (A26): a failing statement inside a transaction, then a save and `Commit`; asserts the saved row exists.
Fail today because the rows are not listed.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows with those names.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Write the rows and list them in `BehaviourSuite.All`.

- [ ] **Step 4: Run test to verify it passes**

Run: the same rows, then `Category=Database`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git commit -m "test(data): run ExecuteSql on PostgreSQL"
```

### Task 23: Behaviour rows: schema creation

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/SchemaCreation.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: K19 (schema half, from Task 17).

**Items:** 3
**Depends on:** Task 20
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Integration, postgres-14 and 18; tables mode in a scope schema, database mode on a database named `darkraise_ensure_<guid>`:
- `SchemaCreation::Creates_then_round_trips` (A11): `true`, a save with identity and the `gen_random_uuid()` default and a query round-trip; the second call `false` with no DDL logged.
- `SchemaCreation::Some_tables_refused` (A12): one table pre-created; throws, nothing created.
- `SchemaCreation::Deletes_only_model_tables` (A13): another table survives, schema survives; `true` then `false`.
- `SchemaCreation::Dependent_view_blocks_delete` (A14): a view on a model table; the call fails, every model table present.
- `SchemaCreation::Database_mode` (A15): creates the missing database and tables, `true`; deletes it, `true`; then `false`.
- `SchemaCreation::Database_drop_refused_while_connected` (A16): a second open session; fails, the database exists; then cleaned up.
- `SchemaCreation::Concurrent_creates` (A27): two contexts call `EnsureCreatedAsync` together; one `true`, one `false`, no error.
- `SchemaCreation::Long_names` (A19): a 63-byte limit failure names the table before any statement.
Fail today because the rows are not listed.

- [ ] **Step 2: Run test to verify it fails**

Run: the behaviour rows with those names.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `SchemaModel`; each database-mode row drops its database in a `finally` through the maintenance database.
2. List the rows in `BehaviourSuite.All`.

- [ ] **Step 4: Run test to verify it passes**

Run: the same rows, then `Category=Database`.
Expected: PASS on both servers.

- [ ] **Step 5: Commit**

```bash
git commit -m "test(data): create schemas on PostgreSQL"
```

### Task 24: README, documents, NativeAOT rows and CI floors

**Files:**
- Modify: `src/Darkraise/Data/README.md`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/Readme.cs`, `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`, `docs/dforge/specs/2026-11-29-data-architecture-design.md`, `CLAUDE.md`, `docs/dforge/registers/2026-11-28-data-programme.md`, `.github/workflows/portable-tests.yml` (`tests/Darkraise.Data.AotTests` needs no change: `Program.cs` passes `BehaviourSuite.All` to `SuiteHost`)

**Interfaces:**
- Consumes: every K.

**Items:** 1, 3, 4
**Depends on:** Task 22, Task 23
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `QueryDocumentationTests`**

- New rows (A22): the README's `## Raw SQL` and `## Schema creation` samples equal the bodies of the server tests marked `// README:raw-sql` and `// README:schema` in `Readme.cs`; fail today because the sections do not exist.
- The NativeAOT app (A20): `darkraise-data-tests` against the servers reports the same total and skipped counts as the xUnit host's `Category=Database` run, and the publish has no trim or AOT warning.

- [ ] **Step 2: Run test to verify it fails**

Run: the filtered run with `QueryDocumentationTests`.
Expected: FAIL.

- [ ] **Step 3: Implement**

1. README sections stating decisions 10 to 19 and the rulings' README sentences: the uncomposed classification and its cost for a plain `SELECT`, the flag table row, a function that writes runs uncomposed or through `ExecuteSqlAsync`, a cancelled uncomposed statement may have run, a hole-less script holding `BEGIN`/`COMMIT` defeats retries and savepoints, the trailing semicolon, read casts uncomposed (`"Name"::text AS "Name"`), `OnAddOrUpdate` set on insert only, a `to_regclass` hit on a view or index counts as existing.
2. Programme register row 15's note gains the porting rows of §3.13 and the rulings (no `DbParameter` holes; `$n` not rewritten; trailing semicolon; `EnsureDeletedAsync` scope and no force; saturation; `SqlQuery<T>` never tracks; one statement with holes; exact column names; no positional records; `[Keyless]` is `HasNoKey()`; `List<T>` hole refused; unused argument refused; `FromSqlInterpolated`/`ExecuteSqlInterpolatedAsync` names; a text changing no row returns 0, not -1; a function that writes is re-run by a retrying strategy when composed).
3. Architecture spec §3.2 (`ParameterWriter.AddNull()`, internal `ExecuteScriptAsync`) and §3.14 (`RowTypes` beside the model); `CLAUDE.md`'s Data entry names the raw SQL and schema types.
4. Publish the NativeAOT data app (Global Constraints command) and run it against the servers; raise `--minimum-expected-tests` of `Data tests` and `Data tests (NativeAOT)` from 188 by the rows Tasks 1, 21, 22 and 23 added (count from the run).

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run with `QueryDocumentationTests|Guards`; the AOT app and `Category=Database` runs with the servers up; then the Integration check.
Expected: PASS; equal counts in both hosts.

- [ ] **Step 5: Commit**

```bash
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/registers/2026-11-28-data-programme.md
git commit -m "docs(data): document raw SQL and schema creation"
```
