# Data module architecture: module layout, driver contract, model and query pipeline — design

**Written 2026-11-29.** Data programme epic 4 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R1, R2 and R9),
after the NativeAOT spike (that spec's §12). darkraise-framework at `bdd6206d`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-architecture` (§3.12).

**Depth:** full — risk, new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-29).

1. **Process.** The full dforge flow for this epic, with the spike before this spec (handoff of 2026-11-28: "Owner
   chose: full dforge flow for the architecture epic, and the spike BEFORE the architecture spec").
2. **What the epic delivers.** Asked: spec only, spec plus guard tests, or spec plus compiled contracts. Answer:
   **"Spec plus guard tests (Recommended)"** — this document, an empty `src/Darkraise/Data` with its README, and
   tests that enforce R1 and R2 from the first type on. Contracts are fixed here as signatures and first compiled
   by the PostgreSQL driver and entity model epics.
3. **Projection warnings.** Asked how to treat the IL2026 warnings that anonymous-type and property-initializer
   projections raise in the application's own code. Answer: **"Support all, document it (Recommended)"** — every
   projection form of R24 is supported; the porting guide names constructor and record projections as the
   zero-warning form and says the other two need IL2026 suppressed on the method that holds them; the test app and
   the sample use constructor projections plus one suppressed anonymous-type case.
4. **Synchronous operations.** Answer: **"Async only (Recommended)"** — the base has no synchronous I/O. A
   synchronous terminal operator or enumeration throws `NotSupportedException` naming the asynchronous method, and
   R20's `Find` is `FindAsync` only.
5. **Media harnesses.** Asked whether data epics 7 to 9 wait for the media programme's gates and NativeAOT matrix
   epics. Answer: **"Build the small part now (Recommended)"** — fuzz targets and benchmark rows register on the
   harnesses already on `master`; the data test app gets its own CI job; the data gates are declared in
   `docs/dforge/gates.md`; the media epics absorb or extend these when they land.
6. **Driver API.** Asked: internal drivers (recommended), a public native driver API, or `System.Data.Common`
   drivers. Answer: **"Public native driver API"** — the driver contract is public and documented (connection,
   command, typed row reader, batch), so an application can use a driver without the ORM.

Proposed by the author, asked at the spec review:

7. **Auto-property sets** (§3.5): a set declared `{ get; set; }` works only when `OnModelCreating` names its entity
   type with `Entity<T>()`; otherwise the context fails at startup naming the property and both fixes. The spike
   showed no way to create such a set under NativeAOT without a generator.
8. **Root exception name** (§3.8): `DatabaseException`, not R4's `DataException`, which is also
   `System.Data.DataException`.
9. **Branch base** (§3.12): `docs/data-programme` is not merged into `master`, and the standing rule forbids
   cutting new work off a stale `master`.

10. **How tasks are verified** (§3.12): programme constraint 5 says every build and test is a CI push. On 2026-11-29
    the owner changed that for the media programme (builds and filtered tests on the dev host under a memory cap,
    one CI push at the end of an epic). Proposed: the data programme follows the same rule.

Early CI: asked at the spec review (decision 10).

Finish and worktree follow the repository's standing rules (`CLAUDE.md`: keep the branch at the end of a plan; one
worktree per epic) and were not asked.

Finish: keep

Worktree: worktree

## 1. Goal

Fix, before any data code exists, the structure every later data epic builds inside: where each kind of code
lives and what it may reference, the contract between the ORM and the drivers, how entity types are reached without
a generator, how a LINQ query becomes SQL and rows become objects, and how failures surface. And make the two rules
that are cheapest to break silently, R1 and R2, fail a test from the first type added.

## 2. Scope

In: the architecture record R9 asks for (§3.1 to §3.11 and §3.13); `src/Darkraise/Data/README.md`; the guard tests of §3.10
with their fixtures; the `CLAUDE.md` entries for the module.

Out: every runtime type of the module. No driver, model, context or query code is written here (epics 10 to 15),
nor CI database services (6), the NativeAOT test app (7), the gate declarations (8) or benchmark rows (9); §3.11
only states what decision 5 means for them. Member lists of the contracts below are fixed by the epic that first
compiles them, inside the rules given here.

## 3. Design

### 3.1 Namespaces and layering

Everything is under `src/Darkraise/Data`, namespace by folder:

| Namespace | Holds | May reference, besides the BCL |
|---|---|---|
| `Darkraise.Data.Drivers` | the public driver contract (§3.2), `ScalarKind`, limits, the exception family, the connection pool | `Darkraise.Logging` |
| `Darkraise.Data.Drivers.Postgres`, `.MySql`, `.SqlServer`, `.Sqlite` | one driver each: protocol, authentication, TLS, value codecs | `Drivers` |
| `Darkraise.Data.Sql` | the SQL tree, `SqlDialect`, SQL and DDL generation | `Drivers` |
| `Darkraise.Data.Metadata`, `.Metadata.Builders` | the runtime model, the typed accessors, `EntityTypeBuilder<T>`, `PropertyBuilder<T>` | `Drivers` |
| `Darkraise.Data.ChangeTracking` | `EntityEntry`, the identity map, snapshots | `Metadata` |
| `Darkraise.Data.Query` | LINQ translation, parameter extraction, the SQL cache, row shapers | `Metadata`, `Sql`, `Drivers`, `ChangeTracking` |
| `Darkraise.Data.Providers` | the abstract provider the context talks to: its source, dialect and type mapping | `Drivers`, `Sql`, `Metadata`, `Query` |
| `Darkraise.Data.Providers.Postgres`, `.MySql`, `.SqlServer`, `.Sqlite` | one provider each: its dialect, type mapping and DDL | `Providers` and what it may reference; its own driver |
| `Darkraise.Data` | `DbContext`, `DbSet<T>`, `DbContextOptions`, `ModelBuilder`, `DatabaseFacade`, `DataRegistration`, the async query extensions | every row above except the four driver and four provider namespaces; `Darkraise.DependencyInjection`, `Darkraise.Logging` |
| `Darkraise.Data.Migrations` | D7 | fixed by its epic |

Rules the table implies, each checked by §3.10:

- A namespace references only what its row lists (and itself). In particular a driver or provider never references
  another driver or provider, and nothing below `Darkraise.Data` references it.
- `Darkraise.Data` never references a driver or provider namespace. The one exception is the type that holds a
  provider's `Use<Provider>(...)` extension: it is declared in namespace `Darkraise.Data` (so ported code needs no
  extra `using`), lives in the provider's folder, is named `<Provider>DbContextOptionsExtensions`, and is the only
  code that mentions that provider. An application that calls one `Use…` method therefore reaches one provider, and
  the others are unreachable and trimmed (R1). No type enumerates providers: no provider enum, no connection-string
  scheme switch.
- The module references nothing else in core: not `Darkraise.DataProvider`, `Darkraise.Entities` or
  `Darkraise.Business` (programme non-goal: the existing data projects are untouched).
- Type names follow EF Core's (`DbContext`, `DbSet<T>`, `ModelBuilder`, `EntityEntry`, `EntityTypeBuilder<T>`) and
  so do their namespaces' last segments (`ChangeTracking`, `Metadata.Builders`), so that porting is mostly replacing
  `Microsoft.EntityFrameworkCore` with `Darkraise.Data`.
- Every public type of the module carries `[Experimental("DRDATA001")]` until R43 removes it.

### 3.2 Driver contract

Public, asynchronous only, and free of boxing: the supported scalar types are the closed list of R15, so the
contract has one member per type instead of `object`. All types are abstract classes in `Darkraise.Data.Drivers`
with `private protected` constructors: applications use them, only the four built-in drivers derive from them
(programme non-goal: no provider plug-in API).

```csharp
public abstract class DatabaseSource : IAsyncDisposable          // one per configuration; owns the pool (§3.9)
{
    public DatabaseLimits Limits { get; }                        // packet, row and field caps (R4)
    public abstract ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default);
}

public abstract class DatabaseConnection : IAsyncDisposable      // DisposeAsync returns it to the pool
{
    public abstract DatabaseCommand CreateCommand(string sql);
    public abstract DatabaseBatch CreateBatch();                 // several statements, one round trip (R14, R21)
    public abstract ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
}

public abstract class DatabaseCommand
{
    public abstract ParameterWriter Parameters { get; }
    public TimeSpan Timeout { get; set; }
    public abstract ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default);   // rows affected
    public abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default);
}

public abstract class ParameterWriter      // Add(bool), Add(int), … one overload per ScalarKind; AddNull(ScalarKind);
{ }                                        // AddArray<T>(ReadOnlySpan<T>) for the scalar arrays of R15

public abstract class RowReader : IAsyncDisposable
{
    public abstract ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default);
    public abstract ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default);
    public abstract int FieldCount { get; }
    public abstract bool IsNull(int ordinal);
    public abstract int GetInt32(int ordinal);                   // … one typed getter per ScalarKind
}

public abstract class DatabaseTransaction : IAsyncDisposable     // CommitAsync, RollbackAsync
{ }
```

- `ScalarKind` is the closed enum of R15's types: `Boolean`, `Int16`, `Int32`, `Int64`, `Single`, `Double`,
  `Decimal`, `String`, `Bytes`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`.
- A reader is reused for every row and allocates nothing but the values it returns (R14). `ReadAsync` completes
  synchronously while buffered rows remain.
- `IsolationLevel` is `System.Data.IsolationLevel`: it is in the shared framework, and EF Core code already uses it.
- Each driver adds its own public source and options types (`PostgresSource`, `PostgresSourceOptions`, built from an
  options object or a connection string) in its own namespace. Nothing in `Drivers` creates a source from a
  provider name.
- The contract is the first driver's to complete and the next three's to amend: each driver epic may change it
  through its own spec while the module is experimental. It freezes at R43.
- A `System.Data.Common` facade over this contract stays a candidate row.

### 3.3 Type mapping

One closed list, `ScalarKind`, runs through every layer, and each layer has exactly one place that switches on it:
the driver has one codec per kind, `RowReader` and `ParameterWriter` one member per kind, and the model one column
binder per kind and nullability (§3.4). Adding a type later is one enum member and the compile errors that follow.

A mapped property is described by its kind, nullability, column name, store type (from `HasColumnType`, else the
dialect's default for the kind and `HasMaxLength`) and one of three conversions: none, enum to its underlying
integer, enum to string. JSON is `String` with a JSON store type. Arrays exist only as parameters
(`collection.Contains(x)`). A property whose type maps to no kind fails at startup naming the entity and property
(R17). Custom converters and user-defined structs stay candidate rows.

### 3.4 Typed accessors

As the spike built them (programme spec §12): for each mapped property, the model creates once a
`Func<TEntity, TProperty>` and an `Action<TEntity, TProperty>` with `MethodInfo.CreateDelegate<T>()`, held by a
sealed column binder for that kind. A binder reads a column into an entity, writes a property into a parameter,
compares two entities' values and copies a value into a snapshot, each through the typed delegates and the typed
driver members, so no value of an R19 type is boxed on a per-row path (R2). An entity is created through
`Activator.CreateInstance<TEntity>()`.

- A non-nullable enum binds through delegates over its underlying integer type, with no registration.
- A nullable enum cannot (the runtime refuses the delegate). It binds typed when the model names the property with
  `Property(e => e.Status)`, whose generic call supplies the property type statically; otherwise it takes a boxed
  binder. Both are correct; the boxed one costs about 200 ns a row more. No other property of R19 is ever boxed.
- No generator. The delegate path costs about 90 ns a row over straight-line code for 11 columns; R8's rows decide
  whether that matters (programme constraint 2).

### 3.5 How entity types reach the module, and what the trimmer is told

Nothing in the module turns a runtime `Type` into generic code: no `MakeGenericType`, no `MakeGenericMethod`, no
`Activator.CreateInstance(Type)` (R2; the spike showed the last fails under NativeAOT). Every entity type arrives
through a generic call the application wrote:

- `DbSet<T>`, `DbContext.Set<T>()`, `ModelBuilder.Entity<T>()`, `FromSql<T>` and `SqlQuery<T>` annotate `T` with
  `DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)`. That is all the trimmer is told
  about an entity, and all the model uses.
- A context receives `DbContextOptions<TContext>`, whose type parameter is annotated `PublicProperties`. At startup
  the options object reads each public property of type `DbSet<…>`:
  - a property with a body (`public DbSet<Customer> Customers => Set<Customer>();`) is invoked once; the
    application's own `Set<Customer>()` call registers the type;
  - an auto-property (`{ get; set; }`) is assigned the set that `OnModelCreating` created through
    `Entity<Customer>()`. When no such call exists the context fails at startup with `InvalidOperationException`
    naming the property and both fixes (decision 7).
- A context built without `DbContextOptions<TContext>` has no property discovery: its entity types are those of
  `OnModelCreating` and of `Set<T>()` calls.
- The model is built once per options object, from conventions, data annotations and `OnModelCreating` (R18), with
  property lambdas resolved by reading their expression trees. Reflection runs then and never per row.
- A projected type is reached only through the query's expression tree, and the trimmer keeps only what that tree
  references. Projection code therefore uses only those members: a property-initializer projection uses the
  constructor and each initializer's setter, a constructor projection (record, anonymous type) the constructor
  alone.
- `decimal`'s operators are rooted with `[DynamicDependency(PublicMethods, typeof(decimal))]` on the query
  provider's constructor (programme spec §12 item 3).
- Suppressions: none. A later epic that needs an `UnconditionalSuppressMessage` adds it, with its justification, to
  the table in `src/Darkraise/Data/README.md` and to the guard test's list in one change (R2).

### 3.6 Query pipeline

`DbSet<T>` implements `IQueryable<T>` over the module's `IQueryProvider`, so queries are composed with
`System.Linq.Queryable` as in EF Core. One execution:

1. **Extract parameters and the shape key.** One walk of the tree replaces every value that is not a column
   (captured variables, constants, `Skip` and `Take` counts, the collection of `collection.Contains(x)`) with a
   parameter slot and computes a structural key from node kinds, methods, members and types. A captured variable is
   read with `FieldInfo.GetValue`; any other value expression is evaluated by compiling that subtree, which under
   NativeAOT is the interpreter. Whether each parameter's value is null is part of the key, because `= NULL` and
   `IS NULL` are different SQL.
2. **Look the key up** in the cache of the context's model: 1,024 entries by default, least recently used evicted.
   A hit skips steps 3 and 4 (R25).
3. **Translate** the tree to the SQL tree of `Darkraise.Data.Sql`. An expression with no translation throws
   `NotSupportedException` naming it, before any I/O (R24). Nothing is evaluated on the client.
4. **Generate** SQL text through the provider's dialect, and build the row shaper: column binders for an entity
   (through the identity map when tracking), `ConstructorInvoker` plus typed setters for an initializer projection,
   `ConstructorInvoker` with boxed arguments for a constructor projection, a typed getter for a scalar.
5. **Execute:** write the parameter values, run the command, shape each row.

- The interpreter is used for parameter values only, once per execution, in one type
  (`Darkraise.Data.Query.ParameterEvaluator`); no shaper is compiled from an expression.
- Asynchronous only (decision 4): `ToListAsync`, `FirstAsync`, `AsAsyncEnumerable` and the rest are extension
  methods on `IQueryable<T>` in `Darkraise.Data`, named as in EF Core. `IQueryable<T>.GetEnumerator` and
  `IQueryProvider.Execute`, which the synchronous `Queryable` operators call, throw `NotSupportedException` naming
  the asynchronous method.
- Building the tree itself costs the application about 42 µs for a six-predicate query and is outside the module; a
  build-once compiled-query API is a candidate row.

### 3.7 Context, saving, logging

Direction only; epic 12 specifies it. A context is scoped, not thread-safe (concurrent use throws,
R22), and holds a connection only while a command or a transaction is open. `SaveChangesAsync` detects changes by
comparing each tracked entity with its snapshot through the column binders, and sends the statements as one
`DatabaseBatch` in one transaction. Executed SQL is logged through `ISimpleLogger` at the context; parameter values
are logged only when the options ask for it (R5).

### 3.8 Error model

The module throws; it does not return result types. The API is shaped after EF Core's, and R4 and R13 require typed
exceptions. All of the module's own failures derive from `Darkraise.Data.Drivers.DatabaseException` (decision 8):

| Type | When |
|---|---|
| `DatabaseProtocolException` | bytes from a server or a file are malformed or exceed a cap of `DatabaseLimits` (R4) |
| `DatabaseServerException` | the server reported an error; carries SQLSTATE or the provider's code, severity and message (R13) |
| `DatabaseConnectionException` | connecting, TLS or authentication failed, or the connection broke |
| `DatabaseTimeoutException` | a command or a wait for a pooled connection timed out |
| `DbUpdateException` | `SaveChangesAsync` failed or a row count did not match; carries the entries (R21) |

Cancellation surfaces as `OperationCanceledException`, never wrapped. Programming errors keep their BCL types: an
invalid model or a missing set is `InvalidOperationException` at startup naming the entity and property (R17, R18),
an untranslatable expression `NotSupportedException` (R24), concurrent use of a context `InvalidOperationException`
(R22). No parser lets `IndexOutOfRangeException`, `OutOfMemoryException` or any other exception escape (R4); each
driver's fuzz target enforces it.

### 3.9 Pooling

One pool implementation in `Darkraise.Data.Drivers`, owned by each `DatabaseSource`; a driver supplies only how to
open, reset and test a connection. Minimum and maximum size, idle lifetime, state reset on return, eviction of
broken connections; waiters are served first come, first served and time out with `DatabaseTimeoutException`
(R16). There is no process-wide pool registry: two sources with equal options are two pools.

### 3.10 Guard tests

`tests/Darkraise.Tests/Data/Guards`. A scanner reads an assembly with `System.Reflection.Metadata` (types, base
types, fields, signatures, generic arguments and the member and type tokens in method bodies) and reports
violations of the rules below for the types a namespace filter selects. Two sets of tests use it:

- over `Darkraise.dll`, filtered to `Darkraise.Data` and `Darkraise.Data.*`: zero violations. Vacuous today, binding
  for every later epic;
- over fixture types in the test assembly that each break one rule, and fixtures that come close without breaking
  one: every planted violation is reported and nothing else is. This is what proves the scanner works while the
  module is empty.

| Rule | Requirement |
|---|---|
| G1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod` or `Activator.CreateInstance(Type, …)` | R2 |
| G2. `LambdaExpression.Compile` and `Expression<T>.Compile` only from `Darkraise.Data.Query.ParameterEvaluator` | §3.6 |
| G3. `PropertyInfo.GetValue`/`SetValue`, `FieldInfo.SetValue` and `MethodBase.Invoke` only from the types on a list in the test, each with its reason; the list starts empty and a later epic's spec adds to it | R2 |
| G4. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 |
| G5. The layer table of §3.1, including its one exception | R1 |
| G6. Every public type carries `[Experimental("DRDATA001")]` | §3.1 |
| G7. `Darkraise.dll` references only assemblies of the .NET shared framework | R1 |

R1's other halves are already enforced: no native import by `CorePortabilityTests`, zero warnings by the core
build (`TreatWarningsAsErrors`, AOT and trim analyzers). That an unselected provider is absent from a published
binary is proved by the test app of epic 7, not here.

The scanner is test code and may use reflection freely. If `feat/codec-architecture` has merged its architecture
test helper by the time the plan runs, the scanner extends that helper instead of duplicating it.

### 3.11 What decision 5 means for the later D1 epics

- **Epic 7** adds a CI job that publishes the data test app with NativeAOT for linux-x64 on the pool on every push,
  and for win-x64 on the hosted runner by dispatch. As of 2026-11-29 GitHub refuses hosted jobs on this account for
  billing, so the win-x64 half cannot run until the owner restores them.
- **Epic 8** declares the data gates in `docs/dforge/gates.md`.
- **Epic 9** adds rows to `tests/Darkraise.Benchmarks`; **each driver epic** adds its parser targets to
  `tests/Darkraise.Fuzzing`.

### 3.12 Delivery and testing

One plan on `feat/data-architecture` in the worktree `../darkraise-framework-data-architecture`, cut from `master`
once `docs/data-programme` is merged there (decision 9). It adds:

- `src/Darkraise/Data/README.md`: the module's status, the layer table, the rules of §3.5 and §3.10, the empty
  suppression table, and a pointer to this spec;
- `tests/Darkraise.Tests/Data/Guards`: the scanner, its fixtures and the tests;
- the Data entries of `CLAUDE.md` (project architecture and namespace conventions).

How each task is verified follows decision 10: either a filtered `tools/test.sh --project core` run on the dev host
under the memory cap with one CI push of the branch at the end, or a CI push per task. Either way the branch's last
commit passes the portable suite on the pool (Linux). The tests read metadata only and behave the same on every
platform, so this epic needs no Windows or macOS run.

### 3.13 What is ported from where

The module is a new implementation; nothing is transplanted wholesale (programme spec §1). Each epic may adapt code
from these origins and no others without the owner's ruling:

| Part | Origin | Licence | What is taken |
|---|---|---|---|
| Context, model building, conventions, LINQ translation rules (null semantics among them), SQL generation | EF Core 10 | MIT | API shapes and names, behaviour, algorithms; code adapted to typed accessors where EF Core generates code at run time |
| PostgreSQL driver | Npgsql 10 | PostgreSQL licence | message layouts, binary value formats, type identifiers, the SCRAM exchange |
| MySQL driver | MySqlConnector | MIT | handshake, authentication plugins, binary protocol |
| SQL Server driver | Microsoft.Data.SqlClient, and the published MS-TDS specification | MIT | token and type layouts, pre-login and login flow |
| SQLite engine | SQLite | public domain | file format, B-tree, pager, journal and VDBE behaviour |

A file that adapts code from an origin starts with `// Ported from <project> <version> (<licence>): <path>`, and
`THIRD-PARTY-NOTICES.md` gains that origin's notice in the same change (R6). The exact versions are named by the
epic that ports; epic 8 turns the header rule into a gate.

## Acceptance

A1. [test, high] Scanned with the filter `Darkraise.Data` and `Darkraise.Data.*`, `Darkraise.dll` has zero violations of rules G1 to G6.
A2. [test, neg, high] For each of G1 to G4, a fixture method in the test assembly that references one forbidden member (one fixture per member the rule names) is reported with its type, method and the member's name, and no other fixture is.
A3. [test, neg, high] Fixtures that use near neighbours of the forbidden members (`Type.GetGenericArguments`, `typeof(List<int>)`, `Activator.CreateInstance<T>()`, `PropertyInfo.Name`, `MethodInfo.CreateDelegate<T>()`, `ConstructorInvoker.Invoke`) are not reported.
A4. [test, high] A fixture named on G2's, G3's or G4's allow list is not reported for the member that list allows, and is still reported for any other rule it breaks.
A5. [test, neg, high] With fixture namespaces standing for the rows of §3.1, every reference the table does not allow is reported when made by a call in a method body; and for one such pair the reference is reported in each position it can take: base type, field type, method signature, generic argument, and in a method body a call, an object creation, a cast and a `typeof`.
A6. [test, high] Fixtures for every reference §3.1 allows, the `<Provider>DbContextOptionsExtensions` exception among them, are not reported; a second type in `Darkraise.Data` that references a provider namespace is.
A7. [test, neg, high] A public fixture type without `[Experimental("DRDATA001")]`, and one with a different diagnostic id, are reported by G6; a non-public one is not.
A8. [test, neg, high] G7 passes for `Darkraise.dll` and reports a planted assembly name that is not part of the shared framework.
A9. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings on the pool run.
A10. [demo, high] `src/Darkraise/Data/README.md` holds the layer table of §3.1, the rules of §3.5 and §3.10, an empty suppression table and the path of this spec, and `CLAUDE.md` lists the module and its namespaces.

## Riskiest assumption

That every entity type an application uses can be reached through a generic call the application itself wrote
(`Set<T>()`, `Entity<T>()`), so the module never has to build typed code from a runtime `Type`. If that fails for a
common shape, the design needs a generator after all.

Evidence: spike run 46173130088 (`feat/data-aot-spike` at `44c6a38b`, 2026-11-29, NativeAOT linux-x64). A set
declared with a getter that calls `Set<T>()` is found by invoking the getter and materializes rows, with no
warning; creating a set from its property's type fails with `MissingMethodException`. Runs 46171852043 and
46172100010 show the typed accessors, the translation and the projections working once the type is named
statically.

Not yet shown: assigning an auto-property the set that `Entity<T>()` created (it combines two things the spike ran
separately, a statically created generic object and `PropertyInfo.SetValue` at startup), and D3's case of an entity
type reachable only through a navigation property, which under this rule must also be named by `Entity<T>()` or a
set. Epic 11's first task verifies the first under NativeAOT before the rest of the model is built on it. Windows
is unverified for the whole spike (hosted runners refused for billing).
