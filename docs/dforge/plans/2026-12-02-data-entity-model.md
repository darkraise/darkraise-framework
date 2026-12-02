# Data entity model and typed accessors Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the data module's closed runtime model (conventions, annotations, `OnModelCreating`) once per context type, with typed binders, a materializer, snapshots, comparison and key accessors that box nothing per row and run under NativeAOT.

**Architecture:** Internal typed column binders (`Darkraise.Data.Metadata`) are made from `MethodInfo.CreateDelegate` in generic code over the entity type; public EF-style builders (`Metadata.Builders`) record configuration that `ModelBuilder` (`Darkraise.Data`) turns into a `RuntimeModel`, resolving store types through the provider's mapping (`Sql`, `Providers.Postgres`). `DbContext` keeps a static model table keyed by (runtime type, provider model key); server-less checks run in both hosts of the behaviour suite as rows of server `local`.

**Tech Stack:** .NET 10 (BCL only), xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`), Python 3 standard library (`tools/`).

**Spec:** docs/dforge/specs/2026-12-02-data-entity-model-design.md

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (concurrent model builds and re-entrancy, the shared source table, the pool timeout of register row 87)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the run works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-entity-model`

**Plan review:** 2026-12-02 — dforge:judge-opus — executability 12 / coherence 13 / coverage 17 / assumptions 11 (round 1)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`): `Metadata` (and `Metadata.Builders`) references only `Drivers`; `Sql` only `Drivers`; `Providers` and `Providers.Postgres` may reference `Drivers`, `Sql`, `Metadata` (and `Drivers.Postgres`); the root `Darkraise.Data` references all of them, and only `PostgresDbContextOptionsExtensions` in the root may name `Providers.Postgres` or `Drivers.Postgres` (the layer table's one exception). Nothing else outside `Providers.Postgres` names a PostgreSQL type, so the `DataDrivers=none` publish trims the provider away.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`). Every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). The public types of this epic are exactly: `DbContext`, `DbSet<TEntity>`, `DbContextOptions`, `DbContextOptions<TContext>`, `DbContextOptionsBuilder<TContext>`, `ModelBuilder`, `PostgresDbContextOptionsExtensions` (namespace `Darkraise.Data`), and `EntityTypeBuilder<TEntity>`, `PropertyBuilder<TProperty>`, `KeyBuilder`, `IndexBuilder` (`Darkraise.Data.Metadata.Builders`). Everything else is `internal`.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`. The core build stays at zero warnings (`tools/warnings.sh core` adds none).
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`): entities are created with `Activator.CreateInstance<TEntity>()`; a generic binder over a property's type is reached only through a `switch` on `ScalarKind` or on the enum's underlying type inside code generic over the entity type, or through `PropertyBuilder<TProperty>`'s own type argument. No G3 member (`PropertyInfo.GetValue`/`SetValue`, `MethodBase.Invoke`, …) outside `Darkraise.Data.SetDiscovery`; no `UnconditionalSuppressMessage` (G4) in `Darkraise.Data`. Property accessors are found by walking `Type.BaseType` from the entity type, never through `PropertyInfo.DeclaringType.GetProperty` (IL2075).
- Every type parameter that reaches entity reflection is annotated `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]` and constrained `where TEntity : class` (`Set<T>`, `DbSet<T>`, `ModelBuilder.Entity<T>`, `EntityTypeBuilder<T>`); the options' `TContext` carries `PublicProperties`.
- R5 as gate 9 reads it: no exception message, log line or `ToString` added here carries a row value, a parameter value or an enum text read from a row; mapping errors name the entity, the property, the column, its store type and the fault only (register row 12 defers values to epic 12).
- Names and behaviour follow EF Core 10.0.15; no file adapts EF Core or Npgsql code, so no origin header is added.
- No per-row path (materializing, writing parameters, snapshotting, comparing, extracting a key) boxes an R19 value or calls `PropertyInfo.GetValue`/`SetValue`.
- Server-less model checks live in `tests/Darkraise.Data.Testing/Model` and are listed in `LocalChecks.All`; a check that builds a model (anything reaching `UsePostgres`) is compiled only under `#if DATA_DRIVER_POSTGRES`; only provider-free checks are unconditional.
- Anonymous-type builder lambdas (`HasKey(o => new { o.A, o.B })`, `HasIndex(o => new { … })`) appear only in `tests/Darkraise.Tests` (JIT), except the one excepted `HasKey` case of A3 in `tests/Darkraise.Data.Testing`, inside a method carrying `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "A3: the one anonymous-type HasKey case the data test app publishes")]`.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` shut the build server down themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`, then `"$DATA_AOT/darkraise-data-tests"` with no `DARKRAISE_DATA_SERVERS` set. Any trim or AOT warning fails the publish. Before it, check `df -h /tmp`; with under 2 GB free, give `mktemp -d` a directory under the worktree's `obj/`.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"` (Debug), or after a Release build with `dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-trait "Category=Database"`.
- A behaviour test is written once in `tests/Darkraise.Data.Testing` and runs in both hosts; only `BehaviourSuiteTests` carries `Category=Database`.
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

All types below are `internal` unless the Global Constraints list them as public. `TEntity : class` throughout.

- **C1 Binders** (`Darkraise.Data.Metadata`, files `Metadata/ColumnBinder.cs`, `Metadata/ColumnBinders.cs`, `Metadata/Binders/*.cs`).
  `abstract class ColumnBinder<TEntity>` with `string EntityName`, `string PropertyName`, `ScalarKind Kind` (the kind
  written: the widened integer kind for an enum, `String` for an enum stored as text), `bool AcceptsNull`, and
  `abstract void Read(RowReader reader, int ordinal, TEntity entity)` (a NULL column sets null, or throws
  `InvalidOperationException` when the property's type cannot hold null), `abstract void Write(TEntity entity, ParameterWriter writer)`
  (`AddNull(Kind)` for null). Task 15 adds `abstract ScalarValue Snapshot(TEntity entity)` (copies a `byte[]`),
  `abstract bool Matches(TEntity entity, in ScalarValue value)` and `abstract ScalarValue ReadValue(RowReader reader, int ordinal)`.
  `readonly record struct BinderSource(string EntityName, string PropertyName, MethodInfo Getter, MethodInfo Setter, Type PropertyType, bool EnumAsString)`.
  `static class ColumnBinders`: `ColumnBinder<TEntity>? Create<TEntity>(in BinderSource source)` (every supported form except a
  nullable enum; null for a nullable enum or an unsupported type) and
  `ColumnBinder<TEntity> CreateNamed<TEntity, TProperty>(in BinderSource source)` (every form, `TProperty` being the property's type).
- **C2 Scalar types** (`Metadata/ScalarTypes.cs`). `readonly record struct ScalarType(ScalarKind Kind, bool Nullable, Type? EnumType)`;
  `static class ScalarTypes` with `bool TryClassify(Type type, out ScalarType scalar)`: R19 types and their `Nullable<T>`,
  `string` and `byte[]` (reference types report `Nullable = false`; nullability of references comes from C5), and enums
  widened as spec §3.2 says (`byte`, `sbyte`, `short` → `Int16`; `ushort`, `int` → `Int32`; `uint`, `long` → `Int64`);
  false for an enum over `ulong` and for any other type.
- **C3 Enum names** (`Metadata/EnumNames.cs`). `sealed class EnumNames`: `static EnumNames For(Type enumType)` (from
  `Enum.GetNames` and `Enum.GetValuesAsUnderlyingType`), `bool TryGetValue(string name, out long value)` (exact ordinal
  match only), `bool TryGetName(long value, [NotNullWhen(true)] out string? name)` (the ordinally smallest name of
  members sharing the value), `static bool IsFlags(Type enumType)`.
- **C4 Server-less rows** (`tests/Darkraise.Data.Testing`). `public static class LocalChecks` (`LocalChecks.cs`) with
  `public static IReadOnlyList<BehaviourTest> All`; `DatabaseServers.Local`, a `DatabaseServer` with `Id` and `Provider`
  `"local"`, empty host, user, password and database, port 0; `BehaviourRows.LocalServer = "local"`.
  `BehaviourRows.For(DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests, IReadOnlyList<BehaviourTest> local, string? filter)`
  (and the overload without `filter`, reading `DARKRAISE_DATA_TESTS`) returns one row `(local, <name>)` per local check the
  filter keeps, first and whatever the announcement says, followed by exactly the rows `For` returns today for `tests`;
  a filter is "matching no test" only when it matches no test of either list. With the announcement unset the rows are
  the kept local rows followed by today's single `NotAnnounced` skip row, and no filter-mismatch row is added (as today:
  `data-postgres-sweep.acceptance.cs:1219-1228` pins it); with servers announced, a filter matching no test of either
  list gives today's single failing row.
  `BehaviourRows.Resolve(BehaviourRow row, DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests, IReadOnlyList<BehaviourTest> local)`
  returns `(BehaviourTest Test, DatabaseServer Server)`, `DatabaseServers.Local` for server `local`. Both hosts
  (`BehaviourSuiteTests`, `SuiteHost`) build their rows and resolve them only through these two members. `SuiteHost`
  names a local row's result `<test>(local)`. `SuiteHost.RunAsync(IReadOnlyList<string> arguments, DatabaseAnnouncement announcement,
  IReadOnlyList<BehaviourTest> tests, IReadOnlyList<BehaviourTest> local, TimeSpan limit, TextWriter output, TextWriter error,
  Func<DateTimeOffset> clock, CancellationToken cancellation = default)`: `local` is new, after `tests`; its first line
  becomes `darkraise-data-tests: tests <tests.Count + local.Count>, servers <n>`; `Program` passes `LocalChecks.All`, and
  every existing caller in tests passes `[]`, so their pinned output does not change.
- **C5 Member reads** (`Metadata/PropertyScanner.cs`, `Metadata/NullabilityReader.cs`).
  `delegate NullabilityState? NullabilityReader(PropertyInfo property)` (null: nullability information unavailable);
  `static class NullabilityReaders` with `NullabilityReader Create()` (one `NullabilityInfoContext` per reader; returns
  null when the runtime refuses `NullabilityInfoContext`). `enum PropertyShape { Settable, Computed, GetOnlyAuto, NotMapped }`;
  `sealed record ScannedProperty(string Name, Type PropertyType, Type DeclaringType, MethodInfo Getter, MethodInfo? Setter, PropertyShape Shape, NullabilityState? Nullability, PropertyInfo Property)`;
  `static class PropertyScanner` with `IReadOnlyList<ScannedProperty> Scan([DynamicallyAccessedMembers(PublicProperties)] Type entityType, NullabilityReader nullability)`:
  every public instance property with a public getter, declared or inherited, no indexer; `NotMapped` for `[NotMapped]`;
  setter of any accessibility (`init` included) resolved on the declaring type by walking `Type.BaseType`, an override
  that declares one accessor taking the other from the nearest base declaration; a get-only property is `GetOnlyAuto`
  when its getter carries `[CompilerGenerated]`, else `Computed`. Order: declaration order of `Type.GetProperties`. One property per name: the most derived declaration (a property
  hidden with `new` is not mapped), so a builder's name or lambda member matched by name is matched by declaring type
  and name as spec §3.2 says.
- **C6 Configuration and builders** (`Darkraise.Data.Metadata.Builders`). Public builders as spec §3.1 lists them; each
  wraps an internal configuration: `abstract class EntityConfiguration` (`Type ClrType`, `string? Table`, `string? Schema`,
  `KeyConfiguration? Key`, `IReadOnlyList<PropertyConfiguration> Properties`, `IReadOnlyList<IndexConfiguration> Indexes`,
  `IReadOnlyList<string> SetNames`, `PropertyConfiguration GetOrAddProperty(string name)`,
  `IndexConfiguration GetOrAddIndex(IReadOnlyList<string> propertyNames)`) and `sealed class EntityConfiguration<TEntity>`;
  `sealed class PropertyConfiguration` (`string Name`, `string? Column`, `string? StoreType`, `bool? Required`,
  `int? MaxLength`, `string? DefaultValueSql`, `Type? Conversion`, `ValueGeneration? Generated`,
  `Delegate? NamedBinder` — a `Func<BinderSource, ColumnBinder<TEntity>>` over `ColumnBinders.CreateNamed<TEntity, TProperty>`,
  set by every `EntityTypeBuilder<TEntity>.Property<TProperty>` call); `sealed class KeyConfiguration`
  (`IReadOnlyList<string> PropertyNames`, `string? Name`); `sealed class IndexConfiguration`
  (`IReadOnlyList<string> PropertyNames`, `bool? Unique`, `string? Name`). `static class MemberExpressions` with
  `IReadOnlyList<string> PropertyNames(LambdaExpression lambda, bool allowComposite)`: a member access on the parameter,
  optionally under a `Convert` to `object`, or (when `allowComposite`) an anonymous type of such accesses; anything else
  throws `ArgumentException` whose message contains `lambda.ToString()`.
- **C7 Runtime model** (`Metadata/RuntimeModel.cs` and siblings). `enum ValueGeneration { Never, OnAdd, OnAddOrUpdate }`;
  `sealed class RuntimeProperty` (`string Name`, `int Index`, `Type ClrType`, `string Column`, `string StoreType`,
  `ScalarKind Kind`, `bool IsNullable`, `int? MaxLength`, `bool EnumAsString`, `ValueGeneration Generated`,
  `string? DefaultValueSql`); `sealed class RuntimeKey` (`string Name`, `IReadOnlyList<RuntimeProperty> Properties`);
  `sealed class RuntimeIndex` (`string Name`, `IReadOnlyList<RuntimeProperty> Properties`, `bool IsUnique`);
  `abstract class RuntimeEntityType` (`Type ClrType`, `string Table`, `string? Schema`,
  `IReadOnlyList<RuntimeProperty> Properties`, `RuntimeKey Key`, `IReadOnlyList<RuntimeIndex> Indexes`);
  `sealed class RuntimeEntityType<TEntity> : RuntimeEntityType` (`IReadOnlyList<ColumnBinder<TEntity>> Binders`, one per
  property at the same index, and `TEntity Create()`); `sealed class RuntimeModel` (`IReadOnlyList<RuntimeEntityType> EntityTypes`,
  `RuntimeEntityType? FindEntityType(Type clrType)`, `string ToDebugString()`). Property order: the key's properties in
  key order, then the rest ordinally by name; entity types ordinally by `ClrType.FullName`.
  `ToDebugString()` writes, with `\n` line ends and two-space indents:
  `Entity <ClrType.FullName> table [<schema>.]<table>`, then per property
  `  Property <Name> column <Column> <StoreType> <null|not null> kind <Kind>[ maxlength <n>][ enum-as-string][ generated <OnAdd|OnAddOrUpdate>][ default <sql>]`,
  then `  Key <Name> (<p1>, <p2>)`, then per index `  Index <Name> (<p1>, …)[ unique]`.
- **C8 Store types.** `abstract class StoreTypeMapping` (`Darkraise.Data.Sql`, `Sql/StoreTypeMapping.cs`) with
  `abstract string StoreType(ScalarKind kind, int? maxLength)`; `sealed class PostgresStoreTypeMapping : StoreTypeMapping`
  (`Darkraise.Data.Providers.Postgres`) with `static PostgresStoreTypeMapping Instance`, giving spec §3.3's table.
- **C9 Model build** (`Darkraise.Data`). `ModelBuilder`: public `EntityTypeBuilder<TEntity> Entity<TEntity>()` and
  `ModelBuilder Entity<TEntity>(Action<EntityTypeBuilder<TEntity>> buildAction)`; internal `ModelBuilder()`,
  `void AddSet<TEntity>(string propertyName)` (registers the type and records the set name),
  `ModelBuildFailures Failures` (the build's collector: set discovery adds to it, `Build` adds to it and throws it),
  `RuntimeModel Build(Type contextType, StoreTypeMapping mapping, NullabilityReader nullability)`.
  `sealed class ModelBuildFailures` (`ModelBuildFailures.cs`): `void Add(Type entityType, string? propertyName, string problem, string fix)`
  and `void ThrowIfAny(Type contextType)`, which throws one `InvalidOperationException` whose first line is
  `The model of <context FullName> cannot be built:` and each following line
  `- <context Name>: <entity Name>[.<property>]: <problem> Fix: <fix>`, in the order added. The build adds them per
  entity type (entity types in `FullName` order; set-discovery failures first, as discovery runs first): each
  entity's property failures in scan order, then its entity-level failures (constructor, key, base type, table).
- **C10 Options and provider.** `abstract class DatabaseProvider` (`Darkraise.Data.Providers`): `DatabaseSource Source`,
  `StoreTypeMapping Mapping`, `object ModelKey`. `sealed class PostgresProvider : DatabaseProvider`
  (`Providers.Postgres`; `ModelKey` is `typeof(PostgresProvider)`); `static class PostgresSources` with
  `PostgresSource GetOrCreate(string connectionString)` (one process-wide source per exact string, created once under
  concurrent first calls, built with `new PostgresSource(connectionString)`). Public `DbContextOptions` (no public
  constructor; internal `DatabaseProvider? Provider` and `Type ContextType`), `DbContextOptions<TContext>`,
  `DbContextOptionsBuilder<TContext>` (public constructor, `DbContextOptions<TContext> Options`, internal
  `UseProvider(DatabaseProvider provider)`), `PostgresDbContextOptionsExtensions.UsePostgres<TContext>(this DbContextOptionsBuilder<TContext> builder, string connectionString)`
  and `UsePostgres<TContext>(this DbContextOptionsBuilder<TContext> builder, PostgresSource source)`, each returning the builder.
- **C11 Context.** Public `DbContext(DbContextOptions options)`, `protected virtual void OnModelCreating(ModelBuilder modelBuilder)`,
  `DbSet<TEntity> Set<TEntity>()`, `Dispose()`, `DisposeAsync()`; internal `RuntimeModel GetModel()`. Public
  `sealed class DbSet<TEntity>` (internal constructor) with internal `RuntimeEntityType<TEntity> GetEntityType()`.
  `static class ModelTable` (`ModelTable.cs`): `RuntimeModel GetOrBuild(DbContext context, DbContextOptions options)`.
  The no-provider failure's message contains `UsePostgres`; the second-`TContext` failure names both `TContext` types;
  a set of a type outside the model throws `InvalidOperationException` naming the type, the options' `TContext`, a
  `DbSet<…>` property and `modelBuilder.Entity<…>()`.
- **C12 Set discovery.** `static class SetDiscovery` (`SetDiscovery.cs`, the one G3 allow-list entry):
  `void Discover(DbContext context, [DynamicallyAccessedMembers(PublicProperties)] Type optionsContextType, ModelBuilder modelBuilder)`;
  `DbSet<TEntity>` implements internal `interface ISetRegistration { void Register(ModelBuilder modelBuilder, string propertyName); }`.
- **C13 Materializer** (`Metadata/EntityMaterializer.cs`). `sealed class EntityMaterializer<TEntity>`:
  `static EntityMaterializer<TEntity> For(RuntimeEntityType<TEntity> entityType, RowReader reader)` (one `GetOrdinal`
  per property, once per result), `TEntity Materialize(RowReader reader)`, and (Task 15)
  `ScalarValue ReadKey(RowReader reader)` and `CompositeKey ReadCompositeKey(RowReader reader)`. A mapping failure's
  message is `<Entity>.<Property> (column <column>, <store type>): <fault>`.
- **C14 Values** (`Metadata/ScalarValue.cs`, `Metadata/CompositeKey.cs`). `readonly struct ScalarValue : IEquatable<ScalarValue>`:
  `ScalarKind Kind`, `bool IsNull`, `static ScalarValue Null(ScalarKind kind)`, one `static ScalarValue From(<T> value)` per
  R19 type (a null `string` or `byte[]` gives `Null`), one `As<Kind>()` per kind (`AsBoolean()` … `AsTimeSpan()`, throwing
  `InvalidOperationException` on another kind or null), `==`, `!=`. `readonly struct CompositeKey : IEquatable<CompositeKey>`
  over a `ScalarValue[]` (`int Count`, indexer).
- **C15 Snapshots and keys** (on `RuntimeEntityType<TEntity>`). `ScalarValue[] Snapshot(TEntity entity)`,
  `int ChangeWords` (`(Properties.Count + 63) / 64`), `void Compare(TEntity entity, ScalarValue[] snapshot, Span<ulong> changed)`
  (clears `changed`, then sets bit `i % 64` of word `i / 64` for each property `i` that differs), `bool HasCompositeKey`,
  `ScalarValue GetKey(TEntity entity)`, `CompositeKey GetCompositeKey(TEntity entity)`.
- **C16 Test doubles** (`tests/Darkraise.Data.Testing/Model`, public). `sealed class TestRowReader : RowReader`
  (`TestRowReader(string[] names, object?[][] rows)`; `null` is NULL; a getter of the wrong type throws
  `InvalidCastException`, `GetOrdinal` of a missing name `IndexOutOfRangeException`; `Rewind()` replays the rows;
  `ThrowOn(int ordinal, Exception exception)` makes every getter of that column throw that exception; `int OrdinalLookups`
  counts `GetOrdinal` calls; it allocates nothing per row); `sealed class RecordingParameterWriter : ParameterWriter` (`IReadOnlyList<(ScalarKind Kind, object? Value)> Written`,
  `null` for `AddNull`); `sealed class CountingParameterWriter : ParameterWriter` (`int Count`, allocates nothing).
- **C17 Server-less count.** `N` is `LocalChecks.All.Count` in the default build after Task 19; Task 19 writes it into
  `CLAUDE.md`, Task 20 into the workflows.

## Assumptions (evidence)

- The spec's §3.9 "first task" list is carried by Tasks 1 and 2, both before any model-building code: Rule S
  (`files + spec + coupling >= 6`) forbids one task holding the binders, the member reads and the server-less row
  plumbing. Task 1 verifies the riskiest assumption's core (every binder form, the named nullable enum and enum as
  text above all, the `[Flags]` read, and the anonymous-type IL2026) under NativeAOT; Task 2 verifies the
  `[CompilerGenerated]` read, the base-class accessor walk and the nullability read the same way.
- The NativeAOT mechanisms behave as under the JIT in an application (scratch probes 2026-12-02, .NET SDK 10.0.404,
  linux-x64, spec §Riskiest assumption); unverified inside `Darkraise.dll` — Task 1 and Task 2 verify it.
- An assembly granted `InternalsVisibleTo` can subclass a type whose constructor is `private protected`: a two-project
  scratch build succeeded with 0 warnings (2026-12-02), so `TestRowReader` and the parameter writers of C16 can live
  in `Darkraise.Data.Testing` (`src/Darkraise/Darkraise.csproj:24` grants it).
- `RowReader.GetOrdinal` throws `IndexOutOfRangeException` for a missing name (`src/Darkraise/Data/Drivers/RowReader.cs:44-46`);
  `PostgresSource` has a `PostgresSource(string connectionString)` constructor (`Drivers/Postgres/PostgresSource.cs:61`).
- Both hosts get their rows only from `BehaviourRows.For` (`tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs:9-11`,
  `tests/Darkraise.Data.AotTests/SuiteHost.cs:68`), so C4 changes both at once; `tools/ci-summary.py --same-counts`
  compares total and skipped counts, which equal local rows leave equal.
- The pool's data minimums are `--minimum-expected-tests 40` (`.github/workflows/portable-tests.yml:228,240`) and
  `tools/tests/test_workflows.py:788,898` pins them; the Windows step `Data test app (no server)` passes no minimum
  (`.github/workflows/ci.yml:106-110`) and `test_workflows.py:943-965` reads it.
- `tools/data/map_check.py` matches only `Darkraise_Data_Drivers_Postgres_\w+` with control `PostgresSource`
  (`tools/data/map_check.py:20-21`); its tests are `tools/tests/test_map_check.py`.
- The full suite last passed in 595 s (`.dforge/suites.tsv`, the integration command at f201da4f), over the 300 s of
  task-check rule 2, and no gate has `Tier: task`, so the Task check line is rule 4.
- `PostgresSource(string)` parses and validates the string without connecting, and `Username` is required
  (`PostgresSourceOptions.cs:116-121,181-183`), so the server-less checks use `Host=localhost;Username=none;Database=none`.
- `DatabaseServerException`'s constructor is internal (`DatabaseServerException.cs:12`); `Darkraise.Tests` and
  `Darkraise.Data.Testing` see core's internals (`src/Darkraise/Darkraise.csproj:20,24`).
- A21's prose clauses (mapping rules, store-type table, startup failures, IL2026, `[CompilerGenerated]`,
  `NullabilityInfoContextSupport`, the deadlock, the G3 entry) are checked by the final review against the spec's
  list, not by a keyword test: no script reads that prose; the sample is gate 8's test (plan review round 1).
- Plan review round 1 scored executability 12, coherence 13 and assumptions 11 (borderline 9-13): every Important
  finding was fixed in place, and the route's rule runs no second round (no Critical finding, no score of 8 or below).
- /tmp had 3.8 GB free of 8 GB on 2026-12-02 (`df -h /tmp`); see Global Constraints.

## Task index

1. Column binders and server-less rows under NativeAOT
2. Member reads under NativeAOT
3. Register row 87: Idle_rule_cases in Debug
4. Configuration builders
5. Runtime model and its debug string
6. Store-type mapping
7. Building the model from conventions, annotations and fluent calls
8. Startup failures
9. Options and the PostgreSQL provider
10. Context, sets and the model table
11. Set discovery
12. Concurrent and re-entrant model builds
13. Materializer
14. Scalar values and composite keys
15. Snapshots, comparison and keys
16. Allocation budget
17. Server-less model checks
18. Server behaviour tests for the model
19. README Model section and CLAUDE.md
20. One-provider proof and CI counts

---

### Task 1: Column binders and server-less rows under NativeAOT

**Files:**
- Create: `src/Darkraise/Data/Metadata/ColumnBinder.cs`
- Create: `src/Darkraise/Data/Metadata/ColumnBinders.cs`
- Create: `src/Darkraise/Data/Metadata/ScalarTypes.cs`
- Create: `src/Darkraise/Data/Metadata/EnumNames.cs`
- Create: `src/Darkraise/Data/Metadata/Binders/*.cs` (one sealed generic class per form: value kind, nullable value kind, reference kind for `string` and `byte[]`, enum per underlying width, named nullable enum, enum as text, named nullable enum as text)
- Create: `tests/Darkraise.Data.Testing/LocalChecks.cs`
- Create: `tests/Darkraise.Data.Testing/Model/TestRowReader.cs`
- Create: `tests/Darkraise.Data.Testing/Model/RecordingParameterWriter.cs`
- Create: `tests/Darkraise.Data.Testing/Model/CountingParameterWriter.cs`
- Create: `tests/Darkraise.Data.Testing/Model/BinderChecks.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourRows.cs`
- Modify: `tests/Darkraise.Data.Testing/DatabaseServers.cs`
- Modify: `tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs`
- Modify: `tests/Darkraise.Data.AotTests/SuiteHost.cs`
- Modify: `tests/Darkraise.Data.AotTests/Program.cs`
- Modify: `tests/Darkraise.Tests/Data/Aot/data-aot-test-app.acceptance.cs` (its `SuiteHost.RunAsync` calls pass `[]` as `local`; expected lines unchanged)
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs`
- Test: `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs`

**Interfaces:**
- Consumes: `RowReader`, `ParameterWriter`, `ScalarKind` (driver contract).
- Produces: C1 (without the Task 15 members), C2, C3, C4, C16.

**Items:** 1, 3, 9
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Local_checks_run_whatever_the_announcement` (unit): given two local checks `a`, `b` and the announcement unset, asserts `For` returns rows `(local, a)`, `(local, b)`, `(-, -, skip NotAnnounced)` in that order; with one announced postgres server and one server test, rows `(local, a)`, `(local, b)`, `(postgres-14, t)`; fails today because `For` takes no local list.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Filter_reaches_local_checks` (unit): given filter `b`, asserts only `(local, b)` plus the announcement's own rows; given filter `zzz` matching neither list and one announced postgres server, asserts the single failing row `DARKRAISE_DATA_TESTS matches no behaviour test`; given filter `zzz` and no announcement, asserts the single `NotAnnounced` skip row and no failing row; fails today for the same reason.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Resolve_gives_the_local_server` (unit): asserts `Resolve` of `(local, a)` returns check `a` and `DatabaseServers.Local` (`Id` `"local"`, `Provider` `"local"`, port 0); fails today because `Resolve` is not defined.
- `tests/Darkraise.Tests/Data/Aot/SuiteHostTests.cs::Local_rows_run_with_no_server` (unit): given one passing local check and no announcement, asserts the output's lines include `pass a(local)` and end with `result: 1 passed, 0 failed, 2 skipped`; fails today because the host runs no local row.
- `tests/Darkraise.Data.Testing/Model/BinderChecks.cs::Every_form_round_trips` (integration; a server-less check in `LocalChecks.All`): for an entity holding each R19 kind plain and `Nullable<T>`, `string`, `byte[]`, an enum over each of `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long` plain and named nullable, an enum as text and a named nullable enum as text, with properties set through public, `private`, `protected` and `init` setters: each binder made by `ColumnBinders` writes the value to a `RecordingParameterWriter` with the kind C1 names (an enum as its widened kind, as text as `String`), a null as `AddNull(kind)` recorded as `(kind, null)`, and reads the same value and null back from a `TestRowReader` into a fresh entity; asserts `Create` returns null for each nullable enum and `CreateNamed` succeeds; fails today because no binder exists.
- `tests/Darkraise.Data.Testing/Model/BinderChecks.cs::Narrowing_enum_reads_throw_without_the_value` (integration; a server-less check): for a `byte`, `sbyte`, `ushort` and `uint` enum, a column holding `300`, `-200`, `70000` and `5000000000` throws `InvalidOperationException` whose message contains the entity name and the property name and not the number's text.
- `tests/Darkraise.Data.Testing/Model/BinderChecks.cs::Enum_text_is_exact` (integration; a server-less check): for an enum with members `A = 1`, `Alias = 1`, `B = 2`: reading `"A"` and `"Alias"` gives 1, `"B"` gives 2; reading `"5"`, `"A, B"`, `"a"` and `"C"` throws `InvalidOperationException` naming the entity and the property, the message not containing the text; writing value 1 records `"A"`; writing `(E)7` throws without `7` in the message and records nothing; `EnumNames.IsFlags` is true for a `[Flags]` enum and false for this one.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourRowsTests|FullyQualifiedName~SuiteHostTests"`
Expected: FAIL (build errors: `BehaviourRows.For` has no local overload, `Resolve`, `DatabaseServers.Local` and `LocalChecks` do not exist)

- [ ] **Step 3: Implement**

1. C2 `ScalarTypes.TryClassify` and C3 `EnumNames` as Contracts state; `EnumNames.For` stores names and values as `long` from `Enum.GetValuesAsUnderlyingType(Type)` (converted per underlying type through a `switch` on `Type.GetEnumUnderlyingType()`).
2. C1 binders: each binder holds `Func<TEntity, TProperty>` and `Action<TEntity, TProperty>` made with `MethodInfo.CreateDelegate<…>()`. `Create<TEntity>` switches on `ScalarKind` (and, for an enum, on the underlying type) to closed generic binder types; a plain enum binds its getter and setter as the underlying integer type's delegates. `CreateNamed<TEntity, TProperty>` handles a nullable enum by converting between `TProperty` and `Nullable<underlying>` with `Unsafe.As` over the enum's own width, never the widened kind's. A narrowing read (`byte`/`sbyte` enum from `Int16`, `ushort` from `Int32`, `uint` from `Int64`) checks the underlying range and throws `InvalidOperationException` (`<Entity>.<Property>: the column holds a value outside the range of <enum>'s underlying type <type>.`). Enum-as-text binders use `EnumNames`; an unknown text or a value with no name throws `InvalidOperationException` naming entity and property only.
3. C4: `LocalChecks.All` lists the three `BinderChecks` methods (each `Task (DatabaseServer, CancellationToken)`); `BehaviourRows.For`/`Resolve` and `DatabaseServers.Local` as C4 says; `BehaviourSuiteTests.Rows()`/`Runs` and `SuiteHost` take rows from `For(…, BehaviourSuite.All, LocalChecks.All)` and resolve through `Resolve`. Update `SuiteHostTests`, `DataAotProjectTests` and `BehaviourRowsTests` expectations that counted only server rows to include the local rows.
4. C16 test doubles as Contracts state.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Behaviour|FullyQualifiedName~Darkraise.Tests.Data.Aot|FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~DataPostgresSweep"`
Expected: PASS, the three `BinderChecks` rows passing on server `local` with no server announced.

- [ ] **Step 5: Verify under NativeAOT and confirm the anonymous-type IL2026**

1. Publish the data test app as Global Constraints say and run it with no server announced. Expected: the publish prints no `warning`, and the run ends `result: 3 passed, 0 failed, 2 skipped`.
2. Add, temporarily, to `tests/Darkraise.Data.Testing/Model/BinderChecks.cs` a static method assigning `Expression<Func<Probe, object?>> key = o => new { o.A, o.B };` (a local class `Probe` with two `int` properties), reached from `LocalChecks.All`, publish again, and record in the ledger whether the publish reports `IL2026` at that method. Remove the method. If no IL2026 is reported, record it and raise it to the ruling seat as a spec deviation (A3's excepted case and the README sentence of A21 assume the warning).
3. If any binder form fails under NativeAOT, record it; a failing named nullable enum binder takes architecture §3.4's fallback, raised to the ruling seat before Task 2.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Data.Testing tests/Darkraise.Data.AotTests/SuiteHost.cs tests/Darkraise.Tests/Data/Behaviour tests/Darkraise.Tests/Data/Aot
git add src/Darkraise/Data/Metadata tests/Darkraise.Data.Testing tests/Darkraise.Data.AotTests tests/Darkraise.Tests/Data
git commit -m "feat(data): add typed column binders"
```

### Task 2: Member reads under NativeAOT

**Files:**
- Create: `src/Darkraise/Data/Metadata/PropertyScanner.cs`
- Create: `src/Darkraise/Data/Metadata/NullabilityReader.cs`
- Create: `tests/Darkraise.Data.Testing/Model/ScannerEntities.cs` (public test entities shared by the JIT tests and the check)
- Create: `tests/Darkraise.Data.Testing/Model/ScannerChecks.cs`
- Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs`
- Test: `tests/Darkraise.Tests/Data/Model/PropertyScannerTests.cs`

**Interfaces:**
- Consumes: none from earlier tasks.
- Produces: C5.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/PropertyScannerTests.cs::Shapes_follow_the_getter_and_setter` (unit): given an entity with `{ get; set; }`, `{ get; private set; }`, `{ get; protected set; }`, `{ get; init; }`, `{ get; }` (auto), `=> 1` (computed), a set-only property, a property with a non-public getter, an indexer and a `[NotMapped]` property, asserts the shapes `Settable` ×4, `GetOnlyAuto`, `Computed`, `NotMapped` and that the set-only, non-public-getter and indexer properties are absent; fails today because `PropertyScanner` is not defined.
- `tests/Darkraise.Tests/Data/Model/PropertyScannerTests.cs::Base_class_private_setters_are_found` (unit): given `class Derived : KeyedBase<int>` where `KeyedBase<TKey>` declares `TKey Id { get; private set; }` and `string Code { get; private set; }`, asserts both are `Settable` with a non-null `Setter` and `DeclaringType` `KeyedBase<int>`; and given `class Over : Base` where `Base` declares `virtual string Name { get; set; }` and `Over` overrides only `get`, asserts `Name` is `Settable` with the base setter; fails today for the same reason.
- `tests/Darkraise.Tests/Data/Model/PropertyScannerTests.cs::Nullability_follows_annotations` (unit): asserts `string` is `NotNull`, `string?` is `Nullable`, a `string` in a `#nullable disable` region is `Unknown`, and a reader returning null gives `Nullability` null; fails today for the same reason.
- `tests/Darkraise.Data.Testing/Model/ScannerChecks.cs::Member_reads_match_the_jit` (integration; a server-less check in `LocalChecks.All`): the entities of `ScannerEntities.cs` (the ones the JIT tests above use) scanned in the data test app give the same names, shapes, declaring types, setter presence and nullability states the JIT tests assert.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PropertyScannerTests"`
Expected: FAIL (build error: `PropertyScanner` does not exist)

- [ ] **Step 3: Implement**

1. `NullabilityReaders.Create()` as C5 says; it catches the `InvalidOperationException` (or `NotSupportedException`) the runtime throws when `NullabilityInfoContextSupport` is off and returns null.
2. `PropertyScanner.Scan` as C5 says: `GetProperties(BindingFlags.Public | BindingFlags.Instance)` on the entity type, then, for each, the walk up `Type.BaseType` to the type whose `DeclaredOnly` properties hold that name for the setter (and for the getter when an override declares only one accessor); `[CompilerGenerated]` read with `getter.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~PropertyScannerTests|FullyQualifiedName~BehaviourSuiteTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Verify under NativeAOT**

Publish the data test app as Global Constraints say and run it with no server. Expected: no `warning` in the publish, and `result: 4 passed, 0 failed, 2 skipped`.

- [ ] **Step 6: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): read entity members for mapping"
```

### Task 3: Register row 87: Idle_rule_cases in Debug

**Files:**
- Modify: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Pooling.cs` (when the cause is in the test; otherwise the one file under `src/Darkraise/Data/Drivers/Pooling/` or `src/Darkraise/Data/Drivers/Postgres/` the root cause names, with a pinning test in `tests/Darkraise.Tests/Data/Drivers`)

**Interfaces:**
- Consumes: the PostgreSQL driver and its pool.
- Produces: none.

**Items:** 11
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, test-quality

- [ ] **Step 1: No new test, because the existing behaviour row `Pooling.Idle_rule_cases` fails on postgres-14 and postgres-18 in Debug today and is this task's check, with its assertions unchanged**

- [ ] **Step 2: Reproduce it**

Start the containers, then run `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Idle_rule_cases systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"` (Debug).
Expected: FAIL, `Idle_rule_cases on postgres-14 did not finish within 60 s` (and on postgres-18). Then run the same in Release (`-c Release`) and expect PASS.

- [ ] **Step 3: Find the root cause (dforge:systematic-debugging)**

1. Time each numbered case of `Idle_rule_cases` in Debug (a `Stopwatch` line per case written to the test output, removed before the commit) and find which case takes the time.
2. Read that case's waits (command timeouts, `pg_sleep` lengths, the `BeforeCancelSend` hold, pool waits) against what Debug changes (no inlining, slower codecs, a JIT that never tiers up within the run).
3. Decide by the cause: a fixed wait in the test that sums past 60 s only because Debug is slower → shorten the test's own waits or server sleeps while every `Check` stays as it is; a driver or pool path that waits longer than its documented timeout in Debug → fix the driver so the documented bound holds, with a unit test in `tests/Darkraise.Tests/Data/Drivers` pinning the bound; a cause outside the test and the driver (the host, the runner) → change nothing and record the evidence.

- [ ] **Step 4: Run the row**

Run the command of Step 2 again in Debug.
Expected: PASS on postgres-14 and postgres-18 within 60 s; or, for a cause outside the test and the driver, the recorded evidence instead. Stop the containers.

- [ ] **Step 5: Commit**

```bash
csharpier format <changed files>
git add <changed files>
git commit -m "fix(data): finish Idle_rule_cases within bound in Debug"
```

When nothing changed, write no commit: the evidence goes into the ledger, and the finish writes it into register row 11's note.

### Task 4: Configuration builders

**Files:**
- Create: `src/Darkraise/Data/Metadata/Builders/EntityTypeBuilder.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/PropertyBuilder.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/KeyBuilder.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/IndexBuilder.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/EntityConfiguration.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/PropertyConfiguration.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/KeyConfiguration.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/IndexConfiguration.cs`
- Create: `src/Darkraise/Data/Metadata/Builders/MemberExpressions.cs`
- Create: `src/Darkraise/Data/Metadata/ValueGeneration.cs`
- Test: `tests/Darkraise.Tests/Data/Model/BuilderTests.cs`

**Interfaces:**
- Consumes: C1 (`ColumnBinders.CreateNamed` for `NamedBinder`).
- Produces: C6, `ValueGeneration` of C7.

**Items:** 2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/BuilderTests.cs::Each_fluent_call_is_recorded` (unit): on an `EntityTypeBuilder<Order>` over a fresh `EntityConfiguration<Order>`, `ToTable("orders", "sales")`, `HasKey(nameof(Order.CustomerId), nameof(Order.Number)).HasName("pk_orders")`, `Property(o => o.Note).HasColumnName("note").HasColumnType("varchar(200)").IsRequired(false).HasMaxLength(200).HasDefaultValueSql("''")`, `Property(o => o.Status).HasConversion<string>()`, `Property(o => o.Id).ValueGeneratedNever()`, `HasIndex(o => o.Placed).IsUnique().HasDatabaseName("ix_placed")`, `HasIndex("Note")` asserts each facet in the configuration (`Table "orders"`, `Schema "sales"`, key names `[CustomerId, Number]` and name `pk_orders`, `Column "note"`, `StoreType "varchar(200)"`, `Required false`, `MaxLength 200`, `DefaultValueSql "''"`, `Conversion typeof(string)`, `Generated Never`, two indexes with names and uniqueness as given) and that every builder call returned its own builder; fails today because the builders are not defined.
- `tests/Darkraise.Tests/Data/Model/BuilderTests.cs::Repeated_calls_change_one_facet` (unit): `Property(o => o.Note).HasMaxLength(10)` then `Property(o => o.Note).HasColumnName("n")` gives one `PropertyConfiguration` with both facets; `HasKey("A")` then `HasKey("B")` leaves key `[B]`; `HasIndex("A").IsUnique()` then `HasIndex("A").HasDatabaseName("x")` gives one index, unique and named `x`; fails today for the same reason.
- `tests/Darkraise.Tests/Data/Model/BuilderTests.cs::Lambdas_must_be_member_accesses` (unit): `HasKey(o => o.Id)` over an `int Id` (a `Convert` to `object`) and `HasKey("Id")` give the same key `[Id]`; `HasKey(o => new { o.CustomerId, o.Number })` gives `[CustomerId, Number]`; `Property(o => o.Note.Length)`, `Property(o => "x")`, `HasKey(o => o.Id + 1)` and `HasIndex(o => new { Twice = o.Id * 2 })` each throw `ArgumentException` whose message contains the lambda's `ToString()`; fails today for the same reason.
- `tests/Darkraise.Tests/Data/Model/BuilderTests.cs::Property_records_a_named_binder` (unit): `Property(o => o.Review)` for a `Rating?` enum property sets `NamedBinder` to a `Func<BinderSource, ColumnBinder<Order>>` whose binder round-trips `Rating.Good` and null through a `TestRowReader` and a `RecordingParameterWriter`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BuilderTests"`
Expected: FAIL (build errors: the builder types do not exist)

- [ ] **Step 3: Implement**

1. C6 configuration types and `MemberExpressions.PropertyNames`.
2. Public builders with XML docs, `[Experimental("DRDATA001")]`, the members spec §3.1 lists, each returning `this`; `EntityTypeBuilder<TEntity>` has an internal constructor over `EntityConfiguration<TEntity>`; `HasKey`/`HasIndex` lambda overloads take `Expression<Func<TEntity, object?>>`; `Property<TProperty>(Expression<Func<TEntity, TProperty>>)` records the name and `NamedBinder`. Validation of names against mapped properties is Task 8's (at build).

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BuilderTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): add EF-style configuration builders"
```

### Task 5: Runtime model and its debug string

**Files:**
- Create: `src/Darkraise/Data/Metadata/RuntimeModel.cs`
- Create: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs`
- Create: `src/Darkraise/Data/Metadata/RuntimeProperty.cs`
- Create: `src/Darkraise/Data/Metadata/RuntimeKey.cs`
- Create: `src/Darkraise/Data/Metadata/RuntimeIndex.cs`
- Test: `tests/Darkraise.Tests/Data/Model/RuntimeModelTests.cs`

**Interfaces:**
- Consumes: C1, `ValueGeneration`.
- Produces: C7.

**Items:** 1
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/RuntimeModelTests.cs::Debug_string_lists_every_facet` (unit): a hand-built `RuntimeModel` of two entity types (`Customer` table `customers`, key `Id` generated on add; `Order` table `sales.orders`, composite key `PK_orders (CustomerId, Number)`, a `Status` property stored as text with `maxlength 16`, a `CreatedAt` with `default now()`, a unique index `IX_orders_Placed (Placed)`) gives exactly the text C7 specifies, entity types in `FullName` order; fails today because `RuntimeModel` is not defined.
- `tests/Darkraise.Tests/Data/Model/RuntimeModelTests.cs::Find_and_create` (unit): `FindEntityType(typeof(Order))` returns the `Order` type and `FindEntityType(typeof(string))` null; `RuntimeEntityType<Order>.Create()` returns a new `Order` each call; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RuntimeModelTests"`
Expected: FAIL (build error: `RuntimeModel` does not exist)

- [ ] **Step 3: Implement**

C7 types with internal constructors taking every member; `RuntimeModel` sorts entity types ordinally by `FullName`; `Create()` uses `Activator.CreateInstance<TEntity>()`; `ToDebugString()` writes C7's format with invariant formatting.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RuntimeModelTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): add the runtime model"
```

### Task 6: Store-type mapping

**Files:**
- Create: `src/Darkraise/Data/Sql/StoreTypeMapping.cs`
- Create: `src/Darkraise/Data/Providers/Postgres/PostgresStoreTypeMapping.cs`
- Test: `tests/Darkraise.Tests/Data/Model/StoreTypeTests.cs`

**Interfaces:**
- Consumes: `ScalarKind`.
- Produces: C8.

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/StoreTypeTests.cs::Postgres_defaults` (unit; a row per kind): `PostgresStoreTypeMapping.Instance.StoreType(kind, null)` gives `boolean`, `smallint`, `integer`, `bigint`, `real`, `double precision`, `numeric`, `text`, `bytea`, `uuid`, `date`, `time without time zone`, `timestamp with time zone` (DateTime and DateTimeOffset), `interval` for Boolean … TimeSpan; `StoreType(ScalarKind.String, 16)` gives `character varying(16)`; `StoreType(ScalarKind.Bytes, 16)` gives `bytea`; fails today because the mapping is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~StoreTypeTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

C8: the abstract mapping in `Darkraise.Data.Sql`; the PostgreSQL table of spec §3.3 in `Darkraise.Data.Providers.Postgres`, an unknown kind throwing `ArgumentOutOfRangeException`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~StoreTypeTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS (the layer guard accepts `Sql` → `Drivers` and `Providers.Postgres` → `Sql`)

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Sql src/Darkraise/Data/Providers tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Sql src/Darkraise/Data/Providers tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): map scalar kinds to PostgreSQL types"
```

### Task 7: Building the model from conventions, annotations and fluent calls

**Files:**
- Create: `src/Darkraise/Data/ModelBuilder.cs`
- Create: `src/Darkraise/Data/ModelConventions.cs`
- Create: `src/Darkraise/Data/ModelBuildFailures.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs`

**Interfaces:**
- Consumes: C1, C2, C5, C6, C7, C8.
- Produces: C9.

**Items:** 1, 2
**Depends on:** Task 2, Task 5, Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Each test builds with `new ModelBuilder()`, `Entity<T>()`/`AddSet<T>(name)` calls, then `Build(typeof(TestContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create())`, and asserts on `ToDebugString()` lines or `RuntimeProperty` facets.

- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Conventions` (unit; A8): table from the set name (`AddSet<Customer>("Customers")` → `Customers`), the type name for an `Entity<T>()`-only type and for a type added by two set names; column = property name; key `Id`, or `CustomerId` when there is no `Id`, `ID`/`customerid` matched ignoring case, `Id` winning when both exist; `int?`/`string?` nullable, `int`/`string` not null, an oblivious `string` nullable, a `string` key column not null even when annotated `string?`; a single `short`, `int`, `long` or `Guid` key `generated OnAdd`, a composite or `string` key not generated; fails today because `ModelBuilder.Build` is not defined.
- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Annotations` (unit; A10): `[Table("t", Schema = "s")]`, `[Column("c", TypeName = "varchar(9)")]`, `[Key]`, `[Required]` on a `string?`, `[MaxLength(5)]` on `string` (→ `character varying(5)`), on `byte[]` and on an enum stored as text, `[NotMapped]`, `[DatabaseGenerated(None)]`, `(Identity)` → `OnAdd`, `(Computed)` → `OnAddOrUpdate` each appear as facets.
- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Fluent_beats_annotation_beats_convention` (unit; A10, A11): for each facet (table, schema, column, store type, required, max length, key, generation) a property configured by convention, by annotation and fluently takes the fluent value, and one with annotation and convention the annotation's; a repeated `Property(...)` call changes only its facet in the built model; `KeyBuilder.HasName("pk_x")` names the key, default `PK_<table>`; an index defaults to `IX_<table>_<column>_<column>`.
- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Store_types` (unit; A12): each kind's default store type, `character varying(n)` for a string with a length, `smallint`/`integer`/`bigint` for enums by widened kind, `text` for an enum as text and `character varying(16)` with `HasMaxLength(16)`, and `HasColumnType("varchar(200)")` kept verbatim.
- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Binders_follow_the_model` (unit): the built `RuntimeEntityType<Order>.Binders[i]` has `PropertyName == Properties[i].Name` for every `i`; a base class's `private set` property configured fluently and by annotation, and an override declaring only `get` over a base `{ get; set; }`, are mapped and writable through their binders.
- `tests/Darkraise.Tests/Data/Model/ModelBuildTests.cs::Builds_are_stable` (unit; A26): two `ModelBuilder`s given the same configuration build models whose `ToDebugString()` texts are equal.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelBuildTests"`
Expected: FAIL (build error: `ModelBuilder` does not exist)

- [ ] **Step 3: Implement**

1. `ModelBuilder` (public, XML docs, `[Experimental]`): `Entity<TEntity>()` returns a builder over the same `EntityConfiguration<TEntity>` on each call; `AddSet<TEntity>`; `Build`.
2. `ModelConventions` resolves each facet in precedence fluent > annotation > convention per spec §3.3, over `PropertyScanner.Scan` output (`Settable` properties of supported types only); `EntityConfiguration<TEntity>` creates the `RuntimeEntityType<TEntity>` and its binders (`NamedBinder` when set, else `ColumnBinders.Create<TEntity>`); store types through the `StoreTypeMapping`.
3. `ModelBuildFailures` as C9 says; in this task `Build` adds a failure for an unsupported property type and for an entity with no key, and calls `ThrowIfAny` before returning; every other failure of spec §3.4 is Task 8's.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelBuildTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): build the model from its configuration"
```

### Task 8: Startup failures

**Files:**
- Modify: `src/Darkraise/Data/ModelConventions.cs`
- Modify: `src/Darkraise/Data/ModelBuilder.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs`

**Interfaces:**
- Consumes: C9.
- Produces: none new.

**Items:** 4
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs::Each_failure` (unit; A13, a row per case of spec §3.4 that the build owns): building throws `InvalidOperationException` whose message has the first line of C9 and a line containing the context's name, the entity's name, the property's name where one is at fault, and `Fix:` followed by the case's fix: no public parameterless constructor; an abstract entity; a get-only auto-property of `int` (fix contains `private set;` and `[NotMapped]`); a get-only auto-property of `List<int>` (one line, fix contains `[NotMapped]`, not `private set;`); a property of `Uri` (`[NotMapped]`); an enum over `ulong`; a nullable enum not named with `Property(...)` (fix contains `Property(e => e.`); no key; `[Key]` on two properties without `HasKey`; a key over `int?` from convention, `[Key]` and `HasKey`; `Property`, `HasKey` and `HasIndex` naming a `[NotMapped]`, computed or missing property (names form included); `IsRequired(false)` on `int` and on a key property; `HasMaxLength` and `[MaxLength]` on `int` and on an enum stored as integer; `[ConcurrencyCheck]` and `[Timestamp]`; an entity whose base class is an entity of the model; `HasConversion<string>()` on `int` and on a `[Flags]` enum; `HasConversion<int>()`; nullability unavailable (a `NullabilityReader` returning null; fix names `NullabilityInfoContextSupport`, `[Required]` and `IsRequired`); two properties mapped to one column; two entity types mapped to one table; fails today because only the unsupported-type and no-key cases are detected.
- `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs::Every_failure_in_one_exception` (unit): an entity with a get-only auto-property, an unsupported type and no key gives one exception with three failure lines in C9's order (the get-only line, then the unsupported-type line, then the no-key line); fails today because the get-only auto-property is not detected (Task 7 gathers only the unsupported-type and no-key failures).
- `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs::Computed_and_unsupported_get_only_are_not_failures` (unit; A9): a computed get-only property is absent from the model and adds no line.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelFailureTests"`
Expected: FAIL (rows of undetected cases fail)

- [ ] **Step 3: Implement**

Each check of spec §3.4 that reads only the configuration and the scanned members adds to `ModelBuildFailures` with the entity, the property and the fix; the build goes on after a failure so every failure of the build is listed, and throws once at the end. The three context checks and the null set getter are Tasks 10 and 11's; exceptions thrown by application code are not caught here.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): report every model build failure"
```

### Task 9: Options and the PostgreSQL provider

**Files:**
- Create: `src/Darkraise/Data/DbContext.cs` (shell)
- Create: `src/Darkraise/Data/DbContextOptions.cs`
- Create: `src/Darkraise/Data/DbContextOptionsOfTContext.cs`
- Create: `src/Darkraise/Data/DbContextOptionsBuilder.cs`
- Create: `src/Darkraise/Data/PostgresDbContextOptionsExtensions.cs`
- Create: `src/Darkraise/Data/Providers/DatabaseProvider.cs`
- Create: `src/Darkraise/Data/Providers/Postgres/PostgresProvider.cs`
- Create: `src/Darkraise/Data/Providers/Postgres/PostgresSources.cs`
- Test: `tests/Darkraise.Tests/Data/Model/OptionsTests.cs`

**Interfaces:**
- Consumes: C8, `PostgresSource`.
- Produces: C10. `DbContextOptions<TContext>` constrains `TContext : DbContext`, so this task also adds an empty `public class DbContext` shell (constructor from options only) that Task 10 fills.

**Items:** 1
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/OptionsTests.cs::UsePostgres_string_shares_one_source` (unit; A19): 16 threads released together by a `Barrier` each call `new DbContextOptionsBuilder<TestContext>().UsePostgres(cs).Options` with the same unique connection string; asserts every options object's provider `Source` is the same instance, and a second distinct string gives a different source; fails today because the options types are not defined.
- `tests/Darkraise.Tests/Data/Model/OptionsTests.cs::UsePostgres_source_uses_the_given_one` (unit): `UsePostgres(source)` gives a provider whose `Source` is `source`; `Mapping` is `PostgresStoreTypeMapping.Instance` and `ModelKey` is `typeof(PostgresProvider)` for both overloads.
- `tests/Darkraise.Tests/Data/Model/OptionsTests.cs::Options_carry_their_context` (unit): `new DbContextOptionsBuilder<TestContext>().Options.ContextType` is `typeof(TestContext)` and its `Provider` null; `DbContextOptions` and `DbContextOptions<TContext>` have no public constructor (reflection over `GetConstructors()`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~OptionsTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

C10 as Contracts state; `PostgresSources` keeps a `ConcurrentDictionary<string, Lazy<PostgresSource>>` (ordinal keys, `LazyThreadSafetyMode.ExecutionAndPublication`) so concurrent first calls create one source; `UsePostgres` lives in the root `PostgresDbContextOptionsExtensions` (the layer table's one exception) with XML docs and `[Experimental]`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~OptionsTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): add context options and UsePostgres"
```

### Task 10: Context, sets and the model table

**Files:**
- Create: `src/Darkraise/Data/DbSet.cs`
- Create: `src/Darkraise/Data/ModelTable.cs`
- Modify: `src/Darkraise/Data/DbContext.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ContextTests.cs`

**Interfaces:**
- Consumes: C9, C10.
- Produces: C11.

**Items:** 7
**Depends on:** Task 7, Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ContextTests.cs::Construction_runs_nothing` (unit; A16): constructing a context whose `OnModelCreating` and set getter count their calls leaves both counts 0; `Set<Customer>()` twice returns the same instance and leaves both counts 0; fails today because `DbContext` has no `Set`.
- `tests/Darkraise.Tests/Data/Model/ContextTests.cs::Model_is_built_once_per_type` (unit): `GetModel()` on two contexts of the same type returns the same `RuntimeModel`, `OnModelCreating` having run once; a context of another type gets another model.
- `tests/Darkraise.Tests/Data/Model/ContextTests.cs::Context_checks` (unit; A15, A18): `GetModel()` with options built without `UsePostgres` throws `InvalidOperationException` containing `UsePostgres`; with `DbContextOptions<Unrelated>` throws naming both types; a runtime type first used with `DbContextOptions<BaseContext>` and then with `DbContextOptions<DerivedContext>` throws on the second, naming `BaseContext` and `DerivedContext`; `GetEntityType()` of a set whose type is not in the model throws naming the type, the options' `TContext`, `DbSet<` and `modelBuilder.Entity<`; after `Dispose()` (and after `DisposeAsync()`), `Set<T>()`, `GetModel()` and `GetEntityType()` throw `ObjectDisposedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ContextTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

1. `DbContext` and `DbSet<TEntity>` as C11 says, public with XML docs and `[Experimental]`; `Set<T>()` caches one set per type in the context and never touches the model.
2. `ModelTable.GetOrBuild`: key (runtime type, `Provider.ModelKey`); the three context checks before the build and against the found entry (which records the options' `TContext`); a missing entry is built by creating a `ModelBuilder`, calling `OnModelCreating` on this context, and `Build(…, provider.Mapping, NullabilityReaders.Create())`. In this task a simple `ConcurrentDictionary` entry is enough; Task 12 makes builds run once and adds re-entrancy.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): add DbContext, DbSet and the model table"
```

### Task 11: Set discovery

**Files:**
- Create: `src/Darkraise/Data/SetDiscovery.cs`
- Modify: `src/Darkraise/Data/DbSet.cs`
- Modify: `src/Darkraise/Data/ModelTable.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`
- Test: `tests/Darkraise.Tests/Data/Model/SetDiscoveryTests.cs`

**Interfaces:**
- Consumes: C9, C11.
- Produces: C12.

**Items:** 5, 6
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/SetDiscoveryTests.cs::Sets_of_the_options_context` (unit; A15): a context with `DbSet<Customer> Customers => Set<Customer>();` builds a model holding `Customer` with table `Customers` without any `Entity<Customer>()` call; `DerivedContext : BaseContext`, given `DbContextOptions<BaseContext>`, holds `BaseContext`'s sets only, and `Set<OnlyDerived>().GetEntityType()` throws naming `OnlyDerived` and `BaseContext`; fails today because no discovery runs.
- `tests/Darkraise.Tests/Data/Model/SetDiscoveryTests.cs::Getter_failures` (unit; A13): a set getter returning null gives a build failure line naming the property and both fixes of architecture decision 7 (the line contains `=> Set<Customer>()` and `Customers = Set<Customer>();`); a set getter throwing `FormatException` makes `GetModel()` throw that `FormatException` itself, not a `TargetInvocationException` and not collected.
- `tests/Darkraise.Tests/Data/Guards/ModuleGuardTests.cs::DataModule_HasNoViolation` (integration; existing): passes with `Darkraise.Data.SetDiscovery` added to `InvokeAllowed` with reason `reads each DbSet property once per model built (spec §3.5, entity model spec §3.7)`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SetDiscoveryTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

C12: `SetDiscovery.Discover` reads the public instance properties of the options' `TContext` whose type is a constructed `DbSet<>`, calls `GetValue(context)` once each (rethrowing a `TargetInvocationException`'s inner exception with `ExceptionDispatchInfo`), and calls `ISetRegistration.Register(modelBuilder, property.Name)`, which runs `modelBuilder.AddSet<TEntity>(name)`; a null value adds a line to `modelBuilder.Failures`. `ModelTable` runs discovery before `OnModelCreating`. Add the G3 entry to `GuardRules.Production.InvokeAllowed`.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data
git add src/Darkraise/Data tests/Darkraise.Tests/Data
git commit -m "feat(data): discover entity types from DbSet properties"
```

### Task 12: Concurrent and re-entrant model builds

**Files:**
- Modify: `src/Darkraise/Data/ModelTable.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs`

**Interfaces:**
- Consumes: C11, C12.
- Produces: none new (C11's semantics complete).

**Items:** 8
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Concurrent_first_use_builds_once` (unit; A16): 16 threads released by a `Barrier` call `GetModel()` on 16 contexts of one fresh type whose `OnModelCreating` sleeps 50 ms and counts; asserts the count is 1, all 16 models are the same instance, and after the contexts are disposed and collected (a `WeakReference` to each of the 16 contexts, `GC.Collect()` and `GC.WaitForPendingFinalizers()` twice) every one is collected, so the model keeps no reference to whichever built it; fails today because concurrent misses each build.
- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Failed_builds_are_not_kept` (unit; A13): a type whose model fails gives the same message to 8 concurrent callers waiting on that build, and a later call builds again (`OnModelCreating` count 2) and fails the same way; an `OnModelCreating` that throws `FormatException` makes every waiting caller and the starter receive that `FormatException` itself (not wrapped, not a collected failure line), and the next call builds again.
- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Reentrancy_throws` (unit; A17): `GetModel()` called from inside `OnModelCreating` of the same context, from a set getter during discovery, and on a second context of the same type created inside `OnModelCreating`, each throws `InvalidOperationException` (the set-getter case propagating unwrapped) within 5 s (`Task.WaitAsync(TimeSpan.FromSeconds(5))`).
- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Context_checks_never_reach_a_waiter` (unit; A13): while a valid build of type `T` with `DbContextOptions<T>` waits on a gate, a call with options of another `TContext` throws at once and the waiting caller then gets the valid model.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelTableTests.Concurrent_first_use_builds_once|FullyQualifiedName~ModelTableTests.Failed_builds_are_not_kept|FullyQualifiedName~ModelTableTests.Context_checks_never_reach_a_waiter"`
Expected: FAIL (the build count is above 1; a failed build's waiters are not shared). `Reentrancy_throws` is not run before Step 3: with Task 10's table a `GetModel()` inside `OnModelCreating` starts the same build again and recurses into a `StackOverflowException`, which kills the test process.

- [ ] **Step 3: Implement**

`ModelTable` entries become one in-flight build per key (a `TaskCompletionSource`-backed entry added with `TryAdd`; the starter builds, waiters block on it); a failed build removes its entry before completing, so waiters get its exception and the next use builds again; an `AsyncLocal<ImmutableHashSet<key>>` marks the keys under build in the current flow, and a lookup of a marked key throws `InvalidOperationException` naming the context type and saying the model is being built by this flow (`OnModelCreating` or a set getter). The three context checks run before joining and against the finished entry. The model holds no reference to the context.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model"` three times in a row.
Expected: PASS each time

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): build each model once and refuse reentry"
```

### Task 13: Materializer

**Files:**
- Create: `src/Darkraise/Data/Metadata/EntityMaterializer.cs`
- Test: `tests/Darkraise.Tests/Data/Model/MaterializerTests.cs`

**Interfaces:**
- Consumes: C1, C7, C16.
- Produces: C13 (without the key members).

**Items:** 1
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/MaterializerTests.cs::Rows_become_entities` (unit): a built `Order` model over a `TestRowReader` whose columns come in another order than the properties (and with differing case) materializes every property of two rows correctly, nulls included; `GetOrdinal` is called once per property per `For`, not per row (`TestRowReader.OrdinalLookups`); fails today because `EntityMaterializer` is not defined.
- `tests/Darkraise.Tests/Data/Model/MaterializerTests.cs::Mapping_failures` (unit; A25): a result lacking a mapped column, a NULL in an `int` property, a NULL in a required `string` property, and a value whose getter throws `InvalidCastException` each throw `InvalidOperationException` whose message is C13's form with the entity, property, column and store type, the inner exception being the reader's (none for NULL); a `DatabaseServerException` (made through its internal constructor, which `Darkraise.Tests` sees) set with `TestRowReader.ThrowOn` passes unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~MaterializerTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

C13: `For` maps each property to `reader.GetOrdinal(column)` (wrapping `IndexOutOfRangeException`); `Materialize` creates the entity, checks `IsNull` for each property the model holds as not nullable, and calls each binder's `Read`, wrapping `InvalidCastException` and `IndexOutOfRangeException` and letting `DatabaseException` through.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): materialize rows into entities"
```

### Task 14: Scalar values and composite keys

**Files:**
- Create: `src/Darkraise/Data/Metadata/ScalarValue.cs`
- Create: `src/Darkraise/Data/Metadata/CompositeKey.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ScalarValueTests.cs`

**Interfaces:**
- Consumes: `ScalarKind`.
- Produces: C14.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ScalarValueTests.cs::Round_trips` (unit; A5, a row per kind): `ScalarValue.From(v).As<Kind>()` returns `v` exactly for an edge value of each R19 type (`decimal.MaxValue`, `DateTime.MaxValue` with `Kind` `Utc`, a `DateTimeOffset` with offset `+05:30`, `Guid` from fixed bytes, `"é"`, `byte[] {0, 255}` …), `Null(kind).IsNull` is true with the kind kept, and `As*` on another kind throws `InvalidOperationException`; fails today because `ScalarValue` is not defined.
- `tests/Darkraise.Tests/Data/Model/ScalarValueTests.cs::Equality` (unit; A5): `1.0m == 1.00m`, two `DateTime`s equal but for `Kind` are equal, `double.NaN == double.NaN`, `byte[]` by content (`{1,2}` equals a different `{1,2}`, not `{1,3}`), `Null(Int32) == Null(Int32)` but `!= Null(Int64)` and `!= From(0)`; equal values have equal `GetHashCode()`; `CompositeKey`s over equal values are equal, hash equal and find each other in a `Dictionary<CompositeKey, int>`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ScalarValueTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

C14: a readonly struct of the kind, a 16-byte payload (an `InlineArray` or two `long` fields written with `Unsafe.As`/`MemoryMarshal`) and one `object?` field for `string` and `byte[]`; equality per kind through each type's own `Equals` on the unpacked value; `byte[]` by `SequenceEqual` and a content hash.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ScalarValueTests|FullyQualifiedName~Darkraise.Tests.Data.Guards"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): add ScalarValue and CompositeKey"
```

### Task 15: Snapshots, comparison and keys

**Files:**
- Modify: `src/Darkraise/Data/Metadata/ColumnBinder.cs`
- Modify: `src/Darkraise/Data/Metadata/Binders/*.cs`
- Modify: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs`
- Modify: `src/Darkraise/Data/Metadata/EntityMaterializer.cs`
- Test: `tests/Darkraise.Tests/Data/Model/SnapshotTests.cs`

**Interfaces:**
- Consumes: C1, C7, C13, C14.
- Produces: C1's Task 15 members, C13's key members, C15.

**Items:** 1
**Depends on:** Task 13, Task 14
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/SnapshotTests.cs::One_change_one_bit` (unit; A6, a row per property of an entity covering every R19 kind and form, and of an entity of 70 properties): after `Snapshot(e)`, changing that one property (a `byte[]` changed in place by `e.Data[0]++`) makes `Compare` set exactly that property's bit in a `Span<ulong>` of `ChangeWords` words; an unchanged entity sets none; snapshotting an enum-as-text property holding a value with no member name throws `InvalidOperationException` naming the entity and the property, without the value; fails today because `Snapshot` is not defined.
- `tests/Darkraise.Tests/Data/Model/SnapshotTests.cs::Keys_from_entities_and_rows` (unit; A7): for a single `int` key, a composite `(CustomerId, Number)` key by the names form and the same by the lambda form, the key from `GetKey`/`GetCompositeKey` equals `ReadKey`/`ReadCompositeKey` of a `TestRowReader` row holding the same values, follows `HasKey` order (swapping the order gives a different `CompositeKey`), and finds the entity in a `Dictionary` keyed by it.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SnapshotTests"`
Expected: FAIL (build error)

- [ ] **Step 3: Implement**

C1's `Snapshot`/`Matches`/`ReadValue` in every binder form (an enum as its underlying value, an enum as text as its name); C15 on `RuntimeEntityType<TEntity>`; C13's `ReadKey`/`ReadCompositeKey` through the key properties' binders' `ReadValue` at the materializer's ordinals.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model|FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git add src/Darkraise/Data/Metadata tests/Darkraise.Tests/Data/Model
git commit -m "feat(data): snapshot, compare and key entities"
```

### Task 16: Allocation budget

**Files:**
- Test: `tests/Darkraise.Tests/Data/Model/AllocationTests.cs`
- Modify (only if the test finds a per-row allocation): the binder, materializer or snapshot file it names

**Interfaces:**
- Consumes: C1, C13, C15, C16.
- Produces: none.

**Items:** 1
**Depends on:** Task 15
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/AllocationTests.cs::Per_row_paths_allocate_only_the_budget` (unit; A4, rows for an entity of every R19 kind with a single key and one of 70 properties with a composite key): after one warm-up pass over a 1,000-row `TestRowReader`, `GC.GetAllocatedBytesForCurrentThread()` around a second pass of materializing, writing every property to a `CountingParameterWriter`, snapshotting, comparing with a stack-allocated `Span<ulong>` and extracting the key equals the bytes measured around a hand-written pass that allocates the same entities (`new`), snapshot arrays, snapshot `byte[]` copies and composite-key arrays (the row's strings and arrays are the reader's own, so neither pass allocates them); it fails today if any path boxes or allocates beyond the budget. If Debug's JIT allocates where Release does not, the test calls `Assert.Skip` under `#if DEBUG` with the reason, which is also recorded in the ledger (A4's Release-only clause).

- [ ] **Step 2: Run test to verify it fails or passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~AllocationTests"` and the same with `-c Release`.
Expected: the first run shows whether a path allocates; a failure names the byte difference.

- [ ] **Step 3: Implement**

Remove each per-row allocation the test finds (a closure, a boxed `ScalarValue` path, an enumerator, a `params` array) in the file it occurs in; change nothing when the test passes.

- [ ] **Step 4: Run test to verify it passes**

Run both commands of Step 2.
Expected: PASS in the configuration the suite runs (or in Release with the recorded reason)

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Data/Model <changed src files>
git add tests/Darkraise.Tests/Data/Model src/Darkraise/Data/Metadata
git commit -m "test(data): pin the per-row allocation budget"
```

### Task 17: Server-less model checks

**Files:**
- Create: `tests/Darkraise.Data.Testing/Model/Entities.cs`
- Create: `tests/Darkraise.Data.Testing/Model/ModelChecks.cs`
- Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs`

**Interfaces:**
- Consumes: C4, C9-C16.
- Produces: the `LocalChecks.All` rows of A1 and A27.

**Items:** 1, 3
**Depends on:** Task 12, Task 16
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

Server-less checks in `ModelChecks`, each in `LocalChecks.All`; all but `Scalar_values` under `#if DATA_DRIVER_POSTGRES`:

- `tests/Darkraise.Data.Testing/Model/ModelChecks.cs::Every_kind_model` (integration; A1): a context (`UsePostgres("Host=localhost;Username=none;Database=none")`, no connection opened) whose entities hold every R19 kind plain and nullable, an enum over each supported width plain and named nullable, an enum as text, an entity of 70 properties, and `Derived : KeyedBase<int>` whose base declares `TKey Id { get; private set; }` and `string Code { get; private set; }`; asserts the model builds, and for each entity materializes two `TestRowReader` rows, writes every property (null included) to a `RecordingParameterWriter` and compares what arrived with the row's values, snapshots, finds one changed property per mutation, and keys the entity equal to the row's key; the nullable annotations read as under the JIT (a `string?` property's column `null`, a `string` property's `not null`, in `ToDebugString()`).
- `tests/Darkraise.Data.Testing/Model/ModelChecks.cs::Startup_failures_under_aot` (integration; A1): a get-only auto-property, a nullable enum not named, `HasConversion<string>()` on a `[Flags]` enum, a base class's `private set` (mapped, no failure), and a null set getter each give the build failure line Task 8 and Task 11 assert.
- `tests/Darkraise.Data.Testing/Model/ModelChecks.cs::Anonymous_key` (integration; A3): `HasKey(o => new { o.A, o.B })` inside a method carrying the IL2026 suppression of Global Constraints builds the same key as `HasKey("A", "B")`.
- `tests/Darkraise.Data.Testing/Model/ModelChecks.cs::Scalar_values` (integration; unconditional): `ScalarValue` round-trips and equality as Task 14's tests, so the `DataDrivers=none` build keeps one model row.

Each fails today because the checks do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (build error until the checks exist), then the new rows report

- [ ] **Step 3: Implement**

Write the entities and checks with `Check.True`/`Check.Equal`/`Check.Throws` of `tests/Darkraise.Data.Testing/Check.cs`; register them in `LocalChecks.All`.

- [ ] **Step 4: Run under both hosts**

1. Run Step 2's command. Expected: PASS, every local row passing.
2. Publish the data test app as Global Constraints say and run it with no server. Expected: no `warning` (the suppressed `Anonymous_key` excepted), `result: 8 passed, 0 failed, 2 skipped` (3 binder checks, 1 scanner check, 4 model checks).
3. Build the suite with `-p:DataDrivers=none` (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj -p:DataDrivers=none -m:2`). Expected: builds with 0 warnings.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing
git add tests/Darkraise.Data.Testing
git commit -m "test(data): add server-less model checks"
```

### Task 18: Server behaviour tests for the model

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Model.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: C9-C15, the PostgreSQL driver.
- Produces: two `BehaviourSuite.All` rows per PostgreSQL server.

**Items:** 1, 3
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Data.Testing/Behaviour/Postgres/Model.cs::Entities_round_trip_through_the_binders` (integration; A2, postgres servers): creates a temp table per entity of `Every_kind_model`'s context with hand-written DDL (`CREATE TEMP TABLE`, the model's store types), inserts rows by writing each entity's properties through its binders into `DatabaseCommand.Parameters` (hand-written `INSERT … VALUES ($1, …)`), reads them back with `EntityMaterializer` and asserts every property equals the value written, nulls included; fails today because the test does not exist.
- `tests/Darkraise.Data.Testing/Behaviour/Postgres/Model.cs::Narrowing_enums_out_of_range_throw` (integration; A2, postgres servers): one row per `byte`, `sbyte`, `ushort` and `uint` enum column holding `300`, `-200`, `70000`, `5000000000`, materialized, throws `InvalidOperationException` naming the entity and the property, the message not containing the number.

- [ ] **Step 2: Run test to verify it fails**

Run with the containers up: `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=Entities_round_trip_through_the_binders,Narrowing_enums_out_of_range_throw systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL (`DARKRAISE_DATA_TESTS matches no behaviour test`) until registered

- [ ] **Step 3: Implement**

Write the two tests and register them as `Test(Model.<method>, "postgres")`.

- [ ] **Step 4: Run under both hosts**

1. Step 2's command. Expected: PASS on postgres-14 and postgres-18.
2. Publish the data test app and run it with `DARKRAISE_DATA_SERVERS=<file>`. Expected: PASS, the same rows passing. Stop the containers.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing
git add tests/Darkraise.Data.Testing
git commit -m "test(data): round-trip entities through PostgreSQL"
```

### Task 19: README Model section and CLAUDE.md

**Files:**
- Create: `tests/Darkraise.Data.Testing/Model/ReadmeModel.cs`
- Create: `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs`
- Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs`
- Modify: `src/Darkraise/Data/README.md`
- Modify: `CLAUDE.md`

**Interfaces:**
- Consumes: the public surface (C9-C11), C17.
- Produces: the final `N` of C17.

**Items:** 2
**Depends on:** Task 17
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs::Readme_model_sample_equals_the_check` (unit; A21): the code block of the README's `## Model` section equals, line for line after trimming the common indent, the lines between `// README:model` and `// README:end` of `ReadmeModel.cs`; fails today because the section does not exist.
- `tests/Darkraise.Data.Testing/Model/ReadmeModel.cs::Model_sample` (integration; a server-less check under `#if DATA_DRIVER_POSTGRES`): the spec §3.1 sample (`AppDb`, `Customer`, `Order` with the names-form composite key) between the markers, followed by asserting its built model's `ToDebugString()` holds `table sales.orders` and `Key PK_orders (CustomerId, Number)`; its connection string is `Host=localhost;Username=none;Database=none`. After this task `LocalChecks.All` holds 9 checks in the default build, so `N` = 9 unless an earlier task's ledger records a different count.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelDocumentationTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `src/Darkraise/Data/README.md`: a `## Model` section (sample, spec §3.2's mapping rules, §3.3's conventions and store-type table, §3.4's startup failures, the IL2026 of the anonymous-type key and index form, the `[CompilerGenerated]` and `NullabilityInfoContextSupport` reliance, the unsupported cross-thread mutual `OnModelCreating` deadlock); the guard section's `InvokeAllowed` sentence lists `Darkraise.Data.SetDiscovery` with its reason; the layer section's namespaces leave "planned" where they now exist.
2. `CLAUDE.md`: the Data entries list `Darkraise.Data.Metadata`, `.Metadata.Builders`, `.Sql`, `.Providers`, `.Providers.Postgres` and the public types; the Namespace Conventions line moves `.Sql`, `.Metadata`, `.Providers` out of "planned"; the `darkraise-data-tests` line says `no variable set: N passed server-less rows and two skipped results`; the `Category=Database` sentence says it marks `BehaviourSuiteTests`, whose rows run the server-less checks always and the server tests only where servers are announced.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ModelDocumentationTests|FullyQualifiedName~DriverDocumentationTests|FullyQualifiedName~BehaviourSuiteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Model
git add tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Model src/Darkraise/Data/README.md CLAUDE.md
git commit -m "docs(data): document the entity model"
```

### Task 20: One-provider proof and CI counts

**Files:**
- Modify: `tools/data/map_check.py`
- Modify: `tools/tests/test_map_check.py`
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Modify: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: C17.
- Produces: none.

**Items:** 10
**Depends on:** Task 19
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_map_check.py::test_fails_when_none_holds_the_provider` (unit): a none map holding `Darkraise_Data_Providers_Postgres_PostgresProvider` and a default map holding both `PostgresSource` and `PostgresProvider` symbols exits 1 with `::error::driver selection: the none build holds 1 Darkraise_Data_Providers_Postgres symbol`; fails today because the provider namespace is not matched.
- `tools/tests/test_map_check.py::test_fails_without_the_provider_control` (unit): a default map with `PostgresSource` but no `Darkraise_Data_Providers_Postgres_…PostgresProvider` symbol exits 1 with `matcher found PostgresProvider in neither map`; fails today for the same reason.
- `tools/tests/test_map_check.py::test_passes_when_postgres_only_in_default` (integration; existing): extended so the default map holds both controls; exits 0 printing `driver selection: postgres removed`.
- `tools/tests/test_workflows.py::WorkflowTests` (unit; the existing assertions at the data steps): the pool's `data` and `data-aot` steps carry `--minimum-expected-tests <40 + N>`, and the Windows `Data test app (no server)` step carries `--minimum-expected-tests <N>`; fails today because the workflows still say 40 and nothing.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools.tests.test_map_check tools.tests.test_workflows -v`
Expected: FAIL on the new cases

- [ ] **Step 3: Implement**

1. `map_check.py`: a second matcher `Darkraise_Data_Providers_Postgres_\w+` with control `PostgresProvider`, checked like the driver's (control in the default map, nothing in the none map); the docstring and the summary line name both namespaces.
2. Workflows: the pool minimums become `40 + N`; the Windows step passes `--minimum-expected-tests N` and its comment says the app runs its N server-less rows and reports two skipped results.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests`, then, with `D=$(mktemp -d)`:
`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c "timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o $D/default -m:2"`;
`cp tests/Darkraise.Data.AotTests/obj/Release/net10.0/linux-x64/native/darkraise-data-tests.map.xml $D/default.map.xml`;
`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c "timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -p:DataDrivers=none -o $D/none -m:2"`;
`cp tests/Darkraise.Data.AotTests/obj/Release/net10.0/linux-x64/native/darkraise-data-tests.map.xml $D/none.map.xml`; `dotnet build-server shutdown`;
`python3 tools/data/map_check.py --default $D/default.map.xml --none $D/none.map.xml --default-binary $D/default/darkraise-data-tests --none-binary $D/none/darkraise-data-tests`.
Expected: PASS; `map_check.py` prints `driver selection: postgres removed`

- [ ] **Step 5: Commit**

```bash
git add tools/data/map_check.py tools/tests .github/workflows
git commit -m "chore(ci): check the data provider and model rows"
```

At the finish, after the gates' push run (gate 5), dispatch `tools/ci-dispatch.sh --expect-step "Publish the data test app" --expect-step "Data test app (no server)" windows=true aot=true`; register row 10 closes on that run, or stays deferred with its run id when GitHub refuses hosted runners (A23); its closing note says the app holds no expression translation before epic 13 (spec §3.9).
