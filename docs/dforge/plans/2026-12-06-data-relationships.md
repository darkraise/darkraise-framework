# Data relationships, Include and joins Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One-to-many, one-to-one and many-to-many relationships with foreign keys (shadow ones included) enforced in the schema; a context that keeps navigations and foreign keys in step, tracks and saves whole graphs in dependency order (one chained statement per chain on PostgreSQL, a round trip per level otherwise); and LINQ over navigations, joins, `Include`/`ThenInclude` (filtered, single or split) and explicit loading, on PostgreSQL 14 and 18, under the JIT and NativeAOT.

**Architecture:** The model gains foreign keys, navigations and skip navigations built in a second convention stage, with typed accessors made through a two-level generic visitor. The state manager gains a foreign-key index and a navigation fixer; saving orders commands as a per-row dependency graph whose read-back references resolve either across batches or inside one PostgreSQL `WITH` chain run in the save's transaction. Queries gain join sources, an include tree in the shape, and split and explicit loads through the existing pipeline.

**Tech Stack:** .NET 10 (BCL only), `System.Linq.Expressions`, xUnit v3 (`Darkraise.Tests`), the data behaviour suite (`Darkraise.Data.Testing`) in its JIT host and its NativeAOT host `darkraise-data-tests`, PostgreSQL 14 and 18 (`tools/data/servers.py`).

**Spec:** docs/dforge/specs/2026-12-06-data-relationships-design.md

**Execution:** inline — `claude --model opus --effort high` — risk-3 tasks (fix-up and graph tracking, delete behaviours, save ordering, the chained save's transaction and rollback)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-relationships`

**Plan review:** 2026-12-06 — dforge:judge-opus — executability 13 / coherence 12 / coverage 16 / assumptions 15 (round 2; round 1 on the panel returned no list: agy over quota, codex off — the fallback dforge:judge-opus scored 9 / 7 / 14 / 11); every round-2 finding fixed after it

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL. Layer table (G5, `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`, unchanged by this plan): `Query` references only `Metadata`, `Sql`, `Drivers` and `ChangeTracking`; `Sql` only `Drivers`; `Metadata` only `Drivers`; `ChangeTracking` only `Metadata` and `Drivers`; `Providers`/`Providers.Postgres` may reference `Drivers`, `Sql`, `Metadata`, `Query`, `ChangeTracking`; the root `Darkraise.Data` references all of them, and only `PostgresDbContextOptionsExtensions` in the root may name `Providers.Postgres` or `Drivers.Postgres`. New `Query` code lives in `src/Darkraise/Data/Query/`, new root code directly in `src/Darkraise/Data/`.
- Every top-level public type in `Darkraise.Data*` carries `[Experimental("DRDATA001")]` (G6) and XML documentation (CS1591 is an error under `src/Darkraise/Data/.editorconfig`); every `.cs` file under `src/Darkraise/Data` declares exactly one file-scoped `Darkraise.Data[.*]` namespace (G8). The public types this plan adds are those of K1, K2, K5, K10 and K12 below.
- `Darkraise.csproj` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible`; it gains no `NoWarn`; `tools/warnings.sh core` adds none.
- No G1 construct (`System.Reflection.Emit`, `MakeGenericType`, `MakeGenericMethod`, `Activator.CreateInstance(Type…)`, `Type.GetType(string…)`); no G3 member outside G3's list (`PropertyInfo.GetValue`/`SetValue`, `MethodBase.Invoke`, `Delegate.DynamicInvoke`, `MethodInvoker.Invoke`, `ConstructorInvoker.Invoke`); this plan adds nothing to the G2, G3 or G4 allow lists (A25); `LambdaExpression.Compile` only in `Darkraise.Data.Query.ParameterEvaluator` (G2); no `UnconditionalSuppressMessage` in `src`. Code over a runtime `Type` reaches generic code only through the model's own per-type objects (`RuntimeEntityType.Accept(IEntityTypeVisitor)`, its binders) or through generic methods the query's own tree instantiates (`Queryable`'s), never by constructing a generic type or method.
- Every type parameter that reaches entity reflection is annotated `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]` and constrained `where TEntity : class`; `HasOne<TRelated>`, `HasMany<TRelated>` and `UsingEntity<TJoin>` annotate their type parameter the same way, since each adds its type to the model (spec §3.1, decision 6).
- R5 / gate 9: with `EnableSensitiveDataLogging` off, no log line, exception message or `ToString` of this plan's types carries a parameter, row, key or query-constant value: subexpressions are printed by `QueryPrinter` (C6), never `Expression.ToString()`.
- Names and behaviour follow EF Core 10 (spec §3.1, decisions 7 to 10); no file adapts EF Core or Npgsql code, so no origin header is added. The four EF Core 10 behaviours the spec leaves to confirm (R5 optional `Cascade` severing, R6 `NOT NULL` under a non-nullable navigation, R13 `Modified` for a discovered entity with a generated key, R25 `ON DELETE` mapping) are confirmed by Task 2 before the tasks that code them.
- `OperationCanceledException` is never wrapped (architecture §3.8). A query's `DatabaseException` is classified as today (`QueryExecutor.Classify`); a load (K11) and each split statement classify as a query.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`.
- Models without navigations keep their golden SQL, save statements and DDL byte-identical (A26): the existing golden tests of `tests/Darkraise.Tests/Data` are never edited to pass.
- Server tests need the containers: `python3 tools/data/servers.py up --out <file>` once, then `DARKRAISE_DATA_SERVERS=<file>`; stop them with `python3 tools/data/servers.py down` before the task ends. A behaviour row runs in the xUnit host as `DARKRAISE_DATA_SERVERS=<file> DARKRAISE_DATA_TESTS=<comma-separated names> systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`.
- NativeAOT publish of the data test app: `export DATA_AOT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o "$DATA_AOT" -m:2'; dotnet build-server shutdown`; any trim or AOT warning fails it. Check `df -h /tmp` first; with under 2 GB free, give `mktemp -d` a directory under the worktree's `obj/`.
- A behaviour test is written once in `tests/Darkraise.Data.Testing`, listed in `BehaviourSuite.All` (server rows) inside `#if DATA_DRIVER_POSTGRES`, and runs in both hosts; a save row runs twice, once with the default and once with `UseChainedSaves(false)` (spec §3.13, A23); only `BehaviourSuiteTests` carries `Category=Database`. `BehaviourRegistration` fails on a behaviour method not listed.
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

All types are `internal` unless stated public. Spec sections are cited as §n, Fable's rulings as Rn (spec `## Review rulings`, which govern §3 where they amend it).

- **K1 Public enums.** `public enum Darkraise.Data.Metadata.DeleteBehavior { ClientSetNull, Restrict, SetNull, Cascade, ClientCascade, NoAction, ClientNoAction }`; `public enum Darkraise.Data.QuerySplittingBehavior { SingleQuery, SplitQuery }`.
- **K2 Builders** (public, `Darkraise.Data.Metadata.Builders`, §3.1). `EntityTypeBuilder<TEntity>` gains `HasOne<TRelated>(Expression<Func<TEntity, TRelated?>>? navigation = null)`, `HasMany<TRelated>(Expression<Func<TEntity, IEnumerable<TRelated>?>>? navigation = null)`, `Property<TProperty>(string propertyName)`; `ReferenceNavigationBuilder<TEntity, TRelated>` (`WithMany`, `WithOne`), `CollectionNavigationBuilder<TEntity, TRelated>` (`WithOne`, `WithMany`), `ReferenceCollectionBuilder<TPrincipal, TDependent>` (`HasForeignKey(Expression<Func<TDependent, object?>>)`, `HasForeignKey(params string[])`, `IsRequired(bool required = true)`, `OnDelete(DeleteBehavior)`, `HasConstraintName(string)`), `ReferenceReferenceBuilder<TEntity, TRelated>` (`HasForeignKey<TDependent>` in both forms, `IsRequired`, `OnDelete`, `HasConstraintName`), `CollectionCollectionBuilder<TLeft, TRight>` (`UsingEntity(string joinEntityName)`, `UsingEntity<TJoin>()`). Each records into internal `RelationshipConfiguration` (`Metadata/Builders/RelationshipConfiguration.cs`: declaring type, navigation name, inverse type and name, `bool? Many`, foreign-key names, `TDependent` for one-to-one, `bool? Required`, `DeleteBehavior?`, constraint name, join entity name or type), held in `EntityConfiguration.Relationships`; `ModelBuilder` records each type `HasOne`/`HasMany`/`UsingEntity` names as `Entity<T>()` does.
- **K3 Runtime relationships** (`Darkraise.Data.Metadata`). `RuntimeForeignKey` (`Dependent`, `Principal`, `Properties` in principal-key order, `PrincipalKey`, `IsRequired`, `IsUnique`, `DeleteBehavior`, `ConstraintName`, `DependentToPrincipal`, `PrincipalToDependent`, `string Origin` naming the convention step or attribute for the dump); `RuntimeNavigation` (`Name`, `DeclaringType`, `TargetType`, `IsCollection`, `ForeignKey`, `Inverse`, `Accessor`); `RuntimeSkipNavigation` (`Name`, `DeclaringType`, `TargetType`, `JoinType`, `ForeignKey` to the declaring side, `InverseForeignKey`, `Inverse`, `Accessor`). `RuntimeEntityType` gains `Name`, `DisplayName` (R10), `ForeignKeys`, `ReferencingForeignKeys`, `Navigations`, `SkipNavigations`, `FindNavigation(string)`; `RuntimeProperty` gains `IsShadow` and `int ShadowIndex` (-1 for a CLR property). `RuntimeModel.FindEntityType(Type)` holds application types only; `RuntimeModel.FindEntityType(string name)` finds any by `Name`.
- **K4 Accessors** (`Darkraise.Data.Metadata`, `Metadata/NavigationAccessors.cs`). `abstract class NavigationAccessor` with `object? Get(object entity)`, `void Set(object entity, object? value)`; `abstract class CollectionAccessor : NavigationAccessor` with `IEnumerable<object> Members(object entity)` (empty for a null collection), `bool Add(object entity, object member)` (creates the collection when null per §3.2's table; throws K14's read-only message for a read-only or non-`ICollection<T>` object), `bool Remove(object entity, object member)`, `bool Contains(object entity, object member)`. Typed: `ReferenceAccessor<TEntity, TRelated>`, `CollectionAccessor<TEntity, TRelated, TCollection>`, built by `RuntimeEntityType<TEntity>` through `IRelatedTypeVisitor` (a visitor generic over `TEntity` that `RuntimeEntityType<TRelated>.Accept` calls back with both types) from `MethodInfo.CreateDelegate`; no `MakeGenericType`, no reflection invoke per row.
- **K5 Shadow surface.** Public `Darkraise.Data.EF` with `static TProperty Property<TProperty>(object entity, string propertyName)` (throws K14's outside-query message when called); public `Darkraise.Data.ChangeTracking.PropertyEntry` (`object? CurrentValue { get; set; }`, `object? OriginalValue { get; }`, `bool IsModified { get; }`); `EntityEntry.Property(string propertyName)`. `InternalEntry` gains `ScalarValue[] Shadow` (length = the type's shadow count; Task 7). In `Metadata` (Task 6), which may reference only `Drivers`: the binder of a shadow property reads and writes a `ScalarValue[]` at `ShadowIndex`; `Snapshot`/`Compare` gain overloads taking `(TEntity entity, ScalarValue[]? shadow)` and keep today's `Snapshot(entity)`/`Compare(entity, snapshot, changed)` as calls with `null`; the materializer gains `MaterializedRow MaterializeRow(…)` (`MaterializedRow(TEntity Entity, ScalarValue[] Shadow)`) beside today's `Materialize`, so existing callers and tests compile unchanged; `ChangeTracking.EntityTracker` passes `entry.Shadow` (round-1 plan review: no `Metadata` type names `InternalEntry`).
- **K6 Join rows.** `sealed class JoinRow(ScalarValue[] values)` (`Metadata/JoinRow.cs`) is the CLR class of every implicit join type; its properties are not shadow (`IsShadow` false): their binders read and write the `JoinRow` object's own array, so join-row keys live on the entity, not in `InternalEntry.Shadow`; `RuntimeEntityType<JoinRow>` instances differ by `Name`; implicit join `Name` is `<Left><Right>` of the two `DisplayName`s in ordinal order unless `UsingEntity(name)`.
- **K7 Tracking** (`Darkraise.Data.ChangeTracking`). `RelationshipIndex` (`ChangeTracking/RelationshipIndex.cs`): per `RuntimeForeignKey`, foreign-key value → tracked dependents. `NavigationFixer` (`ChangeTracking/NavigationFixer.cs`): `void Tracked(InternalEntry entry)`, `void ForeignKeyChanged(InternalEntry dependent, RuntimeForeignKey key)`, `void NavigationChanged(InternalEntry entry, RuntimeNavigation navigation, object? oldValue, object? newValue)`, `void CollectionChanged(InternalEntry entry, RuntimeNavigation navigation, IReadOnlyList<object> added, IReadOnlyList<object> removed)`, `void KeysApplied(InternalEntry principal)`. `GraphWalker` (`ChangeTracking/GraphWalker.cs`): `IReadOnlyList<InternalEntry> Walk(RuntimeEntityType type, object root, TrackOperation operation)` all-or-nothing. `DeleteBehaviors` (`ChangeTracking/DeleteBehaviors.cs`): `void PrincipalRemoved(InternalEntry principal)`, `void Severed(InternalEntry dependent, RuntimeForeignKey key)`, `void CheckBeforeSave(IReadOnlyList<InternalEntry> pending)` (throws K14's severed message). `InternalEntry` gains `NavigationSnapshot? Navigations` (`ChangeTracking/NavigationSnapshot.cs`) and `bool[] Loaded` per navigation.
- **K8 Save graph** (root namespace). `readonly record struct ReadBackReference(int Command, int Column)`; `SaveCommand` gains `IReadOnlyList<(int Parameter, ReadBackReference Source)> References` and `IReadOnlyList<int> PrecedingCommands`; `SaveGraph.Order(IReadOnlyList<SaveCommand> commands)` (`SaveGraph.cs`): stable topological order keyed by (kind, tracking order), cycle breaking per §3.5, throws K14's cycle message. `SaveLevels.Split` (`SaveLevels.cs`): batches such that a referring command is in a later batch than its source. `SaveChain.Build` (`SaveChain.cs`): chains under R2's cut rules. `SqlDialect.SupportsChainedSaves` (PostgreSQL true, in `Providers/Postgres/PostgresSqlDialect.cs`), `GeneratedQuery SqlDialect.GenerateChain(IReadOnlyList<ChainMember> members)` with `sealed record ChainMember(string Statement, IReadOnlyList<SqlParameter> Parameters, IReadOnlyList<(int Parameter, int SourceMember, int SourceColumn)> References, IReadOnlyList<string> ReadBackColumns, bool IsInsert)` in `Darkraise.Data.Sql` (the root's `SaveChain` builds members from `SaveCommand`s; read-back codecs stay with the commands in the root). `DbContextOptions.ChainedSaves` (`bool`, default true; Task 15) and `DbContextOptions.QuerySplitting` (`QuerySplittingBehavior`, default `SingleQuery`; Task 23), set by public `PostgresContextOptionsBuilder.UseChainedSaves(bool enabled = true)` and `UseQuerySplittingBehavior(QuerySplittingBehavior behavior)`; neither is part of the provider's `ModelKey`.
- **K9 SQL joins** (`Darkraise.Data.Sql`). `enum SqlJoinKind { Inner, Left, Cross }`; `sealed record SqlJoinSource(SqlSource Left, SqlSource Right, SqlJoinKind Kind, SqlExpression? On) : SqlSource(Right.Alias)`; `sealed record SqlRowNumber(IReadOnlyList<SqlExpression> PartitionBy, IReadOnlyList<SqlOrdering> OrderBy) : SqlExpression(ScalarKind.Int64, "bigint", false)`; aliases `t0`, `t1`, … unique per select; `NullSemantics.Filter` rewrites an `On`; a column read through the right side of a `Left` join is `MayBeNull`.
- **K10 Query surface** (public). `Darkraise.Data.Query.IIncludableQueryable<out TEntity, out TProperty> : IQueryable<TEntity>`; `DataQueryableExtensions.Include`, the two `ThenInclude` overloads, `AsSplitQuery`, `AsSingleQuery` (§3.1), each annotating `TEntity` as the existing operators do. Internal `IncludeNode` (`Query/IncludeTree.cs`: `RuntimeNavigation`/`RuntimeSkipNavigation`, filter operators, children), part of `ShapeKey`. The query layer receives splitting as `bool SplitQuery` (from `AsSplitQuery`/`AsSingleQuery` in Task 20; Task 23 adds the option's default), never the root enum (R8); `SplitQuery` is part of `ShapeKey`.
- **K11 Loader seam** (`Darkraise.Data.ChangeTracking.INavigationLoader`, R9): `IQueryable Query(InternalEntry entry, string navigation)`, `Task LoadAsync(InternalEntry entry, string navigation, CancellationToken cancellationToken)`; implemented by `Darkraise.Data.NavigationLoader(DbContext context)` and handed to the `StateManager` at context creation.
- **K12 Entries** (public, `Darkraise.Data.ChangeTracking`). `NavigationEntry` (`bool IsLoaded { get; set; }`, `Task LoadAsync(CancellationToken cancellationToken = default)`); `ReferenceEntry<TEntity, TProperty>` and `CollectionEntry<TEntity, TProperty>` derive from it with `IQueryable<TProperty> Query()` and `CurrentValue`; `EntityEntry<TEntity>.Reference<TProperty>(…)`, `.Collection<TProperty>(…)`.
- **K13 Relationship test models** (`tests/Darkraise.Data.Testing/Model/Relationships/RelationshipModel.cs`, namespace `Darkraise.Data.Testing.Model.Relationships`, public; its own namespace because `Darkraise.Data.Testing.Model` and `Darkraise.Data.Testing.Behaviour.Postgres` already declare `Note` and `Tag`: behaviour rows refer to K13 through `using Rel = Darkraise.Data.Testing.Model.Relationships;` and `Rel.<Type>`). Types: `Customer { int Id; string Name; ICollection<Order> Orders; Profile? Profile; Passport? Passport }`, `Order { int Id; int CustomerId; Customer Customer; decimal Total; DateTimeOffset PlacedOn; List<Line> Lines }`, `Line { int OrderId; int LineNo; Order Order; string Item }` (key `OrderId, LineNo`: identifying), `Profile { int CustomerId; Customer Customer; string Bio }` (key `CustomerId`: key-as-foreign-key one-to-one), `Passport { int Id; int CustomerId; Customer Customer; string Number }` (own key, unique foreign key: the one-to-one swap), `Note { int Id; Customer? Customer }` (shadow `CustomerId`), `Item { Guid Id; int CustomerId; Customer Customer; DateTimeOffset Stamp }` (generated timestamp), `Badge { int Id; Guid ItemId; Item Item }`, `Shipment { Guid Id; ICollection<Parcel> Parcels; Manifest? Manifest }`, `Parcel { Guid ShipmentId; int ParcelNo; Shipment Shipment }` (key `ShipmentId, ParcelNo`: `Guid` identifying), `Manifest { Guid ShipmentId; Shipment Shipment; string Text }` (key `ShipmentId`: `Guid` key-as-foreign-key), `Post { int Id; string Title; ICollection<Tag> Tags }`, `Tag { int Id; string Label; ICollection<Post> Posts }`, `Folder { int Id; int? ParentId; Folder? Parent; ICollection<Folder> Children }`, `Article { int Id; ICollection<Label> Labels }`, `Label { int Id; ICollection<Article> Articles }`, `ArticleLabel { int ArticleId; int LabelId; DateTimeOffset AddedOn }` (explicit join). Contexts, each naming its types by `Entity<T>()` (tables named after the types): `ShopContext` (`Customer`, `Order`, `Line`, `Profile`, `Passport`, `Note`, `Item`, `Badge`, `Shipment`, `Parcel`, `Manifest`), `BlogContext` (`Post`, `Tag`), `TaggedContext` (`Article`, `Label`, `ArticleLabel`, `UsingEntity<ArticleLabel>()`), `TreeContext` (`Folder`); each takes `DbContextOptions` so a row can build a `UseChainedSaves(false)` variant. Task 1 creates the classes, Task 5 the contexts; later tasks add members only.
- **K14 Messages** (exact texts, each a test assertion): `InvalidOperationException` `"EF.Property can only be used inside a LINQ query."`; `InvalidOperationException` `"The collection navigation {Type}.{Navigation} is read-only; give it a settable ICollection<T>."`; `InvalidOperationException` `"The collection navigation {Type}.{Navigation} is null and has no setter; initialise it in the class."`; save before I/O, `InvalidOperationException` `"The association between {Principal} and {Dependent} through {Navigation} has been severed, and the relationship is required."`; `InvalidOperationException` `"The save holds a cycle of required foreign keys: {path}; make one of them optional."` where `{path}` is each step `{DisplayName}.{Navigation}` joined by `" -> "`, starting at the first type in model order; `NotSupportedException` `"Collection navigations in queries arrive with epic 17."` (in the existing refusal form); `NotSupportedException` `"Include applies to the entity the query returns; the Select drops {Navigation}."`; `NotSupportedException` `"{Navigation} is included twice with different filters."`; model failures, each one line of `ModelBuildFailures` with a `Fix:`: ambiguous pairing (`"Fix: [InverseProperty] or HasOne/HasMany"`), undetermined one-to-one dependent (`"Fix: HasForeignKey<TDependent>"`), navigation to a type outside the model (`"Fix: add a DbSet<T> property or call modelBuilder.Entity<T>()"`), join table collision (`"Fix: UsingEntity(\"Name\")"`).

## Assumptions (evidence)

- Typed navigation accessors build under NativeAOT through a two-level generic visitor (spec §5, a 2026-12-06 probe not kept) — unverified in the module; Task 1 verifies it with the data test app's publish.
- A PostgreSQL `WITH` chain's members share one snapshot, its foreign-key checks run at the statement's end, a trigger-suppressed insert counts 0, and a chain inside `BEGIN` rolls back fully (spec §5 second assumption; partly probed 2026-12-06 on postgres-14.25 and 18.7) — unverified for the R2 and R7 cases; Task 2 verifies them.
- EF Core 10 behaviours R5, R6, R13 and R25 are from Fable's knowledge, not EF Core's source — unverified; Task 2 confirms them against `Microsoft.EntityFrameworkCore` 10.0.15 and `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 (`tools/data/efcore-inventory/EfCoreInventory.csproj`, read 2026-12-06).
- The scratch EF Core project restores those packages from nuget.org — unverified on this host today; Task 2 verifies it; without network the task records the four answers as `unconfirmed` and they become rulings.
- `SaveExecutor.SaveCoreAsync` chooses `RunAloneAsync` from `commands.Count == 1`, and `EntriesOf` maps a failure to a single entry the same way (`src/Darkraise/Data/SaveExecutor.cs`, round 2 report, read 2026-12-06); Task 16 keeps a chain off both.
- `StateManager.Transition` indexes an entry by the key it holds when tracked, and `AcceptSaved` re-keys only entries outside the index (`src/Darkraise/Data/ChangeTracking/StateManager.cs`, round 2 report, read 2026-12-06); Tasks 10 and 11 depend on it.
- `SlotWalker` makes a set inside a lambda a value slot and `ExpressionTranslator` refuses `IQueryable` slots (`src/Darkraise/Data/Query/ValueSlots.cs`, `ExpressionTranslator.cs`, round 2 report, read 2026-12-06); Task 19 adds the `DbSet<T>` case.
- The data pool steps use `--minimum-expected-tests 238` (`.github/workflows/portable-tests.yml`) and the Windows dispatch `152` (`.github/workflows/ci.yml`), read 2026-12-06; Task 28 raises them by the rows added.
- The full core suite last passed in 966 s (`.dforge/suites.tsv`, 2026-12-06), so the task check is the full suite every three tasks.

## Task index

1. Navigation accessors through the two-level visitor
2. Chain and EF Core 10 probes
3. Relationship builders and configuration
4. Entity type names and navigation discovery
5. Relationship conventions and model failures
6. Shadow properties in the model
7. Shadow values in the tracker
8. Many-to-many join entities
9. Foreign keys and join tables in EnsureCreated
10. Fix-up by foreign key
11. Graph tracking
12. Change detection of navigations
13. Delete behaviours and severed relationships
14. Save ordering and cycles
15. Round trip per dependency level
16. PostgreSQL chained saves
17. Joins in the SQL tree
18. Navigation access and EF.Property in queries
19. LINQ joins
20. Include surface and the include tree
21. Single-query Include
22. Filtered Include
23. Split queries
24. Explicit loading
25. Behaviour rows: saving graphs
26. Behaviour rows: queries and loading
27. Gate check and the NativeAOT app
28. README, porting guide, CLAUDE.md and CI floors

---

### Task 1: Navigation accessors through the two-level visitor

**Files:**
- Create: `src/Darkraise/Data/Metadata/NavigationAccessors.cs`
- Modify: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs` (the visitor interfaces and `Accept`)
- Create: `tests/Darkraise.Data.Testing/Model/Relationships/RelationshipModel.cs` (K13 classes, no contexts yet)
- Modify: `tests/Darkraise.Data.Testing/LocalChecks.cs` (a `navigation-accessors` server-less row)
- Test: `tests/Darkraise.Tests/Data/Model/NavigationAccessorTests.cs`

**Interfaces:**
- Consumes: `RuntimeEntityType<TEntity>` (existing).
- Produces: K4, K13 (classes).

**Items:** 11
**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `NavigationAccessorTests::Reference_accessor_reads_and_writes` (unit): given `Order` and `Customer` entity types and the accessor built for `Order.Customer`, `Set(order, customer)` then `Get(order)` returns the same instance; fails today because `NavigationAccessor` does not exist.
- `NavigationAccessorTests::Missing_collection_is_created_by_declared_type` (unit, theory over `ICollection<T>`, `ISet<T>`, `HashSet<T>`, `IEnumerable<T>`, `IReadOnlyCollection<T>`, `IList<T>`, `List<T>`): `Add(entity, member)` on a null property creates `HashSet<T>` with `ReferenceEqualityComparer.Instance` for the first five and `List<T>` for the last two, and `Members` then yields the member once (A27).
- `NavigationAccessorTests::Initialised_getter_only_collection_is_used_in_place` (unit): `Add` on a `{ get; } = new List<Order>()` property adds to that object.
- `NavigationAccessorTests::Read_only_collection_throws_at_first_add` (unit): an `Array.Empty<Order>()` assigned to an `IEnumerable<Order>` navigation makes `Add` throw `InvalidOperationException` with K14's read-only message naming `Customer.Orders`; a null get-only collection throws K14's null message.
- `LocalChecks` row `navigation-accessors`: the same reference set and `ICollection`/`List` creation, run by `BehaviourSuiteTests` and natively by `darkraise-data-tests`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~NavigationAccessorTests"`
Expected: FAIL (build error: `NavigationAccessor` not found).

- [ ] **Step 3: Implement**

1. `IRelatedTypeVisitor<TEntity>` with `void Visit<[DAM] TRelated>(RuntimeEntityType<TRelated> related) where TRelated : class`, and on `RuntimeEntityType` an abstract `AcceptRelated<TEntity>(IRelatedTypeVisitor<TEntity> visitor)` that `RuntimeEntityType<TRelated>` implements by calling `visitor.Visit(this)`. `RuntimeEntityType<TEntity>` builds an accessor for a `PropertyInfo` by passing a visitor generic over `TEntity` to the target type's `AcceptRelated` (decision 17); for a collection, the declared collection type picks `CollectionAccessor<TEntity, TRelated, TCollection>` through a closed switch over the seven supported generic definitions, each a generic method the visitor instantiates with its own type arguments (no `MakeGenericType`).
2. Getter and setter delegates come from `MethodInfo.CreateDelegate<Func<TEntity, T>>`/`<Action<TEntity, T>>` on the property's accessors (private and `init` setters included).
3. The collection rules and messages are K4 and K14; nothing else changes in `RuntimeEntityType`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then the NativeAOT publish of the data test app (Global Constraints) and `"$DATA_AOT/darkraise-data-tests"` with no server announced.
Expected: PASS; the publish has zero warnings; the native run reports `navigation-accessors` passed.

- [ ] **Step 5: Commit**

`git add` the five files; `git commit -m "feat(data): add typed navigation accessors"`.

### Task 2: Chain and EF Core 10 probes

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ChainProbes.cs` (server rows)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (list the rows)
- Create: `docs/dforge/notes/2026-12-06-data-relationships-efcore.md` (the EF Core 10 answers)

**Interfaces:**
- Consumes: none.
- Produces: the four EF Core 10 answers the Global Constraints name, read by Tasks 5, 9, 12 and 13.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Write the failing test**

Server rows in `ChainProbes` (raw SQL through the driver, each in a transaction rolled back at the end), each asserting what spec §5's second assumption states:
- `ChainProbes.UpdateOfRowInsertedInSameStatement`: `WITH c0 AS (INSERT … RETURNING "Id"), c1 AS (UPDATE … WHERE "Id" = (SELECT "Id" FROM c0) RETURNING 1) SELECT (SELECT count(*) FROM c1)` returns `0`.
- `ChainProbes.UniqueReleaseAndTakeInOneStatement`: an update releasing a unique value and an insert taking it, in one `WITH`, fails with SQLSTATE 23505 (the outcome R2's cut rule assumes); a success on either server is a contrary observation routed through Step 3.3's ruling path, not a changed assertion.
- `ChainProbes.TriggerSuppressedInsertCountsZero`: with a `BEFORE INSERT` trigger returning `NULL`, a chained insert's `count(*)` column is `0` and a dependent `INSERT … SELECT … FROM c0` inserts nothing.
- `ChainProbes.FailedCheckRollsBack`: inside `BEGIN`, a chain whose update counts 0, then `ROLLBACK`, leaves no row of the chain (`SELECT count(*)` is 0).

Fails today because the rows do not exist (`BehaviourRegistration` fails on an unlisted method once they are written).

- [ ] **Step 2: Run test to verify it fails**

Run: `SRV=$(mktemp)`, `python3 tools/data/servers.py up --out "$SRV"`, then `DARKRAISE_DATA_SERVERS="$SRV" DARKRAISE_DATA_TESTS=ChainProbes systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~BehaviourSuiteTests"`
Expected: FAIL until the rows are listed and written.

- [ ] **Step 3: Implement**

1. Write the four rows and list them in `BehaviourSuite.All` under `#if DATA_DRIVER_POSTGRES`.
2. EF Core 10 confirmations, in a scratch console project outside the repository (copy `tools/data/efcore-inventory/EfCoreInventory.csproj`'s package references; delete the project after): for an optional relationship configured `OnDelete(Cascade)`, removing the dependent from the principal's collection and calling `DetectChanges` gives the dependent state `Deleted` (R5); a nullable `int?` foreign key under a non-nullable reference navigation gives a required relationship and a `NOT NULL` column in `GenerateCreateScript()` (R6); an untracked entity with a set generated key, added to a tracked principal's collection, gets state `Modified` after `DetectChanges` (R13); `GenerateCreateScript()` writes `ON DELETE RESTRICT` for `ClientSetNull` and `ClientCascade`, nothing for `NoAction` and `ClientNoAction` (R25).
3. Record each answer, the EF Core and Npgsql versions and the exact observed output in the notes file. An answer that differs from the spec is a ruling: amend the spec section and this plan's affected task through `scripts/plan-amend`, and add the porting row Task 28 writes.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; then `python3 tools/data/servers.py down`.
Expected: PASS on postgres-14 and postgres-18; the notes file holds four answers.

- [ ] **Step 5: Commit**

`git add` the two test files and `git add -f` the notes file; `git commit -m "test(data): probe chained statements and EF Core"`.

### Task 3: Relationship builders and configuration

**Files:**
- Create: `src/Darkraise/Data/Metadata/Builders/RelationshipBuilders.cs` (the five public builders)
- Create: `src/Darkraise/Data/Metadata/Builders/RelationshipConfiguration.cs`, `src/Darkraise/Data/Metadata/DeleteBehavior.cs`
- Modify: `src/Darkraise/Data/Metadata/Builders/EntityTypeBuilder.cs`, `EntityConfiguration.cs`, `src/Darkraise/Data/ModelBuilder.cs`
- Test: `tests/Darkraise.Tests/Data/Model/RelationshipBuilderTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K1 (`DeleteBehavior`), K2.

**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `RelationshipBuilderTests::Fluent_calls_record_configuration` (unit, theory): each chain of §3.1 (`HasOne(o => o.Customer).WithMany(c => c.Orders).HasForeignKey(o => o.CustomerId).IsRequired().OnDelete(DeleteBehavior.Restrict).HasConstraintName("FK_x")`; `HasMany(c => c.Orders).WithOne()`; `HasOne(c => c.Profile).WithOne(p => p.Customer).HasForeignKey<Profile>("CustomerId")`; `HasMany(p => p.Tags).WithMany(t => t.Posts).UsingEntity("PostTags")`; `UsingEntity<ArticleLabel>()`) records one `RelationshipConfiguration` with exactly those values; fails today because the members do not exist.
- `RelationshipBuilderTests::Named_types_join_the_model_list` (unit): `HasOne<Customer>()` and `UsingEntity<ArticleLabel>()` add `Customer` and `ArticleLabel` to `ModelBuilder`'s named types as `Entity<T>()` does (R17).
- `RelationshipBuilderTests::Property_by_name_records_a_property` (unit): `Property<int?>("CustomerId").HasColumnName("cust")` records a `PropertyConfiguration` named `CustomerId` with no `PropertyInfo`.
- `RelationshipBuilderTests::Public_types_are_experimental` (unit): each new public type carries `[Experimental("DRDATA001")]` and `DeleteBehavior`'s values are EF Core's in EF Core's order (`ClientSetNull` = 0 … `ClientNoAction` = 6).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RelationshipBuilderTests"`
Expected: FAIL (build errors).

- [ ] **Step 3: Implement**

1. K1 `DeleteBehavior` in `Darkraise.Data.Metadata` with XML docs; K2 builders returning `this`/the next builder as EF Core's do; anonymous-type `HasForeignKey` raises IL2026 at the call site exactly as the anonymous `HasKey` does (copy its `RequiresUnreferencedCode` message form).
2. `Property<TProperty>(string)` reuses `PropertyBuilder<TProperty>` over a `PropertyConfiguration` keyed by name; a name that matches a CLR property configures it.
3. No convention reads the configuration yet (Task 5).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and `tools/warnings.sh core src/Darkraise/Data`.
Expected: PASS; no new warning.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add relationship builders"` with the six files.

### Task 4: Entity type names and navigation discovery

**Files:**
- Create: `src/Darkraise/Data/Metadata/RuntimeRelationships.cs` (K3 types)
- Modify: `src/Darkraise/Data/Metadata/RuntimeEntityType.cs`, `RuntimeModel.cs`, `src/Darkraise/Data/ModelConventions.cs`
- Test: `tests/Darkraise.Tests/Data/Model/NavigationDiscoveryTests.cs`

**Interfaces:**
- Consumes: K4 (Task 1).
- Produces: K3 (types, `Name`, `DisplayName`, `Navigations` before pairing).

**Items:** 11
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `NavigationDiscoveryTests::Entity_and_collection_properties_are_navigations` (unit, test-local classes declared in the test file: `Buyer { int Id; ICollection<Purchase> Purchases }`, `Purchase { int Id; int BuyerId; Buyer Buyer }`): a model naming both by `Entity<T>()` lists `Buyer.Purchases` (collection) and `Purchase.Buyer` (reference) in `Navigations` with accessors, and no column for either; fails today because the build reports them as unsupported column types.
- `NavigationDiscoveryTests::Navigation_to_a_type_outside_the_model_fails` (unit): `Purchase` alone fails the build with exactly one line, naming `Purchase.Buyer` and holding K14's "outside the model" Fix.
- `NavigationDiscoveryTests::Computed_getter_is_not_a_navigation` (unit): `public Customer? Buyer => Customer;` builds and is neither a column nor a navigation (R16); a get-only auto-property `public Customer Owner { get; }` fails with the no-setter line.
- `NavigationDiscoveryTests::Names_order_the_model` (unit): `Name` is `FullName`, `DisplayName` is `ClrType.Name`; two classes `A.Item` and `B.Item` with different `ToTable` names build and the dump lists them by full name; existing `RuntimeModelTests` dump expectations stay byte-identical (A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~NavigationDiscoveryTests|FullyQualifiedName~RuntimeModelTests"`
Expected: FAIL (new tests).

- [ ] **Step 3: Implement**

1. K3 types with relationships empty; `ModelConventions.Build` gains a second stage that runs after every entity type's properties and key exist (today each entity finishes alone) and classifies navigation properties by §3.2 "Which properties are navigations" and R16.
2. `RuntimeModel` orders by `Name` (ordinal) and keeps `FindEntityType(Type)` for application types (Task 9 switches the messages to `DisplayName`).
3. Failures join `ModelBuildFailures` in its existing one-line form.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Model"`.
Expected: PASS, the existing model tests unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): discover navigations in the model"` with the five files.

### Task 5: Relationship conventions and model failures

**Files:**
- Create: `src/Darkraise/Data/RelationshipConventions.cs` (steps 1 to 8 of §3.2)
- Modify: `src/Darkraise/Data/ModelConventions.cs`, `src/Darkraise/Data/Metadata/RuntimeModel.cs` (dump lines)
- Modify: `tests/Darkraise.Data.Testing/Model/Relationships/RelationshipModel.cs` (K13 contexts)
- Test: `tests/Darkraise.Tests/Data/Model/RelationshipConventionTests.cs`

**Interfaces:**
- Consumes: K2 (Task 3), K3 (Task 4).
- Produces: K3 foreign keys, navigations paired, keys inside foreign keys not generated (R3).

**Items:** 1
**Depends on:** Task 2, Task 3, Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `RelationshipConventionTests::One_to_many_by_convention` (unit): among `ShopContext`'s relationships, the one over `Order.CustomerId` → `Customer` is required with `Cascade`, index `IX_Order_CustomerId` and constraint name `FK_Order_Customer_CustomerId` (A1, model half).
- `RelationshipConventionTests::Foreign_key_name_forms` (unit, theory): each step 3 form (`CustomerId`, `CustomerID`, `BuyerId` for navigation `Buyer`, composite prefixes in key order) is found; none present declares shadow `CustomerId`; with a nullable `Customer?` navigation it is nullable, optional, `ClientSetNull`; with a non-nullable navigation it is non-nullable, required, `Cascade`; a lone collection over a shadow key is optional and nullable (A2, R6).
- `RelationshipConventionTests::Annotations_and_fluent_precedence` (unit, theory): `[ForeignKey]` on navigation and on property, `[InverseProperty]`, `[Required]`, and each fluent form override convention, fluent over annotation (A2).
- `RelationshipConventionTests::One_to_one` (unit): `Customer.Profile`/`Profile.CustomerId` builds a unique foreign key and unique index, and `Profile`'s key `CustomerId` is not generated (R3); with no foreign-key property on either side the build fails with K14's `HasForeignKey<TDependent>` Fix (A4).
- `RelationshipConventionTests::Model_failures` (unit, theory over every §3.2 failure, the ones Task 4 and Task 8 own excepted): one `InvalidOperationException` line each with its `Fix:`, no key or row value in the text, and building a second instance of the same test-local failing context (one per failure, constructed with `DbContextOptions` as K13's contexts are) fails again (no partial model cached) (A3).
- `RelationshipConventionTests::Dump_prints_relationships` (unit): `ToDebugString()` prints one line per foreign key and navigation with columns, required, delete behaviour, constraint name, `shadow`, and the origin (critic M10).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~RelationshipConventionTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `RelationshipConventions.Apply(…)` runs §3.2 steps 1 to 8 in order, with R24's self-reference rules and R6's required rule (navigation nullability read through `NullabilityReader`, oblivious as nullable), precedence fluent over annotation over convention per facet, and Task 2's confirmed R6 answer.
2. Shadow foreign keys are declared here as `RuntimeProperty` with `IsShadow` (their binders come in Task 6; until then a model with a shadow key builds but cannot track).
3. The single-key generation convention skips a key property that is part of a foreign key (R3), for every kind it covers (`short`, `int`, `long`, `Guid`).
4. The dump lines and failure lines as K3/K14 state; models without navigations dump unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then the full `Darkraise.Tests.Data.Model` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): build relationships by convention"` with the five files.

### Task 6: Shadow properties in the model

**Files:**
- Modify: `src/Darkraise/Data/Metadata/ColumnBinders.cs`, `src/Darkraise/Data/Metadata/RuntimeEntityType.cs` (`Snapshot`/`Compare` with the shadow array), `src/Darkraise/Data/Metadata/EntityMaterializer.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ShadowPropertyTests.cs`

**Interfaces:**
- Consumes: K3 (`IsShadow`, Task 5).
- Produces: K5 metadata part: shadow binders over a `ScalarValue[]`, the `Snapshot`/`Compare` overloads with the shadow array (today's signatures kept), `MaterializeRow`. No `Metadata` type names a `ChangeTracking` type (layer table).

**Items:** 9
**Depends on:** Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ShadowPropertyTests::Shadow_binder_reads_and_writes_the_array` (unit): for `Note`'s shadow `CustomerId`, the binder writes 5 into a `ScalarValue[]` at `ShadowIndex` and reads it back; `Snapshot(note, shadow)` holds 5 and `Compare` after setting 6 marks `CustomerId` changed; fails today because shadow properties have no binder.
- `ShadowPropertyTests::Materializer_returns_shadow_values` (unit, `TestRowReader`): materializing `Note` returns `MaterializedRow` whose `Shadow` holds the `CustomerId` column's value (R21).
- `ShadowPropertyTests::Shadow_key_property_fails_the_build` (unit): `HasKey("Code")` with `Code` a shadow property fails with one line naming it (R21 candidate row).
- `SnapshotTests` and `AllocationTests` pass unchanged (the one-binder invariant, A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ShadowPropertyTests|FullyQualifiedName~SnapshotTests|FullyQualifiedName~AllocationTests"`
Expected: FAIL (new tests).

- [ ] **Step 3: Implement**

1. Shadow properties keep their place in `Properties` and bit space (§3.2); their binder reads and writes the shadow array at `ShadowIndex`; `Snapshot`/`Compare` take the array (null for a type with no shadow property).
2. `MaterializeRow` beside `Materialize`; no tracker code changes in this task, and no existing caller changes.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Guards` filter (layer table).
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): model shadow properties"` with the four files.

### Task 7: Shadow values in the tracker

**Files:**
- Modify: `src/Darkraise/Data/ChangeTracking/InternalEntry.cs` (`Shadow`)
- Modify (callers switch to the shadow overloads, one shape): `src/Darkraise/Data/ChangeTracking/EntityTracker.cs`, `src/Darkraise/Data/ChangeTracking/StateManager.cs`, `src/Darkraise/Data/DbSet.cs` (`FindAsync`), `src/Darkraise/Data/Query/EntityShaper.cs` (tracking materialize)
- Modify (the save writes and reads back shadow values, one shape): `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/ShadowTrackingTests.cs`

**Interfaces:**
- Consumes: K5 metadata part (Task 6).
- Produces: K5 `InternalEntry.Shadow`.

**Items:** 9
**Depends on:** Task 6
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ShadowTrackingTests::Shadow_value_lives_in_the_entry` (unit): `Add(note)`, the entry's `Shadow` slot set to 5, a scripted save, then a set to 6 makes `DetectChanges` mark `CustomerId` modified while the snapshot holds 5; fails today because entries hold no shadow values.
- `ShadowTrackingTests::Tracking_query_and_find_fill_the_entry` (unit, scripted source): a tracking query and `FindAsync` of `Note` put the read `CustomerId` into the new entry's `Shadow` (R21).
- `ShadowTrackingTests::Non_key_shadow_property_round_trips` (unit): `Property<string>("Origin")` on `Customer` is written by the insert and update commands `SaveCommandBuilder` builds and read back into the entry (A12, R21).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ShadowTrackingTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

`InternalEntry.Shadow` sized by the type's shadow count; `EntityTracker` bridges entries to the metadata calls as it does today for `Snapshot`; the save writes and reads back shadow values through the binders.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): track shadow values"` with the eight files.

### Task 8: Many-to-many join entities

**Files:**
- Create: `src/Darkraise/Data/Metadata/JoinRow.cs`
- Modify: `src/Darkraise/Data/RelationshipConventions.cs` (skip navigations), `src/Darkraise/Data/Metadata/RuntimeModel.cs`
- Test: `tests/Darkraise.Tests/Data/Model/ManyToManyModelTests.cs`

**Interfaces:**
- Consumes: K2, K3, K5.
- Produces: K6, K3 skip navigations.

**Items:** 5
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ManyToManyModelTests::Implicit_join_entity` (unit): `BlogContext`'s model holds join type `PostTag` (table `PostTag`, columns `PostsId`, `TagsId` held in the `JoinRow`, key `(PostsId, TagsId)`, two required `Cascade` foreign keys, index `IX_PostTag_TagsId`), `Post.Tags`/`Tag.Posts` as skip navigations, and `FindEntityType(typeof(JoinRow))` is null; neither key property is generated (A13, R3).
- `ManyToManyModelTests::UsingEntity_name_renames` (unit): `UsingEntity("PostTags")` gives table and `Name` `PostTags`.
- `ManyToManyModelTests::Explicit_join_entity` (unit): `TaggedContext`'s `UsingEntity<ArticleLabel>()` maps the skip navigations over `ArticleLabel` with its payload column `AddedOn`; a `TJoin` without exactly one foreign key to each side fails with one line.
- `ManyToManyModelTests::Two_implicit_relationships_between_one_pair` (unit): both default to `PostTag` and fail with K14's collision Fix; with `UsingEntity("Name")` on one they build, and the dump orders join types by `Name` among the application types' full names (R10).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ManyToManyModelTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. Two collection navigations paired with no foreign key between them make a skip pair (§3.3); the implicit join type is a `RuntimeEntityType<JoinRow>` whose binders read and write the `JoinRow` object's own value array (K6; not shadow properties), named per K6.
2. `UsingEntity<TJoin>` uses the configured or conventional foreign keys of `TJoin` to each side.
3. Table collision and duplicate-`Name` checks run over join types too.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Model` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): model many-to-many join entities"` with the four files.

### Task 9: Foreign keys and join tables in EnsureCreated

**Files:**
- Modify: `src/Darkraise/Data/Sql/DdlOperations.cs` (`ReferentialAction`, `AddForeignKeyOperation`), `src/Darkraise/Data/Sql/SqlDialect.cs`, `src/Darkraise/Data/SchemaOperations.cs`
- Modify (the `DisplayName` replace, one shape): `src/Darkraise/Data/ChangeTracking/StateManager.cs`, `src/Darkraise/Data/DbSet.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/SaveCommandBuilder.cs`, `src/Darkraise/Data/SaveExecutor.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/DdlGenerationTests.cs`, `tests/Darkraise.Tests/Data/Saving/SchemaOperationsTests.cs`

**Interfaces:**
- Consumes: K3, K6.
- Produces: `enum ReferentialAction { NoAction, Cascade, SetNull, Restrict }` and `sealed record AddForeignKeyOperation(SqlTable Dependent, string Name, IReadOnlyList<string> Columns, SqlTable Principal, IReadOnlyList<string> PrincipalColumns, ReferentialAction OnDelete) : DdlOperation`, both in `Darkraise.Data.Sql` (which may reference only `Drivers`); `SchemaOperations` (root) maps `DeleteBehavior` to it per Task 2's confirmed R25 answer (`Cascade`→`Cascade`, `SetNull`→`SetNull`, `Restrict`/`ClientSetNull`/`ClientCascade`→`Restrict`, `NoAction`/`ClientNoAction`→`NoAction`). The task also switches every message from `ClrType.Name` to `DisplayName` (one mechanical replace in `StateManager.cs`, `DbSet.cs`, `QueryTranslator.cs`, `SaveCommandBuilder.cs`, `SaveExecutor.cs`, `SchemaOperations.cs`; text identical for application types).

**Items:** 1
**Depends on:** Task 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `DdlGenerationTests::Foreign_key_operations` (golden, theory over the four `ReferentialAction`s, mapped from the seven `DeleteBehavior`s by `SchemaOperations`): the operation writes `ALTER TABLE "Order" ADD CONSTRAINT "FK_Order_Customer_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customer" ("Id")` followed by Task 2's confirmed clause (`ON DELETE CASCADE`, `ON DELETE SET NULL`, `ON DELETE RESTRICT` for `Restrict`, `ClientSetNull`, `ClientCascade`, nothing for `NoAction`, `ClientNoAction`); fails today because the operation does not exist.
- `SchemaOperationsTests::Relationships_create_after_tables` (unit): `Create(ShopContext model)` lists every `CREATE TABLE`, then the indexes (foreign-key indexes included), then one `AddForeignKeyOperation` per relationship; `BlogContext` includes table `PostTag` (A1 DDL half, A13); a model without relationships produces exactly today's list (A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DdlGenerationTests|FullyQualifiedName~SchemaOperationsTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `SchemaOperations.Create` appends the foreign keys after the indexes (decision 20); `Tables` includes join tables, so the existence check and `EnsureDeletedAsync`'s one `DROP TABLE` cover them.
2. The dialect writes the operation; the constraint and index names go through `IdentifierNames.Shorten` as today.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): create foreign keys in EnsureCreated"` with the ten files.

### Task 10: Fix-up by foreign key

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/RelationshipIndex.cs`, `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (`Transition`, `PrepareAddedKeys`, `AcceptSaved`)
- Test: `tests/Darkraise.Tests/Data/Saving/FixupTests.cs`

**Interfaces:**
- Consumes: K3, K4, K5.
- Produces: K7 (`RelationshipIndex`, `NavigationFixer.Tracked`, `KeysApplied`).

**Items:** 2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `FixupTests::Tracking_connects_both_ways_in_any_order` (unit, theory over orders-first and customers-first, through `Attach` and through a scripted tracking query): each `customer.Orders` holds exactly its tracked orders and each `order.Customer` its customer (A6); fails today because nothing connects them.
- `FixupTests::No_tracking_connects_nothing_tracked` (unit): an `AsNoTracking` query's orders are not added to tracked customers' collections (A6).
- `FixupTests::Pending_principal_key_keeps_the_dependent_unindexed` (unit): two new `Line`s under two new `Order`s with identity keys, connected by navigation only, `Add` without a key conflict; after a scripted save their keys hold the generated order ids and both are in the key index (R3).
- `FixupTests::Known_principal_key_is_copied_before_indexing` (unit): two new `Parcel`s (`ParcelNo` 1 and 1) added by navigation only under two tracked `Shipment`s with assigned `Guid` keys `g1` and `g2` track without a key conflict, with keys `(g1, 1)` and `(g2, 1)`; a new `Manifest` under `g1` has key `g1`; a new `Line` with `LineNo` 1 added to each of two tracked orders 10 and 11 gets keys `(10, 1)` and `(11, 1)` (R3, round 2).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~FixupTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `RelationshipIndex` per foreign key; `NavigationFixer.Tracked` runs when an entry starts being tracked (query, `FindAsync`, `Add`/`Attach`/`Update`, read-back): as a dependent, set its reference and add it to the principal's collection; as a principal, connect its tracked dependents (§3.4 Fix-up).
2. Before an entry is indexed, its foreign-key properties are set from a navigation-named principal whose key is assigned; when the principal's key is unassigned the entry stays outside the key index, entering it in `AcceptSaved`/`KeysApplied` (§3.4 "Keys that hold a pending value").
3. A navigation change that would change a key property of a tracked non-`Added` entry throws the existing key-changed failure.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): fix up navigations by foreign key"` with the four files.

### Task 11: Graph tracking

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/GraphWalker.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (`Track`), `src/Darkraise/Data/DbSet.cs`, `src/Darkraise/Data/DbContext.cs` (`Add`/`Attach`/`Update`/`Remove` and `Range` forms)
- Test: `tests/Darkraise.Tests/Data/Saving/GraphTrackingTests.cs`

**Interfaces:**
- Consumes: K7 (`NavigationFixer`), K6.
- Produces: K7 `GraphWalker`.

**Items:** 2, 5
**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `GraphTrackingTests::Add_walks_the_graph` (unit): `Add(customer)` with two new orders of two new lines each tracks seven `Added` entries (A5 tracker half); fails today because only the argument is tracked.
- `GraphTrackingTests::Attach_and_Update_follow_the_state_table` (unit, theory): reached untracked entities take the operation's state (`Attach` gives `Added` to an unassigned generated key), tracked ones keep theirs.
- `GraphTrackingTests::Failure_tracks_nothing` (unit): a graph with two different instances of one key throws the existing conflict and no entity of the walk is tracked.
- `GraphTrackingTests::Remove_of_untracked_attaches_first` (unit): `Remove(customer)` of an untracked customer with two loaded orders tracks the orders `Unchanged` and the customer `Deleted` (R12), before Task 13's behaviours apply.
- `GraphTrackingTests::Skip_collections_create_join_rows` (unit): `Add(post)` with two new tags creates two `Added` `PostTag` rows; `Attach` creates them `Unchanged` (R14).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GraphTrackingTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `GraphWalker` walks reference, collection and skip navigations depth-first under the concurrency detector, collecting before committing so a failure tracks nothing (§3.4 Graph tracking).
2. `Remove` of an untracked entity attaches its graph, then deletes it (R12); a tracked argument is deleted at once.
3. Join rows per R14's graph rules.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): track entity graphs"` with the five files.

### Task 12: Change detection of navigations

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/NavigationSnapshot.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (`DetectChanges`), `src/Darkraise/Data/ChangeTracking/NavigationFixer.cs`
- Test: `tests/Darkraise.Tests/Data/Saving/NavigationDetectionTests.cs`

**Interfaces:**
- Consumes: K7 (`NavigationFixer`, `GraphWalker`).
- Produces: K7 `NavigationSnapshot`, `ForeignKeyChanged`, `NavigationChanged`, `CollectionChanged`.

**Items:** 2
**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `NavigationDetectionTests::Each_navigation_change_is_reflected` (unit, theory, A7): setting `order.Customer` to another tracked customer; setting `order.CustomerId`; adding a new order to `customer.Orders`; removing an order from an optional relationship's collection; assigning an untracked new customer to `order.Customer` — after `DetectChanges`, the foreign keys, navigations, collections and states are those §3.4 states (the new customer `Added`), and the scripted save writes those rows; fails today because navigations are not compared.
- `NavigationDetectionTests::Navigation_wins_when_both_changed` (unit): `order.Customer = b` and `order.CustomerId = a.Id` in one step leave the foreign key `b.Id`.
- `NavigationDetectionTests::Discovered_entity_with_generated_key_set` (unit): an untracked order whose generated key holds a value, added to a tracked customer's collection, is tracked with the state Task 2 confirmed (`Modified` per R13).
- `NavigationDetectionTests::Skip_removal_deletes_the_join_row` (unit): removing a tag from `post.Tags` marks exactly that `PostTag` row `Deleted`; adding one creates an `Added` row (R14).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~NavigationDetectionTests|FullyQualifiedName~DetectionTests"`
Expected: FAIL (new tests); existing `DetectionTests` pass.

- [ ] **Step 3: Implement**

1. A snapshot of each reference (the object) and each collection (members by reference) is taken with the scalar snapshot; `DetectChanges` diffs them and calls the fixer (§3.4 Change detection bullets, R13 discovered-entity rule with Task 2's answer).
2. Severing is detected here and handed to `DeleteBehaviors.Severed` (Task 13); until Task 13 an optional severing nulls the foreign key.
3. A model without navigations allocates no snapshot (`AllocationTests` unchanged).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Model` filter (allocation tests).
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): detect navigation changes"` with the four files.

### Task 13: Delete behaviours and severed relationships

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/DeleteBehaviors.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/StateManager.cs` (the `Deleted` transition), `src/Darkraise/Data/SaveExecutor.cs` (the before-I/O check)
- Test: `tests/Darkraise.Tests/Data/Saving/DeleteBehaviorTests.cs`

**Interfaces:**
- Consumes: K7 (`NavigationFixer`, `Severed` call from Task 12).
- Produces: K7 `DeleteBehaviors`.

**Items:** 2
**Depends on:** Task 12
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

- `DeleteBehaviorTests::Remove_principal_by_behaviour` (unit, theory over the seven behaviours × required/optional, `SetNull` on required excluded as a model failure): `Cascade`/`ClientCascade` mark tracked dependents `Deleted` at once (an `Added` one detached, recursively); `SetNull`/`ClientSetNull`/`Restrict`/`NoAction` null an optional dependent's key and navigation (`Modified`) and leave a required one to fail at the save; `ClientNoAction` changes nothing (A8, A9, R5); fails today because `Remove` touches only its argument.
- `DeleteBehaviorTests::Severing_by_behaviour` (unit, theory): an optional relationship nulls the key except under `Cascade`/`ClientCascade` (with Task 2's confirmed R5 answer), which delete the dependent; a required one deletes the orphan under `Cascade`/`ClientCascade` and fails at the save under the other four, `ClientNoAction` included (A10).
- `DeleteBehaviorTests::Severed_required_fails_before_io` (unit, scripted source): the save throws K14's severed message naming `Order` and `Customer`, sends no statement (the script sees no message), and every entry, navigation and collection is unchanged (A10).
- `DeleteBehaviorTests::Cascade_marks_dependents_deleted` (unit): `Remove(customer)` with tracked orders under `Cascade` marks the orders `Deleted` at once (A8 tracker half; the save order is Task 14's test).
- `DeleteBehaviorTests::Messages_hold_no_values` (unit): with sensitive data logging off no message names a key value.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~DeleteBehaviorTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. §3.4's paragraph as amended by R5 and round 2: `PrincipalRemoved` on the `Deleted` transition, `Severed` from detection, `CheckBeforeSave` at the start of the save before any rent.
2. Under `ClientNoAction` a dependent whose principal is `Deleted` is sent as tracked (the one exception).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): apply delete behaviours"` with the four files.

### Task 14: Save ordering and cycles

**Files:**
- Create: `src/Darkraise/Data/SaveGraph.cs`
- Modify: `src/Darkraise/Data/SaveCommandBuilder.cs` (`ReadBackReference`s, `PrecedingCommands`)
- Test: `tests/Darkraise.Tests/Data/Saving/SaveOrderTests.cs`

**Interfaces:**
- Consumes: K3, K7.
- Produces: K8 `ReadBackReference`, `SaveCommand.References`/`PrecedingCommands`, `SaveGraph.Order`.

**Items:** 10
**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `SaveOrderTests::Principals_before_dependents` (unit, order of `SaveGraph.Order` over built commands): a new customer, its orders and their lines order customer, orders, lines; a dependent's delete precedes its principal's; a join row follows both inserts and precedes either delete; fails today because commands keep tracking order.
- `SaveOrderTests::Unrelated_rows_keep_todays_order` (unit): rows with no edge order deletes, updates, inserts, each in tracking order, identical to today's `SaveCommandBuilder` output (A26).
- `SaveOrderTests::Unique_index_release_before_take` (unit, theory over both tracking orders): moving a tracked `Passport` (own key, unique foreign key) to a new customer and adding a new `Passport` for the old customer orders the release before the take (A11, critic M1).
- `SaveOrderTests::Cycles` (unit): two new entities that require each other throw K14's cycle message naming both before any I/O; a cycle through an optional key inserts that dependent with the key `NULL` and adds one update after its principal's insert; a three-level new `Folder` tree orders parent before child (A11).
- `SaveOrderTests::Generated_keys_are_references` (unit): an order's `CustomerId` parameter whose customer is new records `ReadBackReference(customerCommand, idColumn)` instead of a value.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SaveOrderTests|FullyQualifiedName~SaveTests"`
Expected: FAIL (new tests).

- [ ] **Step 3: Implement**

1. Edges per §3.5 Order (critic M1's unique edge only when both values are known before the save); a stable topological sort keyed by (kind, tracking order).
2. Cycle breaking per §3.5 Cycles; a required cycle throws before I/O.
3. Generated values still reach entities only after the commit; the dependents' foreign keys, CLR and shadow, are applied with the keys (`NavigationFixer.KeysApplied`).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): order saves by dependency"` with the three files.

### Task 15: Round trip per dependency level

**Files:**
- Create: `src/Darkraise/Data/SaveLevels.cs`
- Modify: `src/Darkraise/Data/SaveExecutor.cs` (send batches by level, resolve references), `src/Darkraise/Data/DbContextOptions.cs`, `src/Darkraise/Data/PostgresContextOptionsBuilder.cs` (`UseChainedSaves`)
- Test: `tests/Darkraise.Tests/Data/Saving/SaveLevelTests.cs`

**Interfaces:**
- Consumes: K8 (`SaveGraph`, references).
- Produces: K8 `SaveLevels.Split`, `DbContextOptions.ChainedSaves`, public `UseChainedSaves`.

**Items:** 10
**Depends on:** Task 14
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `SaveLevelTests::Three_levels_three_batches` (unit, scripted source, `UseChainedSaves(false)`): saving a new customer with two orders of two lines sends three batches inside one `BEGIN`…`COMMIT`; each later batch's parameters hold the earlier batch's read-back values; afterwards every order's `CustomerId` is the customer's generated id and every line's key its order's (A5, chaining off).
- `SaveLevelTests::No_generated_value_is_one_batch` (unit): a graph whose keys are all assigned is one batch, as today.
- `SaveLevelTests::Failure_in_a_later_level_rolls_back` (unit): a failing second batch rolls back and leaves every entity, entry, navigation and collection as before the save.
- `tests/Darkraise.Tests/Data/Saving/OptionsTests.cs::Chained_saves_option` (unit): `UseChainedSaves()` defaults to true, `UseChainedSaves(false)` sets it false, and neither changes the model key.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SaveLevelTests|FullyQualifiedName~OptionsTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `SaveLevels.Split` places a referring command in a later batch than its source, within today's batch caps; before a batch is sent its references resolve against the staged read-backs.
2. `SaveExecutor` runs a multi-batch save in the save's transaction or the user transaction's savepoint as today; the provider-neutral path is used whenever the dialect does not chain or `ChainedSaves` is false.
3. `UseChainedSaves` (public, XML docs) on `PostgresContextOptionsBuilder`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): save a graph a level at a time"` with the five files.

### Task 16: PostgreSQL chained saves

**Files:**
- Create: `src/Darkraise/Data/SaveChain.cs`
- Modify: `src/Darkraise/Data/Sql/SqlDialect.cs` (`SupportsChainedSaves`, `GenerateChain`; `ChainMember` declared in `src/Darkraise/Data/Sql/SqlStatements.cs`), `src/Darkraise/Data/Providers/Postgres/PostgresSqlDialect.cs`, `src/Darkraise/Data/SaveExecutor.cs` (chains in the batch; never `RunAloneAsync`; `EntriesOf`)
- Test: `tests/Darkraise.Tests/Data/Saving/ChainedSaveTests.cs`, `tests/Darkraise.Tests/Data/Sql/PostgresStatementTests.cs`

**Interfaces:**
- Consumes: K8 (`SaveGraph`, `SaveLevels`, `ChainedSaves`).
- Produces: K8 `SaveChain.Build`, `GenerateChain`.

**Items:** 10
**Depends on:** Task 15
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `PostgresStatementTests::Chain` (golden, extend): a customer with two orders writes §3.5's one-row `WITH` statement exactly (each member's `count(*)` then its read-backs, in member order) (A22 golden).
- `ChainedSaveTests::Chain_is_one_batch_and_the_commit` (unit, scripted source): the A5 graph sends `BEGIN` with one batch then `COMMIT` (two round trips), never the lone-statement path, even when the chain is the save's only statement (R1).
- `ChainedSaveTests::Count_other_than_one_rolls_back` (unit, theory: an update member counting 0, an insert member counting 0): the save throws `DbUpdateConcurrencyException` naming that member's entry, sends `ROLLBACK`, and leaves every entity, entry, navigation and collection unchanged (A22, R1, R7).
- `ChainedSaveTests::Cut_rules` (unit, theory): an update of a row a member inserts is never a member; a unique-index edge between members cuts the chain; 1,000 members, 1,600 result columns, 65,535 parameters and the 8 MiB estimate each cut; a cut falls back to a later batch (R2, §3.5).
- `ChainedSaveTests::Return_value_sums_counts` (unit): `SaveChangesAsync` returns the sum of the members' counts and the other statements'.
- `ChainedSaveTests::Not_cached` (unit): a chain's text is not added to `StatementCache`.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ChainedSaveTests|FullyQualifiedName~PostgresStatementTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `SaveChain.Build` groups inserts and foreign-key updates connected by read-back references, under R2's two cut rules and §3.5's size cuts; each chain sits at its first member's place.
2. `GenerateChain` writes the one-row form (critic B1, R7); results are read per member with each member's own codec.
3. A save holding a chain always runs in the save's transaction or savepoint with every member check before the `COMMIT` or release (R1); `SaveCoreAsync`'s single-command choice and `EntriesOf` treat a chain as many commands; a server error inside a chain names the chain's entries.
4. Task 2's probe answers decide any difference; a contradiction is a ruling, not a workaround.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Saving` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): chain dependent inserts on PostgreSQL"` with the seven files.

### Task 17: Joins in the SQL tree

**Files:**
- Modify: `src/Darkraise/Data/Sql/SqlTree.cs`, `src/Darkraise/Data/Sql/SqlDialect.cs` (select writer), `src/Darkraise/Data/Query/NullSemantics.cs`
- Test: `tests/Darkraise.Tests/Data/Sql/SelectGenerationTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: K9.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `SelectGenerationTests::Generates_select_forms`**

- Rows: an `Inner`, a `Left` and a `Cross` `SqlJoinSource`, nested two deep, write `FROM "Order" AS "t0" INNER JOIN "Customer" AS "t1" ON "t0"."CustomerId" = "t1"."Id"` (and `LEFT JOIN … ON`, `CROSS JOIN`); a `SqlRowNumber` writes `ROW_NUMBER() OVER (PARTITION BY … ORDER BY …)`; an `On` holding a nullable comparison is rewritten by `NullSemantics.Filter`; a right-side column of a `Left` join is `MayBeNull`; fails today because the records do not exist. Existing rows stay byte-identical (A26).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SelectGenerationTests|FullyQualifiedName~NullSemanticsGoldenTests"`
Expected: FAIL (new rows).

- [ ] **Step 3: Implement**

K9 records and their writer; aliases stay unique per select.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add join sources to the SQL tree"` with the four files.

### Task 18: Navigation access and EF.Property in queries

**Files:**
- Create: `src/Darkraise/Data/EF.cs`
- Modify: `src/Darkraise/Data/Query/ExpressionTranslator.cs`, `src/Darkraise/Data/Query/QueryTranslator.cs`, `src/Darkraise/Data/Query/ShapeKey.cs`, `src/Darkraise/Data/Query/EntityShaper.cs` (a navigation as the element)
- Test: `tests/Darkraise.Tests/Data/Query/NavigationGoldenTests.cs`

**Interfaces:**
- Consumes: K3, K9.
- Produces: K5 `EF`; navigation joins reused by Tasks 19 and 21.

**Items:** 9
**Depends on:** Task 17
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `NavigationGoldenTests::Reference_navigation_joins` (golden): `Where(o => o.Customer.Name == name)` writes `INNER JOIN` for a required relationship and `LEFT JOIN` for an optional one, the join added once per navigation path per select (A14); fails today because a navigation member is refused.
- `NavigationGoldenTests::Null_comparison` (golden): `o.Customer == null` compares the foreign key; from the principal side the joined key.
- `NavigationGoldenTests::Navigation_as_element` (golden + `TestRowReader` shaping): `Select(o => o.Customer)` and `new { o, o.Customer }` shape an entity element, `null` when the joined key is `NULL` (A14, R18).
- `NavigationGoldenTests::EF_Property` (golden): `Where(o => EF.Property<int?>(o, "CustomerId") == id)` reads the column; two queries naming different properties produce different SQL; a non-constant name throws `NotSupportedException` before any I/O (A12, critic H1); `EF.Property<int>(note, "CustomerId")` outside a query throws K14's message.
- `NavigationGoldenTests::Refusals` (unit): `c.Orders.Any()`, `c.Orders.Count()`, `Select(c => c.Orders)` throw K14's epic 17 message, and `o.Customer == customer` throws `NotSupportedException`, each before a connection is rented (A16).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~NavigationGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. §3.6 Navigation access: the translator resolves a member chain through `RuntimeNavigation`s, adding a join per path per select with the kind §3.6 states.
2. `EF.Property`'s name is a constant and part of `ShapeKey`, never a slot.
3. Refusals in the existing `QueryTranslator.Refused` form.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Query` filter.
Expected: PASS, existing goldens unchanged.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate reference navigations"` with the six files.

### Task 19: LINQ joins

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (`Join`, `GroupJoin`, `SelectMany`, `DefaultIfEmpty`), `src/Darkraise/Data/Query/ValueSlots.cs` (the `DbSet<T>` slot), `src/Darkraise/Data/Query/ExpressionTranslator.cs`
- Test: `tests/Darkraise.Tests/Data/Query/JoinGoldenTests.cs`

**Interfaces:**
- Consumes: K9, Task 18's navigation joins.
- Produces: composite elements after a join, used by Task 21's refusal of Include on them.

**Items:** 4
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `JoinGoldenTests::Table_rows` (golden, theory over each row of §3.6's table, R25's `SelectMany(c => c.Orders.Where(…))` row included, skip navigations as two joins): the SQL each row states (A15 golden half); fails today because the operators are refused.
- `JoinGoldenTests::Composite_key_equality` (golden): an anonymous composite key compares each member with C# equality through `NullSemantics` (NULL equals NULL); a single key with `=` (R15).
- `JoinGoldenTests::Operators_after_a_join` (golden): `Where`, `OrderBy`, `Select`, `Skip`, `Take`, `Distinct` and a terminal over a joined element; an inner composed with other operators than `Where` becomes a derived table.
- `JoinGoldenTests::Captured_sets` (unit): a captured `DbSet<Order>` as a `SelectMany` inner translates as a root and a set of another context throws `InvalidOperationException` before any I/O; a captured composed query, a set typed `IQueryable<Order>`, and a `DbSet` slot inside `Where(c => ctx.Orders.Any(…))` keep today's refusal; two captured sources never share one SQL text (R4, A16).
- `JoinGoldenTests::Refusals` (unit): `GroupJoin` without the `SelectMany`, a `SelectMany` inner with `Take` throw `NotSupportedException` before a rent (A16).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~JoinGoldenTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

§3.6 LINQ joins and "Sets inside a lambda" as amended by R4 and round 2: the `DbSet<T>` slot is a root only as a `SelectMany` inner source; entities in a joined row are shaped and tracked one by one.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Query` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): translate LINQ joins"` with the four files.

### Task 20: Include surface and the include tree

**Files:**
- Create: `src/Darkraise/Data/Query/IncludeTree.cs`, `src/Darkraise/Data/Query/IIncludableQueryable.cs`
- Modify: `src/Darkraise/Data/DataQueryableExtensions.cs` (`Include`, `ThenInclude`, `AsSplitQuery`, `AsSingleQuery`), `src/Darkraise/Data/Query/ShapeKey.cs`
- Test: `tests/Darkraise.Tests/Data/Query/IncludeTreeTests.cs`

**Interfaces:**
- Consumes: K3.
- Produces: K10.

**Items:** 3
**Depends on:** Task 19
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `IncludeTreeTests::Merged_tree` (unit): `Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Orders).Include(c => c.Profile)` builds one tree with `Orders → Lines` and `Profile`; fails today because the operators do not exist.
- `IncludeTreeTests::Shape_key` (unit): two queries differing only in the include tree, or only in `AsSplitQuery()`, have different `ShapeKey`s (`SplitQuery` is part of it); filter values are slots (R25). Task 23 adds the option default's row.
- `IncludeTreeTests::Validation` (unit, theory): `Include(o => o.Total)`, an Include on a `Join`'s composite result, a navigation included with two different filters (K14), and an Include a later `Select` drops (K14) each throw `NotSupportedException` before a rent (A16, A30); `Include(c => c.Orders).CountAsync()` and the other scalar terminals ignore the include and send the SQL they send without it (A29).
- `SurfaceTests` row: the new public members carry `[Experimental("DRDATA001")]` and annotate `TEntity` as the existing operators do.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~IncludeTreeTests|FullyQualifiedName~SurfaceTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

§3.7 "Include and the result" and "Cache"; the tree attaches to the entity element and survives the operators §3.7 lists; translation of the tree comes in Task 21 (until then an Include on an entity query is refused with the existing unsupported-operator message, so no task in between ships a silent ignore).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): add Include and the include tree"` with the five files.

### Task 21: Single-query Include

**Files:**
- Modify: `src/Darkraise/Data/Query/QueryTranslator.cs` (include joins, ordering, wrapping), `src/Darkraise/Data/Query/EntityShaper.cs` (graph shaping), `src/Darkraise/Data/ContextLog.cs` (the multiple-collection Warning)
- Test: `tests/Darkraise.Tests/Data/Query/IncludeGoldenTests.cs`, `tests/Darkraise.Tests/Data/Query/IncludeShapingTests.cs`

**Interfaces:**
- Consumes: K10, K7 (`NavigationFixer`), Task 18's joins.
- Produces: the include shaper Task 22 and Task 23 extend.

**Items:** 3
**Depends on:** Task 20
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `IncludeGoldenTests::One_statement` (golden): `Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile)` writes one statement ordered by the query's orderings, customer key, order key, line key; a skip navigation include is a nested `INNER JOIN` inside the `LEFT JOIN`; `OrderBy(…).Skip(2).Take(3)` and `Distinct` wrap the root first; `FirstAsync` over a collection include wraps the root so its limit counts roots (A17, R18).
- `IncludeShapingTests::Tracking_graph` (unit, `TestRowReader`): each customer's `Orders` holds exactly its rows once, one object per key across the result, `IsLoaded` set on each loaded navigation (`InternalEntry.Loaded`, which this task produces), and the rows stream (a root completes when the next row's key differs) (A17, A18).
- `IncludeShapingTests::Skip_include_tracks_join_rows` (unit): a tracking `Include(p => p.Tags)` tracks each crossed `PostTag` row `Unchanged` and connects both ends; removing a tag from `post.Tags` then marks exactly that join row `Deleted` (§3.3, A13).
- `IncludeShapingTests::No_tracking_graph` (unit): the context tracks nothing afterwards, each collection holds each key once, a reference included from many rows is a new object per row, and the inverse of an included navigation is set (A18, R25).
- `IncludeShapingTests::Multiple_collection_warning` (unit): two collection includes at one level with no split behaviour log one Warning per shape naming the navigations and `AsSplitQuery` (critic M4).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~IncludeGoldenTests|FullyQualifiedName~IncludeShapingTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

§3.7 Single query and Shaping. Tracking shaping identity-resolves and lets the fixer fill navigations; no-tracking shaping builds the graph itself.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Query` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): load includes in one statement"` with the five files.

### Task 22: Filtered Include

**Files:**
- Modify: `src/Darkraise/Data/Query/IncludeTree.cs` (filter operators), `src/Darkraise/Data/Query/QueryTranslator.cs` (derived table with `ROW_NUMBER()`)
- Test: `tests/Darkraise.Tests/Data/Query/IncludeGoldenTests.cs`

**Interfaces:**
- Consumes: K9 `SqlRowNumber`, K10, Task 21's include translation.
- Produces: none.

**Items:** 7
**Depends on:** Task 21
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `IncludeGoldenTests::Filtered` (golden): `Include(c => c.Orders.Where(o => o.Total > t).OrderBy(o => o.PlacedOn).Skip(1).Take(2))` writes a derived table numbering rows with `ROW_NUMBER() OVER (PARTITION BY "CustomerId" ORDER BY "PlacedOn", "Id")` and keeps `rn > $n AND rn <= $m`, with `t`, `1` and `2` as parameters (A19); operators out of the order `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take` throw `NotSupportedException`; fails today because a filtered include is refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~IncludeGoldenTests"`
Expected: FAIL (new row).

- [ ] **Step 3: Implement**

§3.7 Filtered include (decision 14).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): filter included collections"` with the three files.

### Task 23: Split queries

**Files:**
- Create: `src/Darkraise/Data/SplitQueryExecutor.cs`
- Modify: `src/Darkraise/Data/ContextQueryProvider.cs`, `src/Darkraise/Data/DbContextOptions.cs` and `PostgresContextOptionsBuilder.cs` (`UseQuerySplittingBehavior`), `src/Darkraise/Data/QuerySplittingBehavior.cs` (create, K1)
- Test: `tests/Darkraise.Tests/Data/Query/SplitQueryTests.cs`

**Interfaces:**
- Consumes: K10, Task 21's shaper.
- Produces: K1 `QuerySplittingBehavior`, K8 `QuerySplitting`.

**Items:** 8
**Depends on:** Task 22
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `SplitQueryTests::Statements` (golden): `AsSplitQuery()` with two collection includes writes three statements: the root with its reference includes ordered by the query's orderings then root key, then per collection include the root's source, predicate, ordering and page (a derived table when paged) joined to the collection, ordered by the root and parent keys (A20); fails today because `AsSplitQuery` is ignored.
- `SplitQueryTests::Option_and_override` (unit): `UseQuerySplittingBehavior(SplitQuery)` makes it the default, `AsSingleQuery()` overrides it, and a query with no collection include is one statement either way.
- `SplitQueryTests::Option_default_is_in_the_shape` (unit): two contexts of one model, one with `UseQuerySplittingBehavior(SplitQuery)`, run the same include query; the first sends three statements and the second one, though they share the shape cache (the effective `SplitQuery` value is in `ShapeKey`; R25).
- `SplitQueryTests::Buffers_and_assembles` (unit, scripted source): each statement's rows are read to the end before the next is sent; `ToListAsync` and `AsAsyncEnumerable` return the graph the single query returns (A20); a retry repeats the whole operation.
- `SplitQueryTests::Orphan_rows_are_discarded` (unit): a collection row whose parent is not loaded is not tracked, and one Debug line gives the count (critic M3).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~SplitQueryTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

§3.8 (decision 15); the query layer receives the effective behaviour as a value (R8).

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and the `Darkraise.Tests.Data.Query` filter.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): run split queries"` with the six files.

### Task 24: Explicit loading

**Files:**
- Create: `src/Darkraise/Data/ChangeTracking/NavigationEntries.cs` (K12), `src/Darkraise/Data/ChangeTracking/PropertyEntry.cs`, `src/Darkraise/Data/NavigationLoader.cs`
- Modify: `src/Darkraise/Data/ChangeTracking/EntityEntry.cs` (`Property(string)`), `EntityEntryOfTEntity.cs` (`Reference`, `Collection`), `src/Darkraise/Data/DbContext.cs` (hands `NavigationLoader` to the state manager)
- Test: `tests/Darkraise.Tests/Data/Saving/ExplicitLoadingTests.cs`

**Interfaces:**
- Consumes: K7, K10, K11.
- Produces: K5 `PropertyEntry`, K11, K12.

**Items:** 6
**Depends on:** Task 23
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ExplicitLoadingTests::Load_reference_collection_and_skip` (unit, scripted source): `Entry(order).Reference(o => o.Customer).LoadAsync()`, `Entry(customer).Reference(c => c.Profile).LoadAsync()` (principal side of a one-to-one: queries `Profile` by the customer's key), `Entry(customer).Collection(c => c.Orders).LoadAsync()` and `Entry(post).Collection(p => p.Tags).LoadAsync()` send the expected statement, track, fix up and set `IsLoaded`; `Reference(…).CurrentValue` returns and sets the reference and `Collection(…).CurrentValue` the collection object; `Query()` composes with `Where` and runs (A21); fails today because the members do not exist.
- `ExplicitLoadingTests::Load_rules` (unit): a second `LoadAsync` once `IsLoaded` sends nothing; a detached entry throws `InvalidOperationException`; an added order with a `null` foreign key sends nothing and sets `IsLoaded`; an added order whose `CustomerId` names an existing customer sends a query (A21, R20).
- `ExplicitLoadingTests::Property_entry` (unit): `Entry(note).Property("CustomerId")` reads and sets the shadow value, with `OriginalValue` and `IsModified` after an accepted save (A12).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~ExplicitLoadingTests"`
Expected: FAIL.

- [ ] **Step 3: Implement**

§3.9 and its seam (R9): the context hands `NavigationLoader` to the state manager; loads run under the concurrency detector, retries and log as any query.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command and `tools/warnings.sh core src/Darkraise/Data`.
Expected: PASS; no new warning; the layer guard passes.

- [ ] **Step 5: Commit**

`git commit -m "feat(data): load navigations explicitly"` with the six files.

### Task 25: Behaviour rows: saving graphs

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/Relationships.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`
- Modify: `tests/Darkraise.Data.Testing/Model/Relationships/RelationshipModel.cs` (a trigger and a `UseChainedSaves(false)` variant of each context)

**Interfaces:**
- Consumes: Tasks 5 to 16.
- Produces: none.

**Items:** 1, 2, 5, 9, 10
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Server rows against postgres-14 and postgres-18. Each save row is listed twice in `BehaviourSuite.All`: `Relationships.<Name>` with the default options and `Relationships.<Name>.RoundTrip` building the same K13 context with `UseChainedSaves(false)` (one method taking the options variant), so the counts `Data runs agree` and Task 28's floors read include both:
- `Relationships.GraphInsert` (A5): the seven-entity graph saves, keys flow, identity and `Guid` (`Item`/`Badge`) variants; with mixed `int` identity, `Guid` keys and a generated timestamp (A22).
- `Relationships.Fixup` (A6), `Relationships.NavigationChanges` (A7).
- `Relationships.Cascade` (A8: tracked and server `ON DELETE CASCADE`), `Relationships.SetNullAndRestrict` (A9), `Relationships.Severed` (A10).
- `Relationships.Cycles` (A11: optional cycle, required cycle refused, `Folder` tree, one-to-one swap in both orders).
- `Relationships.ShadowKeys` (A12 save half), `Relationships.ManyToMany` (A13: implicit, renamed, explicit with payload, two new tags with a new post, identifying and key-as-foreign-key dependents with identity keys (`Line`, `Profile`) and `Guid` keys (`Parcel`, `Manifest`), existing orders each gaining a line, a tracking query of posts with their tags tracking the join rows `Unchanged`, and a join-row save failure naming the join entity `PostTag`, not `JoinRow`).
- `Relationships.ChainFailures` (A22: an update member matching no row, a foreign-key violation with the chain's `Entries`, a trigger-suppressed insert; after each nothing of the chain is on the server and the same save succeeds once the cause is removed).
- `Relationships.ForeignKeyViolation` (§3.11: 23503 as `DbUpdateException`).

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the server rows as Global Constraints state, `DARKRAISE_DATA_TESTS=Relationships`.
Expected: FAIL until written.

- [ ] **Step 3: Implement**

Write and list the rows; any failure they expose is fixed in the task that owns the behaviour (cite it in the commit), not worked around in the row.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; `python3 tools/data/servers.py down`.
Expected: PASS on both servers, both paths (A23 JIT half).

- [ ] **Step 5: Commit**

`git commit -m "test(data): add relationship saving rows"` with the three files.

### Task 26: Behaviour rows: queries and loading

**Files:**
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/RelationshipQueries.cs`, `tests/Darkraise.Data.Testing/Query/JoinOracle.cs`
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs`

**Interfaces:**
- Consumes: Tasks 18 to 24.
- Produces: none.

**Items:** 3, 4, 6, 7, 8
**Depends on:** Task 25
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Server rows against postgres-14 and postgres-18:
- `RelationshipQueries.NavigationJoins` (A14), `RelationshipQueries.JoinForms` (A15: every §3.6 row against `JoinOracle`'s LINQ to Objects over the same seeded rows, NULL keys and a composite key with a NULL member on both sides included).
- `RelationshipQueries.Include` (A17, A18), `RelationshipQueries.FilteredInclude` (A19, against the oracle per customer), `RelationshipQueries.SplitQuery` (A20), `RelationshipQueries.ExplicitLoading` (A21), `RelationshipQueries.ShadowKeyQuery` (A12 query half).

Fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the server rows, `DARKRAISE_DATA_TESTS=RelationshipQueries`.
Expected: FAIL until written.

- [ ] **Step 3: Implement**

Write the rows and the oracle; fixes go to the owning task's code as in Task 25.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command; `python3 tools/data/servers.py down`.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "test(data): add relationship query rows"` with the three files.

### Task 27: Gate check and the NativeAOT app

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Query/GateCheckTests.cs`

**Interfaces:**
- Consumes: Tasks 16 to 24.
- Produces: none.

**Depends on:** Task 26
**Evaluation:** files 0 - spec 2 - coupling 1 - risk 1 = 4

- [ ] **Step 1: Extend the test `GateCheckTests::Every_value_is_a_parameter`**

- Rows for every new statement form (navigation and LINQ joins, single, split and filtered includes, explicit loads, the chained save): no generated text carries a value of the application; every value is a parameter and the only literals are the module's (A24); fails today because the forms are not enumerated by the check.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~GateCheckTests"`
Expected: FAIL for any form whose text inlines a value (the fault the rows catch, for example a `ROW_NUMBER()` bound or a filtered-include constant written as a literal); `Every_golden_family_is_enumerated` fails until the new golden families are listed. Rows that pass at once are recorded as passing.

- [ ] **Step 3: Implement**

Fix any leak in the owning code. Then the NativeAOT publish of the data test app (Global Constraints) with zero warnings, and its run against both servers: totals equal the JIT run's (`tools/ci-summary.py --same-counts` over the two TRX files) (A25); `ReflectionFallbackTests` and the G2, G3, G4 guards pass with no new allow-list entry.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, the publish, the native run with `DARKRAISE_DATA_SERVERS`, and the `Darkraise.Tests.Data.Guards` filter.
Expected: PASS; equal counts.

- [ ] **Step 5: Commit**

`git commit -m "test(data): extend the gate check to joins"` with the changed files.

### Task 28: README, porting guide, CLAUDE.md and CI floors

**Files:**
- Modify: `src/Darkraise/Data/README.md`, `src/Darkraise/Data/PORTING.md`, `CLAUDE.md`
- Create: `tests/Darkraise.Data.Testing/Behaviour/Postgres/ReadmeRelationships.cs` (the `relationships`, `include`, `explicit-loading` samples, three server rows)
- Modify: `tests/Darkraise.Data.Testing/BehaviourSuite.cs` (lists the three rows as the existing README rows are listed)
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (test-count floors)

**Interfaces:**
- Consumes: everything above.
- Produces: none.

**Depends on:** Task 27
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Model/ModelDocumentationTests.cs::Readme_relationship_samples_equal_their_tests` (new, beside `Readme_model_sample_equals_the_check`, over `relationships`, `include`, `explicit-loading`) and `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` (its existing guard rows over the new inventory lines): the README samples equal their test bodies between `// README:<name>` and `// README:end` (A28); the porting guard tests pass with every inventory row for a member this epic offers moved to `supported` or `different` and §3.12's difference rows present (Task 2's answers included); fails today because the samples and rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Documentation|FullyQualifiedName~Porting"`
Expected: FAIL.

- [ ] **Step 3: Implement**

1. README `## Relationships` and the `## Queries` additions per §3.12, including split-query consistency, filtered-include extra tracked rows, and drop-and-recreate for databases created before relationships (critic N2).
2. PORTING.md rows per §3.12; CLAUDE.md's data Architecture entry names the relationship, Include and explicit loading types.
3. Raise `--minimum-expected-tests` in `portable-tests.yml` (238) and `ci.yml` (152) by the rows Tasks 1, 2, 25, 26 and this task's three README rows added (Task 1's `navigation-accessors` is server-less), counted from the JIT run's TRX; raise the Windows no-server floor and its comment (`ci.yml`: "the app runs its 11 server-less rows", `--minimum-expected-tests 11`) and CLAUDE.md's "11 passed server-less rows" to 12.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 command, then the Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

`git commit -m "docs(data): document relationships"` with the nine files.
