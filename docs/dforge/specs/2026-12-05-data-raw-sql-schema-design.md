# Data raw SQL and schema creation — design

**Written 2026-12-05.** Data programme epic 14 (`docs/dforge/registers/2026-11-28-data-programme.md` row 14; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R27), inside the architecture of
`docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.1 layer table, §3.5, §3.6, §3.14) and on the query
pipeline of `docs/dforge/specs/2026-12-03-data-linq-queries-design.md`. darkraise-framework at `master` after the merge of `feat/data-linq-queries`, branch
`feat/data-raw-sql-schema` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-05-data-raw-sql-schema.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-05).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **What `EnsureCreatedAsync` and `EnsureDeletedAsync` act on.** Asked: the model's tables only (create the model's
   tables, keys and indexes in the configured database, drop only those tables, never a database); the whole database
   as EF Core does (connect to the server's maintenance database, `CREATE DATABASE`/`DROP DATABASE`); or both, chosen
   by an option. Answer: **"Both, chosen by an option"**. Tables only is the default (R27's wording); the database
   itself is created and dropped only when the application opts in.
3. **How `SqlQuery<T>` maps a row type.** Asked: a type registered in the model uses its mapping and any other `T` is
   mapped by convention on first use (EF Core 8), registered types only (R27's wording), or ad hoc only. Answer:
   **"Register or use ad hoc (Recommended)"**. A scalar `T` reads one column named `Value`.
4. **Composition.** Asked: `FromSql` and `SqlQuery<T>` results compose with the translated LINQ operators by wrapping
   the raw text as a subquery (EF Core), or only `AsNoTracking`, `AsAsyncEnumerable` and the asynchronous terminal
   operators apply. Answer: **"Composable (Recommended)"**.
5. **String forms.** Asked: the interpolated forms only (`FormattableString`, every hole a parameter), or also EF
   Core's `FromSqlRaw`, `SqlQueryRaw<T>` and `ExecuteSqlRawAsync(string, params object[])` with `{n}` placeholders.
   Answer: **"Both, like EF Core"**. Each argument of a raw form is a parameter; a text the caller concatenated is the
   caller's risk, as in EF Core.
6. **How raw SQL enters the query pipeline.** Asked: a new query root carrying the text and its holes, whose text is
   part of the cache shape and whose holes are value slots, translated to a `FROM (<text>) AS …` source, so tracking,
   streams, retries, logging, the cache and the parameter gate apply unchanged; or a separate raw executor that hands
   over to the translator only when an operator is composed. Answer: **"New query root (Recommended)"**.
7. **Where the database opt-in lives.** Asked: in the context options, set once when the provider is configured
   (`UsePostgres(…, o => …)`), so ported calls to `EnsureCreatedAsync()`/`EnsureDeletedAsync()` stay unchanged; or as
   an argument on each call. Answer: **"Context options (Recommended)"**.

Proposed by the author, each recorded where the design states it:

8. **Keyless entity types are the registered row types** (§3.6). EF Core's `HasNoKey()` and `ToView(name)` are the
   registration API: a keyless type is read like an entity and never tracked, saved or found; `ToView(null)` gives it
   no table, so it is read only through raw SQL. No new `RowType<T>()` API.
9. **`SqlQuery<T>` never tracks** (§3.6), whatever `T` is; `FromSql` on a keyed entity's set tracks as a `DbSet` query
   does, and `AsNoTracking` turns it off.
10. **A hole's type comes from its value** (§3.4). An interpolated hole and a raw argument are typed by the value's
    runtime type through the module's scalar kinds (and arrays of them); a null hole is sent with no type and the
    server infers it, which adds `ParameterWriter.AddNull()` without a kind to the driver contract.
11. **The text is not parsed** (§3.4). Only `{n}` holes (and `{{`/`}}`) are rewritten; quotes, comments and the
    caller's own `$n` are not inspected. A text that cannot stand as a subquery fails on the server when an operator is
    composed on it, as any SQL error does.
12. **`ExecuteSqlAsync` is retried as `SaveChangesAsync` is** (§3.7): through the context's retrying strategy outside
    a user transaction, a transient failure retried and an outcome-unknown one never.
13. **Ensure operations refuse a user transaction and run their DDL in one transaction of their own** (§3.9): on
    PostgreSQL DDL is transactional, so a failed `EnsureCreatedAsync` leaves nothing behind.
14. **Identifiers longer than PostgreSQL's 63 bytes** (§3.11): a convention-generated key or index name is shortened
    deterministically when the model is built; an explicit key or index name, or a table, column, schema or database name over the limit fails
    before any statement runs.
15. **`EnsureDeletedAsync` never forces** (§3.9): tables are dropped without `CASCADE`, schemas are never dropped, and
    the database is dropped without `WITH (FORCE)`, so an object or session the model does not own makes it fail with
    nothing dropped.
16. **A hole-less `ExecuteSql*` runs as a script** (§3.7): through the simple-query protocol, several statements
    allowed, the result the sum of their row counts (Npgsql's behaviour, which ported seed scripts rely on); a text
    with holes is one statement.
17. **Ensure operations serialize on an advisory lock** (§3.9): concurrent callers on one model run one after the
    other instead of racing between the existence check and the DDL.
18. **A generated column the database cannot fill is refused** (§3.10): `EnsureCreatedAsync` refuses, before any
    statement, a generated property that is neither an identity integer nor the sole `Guid` key and has no default
    SQL, since saving would insert NULL into it.
19. **An uncomposed raw query is classified as a write** (§3.8; Fable's Blocker ruling, shown to the owner at the
    spec review because it narrows the "retries apply unchanged" clause of decision 6's question): a raw root with
    nothing composed, the only form that can write (`INSERT … RETURNING`, a data-modifying `WITH`), is classified as a
    one-statement save (`SavePhase.LoneStatementWritten` outside a user transaction, `UserTransaction` inside), for the
    buffered terminals and every step of a stream (its opening and each later row), so a failure after the statement was sent keeps `OutcomeUnknown` and is
    never retried; a composed raw query keeps the read classification. Owner at the spec review, 2026-12-05:
    **"Accept (Recommended)"**.

Early CI: none

Finish: merge

Worktree: in-place

## 1. Goal

R27: raw SQL whose every hole is a parameter, mapped to entities, keyless entity types, ad hoc row types or scalars,
composable with the translated LINQ operators; non-query raw SQL returning the rows affected; and
`Database.EnsureCreatedAsync`/`EnsureDeletedAsync` creating and dropping the model's tables, primary keys and indexes
(and, when the application opts in, the database itself) on PostgreSQL 14 and 18, under the JIT and NativeAOT.

## 2. Scope

In: the public surface of §3.1; keyless entity types (`HasNoKey`, `ToView`); the raw query root, its shape key, its
translation and execution; ad hoc row types and scalar results; `ExecuteSqlAsync`/`ExecuteSqlRawAsync`; DDL operations
in `Darkraise.Data.Sql` with their PostgreSQL text; the model-to-operations step in `Darkraise.Data`; the ensure
operations with the database opt-in; the driver's untyped NULL and idle-pool clearing; the identifier-length rule;
golden, unit and server tests; the README; data-gates register row 9's raw SQL half; the NativeAOT data test app's
rows for raw SQL and schema creation.

Out: foreign keys and their ordering (epic 16), migrations and a model differ (R40), sequences, computed column SQL,
check constraints, index filters and sort orders, views created from the model (a `ToView` type reads an existing
view), stored procedure output parameters, a public `DbParameter`-like hole type (a hole that needs a store type casts
in the text: `{value}::jsonb`), `GenerateCreateScript`, a synchronous API, the other providers (epics 20 to 25).

## 3. Design

Where a line of `## Review rulings` amends a statement of this section, the ruling governs; the plan implements the
rulings.

### 3.1 The public surface

All new public types carry `[Experimental("DRDATA001")]` and XML documentation (G6, CS1591).

- `DataQueryableExtensions` gains `FromSql<TEntity>(this DbSet<TEntity> source, FormattableString sql)` and
  `FromSqlRaw<TEntity>(this DbSet<TEntity> source, string sql, params object?[] parameters)`, each returning
  `IQueryable<TEntity>` rooted at the raw text, and failing with `ArgumentNullException` for a null argument.
- `DatabaseFacade` gains `SqlQuery<T>(FormattableString sql)` and `SqlQueryRaw<T>(string sql, params object?[]
  parameters)` returning `IQueryable<T>`; `ExecuteSqlAsync(FormattableString sql, CancellationToken cancellationToken
  = default)`, `ExecuteSqlRawAsync(string sql, CancellationToken cancellationToken = default)`,
  `ExecuteSqlRawAsync(string sql, params object?[] parameters)` and `ExecuteSqlRawAsync(string sql,
  IEnumerable<object?> parameters, CancellationToken cancellationToken = default)` returning `Task<int>` (EF Core's
  four overloads, so a ported `ExecuteSqlRawAsync(sql, ct)` binds the token, not a hole);
  `EnsureCreatedAsync(CancellationToken cancellationToken = default)` and `EnsureDeletedAsync(CancellationToken
  cancellationToken = default)` returning `Task<bool>`. `T` of `SqlQuery<T>`/`SqlQueryRaw<T>` and `TEntity` of
  `FromSql` carry `DynamicallyAccessedMembers(PublicProperties | PublicParameterlessConstructor)` (architecture §3.5).
- `EntityTypeBuilder<TEntity>` gains `HasNoKey()` and `ToView(string? name)`, `ToView(string? name, string? schema)`.
- `PostgresDbContextOptionsExtensions.UsePostgres` gains an optional last parameter
  `Action<PostgresContextOptionsBuilder>? configure = null` on both overloads; the new public sealed
  `PostgresContextOptionsBuilder` has one method, `ManageDatabase(string maintenanceDatabase = "postgres")`, returning
  the builder (decision 7).
- `ParameterWriter` (driver contract) gains `public abstract void AddNull()`: a NULL whose type the server infers
  (decision 10).

`ExecuteSqlAsync` returns the driver's rows-affected count as `int`, saturating at `int.MaxValue` (EF Core's type; a
larger count is reported in the log at `Warning` with the exact number).

### 3.2 Layers and types

| Layer | New internal types |
|---|---|
| `Darkraise.Data.Sql` | `SqlRawSource(Segments, Alias)` (a source of text pieces and hole references), `RawSqlText` (the `{n}` parser: segments and hole count), DDL operations `CreateSchemaOperation`, `CreateTableOperation` (columns, primary key), `CreateIndexOperation`, `DropTableOperation`, `CreateDatabaseOperation`, `DropDatabaseOperation`, and `SqlDialect.Generate(DdlOperation)`; `StoreTypeMapping.MaxIdentifierBytes` |
| `Darkraise.Data.Metadata` | keyless `RuntimeEntityType` (`Key` becomes nullable, `IsKeyless`, `View`/`ViewSchema`, `HasTable`) |
| `Darkraise.Data.Query` | `RawQueryRootExpression<T>` (text, holes, kind: entity, keyless, row type or scalar), its cases in `ShapeKey` and `SlotWalker`, the translator's raw `Start`, the raw array plan, `RowTypes` (the per-model cache of ad hoc row-type projections), the exact-name column resolution of uncomposed reads |
| `Darkraise.Data` | `RawSqlExecutor` (`ExecuteSql*`), `SchemaOperations` (model to operations), `SchemaManager` (the ensure operations); `ModelConventions` shortens long convention names |
| `Darkraise.Data.Providers(.Postgres)` | `DatabaseProvider.Schema`: the existence queries (`to_regclass`, `pg_database`) and the maintenance source |
| `Darkraise.Data.Drivers(.Postgres)` | `AddNull()`; internal `DatabaseConnection.ExecuteScriptAsync`, internal `ConnectionPool.ClearIdle()` |

The layer table is unchanged: `Sql` still sees no model, the root builds operations from the model, and only
`PostgresDbContextOptionsExtensions` names the Postgres namespaces (the new builder lives beside it in the root).

### 3.3 The raw query root and the shape key

`FromSql`, `FromSqlRaw`, `SqlQuery<T>` and `SqlQueryRaw<T>` build a `RawQueryRootExpression<T>`: an extension node
holding the format text (`FormattableString.Format`, or the raw string), one `ConstantExpression` per argument typed by
the argument's runtime type (`object` for a null), and the root kind (keyed entity, keyless entity, ad hoc row type,
scalar). `ContextQueryable<T>` over it composes as over a `DbSet` root.

- **Hash and equality.** `ShapeKey` hashes the root's `T`, kind, the text (ordinal) and each hole's type; two roots are
  equal when all four are. A text that differs by one character is another shape, and so is a null hole against a
  non-null one (`object` against the value's type); both shapes may write the same SQL text.
- **Slots.** `SlotWalker` descends into the root's holes: each hole is one slot (a `ConstantExpression`, so its
  template is one `ValuePosition`); the holes are walked first, in argument order, before the operators composed on
  the root. A hole referenced twice in the text (`{0} … {0}`) is one parameter whose placeholder appears twice.
- **Tracking.** The shape's tracking flag is on only when the query has no `AsNoTracking`, the root is a `DbSet` root or
  a `FromSql`/`FromSqlRaw` root, and the element entity type has a key. A keyless entity, an ad hoc row type, a scalar
  and every `SqlQuery<T>` root are read with tracking off (decision 9), so `EntityShaper` never reads a key of a
  keyless type.
- The query cache, its limit and its counters apply unchanged (R25 covers raw roots too).

### 3.4 Text, holes and parameters

`RawSqlText.Parse(format)` splits the text into literal pieces and hole references: `{n}` with `n` a decimal argument
index; `{{` and `}}` are a literal brace. A hole with an alignment or format (`{0,5}`, `{0:N}`), an index past the
arguments, an unmatched brace, or an argument no hole uses fails with `ArgumentException` naming the position before
any I/O. Nothing else in the text is inspected (decision 11): quotes, comments, dollar quoting and `$n` pass through
verbatim.

Each scalar hole becomes a parameter through the existing `ParameterPlan`, typed with no column partner (linq spec
§3.6): `ScalarTypes.TryClassify` of the hole's type. A null hole is `AddNull()` (decision 10). An array hole (an array
of a classified element type, nullable elements included) gets a raw array plan that writes every element in order,
null elements included (`AddArray<T?>`), unlike linq's `Contains` plan, which removes nulls because its translation
tests for NULL separately. Any other hole type fails before I/O with `NotSupportedException` naming the hole index and
type. A `DateTime` hole keeps the linq rule for an unpartnered value (`Local` refused). In the generated text a hole is
the dialect's placeholder with no cast: the caller's SQL decides the type, and writes a cast itself where the server
cannot infer one.

Placeholders are numbered by the select writer's `Number()` (first appearance, one number per distinct slot), so a
raw source inside a composed query and parameters of the operators around it share one numbering.

### 3.5 Composition and translation

The translator's `Start` gains the raw root: the source is `SqlRawSource(segments, "t0")`, written as
`(<text with placeholders>) AS "t0"`, and the element maps each column the result type reads to
`"t0"."<column name>"`:

- a keyed or keyless entity: its mapped columns (§3.6);
- an ad hoc row type: its convention columns (§3.6);
- a scalar: the one column `"Value"`.

**Nothing composed.** When the only operators are `AsNoTracking` and a list, array or stream terminal, the generated
text is the raw text alone, its holes numbered `$1…$n` in order of first appearance, so a statement that cannot be a
subquery (`INSERT … RETURNING`, a data-modifying `WITH`) still runs. The shaper then resolves each column it reads to
an ordinal once per result, by exact (ordinal, case-sensitive) comparison with `RowReader.GetName`, not through the
driver's case-insensitive `GetOrdinal` fallback: column order is free, extra columns are ignored, and a missing or
differently cased mapped column fails naming the column ("the result has no column named X; PostgreSQL folds an
unquoted alias to lower case, so write AS \"X\""). **Composed.** Any other operator or terminal (`Where`, `Select`,
`OrderBy`, paging, `First`, `Count`, `Any`, …) wraps: `SELECT … FROM (<text>) AS "t0" …`, read by ordinal as linq
queries are. Both forms therefore need the exact column names, and adding an operator never changes which names
match. Every operator of the linq epic is available on a raw root, with its refusals.

A raw text ending in `;` is written as given; composed, it is a server syntax error, which the README states with the
fix (drop the semicolon).

### 3.6 Result types, keyless entity types and tracking

- **Keyed entity (`FromSql` on its set).** Read with the entity's mapping; tracked unless `AsNoTracking`, exactly as a
  `DbSet` query (identity resolution included).
- **Keyless entity type** (`HasNoKey()`). A model entity with no key: `ToView(name[, schema])` reads that view,
  `ToView(null)` has no table, and without `ToView` it maps to a table by the table convention (which
  `EnsureCreatedAsync` creates without a primary key). Its set and `Set<T>()` are queryable (with a table or view);
  every result is untracked (§3.3). `Add`, `Attach`, `Update`, `Remove`, their range forms, `Entry` and `FindAsync` on
  it throw `InvalidOperationException` ("the entity type X has no key, so it is read only"). A query on a
  `ToView(null)` set without raw SQL throws `InvalidOperationException` before I/O. `HasKey` together with
  `HasNoKey`, or a keyless type with a generated property, is a model build failure. Indexes on a keyless table are
  allowed. `RuntimeEntityType.Key` becomes nullable; every consumer of `Key` (snapshots, identity map, saving,
  `FindAsync`, the key shaper) is reached only for keyed types, which the read-only refusals guarantee.
- **Ad hoc row type** (`SqlQuery<T>`, `T` a class that is neither a scalar nor in the model). `SqlQuery<T>` has no
  class constraint (it must accept `SqlQuery<int>`), and every metadata, binder, materializer and entity-shaper type
  requires `TEntity : class`, so an ad hoc row type is not a model entity: it is a projection, shaped by the linq
  epic's unconstrained initializer shaper (`NewShaper`: the public parameterless constructor through
  `ConstructorInvoker`, top-level setters as delegates, `MethodInvoker` where linq §3.7 uses it, all inside G3's
  existing allow list). `RowTypes` builds its `NewProjection` from `T`'s public settable properties with the model's
  column rules (column name, `[Column]`, `[NotMapped]`, nullability, enum as number always (plan K10; a text-typed enum
  column is read through a registered keyless type), the scalar kinds), on the first `SqlQuery<T>` of the model, and caches it beside the query cache (the
  model stays closed, architecture §3.14). A value type that is not a scalar, a type with no public parameterless
  constructor (a positional record), or a property the rules refuse fails before I/O with a message naming the fix:
  register the type with `modelBuilder.Entity<T>().HasNoKey().ToView(null)` where registration can configure it, or
  give it settable properties and a parameterless constructor. Failures are not cached. No `MakeGenericType` or
  `MakeGenericMethod` (G1); the NativeAOT data test app runs an ad hoc row type natively (A20).
- **Scalar** (`T` classified by `ScalarTypes`, nullable included): one column `"Value"`; a NULL into a non-nullable
  `T` fails as linq's scalar reads do.
- **`SqlQuery<T>` with a model entity `T`** (keyed or keyless) uses that entity's mapping, untracked (decision 9).

### 3.7 Non-query raw SQL

`ExecuteSqlAsync`/`ExecuteSqlRawAsync` parse the text as §3.4 (no shape cache: the parse is linear and the text is
not a query), enter the context's concurrency detector, and run through `context.OperationRetries` with the same
classification, logging and connection rules as `SaveChangesAsync` (decision 12): outside a user transaction a
transient failure is retried and an outcome-unknown one is reported, never retried; inside one it uses the
transaction's connection, is not retried, and is wrapped in the save savepoint (`darkraise_save_<n>`), rolled back to
on failure, so a failed `ExecuteSqlAsync` leaves the user's transaction usable, as a failed save does.

- **With holes** the text is one extended-protocol command (Parse, Bind, Execute): one statement. A text of several
  statements is refused by the server (42601), which the README states.
- **Without holes** (an interpolated string with no holes, or a raw form with no arguments) the text runs through the
  simple-query protocol, so a script of several statements (`SET …; UPDATE …`, a seed script) runs in order; the
  result is the sum of the statements' row counts, as Npgsql reports it (decision 16). The driver gains an internal
  `DatabaseConnection.ExecuteScriptAsync(string, CancellationToken)` returning that sum, implemented by
  `PostgresConnection` over its existing simple-query path, with the command timeout and cancellation of an ordinary
  command.

The result is the count as `int` (§3.1).

### 3.8 Execution, logging and failures

Raw queries run through `QueryExecutor` and `QueryStream` unchanged but for the bind step of an uncomposed read
(§3.5, ruling) and decision 19's classification: the detector, the connection hold of a stream,
retries until the first row, the command log (parameter values only under sensitive data logging) and the wrapping of
driver failures. A server error from the caller's text is a `DatabaseException` subclass wrapped exactly as a linq
query's. Gate 9 holds: hole values reach the command only through `ParameterPlan.Write` and the raw array plan; the
only text the module adds around the caller's is quoted identifiers, placeholders and the linq epic's literals.

### 3.9 Ensure operations

Both throw `InvalidOperationException` when the context has a current transaction, and run their statements on one
rented connection inside one transaction of their own (decision 13), through the context's retrying strategy (a
transient failure replays the whole operation). Each statement is logged as a command. The transaction's first
statement is `SELECT pg_advisory_xact_lock($1)` with a fixed 64-bit key derived from the model's sorted table names
(the first 8 bytes of their SHA-256), so two ensure operations on one model, in any processes, run one after the
other: the second sees the first one's tables and returns `false` (decision 17).

**Tables mode (default).** The model's tables are every entity type with a table (keyless included, `ToView` types
excluded).

- `EnsureCreatedAsync`: one query counts which of the model's tables exist (`to_regclass` of each quoted, optionally
  schema-qualified name, so an unqualified table resolves through `search_path` as queries do). None: run
  `CREATE SCHEMA IF NOT EXISTS` for each named schema, then `CREATE TABLE` per table (model order) with its columns and
  primary key, then `CREATE [UNIQUE] INDEX` per index; return `true`. All: return `false`, nothing run. Some: throw
  `InvalidOperationException` listing the existing and the missing tables, nothing run.
- `EnsureDeletedAsync`: none exists: return `false`. Otherwise one `DROP TABLE IF EXISTS a, b, …` naming every model
  table, no `CASCADE`, so dependencies among the model's own tables (epic 16's foreign keys) need no order while a
  dependent object the model does not own still fails the transaction with nothing dropped; schemas are never dropped
  (decision 15); return `true`.

**Database mode** (`ManageDatabase`). The database is the source's `Database`; a source with no `Database` makes the
first ensure call throw `InvalidOperationException` before any I/O. The maintenance connection is a source built from
a copy of the context source's options with `Database` set to the maintenance name, used for this one operation and
disposed.

- `EnsureCreatedAsync`: `SELECT 1 FROM pg_database WHERE datname = $1` on the maintenance connection. Absent: `CREATE
  DATABASE "<name>"` (alone, outside any transaction; a concurrent creator's 42P04 "already exists" counts as present),
  then the tables mode's creation on the new database, returning `true`. Present: the tables mode's behaviour.
- `EnsureDeletedAsync`: absent: `false`. Present: close every idle pooled connection of the context's source,
  whatever the pool's minimum size (`ClearIdle`), then `DROP DATABASE "<name>"` without `FORCE` (decision 15), which
  waits the server's own few seconds for exiting sessions; another live session makes the server refuse (55006) and
  the failure propagates with nothing dropped; return `true`. A connection returned while its reset still runs is
  closed when the reset ends, as on disposal.

A database name, like every identifier, is quoted by the dialect, never spliced unquoted.

### 3.10 DDL operations and their PostgreSQL text

`SchemaOperations.Create(model, dialect)` turns the model into operations; `SqlDialect.Generate` writes each:

- column: `"<column>" <store type> [NOT NULL]`, then `GENERATED BY DEFAULT AS IDENTITY` for an `OnAdd` column of
  `short`, `int` or `long` with no default SQL, `DEFAULT <sql>` for a configured default SQL (the model's text,
  configured by the application, written verbatim); the sole `Guid` key generated on add has no default (saving
  generates it, `StateManager`).
- Saving omits an `OnAdd` column that holds its CLR default and an `OnAddOrUpdate` column, and reads them back
  (`SaveCommandBuilder`), so any other generated column needs a database default: a generated property that is
  neither an identity integer nor the sole `Guid` key and has no default SQL makes `EnsureCreatedAsync` throw
  `InvalidOperationException` before any statement, naming the property and the fix (`HasDefaultValueSql`, for
  example `gen_random_uuid()` for a `Guid`) (decision 18).
- primary key: `CONSTRAINT "<key name>" PRIMARY KEY ("<c1>", …)` in the table; none for a keyless type.
- index: `CREATE [UNIQUE] INDEX "<name>" ON <table> ("<c1>", …)`.
- drop: one `DROP TABLE IF EXISTS <t1>, <t2>, …`.
- schema-qualified names wherever the model names a schema.

Golden tests pin the text of each form.

### 3.11 Identifier lengths

The limit is 63 UTF-8 bytes for PostgreSQL, `StoreTypeMapping.MaxIdentifierBytes`, which the model build already
receives. The model build shortens a convention-generated key or index name (`PK_<table>`, `IX_<table>_<columns>`)
longer than the limit to its first bytes (cut on a character boundary) plus `_` plus the first 8 hex digits of the
SHA-256 of the full name, at most 63 bytes, so `RuntimeKey.Name` and `RuntimeIndex.Name` hold the database's names
for every later consumer (epic 16, migrations); two names that still collide within one schema fail `EnsureCreatedAsync` before any statement (plan K15).
A table, column, schema, explicitly named key or index, or a database name longer than the limit fails
`EnsureCreatedAsync` with `InvalidOperationException` naming each, before any statement (decision 14); queries are
unaffected by it (PostgreSQL truncates such a name the same way in every statement).

### 3.12 Tests

- Unit (`tests/Darkraise.Tests/Data`): `RawSqlText` parsing and its refusals; shape keys of raw roots (equal texts and
  hole types share a shape, a different text or hole type does not); golden SQL for raw roots with nothing composed
  and with each operator group composed (shared placeholder numbering, a hole used twice, a null hole); hole typing
  and refusals; exact-name column resolution; the tracking flag of each root kind; keyless model rules and the read-only refusals; ad hoc row type building and its failures; golden DDL
  for every column, key, index and schema form; name shortening; the ensure operations' decisions against a scripted
  source (none, all, some tables; transaction refusal); `ExecuteSql*` retries and failures against a scripted source;
  the gate check extended to raw roots and `ExecuteSql*` (hole sentinels never in the text); the generated-column
  refusal; name shortening at model build.
- Behaviour suite (PostgreSQL 14 and 18): each raw API end to end, composed and not; keyless tables and views; ad hoc
  row types and scalars; `EnsureCreatedAsync`/`EnsureDeletedAsync` in tables mode inside a scope schema, then a save
  and a query on the created tables; database mode on a uniquely named database; the some-tables refusal; a dependent
  view blocking `EnsureDeletedAsync` with nothing dropped; `DROP DATABASE` refused while another session is connected;
  two concurrent `EnsureCreatedAsync` calls; an array hole holding nulls round-tripping; a hole-less script of several
  statements; a failed `ExecuteSqlAsync` inside a user transaction leaving it usable.
  Existing tests keep their hand-written tables.
- NativeAOT data test app: the new rows run natively with the same counts as the xUnit host (CI's `Data runs agree`),
  floors raised.

### 3.13 README, guards and handed-on rows

`src/Darkraise/Data/README.md` gains `## Raw SQL` and `## Schema creation`, each with a sample held by a server test
(`// README:raw-sql`, `// README:schema`), stating decisions 10 to 15. G3's allow list gains nothing (ad hoc row
types build through delegates as entities do). Data-gates register row 9's raw SQL half closes with the gate check.
The porting guide rows (epic 15): no `DbParameter` holes; the text's own `$n` is not rewritten; a trailing semicolon
fails when composed; `EnsureDeletedAsync` drops only the model's tables unless `ManageDatabase`, and never forces;
`ExecuteSqlAsync` saturates at `int.MaxValue`; `SqlQuery<T>` never tracks; a text with holes is one statement (a
script runs only without holes); column names match exactly, so an alias needs quotes (`AS "Value"`); an ad hoc row
type needs a parameterless constructor and settable properties (no positional records).

### 3.14 Delivery

One branch `feat/data-raw-sql-schema` cut from `master` after `feat/data-linq-queries` merges; CI on the pushed branch
at the end (gate 5), the corpus dispatch (gate 6) only if `.github/workflows` changes.

## Acceptance

A1. [test, high] `FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {year}")` returns the matching books, tracked, with `year` sent as parameter `$1`; the same call with `AsNoTracking()` returns them untracked.
A2. [test, high] `FromSqlRaw("… WHERE \"Year\" > {0} AND \"Title\" <> {1}", 2000, "x")` and `SqlQueryRaw<T>` send each argument as a parameter in placeholder order, and `{{`/`}}` reach the server as single braces.
A3. [test, neg, high] For every raw API, no hole value (sentinel strings, numbers, dates, arrays, enums) appears in the command text, and the only text the module adds around the caller's is quoted identifiers, placeholders and the linq literals.
A4. [test, high] A raw root with `Where`, `OrderBy`, `Skip`/`Take`, `Select`, `First`, `Count` and `Any` composed is sent as `SELECT … FROM (<text>) AS "t0" …` with one placeholder numbering, and returns what LINQ to Objects returns over the uncomposed rows.
A5. [test, high] With nothing composed, the text is sent as written (holes renumbered) and columns are read by name: a reordered column list and an extra column work; a missing mapped column fails naming the column.
A6. [test, high] Two executions of one raw text with different hole values reuse one cached SQL text; a different text or a hole of a different type is a different cache entry; a null hole is sent untyped and the server infers its type.
A7. [test, neg, high] A hole of an unsupported type, a hole with an alignment or format, an index past the arguments, an unused argument or an unmatched brace fails before any I/O.
A8. [test, high] `SqlQuery<T>` maps an unregistered class by convention, a keyless registered type by its configuration (a `HasColumnName` honoured) and a scalar `T` from column `Value`; its results are never tracked.
A9. [test, high] A keyless entity type with `ToView("v")` reads the view through its set; `Add`, `Attach`, `Update`, `Remove`, `Entry` and `FindAsync` on it throw before any I/O; a query of a `ToView(null)` set without raw SQL throws before any I/O.
A10. [test, high] `ExecuteSqlAsync($"UPDATE … WHERE \"Id\" = {id}")` returns the rows affected; inside a user transaction it uses that transaction (a rollback undoes it); outside one a transient failure is retried and an outcome-unknown one is not.
A11. [test, high] On an empty schema, `EnsureCreatedAsync` returns `true` and creates every model table with its columns, identity, defaults, primary key and indexes, so a save and a query round-trip; a second call returns `false` and runs no DDL.
A12. [test, neg, high] When only some model tables exist, `EnsureCreatedAsync` throws naming the existing and the missing tables and creates nothing.
A13. [test, high] `EnsureDeletedAsync` drops exactly the model's tables (another table in the schema survives), returns `true`, then `false` on a second call; it never drops a schema.
A14. [test, neg, high] A view the model does not own that depends on a model table makes `EnsureDeletedAsync` fail with every model table still present.
A15. [test, high] With `ManageDatabase()`, `EnsureCreatedAsync` on a missing database creates it and its tables and returns `true`; `EnsureDeletedAsync` drops it and returns `true`, then `false`.
A16. [test, neg, high] With `ManageDatabase()`, `EnsureDeletedAsync` while another session is connected to the database fails and the database still exists; without `ManageDatabase()` no ensure operation creates or drops a database.
A17. [test, neg, high] Both ensure operations throw before any I/O while the context has a current transaction.
A18. [test, high] Golden DDL: each column form (store types, `NOT NULL`, identity, default SQL), a composite primary key, unique and non-unique indexes, schema-qualified names and a keyless table without a key are written exactly as §3.10 states.
A19. [test, high] A convention key or index name longer than 63 bytes is shortened deterministically to at most 63 bytes; an explicit name, table, column or schema longer than 63 bytes fails `EnsureCreatedAsync` before any statement.
A20. [test, high] The NativeAOT data test app runs the raw SQL and schema rows with the same counts as the xUnit host, with no new trim or AOT warning.
A21. [test, high] `HasKey` with `HasNoKey`, or a generated property on a keyless type, fails the model build with a collected failure.
A22. [test, high] The README's `## Raw SQL` and `## Schema creation` samples equal the server tests that run them.
A23. [test, high] An array hole holding null elements (`new int?[] { 1, null, 3 }`) reaches the server with its elements in order, nulls included, on PostgreSQL 14 and 18.
A24. [test, high] `ExecuteSqlRawAsync` with no arguments runs a script of several statements and returns the sum of their row counts; with a hole, a two-statement text fails with the server's error.
A25. [test, high] `ExecuteSqlRawAsync(sql, cancellationToken)` binds the token (a cancelled token cancels the command) and sends no parameter.
A26. [test, high] A failing `ExecuteSqlAsync` inside a user transaction leaves the transaction usable: a later save in it commits.
A27. [test, high] Two `EnsureCreatedAsync` calls started together on one model and an empty schema both complete without error, one returning `true` and the other `false`.
A28. [test, neg, high] A raw query whose alias differs from a mapped column only in case (`AS Value`, folded to `value`) fails naming the column whether or not an operator is composed on it.
A29. [test, neg, high] A generated property that is neither an identity integer nor the sole `Guid` key and has no default SQL makes `EnsureCreatedAsync` throw naming the property, before any statement.
A30. [test, high] A keyless set queried without `AsNoTracking`, a keyless entity inside a projection, and `SqlQuery<T>` over a keyed model entity leave the change tracker empty.
A31. [test, neg, high] An uncomposed `INSERT … RETURNING` through `SqlQuery<T>` whose connection breaks after the statement was sent is sent once and fails with `OutcomeUnknown` true, under a retrying strategy.
A32. [test, neg, high] An uncomposed raw read of a column whose store type the codec does not read without a cast (a `citext` column) fails naming the column and server type; the same query with an operator composed reads it.
A33. [test, high] `ExecuteScriptAsync` against a scripted server: several results, rows discarded, a pending reset and a pending `BEGIN` sent first, CopyIn refused with CopyFail, an error read through to ReadyForQuery, counts summed with a numberless tag counting 0.

## Riskiest assumption

That PostgreSQL accepts a caller's `SELECT` as a derived table with its holes as `$n` placeholders typed by the
client, and infers the type of a NULL sent with no type OID: the extended protocol's Parse message takes 0 for "let the
server infer" (https://www.postgresql.org/docs/current/protocol-message-formats.html, Parse), and a derived table may
be any `SELECT` (https://www.postgresql.org/docs/current/queries-table-expressions.html#QUERIES-SUBQUERIES). The driver
sends a fixed OID per kind today, so the untyped NULL is unverified against this driver — the plan's first task
verifies it on PostgreSQL 14 and 18.

## Critic findings

`.dforge/critic-2026-12-05-data-raw-sql-schema-design-report.md`: 2 Blocker, 1 High, 8 Medium, 4 Nit; every Blocker,
High and Medium finding is fixed in the text.

- [Blocker] Ad hoc row types cannot reach the class-constrained metadata types from `SqlQuery<T>` — fixed: §3.6 shapes
  them as projections through linq's unconstrained `NewShaper`, inside G3's allow list; `RowTypes` moves to `Query`.
- [Blocker] Array holes would lose null elements through linq's `Contains` plan — fixed: §3.4's raw array plan keeps
  them (A23).
- [High] Multi-statement texts fail on the extended protocol — fixed: decision 16 and §3.7 run a hole-less
  `ExecuteSql*` through the simple-query protocol; with holes, one statement, stated in the README (A24).
- [Medium] Where untracked results are enforced — fixed: §3.3's tracking flag (A30).
- [Medium] Concurrent `EnsureCreatedAsync` — fixed: decision 17's advisory lock, 42P04 counted as present (A27).
- [Medium] Per-table drops break on dependencies among model tables — fixed: one `DROP TABLE` statement (§3.9, §3.10).
- [Medium] Shortened names only in `SchemaOperations` — fixed: §3.11 shortens them at model build.
- [Medium] Generated columns without a database default — fixed: decision 18 refuses them (A29).
- [Medium] Missing `ExecuteSqlRawAsync(string, CancellationToken)` — fixed: §3.1 (A25).
- [Medium] Savepoint rule inside a user transaction — fixed: §3.7 uses the save savepoint (A26).
- [Medium] Case-insensitive uncomposed reads against quoted composed reads — fixed: §3.5 matches names exactly in both
  (A28).
- [Nit] Database mode with no `Database` set — fixed: §3.9 refuses it before I/O.
- [Nit] Wording of a hole used twice and of null holes — fixed: §3.3.
- [Nit] Ad hoc failure messages and positional records — fixed: §3.6 names the fix; §3.13 porting row.
- [Nit] `ClearIdle` against the pool minimum and resetting connections — fixed: §3.9.

## Review rulings

Fable round 1 (`.dforge/spec-review-2026-12-05-data-raw-sql-schema-design-1-report.md`): 34 rulings, none undecided;
open after round 1: Fable's own Blocker, answered by decision 19.

Critic Blocker and High answers, checked against the code:

- [Critic Blocker, ad hoc row types — fix holds] Keep §3.6 as written: `NewShaper<TResult>`, `ShaperFactory.Create<T>` and `TypedBindings.Create<TResult>` carry no class constraint (`Query/ProjectionShaper.cs:36,139`, `Query/EntityShaper.cs:33`), and the translator's `NewElement` and `Part` (`Query/QueryTranslator.cs:82,500`) already resolve members of a built object, so composition on an ad hoc row type needs no new element kind; correct §3.13's "build through delegates as entities do" to "build through `NewShaper` and `InvokerBinding`, which G3's list already holds".
- [Critic Blocker, array holes — fix holds] Keep §3.4's raw array plan: `PostgresParameterWriter.AddArray<T>` accepts `T?` and writes NULL elements (`PostgresParameterWriter.cs:73-129,177-213`); add that the plan writes through a closed switch on the element kind (no generic constructed at run time) and that its `Check` refuses a `Local` or mixed-`Kind` `DateTime` element before a connection is rented, since the driver refuses both only at write, after the rent (`PostgresParameterWriter.cs:101-106,262-273`), which would break A7's "before any I/O".
- [Critic High, scripts — design holds, stated implementation does not; Medium] Replace §3.7's "over its existing simple-query path" with: `ExecuteScriptAsync` is a new read loop in `PostgresConnection`, because `SimpleQueryAsync` (`PostgresConnection.cs:834-876`) accepts exactly one CommandComplete and breaks the connection on RowDescription, DataRow, a second CommandComplete, EmptyQueryResponse or CopyInResponse, and sends neither a pending state reset nor a pending `BEGIN` (those travel only in `WritePipeline`, `:749-765`); the new loop sends a pending reset first as its own Query (so a script never runs in the previous renter's session state), sends a pending `BEGIN` first, accepts any number of results, discards rows within `DatabaseLimits`, answers CopyInResponse with CopyFail as `PostgresRowReader.RefuseCopyAsync` does, breaks on CopyOutResponse, reads an error through to ReadyForQuery, and sums counts with `PostgresRowReader.RecordsFrom`; add it to §2's scope list and give it unit tests against a scripted server for each message kind.

My findings:

- [Blocker] An uncomposed data-modifying raw query is run twice after a broken connection — §3.5 promises that `INSERT … RETURNING` and a data-modifying `WITH` run through `FromSql`/`SqlQuery<T>`, and §3.8 runs raw queries "through `QueryExecutor` and `QueryStream` unchanged", which classify every failure as a read: `QueryExecutor.Classify` uses `SavePhase.Find` ("A query writes nothing", `QueryExecutor.cs:88-99`), which turns a connection broken after the statement was written into `IsTransient` true, `OutcomeUnknown` false (`SaveOutcome.cs:33`), and `RetryOperationAsync` then runs it again (`RetryingExecutionStrategy.cs:87-105`); without retries the caller is still told the outcome is known. State in §3.8: a raw root with nothing composed (the only form that can write, since PostgreSQL refuses a data-modifying statement in a derived table) is classified as a one-statement save is (`SavePhase.LoneStatementWritten` outside a user transaction, `UserTransaction` inside), for the buffered terminals and for a stream's opening, so a failure after the write keeps the driver's `OutcomeUnknown` and is never retried; a composed raw query keeps the read classification. Record it as author decision 19 and show it to the owner, because it narrows the "retries apply unchanged" clause of decision 6's question; add an acceptance row (scripted source: an uncomposed `INSERT … RETURNING` whose connection breaks after the write is sent once and throws with `OutcomeUnknown` true) and a README sentence.
- [Medium] §3.3's tracking flag cannot be computed where it is placed — `ShapeKey.Capture` has no model (`ShapeKey.cs:133-146`), a `DbSet` root is created before any model exists (`DbSet.cs:28`), and the README tracks entities inside projections (`README.md:479`), so a keyless entity inside `Select(x => new { x })` would still reach `ReadKey`. State instead: the root records only its origin (set, `FromSql`, `SqlQuery`) and `T`; whether `T` is a keyed entity, a keyless entity, an ad hoc row type or a scalar is resolved by the translator from the model and `ScalarTypes`; the cached shaper's tracking is `key.Tracking` and origin not `SqlQuery`, set in `QueryExecutor.Translate`; and `EntityShaper` never tracks a keyless type, decided once in its constructor. Extend A30 with a keyless entity inside a projection.
- [Medium] §3.5's "resolves each column to an ordinal once per result" contradicts §3.8's "unchanged" and is unsafe if done inside the cached shaper — shapers take fixed ordinals at construction (`ProjectionShaper.cs:15,203`, `EntityShaper.cs:106-110`) and one cached shaper serves every context of the model concurrently (`QueryCache.cs`, `QueryExecutor.cs:124`). State: for an uncomposed raw text the cached `QueryText` holds a binder; after `ExecuteReaderAsync`, on every attempt, `QueryExecutor.RunAsync` and `QueryStream.OpenAttemptAsync` pass it the reader, it maps each mapped column to its ordinal by exact comparison with `RowReader.GetFieldName`, and returns the shaper cached for that ordinal array (one entry in the usual case, replaced when the layout changes); no per-result state lives in a shared shaper; §3.8 reads "unchanged but for this bind step".
- [Medium] A mapped column name that appears twice in an uncomposed result fails naming it — today's `GetOrdinal` silently takes the first (`PostgresRowReader.cs:207-227`), while the composed form fails on the server with 42702; add the case to A5 so that adding an operator still never changes which names match.
- [Medium] `RowTypes` in `Darkraise.Data.Query` cannot call "the model's column rules" — they are private to `ModelConventions` in the root namespace (`ModelConventions.cs:181-312,393-441`), which `Query` may not reference (G5, architecture §3.1). State in §3.2 and §3.6: the per-property rules both need (the column name from `[Column]` or the property name, `[NotMapped]` and the property shapes through `PropertyScanner`, `ScalarTypes.TryClassify`, the store type from `[Column(TypeName)]` or the mapping) move into one internal type in `Darkraise.Data.Metadata`, called by `ModelConventions` and by `RowTypes`; no rule is written twice.
- [Medium] §3.6's "enum as number unless `[Column(TypeName)]` names a text type" is not a model rule and contradicts "the model's column rules" — the model stores an enum as text only under `HasConversion<string>()` (`ModelConventions.cs:399`), and `[Column(TypeName)]` only sets the store type. State: an ad hoc row type reads an enum property as its number always; an enum stored as text is read by registering the type (`HasNoKey().ToView(null)` with `HasConversion<string>()`), which the failure message and the porting row name; `[Column(TypeName)]` keeps its model meaning (the store type, which decides the composed read cast).
- [Medium] §3.6's "nullability" for ad hoc row types cannot follow nullable annotations through `NewShaper` — `TypedBinding` refuses NULL only for a non-nullable value type (`ProjectionShaper.cs:204`). State: an ad hoc row type and a scalar take the CLR type's nullability, as linq's projected DTOs do (NULL into a non-nullable value-type property fails as linq's reads do; a reference-type property takes null whatever its annotation; no `NullabilityReader`), and for null semantics a raw-source column is `MayBeNull` when its property or `T` is a reference type or `Nullable<T>`.
- [Medium] Uncomposed reads apply no read cast, composed reads do — the dialect casts a selected column whose store type its codec does not read (`SqlDialect.cs:405-416`, `PostgresSqlDialect.cs:53-63`), and the uncomposed text has no select list of the module's, so an entity or row type with such a column (`citext`, a PostgreSQL enum, `numeric` for an integer, `date` for `DateTime`) reads composed and throws the driver's `InvalidCastException` naming the column and server type uncomposed (`PostgresRowReader.cs:770-773`). State the rule in §3.5 after "Both forms therefore need the exact column names" (names match alike; types do not: uncomposed, the text casts the column itself, `"Name"::text AS "Name"`, or any operator is composed), add a README sentence, a porting row and a negative acceptance row; do not auto-wrap, since a wrapped `INSERT … RETURNING` cannot run.
- [Medium] §3.2 leaves PostgreSQL-specific behaviour in the root's `SchemaManager` — `pg_advisory_xact_lock`, SQLSTATEs 42P04 and 55006, `ClearIdle` (the root can reach neither `PostgresSource.Pool` nor a driver namespace) and the 5-second wait are provider facts. State: `SchemaManager` is provider-neutral (decides none, all or some; orders operations; runs dialect text; owns the transaction and the retry), and `DatabaseProvider.Schema` supplies the lock statement, the table-existence query (names passed as parameters to `to_regclass`, never spliced into a literal), database existence, create and drop with their tolerated SQLSTATEs, the maintenance source and the idle-pool clearing; the lock key is computed in the root and passed in. `ManageDatabase` is not part of the provider's `ModelKey`.
- [Medium] Database mode's races and transaction rules are incomplete in §3.9 — state: `CREATE DATABASE` counts 42P04 and also 23505 on `pg_database_datname_index` as "present" (PostgreSQL's own existence check races, and the loser then gets the unique violation); `DROP DATABASE` runs alone outside any transaction, as `CREATE DATABASE` does, and its 3D000 means a concurrent caller dropped it, so the call returns `false`; the advisory lock of decision 17 is taken only in the tables part (it is scoped to one database and needs a transaction), so database creation and deletion rely on those SQLSTATEs; the ensure transaction uses the server's default isolation level (read committed).
- [Medium] Decision 13's "a failed `EnsureCreatedAsync` leaves nothing behind" is false in database mode — state in decision 13 and §3.9: when `CREATE DATABASE` succeeded and the table creation then fails, the database stays (it cannot be created in a transaction); the next call finds it present and creates the tables.
- [Medium] Move the name-collision failure out of the model build (amends decision 14 and §3.11) — the model build only shortens; two key, index or table names that collide within one schema fail `EnsureCreatedAsync` before any statement, with the other DDL-only checks. A model that only queries hand-written tables builds today whatever its index names are, and §3.11 already says queries are unaffected by identifier rules; a build failure for a name only DDL uses would break such a model.
- [Medium] `ToView` on a keyed type is undefined in §3.6 — state (amends decision 8): `ToView(name)` or `ToView(null)` without `HasNoKey()` is a model build failure naming `HasNoKey()` (a keyed, updatable view is a candidate row); `ToView` replaces the type's table mapping, so the type has no table for the ensure operations whatever `ToTable` or `[Table]` says and its `HasIndex` calls create nothing; `[Key]` with `HasNoKey()` is keyless (fluent beats annotation), only `HasKey` with `HasNoKey` fails. Extend A21 and add a porting row (`[Keyless]` becomes `HasNoKey()`).
- [Medium] The row count is not Npgsql's (amends decision 16 and §3.7) — both forms return the sum of the driver's per-statement counts, the last number of each CommandComplete tag with `SELECT n` included and a tag without a number counting 0 (`PostgresRowReader.cs:423-434`); delete "as Npgsql reports it" and add the porting row "a text that changes no row returns 0, where EF Core over Npgsql returns -1".
- [Medium] §3.7 does not name the exception `ExecuteSql*` throws — state: the driver's `DatabaseException`, rewrapped only when the classification changes a flag, exactly as `QueryExecutor.Classify` does; never `DbUpdateException`, which carries entries.
- [Nit] Decision 6 and the uncomposed form — keep §3.5's "sent as written" (EF Core's behaviour, and what decision 4's "(EF Core)" implies); add to decision 6's record that the `FROM (<text>) AS …` source applies once an operator is composed.
- [Nit] Hole placeholders are not `SqlParameter`s — state in §3.4 that a hole reference is its own segment of `SqlRawSource`, numbered through the writer's `Number()` and never passed through `ParameterCast`, which casts any parameter whose store type is not its kind's written type (`SqlDialect.cs:239-244`); a null hole has no kind and no store type.
- [Nit] `ParameterEvaluator.Build` returns the constant itself for a slot that is a bare `ConstantExpression` and compiles nothing — otherwise every hole of every new raw shape compiles a lambda (`ValueSlots.cs:207-217`), and `FromSqlRaw` texts make shapes without bound; G2 is unaffected.
- [Nit] The cached raw root holds slots, not values — `QueryRootExpression.VisitChildren` is sealed and returns `this` (`QueryRootExpression.cs:26`), so state that `SlotWalker` rebuilds a raw root with each hole replaced by its `SlotExpression`, and that `ShapeHasher` and `ShapeComparer` gain the raw-root case (text, origin, hole types); the cached shape then keeps no argument alive.
- [Nit] Decision 18's "identity integer" is ambiguous — define it in §3.10 and A29 as an `OnAdd` property of `short`, `int` or `long` with no default SQL; an `OnAddOrUpdate` property of any type needs default SQL, and the README says its value is set on insert only, since computed columns are out of scope.
- [Nit] The read-only refusal of a keyless type is enforced in `StateManager` (`Track` and the entry lookup), not in `DbSet`, so `DbContext.AddRange(object[])` and its siblings are covered (`DbContext.cs:212-233`); say so in §3.6.
- [Nit] The translator's paging Warning reads `entityType.ClrType.Name` (`QueryTranslator.cs:421-428`), which is unset for an ad hoc or scalar root — state that a raw root's Warning names `T`.
- [Nit] Array holes are arrays only — add the porting row "a `List<T>` hole is refused: pass `.ToArray()`", and make the unused-argument message mention that a `string[]` passed alone to a raw form is spread over the holes by C# (`(object)tags` passes it as one).
- [Nit] Add the porting rows: an argument no hole uses is refused (EF Core sends it); `FromSqlInterpolated` and `ExecuteSqlInterpolatedAsync` are `FromSql` and `ExecuteSqlAsync`; a query's server error inside a user transaction aborts it, raw queries included (`README.md:503`), while `ExecuteSqlAsync` takes the savepoint.
- [Nit] A script is the caller's as a whole — state in §3.7 and the README that a hole-less text holding `BEGIN`, `COMMIT` or `ROLLBACK` defeats the retry and savepoint guarantees (a retried script repeats what it committed), as decision 5 already says of concatenated text.
- [Nit] Both ensure operations enter the context's concurrency detector, as `ExecuteSql*` does; a model with no table returns `false` from both in tables mode and runs nothing.
- [Nit] `to_regclass` also finds a view, index or sequence of a model table's name — state that such a relation counts as existing, and that `DROP TABLE` then fails with nothing dropped.
- [Nit] §3.5 names `RowReader.GetName`; the member is `GetFieldName` (`RowReader`, `PostgresRowReader.cs:200`).
- [Nit] A6 says a hole of a different type "is a different text"; §3.3 says it is a different shape that may write the same text — reword A6 to "a different cache entry", and state that an array hole with and without a null element are two entries of one shape (`NullPattern` gives a collection slot an element bit, `ValueSlots.cs:517-543`).
- [Nit] §3.13's "stating decisions 10 to 15" becomes "10 to 19"; A19 gains the database name §3.11 lists.
- [Nit] Add to §3.13 the notes this epic owes other documents: architecture §3.2 (`ParameterWriter.AddNull()`, the internal `ExecuteScriptAsync`), §3.14 (`RowTypes` beside the model and its caches), and the Data entries of `CLAUDE.md`.

Fable round 2 (`.dforge/spec-review-2026-12-05-data-raw-sql-schema-design-2-report.md`), checking only decision 19:
its open High (a stream's later steps) is answered by decision 19's "every step of a stream"; no Blocker or High
remains open.

- [Round 1 Blocker — answer holds for the paths it names] Keep decision 19, §3.8's first paragraph and the "ruling governs" line as written. Checked against the code: `SaveOutcome.Classify(SavePhase.LoneStatementWritten, …)` returns the driver's two flags unchanged (`SaveOutcome.cs:31`); every failure the driver raises after a pipeline was sent carries `IsTransient` false and `OutcomeUnknown` true (a broken read and a closed connection, `Protocol/MessageReader.cs:196-203,423-439`; a timeout once sent, `WritePump.cs:73-79`; a `FATAL` server error, `ServerErrors.cs:21-30`), so `RetryingExecutionStrategy.IsRetried` is false (`RetryingExecutionStrategy.cs:105`) and the statement is sent once; a failure before the pipeline was sent keeps `IsTransient` true and `OutcomeUnknown` false (`PostgresConnection.cs:886-902`, connect failures `:914-972`) and is still retried, which is right because nothing ran. Inside a user transaction `SavePhase.UserTransaction` gives the same flags as `SavePhase.Find` (`SaveOutcome.cs:33`), which is right because the connection's end rolls the transaction back. Inside a strategy delegate with no transaction `OperationRetries` is null (`DbContext.cs:73-76`) and the phase is still `LoneStatementWritten`, so `IExecutionStrategy.ExecuteAsync` does not replay the delegate either. Consistency: decision 19 narrows only the "retries apply unchanged" clause of decision 6's question and says so; it matches decision 12 (`ExecuteSqlAsync` is classified the same way), leaves decision 4 intact (a composed query keeps the read classification) and touches none of decisions 1-3, 5 and 7. The README sentence round 1 asked for is carried by round 1's Nit that widens §3.13 to "decisions 10 to 19".

- [High, open] A stream's steps after its first row are still classified as a read — decision 19 covers "the buffered terminals and a stream's opening", but `QueryStream.Enumerator.NextAsync` classifies through the same `QueryExecutor.Classify` (`QueryStream.cs:137-149`, `QueryExecutor.cs:88-99`), so for an uncomposed `INSERT … RETURNING` read with `AsAsyncEnumerable()` a connection that breaks after the first row is rewrapped as `IsTransient` true, `OutcomeUnknown` false. The module does not retry that step, but `IExecutionStrategy.ExecuteAsync` replays its delegate on exactly those flags (`RetryingExecutionStrategy.cs:52-83,105`) and the statement is sent a second time; without a delegate the caller is still told the outcome is known, against the README's contract that the two flags say what a caller may retry (`README.md:347`). The statement may have committed: the pipeline's Sync was sent with it. Amend decision 19 and §3.8: the write classification applies to every step of an uncomposed raw stream (its opening and each later `MoveNextAsync`), so the exception of any step after the statement was sent keeps the driver's flags; a composed stream keeps the read classification on every step. Nothing else about streams changes (later steps were never retried). This extends decision 19 in the direction already shown to the owner and narrows no further clause of decision 6.

- [Medium] A31 covers one of the paths decision 19 names — it tests a buffered terminal outside a transaction only. Extend A31 (scripted source, `ScriptStep.Fail(Errors.Broken())` as `tests/Darkraise.Tests/Data/Query/QueryFailureTests.cs` uses it), under a retrying strategy, to: (a) a buffered terminal: sent once, `OutcomeUnknown` true, the driver's exception unwrapped; (b) a stream whose opening breaks after the send: the same; (c) a stream that breaks on a later step: `OutcomeUnknown` true, and an enclosing `ExecuteAsync` delegate runs once; (d) inside a user transaction: `IsTransient` true, `OutcomeUnknown` false, sent once; (e) the uncomposed query whose rent or send fails: retried, so the fix cannot be "never retry"; (f) the same text with an operator composed and the same break after the send: sent twice, the read classification kept. Add "the classification of raw queries" to §3.12's unit list beside "`ExecuteSql*` retries and failures".

- [Medium] "the only form that can write" is false as worded (the error is round 1's parenthesis, copied into decision 19) — a statement-level write (`INSERT`/`UPDATE`/`DELETE … RETURNING`, a data-modifying `WITH`) can run only uncomposed, but a text that calls a function which writes (`SELECT * FROM place_order({id})`, `SELECT nextval(…)`) runs composed as well, is then classified as a read, and is sent again after a broken connection. Reword decision 19 to "the only form in which a data-modifying statement can run", and state in §3.8 and the README: the module does not inspect the text (decision 11), so a text that writes through a function is classified by its form alone; run it with nothing composed, or through `ExecuteSqlAsync`, to have it never sent twice. Add the porting row (EF Core's retrying strategy also re-runs such a query). No detection is added: the text is the caller's, as decision 5 says.

- [Nit] Where the classification lives, so the plan does not guess — the cached `QueryText` records that its text is an uncomposed raw text (decided once in `QueryExecutor.Translate`, where round 1 already puts the binder; the flag is shared by every context of the model, so it holds nothing of a context); `QueryExecutor.Classify` takes the phase instead of fixing `SavePhase.Find`; each attempt computes the phase from its own context before the rent, as `SaveExecutor` captures `user` (`SaveExecutor.cs:53,61-64`): `Renting` until the rent returns, then `LoneStatementWritten` with no current transaction or `UserTransaction` with one; a stream's enumerator keeps the phase of its opening for its later steps (a transaction cannot begin, commit or roll back under the hold, `ContextConnection.cs:37`, `ContextTransaction.cs:67,91`). `SaveOutcome`, `SavePhase` and `RetryingExecutionStrategy` need no change.

- [Nit] §3.8 and the README's query paragraphs still describe the read classification without exception — §3.8's "wrapped exactly as a linq query's" and "retries until the first row", and the README's "A query's `DatabaseException` is classified and wrapped as `FindAsync`'s is" and "a stream is retried only until it hands out its first row" (`README.md:483`), each gain the exception: an uncomposed raw query outside a user transaction rethrows the driver's exception unchanged (the classification changes no flag) and is retried only for a failure before its statement was sent. The README's flag table (`README.md:349-357`) gains a row for it, and the sentence says the cost plainly: this holds for a plain `SELECT` too, which is no longer retried after a break while its rows are read; compose an operator, or retry in the caller, when the text only reads.

- [Nit] Decision 19 takes the save's classification and nothing else of a one-statement save — not the cancel hold of `LoneReads` (`SaveExecutor.cs:596-637`) and not the row-count checks. State in §3.8 and the README that an uncomposed raw statement cancelled after it was sent throws `OperationCanceledException` as every query does, with no flag, and may have run; no code is added for it.
