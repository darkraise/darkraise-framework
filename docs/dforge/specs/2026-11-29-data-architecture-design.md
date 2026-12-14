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
   Note, 2026-12-04 (LINQ queries spec, decision 14): the behaviour suite holds two suppressed cases, one
   anonymous-type projection and one property-initializer projection, each in its own method carrying the IL2026
   suppression, because the initializer form raises the same warning and needs a server test too; this amends the
   decision's last clause.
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

Proposed by the author and answered by the owner at the spec review (2026-11-29):

7. **Auto-property sets** (§3.5): a set is declared with a getter that calls `Set<T>()`
   (`public DbSet<Customer> Customers => Set<Customer>();`). A set declared `{ get; set; }` that nothing assigned
   fails when the model of its context type is built, at the first use of the first context (§3.14), with
   `InvalidOperationException` naming the property and both fixes: that getter, or assigning the property from
   `Set<T>()` in the context's constructor. The spike showed no way to create such a set under NativeAOT without a
   generator. The alternative, which the first draft proposed, also accepts an auto-property whose entity type
   `OnModelCreating` names with `Entity<T>()`. The critic showed what that costs: a typed setter per property,
   built through a generic virtual call the spike never ran; an assignment per set on every context construction;
   and `OnModelCreating` running inside the base constructor of the first context, before the derived
   constructor's body. It can be added later without breaking an application, so it is not built ahead. Answer:
   **"Getter sets only (Recommended)"**.
8. **Root exception name** (§3.8): `DatabaseException`, not R4's `DataException`, which is also
   `System.Data.DataException`. Answer: **"DatabaseException (Recommended)"**.
9. **Branch base** (§3.12): `docs/data-programme` is merged into `master` before the plan's branch is cut, and
   `feat/data-architecture` is cut from that `master`; the standing rule forbids cutting new work off a stale
   `master`. Asked who merges. Answer: **"Claude fast-forwards master (Recommended)"** — locally in the primary
   checkout, with no push.
10. **How tasks are verified** (§3.12): programme constraint 5 says every build and test is a CI push. On 2026-11-29
    the owner changed that for the media programme (builds and filtered tests on the dev host under a memory cap,
    one CI push at the end of an epic). Answer: **"Follow the media rule (Recommended)"** — the data programme
    follows the same rule, and constraint 5 is amended.
11. **Nullable enums** (§3.4): a nullable enum property must be named with `Property(e => e.Status)`; otherwise the
    context fails at startup naming the entity, the property and that fix. R17 and R2 forbid the boxed path the
    spike left open (programme spec §12, Decisions), and the runtime offers no typed path without a call that names
    the property type. The alternative is the boxed binder, about 200 ns a row slower, with R17 and R2 amended to
    allow it. Answer: **"Fail at startup (Recommended)"**.
12. **When an untranslatable query fails** (§3.6): at execution, before any I/O, as in EF Core, and not "when the
    query is built" as R24 says. Translating in `IQueryProvider.CreateQuery` would translate every composition step
    on every execution and bypass the SQL cache (R25). R24 is amended to "when the query is executed, before any
    I/O". Answer: **"At execution (Recommended)"**.
13. **How the plan is executed.** `CLAUDE.md` says plans are executed subagent-driven through `/next-phase`, which
    is no longer installed; dforge 5.2 executes every plan inline. Answer: **"Inline, as dforge 5.2
    (Recommended)"**.
14. **Approval.** Answer: **"Approve and run unattended"**.

Early CI: none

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

In: the architecture record R9 asks for (§3.1 to §3.11 and §3.13 to §3.15); `src/Darkraise/Data/README.md`; the
guard tests of §3.10 with their fixtures; the `CLAUDE.md` entries for the module.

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
| `Darkraise.Data.Sql` | the SQL tree (queries, statements and DDL operations), the abstract `SqlDialect` and type mapping, and the generators that turn a tree into SQL and DDL text through a dialect | `Drivers` |
| `Darkraise.Data.Metadata`, `.Metadata.Builders` | the runtime model, the typed accessors, `EntityTypeBuilder<T>`, `PropertyBuilder<T>` | `Drivers` |
| `Darkraise.Data.ChangeTracking` | `EntityEntry`, the identity map, snapshots | `Metadata` |
| `Darkraise.Data.Query` | LINQ translation, parameter extraction, the SQL cache, row shapers | `Metadata`, `Sql`, `Drivers`, `ChangeTracking` |
| `Darkraise.Data.Providers` | the abstract provider the context talks to: it hands out a source, a `SqlDialect` and a type mapping, and implements none of them | `Drivers`, `Sql`, `Metadata`, `Query` |
| `Darkraise.Data.Providers.Postgres`, `.MySql`, `.SqlServer`, `.Sqlite` | one provider each: its `SqlDialect` subclass, its type mapping, its shared sources (§3.14) | `Providers` and what it may reference; its own driver |
| `Darkraise.Data` | `DbContext`, `DbSet<T>`, `DbContextOptions`, `ModelBuilder`, `DatabaseFacade`, `DataRegistration`, the async query extensions | every row above except the four driver and four provider namespaces; `Darkraise.DependencyInjection`, `Darkraise.Logging` |
| `Darkraise.Data.Migrations` | D7 | fixed by its epic |

Rules the table implies, each checked by §3.10:

- A namespace references only what its row lists (and itself), and a row's list includes whatever the namespaces
  it lists may themselves reference: a driver may log, and `ChangeTracking` may use `ScalarKind`. In particular a
  driver or provider never references another driver or provider, and nothing below `Darkraise.Data` references
  it.
- The model is turned into DDL operations in `Darkraise.Data` (`DatabaseFacade`, epic 14) and in `Migrations`;
  `Sql` turns operations into text and never sees a model.
- `Darkraise.Data` never references a driver or provider namespace. The one exception is the type that holds a
  provider's `Use<Provider>(...)` extension: it is declared in namespace `Darkraise.Data` (so ported code needs no
  extra `using`), lives in the provider's folder, is named `<Provider>DbContextOptionsExtensions`, references no
  provider or driver namespace but its own, and is the only code that mentions that provider. An application that
  calls one `Use…` method therefore reaches one provider, and the others are unreachable and trimmed (R1). No type
  enumerates providers: no provider enum, no connection-string scheme switch.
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

public abstract class DatabaseConnection : IAsyncDisposable      // DisposeAsync returns it to the pool (§3.9)
{
    public abstract DatabaseCommand CreateCommand(string sql);
    public abstract DatabaseBatch CreateBatch();                 // several statements, as few round trips as the protocol allows (R14, R21)
    public abstract ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
}

public abstract class DatabaseCommand
{
    public abstract ParameterWriter Parameters { get; }
    public TimeSpan? Timeout { get; set; }                       // null: the source default; TimeSpan.Zero: none
    public abstract ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default);   // rows affected
    public abstract ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default);
}

public abstract class ParameterWriter      // Add(bool), Add(int), … one overload per ScalarKind; AddNull(ScalarKind);
{ }                                        // AddNull(): a NULL whose type the server infers (a raw SQL hole);
                                           // AddArray<T>(ReadOnlySpan<T>) for the scalar arrays of R15

public abstract class RowReader : IAsyncDisposable
{
    public abstract ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default);
    public abstract ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default);
    public abstract int FieldCount { get; }
    public abstract string GetFieldName(int ordinal);
    public abstract int GetOrdinal(string name);
    public abstract long RecordsAffected { get; }                // the current statement's count, once its result is read
    public abstract long LastInsertId { get; }                   // MySQL's generated key, once its result is read; 0 otherwise
    public abstract bool IsNull(int ordinal);
    public abstract int GetInt32(int ordinal);                   // … one typed getter per ScalarKind
}

public abstract class DatabaseBatch        // Add(string sql) returns that statement's ParameterWriter;
{ }                                        // ExecuteAsync (the sum of the counts) and ExecuteReaderAsync: as few round trips as the protocol allows

public abstract class DatabaseTransaction : IAsyncDisposable     // CommitAsync, RollbackAsync
{ }
```

- A batch's results are stepped with `NextResultAsync`, and each statement's affected-row count is readable. A
  `DatabaseServerException` raised by a batch carries the zero-based index of the failing statement, which is what
  lets `SaveChangesAsync` name the failing entry (§3.15).
- `DatabaseConnection` has an internal `ExecuteScriptAsync(string sql)`: the simple-query protocol, any number of
  statements, the sum of every statement's count (a tag with no number counts 0); only a hole-less
  `ExecuteSqlRawAsync` uses it. The pool's internal `ClearIdle()` closes every idle connection, whatever the minimum
  size, before `EnsureDeletedAsync` drops a database (raw SQL and schema epic, 2026-12-05).

- `ScalarKind` is the closed enum of R15's types: `Boolean`, `Int16`, `Int32`, `Int64`, `Single`, `Double`,
  `Decimal`, `String`, `Bytes`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`.
- A reader is reused for every row and allocates nothing but the values it returns (R14). `ReadAsync` completes
  synchronously while buffered rows remain.
- `IsolationLevel` is `System.Data.IsolationLevel`: it is in the shared framework, and EF Core code already uses it.
  A level the server does not have throws `NotSupportedException` before any I/O.
- `CreateCommand(string sql)` takes the server's own SQL and placeholder syntax (`$1` for PostgreSQL) and never
  rewrites it; each driver's documentation names its syntax.
- Each driver adds its own public source and options types (`PostgresSource`, `PostgresSourceOptions`, built from an
  options object or a connection string) in its own namespace. Nothing in `Drivers` creates a source from a
  provider name.
- The contract is the first driver's to complete and the next three's to amend: each driver epic may change it
  through its own spec while the module is experimental. It freezes at R43.
- A `System.Data.Common` facade over this contract stays a candidate row.
- Note, 2026-11-30 (PostgreSQL driver spec §3.1, the first driver's amendments, applied above): `RowReader` gained
  `GetFieldName(int)`, `GetOrdinal(string)` and `RecordsAffected`; `DatabaseBatch.ExecuteAsync` returns the sum of
  its statements' counts; `DatabaseCommand.Timeout` is `TimeSpan?` (null uses the source's `Command Timeout`,
  `TimeSpan.Zero` means none). `DatabaseException` (§3.8) gained `IsTransient` (true only when the server did not
  apply the work and the cause can clear by itself: a socket-level connect failure, a pool timeout, a write that
  failed before the command was sent, 40001, 40P01, and at connect 53300, 57P01, 57P03; inside an explicit
  transaction it means the transaction is lost) and `OutcomeUnknown` (true when the connection broke, or a `FATAL`
  or `PANIC` error was read, after the command was written). `DatabaseServerException` exposes `SqlState`,
  `Severity`, `MessageText`, `Detail`, `Hint`, `Position`, `SchemaName`, `TableName`, `ColumnName`,
  `ConstraintName` and, for a batch, `StatementIndex`.
- Note, 2026-12-09 (MySQL driver spec §3.1, the second driver's amendments, applied above):
  `DatabaseServerException.ErrorNumber` (`int?`) is the server's error number (MySQL's error code; null for
  PostgreSQL); for MySQL, `SqlState` is the ERR packet's SQLSTATE, `Severity` is `ERROR`, and `Detail`, `Hint`,
  `Position`, `SchemaName`, `TableName`, `ColumnName` and `ConstraintName` are null. `RowReader.LastInsertId`
  (`long`) is the `last_insert_id` of the current statement's OK packet, 0 when it reported none and 0 before the
  statement's result is read to its end; for a multi-row `INSERT` the first generated value; a value above
  `long.MaxValue` makes the getter throw `InvalidCastException` naming `LastInsertId`; PostgreSQL returns 0. A batch
  takes as few round trips as the protocol allows, and its documentation states each driver's semantics after a failed
  statement: PostgreSQL skips the statements behind it and aborts the batch's implicit or explicit transaction; MySQL
  runs them, wrapping a batch of two or more outside an explicit transaction in a transaction of the driver's own
  that rolls back on a failure, and inside one leaving their undoing to the caller's savepoint or rollback.
  `StatementIndex` counts only the caller's statements. `MessageText` states each driver's redaction rule
  (PostgreSQL: SQLSTATE class 22; MySQL: every error but an allowlist whose messages name identifiers only), and
  `IsTransient`'s "inside an explicit transaction it means the transaction is lost" has one exception: after MySQL's
  1205 with `innodb_rollback_on_timeout` off the transaction survives and the caller rolls back before a replay.
  `MySqlSource`'s default `DatabaseLimits` sets `MaxColumns` to 4,096 (MySQL's per-table column limit); limits a
  caller passes are used as given; `MaxScramIterations` and `MaxArrayLength` do not apply to MySQL.
- Note, 2026-12-12 (SQL Server driver spec §3.1, the third driver's amendments, applied above): `ParameterWriter`'s
  documentation states each driver's placeholder: PostgreSQL `$1`…, MySQL `?`, SQL Server `@p0`, `@p1`, … in the
  order the values were added. `AddNull()` on SQL Server declares `nvarchar(4000)` (the server cannot infer a type
  from a null) and fails with error 257 against `binary`, `varbinary` and `rowversion` columns; `AddArray` throws
  `NotSupportedException` on MySQL and SQL Server. For SQL Server, `DatabaseServerException.ErrorNumber` is the error
  number, `SqlState` comes from a short table (2627, 2601, 547, 515 → `23000`; 1205, 3960 → `40001`; 2628, 8152 →
  `22001`; 8115 → `22003`; 245 → `22018`; 8134 → `22012`; any other number `HY000`; TDS carries no SQLSTATE),
  `Severity` is `FATAL` for class 20 and above and `ERROR` otherwise, and `Detail`, `Hint`, `Position`,
  `SchemaName`, `TableName`, `ColumnName` and `ConstraintName` are null; `MessageText` is null for every SQL Server
  error but an allowlist whose message arguments are identifiers only. `RowReader.LastInsertId` returns 0 for SQL
  Server (generated keys come back through `OUTPUT`), and `RowReader.RecordsAffected` is -1 for a result without a
  count. `BeginTransactionAsync` documents `Snapshot` as supported by SQL Server. `DatabaseBatch`'s remarks gain SQL
  Server's semantics: later calls run after one fails; outside a transaction the driver's own transaction makes the
  batch all-or-nothing; inside one the caller undoes them. `IsTransient` gains a second exception beside MySQL's
  1205: after SQL Server's 1222 (lock request timeout) the transaction survives unless `XACT_ABORT` is on, and the
  caller rolls back before a replay. `SqlServerSource`'s default `DatabaseLimits` sets `MaxColumns` to 4,096;
  `MaxScramIterations`, `MaxArrayLength` and `MaxMessageBytes` do not apply to SQL Server.

### 3.3 Type mapping

One closed list, `ScalarKind`, runs through every layer, and each layer has exactly one place that switches on it:
the driver has one codec per kind, `RowReader` and `ParameterWriter` one member per kind, and the model one column
binder per kind and nullability (§3.4). Adding a type later is one enum member and the compile errors that follow.

A mapped property is described by its kind, nullability, column name, store type (from `HasColumnType`, else the
dialect's default for the kind and `HasMaxLength`) and one of three conversions: none, enum to its underlying
integer, enum to string. JSON is `String` with a JSON store type. Arrays exist only as parameters
(`collection.Contains(x)`). A property whose type maps to no kind fails at startup naming the entity and property
(R17). `ModelBuilder`, in `Darkraise.Data`, resolves a default store type through the provider's type mapping when
the model is built. Custom converters and user-defined structs stay candidate rows.

### 3.4 Typed accessors

As the spike built them (programme spec §12): for each mapped property, the model creates once a
`Func<TEntity, TProperty>` and an `Action<TEntity, TProperty>` with `MethodInfo.CreateDelegate<T>()`, held by a
sealed column binder for that kind. A binder reads a column into an entity, writes a property into a parameter,
compares two entities' values and copies a value into a snapshot, each through the typed delegates and the typed
driver members, so no value of an R19 type is boxed on a per-row path (R2). An entity is created through
`Activator.CreateInstance<TEntity>()`.

- A non-nullable enum binds through delegates over its underlying integer type, with no registration.
- A nullable enum cannot (the runtime refuses the delegate). It binds typed when the model names the property with
  `Property(e => e.Status)`, whose generic call supplies the property type statically. A mapped nullable enum
  property the model does not name that way fails at startup with `InvalidOperationException` naming the entity,
  the property and that fix (decision 11). There is no boxed binder: R17 and R2 forbid one on a per-row path. The
  typed binder for a named nullable enum has not run yet (Riskiest assumption). If it fails under NativeAOT, the
  fallback is one registration per enum type through a generic virtual call, which the spike ran for a
  non-nullable enum, and still not the boxed binder.
- No generator. The delegate path costs about 90 ns a row over straight-line code for 11 columns; R8's rows decide
  whether that matters (programme constraint 2).

### 3.5 How entity types reach the module, and what the trimmer is told

Nothing in the module turns a runtime `Type` into generic code: no `MakeGenericType`, no `MakeGenericMethod`, no
`Activator.CreateInstance(Type)` (R2; the spike showed the last fails under NativeAOT). Every entity type arrives
through a generic call the application wrote:

- `DbSet<T>`, `DbContext.Set<T>()`, `ModelBuilder.Entity<T>()`, `FromSql<T>` and `SqlQuery<T>` annotate `T` with
  `DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)`. That is all the trimmer is told
  about an entity, and all the model uses.
- Application code that passes its own type parameter to one of those calls (a generic repository's `Set<T>()`)
  must put the same annotation on that parameter, or its publish reports IL2091. This is the second warning class
  ported code meets, after decision 3's; the porting guide (epic 15) gives the annotation to copy.
- A context receives `DbContextOptions<TContext>`, whose type parameter is annotated `PublicProperties`. When the
  model of a context type is built (§3.14), on the context whose operation started the build, each public
  property of type `DbSet<…>` is read once through `PropertyInfo.GetValue`, as the spike did:
  - a property with a body (`public DbSet<Customer> Customers => Set<Customer>();`) runs the application's own
    `Set<Customer>()` call, and the set it returns names the entity type;
  - an auto-property that the context's own constructor assigned from `Set<T>()` is read like a getter and
    accepted;
  - a property that returns null (an auto-property, `{ get; set; }`, that nothing assigned) fails with
    `InvalidOperationException` naming the property and both fixes (decision 7).

  That read is the module's one reflection invoke. It runs once per model built, and epic 11 adds the type that
  makes it to G3's list. When a context's runtime type is not the options' `TContext`, only `TContext`'s
  properties are discovered; options whose `TContext` is not the context's type or a base of it throw
  `InvalidOperationException` at the first operation.
- A set belongs to one context: `Set<T>()` creates that context's set of `T` on its first call and returns the same
  object afterwards. It never builds or changes a model (§3.14). Nothing in the module assigns a set to a property,
  so constructing a context runs no reflection.
- A context built without `DbContextOptions<TContext>` has no property discovery: its entity types are those
  `OnModelCreating` names.
- The model is built once per context type and provider (§3.14), from conventions, data annotations and
  `OnModelCreating` (R18), with property lambdas resolved by reading their expression trees. Model reflection runs
  then and never per context. What remains per execution and per row is named in §3.6.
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

1. **Find the shape.** One walk of the tree replaces every value that is not a column (captured variables,
   constants, `Skip` and `Take` counts, the collection of `collection.Contains(x)`) with a parameter slot and
   computes a structural key from node kinds, methods, members and types. The key finds the cached shape in the
   SQL cache (§3.14); a hit requires structural equality of the whole key, not equal hashes. The shape holds the
   parameter delegates: a captured variable is read with `FieldInfo.GetValue`, and any other value expression
   (`request.CustomerId`, `DateTime.UtcNow`) is compiled once, when the shape is first seen, into a delegate that
   takes the tree's closure objects as arguments, so a later execution only invokes it. Under NativeAOT that
   delegate is interpreted.
2. **Find the SQL text.** The parameter values are evaluated. Their null pattern (`= NULL` and `IS NULL` are
   different SQL), and the element count where a dialect has no array parameter and expands a collection into one
   placeholder per element, select one SQL text within the shape. A hit skips steps 3 and 4 (R25). The cache holds
   1,024 SQL texts by default, least recently used evicted; the limit counts texts, so one shape with many null
   patterns or element counts cannot grow without bound.
3. **Translate** the tree to the SQL tree of `Darkraise.Data.Sql`. An expression with no translation throws
   `NotSupportedException` naming it, before any I/O (R24). Nothing is evaluated on the client.
4. **Generate** SQL text through the provider's dialect, and build the row shaper: column binders for an entity
   (through the identity map when tracking), `ConstructorInvoker` plus typed setters for an initializer projection,
   `ConstructorInvoker` with boxed arguments for a constructor projection, a typed getter for a scalar.
5. **Execute:** write the parameter values, run the command, shape each row.

- The interpreter is used for parameter values only, in one type (`Darkraise.Data.Query.ParameterEvaluator`),
  which compiles a value expression once per cached shape; no shaper is compiled from an expression.
- R24 says an untranslatable expression throws "when the query is built". The module does not translate in
  `CreateQuery`: that would translate every composition step on every execution and bypass the SQL cache (R25).
  The throw comes at execution, before any I/O, as in EF Core (decision 12).
- A constructor projection (a record, an anonymous type) boxes each argument: about 4 times hand-written code for
  three columns, against about 1.4 times for an initializer projection (programme spec §12). R17's no-boxing rule
  covers entity paths; a constructor projection boxes, as that section recorded. Decision 3 names constructor and
  record projections as the zero-warning forms, so the porting guide states this cost beside that advice; an
  anonymous type materializes the same way and still raises IL2026.
- `DbSet<T>` and the query type do not declare `IAsyncEnumerable<T>`; `AsAsyncEnumerable()` returns one. A type
  that declared both it and `IQueryable<T>` would make `Where` and its siblings ambiguous between `Queryable` and
  .NET 10's `System.Linq.AsyncEnumerable`.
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
| `DbUpdateException` | `SaveChangesAsync` failed or a row count did not match; carries the entries (R21). It is declared in `Darkraise.Data`, because it refers to `ChangeTracking`, and a server error is its inner exception |

Cancellation surfaces as `OperationCanceledException`, never wrapped. Programming errors keep their BCL types: an
invalid model or a missing set is `InvalidOperationException` at startup naming the entity and property (R17, R18),
an untranslatable expression `NotSupportedException` (R24), concurrent use of a context `InvalidOperationException`
(R22). No parser lets `IndexOutOfRangeException`, `OutOfMemoryException` or any other exception escape (R4); each
driver's fuzz target enforces it.

### 3.9 Pooling

One pool implementation in `Darkraise.Data.Drivers`, owned by each `DatabaseSource`; a driver supplies only how to
open, reset and test a connection. Minimum and maximum size, idle lifetime, state reset on return, eviction of
broken connections; waiters are served first come, first served and time out with `DatabaseTimeoutException`
(R16). `Drivers` holds no pool registry: two sources an application creates with equal options are two pools.
The only shared lookup is a provider's `Use<Provider>(string)` (§3.14).

**Only an idle connection is handed out.** A connection comes back to the pool in a state the driver knows: idle,
or not idle because a command was cancelled or timed out part-way, a reader was not read to its end, or a
transaction was still open. A connection that is not idle is either brought to idle by its driver within a bound
of time and bytes (the rest of the result discarded, the cancellation acknowledged, the transaction rolled back)
or closed. It is never handed out as it is: the next caller would read the previous command's rows as its own.
Disposing a connection with an open reader or transaction falls under the same rule. The rule holds for one
holder too: a connection starts a command only when idle. `RowReader.DisposeAsync` brings its connection to idle
within the same bound or breaks it, and starting a command while a reader is open on that connection throws
`InvalidOperationException`. Epic 10's pool stress test (R16) covers a cancellation and a timeout in the middle of
a result, a disposal with an unread reader, a disposal inside a transaction, and a reader disposed early followed
by a command on the same connection inside a transaction, and asserts in each that the next command sees only its
own results.

**What the layer reports.** A driver logs connection, TLS and authentication failures and the pool logs opening,
closing and evicting a connection, through `ISimpleLogger`, without credentials (R5). A pool-wait timeout's
message names the source's host and database, the maximum size, the connections in use and the callers waiting.
Counters (`System.Diagnostics.Metrics`) for the pool and the SQL cache are epic 10's and epic 13's to decide.

### 3.10 Guard tests

`tests/Darkraise.Tests/Data/Guards`. A scanner reads an assembly through reflection (every position G5 lists),
extending the codec work's `IlTypeReferences` helper with a member-level walk, and reports violations of the rules
below for the types a namespace filter selects. Two sets of tests use it:

- over `Darkraise.dll`, filtered to `Darkraise.Data` and `Darkraise.Data.*`: zero violations. Vacuous today, binding
  for every later epic;
- over fixture types in the test assembly that each break one rule, and fixtures that come close without breaking
  one: every planted violation is reported and nothing else is. This is what proves the scanner works while the
  module is empty.

| Rule | Requirement |
|---|---|
| G1. No reference to `System.Reflection.Emit`, `Type.MakeGenericType`, `MethodInfo.MakeGenericMethod`, `Activator.CreateInstance(Type, …)` or `Type.GetType(string, …)` | R2 |
| G2. `LambdaExpression.Compile` and `Expression<T>.Compile` only from `Darkraise.Data.Query.ParameterEvaluator` | §3.6 |
| G3. `PropertyInfo.GetValue`/`SetValue`, `FieldInfo.SetValue`, `MethodBase.Invoke`, `ConstructorInfo.Invoke`, `MethodInvoker.Invoke`, `Delegate.DynamicInvoke` and `Type.InvokeMember` only from the types on a list in the test, each with its reason; the list starts empty and a later epic's spec adds to it | R2 |
| G4. `UnconditionalSuppressMessage` only on the members on a list in the test, which starts empty | R2 |
| G5. The layer table of §3.1, including its one exception, in every position metadata can hold a type: base type, implemented interface, field, property and event type, method signature, local variable, generic argument and constraint, catch clause, the member and type tokens of a method body, and custom attributes (the attribute's type, its `typeof` arguments, and any string argument that starts with `Darkraise.Data.`, which is how `DynamicDependency` names a type) | R1 |
| G6. Every top-level public type carries `[Experimental("DRDATA001")]`; a public nested type is covered by its declaring type's | §3.1 |
| G7. `Darkraise.dll` references only assemblies of the .NET shared framework: those whose file is in the directory of `typeof(object).Assembly.Location` in the framework-dependent test process | R1 |

A reference is attributed to its outermost declaring type, for the namespace filter and for the allow lists: a
nested type has no namespace of its own in metadata, and lambdas, async methods and iterators compile into nested
types. The compiler's own types, which it defines in the scanned assembly for nullable annotations, `u8` literals
and collection expressions, are not rows of the table and are not reported.

- Note, 2026-12-04 (LINQ queries spec §3.12): G3's member list gains `ConstructorInvoker.Invoke`, so its fixture
  moves from A3's near-neighbour fixtures (not reported) to G3's reported fixtures (A2). G3's list holds the query
  shapers that call it and `MethodInvoker.Invoke`: `Darkraise.Data.Query.NewShaper`1` and
  `Darkraise.Data.Query.InvokerBinding`, each with its reason.

Known limit: the scanner selects by namespace and cannot see folders. A type in `src/Darkraise/Data` declared
outside `Darkraise.Data.*` escapes every rule, and that is left to review.

R1's other halves are already enforced: no native import by `CorePortabilityTests`, zero warnings by the core
build (`TreatWarningsAsErrors`, AOT and trim analyzers). That an unselected provider is absent from a published
binary is proved by the test app of epic 7, not here.

Note, 2026-11-29 (data AOT test app spec): R1's one-provider proof moved to epic 10 (that spec's decision 6).

The scanner is test code and may use reflection freely. It extends
`tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs`, which the codec work merged.

### 3.11 What decision 5 means for the later D1 epics

- **Epic 7** adds a CI job that publishes the data test app with NativeAOT for linux-x64 on the pool on every push,
  and for win-x64 on the hosted runner by dispatch. As of 2026-11-29 GitHub refuses hosted jobs on this account for
  billing, so the win-x64 half cannot run until the owner restores them.
  Note, 2026-11-29 (data AOT test app spec): the Linux run is three steps of the portable Linux job, not a job of its own (that spec's decision 7).
- **Epic 8** declares the data gates in `docs/dforge/gates.md`.
  Note, 2026-11-29 (data gates spec): done; gates 7 and 8 cover both modules and gate 9, "Data review", is new.
- **Epic 9** adds rows to `tests/Darkraise.Benchmarks`, and extends the harness to carry them: today a row runs a
  codec over an image corpus against a native C tool, and both sides prove equal work with a pixel checksum
  (`tests/Darkraise.Benchmarks/README.md`). A data row needs a database server in the bench job, an EF Core
  reference process, and a same-work check over rows. Epic 9 owns that extension; epic 6 owns the servers.
- **Each driver epic** adds its parser targets to `tests/Darkraise.Fuzzing`. The oracle's request budgets count
  `CodecBuffers` requests (`FuzzBudgets`), which a driver does not make, so today only its heap ceiling binds a
  driver target. Epic 10 adds the hook that counts a driver's buffer requests against `DatabaseLimits`; without
  it, R41's over-cap check measures nothing for a driver.

### 3.12 Delivery and testing

One plan on `feat/data-architecture` in the worktree `../darkraise-framework-data-architecture`, cut from `master`
once `docs/data-programme` is fast-forwarded into it (decision 9). It adds:

- `src/Darkraise/Data/README.md`: the module's status, the layer table, the rules of §3.5 and §3.10, the empty
  suppression table, and a pointer to this spec;
- `tests/Darkraise.Tests/Data/Guards`: the scanner, its fixtures and the tests;
- the Data entries of `CLAUDE.md` (project architecture and namespace conventions).

Each task is verified by a filtered `tools/test.sh --project core` run on the dev host under the memory cap
(`systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, an explicit timeout, the build server shut down
afterwards), and the branch is pushed for CI once, at the end of the epic (decision 10). The branch's last commit
passes the portable suite on the pool (Linux). The tests read metadata only and behave the same on every platform,
so this epic needs no Windows or macOS run.

Approving this spec changes four lines of the programme spec, made in the same change as the approval: R4's
`DataException` becomes `DatabaseException` (decision 8); R24's timing becomes "when the query is executed, before
any I/O" (decision 12); §7's "one internal contract" becomes a public one (decision 6); and R2's suppressions are
listed "in the table of `src/Darkraise/Data/README.md`" instead of in the architecture spec (§3.5). Constraint 5
is amended to the rule above (decision 10).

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

Note, 2026-11-29 (data gates spec): the header is the three lines `// Origin: <URL>`,
`// Version: <project> <version>, adapted for Darkraise.Data.` and `// Licence: <licence> (THIRD-PARTY-NOTICES.md).`,
in place of the one-line `// Ported from` form, which the origin-header scan convicts under `src/Darkraise/Data/`; an origin not on
GitHub (SQLite, the MS-TDS specification) needs one stable URL per origin in `THIRD-PARTY-NOTICES.md`, as RFC 6386
has, because the scan then requires the Origin line's whole first token there.

Note, 2026-12-12 (data SQL Server driver spec): the SQL Server driver adapts Microsoft.Data.SqlClient 8.0.0 (MIT) in
two files only, the connection-string keyword map (`ConnectionStrings/KeywordTable.cs`) and the collation code-page
tables (`Types/Collations.cs`), each with the three-line header and the notice in `THIRD-PARTY-NOTICES.md`; the token,
type, pre-login and login layouts are written from the published MS-TDS specification and adapt no code.

### 3.14 Lifetimes and ownership

Ported code often builds an options object for every context (`new DbContextOptionsBuilder<T>().UseNpgsql(cs)` per
unit of work). Nothing expensive may therefore hang off the options object.

| Object | Lives for | Created by | Disposed by |
|---|---|---|---|
| `DatabaseSource` and its pool | the application's choice, normally the process | the application, or the provider for `Use<Provider>(string)` | whoever created it |
| Model with its typed accessors, and beside it its SQL cache and `RowTypes` (the ad hoc row types of `SqlQuery<T>`) | the process | the first operation that needs the model of a context type and provider | nobody |
| `DbContextOptions` | anything; it is cheap | the application or `AddDbContext` | nobody: it holds a reference to a source and no model, cache or pool |
| Context, with its sets, identity map and snapshots | one unit of work | the application or a scope | `DisposeAsync`, which also returns a connection it still holds |
| Connection | one command, or one transaction | rented from the pool | returned when the command or transaction ends (§3.9) |

- **Sources.** `Use<Provider>(source)` takes a source the application created and disposes. `Use<Provider>(string)`
  looks the connection string up, by its exact text, in a table the provider keeps for the life of the process, and
  creates the source on first use. So equal strings share one pool however many options objects name them, as with
  Npgsql. Such a source is never disposed: its idle connections close after the idle lifetime, down to the minimum
  size. The table holds one entry per distinct string and is never trimmed. An application that needs to end a
  pool, or that has a string per tenant, creates its sources itself.
- **Models.** One model per pair of context type (the context's runtime type) and provider model key: the
  provider's type plus any option of it that changes type mapping or SQL text. The table is a static in
  `Darkraise.Data`, bounded by the context types and providers an application uses. Its entry holds the model and
  its SQL cache side by side, with `RowTypes` (each ad hoc row type `SqlQuery<T>` read, cached on success); the model
  type refers to neither. A context type whose model varies
  between instances is not supported in the base (EF Core's `IModelCacheKeyFactory`; a candidate row).
- **A model is built exactly once and is closed when built.** It is built by the first operation that needs it:
  executing a query, tracking an entity, or a `Database` call. Concurrent first uses wait for one build, and a
  failed build is not kept, so the next use fails the same way. `OnModelCreating` runs on the context that
  triggered the build, and the model keeps no reference to it. The model's entity types are those `OnModelCreating`
  names and those of the sets discovery read (§3.5). `Set<T>()` never builds or changes a model; it only creates
  the context's set. Using a set, or tracking an entity, whose type is not in the model throws
  `InvalidOperationException` naming the type and the fix. "At startup" elsewhere in this spec means this build.
- **Per context.** Constructing a context allocates the context and nothing else: no reflection, no model work, no
  connection. Its sets are created by its own `Set<T>()` calls (§3.5).
- Whether `OnConfiguring` exists is epic 12's to decide; these rules make it affordable, since an options object
  built per context finds its source, model and cache through the two tables.

### 3.15 Handed to later epics

What this spec and its critic fix as an obligation of a later epic's spec, in one place:

| Epic | Must settle or build |
|---|---|
| 7 | the proof that a one-provider publish holds no type of an unselected driver or provider namespace (§3.10) |
| 8 | the origin-header gate (§3.13) |
| 9 | the benchmark harness extension of §3.11; whether R8 gains a projection row (§3.6), which is the owner's to add |
| 10 | the idle-connection rule and its five stress cases (§3.9); what the driver and pool log, and the pool-timeout message (§3.9); the fuzz buffer hook (§3.11); pool counters; how a parameter is typed on the wire when its column's store type is not the kind's default, since `ParameterWriter` has no store-type argument today; the default TLS mode of each driver, since data R5 asks validation on by default whenever TLS is used and R13 lists the modes without a default (Note, 2026-11-29, data gates spec) |
| 11 | the startup failures of decisions 7 and 11; G3's entry for set discovery (§3.5); the failure for a set whose type is not in the closed model, and discovery reading only `TContext`'s properties (§3.5, §3.14); what one runtime type given options of different `TContext` does; that an operation on the building context from inside `OnModelCreating` or a set getter throws instead of waiting on its own build; the first task runs the named nullable enum binder under NativeAOT |
| 12 | which entries a `DbUpdateException` carries, and how a failed statement of a batch maps to its entry; the tracker's state and store-generated values after a failed save; how a connection lost during `COMMIT`, whose outcome is unknown, is told apart from one lost before it, so that a caller does not retry it blindly; what a second command does while a streaming reader is open on the context; `OnConfiguring`, given that a context with no `DbContextOptions<TContext>` has no set discovery. Note, 2026-11-30 (PostgreSQL driver spec §3.1): the driver reports both with `DatabaseException.IsTransient` (the server did not apply the work and the cause can clear: the one flag a retry may read; inside an explicit transaction it means the whole transaction must be replayed) and `DatabaseException.OutcomeUnknown` (the connection broke, or a `FATAL`/`PANIC` arrived, after the command was written: a lost `COMMIT` among them, never retried blindly) |
| 13 | the two-level shape key, parameter delegates cached per shape, and the SQL cache beside the model (§3.6, §3.14); SQL cache counters. Note, 2026-11-30 (PostgreSQL driver spec §3.5): the PostgreSQL dialect emits `$n::<store type>` whenever a parameter's column has a store type other than its kind's written type, with unsized type names (`varchar`, never `varchar(50)`), and orders comparisons before `IS NULL` where it generates both; it never casts a `DateTime` parameter, and the ORM rejects before any I/O a `Kind` that does not match the column (`Utc` for `timestamptz`, `Unspecified` for `timestamp`); a selected column whose store type the kind's codec does not read (an enum, `citext`, `numeric` for an integer or floating-point property, `date` for `DateTime`) is cast to the kind's written type; Note, 2026-12-02 (data context saving, spec 2026-12-02-data-context-saving-design §3.12): `SqlDialect` and its PostgreSQL cast rules exist (`src/Darkraise/Data/Sql/SqlDialect.cs`, `Providers/Postgres/PostgresSqlDialect.cs`) and write the statements of saving and `FindAsync`; the query epic builds on them. |
| 15 | the porting guide: getter sets, named nullable enums, IL2026 on two projection forms, IL2091 on generic callers, the cost of constructor projections |
| 21, 23 | how a collection parameter is sent where the server has no array parameter, and its element count in the shape key (§3.6) |

Note, 2026-11-29 (data AOT test app spec): epic 7's row, R1's one-provider proof, moved to epic 10 (that spec's decision 6).

## Acceptance

A1. [test, high] Scanned with the filter `Darkraise.Data` and `Darkraise.Data.*`, `Darkraise.dll` has zero violations of rules G1 to G6.
A2. [test, neg, high] For each of G1 to G4, one fixture per member the rule names (for `System.Reflection.Emit` a method that references a type of that namespace; for G4 a member that carries the attribute) is reported with its type, method and the member's name, and that rule reports no other fixture.
A3. [test, neg, high] Fixtures that use near neighbours of the forbidden members (`Type.GetGenericArguments`, `typeof(List<int>)`, `Activator.CreateInstance<T>()`, `PropertyInfo.Name`, `FieldInfo.GetValue`, `MethodInfo.CreateDelegate<T>()`, `ConstructorInvoker.Invoke`) are not reported.
A4. [test, high] A fixture named on G2's, G3's or G4's allow list is not reported for the member that list allows, and is still reported for any other rule it breaks.
A5. [test, neg, high] With fixture namespaces standing for the rows of §3.1, every reference the table does not allow is reported when made by a call in a method body; and for one such pair the reference is reported in each position G5 lists: base type, implemented interface, field type, property type, event type, method signature, local variable, generic argument, generic constraint, catch clause, in a method body a call, an object creation, a cast and a `typeof`, and on a custom attribute the attribute's type, a `typeof` argument and a string argument naming a type. A reference from a module namespace to a core namespace outside the table (a fixture standing for `Darkraise.Entities`) is reported.
A6. [test, high] Fixtures for every reference §3.1 allows, the `<Provider>DbContextOptionsExtensions` exception among them, are not reported; a second type in `Darkraise.Data` that references a provider namespace is, and so is a `<Provider>DbContextOptionsExtensions` fixture that references another provider's or another driver's namespace. A fixture that uses nullable annotations, a `u8` literal and a collection expression is not reported for referencing the compiler's own types.
A7. [test, neg, high] A public fixture type without `[Experimental("DRDATA001")]`, and one with a different diagnostic id, are reported by G6; a non-public one is not, and neither is a public nested type inside an attributed type.
A8. [test, neg, high] G7 passes for `Darkraise.dll` and reports the planted assembly names `Newtonsoft.Json` and `Microsoft.Extensions.Logging.Abstractions`, neither of which is part of the shared framework.
A9. [test, high] `CorePortabilityTests` passes and the core project builds with zero warnings on the pool run.
A10. [demo, high] `src/Darkraise/Data/README.md` holds the layer table of §3.1, the rules of §3.5 and §3.10, an empty suppression table and the path of this spec, and `CLAUDE.md` lists the module and its namespaces, says the module holds no types yet and points at the README.
A11. [test, neg, high] A forbidden member referenced inside a lambda, an async method, an iterator and a nested type of a fixture is reported and attributed to the outermost declaring type, for the namespace filter and for the allow lists; a reference by method group is reported like a call.

## Riskiest assumption

That every entity type an application uses can be reached through a generic call the application itself wrote
(`Set<T>()`, `Entity<T>()`), so the module never has to build typed code from a runtime `Type`. If that fails for a
common shape, the design needs a generator after all.

Evidence: spike run 46173130088 (`feat/data-aot-spike` at `44c6a38b`, 2026-11-29, NativeAOT linux-x64). A set
declared with a getter that calls `Set<T>()` is found by invoking the getter and materializes rows, with no
warning; creating a set from its property's type fails with `MissingMethodException`. Runs 46171852043 and
46172100010 show the typed accessors, the translation and the projections working once the type is named
statically.

Not yet shown:

- D3's case of an entity type reachable only through a navigation property, which under this rule must also be
  named by `Entity<T>()` or a set.
- The typed binder for a named nullable enum (decision 11): the spike only probed the delegate the runtime
  refuses. Epic 11's first task runs it under NativeAOT; §3.4 names the fallback.
- One model built at first use and shared by later contexts: the spike discovered sets in every context's
  constructor, and each set built its own shape.
- A parameter value compiled once into a delegate over closure arguments (§3.6): the spike read values by walking
  fields and properties and compiled only projection lambdas.
- Should the owner take decision 7's alternative: assigning an auto-property its set on every context, which epic
  11's first task would then verify under NativeAOT before the rest of the model is built on it.
- Windows, for the whole spike (hosted runners refused for billing).

## Critic findings

Architecture critic, 2026-11-29 (`.dforge/critic-2026-11-29-data-architecture-design-report.md`): 1 Blocker, 3 High,
9 Medium, 6 Nit.

- **Blocker, fixed.** The boxed binder for an unnamed nullable enum broke R17 and R2. It is gone: such a property
  fails at startup naming the fix (§3.4, decision 11).
- **High, fixed.** The model, the SQL cache and the pool hung off the options object, which ported code builds per
  context. §3.14 fixes every lifetime and owner; §3.5, §3.6 and §3.9 follow it.
- **High, fixed.** A connection that was cancelled, timed out or left with an unread reader could return to the
  pool and be handed out. §3.9 now allows only an idle connection out, and names the stress cases.
- **High, fixed.** Auto-property sets were bound to the model instead of a context and needed reflection G3 forbids.
  The design no longer assigns sets: a set comes from a getter and `Set<T>()` (§3.5, decision 7), and the one
  reflective read is named for G3.
- Medium, handed on: the failure outcomes of `SaveChangesAsync` (commit unknown, tracker state, failing entry) are
  epic 12's (§3.15).
- Medium, fixed: parameter values were compiled on every execution; the delegate is now cached per shape (§3.6).
- Medium, fixed in part: the driver and pool log, and a pool timeout names its counts (§3.9); counters are handed
  to epics 10 and 13.
- Medium, fixed: G5 covers every metadata position, custom attributes included, and binds each extension type to
  its own provider (§3.1, §3.10, A5, A6); G1 bans `Type.GetType(string)`.
- Medium, fixed: the dialect and DDL have one owner each (§3.1 table).
- Medium, fixed: §3.11 says what each harness lacks for data and which epic extends it.
- Medium, answered: the zero-warning projection form is the slowest. Decision 3 stands; §3.6 states the cost and
  the porting guide carries it; a projection row in R8 is the owner's (§3.15).
- Medium, fixed: IL2091 on generic callers of `Set<T>()` is named (§3.5).
- Medium, fixed: a dialect without array parameters adds the element count to the shape key (§3.6).
- Nit, fixed: `DbUpdateException` is declared in `Darkraise.Data` with the server error as its inner exception
  (§3.8).
- Nit, fixed: §3.12 carries one verification rule, from the owner's answer to decision 10.
- Nit, fixed: R24's "when the query is built" is reconciled with a throw at execution (§3.6).
- Nit, fixed: an isolation level the server lacks throws `NotSupportedException` (§3.2).
- Nit, fixed: `CreateCommand` takes the server's own placeholder syntax (§3.2).
- Nit, fixed: `DbSet<T>` does not declare `IAsyncEnumerable<T>` (§3.6).

## Review rulings

Fable's spec review, round 1, 2026-11-29 (`.dforge/spec-review-2026-11-29-data-architecture-design-1-report.md`):
32 rulings, 1 undecided (decision 10), 1 High of its own. Every ruling below is applied.

- Decisions 1-6 — carried out faithfully; the gaps are the rulings on the batch, decision 3's wording and R24.
- Decision 7 — sound as proposed; it fails when the model is built, not at construction, and an auto-property the
  constructor assigned from `Set<T>()` is accepted (§3.5).
- Decision 8 — sound as written.
- Decision 9 — sound; reworded as the request it is.
- Decision 11 — sound; "mapped" added, the typed binder listed as not yet shown, the fallback named (§3.4).
- Critic Blocker (boxed nullable enum) — closed.
- Critic High (lifetimes) — closed; a model is built exactly once, and the source table is never trimmed (§3.14).
- Critic High (idle-only hand-out) — closed; the rule extended to one holder and a fifth stress case (§3.9).
- Critic High (sets) — closed as raised.
- [High] Model closure — a model is closed when built, `Set<T>()` never builds or changes one, and a set outside
  the model throws (§3.5, §3.14).
- Shape key — two levels: the structural key finds the shape, the null pattern and element count select the SQL
  text; the limit counts texts (§3.6).
- Layer table, references — a row's list includes what its listed namespaces may reference (§3.1).
- Layer table, `Sql` row — `Sql` turns DDL operations into text; the model becomes operations in `Darkraise.Data`
  and `Migrations` (§3.1).
- Layer table, type mapping — the abstract type mapping lives in `Sql`; `ModelBuilder` resolves default store types
  (§3.1, §3.3).
- Layer table, SQL cache — the static table's entry holds model and cache side by side (§3.6, §3.14).
- R24 timing — the reason corrected and the change listed as decision 12; the proposal is sound.
- `DatabaseBatch` — declared, with per-statement row counts and the failing statement's index (§3.2).
- Parameter store type — handed to epic 10 (§3.15).
- G3 members — `ConstructorInfo.Invoke`, `MethodInvoker.Invoke`, `Delegate.DynamicInvoke` and `Type.InvokeMember`
  added; A3 keeps `FieldInfo.GetValue` allowed.
- Scanner and compiler-generated code — A11 added; A6 covers the compiler's own types (§3.10).
- A2 wording — one fixture per member, and "that rule reports no other fixture".
- A5 coverage — a core namespace outside the table is reported.
- G6 and A7 — top-level public types carry the attribute; nested ones are covered by their declaring type.
- G7 and A8 — the shared framework defined by directory; two planted names.
- A10 — `CLAUDE.md` says the module holds no types yet.
- §3.5 against §3.6 — "model reflection never per context"; a constructor projection boxes outside R17's entity
  paths.
- Decision 3 wording — constructor and record projections are the zero-warning forms; an anonymous type still
  raises IL2026 (§3.6).
- §3.15 completeness — rows 7 and 8 added, rows 12 and 13 extended.
- Register — the Acceptance cells filled.
- Programme spec amendments — four lines change with the approval (§3.12).
- Riskiest assumption — the right one; three items added to "Not yet shown".
- §3.10 known limit — the scanner cannot see folders.

Round 2, 2026-11-29 (`.dforge/spec-review-2026-11-29-data-architecture-design-2-report.md`): 6 rulings, nothing
undecided, nothing open.

- [High] Model closure — closed; the text of §3.5, §3.14, §3.15 row 11 and decision 7 stands, and no path changes
  a built model.
- Round 2's notes, applied: options of an unrelated `TContext` throw (§3.5); tracking an entity outside the model
  throws, and "at startup" means the model build (§3.14); a re-entrant build and one runtime type with two
  `TContext`s go to epic 11 (§3.15).

Not ruled by Fable: the header's "inline execution" against `CLAUDE.md`'s "plans are executed subagent-driven". The
owner answered it at the spec review (decision 13).
