# Data bulk statements, concurrency tokens and savepoints — design

**Written 2026-12-08.** Data programme epic 18 (`docs/dforge/registers/2026-11-28-data-programme.md` row 18; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R31), on the saving of
`docs/dforge/specs/2026-12-02-data-context-saving-design.md`, the query pipeline of
`docs/dforge/specs/2026-12-03-data-linq-queries-design.md` and its extensions by epics 16 and 17. darkraise-framework at
`472c7c31e` (the head of epic 17's branch, which `master` holds before this epic's branch is cut, decision 2), branch
`feat/data-bulk-concurrency` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-08-data-bulk-concurrency.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29).
2. **Epic 17's branch.** `feat/data-grouping-subqueries` was finished but neither pushed nor in `master`, and this
   epic builds on its translator. Asked: push it for CI and merge it locally when green (recommended), stack this epic
   on it, or leave the merge to the owner. Answer: **"Push, CI, merge locally (Recommended)"**. This epic's branch is
   cut from the `master` that holds epic 17.
3. **Which concurrency tokens.** Asked: both kinds (recommended), application-managed only, or the row version only.
   Answer: **"Both kinds (Recommended)"**: application-managed tokens (`IsConcurrencyToken`, `[ConcurrencyCheck]`) and
   the database-managed row version (`IsRowVersion`, `[Timestamp]` on a `uint`, mapped to PostgreSQL's `xmin` system
   column as Npgsql's provider does).
4. **What a caller gets to resolve a conflict.** Asked: `ReloadAsync` plus database values with no `PropertyValues` type
   (recommended), EF Core's full surface, `ReloadAsync` only, or nothing new. Answer: **"EF Core's full surface"**:
   `PropertyValues` with `OriginalValues`, `CurrentValues`, `SetValues` and `ToObject`, `GetDatabaseValuesAsync`,
   `ReloadAsync` and a settable `PropertyEntry.OriginalValue`, so EF Core's documented resolution code ports.
5. **Which queries may end in a bulk statement.** Asked: any query over one entity (recommended), filters only (the
   do-less option), or everything EF Core takes. Answer: **"Any query over one entity (Recommended)"**: a plain filter
   becomes `UPDATE`/`DELETE … WHERE` directly; any other query whose element is still the entity is written through a
   keyed subquery joined back to the table; a projected join pair as the target (`x => x.o.Name`) is refused.

Proposed by the author (each stated where the design uses it, and shown to the owner at the spec review):

6. **`ExecuteUpdateAsync` takes EF Core 10's signature**, `Action<UpdateSettersBuilder<TSource>>` (read from the
   10.0.15 package's documentation file, 2026-12-08), not EF Core 7 to 9's expression over `SetPropertyCalls<T>`: the
   porting guide targets EF Core 10, and the caller writes no expression of a generic method call. The module's own
   marker call per `SetProperty` (§3.2) is built inside `SetProperty<TProperty>` from the method of a delegate over the
   marker closed on `TSource` and `TProperty`, never with `MakeGenericMethod`, so NativeAOT keeps it.
   The synchronous `ExecuteUpdate` and `ExecuteDelete` are not declared (architecture decision 4).
7. **A bulk statement is a terminal operator of the query pipeline** (§3.2): its source is translated as a query, its
   text is cached by shape, and every value is a parameter. The translator classifies the translated source as
   **direct** (one table, a predicate) or **keyed** (anything else), and the dialect writes each.
8. **The keyed form on PostgreSQL is `UPDATE … FROM (select) … WHERE` and `DELETE … USING (select) … WHERE`**, the
   derived table carrying the target's key columns and, for an update, one column per value a set value reads from
   outside the target row (probe P4, §5). A set value is written in the `SET` list and reads the element's own columns
   from the target row, so the server computes it from the row it locks and a change another transaction committed
   meanwhile is not overwritten (§3.2; critic finding 1). The one exception is an element whose own columns come
   from a raw SQL root: its values are the root's row, read from the statement's snapshot, and they do overwrite such
   a change. The SQL tree's nodes are provider-neutral; the keyed text is each dialect's.
9. **A bulk statement executes as `ExecuteSqlAsync` with holes does** (§3.3): through the retrying strategy outside a
   user transaction, inside a save savepoint within one, classified as a one-statement save, returning an `int` count.
10. **A bulk statement never reads or changes the tracker, and never checks or advances a concurrency token** (EF
    Core's rule). The caller filters on a token in `Where` and sets it with `SetProperty` when it wants to.
11. **A token is checked by value in the `WHERE` of `UPDATE` and `DELETE`** (§3.5): the parameter is the entry's
    original value; a nullable token compares with `IS NOT DISTINCT FROM`. A conflict is the existing row-count check
    and the existing `DbUpdateConcurrencyException`; the module never changes an application-managed token itself.
12. **The row version on PostgreSQL needs no new scalar kind and no driver change** (§3.4, §3.6): a `uint` property is
    bound as `ScalarKind.Int64`, read as `"xmin"::text::bigint` and compared as `"xmin" = $n::text::xid` (probes P1
    and P2: PostgreSQL has no cast between `xid` and `bigint`, and has both through `text`). `uint` is mapped only as a
    row version; `uint` as an ordinary column stays out. Amended in execution (Task 11, commit ad6bcc37c): the driver
    changed in one place. A raw SQL root of a row-versioned type selects `xmin` itself and the server sends it as
    `xid`, which no cast of the module reaches, so the driver's integer codec reads a 4-byte `xid` widened. No scalar
    kind was added.
13. **What a row version maps to is the provider's answer.** PostgreSQL accepts `uint` only; `[Timestamp]` on a
    `byte[]` (SQL Server's form) fails the model build with a message naming `uint` and `xmin`.
14. **`PropertyValues.Properties` is the list of property names** (`IReadOnlyList<string>`), because the module has
    no public metadata type; EF Core's loop `foreach (var property in values.Properties) … values[property]` compiles
    unchanged. `SetValues(object)` takes an instance of the entry's entity type only: reading an arbitrary object's
    properties by name through `object` needs reflection that NativeAOT cannot keep (guard G3). A generic overload
    over an annotated type parameter could copy from a DTO without that reflection; it is a candidate row (§2), not
    part of this epic.
15. **A write of the original value of a property generated on add or update sets its current value too** (§3.7): the
    application never writes such a property, so the write states what the row holds. Without this rule
    `OriginalValues.SetValues(databaseValues)` would leave the row version differing from its snapshot, which change
    detection refuses. A write of its current value never moves the value a save checks: the current view (its
    indexer and `SetValues`) skips the property, as EF Core's save ignores it, and `PropertyEntry.CurrentValue`
    keeps the refusal it gives today, as does assigning the entity's own property at change detection.
16. **`ReloadAsync` follows EF Core** (§3.7): the row's values become current and original and the state `Unchanged`;
    a missing row detaches the entry unless it is `Added`.
17. **Savepoint names are tracked by the transaction** (§3.8): a name is a quoted identifier, names beginning
    `darkraise_save_` are reserved, and rolling back to or releasing a name the transaction does not hold is refused
    before any I/O, because the server's refusal (SQLSTATE 3B001) aborts the whole transaction (probe P5). A rollback
    or release that was sent drops its names unless the server answered it with an error, which means it did not
    run; one whose answer was not read (a broken connection, a timeout) drops them, so the transaction never holds a
    name the server may have destroyed.
18. **`RollbackToSavepointAsync` leaves the tracker alone**, as EF Core does: entities saved after the savepoint stay
    `Unchanged` although their rows are gone. The README says so.
19. **The three savepoint texts come from the dialect**, the internal `darkraise_save_<n>` ones included (their
    PostgreSQL text does not change), so the next provider writes its own (`SAVE TRANSACTION` on SQL Server).
20. **`Include` before a bulk statement is ignored**, as the terminals that read no entity (`CountAsync`,
    `AnyAsync`) already ignore it: the query's element is still the entity, which decision 5 admits, and a caller
    handed a query by a repository cannot take its `Include` off. `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery`
    are accepted and change nothing either. The author first proposed a refusal; Fable's review ruled that it
    narrowed decision 5, and the owner chose **"Right (Recommended)"** for A6 as written here (2026-12-08).

Answered at the spec review (2026-12-08):

21. **The four statements rated below high.** A6 (an `Include` is ignored), A18 (`Properties` is a list of names),
    A20 (`SetValues(object)` refuses a DTO in this epic) and A28 (an unknown savepoint name is refused before any
    I/O): **"Right (Recommended)"** for each.
22. **Epic 17's merge.** Its push run 47880491939 is red only on four tests of other programmes (`PngApngQa a27`
    twice, Git `A12`, `TestingPlatformToolingAcceptance a10`), with every data step green. Asked: merge once the
    corpus dispatch's `Corpus tests` step is green and its only failures are those four (recommended), merge now, or
    do not merge. Answer: **"Merge if corpus step green (Recommended)"**.
23. **Approval.** **"Approve and run unattended"**.

Early CI: none

Finish: merge

Worktree: in-place

`Finish:` and `Worktree:` follow the owner's rules of 2026-11-29 (merge a green data branch into local `master`; data
work only in `../darkraise-framework-ef`). `Early CI:` is the owner's answer at the spec review, "No early run (Recommended)".

## 1. Goal

Three things an application that writes concurrently needs and the base lacks. A query can end in
`ExecuteUpdateAsync` or `ExecuteDeleteAsync` and change every row it selects in one parameterized statement, with no
entity loaded. A save detects that a row changed since it was read, through application-managed tokens or the
database's row version, throws the typed `DbUpdateConcurrencyException`, and gives the caller EF Core's surface to
resolve it. A user transaction takes named savepoints, rolls back to them and releases them. All of it runs against
PostgreSQL 14 and 18, publishes with NativeAOT at zero warnings, and keeps every statement of epics 12 to 17 unchanged
for a model that uses none of it.

## 2. Scope

In (register rows 1 to 6):

- R31, bulk statements (rows 1 and 6): `ExecuteUpdateAsync` and `ExecuteDeleteAsync` over any query whose element is
  an entity of the model mapped to a table, `UpdateSettersBuilder<TSource>` with both `SetProperty` overloads, the
  direct and keyed forms, the shape cache, execution inside and outside a user transaction.
- R31, concurrency tokens (rows 2 and 4): `IsConcurrencyToken`, `[ConcurrencyCheck]`, `IsRowVersion`, `[Timestamp]`;
  the token conditions of a save's `UPDATE` and `DELETE`, chained saves included; `uint` as PostgreSQL's `xmin`, read
  back after each write and readable in queries.
- Conflict resolution (row 5): `EntityEntry.CurrentValues`, `OriginalValues`, `GetDatabaseValuesAsync`, `ReloadAsync`;
  `PropertyValues`; a settable `PropertyEntry.OriginalValue`.
- R31, savepoints (row 3): `IDbContextTransaction.CreateSavepointAsync`, `RollbackToSavepointAsync`,
  `ReleaseSavepointAsync`, `SupportsSavepoints`.
- Golden SQL, behaviour-suite rows on postgres-14 and postgres-18 (under the JIT and in the NativeAOT app), the gate
  check, README and porting-guide text, the raised CI test floors.

Out (candidate rows, added when a consumer needs one):

- A bulk statement whose target is picked out of a projected pair (`Join(…).ExecuteUpdateAsync(s =>
  s.SetProperty(x => x.o.Name, x => x.c.Name))`, decision 5); `ExecuteUpdate` of a property through a navigation;
  `RETURNING` from a bulk statement; a bulk `INSERT … SELECT`; the synchronous forms (decision 6).
- `uint` as an ordinary column; a row version of any other type on PostgreSQL (decision 13); a client-incremented
  version (the module adding 1 to a token by itself); a token on a keyless entity type.
- `PropertyValues` members that need public metadata (`EntityType`, `StructuralType`, the `IProperty` indexer and
  `GetValue<TValue>(IProperty)`), complex-property members, `SetValues` from a DTO or an anonymous object (decision
  14); `EntityEntry.Reload` and `GetDatabaseValues` (synchronous); `DbUpdateConcurrencyException`'s public
  constructors.
- `Database.AutoSavepointsEnabled` (a save in a user transaction always takes its own savepoint); savepoints created
  by raw SQL text, which the transaction's bookkeeping does not see (§3.8); `IDbContextTransaction.TransactionId` and
  the synchronous savepoint methods.
- The sample app, which keeps its eleven scenarios, and the R8 benchmark rows.
- The other providers. For their epics: SQL Server has `rowversion` (`byte[]`) and `SAVE TRANSACTION` with no release;
  MySQL and SQLite have no row version type; MySQL refuses a subquery on the target table of a `DELETE` unless it is
  materialized; SQLite has `UPDATE … FROM` since 3.33 and no `DELETE … USING`.

## 3. Design

### 3.1 The public surface

```csharp
namespace Darkraise.Data;

public static class DataQueryableExtensions   // existing class, two members added
{
    public static Task<int> ExecuteDeleteAsync<TSource>(
        this IQueryable<TSource> source, CancellationToken cancellationToken = default);

    public static Task<int> ExecuteUpdateAsync<TSource>(
        this IQueryable<TSource> source,
        Action<UpdateSettersBuilder<TSource>> setPropertyCalls,
        CancellationToken cancellationToken = default);
}

public interface IDbContextTransaction : IAsyncDisposable   // existing interface, four members added
{
    bool SupportsSavepoints { get; }
    Task CreateSavepointAsync(string name, CancellationToken cancellationToken = default);
    Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken = default);
    Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken = default);
}

namespace Darkraise.Data.Query;

public sealed class UpdateSettersBuilder<TSource>   // constructed only by ExecuteUpdateAsync
{
    public UpdateSettersBuilder<TSource> SetProperty<TProperty>(
        Expression<Func<TSource, TProperty>> propertyExpression,
        Expression<Func<TSource, TProperty>> valueExpression);

    public UpdateSettersBuilder<TSource> SetProperty<TProperty>(
        Expression<Func<TSource, TProperty>> propertyExpression, TProperty valueExpression);
}

namespace Darkraise.Data.Metadata.Builders;

public sealed class PropertyBuilder<TProperty>   // existing class, two members added
{
    public PropertyBuilder<TProperty> IsConcurrencyToken(bool concurrencyToken = true);
    public PropertyBuilder<TProperty> IsRowVersion();
}

namespace Darkraise.Data.ChangeTracking;

public abstract class EntityEntry   // existing class, four members added
{
    public PropertyValues CurrentValues { get; }
    public PropertyValues OriginalValues { get; }
    public Task<PropertyValues?> GetDatabaseValuesAsync(CancellationToken cancellationToken = default);
    public Task ReloadAsync(CancellationToken cancellationToken = default);
}

public sealed class PropertyEntry   // existing class: OriginalValue gains a setter
{
    public object? OriginalValue { get; set; }
}

public abstract class PropertyValues   // no public constructor
{
    public IReadOnlyList<string> Properties { get; }
    public object? this[string propertyName] { get; set; }
    public TValue GetValue<TValue>(string propertyName);
    public bool TryGetValue<TValue>(string propertyName, out TValue value);
    public void SetValues(object obj);
    public void SetValues(PropertyValues propertyValues);
    public void SetValues<TProperty>(IDictionary<string, TProperty> values);
    public object ToObject();
    public PropertyValues Clone();
}
```

Every new public type and member carries `[Experimental("DRDATA001")]` and XML documentation (CS1591 is an error in
the folder). `System.ComponentModel.DataAnnotations`' `[ConcurrencyCheck]` and `[Timestamp]` are read from the entity,
as the other annotations are. `IDbContextTransaction` has one implementation in the module; an application's own
test double of it stops compiling, which the interface's `[Experimental]` mark allows.

### 3.2 Bulk statements: from the call to the text

**The tree.** `ExecuteDeleteAsync` hands the source's expression to the pipeline under a new terminal operator,
`ExecuteDelete`. `ExecuteUpdateAsync` runs the caller's delegate once on a new builder (an exception from the delegate
propagates unchanged), then wraps the source's expression in one internal marker call per `SetProperty`, in call
order, each holding the property lambda and either the value lambda or the value as a constant of `TProperty`, under
the terminal `ExecuteUpdate`. The markers are ordinary method calls to the shape key: a lambda is structure, a
constant or a captured value is a slot. Two calls that differ only in values share one cached text, and a value never
reaches the text (gate 9).

**The source.** The translator translates the source as it translates any query, then requires its element to be an
entity of the model whose type maps to a table. The check of sets and roots of another context instance runs as for a
query. A paged source with no total order logs the paging Warning as a query does.

**Classification.**

| Form | When | What it writes |
|---|---|---|
| direct | the translated source is one table and a predicate: no join, no derived table, no raw SQL root, no set operation, no `Skip`/`Take`, no `Distinct`, and no set value needed a join | the target under the source's own alias, the set list, the source's predicate |
| keyed | anything else | the target under a fresh alias, and the source as a derived table that selects the target's key columns and, for an update, one column per value a set value reads from outside the target row; the target's key equals the derived table's key columns; the set list reads the element's own columns from the target |

An ordering without `Skip` or `Take` orders no set of rows and is dropped from both forms. A predicate or a set value
that holds a collection subquery (`a.Entries.Any(…)`, `a.Entries.Sum(e => e.Amount)`) is an expression correlated to
the target and stays direct; one that reads a reference navigation (`a.Branch.Name`) joins and is keyed. The keyed
form needs a key: a keyless entity type takes the direct form only. A derived table may hold a key more than once (a
`Concat`, a `SelectMany` through a skip navigation); every value it carries is computed from the element's own row
and that row's joins, so the copies agree, PostgreSQL changes each target row once, and the count is the number of
target rows. A raw SQL root is the exception: one that returns a key twice with different values updates the row
from one of them, which the README states.

**Set values in the keyed form.** A set value is an expression of the `SET` list, not a column of the derived table.
Where it reads a property of the element, it reads the target row's column (`"u"."Balance"`); a collection subquery
in it is correlated to the target as in the direct form. Only what the target row does not hold travels through the
derived table, one column per distinct value: a column of a joined table (`"b"."Rate"`), and, when the element's own
columns come from a raw SQL root (the root itself, or a set operation with such an operand), every element column
the set values read, since that root's row need not equal the table's. A raw SQL root elsewhere in the source (the
root of a `SelectMany` through a navigation, the inner side of a `Join` whose result is the outer entity) changes
nothing: the element's row is the table's. Under
READ COMMITTED PostgreSQL waits for a row another transaction is changing, takes its newest version, and re-checks the
statement's `WHERE` against it while keeping the derived table's row: a value computed inside the derived table would
write the element's old columns back over the committed change, and a value of the `SET` list is computed from the
row as it now is (decision 8; probe P6 of §5, which the plan's first task runs).

**What a keyed statement does not re-check** (README text). The rows it changes and the joined values it writes are
chosen from the statement's snapshot. A row another transaction changed and committed while the statement waited for
it is still updated or deleted, although it may no longer match the query, and a value read through a navigation is
the one of the row's foreign key as the snapshot held it. Over a raw SQL root the set values read the root's row
from the snapshot as well, so a change committed while the statement waited is overwritten. A direct statement
re-checks its predicate against the newest row and computes its values from it. A caller who needs that writes the
statement with a plain filter over the set, or runs it in a transaction at `RepeatableRead`, where the server
refuses it with SQLSTATE 40001.

**Set values.** A property lambda is `e => e.Property` or `e => EF.Property<T>(e, "Name")` over the element itself,
naming a mapped scalar property; shadow properties and key properties included. A value is translated in the
element's scope by the expression translator and typed against the target column exactly as the right-hand side of
`e.Property == value` is: the dialect's parameter cast, an enum by its storage, and a `DateTime` whose `Kind` does not
match its column refused before any I/O. A `null` for a column that refuses it is the server's error (SQLSTATE 23502).
A value that is an expression is written as translated, with no cast added: one whose SQL type has no assignment cast
to the column's store type (a `text` expression into a `jsonb` column) is the server's error (SQLSTATE 42804).

**SQL tree and dialect.** `Darkraise.Data.Sql` gains `UpdateExpression` and `DeleteExpression`: the target table and
alias, the setters (column and expression), and either a predicate (direct) or a select with the key pairs (keyed).
`SqlDialect.Generate` has an overload for each, returning the text and its placeholders as for a select. PostgreSQL's
texts (aliases as the translator numbers them; the golden tests hold the exact strings):

```sql
-- direct
UPDATE "Accounts" AS "a" SET "Balance" = "a"."Balance" * $1, "Note" = $2 WHERE "a"."Status" = $3
DELETE FROM "Entries" AS "e" WHERE "e"."At" < $1

-- keyed
UPDATE "Accounts" AS "u" SET "Balance" = "u"."Balance" * "s"."v0", "Note" = "s"."v1"
FROM (SELECT "a"."Id" AS "k0", "b"."Rate" AS "v0", "b"."Name" AS "v1"
      FROM "Accounts" AS "a" LEFT JOIN "Branches" AS "b" ON …) AS "s"
WHERE "u"."Id" = "s"."k0"

UPDATE "Accounts" AS "u" SET "Balance" = "u"."Balance" * $1
FROM (SELECT "a"."Id" AS "k0" FROM "Accounts" AS "a" ORDER BY "a"."Id" LIMIT $2) AS "s"
WHERE "u"."Id" = "s"."k0"

DELETE FROM "Entries" AS "u"
USING (SELECT "e"."Id" AS "k0" FROM "Entries" AS "e" ORDER BY "e"."At" LIMIT $1) AS "s"
WHERE "u"."Id" = "s"."k0"
```

A `SET` target is written unqualified, which PostgreSQL requires (probe P4). A composite key adds one `AND` per key
column.

**Refusals**, each before a connection is rented, none caching a text (§3.9 lists the exception types): an element
that is not an entity (a projection, a grouped query, a `Database.SqlQuery<T>` row type); an entity type mapped to a
view; a keyless entity type in a query that needs the keyed form; a property lambda that is not a mapped scalar
property of the element (a navigation, a navigation's property, a method call); a builder with no setter; the same
property set twice; a row version as the target. An `Include` on the source is ignored (decision 20): the statement
is the one the query without it writes.

### 3.3 Bulk statements: execution

A new internal `BulkExecutor` beside `RawSqlExecutor`, with its rules:

- The operation enters the context's concurrency detector under the name `ExecuteUpdateAsync` or `ExecuteDeleteAsync`,
  and is refused while a stream holds the context's connection.
- Outside a user transaction it is one statement in autocommit, run through the retrying strategy as
  `SaveChangesAsync` is: a transient failure is retried, an outcome-unknown one never. A failure throws the driver's
  `DatabaseException`, rewrapped only when the classification of a one-statement save changes a flag, and never a
  `DbUpdateException`.
- Inside a user transaction it runs in a save savepoint (`darkraise_save_<n>`) sent in the same batch, rolled back to
  on failure so the transaction stays usable and holds nothing of the statement; the release travels with the next
  command, and the accepted statement is recorded for the retrying strategy's replay rule (saving decision 17). A
  bulk statement leaves the tracker alone, so replaying it would be safe; it is recorded all the same, on purpose, so
  every write in a user transaction follows the one rule `ExecuteSqlAsync` already follows.
- The result is the server's row count as an `int`; a count over `int.MaxValue` returns `int.MaxValue` and logs a
  Warning, as `ExecuteSqlAsync` does. A statement that matches no row returns 0 and throws nothing.
- The SQL is logged at `Information`, its values only under sensitive data logging. A cancelled token throws
  `OperationCanceledException`, and a statement cancelled after it was sent may have run.
- The tracker is not read and not changed (decision 10): an entity the context tracks keeps its values, its snapshot
  and its state, and a later save writes from them. Foreign keys are the database's to enforce: a delete the schema
  restricts fails with SQLSTATE 23503, a cascading one cascades on the server, and the client-side delete behaviours
  do not run.

### 3.4 Concurrency tokens: the model

- `IsConcurrencyToken()` and `[ConcurrencyCheck]` mark an application-managed token; `IsConcurrencyToken(false)` clears
  the annotation, the fluent call winning as for every facet. Any mapped scalar property may be one: nullable, shadow,
  an enum, a database-generated one. On a key property it changes nothing, since the key is already in every `WHERE`.
- `IsRowVersion()` and `[Timestamp]` mark the row version: a token the database generates on add and on update. An
  entity type has at most one.
- `RuntimeProperty` gains the two flags and `RuntimeEntityType` the list of its tokens in property order.
- **The provider maps the row version.** `StoreTypeMapping` answers, for a row version of a CLR type, its column and
  store type, or refuses with the text of the build failure. PostgreSQL answers for `uint` alone: column `xmin`, store
  type `xid`. The property is bound as `ScalarKind.Int64` through a `uint` binder that refuses a value outside
  `uint`'s range.
- **Build failures**, one line each in the existing startup failure: a row version of another type (`byte[]`, `long`,
  `uint?`), naming `uint` and `xmin`; a second row version; a row version that is part of a key, a foreign key or an
  index, or configured with `HasColumnName` other than `xmin`, `HasColumnType`, `HasDefaultValueSql`, `HasMaxLength`,
  `ValueGeneratedNever` or `ValueGeneratedOnAdd`; a token on a keyless entity type, which is never saved; a token
  whose store type the provider cannot compare for equality (`json` and `xml` on PostgreSQL, which have no `=`; the
  line names `jsonb` or `text`), asked of `StoreTypeMapping`. A `uint` property that is no row version fails as it
  does today. The failure of `[ConcurrencyCheck]` and `[Timestamp]`
  ("not supported yet") is removed.
- **Schema creation** leaves the row version out of `CREATE TABLE`: `xmin` is a system column of every table.

### 3.5 Concurrency tokens: saving

- The `UPDATE` and the `DELETE` of an entity whose type has tokens add one condition per token, in property order,
  after the key: `"c" = $n` for a column that refuses NULL, `"c" IS NOT DISTINCT FROM $n` for one that takes it, and
  `"xmin" = $n::text::xid` for PostgreSQL's row version. The parameter is the entry's **original** value, written by
  the property's binder: the snapshot taken when the entity was read, attached or last saved.
- The `SET` list is unchanged: an application-managed token is written when the application changed it, as any
  property; the row version is never written and is read back by `RETURNING "xmin"::text::bigint` on `INSERT` and
  `UPDATE` through the existing generated-on-add-or-update path, so an accepted save leaves the new value in the
  entity and in its snapshot.
- `UpdateStatement` and `DeleteStatement` gain the token columns. The statement cache's key (type, form, written
  columns) is unchanged, because a type's token conditions are fixed. A chained save's members carry the same
  conditions, and the chain reads each member's row count as today.
- **Original-value parameters.** A `SaveCommand`'s parameters are property indexes read as the entry's current values
  today. Each parameter gains its source, current or original; a token condition's is original. Sizing treats both
  alike. An original-sourced parameter takes no read-back reference by its property and is not nulled with its
  foreign key: a foreign key that is a token and waits for a principal the save inserts sends that principal's
  read-back key in its `SET` and its original key in its condition, chained or not. It takes a read-back or NULL
  only by the rule below. `Writes`, which decides what a command sets, counts neither key nor token parameters, so
  a command that only checks a foreign key gains no ordering edge.
- **Several commands for one row.** A save that breaks foreign-key cycles sends one or more fix-up `UPDATE`s for a
  row beside the entry's own command for it (`SaveGraph`): a fix-up after the row's insert, or before the entry's
  own update or delete, and one per cycle when a row with two optional foreign keys is in two. The first command
  for a row checks the tokens against the original values (an insert checks nothing). Each later command checks the
  row as the commands before it left it. For each token that is: the value an earlier command set, when one wrote
  that column (a foreign key that is itself a token, set NULL by a fix-up or sent NULL by the insert); the value the
  command before it read back (the row version, which every `UPDATE` of a row-versioned type returns, a fix-up
  included; a token generated on add, from the insert); otherwise the original value. These sources are assigned
  after `SaveGraph.Order` returns, by walking each row's commands in their final order, because the graph fixes no
  order between two fix-ups of one row and a fix-up's references are assigned today when it is built. A read-back
  reference, which today points only at an insert, may therefore point at an update. Commands for one row stay
  separate statements, since one statement cannot change a row twice: by the chain's existing rules (an update of a
  row a member inserts is never a member; the ordering edge between a fix-up and its entry's command is no foreign
  key's, so it cuts) and by one stated here, that a chain holds at most one command for a row, which the new
  reference between two fix-ups of one row would otherwise let it break. Without this rule a fix-up would change `xmin` and the next command for the row would
  conflict with the save's own write.
- **Isolation levels.** A conflict is a row count of 0 under READ COMMITTED, the default. In a user transaction at
  `RepeatableRead` or `Serializable`, or under a raised `default_transaction_isolation`, PostgreSQL refuses the write
  of a row changed since the transaction's snapshot with SQLSTATE 40001 before the token is compared. That stays the
  failed save it is today, a `DbUpdateException` over the driver's exception with its existing classification, and
  is not turned into a `DbUpdateConcurrencyException`: its remedy is to run the transaction again, where a token
  conflict is resolved per entry. The README states it.
- **A token is compared as it was written.** An accepted save keeps the values it sent and reads back only generated
  ones, so a token whose column stores another value than the one sent (a `numeric(p,s)` column rounding a `decimal`
  of more scale) conflicts on its next save with no other writer. The README says to use a token the column stores
  exactly.
- A token condition that matches no row leaves the row count at 0, which is the existing conflict: the save is rolled
  back (its own transaction, or its savepoint in a user transaction), every entry keeps its state and values, and
  `DbUpdateConcurrencyException` names the entry. Its message also names the token properties that were checked; a
  key or token value appears only under sensitive data logging.
- An entity type with no token produces the statements it produces today, byte for byte.

**What the row version means on PostgreSQL** (README text): `xmin` is the id of the transaction that wrote the row
version. It changes on every `UPDATE` of the row, by anyone, a bulk statement and an update that changes no value
included; two updates in one transaction outside savepoints leave the same value, which is harmless because the row is
locked by that transaction (probe P3); a dump and restore gives every row a new value; the counter is 32 bits and
wraps after about four billion transactions, as with Npgsql's provider.

### 3.6 The row version in queries

The dialect's cast rule (`PostgresTypeNames`) gains `xid` as a store type reached through `text` in both directions:
a selected column is `"a"."xmin"::text::bigint`, a parameter compared with it `$n::text::xid`. `FindAsync`'s
select-by-key, a tracked query, `AsNoTracking`, and a projection of the property read it as a `uint`. The dialect
casts in five places, each writing a single cast today: `SelectColumn` and `ParameterCast` (`PostgresSqlDialect`),
`ReadCast`, `ArithmeticOperand` and `ArrayCast` (`SqlDialect`); each learns the two-step form for `xid`.

A query may select the row version and compare it for equality, and nothing else is supported: `xid` has no ordering
operators, so `<` and `OrderBy` on it are the server's error, and the README says so. Three outcomes are not probed
yet and join probe P2 in the plan's first task, which records them in the README: arithmetic on the property (the
operand cast may make it `bigint` arithmetic that succeeds), `Distinct`, `Union` and `GroupBy` over a document
(the column is in a list the server hashes or sorts, as `bigint` after the read cast), and the name of the read-back
column `"xmin"::text::bigint`, which a chained save reads by name and which PostgreSQL is expected to call `xmin`.

**Raw SQL.** A raw SQL root's columns are read by name, and `SELECT *` does not return a system column. A raw SQL
root of a row-versioned type therefore selects it itself (`SELECT *, xmin FROM "Documents"`); without it the query
fails as any raw SQL root missing a mapped column does. The README and the porting guide say so, since adding a row
version to a type changes what every `FromSql` over it must select.

### 3.7 Resolving a conflict

**`PropertyValues`.** Three internal implementations: the entry's current values (a live view over the entity and its
shadow values), its original values (a live view over its snapshot), and a detached array (what
`GetDatabaseValuesAsync` and `Clone` return).

- `Properties` lists the names of the entity type's mapped scalar properties in model order: key, shadow and row
  version included, navigations not.
- The indexer and `GetValue<TValue>` read a value boxed as `PropertyEntry` boxes it. An unknown name throws
  `InvalidOperationException`, as `EntityEntry.Property` does; `GetValue<TValue>` of a value that is not a `TValue`
  throws `InvalidCastException`; `TryGetValue<TValue>` returns false for either.
- A write to the current view does what `PropertyEntry.CurrentValue`'s write does (change detection, foreign-key
  fix-up), but for a property generated on add or update, which it skips (below); a write to the original view is the
  new `PropertyEntry.OriginalValue` setter; a write to a detached array changes only the array. A value that is not
  of the property's type throws `ArgumentException`, for a skipped property too.
- `SetValues(PropertyValues)` copies every property from values of the same entity type (`ArgumentException`
  otherwise). `SetValues(object)` reads an instance of the entity type through the model's typed accessors
  (`ArgumentException` for any other object, decision 14). `SetValues<TProperty>(IDictionary<string, TProperty>)` sets
  the properties the dictionary names and ignores its other keys. Each checks every value before it writes any, so a
  refused call changes nothing.
- `ToObject()` returns a new, untracked instance of the entity type holding the values of its CLR properties; shadow
  values are dropped and navigations are unset. `Clone()` returns a detached copy.

**Writing original values.** Setting an original value replaces the snapshot's value; an `Unchanged` entity whose
current value now differs is `Modified` at the next change detection. The rules of an entry-level write; each holds
through `PropertyEntry` and through either view, except where the second says the two differ:

- A key property accepts only its present value; another value throws `InvalidOperationException`.
- A property generated on add or update (decision 15): a write of its original value, through
  `PropertyEntry.OriginalValue` or the original view, sets its current value too. A write through the current view
  (the indexer, each `SetValues`) leaves it as it is, whatever value is offered, so code that copies every property
  runs and never moves the value the next save checks. `PropertyEntry.CurrentValue` keeps the refusal it gives such
  a property today, and assigning the entity's own property is still refused at change detection. On an `Added`
  entity the property has no value until the insert reads it back, and the rule for original values below applies.
- An `Added` entity has no row: its original values read its current values, and writing one throws
  `InvalidOperationException`.
- An entity the context does not track throws `InvalidOperationException`, as `EntityEntry.Property` does.

**`GetDatabaseValuesAsync`** reads the row of the entry's key with the select-by-key statement `FindAsync` uses (every
mapped column, no token condition) and returns detached values, or null when no row has that key. It changes nothing
in the tracker. **`ReloadAsync`** reads the same row: found, the values become the entry's current and original
values, navigations are fixed up for a changed foreign key, and the state becomes `Unchanged` whatever it was
(`Deleted` and `Added` included); not found, the entry is detached unless it is `Added`, which stays. Both execute as
`FindAsync` does: the concurrency detector, the stream hold, the user transaction's connection and uncommitted rows,
the retries and the failure classification.

**The resolution EF Core documents** then ports with two edits, both listed in the porting guide: its synchronous
`entry.GetDatabaseValues()` becomes `await entry.GetDatabaseValuesAsync(…)`, and `entry.Metadata.Name`, which has no
counterpart here, becomes the entity's type name.

```csharp
catch (DbUpdateConcurrencyException conflict)
{
    foreach (EntityEntry entry in conflict.Entries)
    {
        PropertyValues proposed = entry.CurrentValues;
        PropertyValues? database = await entry.GetDatabaseValuesAsync(cancellation);
        if (database is null) { entry.State = EntityState.Detached; continue; }
        foreach (string property in proposed.Properties)
        {
            // decide per property: proposed[property] = …;
        }
        entry.OriginalValues.SetValues(database);   // the next save checks against the row as it is now
    }
    await context.SaveChangesAsync(cancellation);
}
```

### 3.8 Savepoints

`ContextTransaction` keeps the names of its live user savepoints in creation order.

| Call | Sends | Bookkeeping |
|---|---|---|
| `CreateSavepointAsync(name)` | a pending save release, then `SAVEPOINT "name"`, in one round trip | pushes the name |
| `RollbackToSavepointAsync(name)` | `ROLLBACK TO SAVEPOINT "name"` alone | drops every name created after the newest `name`, keeps `name`, forgets a pending save release |
| `ReleaseSavepointAsync(name)` | `RELEASE SAVEPOINT "name"` alone | drops the newest `name` and every name created after it, forgets a pending save release |

- **Names.** A name is written as an identifier quoted by the dialect, so any text is one name and nothing in it is
  SQL. `ArgumentNullException` for null; `ArgumentException` for an empty name, one holding a NUL character, one longer
  than the provider's identifier limit (63 UTF-8 bytes on PostgreSQL, which would truncate it), and one beginning
  `darkraise_save_`. The same name may be created twice: the newer shadows the older until it is released (probe P5).
- **Unknown names.** Rolling back to or releasing a name the transaction does not hold throws
  `InvalidOperationException` before any I/O (decision 17). A savepoint created by raw SQL text is not held: inside the
  save savepoint `ExecuteSqlAsync` runs in, it would not survive that statement anyway. Raw SQL that rolls back to or
  releases a held name leaves the bookkeeping wrong, and the next command aborts the transaction with SQLSTATE
  3B001; the README says a savepoint taken through these methods is ended through these methods only.
- **The pending save release.** A save's own savepoint is released with the next command. `CreateSavepointAsync` is
  such a command, so a pending save savepoint is always newer than every user savepoint. `ROLLBACK TO` and `RELEASE`
  of a user savepoint therefore destroy it on the server, and the transaction forgets the pending release rather
  than sending it. They are sent on the transaction's connection without the releasing view, because `ROLLBACK TO` is
  the one command an aborted transaction accepts and a release in front of it would fail (probe P5).
- **Recovery.** After a statement aborted the transaction (a failed query, a cancel that landed: SQLSTATE 25P02 for
  every later command), `RollbackToSavepointAsync` makes it usable again. `CreateSavepointAsync` and
  `ReleaseSavepointAsync` in an aborted transaction throw the server's error and change no bookkeeping: the server
  answered with an error, so they did not run, and the name a release named is still held for the rollback that
  recovers. A save, an `ExecuteSqlAsync` or a bulk statement sent into an aborted transaction fails at its own
  savepoint, and its clean-up rollback to a savepoint that was never created fails too, which marks the transaction
  failed (`SaveExecutor.RollBackToSavepointAsync`). `RollbackToSavepointAsync` is therefore accepted on a transaction
  so marked, and one that succeeds clears the mark: creation is refused after the mark, so every held name predates
  the failing save and the rollback discards whatever that save did.
- **Guards.** Each call enters the concurrency detector and is refused while a stream holds the connection and on an
  ended transaction. On a transaction a save marked failed, `CreateSavepointAsync` and `ReleaseSavepointAsync` are
  refused and `RollbackToSavepointAsync` is accepted (Recovery). A call refused before it is sent changes no
  bookkeeping. A `CreateSavepointAsync` that throws pushes no name: a savepoint the server created although its call
  was cancelled is not held, and costs only its subtransaction. A rollback or a release the server answered with an
  error did not run and changes no bookkeeping; one that was sent and whose answer was not read (a broken
  connection, a timeout) applies its bookkeeping (decision 17): the server may have destroyed the newer savepoints,
  and dropping a name the server still has only turns a later call into a refusal before I/O, while keeping one it
  destroyed would let that call abort the transaction.
- **The tracker** is not changed by any of the three (decision 18), and the retrying strategy's rule for a save
  accepted in an uncommitted transaction is unchanged. An entity a rolled-back save wrote keeps that save's token:
  the application-managed value the save set, or the row version it read back, neither of which the row holds any
  more. Its next save conflicts with no other writer, and `ReloadAsync` gives the entry the row's values again. The
  same holds after `RollbackAsync` of the whole transaction. The README says so under Savepoints and under
  Concurrency tokens.
- **The dialect** writes the three texts (decision 19): `SaveExecutor`, `RawSqlExecutor`, the bulk executor and the
  releasing view take the internal savepoint's texts from it too. `SupportsSavepoints` is the dialect's answer, true
  for PostgreSQL. Each user savepoint is a subtransaction and counts toward the 64-subtransaction cliff the README
  already describes.

### 3.9 Errors

| Situation | Exception | When |
|---|---|---|
| a bulk statement the module does not translate: a non-entity element, a view, a keyless type needing the keyed form, a property lambda that is not a mapped scalar property | `NotSupportedException` naming the expression | before a connection is rented |
| `ExecuteUpdateAsync` with no setter, the same property twice, or the row version as a target | `InvalidOperationException` | before a connection is rented |
| a null source, delegate or lambda | `ArgumentNullException` | at the call |
| a bulk statement the server refuses | the driver's `DatabaseServerException` with its SQLSTATE | after the statement; a user transaction stays usable |
| a save whose token no longer matches, or whose row is gone | `DbUpdateConcurrencyException` | the save is rolled back |
| a token or row version the model cannot hold | the model build's `InvalidOperationException`, one line per failure | at the first use of the context |
| an entry-level write of a key, of an original value on an `Added` entity, an unknown property name, an untracked entity | `InvalidOperationException` | at the call, nothing changed |
| a value of the wrong type, `SetValues` from another type | `ArgumentException` | at the call, nothing changed |
| a savepoint name that is empty, too long, reserved or holds NUL | `ArgumentException` | before any I/O |
| a savepoint name the transaction does not hold; a savepoint call on an ended transaction; a create or a release on a transaction a save marked failed | `InvalidOperationException` | before any I/O |

No message names an epic. A message carries a key, token or parameter value only under sensitive data logging.

### 3.10 Documentation

- `src/Darkraise/Data/README.md`: a section "Bulk updates and deletes" under Queries (forms, what is refused, what a
  keyed statement does not re-check from §3.2, the tracker and foreign-key rules of §3.3) with the sample `bulk`;
  under Saving, "Concurrency tokens" (both kinds, the `xmin` text of §3.5, its isolation-level and
  compared-as-written texts, the conflict and the resolution loop of §3.7, a token after a rolled-back save) with the
  sample `concurrency`; under Transactions, "Savepoints" (§3.8's rules, recovery of an aborted transaction, the
  tracker and its tokens) with the sample `savepoints`. Each sample is the test body between `// README:<name>` and `// README:end`. The failed-save text and
  the entry text gain the new members.
- `src/Darkraise/Data/PORTING.md`: the rows of `ExecuteUpdateAsync`, `ExecuteDeleteAsync`, `IsConcurrencyToken`,
  `IsRowVersion`, `[ConcurrencyCheck]`, `[Timestamp]`, the savepoint members, `CurrentValues`, `OriginalValues`,
  `GetDatabaseValuesAsync`, `ReloadAsync`, `PropertyEntry.OriginalValue` and `PropertyValues` move from unsupported to
  supported or different; `tools/data/efcore-inventory` also lists
  `Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<TSource>`. "Behaviour that differs" gains: decisions 13,
  14, 15 and 17, the refusals of §3.2, the same property set twice, the two edits to EF Core's resolution snippet
  (§3.7), `SELECT *, xmin` for a raw SQL root of a row-versioned type (§3.6), the dictionary overload of `SetValues`
  as today's way to copy from a DTO, and the Out list of §2 with reasons.
- `CLAUDE.md`: the data module's Architecture entry names the bulk statements, the tokens, `PropertyValues` and the
  savepoints.

### 3.11 Testing

- **Golden SQL** (`tests/Darkraise.Tests/Data/Query`, `…/Sql`, `…/Saving`): each direct and keyed form of §3.2 for
  update and delete, a composite key, a paged source, a set operation, a `FromSql` root, and keyed set values that
  read the target row, a joined table and both; the save statements with each token condition, alone and in a chained
  save, the fix-up `UPDATE`s of one cycle and of two with the commands that follow them, and a foreign key that is a
  token; the three savepoint texts, a quoted name included, and the batch that
  releases a pending save savepoint before a user savepoint. The golden texts of epics 12 to 17 stay byte-identical.
- **Gate check** (`GateCheckTests`): every translating bulk golden case joins the sentinel run; the allowed literals
  do not grow; no sentinel reaches a text.
- **Cache**: two bulk statements of one shape and different values share a text; a refused one caches none
  (`TextsPerShape`); a set of another context instance is refused.
- **Model** (`…/Model`): the token facets, annotation against fluent call, each build failure of §3.4, and schema
  creation without the row version column.
- **Tracker** (no server): the three `PropertyValues` implementations, every write rule of §3.7, `ToObject`,
  `Clone`, the generated-property rule; the model test that expects `[ConcurrencyCheck]` and `[Timestamp]` to fail
  is superseded and edited to the new rule.
- **Transactions** (no server, over the existing fake connection where the save's savepoint tests use one): the name
  refusals, the bookkeeping table of §3.8, the forgotten pending release, a rollback and a release whose answer is not
  read and ones the server answers with an error, and the rollback accepted on a transaction a save marked failed.
- **Behaviour suite** (`tests/Darkraise.Data.Testing`, postgres-14 and postgres-18, under the JIT and in the
  NativeAOT app, whose counts `Data runs agree` compares), over a ledger model added beside the existing ones (§4):
  bulk statements compared with LINQ to Objects over the same rows; a keyed update and a direct update each run
  while a second connection holds a lock on one of their rows and then commits a change to it; conflicts between two
  contexts for each token kind, on update and on delete; a delete cycle and an insert cycle over a row-versioned
  type; a conflict in a `RepeatableRead` transaction; the three resolutions; savepoints with saves, with a failed
  query and with bulk statements; the probes of §5 as server tests.
- **NativeAOT**: the data test app publishes warning-free with these tests. Each stage of §3.12 that adds generic
  code publishes the app with it in its first task, before the rest of the stage is built: stage 2 a row version
  read and written through the `uint` binder; stage 3 `GetValue<TValue>`, `ToObject` and `SetValues`; stage 5 a
  `SetProperty` over a value-typed property in both overloads.
- **CI floors**: the `--minimum-expected-tests` values of the `Category=Database` and data-AOT steps in
  `portable-tests.yml` (410) and `ci.yml` (239) are raised to the totals the branch's runs report. The epic adds no
  server-less row, so the `data-aot-no-server` floor (13) and `CLAUDE.md`'s count of 13 server-less rows stay.
- **Guards**: G1 to G8 unchanged, no new allow-list entry; the layer table gains no row (`UpdateSettersBuilder` sits
  in `Darkraise.Data.Query` beside `IIncludableQueryable`).

### 3.12 Gates and delivery

Gates 1, 2 and 3 always; 4 and 5 (programme paths); 6 (the workflow files change with the floors); 8 (two new public
types, `UpdateSettersBuilder<TSource>` and `PropertyValues`, in a folder where CS1591 is an error, with §3.10's
sections); 9 (data review: no connection opened by new code paths outside the existing rent; the conflict message and
every new log line carry no value outside sensitive data logging; every value of a bulk statement and every token is
a parameter; the only text spliced into SQL is an identifier quoted by the dialect, a savepoint name included;
nothing is adapted from EF Core's source unless its origin header is added). Gate 7 applies to one parser arm (amended
in execution, decision 12): `Int64Codec.Read` reads an `xid` value only when the field is 4 bytes long and fails any
other length with `TypeOids.WrongLength`, a `DatabaseProtocolException`; it allocates nothing and adds no loop, and the
fuzz target that reaches it is `data-postgres-values`, which gate 4 covers. Gate 10 runs at the milestone close. Commits are local; the branch is pushed for CI once, at
the end (owner rule 2026-11-29), with Windows and macOS by dispatch.

**Delivery order and cut lines.** Each stage leaves the golden texts of the stages before it unchanged, a stage
depends only on stages before it, and the epic can stop after any stage with the later rows moved back to the
register as open:

1. The probes of §5 as server tests: SQL sent through the driver as it is, with no new API.
2. Concurrency tokens: the model, the save statements, the row version (rows 2 and 4), and the ledger model of §4
   with its tokens, which no earlier stage could build. If stage 1 shows the row version's casts fail on the wire,
   this stage stops before the row version and the owner is asked (§5): decision 3 is both kinds.
3. Conflict resolution (row 5), on stage 2.
4. Savepoints (row 3). Their code depends on no other stage; they follow the tokens because A27 checks a
   token-bearing entity after a rollback.
5. Bulk statements, direct then keyed (rows 1 and 6). Their code depends on no other stage; A8 (a bulk update and
   the row version) and A27's bulk clause are verified here.

Each of stages 2, 3 and 5 begins with its NativeAOT publish of §3.11.

## 4. Acceptance

The model is the ledger §3.11 adds to the behaviour suite: branches (`Id`, `Name`, `Rate`); accounts (`Id` generated,
`Owner`, `Balance`, an enum `Status`, a nullable `Note`, an optional `BranchId` with `Branch`, the collection
`Entries`, and `int Version` as an application-managed token); entries (`Id`, `AccountId`, `Amount`, `At`); documents
(`Id`, `Title`, `uint Version` as the row version, a nullable `string? Tag` as a second token, and two optional
foreign keys to another document, `ReplacesId` and `SeeAlsoId`, so documents can form one cycle or two); pairs with a
composite key; and a keyless `AuditLine` mapped to a table. "Equals LINQ to Objects" means the table's rows after the
statement equal the same change applied in memory to the rows before it, against postgres-14 and postgres-18.

A1. [test, high] `db.Accounts.Where(a => a.Status == s).ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Note, note))` sends one `UPDATE … SET … WHERE` with `rate`, `note` and `s` as parameters (golden SQL), returns the number of matching rows and equals LINQ to Objects; `db.Entries.Where(e => e.At < cutoff).ExecuteDeleteAsync()` sends one `DELETE FROM … WHERE` and returns its count; with no `Where` each changes every row; a statement that matches no row returns 0. `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery` on the source change neither text.
A2. [test, high] A predicate with a collection subquery (`a.Entries.Any(e => e.Amount > x)`) and a set value that is a scalar subquery (`a => a.Entries.Sum(e => e.Amount)`) keep the direct form (golden SQL) and equal LINQ to Objects, for accounts with and without entries; a shadow property set through `EF.Property`, an enum, a nullable property set to `null` and a key property set to a new value each equal LINQ to Objects.
A3. [test, high] The keyed form: a filter or a set value through a reference navigation (`a.Branch.Name == n`, `a => a.Balance * a.Branch.Rate`), `OrderBy(…).Skip(i).Take(n)`, `Distinct`, `Concat` and `Union` of two account queries, an entity reached by `SelectMany` through a navigation, a composed `FromSql` root, and the composite-key entity each write `UPDATE … FROM (…) … WHERE` or `DELETE … USING (…) … WHERE` over every key column (golden SQL), return the number of distinct target rows and equal LINQ to Objects; a keyed set value reads the element's own columns from the target row and only joined values from the derived table (`SET "Balance" = "u"."Balance" * "s"."v0"`, golden SQL), over a composed `FromSql` root whose SQL rewrites a column the set value gets the root's value, and a `FromSql` root elsewhere in the source (branches from raw SQL, then `SelectMany(b => b.Accounts)`) still reads the target row (golden SQL); an account with no branch does not match a filter on its branch, and `SetProperty(a => a.Note, a => a.Branch.Name)` sets its nullable `Note` to NULL.
A4. [test, high] A second execution with other values, the constant overload's value included, reuses the cached text and sends the new values as parameters (`TextsPerShape`); an `OrderBy` with no `Skip` or `Take` is not in the text; a paged source with no total order logs the paging Warning once.
A5. [test, neg, high] Before a connection is rented and with no text cached: a source whose element is a scalar, an anonymous type, a DTO, a group or a `Database.SqlQuery<T>` row, an entity type mapped to a view, the keyless `AuditLine` in a query that needs the keyed form, and a property lambda that is a navigation, a navigation's property or a method call each throw `NotSupportedException` naming the expression; a builder with no `SetProperty`, the same property set twice, and the row version as a target throw `InvalidOperationException`; a null delegate throws `ArgumentNullException`; a set of another context instance throws the foreign-set `InvalidOperationException`. `AuditLine` with a plain filter updates and deletes in the direct form.
A6. [test, confirmed] `db.Accounts.Include(a => a.Entries).Where(…).ExecuteDeleteAsync()`, and the same query with a filtered `Include`, write the text the query without the `Include` writes and delete the same rows (decision 20). Owner 2026-12-08: ignored.
A7. [test, high] After a bulk update a tracked account keeps its old `Balance`, its snapshot and the state `Unchanged`, and no tracked entity is detached by a bulk delete. Inside a user transaction the statement sees and changes uncommitted rows and a rollback undoes it. A statement the server refuses (a unique violation, a NULL into a column that refuses it, a delete the schema restricts: SQLSTATE 23505, 23502, 23503) throws the driver's `DatabaseServerException` with that SQLSTATE, never a `DbUpdateException`, leaves a user transaction usable with nothing of the statement applied, and the transaction's next save and commit succeed. A delete of accounts whose entries cascade in the schema removes the entries on the server.
A8. [test, high] A bulk update of a document changes its row version, so a context that read the document before conflicts on its next save of it; a bulk update of an account leaves `Version` as it was unless a `SetProperty` sets it; `Where(a => a.Id == id && a.Version == v).ExecuteUpdateAsync(…)` returns 0 for a stale `v` and throws nothing.
A9. [test, high] A bulk statement started while a stream of the context is open, or while another operation runs, throws `InvalidOperationException`; a cancelled token throws `OperationCanceledException`; the statement is logged at `Information` with its values only under sensitive data logging; with `EnableRetryOnFailure` a transient failure outside a transaction is retried and an outcome-unknown failure is not, as the same checks show for `ExecuteSqlAsync`.
A10. [test, high] `IsConcurrencyToken()` and `[ConcurrencyCheck]` each mark a token, and `IsConcurrencyToken(false)` clears the attribute's; `IsRowVersion()` and `[Timestamp]` on a `uint` each give the column `xmin` of store type `xid`, generated on add and on update; `EnsureCreatedAsync` creates the documents table with no column for it, and inserts, reads and updates of documents then work.
A11. [test, neg, high] The model build fails, one line per failure naming the entity type, the property and the fix, for: a row version of type `byte[]`, `long` or `uint?` (the line names `uint` and `xmin`); two row versions on one type; a row version in a key, a foreign key or an index, or with `HasColumnName("v")`, `HasColumnType`, `HasDefaultValueSql`, `HasMaxLength`, `ValueGeneratedNever` or `ValueGeneratedOnAdd`; a token on a keyless type; a token on a `string` property whose column type is `json` or `xml` (the line names `jsonb` or `text`), while one on `jsonb` builds. A `uint` property that is no row version fails as it did before the epic.
A12. [test, high] The save of a modified account writes `UPDATE "Accounts" SET … WHERE "Id" = $n AND "Version" = $m` with the original `Version` as `$m` while the `SET` list writes the new one; the save of a modified and of a removed document writes `"xmin" = $n::text::xid` and `"Tag" IS NOT DISTINCT FROM $m` after the key, the update with `RETURNING "xmin"::text::bigint` (golden SQL); a chained save's members carry the same conditions.
A13. [test, high] Two contexts read one account; the first changes `Balance`, sets `Version` to `Version + 1` and saves; the second's save of its own change throws `DbUpdateConcurrencyException` whose `Entries` is that entry, writes nothing (the row holds the first context's values), and leaves the entry `Modified` with its values. In a save of several entities the others are rolled back too; inside a user transaction the transaction stays usable and its commit keeps what earlier saves wrote; a removed account whose `Version` is stale conflicts the same way.
A14. [test, high] After its insert a document's `Version` is not 0 and equals the row's `xmin`; after an update it differs; a second context holding the old version conflicts on update and on delete; a second save by the context that just saved succeeds; two saves of one document inside one user transaction succeed; `Update` of a detached document that carries a stale `Version` conflicts, and of one that carries the row's `Version` saves.
A15. [test, high] A document whose `Tag` was NULL when read saves when the row's `Tag` is still NULL, and conflicts once another context set it; one whose `Tag` held a value conflicts once another context set it to NULL.
A16. [test, high] `db.Documents.Where(d => d.Version == v)` writes `$n::text::xid` (golden SQL) and returns the document; `Select(d => d.Version)`, `FindAsync` and an `AsNoTracking` query read the same `uint` the row's `xmin` holds; a `FromSql` root over documents that selects `*, xmin` reads it too, and one that selects `*` alone fails naming the column `xmin` (the binder's refusal when the root is not composed, SQLSTATE 42703 when it is).
A17. [test, neg, high] The message of a token conflict names the entity type and the token properties checked, and holds no key value and no token value unless sensitive data logging is on.
A18. [test, confirmed] `entry.CurrentValues.Properties` and `OriginalValues.Properties` are the names of the mapped scalar properties in model order, the key, a shadow foreign key and the row version included and no navigation, so `foreach (var property in values.Properties) { var value = values[property]; }` compiles and reads every value (decision 14). Owner 2026-12-08: a list of names.
A19. [test, high] After a property changes, `CurrentValues[name]` holds the new value and `OriginalValues[name]` the old, and views obtained before the change show it too. `CurrentValues["Balance"] = x` marks the account modified as assigning the property does; `OriginalValues["Version"] = v` and `Property("Version").OriginalValue = v` change the value the next save's `WHERE` sends, and make an `Unchanged` entity whose current value differs `Modified`. `SetValues(PropertyValues)` and `SetValues` over a dictionary (its unknown keys ignored) copy values; `GetValue<TValue>` and `TryGetValue<TValue>` read them; `Clone()` is a copy later changes do not reach; `ToObject()` is a new untracked entity with the values of the CLR properties.
A20. [test, confirmed] `SetValues(object)` copies from an instance of the entry's entity type, tracked or not, and throws `ArgumentException` for any other object, a DTO or an anonymous object with matching property names included (decision 14). Owner 2026-12-08: refused in this epic; a generic overload that NativeAOT can keep stays a candidate row (it would need a runtime branch for dictionaries, which the generic overload would otherwise capture).
A21. [test, neg, high] An unknown property name and an untracked entity throw `InvalidOperationException`; a value of another type and `SetValues` from values of another entity type throw `ArgumentException`; a key value other than the present one, and any original value of an `Added` entity, throw `InvalidOperationException`; after each, and after a `SetValues` one of whose values is refused, no value has changed. `GetValue<TValue>` of a value that is not a `TValue` throws `InvalidCastException` and `TryGetValue<TValue>` returns false.
A22. [test, high] `GetDatabaseValuesAsync` returns the row's values, another context's committed change included, without changing the entry's values or state; it returns null once the row is deleted; inside a user transaction it reads that transaction's uncommitted rows.
A23. [test, high] `ReloadAsync` on a modified account gives the entity and its snapshot the row's values and the state `Unchanged`; a changed `BranchId` re-points `Branch` and both branches' collections; a removed entity whose row exists becomes `Unchanged`; an entity whose row is gone becomes `Detached`, and an `Added` one with no row stays `Added`.
A24. [test, high] After a conflict on an account and on a document: `GetDatabaseValuesAsync`, `OriginalValues.SetValues(database)` and a second save succeed and the row holds the second context's values (client wins); `ReloadAsync` and a second save write nothing (database wins); copying one property from the database values into `CurrentValues` before the second save keeps that property's database value (merge). Setting the document's original `Version` sets the entity's `Version` to the same value; `CurrentValues["Version"] = v` and a `CurrentValues.SetValues` whose source holds another `Version` change neither the entity's `Version` nor the value the next save checks, so the client-wins resolution also saves when `OriginalValues.SetValues(database)` runs before a loop that assigns every property of `CurrentValues`; `Property("Version").CurrentValue = v` throws as it did before the epic (decision 15).
A25. [test, high] In a user transaction, rows saved after `CreateSavepointAsync("a")` are gone after `RollbackToSavepointAsync("a")` while rows saved before it stay, a second rollback to `"a"` works, and the commit keeps the rest; after `ReleaseSavepointAsync("a")` the rows stay and `"a"` is no longer held. The three texts are `SAVEPOINT "a"`, `ROLLBACK TO SAVEPOINT "a"` and `RELEASE SAVEPOINT "a"`, a name holding a space and a double quote is one quoted identifier (golden SQL), and `SupportsSavepoints` is true.
A26. [test, high] After a query fails inside the transaction and every later command fails with SQLSTATE 25P02, `RollbackToSavepointAsync` to a savepoint taken earlier makes the transaction usable: a save and the commit succeed and the rows from before the savepoint are kept. The same holds when a `SaveChangesAsync` was attempted in the aborted transaction first and failed with SQLSTATE 25P02: the rollback to the savepoint is accepted although that save marked the transaction failed, and it clears the mark; `ReleaseSavepointAsync("a")` in the aborted transaction throws SQLSTATE 25P02, `"a"` is still held, and the rollback to it recovers.
A27. [test, high] A save after a savepoint followed by a rollback to it: the save's rows are gone, the next save in the transaction succeeds (no release of the destroyed save savepoint is sent, so no SQLSTATE 3B001), and the entity the rolled-back save inserted is still tracked `Unchanged` with its key. An account and a document updated by the rolled-back save keep that save's token: the next save of either throws `DbUpdateConcurrencyException` with no other writer, and after `ReloadAsync` it succeeds. With a save's release pending, `CreateSavepointAsync` sends the release and the savepoint in one round trip (golden batch). A bulk statement and `ExecuteSqlAsync` between savepoints follow the same rules.
A28. [test, neg, confirmed] `RollbackToSavepointAsync` and `ReleaseSavepointAsync` of a name the transaction does not hold (never created, already released, or created after a savepoint that was rolled back to) throw `InvalidOperationException` with nothing sent, and the transaction stays usable (decision 17). Owner 2026-12-08: refused before any I/O.
A29. [test, neg, high] A null name throws `ArgumentNullException`; an empty name, one holding NUL, one longer than 63 UTF-8 bytes and one beginning `darkraise_save_` throw `ArgumentException`; any of the three calls on a committed, rolled-back or disposed transaction or while a stream holds the connection, and a create or a release on a transaction a save marked failed, throws `InvalidOperationException`; each with nothing sent. With `"a"` created twice, a rollback to `"a"` reaches the newer and its release exposes the older.
A30. [test, neg, high] Over every translating bulk golden case with each query value replaced by a sentinel, no sentinel appears in the SQL text, the literals are those the gate check allowed before the epic, and every identifier is a quoted model name or a module alias (the gate check extended).
A31. [test, neg, high] The golden SQL of epics 12 to 17 is byte-identical after the epic: an entity type with no token saves with the statements it had, and the save savepoint's texts are unchanged; only the superseded model test of §3.11 is edited.
A32. [test, high] The NativeAOT data test app, published with zero warnings, runs every behaviour test of this epic with the same totals as the JIT suite (`Data runs agree`) on linux-x64; no entry is added to the G2, G3 or G4 allow lists.
A33. [test, high] The README samples `bulk`, `concurrency` and `savepoints` equal their test bodies, and the porting guard tests pass with the rows of §3.10.
A34. [test, neg, high] No refusal message of the module names an epic.
A35. [test, high] While a second connection holds an uncommitted update that adds 100 to one account's `Balance`, the keyed `Where(a => a.Branch.Name == n).ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, a => a.Balance * a.Branch.Rate))` waits for that row; once the second connection commits, the row's `Balance` is the old balance plus 100, times the rate, and the direct `SetProperty(a => a.Balance, a => a.Balance * rate)` gives the same under the same lock, against postgres-14 and postgres-18. The same keyed statement over a `FromSql` root of accounts writes the snapshot's balance times the rate and loses the 100, the outcome §3.2 documents. The test commits the second connection only once `pg_stat_activity` shows the statement's session waiting on a lock (`wait_event_type = 'Lock'`), so it holds no sleep and no `Category=Timing` trait.
A36. [test, high] Two tracked documents whose `ReplacesId` name each other are removed in one save, and two new documents that name each other are added in one save, each with no conflict; the fix-up `UPDATE` carries the token conditions and `RETURNING "xmin"::text::bigint`, and the command that follows it for the same row sends the value read back as its row version (golden SQL); a context that read one of the two before another context changed it still conflicts on that save. A document in two delete cycles, through `ReplacesId` and `SeeAlsoId`, is removed with its two partners in one save: three commands for its row, each after the first sending the row version the one before it read back (golden SQL and a server test). Over a model whose optional foreign key is itself a token (golden SQL): the fix-up of a delete cycle sends the original key in its own condition and the command after it sends NULL; in an insert cycle the insert writes NULL and the fix-up after it sends NULL in its condition; and a tracked dependent re-pointed at a new principal with a generated key sends the principal's read-back key in its `SET` and the original key in its condition, chained and unchained.
A37. [test, neg, high] In a transaction begun at `IsolationLevel.RepeatableRead` that has read an account, the save of that account after another context changed and committed it throws a `DbUpdateException` whose cause carries SQLSTATE 40001 and `IsTransient`, not a `DbUpdateConcurrencyException`.
A38. [test, neg, high] A `RollbackToSavepointAsync("a")` and a `ReleaseSavepointAsync("a")` whose answer is not read (the connection breaks after the send) drop the names their table row drops, and a later call naming a dropped savepoint throws `InvalidOperationException` with nothing sent; one the server answers with an error changes no bookkeeping; a `CreateSavepointAsync` that throws holds no new name.

## 5. Riskiest assumption

That PostgreSQL's `xmin` can be the row version through the module as it is: read and compared through `text` casts
with the existing `ScalarKind.Int64`, no `xid` codec in the driver and no new scalar kind. If it could not, the row
version would need driver work this epic does not plan.

Evidence, with `psql` in the `postgres:14` (14.25) and `postgres:18` (18.7) containers of `tools/data/servers.py up`
(project `d3probe`, 2026-12-08, stopped and removed), the same results on both versions:

- P1: `xmin::bigint` fails ("cannot cast type xid to bigint") and a `bigint` parameter cast `$1::xid` fails ("cannot
  cast type bigint to xid"); `xmin::text::bigint` reads the value, and `xmin = $1::text::xid` and
  `xmin IS NOT DISTINCT FROM $1::text::xid` with a prepared `bigint` parameter match the row.
- P2: `UPDATE … WHERE id = $2 AND xmin = $3::text::xid RETURNING xmin::text::bigint` returns the new value, and the
  same statement with the old value changes no row; a derived table may carry a column named `xmin`; the update inside
  a data-modifying CTE returns its count and its new value (the chained save's form).
- P3: two updates of one row in one transaction return the same `xmin`; an update under a savepoint returns another.
- P4: `UPDATE t SET … FROM (SELECT … LEFT JOIN … ORDER BY … LIMIT …) AS s WHERE t.id = s.k0` and
  `DELETE FROM t AS a USING (SELECT … ORDER BY … LIMIT …) AS s WHERE a.id = s.k0` change the selected rows;
  `UPDATE t AS a SET n = a.n + 1` works and `SET a.n = …` fails, so a `SET` target is unqualified.
- P5: in an aborted transaction `RELEASE SAVEPOINT` fails with "current transaction is aborted" and
  `ROLLBACK TO SAVEPOINT` succeeds and makes the transaction usable; a savepoint name created twice shadows; releasing
  a savepoint destroys those created after it; `ROLLBACK TO` an unknown name fails and aborts the transaction.

The probe script is not kept, so the plan's first task holds P1 to P5, and P6 below, as server tests of the
behaviour suite.

Not yet shown, and verified by the plan's first task: that the driver's binary `int8` parameter and result take the
two casts through the extended protocol as `psql`'s prepared statement did (the types are the same; only the wire
format differs). If the casts failed on the wire, the token stage would stop before the row version and the
owner would be asked, since decision 3 is both kinds; application-managed tokens, which use only existing column
types, would stand either way.

Not yet shown either, and held by the first task as probe P6, with two connections: that under READ COMMITTED a
keyed `UPDATE … FROM (select) AS s` blocked on a row another transaction then commits a change to keeps the derived
table's row and re-reads the target's, so `SET n = t.n * s.v0` computes from the committed value while `SET n = s.v1`
with `v1` computed inside the select writes the old one back. P4 ran in one session and shows neither. The design
follows PostgreSQL's documented re-check of an `UPDATE` with a join; if the probe showed the derived table
recomputed instead, the keyed form of §3.2 would still be correct and only the README's warning would be too strong.

Shown at the head of the stage that adds each (§3.11), not by the first task: that the `uint` binder,
`PropertyValues.GetValue<TValue>` and `SetProperty<TProperty>` over a value type publish under NativeAOT with no new
reflection (plain generic code over statically named types, as `Include<TEntity, TProperty>` and the existing
binders are; decision 6 for the marker call).

The second assumption, on code read this session: that the translator can project the key columns of any select
whose element is an entity, which the keyed form needs. `QueryTranslator.Wrapping.cs` already wraps such a select as a
derived table for the operators of epics 13 to 17, and `QueryTranslator.Includes.cs` joins a numbered derived table
back by key. The keyed update adds one thing that code does not do today: a set value is translated with the
element's properties bound to the target alias while its joins stay in the derived table, where the wrapping code
remaps an element's columns to the derived table's. The bulk stage's first golden tests are the three keyed set
values of §3.11 (target row, joined table, both), so a translator that cannot bind this way fails there and not
late.

## Critic findings

The architecture critic (`dforge:judge-opus`, 2026-12-08; report `.dforge/critic-2026-12-08-data-bulk-concurrency-design-report.md`):
1 Blocker and 1 High, both fixed; 7 Medium and 4 Nit, all applied except where a line says otherwise.

- **Blocker, fixed: the keyed `UPDATE` computed every set value inside the derived table, so under READ COMMITTED it
  overwrote a change committed while it waited for the row.** Decision 8 and §3.2 now write a set value in the `SET`
  list with the element's own columns read from the target row; only joined values, and a raw SQL root's columns,
  travel through the derived table. §3.2 states what a keyed statement still does not re-check, A3 holds the text,
  A35 the two-connection test, and §5 the probe P6 that the first task runs.
- **High, fixed: a save that writes one row twice (the fix-up `UPDATE` of a foreign-key cycle, then the entry's own
  command) would conflict with itself on a row-versioned type.** §3.5 "Several commands for one row" has each later
  command check the row as the earlier one left it, a read-back reference may point at an update, and a parameter
  names its source, current or original. A36 holds a delete cycle, an insert cycle and a foreign key that is itself
  a token.
- Medium, applied: decision 15 let a write of the current value move the value the next save checks. It is limited
  to writes of the original value; the current view skips a property generated on add or update and
  `PropertyEntry.CurrentValue` keeps its refusal (§3.7, A24). The critic proposed that every current-value write be
  ignored; the single-property refusal is kept because it exists today and an explicit write of such a property is
  a mistake worth reporting.
- Medium, applied: an entity saved by a rolled-back save keeps a token the row no longer holds (§3.8, A27, README).
- Medium, applied: a token on a store type with no equality operator fails the model build (§3.4, A11); a token the
  column stores as another value than the one sent is documented, not refused (§3.5).
- Medium, applied, then narrowed by Fable's review: a rollback or release that was sent and whose answer was not
  read drops its names; one the server answered with an error did not run and keeps them (decision 17, §3.8, A38).
- Medium, applied: the stages were not independent. §3.12 puts the tokens before the savepoints, gives the ledger
  model to the token stage, and moves each NativeAOT publish to the stage that adds its code.
- Medium, applied: decision 14 no longer says a DTO copy is impossible under NativeAOT; a generic overload is a
  candidate row, and A20's question says so.
- Medium, applied: under `RepeatableRead` and `Serializable` a conflict is SQLSTATE 40001, kept as the transient
  failed save it is today and not mapped to `DbUpdateConcurrencyException` (§3.5, A37).
- Nit, applied: decision 6's rationale, and how the marker call's method is kept under NativeAOT.
- Nit, kept on purpose: a bulk statement in a user transaction is recorded for the replay rule as `ExecuteSqlAsync`
  is, although replaying it would be safe (§3.3).
- Nit, applied: §3.1 no longer says `IDbContextTransaction` has no other implementer.
- Nit, applied: §3.11 names the floors that stay (the server-less 13).

## Review rulings

Fable's spec review, round 1 (`dforge:judge-fable`, 2026-12-08; report
`.dforge/spec-review-2026-12-08-data-bulk-concurrency-design-1-report.md`): 24 rulings, nothing undecided, no Blocker
or High left open, so no second round ran. Its six Medium findings are applied and appear among the rulings.

- Decisions 1 to 5 and register rows 1 to 6 — each is delivered by a design section and at least one acceptance statement
- Critic Blocker (keyed UPDATE set values) — the answer holds; §3.2 describes READ COMMITTED correctly and the design is buildable on the wrapping code
- Raw SQL root rule — right in substance; scoped to an element whose own columns come from a raw SQL root, and decision 8, §3.2 and the README say such a value is a snapshot value that overwrites a concurrent committed change (A3, A35)
- Critic High (several commands for one row) — the answer holds on the code; extended to three or more commands, with token sources assigned after the final order is known (§3.5, A36)
- Decision 6 — confirmed
- Decision 7 — confirmed
- Decision 8 — confirmed with the raw SQL root exception named
- Decision 9 — confirmed
- Decision 10 — confirmed
- Decision 11 — confirmed
- Decision 12 — confirmed; §3.6 names the five cast sites of the dialect
- Decision 13 — confirmed
- Decision 14 — confirmed; the guard it cites is G3, not G1
- Decision 15 — the author's rule stands, not the critic's: an original write sets the current value too, the current view skips the property, and the single-property refusal stays
- Decision 16 — confirmed
- Decision 17 — a rollback or release the server answered with an error did not run and keeps its names; one whose answer was not read drops them (§3.8, A38)
- Decision 18 — confirmed
- Decision 19 — confirmed
- Decision 20 — not confirmed as a refusal, which narrowed decision 5: an Include on the source is ignored unless the owner answers A6 with refuse
- A6 — recommendation: ignore, as the scalar terminals do
- A18 — recommendation: accept the list of names
- A20 — recommendation: accept the refusal in this epic; the porting guide names the dictionary overload as the way to copy from a DTO today
- A28 — recommendation: accept the refusal before any I/O, sound with decision 17 as ruled
- Isolation levels — confirmed: SQLSTATE 40001 stays a transient failed save (A37)
- Savepoint recovery — RollbackToSavepointAsync is accepted on a transaction a save marked failed and clears the mark when it succeeds (§3.8, A26, A29)
- Token parameters — an original-sourced parameter takes no reference by its property and is not nulled with its foreign key; Writes counts neither key nor token parameters (§3.5, A36)
- Raw SQL over a row-versioned type — the root selects xmin itself (§3.6, A16)
- Nits applied — the unprobed xid outcomes join probe P2 (§3.6); a failed wire probe stops the token stage and the owner is asked (§3.12, §5); A35 polls pg_stat_activity; A36 names both cycle kinds; the two edits to EF Core's snippet are in the porting guide (§3.7); an expression set value is not cast (§3.2); raw SQL must not end a held savepoint (§3.8); A14 covers the disconnected update
- Nit answered — the Execution strategy line is dforge's field: every plan of this dforge version executes inline, as the specs of epics 14 to 17 state
