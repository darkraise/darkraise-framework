# Data bulk statements, concurrency tokens and savepoints Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A query can end in `ExecuteUpdateAsync` or `ExecuteDeleteAsync`, a save detects a changed row through application-managed tokens or PostgreSQL's `xmin` row version and gives EF Core's surface to resolve the conflict, and a user transaction takes named savepoints, on PostgreSQL 14 and 18, under the JIT and NativeAOT.

**Architecture:** Tokens are two flags of the runtime model; a save adds one condition per token to its `UPDATE` and `DELETE`, whose parameter is the entry's original value, and a row written twice in one save checks what the earlier command left. `PropertyValues` is three views over the tracker's existing storage. Savepoint names are bookkeeping of `ContextTransaction`, with the three texts written by the dialect. A bulk statement is a terminal operator of the query pipeline: the translated source is classified direct or keyed, written through two new SQL nodes, cached by shape and executed as `ExecuteSqlAsync` is.

**Tech Stack:** .NET 10 (BCL only), `System.Linq.Expressions`, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-08-data-bulk-concurrency-design.md

**Execution:** inline — `claude --model opus --effort high` — four tasks are risk 3 (Tasks 8, 9, 17 and 22) and the highest total is 8

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-bulk-concurrency`

**Plan review:** 2026-12-08 — dforge:judge-opus — executability 13 / coherence 14 / coverage 18 / assumptions 13 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `Query` references only `Metadata`, `Sql`, `Drivers` and `ChangeTracking`; `Sql` only `Drivers`; `ChangeTracking` never the root; the root `Darkraise.Data` references all of them. The public surface this plan adds is exactly spec §3.1: `ExecuteDeleteAsync` and `ExecuteUpdateAsync` on `DataQueryableExtensions`; `SupportsSavepoints`, `CreateSavepointAsync`, `RollbackToSavepointAsync`, `ReleaseSavepointAsync` on `IDbContextTransaction`; `Darkraise.Data.Query.UpdateSettersBuilder<TSource>`; `IsConcurrencyToken` and `IsRowVersion` on `PropertyBuilder<TProperty>`; `CurrentValues`, `OriginalValues`, `GetDatabaseValuesAsync`, `ReloadAsync` on `EntityEntry`; the setter of `PropertyEntry.OriginalValue`; `Darkraise.Data.ChangeTracking.PropertyValues`. Every other new type is `internal`. Every new type and public member carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error in the folder); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); nothing is added to the G2, G3 or G4 allow lists (A32); `LambdaExpression.Compile` only in `Darkraise.Data.Query.ParameterEvaluator` (G2); no `UnconditionalSuppressMessage` in `src`. Code over a runtime `Type` reaches generic code only through the model's per-type objects (`RuntimeEntityType<T>.Accept`), the property binders, or a closed switch.
- Gate 9: every value of a bulk statement and every token value is a parameter. The literals a statement's text may hold are the ones the gate check allows at `472c7c31e` and no other; the only text spliced into SQL is an identifier quoted by the dialect, a user savepoint name included. With `EnableSensitiveDataLogging` off, no log line or exception message carries a parameter, row, key, token or query-constant value: subexpressions are printed by `QueryPrinter`, never `Expression.ToString()`.
- A translator refusal is `NotSupportedException` built by the translator's `Refused(node, reason)` (the printed subexpression, `": "`, the reason), thrown before a connection is rented; a translation that throws caches no text. No message names an epic (A34).
- The golden SQL of epics 12 to 17 stays byte-identical (A31): an entity type with no token saves with the statements it had, the save savepoint's texts do not change, and an existing golden test is edited only where a task's Files line says "superseded".
- Names and behaviour follow EF Core 10 where the spec does not say otherwise; no file adapts EF Core or Npgsql source, so no origin header is added.
- `OperationCanceledException` is never wrapped. Failure classification is the existing one (`SaveExecutor`, `QueryExecutor.Classify`, `RawSqlExecutor`); SQLSTATE 40001 stays a transient failed save and is never turned into `DbUpdateConcurrencyException` (A37).
- Resource cap (owner rule 2026-12-08): `tools/test.sh` and `tools/build.sh` cap themselves. Every other build, publish or test executable is run as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` for `dotnet build` and `dotnet publish`, an explicit `timeout`, then `dotnet build-server shutdown`. Never run two core suites at once (earlyoom ends both with exit 143).
- A filtered run is `tools/test.sh --project core "<filter text>"`. A full-suite run passes when no test under `Darkraise.Tests.Data` or with `Category=Database` fails; the known failures of other programmes (WebP rows that read Git LFS pointers, Git `A12`, `PngApngQaAcceptanceTests.a27`, `TestingPlatformToolingAcceptance`) are reported and never edited.
- Server tests need the containers: `SRV=$(mktemp -p "$PWD/obj")`, `python3 tools/data/servers.py up --out "$SRV" postgres-14 postgres-18` once, then `DARKRAISE_DATA_SERVERS="$SRV"`; stop them with `python3 tools/data/servers.py down` before the task ends and confirm `python3 tools/data/servers.py list` shows none. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=<comma-separated names> tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d -p "$PWD/obj")` (`/tmp` is a small shared tmpfs), then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. After a killed publish delete `obj/**/native/*.o` of that project before the next one. With no server variable set, `"$DATA_AOT/darkraise-data-tests"` reports 13 passed server-less rows and two skipped results, exit 0.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows, inside `#if DATA_DRIVER_POSTGRES`) and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed. This plan adds no server-less row: `LocalChecks.All` keeps 13 entries, and a NativeAOT check of new generic code extends an existing server-less check (spec §3.11).
- A behaviour row that needs two sessions opens its second connection through the server's own source, never sleeps, and carries no `Category=Timing` trait: it waits on an observable state (`pg_stat_activity`) with a bounded poll.
- Do not edit Imaging, DontStarve, Benchmarks or other programmes' tests; report their failures.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; local only; `docs/dforge` is git-ignored, so files there are staged with `git add -f`; `.superpowers/` is never staged.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n, acceptance statements as An, decisions as Dn. Types are `internal` unless marked public. `Translation` is the private nested class of `QueryTranslator`, shared across its partial files.

- **K1 Row version mapping** (Task 2; `src/Darkraise/Data/Sql/StoreTypeMapping.cs`, `Providers/Postgres/PostgresStoreTypeMapping.cs`, `Metadata/ColumnBinders.cs`). `readonly record struct RowVersionColumn(string Column, string StoreType, ScalarKind Kind)`. `StoreTypeMapping` gains `abstract bool TryRowVersion(Type clrType, out RowVersionColumn column)` (PostgreSQL: true for `typeof(uint)` only, with `("xmin", "xid", ScalarKind.Int64)`), `abstract string RowVersionRequirement { get; }` (PostgreSQL: the T1 problem text of K14) and `abstract bool ComparesForEquality(string storeType, out string alternative)` (PostgreSQL: false for `json` with alternative `jsonb` and for `xml` with alternative `text`, compared case-insensitively; true otherwise). `ColumnBinders` gains `static ColumnBinder<TEntity> RowVersion<TEntity>(in BinderSource source) where TEntity : class`: the binder of a `uint` property that is a row version (`ArgumentException` when `source.PropertyType` is not `typeof(uint)`). It writes the `uint` as `ScalarKind.Int64` and reads an `Int64`; a value read outside `uint`'s range throws `InvalidOperationException` `"{Entity}.{Property}: the row version read is outside the range of uint."` (the value is not printed). `Create` and `CreateNamed` are unchanged, so a `uint` property that is no row version has no binder, as today.
- **K2 Token metadata** (Task 3). `PropertyConfiguration` gains `bool? ConcurrencyToken` and `bool RowVersion`. `RuntimeProperty` gains `bool IsConcurrencyToken { get; internal set; }` (true for a row version too) and `bool IsRowVersion { get; internal set; }`. `RuntimeEntityType` gains `IReadOnlyList<RuntimeProperty> Tokens` (the type's token properties that are not key properties, in property order; empty for a type with none) and `RuntimeProperty? RowVersion`. A row version property has `Column` `xmin`, `StoreType` `xid`, `Kind` `ScalarKind.Int64`, `Generated` `ValueGeneration.OnAddOrUpdate`, `IsNullable` false.
- **K3 Bank model** (Task 5; `tests/Darkraise.Data.Testing/Model/Concurrency/BankModel.cs`, namespace `Darkraise.Data.Testing.Model.Concurrency`, public, aliased `Bank` in tests). It is the model spec §4 calls the ledger; the name differs because `Model/Grouping/LedgerModel.cs` exists. `Branch` (`int Id`, `string Name`, `decimal Rate`, `List<Account> Accounts`); `Account` (`int Id` generated, `string Owner`, `decimal Balance`, `AccountStatus Status` (enum `Open`, `Frozen`, `Closed`), `string? Note`, `int? BranchId`, `Branch? Branch`, `List<Entry> Entries`, `int Version` marked `IsConcurrencyToken()`, and a shadow `string? Region` set with `EF.Property`); `Entry` (`int Id`, `int AccountId`, `Account Account`, `decimal Amount`, `DateTime At` stored `timestamp with time zone`; the foreign key cascades on delete); `Document` (`int Id`, `string Title`, `[Timestamp] uint Version`, `[ConcurrencyCheck] string? Tag`, `int? ReplacesId`, `Document? Replaces`, `int? SeeAlsoId`, `Document? SeeAlso`, both optional with `DeleteBehavior.ClientSetNull`); `Pair` (composite key `int Left`, `int Right`; `string Label`); keyless `AuditLine` (`string Text`, `int Level`) mapped with `HasNoKey().ToTable("AuditLines")`; keyless `AccountView` (`int Id`, `decimal Balance`) mapped with `HasNoKey().ToView("AccountView")`; `Holder` (`int Id`, `string Name`, `int? AccountId` with `IsConcurrencyToken()`, `Account? Account`: the foreign key that is itself a token, A36). `BankContext(DbContextOptions)` with `Branches`, `Accounts`, `Entries`, `Documents`, `Pairs`, `AuditLines`, `AccountViews`, `Holders`; `BankContext.Offline()` (static) builds a context that never connects, for golden tests.
- **K4 `xid` casts** (Task 6; `PostgresTypeNames`, `PostgresSqlDialect`, `SqlDialect`). A column of store type `xid` is read as `<column>::text::bigint` and a parameter compared with or written against it is `$n::text::xid`, at the five cast sites `SelectColumn`, `ParameterCast`, `ReadCast`, `ArithmeticOperand` and `ArrayCast`. No other store type's text changes.
- **K5 Statement tokens** (Task 7; `src/Darkraise/Data/Sql/SqlStatements.cs`). `readonly record struct SqlTokenColumn(SqlColumn Column, bool Nullable)`. `UpdateStatement` and `DeleteStatement` gain init-only `IReadOnlyList<SqlTokenColumn> Tokens { get; init; } = []` (no positional member is added). `SqlDialect.Generate` writes, after the key conditions and in list order, ` AND <quoted column> = <placeholder with ParameterCast>` for `Nullable` false and ` AND <quoted column> IS NOT DISTINCT FROM <placeholder with ParameterCast>` for true; token placeholders follow the key's in number. With `Tokens` empty the text is the one generated today.
- **K6 Parameter sources** (Task 8; `SaveCommandBuilder.cs`). `enum ParameterSource { Current, Original }`. `SaveCommand` gains `IReadOnlyList<ParameterSource> Sources`, parallel to `Parameters`; a token condition's parameter is `Original`, every other parameter `Current`. An `Original` parameter is written by the property's binder from the entry's snapshot, takes no read-back reference by its property index and is not nulled with its foreign key. `Writes` counts neither key nor token-condition parameters. `StatementCache`'s key is unchanged.
- **K7 Token sources of later commands** (Task 9). `SaveCommand` gains `IReadOnlyList<(int Parameter, int Command, int SourceParameter)> Carried`: a token parameter that sends the value parameter `SourceParameter` of the earlier command `Command` sent. `SaveCommandBuilder.AssignTokenSources(IReadOnlyList<SaveCommand> ordered)` runs after `SaveGraph.Order` returns and fills, for every command after the first for a row, each token parameter's source per §3.5 "Several commands for one row": a `Carried` entry when an earlier command for the row wrote that column, else a `References` entry to the latest earlier command for the row that read the column back, else `Original`. A `ReadBackReference` may name an `UPDATE`. `SaveChain` puts at most one command for a row into a chain.
- **K8 Bank oracle** (Task 11; `tests/Darkraise.Data.Testing/Query/BankOracle.cs`). `BankOracle.CreateAsync(DatabaseServer, CancellationToken)` creates the schema in a scope of its own with `EnsureCreatedAsync`, seeds it through `SaveChangesAsync` and holds the same rows in memory (`Branches`, `Accounts`, `Entries`, `Documents`, `Pairs`, `AuditLines`, navigations fixed up); `Bank()` opens a new context on the scope; `Connection(CancellationToken)` rents a second driver connection on the same schema for two-session rows; `ReadAccountsAsync`, `ReadEntriesAsync`, `ReadDocumentsAsync` and `ReadPairsAsync` read the tables' rows with `AsNoTracking`, ordered by key; `SameRows<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)` compares as `LedgerOracle.SameRows` does. The seed holds: two branches with different `Rate`s; accounts with and without a branch, with and without entries, in each `Status`, with NULL and non-NULL `Note`; at least three accounts of one branch; entries on both sides of a cut-off date; documents with NULL and non-NULL `Tag` and no cycle; four pairs; three audit lines.
- **K9 Property values** (Task 12; `src/Darkraise/Data/ChangeTracking/PropertyValues.cs`, `ArrayPropertyValues.cs`). Public `abstract class PropertyValues` with the members of §3.1, a `private protected` constructor taking the `RuntimeEntityType`, and the shared logic over three `private protected abstract` members: `object? Read(int property)`, `void Write(int property, object? value)` and `void Validate(int property, object? value)` (throws the exception the write would, changing nothing: every implementation calls `ScalarBoxing.ToScalar(value, property, type)` and discards the result, which is P3; the entry views add K10's checks). `SetValues` in each overload validates every value, then writes every value. `sealed class ArrayPropertyValues(RuntimeEntityType type, object?[] values) : PropertyValues` is the detached implementation; `ToObject()` creates the entity through the model's typed factory and assigns each CLR property through its binder.
- **K10 Entry views and original writes** (Task 13). `StateManager` gains `void SetOriginalValue(InternalEntry entry, int property, object? value)` with the rules of §3.7 "Writing original values"; `sealed class EntryPropertyValues` (`ChangeTracking/EntryPropertyValues.cs`) is the live view, constructed with the entry and a flag for current or original; its `Validate` runs K9's type check (P3), then throws P1 for a key property offered another value than its present one (either view) and P2 for the original view of an `Added` entry, so the indexer and every `SetValues` refuse before anything is written and report a fault with the text `PropertyEntry` reports it with; `EntityEntry.CurrentValues` and `OriginalValues` return a new view per call.
- **K11 Entry reader** (Task 14; `src/Darkraise/Data/ChangeTracking/IEntryReader.cs`, `src/Darkraise/Data/EntryReader.cs`). `interface IEntryReader { Task<object?[]?> ReadAsync(InternalEntry entry, string operation, CancellationToken cancellationToken); }` returns the row's values in property order, boxed as `PropertyEntry` boxes them, or null when no row has the entry's key. The root's `EntryReader(DbContext context)` implements it with the `StatementForm.SelectByKey` text `FindAsync` uses, through the same detector entry, stream refusal, connection rent, retries and failure classification; `StateManager` holds it as it holds its `INavigationLoader`. `StateManager` gains `void Reload(InternalEntry entry, object?[] values)` and uses its existing detach for a missing row.
- **K12 Savepoint texts** (Task 16; `SqlDialect`). `virtual bool SupportsSavepoints` (PostgreSQL: true), `abstract string CreateSavepoint(string identifier)`, `abstract string RollbackToSavepoint(string identifier)`, `abstract string ReleaseSavepoint(string identifier)`; PostgreSQL writes `SAVEPOINT <identifier>`, `ROLLBACK TO SAVEPOINT <identifier>` and `RELEASE SAVEPOINT <identifier>`. `identifier` is text already fit for SQL: the internal `darkraise_save_<n>` as it is written today, or `Quote(name)` for a user's name.
- **K13 User savepoints** (Task 17; `ContextTransaction`). `ContextTransaction` keeps `List<string> savepoints` (creation order) and implements the four members of §3.1. `ContextTransaction.ReservedPrefix` is `"darkraise_save_"`. A successful `RollbackToSavepointAsync` sets `FailedCause` and `FailedRollback` to null and `PendingRelease` to null.
- **K14 Messages** (each a test assertion; `{…}` is filled in):
  - Model build lines, as `(problem, fix)` pairs of the existing startup failure: T1 `("a row version on PostgreSQL is a uint mapped to the system column xmin.", "declare the property as uint.")`; T2 `("an entity type has at most one row version.", "keep one [Timestamp] or IsRowVersion() property.")`; T3 `("a row version cannot be part of a key, a foreign key or an index.", "use another property there.")`; T4 `("a row version takes no {call}.", "remove the call: the column is xmin.")` with `{call}` one of `HasColumnName`, `HasColumnType`, `HasDefaultValueSql`, `HasMaxLength`, `ValueGeneratedNever`, `ValueGeneratedOnAdd`; T5 `("a keyless entity type is never saved, so it takes no concurrency token.", "remove the token, or give the type a key.")`; T6 `("a concurrency token is compared with =, which {store type} does not have.", "map the column as {alternative}.")`.
  - Conflict: C1, appended to the existing conflict message when the entry's type has tokens: `" Concurrency tokens checked: {names joined with ", "}."`.
  - Bulk refusals, reasons after the printed subexpression and `": "`: B1 `"a bulk statement changes entities of the model that are mapped to a table."`; B2 `"a keyless entity type takes a bulk statement only over a plain filter."`; B3 `"a set property is a mapped scalar property of the element, written e => e.Property or e => EF.Property<T>(e, name)."`. `InvalidOperationException`s: B4 `"ExecuteUpdateAsync needs at least one SetProperty call."`; B5 `"ExecuteUpdateAsync sets {Type}.{Property} more than once."`; B6 `"{Type}.{Property} is the row version, which the database writes."`.
  - Savepoints: S1 `ArgumentException` `"A savepoint name cannot be empty."`; S2 `"A savepoint name cannot hold a NUL character."`; S3 `"A savepoint name is at most {n} UTF-8 bytes on this provider."`; S4 `"Savepoint names beginning 'darkraise_save_' are reserved."`; S5 `InvalidOperationException` `"The transaction holds no savepoint with that name."` (the name is not repeated). An ended transaction and a failed-marked one throw the messages `ThrowIfEnded` and `ThrowIfFailed` throw today.
  - Property values: P1 is no new text: the `InvalidOperationException` `StateManager.KeyChanged(type, property)` builds today (`"{Type}.{Property}: a key property of a tracked entity changed, and a save cannot change a key. Restore its value, or delete and add the entity to give it a new key."`), which `PropertyEntry.CurrentValue` already throws for a key; P2 `InvalidOperationException` `"{Type} is Added and has no original values to set."`; P3 is no new text: the `ArgumentException` `ScalarBoxing.ToScalar` throws today, whose message begins `"{Type}.{Property} holds {property type} values, not {offered type}."` or `"{Type}.{Property} cannot hold null."` (the offered value is not printed); P4 `ArgumentException` `"The values are of {other type}, not {Type}."`. An unknown property name and an untracked entity throw what `EntityEntry.Property` throws today.
- **K15 Bulk tree** (Task 19; `src/Darkraise/Data/Query/UpdateSettersBuilder.cs`, `Query/BulkMarkers.cs`, `Query/ShapeKey.cs`). `TerminalOperator` gains `ExecuteUpdate` and `ExecuteDelete`. `static class BulkMarkers` with `IQueryable<TSource> Set<TSource, TProperty>(IQueryable<TSource> source, Expression<Func<TSource, TProperty>> property, Expression<Func<TSource, TProperty>> value)` and `IQueryable<TSource> SetValue<TSource, TProperty>(IQueryable<TSource> source, Expression<Func<TSource, TProperty>> property, TProperty value)`; neither is ever invoked (each throws `InvalidOperationException` if it is). Public `sealed class UpdateSettersBuilder<TSource>` has an internal constructor and `internal Expression Apply(Expression source)`, which wraps `source` in one marker call per `SetProperty`, in call order; the marker's `MethodInfo` is the `Method` of a delegate created over `BulkMarkers.Set<TSource, TProperty>` or `SetValue<TSource, TProperty>` (D6), the property and value lambdas are quoted, and a constant overload's value is `Expression.Constant(value, typeof(TProperty))`. In the shape key the lambdas are structure and the constant a slot.
- **K16 Bulk SQL nodes** (Task 20; `src/Darkraise/Data/Sql/SqlTree.cs`). `sealed record SqlSetter(SqlColumn Column, SqlExpression Value)`. `sealed record SqlKeyPair(SqlColumn Target, string SourceColumn)`. `sealed record UpdateExpression(SqlTable Table, string Alias, IReadOnlyList<SqlSetter> Setters)` and `sealed record DeleteExpression(SqlTable Table, string Alias)`, each with init-only `SqlExpression? Predicate` (direct), and `SelectExpression? Source`, `string? SourceAlias`, `IReadOnlyList<SqlKeyPair> Keys` (keyed; `Keys` defaults to `[]`). `SqlDialect.Generate(UpdateExpression)` and `Generate(DeleteExpression)` return a `GeneratedQuery` as `Generate(SelectExpression)` does, through overridable members for the keyed join (`UPDATE … FROM (…) AS s WHERE` and `DELETE FROM … USING (…) AS s WHERE` on PostgreSQL). A `SET` target is written unqualified. The derived table's key columns are named `k0`, `k1`, … and its value columns `v0`, `v1`, …; the keyed target's alias is always `u` and the derived table's always `s`. Neither can capture a name of the source: every alias the translator allocates is `t<n>`, `c<n>` or `rn` (`QueryTranslator.cs` `Start`, `QueryTranslator.Joins.cs`; `GateCheckTests.ModuleAlias`), a bulk statement is never nested in another statement, and Task 28 adds `u`, `s`, `k<n>` and `v<n>` to the gate check's module aliases.
- **K17 Bulk translation** (Tasks 21 to 24; `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs`). `QueryTranslator` translates a tree under `TerminalOperator.ExecuteUpdate` or `ExecuteDelete` to a `TranslatedQuery` whose text is the statement, whose parameters are the statement's and whose shaper is the singleton `BulkResult.Instance` (`Query/BulkResult.cs`), carrying the source's paging Warning as a query does. `ContextQueryProvider.StatementsForTest(tree, terminal)` returns that one statement, so a golden test reads a bulk text as it reads a query's. `Translation.Classify()` answers direct or keyed per §3.2's table.
- **K18 Bulk execution** (Task 25; `src/Darkraise/Data/BulkExecutor.cs`). `sealed class BulkExecutor(DbContext context)` with `Task<int> ExecuteAsync(Expression tree, TerminalOperator terminal, string operation, CancellationToken cancellationToken)`; `ContextQueryProvider` exposes it as `Bulk`. The public methods build the tree (K15) and call it with `nameof(ExecuteUpdateAsync)` or `nameof(ExecuteDeleteAsync)`.

## Assumptions (evidence)

- PostgreSQL 14 and 18 read and compare `xmin` through `text` casts, write the keyed forms and follow the savepoint rules of spec §5 (probes P1 to P5 ran with `psql` on 14.25 and 18.7 on 2026-12-08, script not kept) — Task 1 holds each as a server row.
- The driver's binary `int8` parameter and result take the two casts through the extended protocol (spec §5, "not yet shown") — unverified — Task 1 verifies it. If it fails, Task 1's Step 3.3 applies: the row-version work stops and the owner is asked (ruling: a failed wire probe stops the token stage).
- Under READ COMMITTED a keyed `UPDATE … FROM (select) AS s` blocked on a row keeps the derived table's row and re-reads the target's (probe P6, spec §5) — unverified — Task 1 verifies it. A contrary result changes only the README's warning (spec §5), through the ruling path.
- Arithmetic on the row version, `Distinct`, `Union` and `GroupBy` over it, the array comparison `xmin = ANY($1::text[]::xid[])` that K4's `ArrayCast` site writes, and the name of the read-back column `"xmin"::text::bigint` (spec §3.6) — unverified — Task 1 verifies them as assertions of `Row_version_outcomes`. The spec asks the first task to record them in the README; the README's "Concurrency tokens" section does not exist until Task 28, so Task 1 records them as the row's assertions and Task 28 writes the README sentences from that row.
- The `uint` binder, `PropertyValues.GetValue<TValue>`, `ToObject`, `SetValues` and `SetProperty<TProperty>` over a value type publish under NativeAOT with no new reflection (spec §5) — unverified — Tasks 2, 12 and 19 verify it, each as its stage's first task, by extending an existing server-less check.
- The translator can bind a set value's element properties to the keyed target's alias while its joins stay in the derived table (spec §5, second assumption; `QueryTranslator.Wrapping.cs` remaps an element's columns to a derived table today) — unverified — Task 22 verifies it with the three keyed set values as its first golden tests. Spec §5 calls them the bulk stage's first golden tests and §3.12 orders the stage direct then keyed: the direct form (Task 21) is the translation the keyed one extends, so the three are the first tests after it and before every other keyed form, refusal and the executor.
- `SaveGraph` builds fix-up commands for insert and delete cycles and fixes no order between two fix-ups of one row (`src/Darkraise/Data/SaveGraph.cs:55-73`); `SaveCommandBuilder` picks written and returning columns and returns `Generated == OnAddOrUpdate` columns on `UPDATE` (`:255-290`), assigns read-back references per property index (`:423-457`), and `Writes` is at `:537`; `SaveChain`'s chain rules are at `SaveChain.cs:138-147` (read 2026-12-08 at `472c7c31e`).
- A save in a user transaction takes `darkraise_save_<n>`, sets `PendingRelease` after an accepted save and `FailedCause` when its clean-up rollback fails (`SaveExecutor.cs:328-380`, `ContextTransaction.cs:18-52`); the releasing view sends `RELEASE SAVEPOINT` ahead of the next command (`ContextConnection.cs:100-183`); the six sites that write a savepoint text are `ContextConnection.cs:128,155`, `RawSqlExecutor.cs:140,151`, `SaveExecutor.cs:370,434` (`rg "SAVEPOINT" src/Darkraise/Data`, 2026-12-08).
- `[ConcurrencyCheck]` and `[Timestamp]` fail the model build today with "are not supported yet" (`src/Darkraise/Data/ModelConventions.cs:377-383`), asserted by the `concurrency-check` and `timestamp` rows of `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs` (`:281-282`, `:441-442`; the `timestamp` fixture `Stamped.Stamp` is a `byte[]`, `:155-160`) and by the `SinkFailures` entries `("Concurrent", "Token", [])` and `("Concurrent", "Version", [])` of `data-entity-model.acceptance.cs:2540-2541` (`Concurrent.Version` is a `[Timestamp] byte[]`, `:2422-2432`), read 2026-12-08: the superseded tests of §3.11, edited by Task 3. A `[Timestamp] byte[]` still fails after this plan, with T1, so only the `[ConcurrencyCheck]` expectations go; `:3505-3506` is A21's list of strings the README must hold and is not edited.
- Scalar terminals ignore includes (`src/Darkraise/Data/Query/QueryTranslator.cs:251-260`, `ignoreIncludes`), which the bulk terminals join (D20).
- A golden test reads a statement through `ContextQueryProvider.StatementsForTest` (`ContextQueryProvider.cs:88-95`) and the shape cache through `QueryCache.TextsPerShape` (`Query/QueryCache.cs:238`); the gate check enumerates families by the prefix of its `Cases` keys (`tests/Darkraise.Tests/Data/Query/GateCheckTests.cs:958-994`), so a new golden class fails no guard until Task 28 adds the family `Bulk`.
- The data steps use `--minimum-expected-tests 410` (`.github/workflows/portable-tests.yml:274,286`) and the Windows dispatch `239` (`.github/workflows/ci.yml:146,155`), pinned by `tools/tests/test_data_aot_test_app_acceptance.py:100-103` and `test_data_ci_services_acceptance.py:760`; the server-less floor 13 (`ci.yml:115`) stays (read 2026-12-08). Task 28 raises the four values and the tests that pin them.
- The Integration check's last runs took 510 s and 1882 s (`.dforge/suites.tsv`, column 7, at `b5ebdf418`), above 300 s, and exited 1 on other programmes' tests only, so the Task check is rule 4 and a full-suite run is judged by the Global Constraints' rule.
- `Darkraise.Data.Testing` sees the module's internals (`src/Darkraise/Darkraise.csproj:24`), so a server-less check may construct `UpdateSettersBuilder<TSource>` and `ArrayPropertyValues`.
- Scores count file shapes (`reference/ladder.md`): a task's test files are one shape; the partial files of `QueryTranslator` are one shape, with a one-line dispatch, wiring or accessor edit outside a task's own files part of the shape it serves; an abstract member and its PostgreSQL override are one shape; and a facet's path from `PropertyBuilder` through `PropertyConfiguration` and `ModelConventions` to the runtime model is one shape, the path every existing facet follows.
- The spec's bulk texts name the source's tables `a`, `b` and `e` for readability ("aliases as the translator numbers them", §3.2); the translator names a root `t0` and each join `t<n>` (`src/Darkraise/Data/Query/QueryTranslator.cs:323`, `QueryTranslator.Joins.cs:268`, read 2026-12-08), so the golden strings of Tasks 21 to 25 use `t0` and `t1`. Task 20 builds its nodes by hand and keeps the aliases its tests supply.
- The spec fixes no text for a key write or a wrongly typed write through `PropertyValues` (§3.7 names the exception types only), and `PropertyEntry.CurrentValue` already has a text for each (`StateManager.cs:1138`, `PropertyEntry.cs` `ScalarBoxing.ToScalar`): K14's P1 and P3 are those texts, so one fault reads the same through every entry point.
- Plan review round 1 (2026-12-08, `dforge:judge-opus`) scored executability 13 and assumptions 13, both borderline, with no Critical finding: its six Important findings are fixed in this revision (Task 3's superseded rows and T1, K1's `RowVersion` signature, the array probe of Task 1, Task 9's test-local model, Task 13's messages), so the plan goes to execution without a second round.
- `claude --model opus --effort high` is the floor for a total of 8 with risk 3 (`reference/ladder.md`). Risk 3 is given to the four tasks where a wrong result silently loses a committed write or commits half a save: Tasks 8 and 9 (the token a save checks), 17 (the failed mark a rollback clears) and 22 (the keyed set value under a concurrent commit).

## Task index

1. Probes as server rows
2. Row version mapping and the uint binder under NativeAOT
3. Token facets in the model
4. Token build failures and schema creation
5. Bank test model
6. xid casts in the dialect
7. Token conditions in the statement text
8. Original-value parameters in a save
9. Several commands for one row
10. The row version in queries
11. Bank oracle and behaviour rows: tokens
12. PropertyValues under NativeAOT
13. Entry views and original-value writes
14. GetDatabaseValuesAsync and ReloadAsync
15. Behaviour rows: resolving a conflict
16. Savepoint texts from the dialect
17. User savepoints
18. Behaviour rows: savepoints
19. Bulk setters and markers under NativeAOT
20. Bulk SQL nodes and their text
21. Direct bulk translation
22. Keyed set values
23. Keyed sources and the keyed delete
24. Bulk refusals
25. Bulk executor and the public methods
26. Behaviour rows: bulk statements against LINQ to Objects
27. Behaviour rows: bulk execution, tokens and locks
28. Gate check, NativeAOT app, documentation and CI floors

---

### Task 1: Probes as server rows

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ConcurrencyProbes.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: none.
- Produces: none (evidence for Tasks 2 to 27).

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Write the failing test**

Server rows in `ConcurrencyProbes`, raw SQL through the driver as `ChainProbes` sends it, over tables of a `SchemaScope`, each asserting what spec §5 states. One row per probe:
- `ConcurrencyProbes.Xid_casts_on_the_wire` (P1 and the wire assumption): `SELECT xmin::bigint` fails with SQLSTATE 42846 and a parameter `$1::xid` bound as `Int64` fails with 42846; `SELECT xmin::text::bigint` read with `GetInt64` returns a value above 0; with that value bound as a binary `Int64` parameter through a prepared command, `WHERE xmin = $1::text::xid` and `WHERE xmin IS NOT DISTINCT FROM $1::text::xid` each return the row, and the value plus one returns none.
- `ConcurrencyProbes.Row_version_statements` (P2): `UPDATE … WHERE id = $2 AND xmin = $3::text::xid RETURNING xmin::text::bigint` with the current value returns one row whose value differs from the old one, and with the old value again returns no row; `SELECT s.xmin FROM (SELECT xmin::text::bigint AS xmin FROM t) AS s` returns the value; the same update inside `WITH c0 AS (… RETURNING xmin::text::bigint) SELECT (SELECT count(*) FROM c0), (SELECT xmin FROM c0)` returns count 1 and the new value.
- `ConcurrencyProbes.Row_version_outcomes` (the three outcomes of §3.6): the reader's column name for `"xmin"::text::bigint` in a `RETURNING` list is `xmin`; `SELECT xmin::text::bigint + 1` succeeds and returns the value plus one; `SELECT DISTINCT xmin::text::bigint`, the same in a `UNION` and in a `GROUP BY` each succeed; `WHERE xmin = ANY($1::text[]::xid[])` with a bound `Int64[]` parameter holding the row's value returns the row, and holding only another value returns none; `ORDER BY xmin` and `WHERE xmin < $1::text::xid` fail with a SQLSTATE the row records (assert the class `42`).
- `ConcurrencyProbes.Xmin_within_one_transaction` (P3): two updates of one row in one transaction return the same `xmin`; an update after `SAVEPOINT` returns another.
- `ConcurrencyProbes.Keyed_statements` (P4): `UPDATE t SET n = t.n + s.v0 FROM (SELECT a.id AS k0, b.r AS v0 FROM t AS a LEFT JOIN b ON … ORDER BY a.id LIMIT 2) AS s WHERE t.id = s.k0` changes exactly the two selected rows; `DELETE FROM t AS u USING (SELECT a.id AS k0 FROM t AS a ORDER BY a.id LIMIT 1) AS s WHERE u.id = s.k0` deletes one; `UPDATE t AS a SET n = a.n + 1` succeeds and `UPDATE t AS a SET a.n = 1` fails with SQLSTATE 42703; a derived table holding one key twice updates that row once and the command's count is 1.
- `ConcurrencyProbes.Savepoint_rules` (P5): after a failing statement in a transaction, `RELEASE SAVEPOINT a` fails with 25P02 and `ROLLBACK TO SAVEPOINT a` succeeds, after which a statement succeeds; `SAVEPOINT a` twice then `ROLLBACK TO a` undoes only what followed the second, and `RELEASE a` then `ROLLBACK TO a` reaches the first; releasing a savepoint makes `ROLLBACK TO` one created after it fail with 3B001, after which every statement fails with 25P02.
- `ConcurrencyProbes.Keyed_update_under_a_lock` (P6, two connections): connection B updates one row's `n` by 100 in an open transaction; connection A starts `UPDATE t SET n = t.n * s.v0, m = s.v1 FROM (SELECT a.id AS k0, 2 AS v0, a.n AS v1 FROM t AS a) AS s WHERE t.id = s.k0`; the row polls `pg_stat_activity` until A's backend shows `wait_event_type = 'Lock'` (bounded at 30 s, no sleep longer than 50 ms per poll), then B commits; afterwards the locked row's `n` is `(old + 100) * 2` and its `m` is `old`.

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers (Global Constraints), then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=ConcurrencyProbes tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. Write the seven rows after `ChainProbes`' pattern and list them in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES` with the server filter `"postgres"`.
2. A probe that returns other than stated is a contrary observation: record it and take it through the ruling path (the spec section is amended or the form leaves the epic); never change the assertion to match.
3. If `Xid_casts_on_the_wire` or `Row_version_statements` fails on the wire, spec §5 and §3.12 apply: the row-version work (the row-version parts of Tasks 2, 4, 6, 9, 10 and 11) stops, the question goes to the owner (in an auto run, onto the pending list with those tasks deferred), and the application-managed token tasks continue.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): hold the concurrency probes as rows"` with the two files.

### Task 2: Row version mapping and the uint binder under NativeAOT

**Files:**
- Modify: `src/Darkraise/Data/Sql/StoreTypeMapping.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresStoreTypeMapping.cs`, `src/Darkraise/Data/Metadata/ColumnBinders.cs`
- Modify: `tests/Darkraise.Data.Testing/Model/BinderChecks.cs` (extend `Every_form_round_trips`)
- Test: `tests/Darkraise.Tests/Data/Model/StoreTypeTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K1.

**Items:** 2, 4
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/StoreTypeTests.cs::Row_version_is_a_uint_on_xmin` (unit): `PostgresStoreTypeMapping`'s `TryRowVersion(typeof(uint), out c)` is true with `c == new RowVersionColumn("xmin", "xid", ScalarKind.Int64)`; it is false for `typeof(byte[])`, `typeof(long)` and `typeof(uint?)`; `RowVersionRequirement` is K14's T1 problem text; fails today because the members do not exist.
- `StoreTypeTests::Tokens_need_an_equality_operator` (unit): `ComparesForEquality("json", out a)` is false with `a == "jsonb"`, `("XML", out a)` false with `"text"`, and `"jsonb"`, `"text"`, `"integer"`, `"xid"` are true; fails today for the same reason.
- `tests/Darkraise.Data.Testing/Model/BinderChecks.cs::Every_form_round_trips` (extend; server-less check, both hosts): a `uint` property bound through `ColumnBinders.RowVersion<TEntity>` (K1) writes `4_000_000_000u` as the `Int64` 4000000000 to the recording writer, reads the `Int64` 4000000000 back as that `uint`, a read of the `Int64` 4294967296 throws `InvalidOperationException` with K1's message, which does not hold the value, and `RowVersion` over an `int` property throws `ArgumentException`; fails today because `ColumnBinders.RowVersion` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~StoreTypeTests|FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (does not compile: `TryRowVersion` is not defined).

- [ ] **Step 3: Implement**

1. K1 as stated (spec §3.4 "The provider maps the row version"). The binder is plain generic code over the statically named `uint`, built by `ColumnBinders.RowVersion<TEntity>`; Task 3's conventions call it for a property whose configuration says row version. `Create` and `CreateNamed` do not change, so a `uint` property that is no row version is refused exactly as today, which Task 4's `Token_failures` asserts.
2. Publish the data test app with NativeAOT (Global Constraints) and run `"$DATA_AOT/darkraise-data-tests"` with no server variable. If the binder cannot be compiled without a warning, stop and take it through the ruling path; do not suppress.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the publish and the binary.
Expected: PASS; the publish prints no warning; the binary reports 13 passed server-less rows, exit 0.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): map the row version to xmin"` with the five files.

### Task 3: Token facets in the model

**Files:**
- Modify: `src/Darkraise/Data/Metadata/Builders/PropertyBuilder.cs`, `src/Darkraise/Data/Metadata/Builders/PropertyConfiguration.cs`, `src/Darkraise/Data/ModelConventions.cs`, `src/Darkraise/Data/Metadata/RuntimeProperty.cs`, `src/Darkraise/Data/Metadata/RuntimeEntityType.cs`
- Modify (superseded, §3.11): `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs` (the `concurrency-check` and `timestamp` rows), `tests/Darkraise.Tests/Data/Model/data-entity-model.acceptance.cs` (one entry of `SinkFailures`)
- Test: `tests/Darkraise.Tests/Data/Model/TokenModelTests.cs`

**Interfaces:**
- Consumes: K1.
- Produces: K2; the failure line T1 of K14.

**Items:** 2, 4
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/TokenModelTests.cs::Fluent_and_annotation_mark_a_token` (unit, A10): over test-local entity types, a property with `IsConcurrencyToken()` and one with `[ConcurrencyCheck]` each have `IsConcurrencyToken` true and `IsRowVersion` false; `[ConcurrencyCheck]` with `IsConcurrencyToken(false)` has it false; a nullable, a shadow, an enum and an identity property each take the mark; a key property marked a token builds and is absent from `RuntimeEntityType.Tokens`; `Tokens` lists the others in property order; a type with no token has `Tokens.Count == 0` and `RowVersion == null`; fails today because the builder members do not exist.
- `TokenModelTests::Row_version_is_xmin` (unit, A10): `IsRowVersion()` on a `uint` property and `[Timestamp]` on another type's `uint` property each give `Column == "xmin"`, `StoreType == "xid"`, `Kind == ScalarKind.Int64`, `Generated == ValueGeneration.OnAddOrUpdate`, `IsNullable == false`, `IsRowVersion` and `IsConcurrencyToken` true, and `RuntimeEntityType.RowVersion` is that property and it is in `Tokens`; fails today for the same reason.
- `TokenModelTests::Row_version_needs_a_uint` (unit theory, A11): `[Timestamp]` and `IsRowVersion()` on a `byte[]`, a `long` and a `uint?` property each fail the build with exactly one line for the property, holding the entity type's name, the property's name and K14's T1 pair; fails today because the line does not exist.
- `ModelFailureTests::Each_failure` (superseded rows): the `concurrency-check` row, its case in `Row` and its `Concurrency` type are removed, because `[ConcurrencyCheck]` on an `int` now builds (`TokenModelTests` holds that); the `timestamp` row (`Stamped.Stamp`, a `byte[]`) stays and its expected tokens become `["declare the property as uint"]`, T1's fix; fails today because the line says "not supported yet".
- `data-entity-model.acceptance.cs::A13_one_exception_lists_every_failure_of_the_build_with_the_context_entity_property_and_fix` (superseded list): `SinkFailures` loses `("Concurrent", "Token", [])`, because `[ConcurrencyCheck]` on a `string` builds, and keeps `("Concurrent", "Version", [])`, whose `[Timestamp] byte[]` still fails, now with T1; passes today and fails once Step 3.2 removes the old failure, until the entry is removed.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TokenModelTests|FullyQualifiedName~ModelFailureTests"`
Expected: FAIL (does not compile: `IsConcurrencyToken` is not defined).

- [ ] **Step 3: Implement**

1. `PropertyBuilder<TProperty>.IsConcurrencyToken(bool concurrencyToken = true)` and `IsRowVersion()` (§3.1) set K2's configuration members and return `this`; XML documentation states that the application sets a token's new value itself and that a row version is a `uint` on PostgreSQL.
2. `ModelConventions`: delete the "not supported yet" failure; read `[ConcurrencyCheck]` and `[Timestamp]` as the other annotations are read, the fluent call winning (`IsConcurrencyToken(false)` clears the attribute's mark); a row version takes its column, store type and kind from K1's `TryRowVersion`, `Generated` `OnAddOrUpdate`, and K1's binder. A row version of a type `TryRowVersion` refuses adds no property and one failure line, T1: `failures.Add(type, property, mapping.RowVersionRequirement, "declare the property as uint.")`.
3. K2's runtime members, filled when the runtime type is built. Edit the acceptance file only at `SinkFailures` (the `("Concurrent", "Token", [])` entry, `:2540`): its `Concurrent` type (`:2422-2432`) and A21's README list (`:3505-3506`) stay as they are.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add concurrency token facets"` with the eight files.

### Task 4: Token build failures and schema creation

**Files:**
- Modify: `src/Darkraise/Data/ModelConventions.cs`, `src/Darkraise/Data/SchemaOperations.cs`
- Test: `tests/Darkraise.Tests/Data/Model/TokenFailureTests.cs`, `tests/Darkraise.Tests/Data/Saving/SchemaOperationsTests.cs` (extend)

**Interfaces:**
- Consumes: K1, K2.
- Produces: the failure lines T2 to T6 of K14 (T1 is Task 3's).

**Items:** 2, 4
**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/TokenFailureTests.cs::Row_version_failures` (unit theory, A11): one row per case, each asserting the startup failure holds exactly one line for the property with the entity type's name, the property's name and K14's pair: two row versions on one type (T2, one line for the second); a row version in a key, in a foreign key and in an index (T3); a row version with `HasColumnName("v")`, `HasColumnType("bigint")`, `HasDefaultValueSql("0")`, `HasMaxLength(4)`, `ValueGeneratedNever()` and `ValueGeneratedOnAdd()` (T4 with that call's name); `HasColumnName("xmin")` builds; fails today because the lines do not exist.
- `TokenFailureTests::Token_failures` (unit theory, A11): a token on a keyless type (T5); a token on a `string` property with `HasColumnType("json")` (T6 naming `json` and `jsonb`) and `HasColumnType("xml")` (T6 naming `xml` and `text`); the same with `jsonb` builds; a plain `uint` property that is no row version fails with the line it gave at `472c7c31e`; fails today for the same reason.
- `tests/Darkraise.Tests/Data/Saving/SchemaOperationsTests.cs::Row_version_has_no_column` (unit, A10): the `CREATE TABLE` operation of a row-versioned type lists every mapped column but `xmin`, and its text does not contain `xmin`; fails today because the column is listed.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TokenFailureTests|FullyQualifiedName~SchemaOperationsTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The failures of §3.4 "Build failures", one `failures.Add(type, property, problem, fix)` each with K14's pairs, collected with the build's other lines (one startup failure, every line). T1 is already written by Task 3; T6 asks K1's `ComparesForEquality` with the property's resolved store type.
2. `SchemaOperations` leaves a row version property out of the columns of `CREATE TABLE` (§3.4 "Schema creation").

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): refuse unsupported token models"` with the four files.

### Task 5: Bank test model

**Files:**
- Create: `tests/Darkraise.Data.Testing/Model/Concurrency/BankModel.cs`
- Test: `tests/Darkraise.Tests/Data/Model/BankModelTests.cs`

**Interfaces:**
- Consumes: K2.
- Produces: K3.

**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/BankModelTests.cs::Model_builds_with_its_tokens` (unit): `BankContext.Offline()` builds its model without a connection; `Account.Version` is a token and no row version; `Document.Version` is the row version on `xmin`; `Document.Tag` is a nullable token and `Document`'s `Tokens` are `Version`, `Tag` in property order; `Holder.AccountId` is a foreign key and a token; `Pair` has a two-column key; `AuditLine` and `AccountView` are keyless, the first mapped to a table and the second to a view; `Document` has the two self-referencing optional foreign keys `ReplacesId` and `SeeAlsoId`; fails today because the model does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BankModelTests"`
Expected: FAIL (does not compile: `BankContext` is not defined).

- [ ] **Step 3: Implement**

1. K3 as stated, after `Model/Grouping/LedgerModel.cs`'s pattern (public types, `OnModelCreating` with the fluent calls K3 names, `Offline()` as `LedgerOracle.Offline()` builds its context). `Account.Version` uses the fluent call and `Document` the two attributes, so both configuration paths are in the suite.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "test(data): add the bank test model"` with the two files.

### Task 6: xid casts in the dialect

**Files:**
- Modify: `src/Darkraise/Data/Providers/Postgres/PostgresTypeNames.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs` (extend), `tests/Darkraise.Tests/Data/Sql/SelectCastTests.cs` (extend)

**Interfaces:**
- Consumes: K1 (the store type `xid` with `ScalarKind.Int64`).
- Produces: K4.

**Items:** 4
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/PostgresCastTests.cs::Xid_is_reached_through_text` (unit): for `new SqlColumn("xmin", "xid", ScalarKind.Int64)`, `SelectColumn` returns `"xmin"::text::bigint` and `ParameterCast` returns `::text::xid`; every existing row of the class is unchanged; fails today because each writes a single cast.
- `tests/Darkraise.Tests/Data/Sql/SelectCastTests.cs::Xid_in_a_select` (unit): a `SelectExpression` that projects an `xid` column of alias `d` at the outermost level writes `"d"."xmin"::text::bigint`; one that compares it with a parameter writes `"d"."xmin" = $1::text::xid`; one that adds a parameter to it writes the column operand as `"d"."xmin"::text::bigint`; one that tests it against an array parameter writes the array's cast so that the text is `"d"."xmin" = ANY($1::text[]::xid[])`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PostgresCastTests|FullyQualifiedName~SelectCastTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. K4 (§3.6): `PostgresTypeNames` names `xid` as a store type reached through `text` in both directions; the five sites `SelectColumn`, `ParameterCast` (`PostgresSqlDialect`), `ReadCast`, `ArithmeticOperand`, `ArrayCast` (`SqlDialect`) write the two-step form for it and their present text for every other type.
2. If Task 1's `Row_version_outcomes` showed the array form or the arithmetic form fails on the server, the golden string for that site is the form the probe proved, recorded through the ruling path.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Sql|FullyQualifiedName~GoldenTests"`.
Expected: PASS, every existing golden text unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): cast xid through text"` with the five files.

### Task 7: Token conditions in the statement text

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlStatements.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs` (extend)

**Interfaces:**
- Consumes: K4.
- Produces: K5.

**Items:** 2, 4
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs::Update_checks_its_tokens` (unit, A12): an `UpdateStatement` of table `Accounts` setting `Balance` and `Version`, key `Id`, `Tokens` `[(Version integer, Nullable false)]` generates `UPDATE "Accounts" SET "Balance" = $1, "Version" = $2 WHERE "Id" = $3 AND "Version" = $4` (with the casts the existing rows show for those store types); one of `Documents` setting `Title`, key `Id`, tokens `[(xmin xid, false), (Tag text, true)]`, returning `xmin`, generates `UPDATE "Documents" SET "Title" = $1 WHERE "Id" = $2 AND "xmin" = $3::text::xid AND "Tag" IS NOT DISTINCT FROM $4 RETURNING "xmin"::text::bigint`; fails today because `Tokens` does not exist.
- `PostgresStatementTests::Delete_checks_its_tokens` (unit, A12): a `DeleteStatement` of `Documents` with the same tokens generates `DELETE FROM "Documents" WHERE "Id" = $1 AND "xmin" = $2::text::xid AND "Tag" IS NOT DISTINCT FROM $3`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PostgresStatementTests"`
Expected: FAIL (does not compile: `Tokens` is not defined).

- [ ] **Step 3: Implement**

1. K5 (§3.5, first bullet). The condition's operator is chosen by `Nullable` alone; the parameter text is `Placeholder(n)` plus `ParameterCast(column)`, so the row version's is `$n::text::xid` through K4.
2. The chained form (`GenerateChain`) takes each member's own text, so a member built from a statement with tokens carries them with no change to the chain's writer; the chained golden text is Task 8's.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS, the class's existing rows included: they leave `Tokens` at its default and their texts do not change (A31).

- [ ] **Step 5: Commit**

`git commit -m "feat(data): write token conditions"` with the three files.

### Task 8: Original-value parameters in a save

**Files:**
- Modify: `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/TokenSaveTests.cs`

**Interfaces:**
- Consumes: K2, K3, K5.
- Produces: K6; the conflict text C1 of K14.

**Items:** 2, 4
**Depends on:** Task 5, Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Tests over `BankContext` on the `ScriptedProvider` of `Saving/Fakes`, reading the statements and parameter values the scripted connection received:
- `tests/Darkraise.Tests/Data/Saving/TokenSaveTests.cs::Update_sends_the_original_token` (unit, A12): an attached account with `Version` 3 whose `Balance` changes and whose `Version` is set to 4 saves with `UPDATE "Accounts" SET "Balance" = $1, "Version" = $2 WHERE "Id" = $3 AND "Version" = $4` and the values `(new balance, 4, id, 3)`; when only `Balance` changes the text is `UPDATE "Accounts" SET "Balance" = $1 WHERE "Id" = $2 AND "Version" = $3` with `Version`'s value 3; fails today because no token condition is written.
- `TokenSaveTests::Row_version_is_checked_and_read_back` (unit, A12, A14): a modified document with `Version` 700 and `Tag` null saves with `UPDATE "Documents" SET "Title" = $1 WHERE "Id" = $2 AND "xmin" = $3::text::xid AND "Tag" IS NOT DISTINCT FROM $4 RETURNING "xmin"::text::bigint` and the values `(title, id, 700L, null)`; the scripted read-back value 701 becomes the entity's `Version` and its snapshot's, so a second change saves with 701; a removed document sends `DELETE FROM "Documents" WHERE "Id" = $1 AND "xmin" = $2::text::xid AND "Tag" IS NOT DISTINCT FROM $3` with `(id, 700L, null)`; an inserted document's `INSERT` returns `"xmin"::text::bigint` and the entity takes the scripted value; fails today for the same reason.
- `TokenSaveTests::Chained_members_carry_the_conditions` (unit, A12): with `UseChainedSaves`, two modified accounts and a modified document save in one chain whose member texts each hold the conditions above and whose parameters hold the original values; fails today for the same reason.
- `TokenSaveTests::A_stale_token_is_a_conflict` (unit, A13, A17): a scripted row count of 0 for the account's update throws `DbUpdateConcurrencyException` whose `Entries` holds that entry, leaves the entry `Modified` with its values, and whose message ends with `Concurrency tokens checked: Version.` and holds neither the key value nor the token value; for the document the message names `Version, Tag`; with sensitive data logging on, the message holds the values as the key's are held today; an entity type with no token keeps today's message exactly; fails today because the message names no token.
- `TokenSaveTests::A_token_is_no_ordering_edge` (unit, A36): a modified `Holder` whose `AccountId` is unchanged, saved beside an inserted account, gains no ordering edge from its token condition (the two commands keep the order they have with the token removed); a tracked holder re-pointed at a new account with a generated key sends the account's read-back key in its `SET` and its original `AccountId` in its condition, unchained and chained; fails today because the parameters have no source.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TokenSaveTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `SaveCommandBuilder` passes the type's `Tokens` (K2) as `SqlTokenColumn`s to the `UpdateStatement` and `DeleteStatement` it builds (`Nullable` from the property), and appends one parameter per token after the key's, with `ParameterSource.Original` (K6). The `SET` list and the `RETURNING` list are built as today: the row version is never in `SET` and is returned by `INSERT` and `UPDATE` through the existing generated-on-add-or-update path. `StatementCache`'s key is unchanged, because a type's tokens are fixed.
2. Every place that turns a parameter's property index into a value reads the entry's snapshot for an `Original` parameter and its current value otherwise: the lone command's writer, the chain member's writer and `ParameterSizer`. The read-back reference assignment (`Links`) and the foreign-key nulling skip `Original` parameters; `Writes` ignores key and token-condition parameters.
3. The conflict message (`SaveExecutor`, where `DbUpdateConcurrencyException` is built) appends C1 for a type with tokens; values appear only under sensitive data logging, by the rule the key's values follow there today.
4. Nothing here handles a second command for one row: Task 9 does, and until then a fix-up on a token-bearing type sends original values in every command.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving"`.
Expected: PASS, every existing saving golden text unchanged (A31).

- [ ] **Step 5: Commit**

`git commit -m "feat(data): check tokens with original values"` with the three files.

### Task 9: Several commands for one row

**Files:**
- Modify: `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveGraph.cs`, `src/Darkraise/Data/SaveChain.cs`, `src/Darkraise/Data/SaveExecutor.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/TokenOrderTests.cs`

**Interfaces:**
- Consumes: K6.
- Produces: K7.

**Items:** 2, 4
**Depends on:** Task 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

Tests over `BankContext` on the `ScriptedProvider`, each asserting the texts in order and every parameter value:
- `tests/Darkraise.Tests/Data/Saving/TokenOrderTests.cs::Delete_cycle_reads_the_fix_up_back` (unit, A36): two tracked documents whose `ReplacesId` name each other (versions 700 and 710) are removed in one save: the fix-up `UPDATE "Documents" SET "ReplacesId" = $1 WHERE "Id" = $2 AND "xmin" = $3::text::xid AND "Tag" IS NOT DISTINCT FROM $4 RETURNING "xmin"::text::bigint` sends the original version of its row, and the `DELETE` that follows for the same row sends the value the scripted fix-up read back (720), not 700 or 710; the other document's delete sends its original version; fails today because the delete sends the original version.
- `TokenOrderTests::Insert_cycle_reads_the_insert_back` (unit, A36): two new documents that name each other are added in one save: the fix-up `UPDATE` after an insert sends the version that insert read back as its row version and `Tag`'s current value, and carries `RETURNING "xmin"::text::bigint`; fails today for the same reason.
- `TokenOrderTests::Two_cycles_chain_three_commands` (unit, A36): a document in two delete cycles through `ReplacesId` and `SeeAlsoId` is removed with its two partners: three commands for its row, the first with the original version, the second with the first's read-back value, the third with the second's; the test passes whichever of the two fix-ups the graph orders first; fails today for the same reason.
- `TokenOrderTests::A_foreign_key_token_follows_what_was_written` (unit, A36): over a test-local model of two types on the `ScriptedProvider` (the bank model is not changed): `Keeper` (`int Id`, `string Name`, `int? WardId` marked `IsConcurrencyToken()`, `Ward? Ward`, optional with `DeleteBehavior.ClientSetNull`) and `Ward` (`int Id`, `int KeeperId`, `Keeper Keeper`, required), both keys `ValueGeneratedNever()`, so `Keeper.WardId` is the cycle's only optional foreign key and the one a fix-up breaks. Delete cycle (a tracked keeper 1 with `WardId` 5 and ward 5 with `KeeperId` 1, both removed): the fix-up `UPDATE` of the keeper's table, `SET "WardId" = $1 WHERE "Id" = $2 AND "WardId" IS NOT DISTINCT FROM $3`, sends `(NULL, 1, 5)`, the ward's `DELETE` follows, and the keeper's `DELETE … WHERE "Id" = $1 AND "WardId" IS NOT DISTINCT FROM $2` sends `(1, NULL)`. Insert cycle (a new keeper 2 and a new ward 6 that name each other): the keeper's `INSERT` writes `WardId` NULL, and the fix-up `UPDATE` after the ward's insert sends `(6, 2, NULL)`; fails today for the same reason.
- `TokenOrderTests::A_chain_holds_one_command_per_row` (unit): with `UseChainedSaves`, the two fix-ups and the delete of the two-cycle document are never members of one chain, and the texts and values equal the unchained run's; fails today because the rule does not exist.
- `TokenOrderTests::A_stale_row_still_conflicts` (unit, A36): the scripted row count 0 for the first command of a cycle's row throws `DbUpdateConcurrencyException` naming that entry.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~TokenOrderTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. K7 (§3.5 "Several commands for one row"; ruling: token sources are assigned after `SaveGraph.Order`, walking each row's commands in final order). `AssignTokenSources` groups the ordered commands by entry, and for each command after the first for an entry sets each token parameter's source: the value an earlier command for the row set, when one wrote that column (`Carried`, naming that command's parameter); else the read-back of the latest earlier command for the row that returned the column (`References`: an insert for a token generated on add, any `UPDATE` of a row-versioned type for the row version); else `Original`. An insert checks nothing.
2. A fix-up `UPDATE` of a row-versioned type returns the row version like any `UPDATE` of the type (it is built through the same statement path), and the executor stores a read-back value where a later reference can read it when the source is an `UPDATE` as it does for an insert.
3. `SaveChain`: a chain holds at most one command for a row (§3.5), beside its existing rules; the new reference between two commands of one row cuts the chain.
4. The values a `Carried` parameter sends are the ones the earlier command sent, read at send time, so a foreign key set NULL by a fix-up is NULL in the next condition.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving"`.
Expected: PASS, every existing save-order and chained-save test unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): check a row written twice in a save"` with the five files.

### Task 10: The row version in queries

**Files:**
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs` (a `uint` value typed against the row version), `src/Darkraise/Data/Query/RawBinder.cs` only if the missing-column refusal does not already name the column
- Test: `tests/Darkraise.Tests/Data/Query/RowVersionGoldenTests.cs`

**Interfaces:**
- Consumes: K2, K3, K4.
- Produces: none.

**Items:** 4
**Depends on:** Task 6, Task 5
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Golden tests over `BankContext.Offline()` through `StatementsForTest`:
- `tests/Darkraise.Tests/Data/Query/RowVersionGoldenTests.cs::Equality_casts_the_parameter` (unit, A16): `db.Documents.Where(d => d.Version == v)` with a captured `uint v = 4_000_000_000` writes a predicate `"d"."xmin" = $1::text::xid` and sends the value as the `Int64` 4000000000; fails today because a `uint` value has no parameter plan (or, if it has, because the text holds a single cast).
- `RowVersionGoldenTests::Reads_cast_the_column` (unit, A16): a tracked query of `Documents`, the same with `AsNoTracking`, and `Select(d => d.Version)` each select `"d"."xmin"::text::bigint`; the select-by-key text `FindAsync` caches for `Document` selects it too; fails today for the same reason.
- `RowVersionGoldenTests::Raw_roots_select_it_themselves` (unit, A16): a non-composed `FromSql($"SELECT * FROM \"Documents\"")` read over a scripted reader whose columns lack `xmin` throws the binder's missing-column refusal naming the column `xmin`; with the column present the entity's `Version` is the scripted value.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~RowVersionGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. A value compared with a row version property is typed against its column as any equality's right-hand side is (§3.6): the parameter plan writes a `uint` as `ScalarKind.Int64` through the property's binder (K1), and the dialect's `ParameterCast` (K4) writes `::text::xid`. Nothing else is added: ordering and comparison operators on `xid` are the server's error (§3.6).
2. Projection and materialization read the column through the property's binder; if a shaper reads scalars by `ScalarKind` and CLR type in a closed switch, add the `uint` row for `Int64`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~GoldenTests"`.
Expected: PASS, every existing golden text unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): query the row version"` with the files changed.

### Task 11: Bank oracle and behaviour rows: tokens

**Files:**
- Create: `tests/Darkraise.Data.Testing/Query/BankOracle.cs`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/ConcurrencyTokens.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: K3 and the saves of Tasks 8 and 9.
- Produces: K8.

**Items:** 2, 4
**Depends on:** Task 9, Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Server rows in `ConcurrencyTokens` (postgres-14 and postgres-18), each on its own `BankOracle`:
- `ConcurrencyTokens.Schema_and_round_trip` (A10, A14): `EnsureCreatedAsync` creates `Documents` with no `xmin` column of its own (`information_schema.columns` lists none); an inserted document's `Version` is not 0 and equals the row's `xmin::text::bigint`; after an update it differs and equals the row's again; a second save by the same context succeeds; two saves of one document inside one user transaction succeed.
- `ConcurrencyTokens.Application_token_conflicts` (A13): two contexts read one account; the first changes `Balance`, sets `Version + 1` and saves; the second's save throws `DbUpdateConcurrencyException` whose `Entries` is its entry, the row holds the first context's values, the entry stays `Modified` with its values; in a save of that account and a new entry the entry is not inserted; inside a user transaction an earlier save's row is kept by the commit and the transaction is usable after the conflict; removing an account whose `Version` is stale conflicts the same way.
- `ConcurrencyTokens.Row_version_conflicts` (A14): a second context holding the old `Version` conflicts on update and on delete; `Update` of a detached document carrying a stale `Version` conflicts, and of one carrying the row's `Version` saves.
- `ConcurrencyTokens.Nullable_token` (A15): a document read with NULL `Tag` saves while the row's `Tag` is NULL and conflicts once another context set it; one read with a value conflicts once another context set it to NULL.
- `ConcurrencyTokens.Row_version_in_queries` (A16): `Where(d => d.Version == v)` returns the document; `Select(d => d.Version)`, `FindAsync` and an `AsNoTracking` query return the `uint` the row's `xmin` holds; `FromSql($"SELECT *, xmin FROM \"Documents\"")` reads it; the non-composed `FromSql` selecting `*` alone throws the binder's refusal naming `xmin`, and the composed one (`.Where(…)` after it) fails with SQLSTATE 42703.
- `ConcurrencyTokens.Cycles_of_row_versioned_rows` (A36): two documents naming each other through `ReplacesId` are added in one save and removed in one save with no conflict; a document in two delete cycles is removed with its partners in one save; a context that read one of two cyclic documents before another context changed it conflicts on its removal; each also with `UseChainedSaves`.
- `ConcurrencyTokens.Repeatable_read_is_a_failed_save` (A37): in a transaction begun at `IsolationLevel.RepeatableRead` that read an account, the save after another context changed and committed it throws `DbUpdateException` that is not a `DbUpdateConcurrencyException`, whose inner `DatabaseServerException` has `SqlState == "40001"` and `IsTransient`.

Fails today because the rows and the oracle do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=ConcurrencyTokens tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. K8 after `LedgerOracle`'s pattern; the seed is saved through `SaveChangesAsync`, so the oracle is itself the first end-to-end run of token saves.
2. The seven rows, listed in `BehaviourSuite.All`. A row that fails shows a defect of Tasks 2 to 10: fix it there (dforge:systematic-debugging), never in the row's assertion.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): run token saves against servers"` with the three files.

### Task 12: PropertyValues under NativeAOT

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/PropertyValues.cs`, `src/Darkraise/Data/ChangeTracking/ArrayPropertyValues.cs`
- Modify: `tests/Darkraise.Data.Testing/Model/ModelChecks.cs` (extend `Every_kind_model`)
- Test: `tests/Darkraise.Tests/Data/Saving/PropertyValuesTests.cs`

**Interfaces:**
- Consumes: K3.
- Produces: K9; the text P4 of K14.

**Items:** 5
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Tests over the runtime type of `Bank.Account` and `Bank.Document` from `BankContext.Offline()`, on `ArrayPropertyValues` built from an array of boxed values:
- `tests/Darkraise.Tests/Data/Saving/PropertyValuesTests.cs::Properties_are_the_scalar_names` (unit, A18): `Properties` of an account's values equals the names of the type's mapped scalar properties in model order, with `Id`, `Version`, `BranchId` and the shadow `Region`, and without `Branch` and `Entries`; of a document's values it holds `Version`; `foreach (var p in values.Properties) { _ = values[p]; }` reads every value; fails today because the type does not exist.
- `PropertyValuesTests::Reads` (unit, A19, A21): `values["Balance"]` is the boxed `decimal`; `GetValue<decimal>("Balance")` returns it; `GetValue<int>("Balance")` throws `InvalidCastException`; `TryGetValue<int>("Balance", out _)` and `TryGetValue<decimal>("Nope", out _)` return false and `TryGetValue<decimal>("Balance", out v)` true; `values["Nope"]` and `GetValue<int>("Nope")` throw the `InvalidOperationException` `EntityEntry.Property("Nope")` throws for that type; an enum reads as the enum and a nullable `int?` as null or the boxed `int`.
- `PropertyValuesTests::Writes_to_a_detached_array` (unit, A19, A21): `values["Balance"] = 5m` changes the array only; `values["Balance"] = "zq9"` throws `ArgumentException` whose message begins with P3's text for `Account.Balance` and does not hold `zq9`; assigning null to the non-nullable `Balance` throws P3; `SetValues(other)` copies every property from values of the same type and throws P4 for values of `Document`; `SetValues(new Dictionary<string, object?> { ["Balance"] = 7m, ["Unknown"] = 1 })` sets `Balance` and ignores `Unknown`; `SetValues(new Dictionary<string, object?> { ["Owner"] = "a", ["Balance"] = "x" })` throws P3 and leaves `Owner` unchanged; `SetValues(new Bank.Account { … })` copies the CLR properties and leaves the shadow `Region`; `SetValues(new { Balance = 1m })` and `SetValues(new Bank.Document())` throw P4 (A20).
- `PropertyValuesTests::Clone_and_ToObject` (unit, A19): `Clone()` equals the source property by property and a later write to either does not reach the other; `ToObject()` returns a new `Bank.Account` with every CLR property's value, `Branch` null and `Entries` as the type's constructor leaves it, and is the same for a `Bank.Document` with its `uint Version`.
- `tests/Darkraise.Data.Testing/Model/ModelChecks.cs::Every_kind_model` (extend; server-less check, both hosts): over the check's every-kind entity type, an `ArrayPropertyValues` reads each value with `GetValue<T>` of its own type (each scalar kind and its nullable form), `ToObject()` returns an entity whose properties equal them, and `SetValues` from that entity and from a dictionary write them back; fails today because the type does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PropertyValuesTests|FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (does not compile: `PropertyValues` is not defined).

- [ ] **Step 3: Implement**

1. K9 (§3.7 "`PropertyValues`"). Name lookup is by the type's property names; the indexer and `GetValue<TValue>` box as `ScalarBoxing.Box` does, and `GetValue<TValue>` casts the boxed value (`(TValue)value!`), so it is plain generic code. `Validate` calls `ScalarBoxing.ToScalar` for the property and discards the result (P3: the text `PropertyEntry.CurrentValue` gives a wrongly typed value today, which never prints the value).
2. `SetValues(object)` accepts only an instance of the type's CLR type (P4 otherwise, D14) and reads its properties through the model's typed accessors, the binders the materializer and the tracker use, never `PropertyInfo.GetValue`. `SetValues<TProperty>(IDictionary<string, TProperty>)` walks the dictionary's entries and ignores keys that name no property. Each overload validates all, then writes all.
3. `ToObject()` creates the instance through the entity type's typed factory (the materializer's) and assigns CLR properties through their binders; shadow values are dropped.
4. Publish the data test app with NativeAOT and run the binary with no server variable. If `GetValue<TValue>`, `ToObject` or `SetValues` cannot be compiled without a warning, stop and take it through the ruling path.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the publish and the binary.
Expected: PASS; the publish prints no warning; the binary reports 13 passed server-less rows, exit 0.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add PropertyValues"` with the four files.

### Task 13: Entry views and original-value writes

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/EntryPropertyValues.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs`, `src/Darkraise/Data/ChangeTracking/PropertyEntry.cs`, `src/Darkraise/Data/ChangeTracking/StateManager.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/EntryValuesTests.cs`

**Interfaces:**
- Consumes: K9, K2.
- Produces: K10; the text P2 of K14.

**Items:** 5
**Depends on:** Task 12, Task 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Tests over `BankContext` on the `ScriptedProvider` (attached entities; a save's parameters read from the scripted connection):
- `tests/Darkraise.Tests/Data/Saving/EntryValuesTests.cs::Views_are_live` (unit, A19): for an attached account, views taken before `account.Balance = 9m` show 9 in `CurrentValues["Balance"]` and the old value in `OriginalValues["Balance"]` after it; `CurrentValues["Balance"] = 11m` sets the entity's property and makes the entry `Modified` as assigning the property does; `CurrentValues["BranchId"] = id` re-points `Branch` as `PropertyEntry.CurrentValue` does; `CurrentValues.Clone()` is not changed by a later assignment; `CurrentValues.Properties` and `OriginalValues.Properties` equal the type's mapped scalar property names in model order (A18); `CurrentValues.SetValues(other)` copies from another `Bank.Account` instance, tracked or not, and throws `ArgumentException` (P4) for a DTO with the same property names (A20); fails today because the members do not exist.
- `EntryValuesTests::Original_writes_move_what_the_save_checks` (unit, A19): on an `Unchanged` account with `Version` 3, `OriginalValues["Version"] = 2` makes the entry `Modified` at the next change detection and the next save's update sends 2 in its token condition; `entry.Property("Version").OriginalValue = 1` does the same with 1; `OriginalValues.SetValues(databaseValues)` (an `ArrayPropertyValues`) replaces every snapshot value; fails today because `OriginalValue` has no setter.
- `EntryValuesTests::Generated_properties` (unit, A24, D15): for an attached document with `Version` 700: `OriginalValues["Version"] = 705u` sets the entity's `Version` to 705 and the next save's condition sends 705; `CurrentValues["Version"] = 9u` and `CurrentValues.SetValues(source)` whose source holds `Version` 9 leave the entity's `Version` and the checked value at 705 and throw nothing; `CurrentValues["Version"] = "x"` throws `ArgumentException` (P3); `entry.Property("Version").CurrentValue = 9u` throws what it throws at `472c7c31e`; after `OriginalValues.SetValues(database)` followed by a loop assigning every `CurrentValues[p]` from proposed values, the save's condition sends the database version.
- `EntryValuesTests::Refusals_change_nothing` (unit, A21): `OriginalValues["Id"] = other`, `CurrentValues["Id"] = other` and `entry.Property("Id").OriginalValue = other` throw `InvalidOperationException` with P1, the message `entry.Property("Id").CurrentValue = other` throws, while the present key value is accepted by each; a wrongly typed value through either view throws the `ArgumentException` (P3) the same write through `Property(...).CurrentValue` throws; any `OriginalValues[...] = v` and `Property(...).OriginalValue = v` on an `Added` entity throw P2, and its `OriginalValues[p]` reads the current value; `CurrentValues`, `OriginalValues` of an entry whose entity the context no longer tracks throw what `EntityEntry.Property` throws for it; a `SetValues` one of whose values is refused leaves every value and the entry's state as they were; each entry-level call made while another operation of the context runs throws the concurrency detector's `InvalidOperationException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EntryValuesTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K10 (§3.7, "Writing original values" and the write rules of "`PropertyValues`"). `EntryPropertyValues.Read` reads the entity's value (the tracker's getter, a shadow value from the entry) or the snapshot's (the current value when the entry has no snapshot, as `PropertyEntry.OriginalValue` reads today); each public member enters the concurrency detector as `PropertyEntry`'s members do.
2. `EntryPropertyValues.Validate` is K10's: the type check (P3), the key check (P1) and, on the original view, the `Added` check (P2), all before anything is written. The current view's `Write` calls the code path `PropertyEntry.CurrentValue`'s setter runs, except that a property with `Generated == ValueGeneration.OnAddOrUpdate` is validated and skipped (D15; ruling: the current view skips the property, the single-property refusal stays). The original view's `Write` and `PropertyEntry.OriginalValue`'s new setter call `StateManager.SetOriginalValue`.
3. `StateManager.SetOriginalValue`: untracked throws as `Tracked()` does; `Added` throws P2; a key property accepts only its present value (P1, built by `StateManager.KeyChanged`); otherwise the snapshot's value is replaced (converted with `ScalarBoxing.ToScalar`), and for a property generated on add or update the entity's current value is set to the same value through the tracker's setter. The entry's state is left to the next change detection.
4. XML documentation on the six public members (§3.1), including that a view is live and that `OriginalValues.SetValues(databaseValues)` makes the next save check the row as it is now.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): expose entry values and original writes"` with the five files.

### Task 14: GetDatabaseValuesAsync and ReloadAsync

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/IEntryReader.cs`, `src/Darkraise/Data/EntryReader.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs`, `src/Darkraise/Data/ChangeTracking/StateManager.cs`, `src/Darkraise/Data/DbSet.cs` (share the select-by-key read), `src/Darkraise/Data/DbContext.cs` (set the reader where the loader is set)
- Test: `tests/Darkraise.Tests/Data/Saving/ReloadTests.cs`

**Interfaces:**
- Consumes: K9, K10.
- Produces: K11.

**Items:** 5
**Depends on:** Task 13
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Tests over `BankContext` on the `ScriptedProvider`:
- `tests/Darkraise.Tests/Data/Saving/ReloadTests.cs::Database_values_are_detached` (unit, A22): for a modified account, `GetDatabaseValuesAsync` sends the select-by-key text `FindAsync` sends for the type with the entry's key as its parameter, returns values equal to the scripted row (the token `Version` and the shadow `Region` included), and leaves the entity's values, its snapshot and its state as they were; a scripted empty result returns null; fails today because the member does not exist.
- `ReloadTests::Reload_takes_the_row` (unit, A23): `ReloadAsync` on a modified account sets the entity and its snapshot to the scripted row and the state to `Unchanged`; a scripted row with another `BranchId` re-points `Branch` and moves the account between the two tracked branches' `Accounts`; a `Deleted` entry whose row is returned becomes `Unchanged`; an empty result detaches a `Modified`, an `Unchanged` and a `Deleted` entry and leaves an `Added` one `Added`; a document's reload sets its `Version` to the row's.
- `ReloadTests::Both_run_as_FindAsync_does` (unit, A22): each is refused with the concurrency detector's `InvalidOperationException` while another operation runs and while a stream holds the connection; inside a user transaction each sends on the transaction's connection (the scripted transaction's command list); with `EnableRetryOnFailure` a scripted transient failure is retried once and succeeds; a scripted server failure is wrapped as `FindAsync`'s is, the message naming the operation (`GetDatabaseValuesAsync` or `ReloadAsync`); a cancelled token throws `OperationCanceledException`; an entity the context does not track throws what `EntityEntry.Property` throws.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ReloadTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K11 (§3.7 "`GetDatabaseValuesAsync`" and "`ReloadAsync`"). `EntryReader` runs the read `DbSet.FindAsync` runs after its identity-map lookup: move that part of `FindAsync` (detector scope, `ThrowIfFailed`, the cached `StatementForm.SelectByKey` text, the rent, the retry strategy, the failure wrap with the operation's name) into one internal method both call, parameterized by the operation name, so there is one select-by-key execution path. It returns boxed values without tracking anything.
2. `EntityEntry.GetDatabaseValuesAsync` wraps the array in an `ArrayPropertyValues`, or returns null. `EntityEntry.ReloadAsync` calls `StateManager.Reload(entry, values)` for a row and, for none, the manager's existing detach unless the entry is `Added`.
3. `StateManager.Reload` writes every property's current value and snapshot value, sets the state `Unchanged` (a `Deleted` and an `Added` entry included: an `Added` entry gains a snapshot), and runs the navigation fix-up a changed foreign key runs today (`NavigationFixer`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving|FullyQualifiedName~Darkraise.Tests.Data.Guards"`.
Expected: PASS (the layer guard included: `ChangeTracking` references no root type).

- [ ] **Step 5: Commit**

`git commit -m "feat(data): read database values and reload"` with the seven files.

### Task 15: Behaviour rows: resolving a conflict

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ConflictResolution.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: K8, K9, K10, K11.
- Produces: none.

**Items:** 5
**Depends on:** Task 14, Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `ConflictResolution` (postgres-14 and postgres-18), each on its own `BankOracle`:
- `ConflictResolution.Database_values_and_reload` (A22, A23): `GetDatabaseValuesAsync` returns another context's committed change without changing the entry; it returns null once the row is deleted; inside a user transaction it reads that transaction's uncommitted update; `ReloadAsync` on a modified account restores the row's values and `Unchanged`, re-points `Branch` after another context changed `BranchId`, turns a removed entity whose row exists `Unchanged`, detaches an entity whose row is gone, and leaves an `Added` one `Added`.
- `ConflictResolution.Client_wins` (A24): after a conflict on an account and on a document, `GetDatabaseValuesAsync`, `OriginalValues.SetValues(database)` and a second save succeed and the row holds the second context's values; the same when `OriginalValues.SetValues(database)` runs before a loop that assigns every `CurrentValues[p]` from the proposed values (the document's `Version` is not moved by the loop).
- `ConflictResolution.Database_wins` (A24): `ReloadAsync` and a second save send no write (the row is unchanged and the save returns 0).
- `ConflictResolution.Merge` (A24): copying one property from the database values into `CurrentValues` before the second save keeps that property's database value and writes the others.
- `ConflictResolution.The_documented_loop` (§3.7): the catch block of spec §3.7, run over a save of two conflicting entries and one deleted row, detaches the deleted one and saves the others.

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=ConflictResolution tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. The five rows, listed in `BehaviourSuite.All`. A failing row is a defect of Tasks 12 to 14, fixed there.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): resolve conflicts against servers"` with the two files.

### Task 16: Savepoint texts from the dialect

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`, and the six call sites in `src/Darkraise/Data/SaveExecutor.cs`, `src/Darkraise/Data/RawSqlExecutor.cs`, `src/Darkraise/Data/ContextConnection.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs` (extend)

**Interfaces:**
- Consumes: none.
- Produces: K12.

**Items:** 3
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs::Savepoint_texts` (unit, A25): `CreateSavepoint("darkraise_save_1")` is `SAVEPOINT darkraise_save_1`, `RollbackToSavepoint` `ROLLBACK TO SAVEPOINT darkraise_save_1`, `ReleaseSavepoint` `RELEASE SAVEPOINT darkraise_save_1`; with `Quote("a")` the three are `SAVEPOINT "a"`, `ROLLBACK TO SAVEPOINT "a"`, `RELEASE SAVEPOINT "a"`; with `Quote("a b\"c")` the create is `SAVEPOINT "a b""c"`; `SupportsSavepoints` is true; fails today because the members do not exist.
- The existing `SavepointTests`, `ExecuteSqlTests` and `TransactionTests` (no edit): they hold the internal savepoint's texts byte for byte and catch a call site that changes one (A31).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~PostgresStatementTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K12 (D19, §3.8 "The dialect"). The six sites that write a savepoint text today take it from the dialect, passing the `darkraise_save_<n>` name unquoted as today, so every text they send is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~PostgresStatementTests|FullyQualifiedName~SavepointTests|FullyQualifiedName~ExecuteSqlTests|FullyQualifiedName~TransactionTests"`
Expected: PASS, no existing test edited.

- [ ] **Step 5: Commit**

`git commit -m "refactor(data): write savepoint texts in the dialect"` with the six files.

### Task 17: User savepoints

**Files:**
- Modify: `src/Darkraise/Data/IDbContextTransaction.cs`, `src/Darkraise/Data/ContextTransaction.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/UserSavepointTests.cs`

**Interfaces:**
- Consumes: K12.
- Produces: K13; the texts S1 to S5 of K14.

**Items:** 3
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

Tests over the `ScriptedSource` of `Saving/Fakes`, as `SavepointTests` is written, asserting every command the scripted connection received and its round trips:
- `tests/Darkraise.Tests/Data/Saving/UserSavepointTests.cs::Bookkeeping_table` (unit, A25, A28): `CreateSavepointAsync("a")` sends `SAVEPOINT "a"`; `RollbackToSavepointAsync("a")` sends `ROLLBACK TO SAVEPOINT "a"` alone and `"a"` is still held (a second rollback to it is sent); `ReleaseSavepointAsync("a")` sends `RELEASE SAVEPOINT "a"` alone, after which a rollback to or release of `"a"` throws `InvalidOperationException` with S5 and sends nothing; with `a`, `b`, `c` created, a rollback to `"a"` drops `b` and `c` (each then refused with nothing sent) and keeps `a`, and a release of `"b"` (in a fresh run) drops `b` and `c` and keeps `a`; a name never created is refused with nothing sent, and the transaction's next save and commit are sent; `SupportsSavepoints` is true; fails today because the members do not exist.
- `UserSavepointTests::Names` (unit, A25, A29): null throws `ArgumentNullException`; `""` throws S1, a name holding `\0` S2, a name of 64 UTF-8 bytes (and one of 22 three-byte characters) S3 with `63`, `darkraise_save_x` S4, each with nothing sent; a name of 63 bytes is sent; `a b"c` is sent as `SAVEPOINT "a b""c"`; with `"a"` created twice, the first rollback to `"a"` keeps both, a release drops the newer, and the next release drops the older, after which `"a"` is refused.
- `UserSavepointTests::Pending_release` (unit, A27): after an accepted save in the transaction (its release pending), `CreateSavepointAsync("a")` sends `RELEASE SAVEPOINT darkraise_save_1` and `SAVEPOINT "a"` in one round trip, in that order; a save after `CreateSavepointAsync("a")` followed by `RollbackToSavepointAsync("a")` sends the rollback alone and the next save's batch holds no `RELEASE SAVEPOINT darkraise_save_<n>` of the destroyed savepoint; the same after `ReleaseSavepointAsync("a")`.
- `UserSavepointTests::Guards` (unit, A29): each of the three calls on a committed, a rolled-back and a disposed transaction throws the `InvalidOperationException` `ThrowIfEnded` throws, while a stream holds the connection the stream-hold refusal, and while another operation runs the detector's refusal, each with nothing sent and the held names unchanged; on a transaction a save marked failed, `CreateSavepointAsync` and `ReleaseSavepointAsync` throw what `ThrowIfFailed` throws with nothing sent.
- `UserSavepointTests::Recovery` (unit, A26): after a scripted save whose savepoint batch fails with SQLSTATE 25P02 and whose clean-up rollback fails too (the transaction is marked failed), `RollbackToSavepointAsync("a")` for a held `a` is sent, and when it succeeds the mark is cleared: the next save is sent and the commit is sent; when the scripted rollback itself fails with a server error, the mark stays, `a` is still held and a second rollback to `a` is sent; `ReleaseSavepointAsync("a")` answered with SQLSTATE 25P02 on a transaction not marked failed throws the `DatabaseServerException`, and `a` is still held.
- `UserSavepointTests::Answers_not_read` (unit, A38): with `a`, `b` created, a `RollbackToSavepointAsync("a")` whose send succeeds and whose answer is a broken connection (the scripted step throws the driver's connection-lost exception after the write) drops `b`, keeps `a` and forgets a pending release; a `ReleaseSavepointAsync("a")` under the same step drops `a` and `b`; a later call naming a dropped name throws S5 with nothing sent; a rollback and a release the server answers with an error (a `DatabaseServerException`) change no bookkeeping; a `CreateSavepointAsync` that throws, by error or by a cancelled token, holds no new name.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~UserSavepointTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K13 and §3.8, table, "Names", "Unknown names", "The pending save release", "Recovery" and "Guards" (rulings: decision 17's answered-with-an-error rule; `RollbackToSavepointAsync` accepted on a failed-marked transaction, clearing the mark). Validation order: null, S1, S2, S4, S3 (the byte count of the name's UTF-8 form against the provider's `StoreTypeMapping.MaxIdentifierBytes`, 63 on PostgreSQL), then the ended check, the failed-mark check (create and release only), the detector and stream-hold guards, then the held-name check (S5) for rollback and release; every refusal precedes any I/O.
2. `CreateSavepointAsync` sends through the transaction's releasing view (so a pending save release travels in the same round trip) and pushes the name only after the server's answer was read without error.
3. `RollbackToSavepointAsync` and `ReleaseSavepointAsync` send on the transaction's own connection, not the releasing view. Bookkeeping per the table is applied when the answer is read without error, and also when the command was sent and the failure is not the server's answer (any exception that is not a `DatabaseServerException`, `OperationCanceledException` after the send included); a `DatabaseServerException` changes nothing. A failure before the send (the detector, a cancelled token checked before writing) changes nothing.
4. A successful rollback clears `FailedCause`, `FailedRollback` and `PendingRelease` (K13). `RecordAcceptedSave` and the replay rule of the retrying strategy are not touched (§3.8 "The tracker").
5. XML documentation on the four interface members states: the name is one quoted identifier; reserved prefix; a savepoint taken through these methods is ended through these methods only; the tracker is not changed (D18).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add user savepoints"` with the three files.

### Task 18: Behaviour rows: savepoints

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/UserSavepoints.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: K8, K13.
- Produces: none.

**Items:** 3
**Depends on:** Task 17, Task 14, Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `UserSavepoints` (postgres-14 and postgres-18), each on its own `BankOracle`:
- `UserSavepoints.Rollback_and_release` (A25, A28, A29): rows saved after `CreateSavepointAsync("a")` are gone after `RollbackToSavepointAsync("a")` and rows saved before it stay; a second rollback to `"a"` works; the commit keeps the rest; in a second transaction, after `ReleaseSavepointAsync("a")` the rows stay and a rollback to `"a"` throws `InvalidOperationException` while the transaction's next save and commit succeed; a name with a space and a double quote works; with `"a"` created twice a rollback reaches the newer and its release exposes the older.
- `UserSavepoints.Recovery_of_an_aborted_transaction` (A26): after a query fails on the server inside the transaction (Step 3 names it), a later query fails with SQLSTATE 25P02; `ReleaseSavepointAsync("a")` throws SQLSTATE 25P02 and `"a"` is still held; `RollbackToSavepointAsync("a")` makes the transaction usable: a save and the commit succeed and the rows from before the savepoint are kept; in a second run a `SaveChangesAsync` is attempted in the aborted transaction first and fails with 25P02, and the rollback to `"a"` is still accepted, after which a save and the commit succeed.
- `UserSavepoints.Saves_between_savepoints` (A27): a save after a savepoint followed by a rollback to it: its rows are gone, the next save in the transaction succeeds, and the entity the rolled-back save inserted is still tracked `Unchanged` with its key; an account and a document updated by the rolled-back save throw `DbUpdateConcurrencyException` on their next save with no other writer, and after `ReloadAsync` the save succeeds; `ExecuteSqlAsync` between a savepoint and a rollback to it is undone and the next command succeeds.

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=UserSavepoints tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. The three rows, listed in `BehaviourSuite.All`. The failing statement of the recovery row is a query the server refuses at execution (a division by zero in a raw `SqlQueryRaw<int>`), so the transaction is aborted by a statement outside any save savepoint. A failing row is a defect of Task 17, fixed there.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): run savepoints against servers"` with the two files.

### Task 19: Bulk setters and markers under NativeAOT

**Files:**
- Create: `src/Darkraise/Data/Query/UpdateSettersBuilder.cs`, `src/Darkraise/Data/Query/BulkMarkers.cs`
- Modify: `src/Darkraise/Data/Query/ShapeKey.cs` (the two terminals), `tests/Darkraise.Data.Testing/Query/QueryProbes.cs` (extend `Contains_trees_evaluate`)
- Test: `tests/Darkraise.Tests/Data/Query/BulkTreeTests.cs`

**Interfaces:**
- Consumes: K3.
- Produces: K15.

**Items:** 1, 6
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Query/BulkTreeTests.cs::One_marker_per_setter` (unit): a builder for `Bank.Account` given `SetProperty(a => a.Balance, a => a.Balance * rate)` then `SetProperty(a => a.Note, "x")` and applied to a source expression returns a tree whose outermost call is `BulkMarkers.SetValue<Account, string?>` over a call to `BulkMarkers.Set<Account, decimal>` over the source, each with its property lambda quoted, the first with its value lambda quoted and the second with a `ConstantExpression` of type `string` holding `"x"`; a builder with no call returns the source unchanged; `SetProperty(null!, …)` and a null value lambda throw `ArgumentNullException`; `SetProperty` returns the same builder; fails today because the types do not exist.
- `BulkTreeTests::Values_are_slots` (unit, A4): the `ShapeKey` of two such trees that differ in `rate` and in the constant `"x"` versus `"y"` are equal under `TerminalOperator.ExecuteUpdate`, the keys of trees that set different properties differ, and a key under `ExecuteUpdate` differs from the same tree's under `ToList`; fails today for the same reason.
- `tests/Darkraise.Data.Testing/Query/QueryProbes.cs::Contains_trees_evaluate` (extend; server-less check, both hosts): a builder over the check's entity type sets a value-typed property (`int`), a nullable value-typed one (`decimal?`) and a reference-typed one through both overloads, and the applied tree holds six marker calls whose methods are closed on those property types; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkTreeTests|FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K15 (§3.2 "The tree", D6). `SetProperty<TProperty>` obtains the marker's `MethodInfo` from a delegate created over the closed generic method (`new Func<IQueryable<TSource>, Expression<Func<TSource, TProperty>>, Expression<Func<TSource, TProperty>>, IQueryable<TSource>>(BulkMarkers.Set).Method`), never `MakeGenericMethod`, and builds the call with `Expression.Call`.
2. `TerminalOperator.ExecuteUpdate` and `ExecuteDelete`; the shape hasher needs no rule of its own if a lambda is structure and a constant a slot already, which the second test decides.
3. XML documentation on the public builder and both overloads, stating that the delegate runs once and that a value never reaches the SQL text.
4. Publish the data test app with NativeAOT and run the binary with no server variable. If `SetProperty<TProperty>` over a value type cannot be compiled without a warning, stop and take it through the ruling path.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then the publish and the binary.
Expected: PASS; the publish prints no warning; the binary reports 13 passed server-less rows, exit 0.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add the bulk setters builder"` with the five files.

### Task 20: Bulk SQL nodes and their text

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlTree.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs`, `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/BulkGenerationTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K16.

**Items:** 1, 6
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Tests that build the nodes by hand, as `SelectGenerationTests` builds selects:
- `tests/Darkraise.Tests/Data/Sql/BulkGenerationTests.cs::Direct_forms` (unit, A1): an `UpdateExpression` of `Accounts` alias `a` with setters `Balance = a.Balance * $rate` and `Note = $note` and predicate `a.Status = $s` generates `UPDATE "Accounts" AS "a" SET "Balance" = "a"."Balance" * $1, "Note" = $2 WHERE "a"."Status" = $3` (with the parameter casts the dialect writes for those columns) and the placeholders in that order; with no predicate the text ends after the set list; a `DeleteExpression` of `Entries` alias `e` with predicate `e.At < $1` generates `DELETE FROM "Entries" AS "e" WHERE "e"."At" < $1`, and with no predicate `DELETE FROM "Entries" AS "e"`; fails today because the nodes do not exist.
- `BulkGenerationTests::Keyed_forms` (unit, A3): an `UpdateExpression` of `Accounts` alias `u`, setter `Balance = u.Balance * s.v0`, source a select of `a.Id AS k0, b.Rate AS v0` over a left join, source alias `s`, keys `[(Id, k0)]` generates `UPDATE "Accounts" AS "u" SET "Balance" = "u"."Balance" * "s"."v0" FROM (SELECT "a"."Id" AS "k0", "b"."Rate" AS "v0" FROM "Accounts" AS "a" LEFT JOIN "Branches" AS "b" ON "a"."BranchId" = "b"."Id") AS "s" WHERE "u"."Id" = "s"."k0"`; a `DeleteExpression` of `Entries` alias `u` whose source pages (`ORDER BY "e"."At" LIMIT $1`) generates `DELETE FROM "Entries" AS "u" USING (SELECT "e"."Id" AS "k0" FROM "Entries" AS "e" ORDER BY "e"."At" LIMIT $1) AS "s" WHERE "u"."Id" = "s"."k0"`; two key pairs generate `WHERE "u"."Left" = "s"."k0" AND "u"."Right" = "s"."k1"`; a parameter in a setter and one in the source are numbered in text order (the setter's first).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkGenerationTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K16 (§3.2 "SQL tree and dialect"). The generator reuses the select writer for the source, expressions and placeholders, so a bulk text numbers its placeholders as one statement; a `SET` target is the quoted column alone (probe P4). The keyed join's two texts are overridable members the PostgreSQL dialect implements (`FROM (…) AS s WHERE` for an update, `USING (…) AS s WHERE` for a delete); the direct form is written by the base dialect.
2. A source select inside the keyed form is written as a derived table is written inside a select (no outermost read casts on its columns).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Sql"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): generate bulk update and delete"` with the four files.

### Task 21: Direct bulk translation

**Files:**
- Create: `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs`, `src/Darkraise/Data/Query/BulkResult.cs`
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (dispatch the two terminals and the markers; the terminals join `ignoreIncludes`), `src/Darkraise/Data/ContextQueryProvider.cs` (`StatementsForTest` for a bulk terminal, only if it needs a branch)
- Test: `tests/Darkraise.Tests/Data/Query/BulkGoldenTests.cs`

**Interfaces:**
- Consumes: K15, K16, K3.
- Produces: K17 (the direct form).

**Items:** 1, 6
**Depends on:** Task 19, Task 20
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

Golden tests over `BankContext.Offline()`, each building the tree with a builder (K15) and reading the text and values through `StatementsForTest(tree, TerminalOperator.ExecuteUpdate or ExecuteDelete)`:
- `tests/Darkraise.Tests/Data/Query/BulkGoldenTests.cs::Direct_update_and_delete` (unit, A1): `Accounts.Where(a => a.Status == s)` with `SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note)` writes `UPDATE "Accounts" AS "t0" SET "Balance" = "t0"."Balance" * $1, "Note" = $2 WHERE "t0"."Status" = $3` with the values `(rate, note, s)` in that order; `Entries.Where(e => e.At < cutoff)` deletes with `DELETE FROM "Entries" AS "t0" WHERE "t0"."At" < $1`; with no `Where` each text has no `WHERE`; `AsNoTracking()`, `AsSplitQuery()` and `AsSingleQuery()` on the source change neither text; fails today because the terminals do not translate.
- `BulkGoldenTests::Direct_with_subqueries` (unit, A2): a predicate `a.Entries.Any(e => e.Amount > x)` and a set value `a => a.Entries.Sum(e => e.Amount)` keep the direct form (one `UPDATE "Accounts" AS "t0" SET … WHERE EXISTS (…)` with the scalar subquery in the set list, the exact string held by the test); `SetProperty(a => EF.Property<string?>(a, "Region"), region)` sets the shadow column; an enum value is written by its storage; `SetProperty(a => a.Note, (string?)null)` sends a NULL parameter typed as the column; `SetProperty(a => a.Id, a => a.Id + 1000)` sets the key column.
- `BulkGoldenTests::Typed_as_an_equality` (unit, §3.2 "Set values"): a `DateTime` value of `Kind` `Local` for `Entry.At` throws before any text is cached the exception `e.At == value` throws for it; a value that is an expression carries no added cast.
- `BulkGoldenTests::Cache_and_shape` (unit, A4): two executions of one update shape with other values, the constant overload's included, leave `TextsPerShape()` holding one text for the shape and the second's values are the new ones; `OrderBy(a => a.Owner)` with no `Skip` or `Take` is not in the text and the form stays direct.
- `BulkGoldenTests::Include_is_ignored` (unit, A6): `Accounts.Include(a => a.Entries).Where(p)` and the same with a filtered `Include` write, under `ExecuteDelete`, the text the query without the `Include` writes.
- `BulkGoldenTests::Keyless_direct` (unit, A5): `AuditLines.Where(l => l.Level > n)` updates and deletes in the direct form.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. K17 for the direct form (§3.2 "The source", "Classification", "Set values"). The translator peels the marker calls off the tree in call order, translates the source as a query with includes ignored (D20), requires the element to be an entity mapped to a table (the refusals themselves are Task 24's; until then an unsupported shape may throw a plain `NotSupportedException`), and classifies. This task writes the direct form only: a source `Classify()` calls keyed throws `NotSupportedException` until Tasks 22 and 23.
2. Each property lambda resolves to a mapped scalar property of the element (`e => e.P` or `EF.Property<T>(e, name)`); each value is translated in the element's scope by the expression translator and typed against the target column through the code path that types the right-hand side of an equality with that column (parameter cast, enum storage, the `DateTime` kind check). A collection subquery in a predicate or a value stays correlated to the target's alias.
3. An ordering with no `Skip` or `Take` is dropped; the direct `UpdateExpression`/`DeleteExpression` takes the source's alias and predicate.
4. The result is a `TranslatedQuery` with `BulkResult.Instance` as its shaper, cached by the shape key like any text; a translation that throws caches nothing.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~GoldenTests|FullyQualifiedName~QueryCacheTests"`.
Expected: PASS, every existing golden text unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate direct bulk statements"` with the files changed.

### Task 22: Keyed set values

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs`, `src/Darkraise/Data/Query/QueryTranslator.Wrapping.cs` (only if the key and value projection needs a hook there)
- Test: `tests/Darkraise.Tests/Data/Query/BulkKeyedGoldenTests.cs`

**Interfaces:**
- Consumes: K16, K17.
- Produces: K17 (the keyed update over a joined source).

**Items:** 1, 6
**Depends on:** Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

Golden tests over `BankContext.Offline()` through `StatementsForTest`, the three set values of spec §3.11 first:
- `tests/Darkraise.Tests/Data/Query/BulkKeyedGoldenTests.cs::Set_value_reads_the_target_row` (unit, A3): `Accounts.Where(a => a.Branch.Name == n)` with `SetProperty(a => a.Balance, a => a.Balance * rate)` writes `UPDATE "Accounts" AS "u" SET "Balance" = "u"."Balance" * $1 FROM (SELECT "t0"."Id" AS "k0" FROM "Accounts" AS "t0" LEFT JOIN "Branches" AS "t1" ON "t0"."BranchId" = "t1"."Id" WHERE "t1"."Name" = $2) AS "s" WHERE "u"."Id" = "s"."k0"` (the join's exact text as the navigation golden tests write it), values `(rate, n)`; the derived table has no value column; fails today because the keyed form throws.
- `BulkKeyedGoldenTests::Set_value_reads_a_joined_table` (unit, A3): `SetProperty(a => a.Note, a => a.Branch.Name)` over `Accounts` with no filter writes `SET "Note" = "s"."v0"` and the derived table `SELECT "t0"."Id" AS "k0", "t1"."Name" AS "v0" FROM "Accounts" AS "t0" LEFT JOIN "Branches" AS "t1" ON …`, so an account with no branch gets NULL.
- `BulkKeyedGoldenTests::Set_value_reads_both` (unit, A3): `SetProperty(a => a.Balance, a => a.Balance * a.Branch.Rate)` writes `SET "Balance" = "u"."Balance" * "s"."v0"` with `"t1"."Rate" AS "v0"` in the derived table and no `"Balance"` column in it; two set values reading `a.Branch.Rate` share one `v0`, and one reading `a.Branch.Name` adds `v1`.
- `BulkKeyedGoldenTests::Collection_subquery_stays_on_the_target` (unit): in the keyed form a set value `a => a.Entries.Sum(e => e.Amount)` is a scalar subquery correlated to `"u"."Id"`, not a derived-table column.
- `BulkKeyedGoldenTests::Parameters_are_numbered_in_text_order` (unit): a parameter in the set list precedes the derived table's parameters in number, and the values are sent in that order.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkKeyedGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The keyed update over a source that joins a reference navigation (§3.2 "Classification" and "Set values in the keyed form", D8; ruling: the critic's Blocker): the source becomes a derived table that selects the target's key columns as `k0…`; the target is the entity's table under the fresh alias `u`, joined by key (K16).
2. A set value is translated with the element's own properties bound to `u`'s columns, so the server computes it from the row it locks; a collection subquery in it is correlated to `u`. A subexpression that reads a joined table is projected once into the derived table as `v<i>` (one column per distinct expression) and read as `"s"."v<i>"`.
3. If the translator cannot bind the element to `u` while its joins stay in the derived table, that is the contrary observation of spec §5's second assumption: stop and take it through the ruling path before any other keyed work.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~GoldenTests"`.
Expected: PASS, every existing golden text unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): compute keyed set values on the target"` with the files changed.

### Task 23: Keyed sources and the keyed delete

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs`
- Test: `tests/Darkraise.Tests/Data/Query/BulkKeyedGoldenTests.cs` (extend)

**Interfaces:**
- Consumes: K17.
- Produces: K17 (every keyed source of §3.2).

**Items:** 1, 6
**Depends on:** Task 22
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `BulkKeyedGoldenTests::Keyed_sources` (unit theory, A3): each source writes `UPDATE "Accounts" AS "u" SET … FROM (…) AS "s" WHERE "u"."Id" = "s"."k0"` and, as a delete, `DELETE FROM … AS "u" USING (…) AS "s" WHERE …`, the exact strings held per row: `OrderBy(a => a.Id).Skip(i).Take(n)` (the derived table keeps `ORDER BY "t0"."Id" LIMIT $n OFFSET $m`); `Distinct()`; `Concat` and `Union` of two account queries (a set source inside the derived table); `Branches.Where(…).SelectMany(b => b.Accounts)`; a composed `FromSql($"SELECT * FROM \"Accounts\"").Where(…)`; `Pairs.OrderBy(p => p.Left).Take(n)` with `WHERE "u"."Left" = "s"."k0" AND "u"."Right" = "s"."k1"`; fails today because only the joined source is keyed.
- `BulkKeyedGoldenTests::Raw_root_values_are_snapshot_values` (unit, A3): over the composed `FromSql` root of accounts, `SetProperty(a => a.Balance, a => a.Balance * rate)` writes `SET "Balance" = "s"."v0" * $1` with the root's `"Balance"` selected as `v0`; over a `Concat` one of whose operands is such a root the same holds; over `FromSql` branches followed by `SelectMany(b => b.Accounts)` the set value reads `"u"."Balance"` and the derived table has no value column.
- `BulkKeyedGoldenTests::Paging_warning_and_ordering` (unit, A4): a paged source with no total order (`Take(n)` with no `OrderBy`) carries the paging Warning on its `TranslatedQuery` as the same query does, claimed once per text; `OrderBy` with no `Skip` or `Take` before a join filter is not in the keyed text.
- `BulkKeyedGoldenTests::Keyed_cache` (unit, A4): two keyed updates of one shape and other values share one text.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkKeyedGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `Classify()` per §3.2's table: direct only for one table and a predicate with no join, derived table, raw SQL root, set operation, `Skip`/`Take` or `Distinct`, and no set value that needed a join; keyed otherwise. The keyed delete writes `DeleteExpression` with the source and key pairs.
2. The element's own columns come from a raw SQL root when the root itself, or a set operation with such an operand, supplies them (ruling: the raw SQL root rule): every element column a set value reads then travels as `v<i>` and is read from `s`; a raw root elsewhere in the source changes nothing.
3. The derived table selects only key and value columns, whatever the source projected; a source that pages keeps its ordering and paging inside the derived table and carries the paging Warning.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~GoldenTests"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): key bulk statements by subquery"` with the two files.

### Task 24: Bulk refusals

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.Bulk.cs`
- Test: `tests/Darkraise.Tests/Data/Query/BulkRefusalTests.cs`

**Interfaces:**
- Consumes: K17; the texts B1 to B6 of K14.
- Produces: none.

**Items:** 1, 6
**Depends on:** Task 23
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Tests over `BankContext.Offline()`, each through `StatementsForTest` (the translation alone, which rents no connection) and each asserting `TextsPerShape()` gained no text:
- `tests/Darkraise.Tests/Data/Query/BulkRefusalTests.cs::Non_entity_elements` (unit theory, A5): a source whose element is a scalar (`Select(a => a.Id)`), an anonymous type, a DTO, a group (`GroupBy(a => a.Status)`), a `Database.SqlQuery<T>` row type, and `AccountViews` (mapped to a view) each throw `NotSupportedException` whose message is the printed source expression, `": "` and B1; fails today because the messages are not B1's.
- `BulkRefusalTests::Keyless_needs_a_plain_filter` (unit, A5): `AuditLines.OrderBy(l => l.Level).Take(n)` throws B2 after the printed expression.
- `BulkRefusalTests::Property_lambdas` (unit theory, A5): `SetProperty(a => a.Branch, branch)`, `SetProperty(a => a.Branch.Name, "x")` and `SetProperty(a => a.Owner.Trim(), "x")` each throw `NotSupportedException` with the printed lambda and B3.
- `BulkRefusalTests::Setter_rules` (unit, A5): a builder with no `SetProperty` throws `InvalidOperationException` B4; `Balance` set twice throws B5 with `Account.Balance`; `SetProperty(d => d.Version, 1u)` on documents throws B6 with `Document.Version`.
- `BulkRefusalTests::No_message_holds_a_value` (unit): with sentinel values captured in each refused query, no message contains a sentinel.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkRefusalTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The refusals of §3.2 "Refusals" and §3.9 with K14's texts, each through `Refused(node, reason)` for a `NotSupportedException` and thrown before the text is cached; B4 to B6 are `InvalidOperationException`s that name the type and property by `DisplayName` and property name.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Bulk"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): refuse untranslatable bulk statements"` with the two files.

### Task 25: Bulk executor and the public methods

**Files:**
- Create: `src/Darkraise/Data/BulkExecutor.cs`
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs`, `src/Darkraise/Data/ContextQueryProvider.cs` (the `Bulk` accessor)
- Test: `tests/Darkraise.Tests/Data/Saving/BulkExecuteTests.cs`

**Interfaces:**
- Consumes: K15, K17, K12.
- Produces: K18.

**Items:** 1, 6
**Depends on:** Task 24, Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

Tests over `BankContext` on the `ScriptedProvider`, after `ExecuteSqlTests`' pattern:
- `tests/Darkraise.Tests/Data/Saving/BulkExecuteTests.cs::Returns_the_row_count` (unit, A1): `Accounts.Where(a => a.Status == s).ExecuteUpdateAsync(u => u.SetProperty(a => a.Note, "x"))` sends `UPDATE "Accounts" AS "t0" SET "Note" = $1 WHERE "t0"."Status" = $2` once with the values `("x", s)` and returns the scripted count 3; `ExecuteDeleteAsync` returns its count; a count of 0 returns 0; a scripted count above `int.MaxValue` returns `int.MaxValue` and logs one Warning; fails today because the methods do not exist.
- `BulkExecuteTests::Arguments` (unit, A5): a null source, a null delegate, and a query that is not of a Darkraise.Data context throw what `CountAsync` throws for them (`ArgumentNullException`, `InvalidOperationException`); an exception thrown by the delegate propagates unchanged and nothing is sent; a source that holds a set of another context instance throws the existing foreign-set `InvalidOperationException` with nothing sent and no text cached.
- `BulkExecuteTests::Outside_a_transaction` (unit, A9): with `EnableRetryOnFailure`, a scripted transient failure is retried and the second attempt's count returned; an outcome-unknown failure is not retried; a server failure throws the driver's `DatabaseServerException` with its SQLSTATE and never a `DbUpdateException`.
- `BulkExecuteTests::Inside_a_user_transaction` (unit, A7): the statement travels in one batch after `SAVEPOINT darkraise_save_1` (and after a pending release when one is pending), its release is left pending, and the accepted statement is recorded for the replay rule as `ExecuteSqlAsync`'s is (the same assertion `ExecuteSqlTests.User_transaction_savepoint` makes); a scripted failure sends `ROLLBACK TO SAVEPOINT darkraise_save_1`, throws the server's exception and leaves the transaction usable (the next save is sent).
- `BulkExecuteTests::Guards_and_logging` (unit, A9): a statement started while a stream of the context is open, or while another operation runs, throws `InvalidOperationException` naming `ExecuteUpdateAsync` or `ExecuteDeleteAsync`; a cancelled token throws `OperationCanceledException`; the SQL is logged at `Information` with no parameter value, and with the values under `EnableSensitiveDataLogging`; a paged source with no total order logs the paging Warning once across two executions (A4).
- `BulkExecuteTests::The_tracker_is_untouched` (unit, A7): after a bulk update and a bulk delete a tracked account keeps its `Balance`, its snapshot and the state `Unchanged`, and the scripted connection received no select.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BulkExecuteTests"`
Expected: FAIL (does not compile).

- [ ] **Step 3: Implement**

1. K18 (§3.3). `BulkExecutor` follows `RawSqlExecutor`'s structure rule for rule: the detector scope under the operation's name, the stream refusal, `ThrowIfFailed`, the text from the query cache (the foreign-set walk and the paging Warning as `QueryExecutor.Prepare` does them), the retrying strategy outside a transaction, the save savepoint in one batch inside one (texts from K12), the rollback to it on failure, the pending release and the replay record on success, the count clamp with its Warning, the `Information` log line and the cancellation rule. Share `RawSqlExecutor`'s savepoint and classification helpers rather than copying them where they can take the statement's text and parameter writer as arguments.
2. `ExecuteDeleteAsync` and `ExecuteUpdateAsync` in `DataQueryableExtensions` (§3.1): null checks, `ProviderOf`, the builder run once (K15), then `provider.Bulk.ExecuteAsync`. XML documentation states the tracker and foreign-key rules of §3.3 and that no concurrency token is checked or advanced (D10).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Saving|FullyQualifiedName~SurfaceTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): execute bulk updates and deletes"` with the four files.

### Task 26: Behaviour rows: bulk statements against LINQ to Objects

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/BulkStatements.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: K8, K18.
- Produces: none.

**Items:** 1, 6
**Depends on:** Task 25, Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `BulkStatements` (postgres-14 and postgres-18), each on its own `BankOracle`; "equals LINQ to Objects" means the table's rows read after the statement equal the oracle's in-memory rows with the same change applied (`SameRows`), and the returned count equals the number of rows the in-memory change touched:
- `BulkStatements.Direct_forms` (A1, A2): the update and the delete of A1, each with and without `Where`, and one that matches no row (returns 0); the collection-subquery predicate and the `Sum` set value of A2 over accounts with and without entries; a shadow property through `EF.Property`, an enum, a nullable property set to null, and a key property set to a new value on an account with no entries.
- `BulkStatements.Keyed_forms` (A3): each keyed source of `BulkKeyedGoldenTests::Keyed_sources` (`tests/Darkraise.Tests/Data/Query/BulkKeyedGoldenTests.cs`: `OrderBy(a => a.Id).Skip(i).Take(n)`, `Distinct()`, `Concat` and `Union` of two account queries, `Branches.Where(…).SelectMany(b => b.Accounts)`, a composed `FromSql` root) as an update and as a delete (on entries-free copies where a delete would be restricted), the composite-key `Pairs`, the navigation filter `a.Branch.Name == n` and the three keyed set values (`a => a.Balance * rate` under that filter, `a => a.Branch.Name`, `a => a.Balance * a.Branch.Rate`); an account with no branch does not match the branch filter, and `SetProperty(a => a.Note, a => a.Branch.Name)` sets its `Note` to NULL; a `Concat` that holds an account twice changes it once and counts it once; over a `FromSql` root whose SQL rewrites `"Balance"` (`SELECT "Id", …, "Balance" + 1000 AS "Balance" FROM "Accounts"`) the set value `a => a.Balance * rate` writes the root's value times the rate.
- `BulkStatements.Include_and_keyless` (A5, A6): `Accounts.Include(a => a.Entries).Where(…).ExecuteDeleteAsync()` on entries-free accounts, and the same with a filtered `Include`, delete the rows the query without the `Include` selects; `AuditLines.Where(…)` updates and deletes.

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=BulkStatements tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. The three rows, listed in `BehaviourSuite.All`; each statement runs in a transaction the row rolls back, or on a fresh oracle, so one statement's change never reaches the next comparison. A failing row is a defect of Tasks 19 to 25, fixed there.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): compare bulk statements with LINQ"` with the two files.

### Task 27: Behaviour rows: bulk execution, tokens and locks

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/BulkExecution.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)

**Interfaces:**
- Consumes: K8, K13, K18.
- Produces: none.

**Items:** 1, 3, 6
**Depends on:** Task 26, Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `BulkExecution` (postgres-14 and postgres-18), each on its own `BankOracle`:
- `BulkExecution.Tracker_and_transactions` (A7): after a bulk update a tracked account keeps its old `Balance`, its snapshot and `Unchanged`, and no tracked entity is detached by a bulk delete; inside a user transaction the statement sees and changes rows the transaction saved and a rollback undoes it; a delete of accounts whose entries cascade removes the entries on the server.
- `BulkExecution.Server_refusals` (A7): a unique violation (two accounts set to one unique `Owner` through an index the row creates), a NULL into `Owner`, and a delete of branches the accounts restrict throw `DatabaseServerException` with SQLSTATE 23505, 23502 and 23503 and never a `DbUpdateException`; inside a user transaction each leaves nothing of the statement applied, and the transaction's next save and commit succeed.
- `BulkExecution.Tokens` (A8): a bulk update of a document changes its `xmin`, so a context that read it before throws `DbUpdateConcurrencyException` on its next save of it; a bulk update of an account leaves `Version` unless a `SetProperty` sets it; `Where(a => a.Id == id && a.Version == v).ExecuteUpdateAsync(…)` returns 0 for a stale `v` and throws nothing.
- `BulkExecution.Between_savepoints` (A27): a bulk statement between `CreateSavepointAsync("a")` and `RollbackToSavepointAsync("a")` is undone, and the transaction's next bulk statement, save and commit succeed.
- `BulkExecution.Under_a_lock` (A35, two sessions through `BankOracle.Connection`): the second connection holds an uncommitted update adding 100 to one account's `Balance`; the keyed `Where(a => a.Branch.Name == n).ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch.Rate))` is started and the row polls `pg_stat_activity` until the statement's session shows `wait_event_type = 'Lock'` (bounded at 30 s), then the second connection commits: the row's `Balance` is `(old + 100) * rate`; the direct `SetProperty(a => a.Balance, a => a.Balance * rate)` under the same lock gives the same; the keyed statement over a `FromSql` root of accounts writes `old * rate` (the 100 is lost, the outcome §3.2 documents).

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: start the servers, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=BulkExecution tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are written and listed.

- [ ] **Step 3: Implement**

1. The five rows, listed in `BehaviourSuite.All`. `Under_a_lock` finds the statement's backend by the context connection's `pg_backend_pid()` read inside a user transaction the row holds for the statement, so the poll names one session; the poll and the bulk statement run concurrently and the row awaits both.
2. If `Under_a_lock`'s keyed result is `old * rate`, the keyed set value is computed in the derived table: a defect of Task 22, fixed there. If the raw-root result is `(old + 100) * rate`, probe P6's contrary case holds: record it and take it through the ruling path (only the README's warning changes, spec §5).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18.

- [ ] **Step 5: Commit**

`git commit -m "test(data): run bulk statements under locks"` with the two files.

### Task 28: Gate check, NativeAOT app, documentation and CI floors

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`, `tests/Darkraise.Tests/Data/Query/QueryDocumentationTests.cs`, `tests/Darkraise.Tests/Data/Saving/SavingDocumentationTests.cs`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeQueries.cs`, `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeSaving.cs`, `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `src/Darkraise/Data/README.md`, `src/Darkraise/Data/PORTING.md`, `CLAUDE.md`, `tests/Darkraise.Tests/Data/Porting/PortingGuide.cs` (the inventory rows), `tools/data/efcore-inventory.txt` (regenerated with `UpdateSettersBuilder<TSource>` if the inventory tool does not list it), `tests/Darkraise.Tests/Data/data-base-exit.acceptance.cs` (only the list that names `ConcurrencyCheckAttribute` as unsupported, if a test of it fails)
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml`, `tools/tests/test_data_aot_test_app_acceptance.py`, `tools/tests/test_data_ci_services_acceptance.py` (the pinned floors)

**Interfaces:**
- Consumes: every golden case and behaviour row of Tasks 1 to 27.
- Produces: none.

**Items:** 1, 2, 3, 4, 5, 6
**Depends on:** Task 27, Task 15
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `GateCheckTests` (extend its cases; A30): every translating golden case of `BulkGoldenTests` and `BulkKeyedGoldenTests` joins `Cases` under the family `Bulk` with its terminal (`ExecuteUpdate` or `ExecuteDelete`), and `Every_golden_family_is_enumerated` lists `Bulk`; under `Every_value_is_a_parameter` no sentinel appears in a bulk text, the literal lists are the ones the test held at `472c7c31e`, and every identifier is a quoted model name or a module alias (`u`, `s`, `k<n>` and `v<n>` join the module aliases the test knows); fails today because the family is not listed.
- `GateCheckTests::Token_values_are_parameters` (unit, gate 9): a save of a modified account and document over the scripted provider with sentinel token values sends no sentinel in a statement text; fails today because the test does not exist.
- `GateCheckTests::No_message_names_an_epic` (existing, A34): passes on arrival and fails if a message added by this plan names an epic.
- `QueryDocumentationTests` and `SavingDocumentationTests` (extend; A33): the README blocks `bulk`, `concurrency` and `savepoints` between `// README:<name>` and `// README:end` equal the bodies of `ReadmeQueries.Bulk`, `ReadmeSaving.Concurrency` and `ReadmeSaving.Savepoints`; fails today because the blocks do not exist.
- `ReadmeQueries.Bulk`, `ReadmeSaving.Concurrency`, `ReadmeSaving.Savepoints` (server rows): each README sample runs and ends in the state its comments state (a filtered update and a delete with their counts; a conflict resolved by the loop of §3.7; a savepoint, a rollback to it and a commit); fail today because they do not exist.
- `PortingGuideTests` (existing): passes with the rows §3.10 lists.
- `tools/tests/test_data_aot_test_app_acceptance.py` and `test_data_ci_services_acceptance.py`: the pinned `--minimum-expected-tests` values equal the raised floors; fail today because they pin 410.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~GateCheckTests|FullyQualifiedName~QueryDocumentationTests|FullyQualifiedName~SavingDocumentationTests|FullyQualifiedName~PortingGuideTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. The gate check's cases; the three README sample rows, listed in `BehaviourSuite.All`.
2. `src/Darkraise/Data/README.md` as §3.10 says: "Bulk updates and deletes" under Queries (the two forms, the refusals, what a keyed statement does not re-check and the raw SQL root exception from §3.2, the tracker and foreign-key rules of §3.3, a raw root returning one key twice); under Saving, "Concurrency tokens" (both kinds, the `xmin` text of §3.5, the isolation-level text with SQLSTATE 40001, compared-as-written, the conflict and the resolution loop, a token after a rolled-back save, the three outcomes Task 1's `Row_version_outcomes` recorded and that ordering and `<` on the row version are the server's error, `SELECT *, xmin` for a raw SQL root); under Transactions, "Savepoints" (§3.8's rules, recovery, the tracker and its tokens, D18, the 64-subtransaction count); the failed-save text and the entry text gain the new members.
3. `src/Darkraise/Data/PORTING.md` and the inventory rows as §3.10 says: the listed members move from unsupported to supported or different; "Behaviour that differs" gains decisions 13, 14, 15 and 17, the refusals of §3.2, the same property set twice, the two edits to EF Core's resolution snippet, `SELECT *, xmin`, the dictionary overload of `SetValues` as today's way to copy from a DTO, and §2's Out list with reasons. `CLAUDE.md`'s data module entry names the bulk statements, the tokens, `PropertyValues` and the savepoints; its count of 13 server-less rows stays.
4. NativeAOT (A32): publish the data test app (Global Constraints), start the servers, build Release under the cap and run `DARKRAISE_DATA_SERVERS="$SRV" systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-trait "Category=Database"`, then `DARKRAISE_DATA_SERVERS="$SRV" systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 "$DATA_AOT/darkraise-data-tests" --results "$DATA_AOT/data-aot.trx"`; both report the same total and skipped counts. Stop the servers; `dotnet build-server shutdown`.
5. Raise the four `--minimum-expected-tests` values and the two tests that pin them: `portable-tests.yml`'s two data steps (410) by the server rows this plan added times the PostgreSQL servers each runs on there, and `ci.yml`'s two Windows data steps (239) by the rows added for its one PostgreSQL server; the server-less floor 13 stays. Record the arithmetic in the commit body.
6. Gates of spec §3.12 are run by dforge:running-gates at the end of the plan, not here.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; `python3 -m unittest discover -s tools/tests`; the publish and both data runs of Step 3.4.
Expected: PASS; the publish prints no warning; the two data runs agree.

- [ ] **Step 5: Commit**

`git commit -m "test(data): extend the gate check to bulk"` with the test files; `git commit -m "docs(data): document bulk, tokens and savepoints"` with the three documents and the porting inventory; `git commit -m "chore(ci): raise the data test floors"` with the two workflow files and the two tools tests.
