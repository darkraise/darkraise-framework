# Data context, change tracking and saving — design

**Written 2026-12-02.** Data programme epic 12 (`docs/dforge/registers/2026-11-28-data-programme.md` row 12; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R20, R21, R22, R23), inside the architecture of
`docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.1, §3.7, §3.8, §3.14, §3.15 row 12) and on the model of
`docs/dforge/specs/2026-12-02-data-entity-model-design.md`. darkraise-framework at `c1c739a81`, branch
`feat/data-context-saving` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-02-data-context-saving.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk, new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-02).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **Public change-tracking API.** Asked: R20's list only, R20 plus a public `ChangeTracker` with property-level entry
   members, or R20 plus a `ChangeTracker` without them. Answer: **"R20's list only (Recommended)"** — `Add`,
   `AddRange`, `Update`, `Remove`, `RemoveRange`, `Attach`, `FindAsync`, `Entry(e)` with `State` and `Entity`, and
   `SaveChangesAsync`. The tracker stays internal; more is added when a consumer or the porting guide asks.
3. **`OnConfiguring`** (architecture §3.15 row 12). Asked: not in the base, add it with discovery from the runtime
   type, or add it with sets named explicitly. Answer: **"Not in the base (Recommended)"** — a context takes
   `DbContextOptions`; `AddDbContext` covers dependency injection; the porting guide (epic 15) shows the change. It can
   be added later without breaking an application.
4. **Retries.** Asked: report only, or an opt-in retry strategy. Answer: **"Opt-in retry strategy"** —
   `EnableRetryOnFailure(maxRetryCount, maxRetryDelay)` on the options. A save outside a user transaction, and a find,
   are retried on `IsTransient`; a user transaction is retried only as a whole, through
   `Database.CreateExecutionStrategy().ExecuteAsync(...)`, as in EF Core. `OutcomeUnknown` is never retried (§3.9).
5. **Where the save and find SQL is generated.** Asked: start the `Sql` layer now, or provider-local text until epic
   13. Answer: **"Start the Sql layer now (Recommended)"** — the abstract `SqlDialect` and `PostgresSqlDialect`, with
   insert, update, delete and select-by-key generation; epic 13 adds the query tree and LINQ onto the same dialect.
6. **How a save is made atomic.** Asked first: one implicit-transaction batch when the save fits one batch, always
   an explicit transaction, or one command per entity. Answer: **"Implicit when it fits (Recommended)"**. The author
   then found that a batch sent with one `Sync` commits before the client reads any result, so a zero-row `UPDATE`
   or `DELETE` (R21's row-count check) or a read-back failure could not roll back the save's other statements, and
   asked again: EF Core's rule, or implicit for insert-only saves. Answer: **"EF Core's rule (Recommended)"** — a save
   of one statement is sent alone with no `BEGIN`; a save of two or more opens a transaction whose `BEGIN` travels
   with the first batch, reads and checks every result, then commits (§3.6).

Proposed by the author, each recorded where the design states it:

7. **`EntityEntry`, `EntityEntry<TEntity>` and `EntityState` live in `Darkraise.Data.ChangeTracking`** (§3.2). EF Core
   puts `EntityState` in its root namespace, but the layer table forbids `ChangeTracking` from referencing
   `Darkraise.Data`, and the entry's `State` needs the enum. Ported code that names `EntityState` adds
   `using Darkraise.Data.ChangeTracking;`; the porting guide (epic 15) gets the row.
8. **Values the database produced reach the entities only once the save has committed** (§3.7), so a failed save
   leaves every entity and entry exactly as before it.
9. **Statements run in the order deletes, updates, inserts**, each kind in the order its entries began tracking
   (§3.6). With no relationships before epic 16, this is the order that lets a save delete a row and insert another
   with the same unique value.
10. **Changing a key property, or a property generated on add or update, of a tracked entity fails** at the next
    change detection (§3.5), instead of being ignored as a written value would be.
11. **A `Guid` key generated on add gets `Guid.CreateVersion7()` when tracking starts** (§3.5), as the Npgsql
    provider for EF Core 10 does with its sequential generator, so the value is known before the save and a retried
    save writes the same key.
12. **The retry options sit on `DbContextOptionsBuilder<TContext>`** (§3.9), not on a provider options builder that
    `UsePostgres` would take: no other provider option exists yet, and a provider builder would be a second public type
    in the provider's folder. Porting `UseNpgsql(cs, o => o.EnableRetryOnFailure())` moves the call one level out.
13. **`Dispose()` does no I/O** (§3.4): it hands a held transaction and connection to their asynchronous disposal
    without waiting; the pool's idle rule (architecture §3.9) rolls the transaction back. `DisposeAsync` waits.
14. **Commands are logged at `Information`**, as EF Core logs `CommandExecuted` (§3.10).
15. **A save observes its token to the end** (§3.7), the `COMMIT` and a lone statement included. The first draft
    stopped observing it once the committing write was sent; the critic showed that this left a lock-blocked one-row
    save deaf to cancellation for the whole command timeout, and that the driver already resolves the outcome of a
    cancel: a cancel answered with `57014` committed nothing, a statement that finished anyway returns normally, and
    only an unanswered cancel throws `OperationCanceledException` whose inner `DatabaseException` has
    `OutcomeUnknown` (`Cancellation.cs`). The README tells a caller to read that inner exception.
16. **A save inside a user transaction runs under an internal savepoint** (§3.6), rolled back on any failure of the
    save, so a failed save leaves nothing of itself in the transaction and the transaction stays usable, as in EF
    Core. Without it a zero-row `UPDATE` or a read-back failure leaves the save's other statements applied in an open
    transaction while the tracker says nothing was written (critic Blocker). It is internal and is not epic 18's
    public savepoint API.
17. **The retrying strategy never replays a delegate against a tracker that accepted a rolled-back save** (§3.9). The
    "inside the strategy" mark is an `AsyncLocal`, as EF Core's `ExecutionStrategy.Current` is, so a context created
    inside the delegate may begin a transaction; the README's pattern creates the context inside the delegate. A
    replay whose strategy's own context accepted a save inside the attempt's rolled-back transaction is refused with
    `InvalidOperationException`, instead of losing that save's changes silently (critic Blocker).
18. **Two guards, not one** (§3.8): a concurrency detector entered per operation and per `MoveNextAsync`, which the
    tracking members check, and a connection hold an open stream keeps until it is disposed, which every I/O
    operation checks. Tracking calls inside an `await foreach` over a query therefore work, as in EF Core, and only a
    second command while a stream is open throws (critic High).

Early CI: none

Finish: merge

Worktree: in-place

The `Finish:` line follows the owner's rule of 2026-11-29: a green data branch is merged into local `master` in the
primary checkout and never pushed. The `Worktree:` line follows the owner's rule of the same day: data work happens
only in `../darkraise-framework-ef`, where this branch is already checked out.

## 1. Goal

Turn the model of epic 11 into a unit of work: a context that tracks the entities an application adds, attaches,
finds and changes, detects what changed against each entity's snapshot, and writes exactly those changes to
PostgreSQL atomically, in as few round trips as the checks allow; with transactions, an opt-in retry that never
replays work whose outcome is unknown, detection of concurrent use, dependency-injection registration and command
logging. Epic 13's queries then materialize through the same identity map and connection rules.

## 2. Scope

In:

- `Darkraise.Data`: the change-tracking members of `DbContext` and `DbSet<TEntity>` (§3.1), `SaveChangesAsync`,
  `DatabaseFacade` with transactions and the execution strategy, `IDbContextTransaction`, `IExecutionStrategy`,
  `DbUpdateException`, `DbUpdateConcurrencyException`, the options `UseLogger`, `EnableSensitiveDataLogging` and
  `EnableRetryOnFailure`, and `DataRegistration.AddDbContext<TContext>`.
- `Darkraise.Data.ChangeTracking`: `EntityEntry`, `EntityEntry<TEntity>`, `EntityState` (public); the state manager,
  identity map and concurrency detector (internal).
- `Darkraise.Data.Sql`: the abstract `SqlDialect` and the statement descriptions it turns into text: insert, update,
  delete and select by key (internal).
- `Darkraise.Data.Providers` and `.Providers.Postgres`: `DatabaseProvider.Dialect`, `PostgresSqlDialect`.
- `Darkraise.Data.Metadata`: what saving and finding need from the model (§3.5), and values in mapping errors behind
  the sensitive-data option (§3.10).
- `tests/Darkraise.Data.Testing`: context options and a schema per test for an announced server (§3.12), and the
  behaviour tests of this epic, run by the xUnit host and the NativeAOT data test app.
- `src/Darkraise/Data/README.md`: a section on saving with a sample kept equal to tested code (R7).

Out: LINQ and the query pipeline (epic 13; this epic fixes only the rule a streaming query follows, §3.8),
`EnsureCreatedAsync` and DDL (epic 14), relationships and their ordering (epic 16), concurrency tokens, savepoints and
bulk statements (epic 18; this epic's zero-row check already throws the conflict type epic 18 reuses), a public
`ChangeTracker` (decision 2), `OnConfiguring` (decision 3), synchronous `SaveChanges` and `Find` (architecture
decision 4: they are not declared), the R8 `orm.*` rows (benchmark register row 9: epic 13).

## 3. Design

### 3.1 The public surface

```csharp
public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();
}

registry.AddDbContext<AppDb>(o => o.UsePostgres(connectionString).EnableRetryOnFailure());

await using var db = new AppDb(options);
var note = new Note { Body = "first" };
db.Notes.Add(note);                                        // Added; an int Id generated on add stays 0
int written = await db.SaveChangesAsync(cancellation);     // 1; note.Id now holds the database's value

Note? found = await db.Notes.FindAsync([note.Id], cancellation);  // the same instance, no I/O
found!.Body = "changed";
EntityState state = db.Entry(found).State;                 // Modified
await db.SaveChangesAsync(cancellation);                   // UPDATE "Notes" SET "Body" = $1 WHERE "Id" = $2

await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellation);
db.Notes.Remove(found);
await db.SaveChangesAsync(cancellation);                   // joins the transaction
await transaction.CommitAsync(cancellation);
```

- **`DbSet<TEntity>`**: `Add(TEntity)`, `AddRange(params TEntity[])`, `AddRange(IEnumerable<TEntity>)`,
  `Update(TEntity)`, `Remove(TEntity)`, `RemoveRange(params TEntity[])`, `RemoveRange(IEnumerable<TEntity>)`,
  `Attach(TEntity)`, each returning `EntityEntry<TEntity>` (the ranges return nothing), and
  `FindAsync(params object?[] keyValues)` and `FindAsync(object?[] keyValues, CancellationToken)`, each returning
  `ValueTask<TEntity?>`, as in EF Core.
- **`DbContext`**: `Add<TEntity>`, `Update<TEntity>`, `Remove<TEntity>`, `Attach<TEntity>`, `Entry<TEntity>`
  (`EntityEntry<TEntity>`), `FindAsync<TEntity>` (both forms), `AddRange(params object[])`,
  `AddRange(IEnumerable<object>)`, `RemoveRange(params object[])`, `RemoveRange(IEnumerable<object>)`,
  `SaveChangesAsync(CancellationToken = default)` returning `Task<int>`, and `Database` (`DatabaseFacade`). The generic
  members annotate `TEntity` as `Set<T>()` does (`PublicProperties | PublicParameterlessConstructor`, `where TEntity :
  class`). The `object` ranges find each entity's type in the model by its runtime type, through the model's own
  per-type objects, never through generic code over a runtime `Type` (G1); an instance whose runtime type is not an
  entity type of the model throws `InvalidOperationException` naming the type, before any entity of the range is
  tracked.
- **`EntityEntry<TEntity>`** (`Darkraise.Data.ChangeTracking`, derives from the non-generic `EntityEntry`):
  `Entity` and `State` (get and set). `EntityState` has EF Core's members and values: `Detached` 0, `Unchanged` 1,
  `Deleted` 2, `Modified` 3, `Added` 4 (decision 7).
- **`DatabaseFacade`**: `BeginTransactionAsync(CancellationToken)` (`IsolationLevel.Unspecified`: the server's
  default level),
  `BeginTransactionAsync(IsolationLevel, CancellationToken)`, `CurrentTransaction` (`IDbContextTransaction?`) and
  `CreateExecutionStrategy()` (`IExecutionStrategy`).
- **`IDbContextTransaction`** (`IAsyncDisposable`): `CommitAsync(CancellationToken)`,
  `RollbackAsync(CancellationToken)`.
- **`IExecutionStrategy`**: `ExecuteAsync(Func<Task>)`, `ExecuteAsync(Func<CancellationToken, Task>,
  CancellationToken)`, and the same two returning `Task<TResult>` for a `Func` returning `Task<TResult>`.
- **Options** (`DbContextOptionsBuilder<TContext>`, each returning the builder): `UseLogger(ISimpleLogger)`,
  `EnableSensitiveDataLogging(bool enabled = true)`, `EnableRetryOnFailure(int maxRetryCount = 6, TimeSpan?
  maxRetryDelay = null)` (30 s when null). The options object stays cheap (architecture §3.14): it holds these values
  and the provider, nothing built. The builder accumulates every setting and each call keeps the others, so the
  order of the calls does not matter (today `UseProvider` replaces the whole options object, which would drop a
  setting made before `UsePostgres`).
- **`DataRegistration`** (§3.11): `AddDbContext<TContext>(Action<DbContextOptionsBuilder<TContext>>, ServiceLifetime
  = Scoped)` and `AddDbContext<TContext>(Action<IServiceResolver, DbContextOptionsBuilder<TContext>>, ServiceLifetime
  = Scoped)`.
- **Exceptions** (`Darkraise.Data`): `DbUpdateException : DatabaseException` with `Entries`
  (`IReadOnlyList<EntityEntry>`), and `DbUpdateConcurrencyException : DbUpdateException` (§3.7).

Every new public type carries `[Experimental("DRDATA001")]` and XML documentation (G6, R7).

### 3.2 Layers

New code goes where the layer table of architecture §3.1 already places it, so the table does not change:

| Code | Namespace | References |
|---|---|---|
| state manager, identity map, entries, concurrency detector | `Darkraise.Data.ChangeTracking` | `Metadata`, `Drivers` (`ScalarKind`) |
| `SqlDialect`, statement descriptions, text generation | `Darkraise.Data.Sql` | `Drivers` |
| `PostgresSqlDialect` | `Darkraise.Data.Providers.Postgres` | `Providers`, `Sql` |
| save pipeline (commands from entries, batches, read-back), find, transactions, execution strategy, logging, `DataRegistration` | `Darkraise.Data` | every row but the drivers' and providers' own; `DependencyInjection`, `Logging` |

`Sql` never sees the model (architecture §3.1): the save pipeline in `Darkraise.Data` describes each statement to the
dialect as a table (schema and name) and columns (name, store type, kind), and the dialect returns text.

### 3.3 Tracking and identity

A context owns one state manager. Each tracked entity has one entry: its state, its snapshot (`ScalarValue[]`,
epic 11), and for a `Modified` entry the set of properties to write. The identity map holds one entry per
(entity type, key) using epic 11's `ScalarValue` or `CompositeKey`, so a context returns one instance per key (R20).

- An `Added` entry whose key is generated by the database and still holds its CLR default (`0` for an integer key) is
  tracked outside the key index until its save reads the key back. Any number of such entries may be tracked.
- Starting to track an entity whose key equals that of a different tracked instance throws
  `InvalidOperationException` naming the entity type and its key properties, and tracks nothing: neither instance's
  entry changes. A key property holding null (a reference-type key) throws the same way.
- `Entry(e)` of an untracked entity returns an entry whose `State` is `Detached`, and does not start tracking it.

An entry whose key is generated by the database and still holds its CLR default can only be `Added` or `Detached`:
any operation or `State` assignment the table below would take to `Unchanged`, `Modified` or `Deleted` throws
`InvalidOperationException` naming the key property and that the database has not assigned it, and changes nothing
(the cells marked †). EF Core refuses the same transitions for a temporary key.

**State changes.** Each operation from each state gives this state. "All" means every property that is written on
update (§3.5) is marked to write; a snapshot is taken from the entity's current values when the entry becomes
`Unchanged` or is first tracked.

| Operation | Detached | Added | Unchanged | Modified | Deleted |
|---|---|---|---|---|---|
| `Add` | Added | Added | Added | Added | Modified, all |
| `Attach` | Unchanged, or Added when its key is generated and holds the CLR default | Unchanged † | Unchanged | Unchanged | Unchanged |
| `Update` | Modified, all, or Added when its key is generated and holds the CLR default | Added | Modified, all | Modified, all | Modified, all |
| `Remove` | Deleted † | Detached | Deleted | Deleted | Deleted |
| `State = Added` | Added | Added | Added | Added | Added |
| `State = Unchanged` | Unchanged † | Unchanged † | Unchanged | Unchanged | Unchanged |
| `State = Modified` | Modified, all † | Modified, all † | Modified, all | Modified, all | Modified, all |
| `State = Deleted` | Deleted † | Detached | Deleted | Deleted | Deleted |
| `State = Detached` | Detached | Detached | Detached | Detached | Detached |

`Unchanged` reached from `Modified` or `Deleted` re-takes the snapshot from the current values, so the entity's
current values become what the context believes the database holds, as in EF Core. `Detached` removes the entry and
its identity-map slot; the entity is not changed.

### 3.4 Connections and disposal

A context holds a connection only while an operation or a transaction needs it (architecture §3.7): each save or
find outside a transaction rents one from the provider's source and returns it when it ends, whether it succeeded or
failed. `BeginTransactionAsync` rents one and holds it until the transaction commits, rolls back or is disposed.

`DisposeAsync` disposes an open transaction (a rollback) and returns its connection, then marks the context disposed;
it is idempotent. `Dispose()` does no I/O (decision 13): it marks the context disposed and starts the asynchronous
disposal of a held transaction and connection without waiting for it; a failure there is logged at `Warning` through
the context's logger. When an operation or an open stream holds the connection, neither form touches it: disposal
marks the context disposed, and the holder disposes the transaction and returns the connection when it exits, so a
connection is never returned while it is being read (architecture §3.9). After either, every member throws `ObjectDisposedException`, as epic 11's `Set<T>()` already
does.

### 3.5 Change detection and generated values

**Detection** compares an `Unchanged` or `Modified` entry's entity with its snapshot through epic 11's
`RuntimeEntityType<TEntity>.Compare`, which allocates nothing. It runs for every entry at the start of
`SaveChangesAsync`, and for one entry when its `State` is read. Changed properties are added to the entry's set to
write, and an `Unchanged` entry with any becomes `Modified`. A `Modified` entry whose comparison finds nothing keeps
the properties it was marked with (by `Update` or `State = Modified`).

- A changed key property, or a changed property generated on add or update, throws `InvalidOperationException` naming
  the entity, the property and the fix (delete and add for a key; nothing to set for a generated column), before any
  I/O (decision 10).

**Generated and defaulted columns** (entity model spec §3.3):

| Property | On insert | On update |
|---|---|---|
| key generated on add, `short`, `int` or `long` | omitted and read back when it holds its CLR default; written otherwise | never written (a key) |
| key generated on add, `Guid` | `Guid.CreateVersion7()` assigned when tracking starts if it holds `Guid.Empty`; written (decision 11) | never written |
| other property generated on add, or with `HasDefaultValueSql` | omitted and read back when it holds its CLR default; written otherwise | written when changed |
| property generated on add or update | never written; read back | never written; read back |
| any other property | written | written when changed |

A property with a default whose CLR default is a meaningful value (`false` for a column defaulting to `true`) cannot be
written as that value on insert; EF Core has the same rule, and the README names it.

### 3.6 Saving

`SaveChangesAsync` runs detection, then builds one statement per entry:

- `Added`: `INSERT INTO <table> (<written columns>) VALUES (<placeholders>)`, with `RETURNING <read-back columns>`
  when there are any.
- `Modified`: `UPDATE <table> SET <changed columns> WHERE <key columns> = <placeholders>`, with `RETURNING` of the
  columns generated on add or update when the entity type has any.
- `Deleted`: `DELETE FROM <table> WHERE <key columns> = <placeholders>`.

Deletes run first, then updates, then inserts, each in the order its entries began tracking (decision 9). Parameters
are written through epic 11's binders. Before any I/O, a `DateTime` value is checked against its column: Kind `Utc`
for `timestamp with time zone`, `Unspecified` for `timestamp without time zone`, and `Local` for neither (the driver
refuses it); a mismatch, and any `ArgumentException` a binder or the driver's `ParameterWriter` throws while the
statements are written, fails the save with `DbUpdateException` naming that entry, with the `ArgumentException` as its
inner exception.

**Round trips** (decision 6). With no user transaction:

- one statement: sent alone as one command, with no `BEGIN`: one round trip, atomic on its own;
- two or more: a transaction is begun, its `BEGIN` travelling with the first batch, as the driver sends it; every
  statement's result is read and checked; then `COMMIT`, or `ROLLBACK` on any failure. Up to 1,000 statements this is
  two round trips.

A batch closes at 1,000 statements or when the estimated size of its parameters reaches 8 MiB (each value's encoded
size: fixed per kind, a `byte[]`'s length, three bytes per `char` of a `string`), whichever comes first, so a save's
memory is bounded by the batch and not by the save; the batches of a save share its transaction. A single statement
larger than the budget is sent alone.

Inside a user transaction (decision 16) the save never begins, commits or rolls back the transaction. Its first batch
starts with `SAVEPOINT darkraise_save`; on any failure of the save, the server's or a context-side check, the save
sends `ROLLBACK TO SAVEPOINT darkraise_save` before it throws, so the transaction holds nothing of the failed save and
accepts further commands. On success the `RELEASE SAVEPOINT darkraise_save` travels at the head of the next command
or batch the context sends in that transaction, so it costs no round trip; `COMMIT` and `ROLLBACK` make it
unnecessary. A one-statement save inside a user transaction is sent as a batch of the savepoint and the statement.

**Checks.** Each statement's result is read in order: its rows affected must be 1, and its `RETURNING` row is read
into a buffer of `ScalarValue`s per entry through the binders' `ReadValue`. A count other than 1 on an `UPDATE` or
`DELETE` throws `DbUpdateConcurrencyException` for that entry. An `INSERT` cannot affect another count without an
error. A read-back value that cannot be read into its property (NULL into a non-nullable property, an enum fault)
throws `DbUpdateException` for that entry, with epic 11's `InvalidOperationException` as its inner exception. So does a
read-back key equal to the key of another tracked instance, checked against the identity map while the results are
read. With a save-owned transaction or the savepoint of a user transaction, any of these rolls the whole save back.

A one-statement save outside a transaction has already committed when its result is read. A read-back failure there
is a failure after the commit, below.

**Success.** After the commit (or after the last result inside a user transaction), the buffered values are written
into the entities through the binders, every `Added` and `Modified` entry becomes `Unchanged` with a snapshot of its
current values, an `Added` entry whose key was read back enters the identity map, and every `Deleted` entry is
detached. The method returns the number of rows written: the sum of the statements' counts. A save with nothing to
write rents no connection and returns 0.

**A failure after the commit**: a read-back failure of a one-statement save, or an entity's setter throwing while the
results are applied. The phase still finishes for every entry, so none stays `Added`, `Modified` or `Deleted` to be
written twice: the entry at fault is detached (its entity holds values the context cannot vouch for), the others are
applied as on success. Then the save throws `DbUpdateException` for the detached entries, `IsTransient` and
`OutcomeUnknown` both false, its message saying that the save committed. EF Core has the read-back exposure too; it
needs a model whose default or computed column produces a value its property cannot hold, or a setter that throws.

### 3.7 A failed save

`DbUpdateException` is the failure of `SaveChangesAsync`. It derives from `DatabaseException`, so it carries
`IsTransient` and `OutcomeUnknown` (§3.9), and its inner exception is the cause.

**Entries** (architecture §3.15 row 12). A save writes one statement per entry, so a statement's position is its entry:

| Cause | `Entries` |
|---|---|
| `DatabaseServerException` with a `StatementIndex` (a unique violation, a check constraint) | the entry of that statement |
| zero or several rows affected by an `UPDATE` or `DELETE` (`DbUpdateConcurrencyException`) | the entry of that statement |
| read-back value that does not fit its property; `DateTime` Kind mismatch; a binder's or writer's `ArgumentException` | that entry |
| any other failure: the connection, a timeout, a server error with no index, the `BEGIN` or the `COMMIT` | every entry of the save |

`OperationCanceledException` is never wrapped (architecture §3.8); it leaves the save as a failed one.

**State after a failed save** (architecture §3.15 row 12): every entry keeps its state, snapshot and set of
properties to write; no entity receives a value read back by that save (decision 8); and the save's own transaction is
rolled back (or ended by the broken connection, which PostgreSQL rolls back). The `Guid` keys assigned when tracking
started stay, so a retry writes the same keys. Inside a user transaction the savepoint is rolled back (decision 16), so
the transaction holds nothing of the failed save and stays usable; only a broken connection ends it. A failure after
the commit is the one exception (§3.6).

**Outcome known or unknown** (architecture §3.15 row 12, programme register row 12). The context, not only the
driver, decides what a caller may retry, because it knows where in the save the connection broke:

| Where the failure happened | `IsTransient` | `OutcomeUnknown` | Why |
|---|---|---|---|
| renting the connection, or writing the first statement, as the driver reports it | the driver's | false | nothing reached the server |
| a save-owned transaction, before its `COMMIT` was written | true when the cause is a `DatabaseConnectionException` (the connection itself broke); otherwise the driver's, so a protocol or limit failure (`DatabaseProtocolException`) and a non-transient server error stay false | false | PostgreSQL rolls back an uncommitted transaction when its connection ends |
| the `COMMIT` of a save-owned transaction, answered with an error or the `ROLLBACK` tag | the driver's (true for `40001` at commit) | false | the server reported that it did not commit |
| the `COMMIT` of a save-owned transaction, once written, when the connection breaks or the command times out before its answer | false | true | the server may have committed |
| a one-statement save, once the statement was written | the driver's | the driver's (true when the connection broke or the command timed out before its answer) | the statement commits on its own |
| inside a user transaction | the driver's | the driver's | the savepoint undoes the save; `IsTransient` with a broken connection means the whole transaction is lost (driver spec §3.1) |

**Cancellation** (decision 15). The save observes its token throughout, `COMMIT` and a lone statement included, and a
cancellation ends it as a failed save (the tracker unchanged) with the driver's `OperationCanceledException`,
unwrapped (architecture §3.8). The driver sends a cancel and waits for its answer: a statement the cancel stopped
committed nothing; a statement that finished first completes the save normally; a cancel the server does not answer
within the driver's cancellation timeout throws `OperationCanceledException` whose inner exception is a
`DatabaseException` with `OutcomeUnknown` true, and only then may a cancelled save have committed. The README says
so.

`IDbContextTransaction.CommitAsync` of a user transaction throws the driver's exception unchanged, with its own
`OutcomeUnknown`; its token is the caller's, so a cancellation there leaves the outcome unknown, as the driver
documents.

### 3.8 Concurrent use and streaming

A context is not thread-safe (R22). Two guards detect misuse (decision 18), each taken with an interlocked exchange:

- **The concurrency detector.** Every member of the context, its sets and its entries that reads or changes tracking
  state, every asynchronous operation (save, find, transaction calls, disposal, and from epic 13 each query
  execution and each `MoveNextAsync` of a stream) enters it and leaves it when it completes. Entering while another
  holds it throws `InvalidOperationException` naming the operation in progress and saying a context serves one
  operation at a time; the holder is not disturbed.
- **The connection hold.** A streaming query (epic 13's `AsAsyncEnumerable`) holds the context's connection from its
  first `MoveNextAsync` until its enumerator is disposed or reaches the end (architecture §3.15 row 12). Any other
  operation that needs I/O (a save, a find, another query, a transaction call) throws `InvalidOperationException`
  naming the open stream meanwhile, never a second command on that connection. Tracking members between rows (`Add`,
  `Remove`, `Entry`) do not need the connection and work, as in EF Core.

Epic 13 implements the stream; this epic builds both guards and tests them with an internal stand-in for a stream.

### 3.9 Transactions and retries

**Transactions** (R22). `BeginTransactionAsync` rents a connection and begins on it at the level asked (the driver
refuses a level PostgreSQL lacks before any I/O); a second while one is open throws `InvalidOperationException`.
Saves and finds run on that connection until `CommitAsync`, `RollbackAsync` or `DisposeAsync` ends the transaction
and returns the connection. Disposing it without a commit rolls it back.

**Retries** (decision 4). `EnableRetryOnFailure` installs a retrying execution strategy; without it the strategy runs
each operation once.

- The strategy retries an operation whose failure has `IsTransient` true, up to `maxRetryCount` times. It never
  retries `OutcomeUnknown`, nor any other failure, nor `OperationCanceledException`. The failure of the last attempt
  is thrown unchanged.
- Before retry *n* it waits `min(maxRetryDelay, 2^(n-1) s × a random factor from 1.0 to 1.1)`, cancellable by the
  operation's token; each retry is logged at `Warning` with the attempt, the delay and the cause's type and SQLSTATE.
- `SaveChangesAsync` and `FindAsync` outside a transaction run through it, each attempt renting a fresh connection.
  A failed save left the tracker unchanged (§3.7), so the retry writes exactly the same statements.
- With the retrying strategy, `BeginTransactionAsync` outside `ExecuteAsync` of an execution strategy throws
  `InvalidOperationException` naming `CreateExecutionStrategy().ExecuteAsync`, as EF Core does, because a transaction
  cannot be retried one statement at a time. "Inside" is an `AsyncLocal` mark the strategy sets for the delegate's
  flow (decision 17), so any context created inside the delegate may begin a transaction.
- `ExecuteAsync(operation)` runs the delegate; on a transient failure it disposes the open transaction of its own
  context (a rollback), waits, and runs the whole delegate again. Operations inside the delegate do not retry on their
  own. `ExecuteAsync` does not hold the concurrency detector itself (§3.8), so the delegate's operations can.
- A save inside a user transaction accepts its changes when it succeeds, as in EF Core, before the transaction
  commits. If that transaction then rolls back, the tracker no longer matches the database. So when an attempt fails
  and the strategy's own context accepted a save inside the attempt's transaction, `ExecuteAsync` does not replay:
  it throws `InvalidOperationException` (cause attached) saying to create the context inside the delegate (decision
  17). The README's pattern does that, as EF Core's documentation recommends, and says that a context whose user
  transaction rolled back after a save holds entities the database does not.

### 3.10 Logging and sensitive data

The context logs through the options' `ISimpleLogger` (R23); with none it logs nothing. `AddDbContext` supplies one
from a registered `ISimpleLoggerFactory` when the options set none (§3.11).

- Each command or batch executed: `Information`, its SQL, elapsed milliseconds and, with sensitive data logging on,
  its parameter values; off, each parameter is shown as `?`. SQL and text values use the escaping and caps of the
  driver's `Executing` line (README, PostgreSQL driver, Logging), through one helper that moves from
  `Darkraise.Data.Drivers.Postgres` to `Darkraise.Data.Drivers` so both layers may use it.
- The `BEGIN`, `COMMIT`, `ROLLBACK` and savepoint statements a save or a user transaction sends: `Information`, as
  commands are.
- A failed command: `Error`, the same text, the exception's type and SQLSTATE, and the server's constraint, table and
  column names and message text as the driver's `DatabaseServerException` exposes them (its message text is already
  withheld for SQLSTATE class 22, which can quote a value).
- A failed save: one `Warning` naming the entity types of its entries, whether it was rolled back, committed (§3.6),
  or of unknown outcome, and its `IsTransient` and `OutcomeUnknown`.
- A model built: `Debug`, epic 11's `ToDebugString()`.

`EnableSensitiveDataLogging` is the one opt-in (R5, gate 9). Off, no log line, exception message or `ToString` of the
context's types carries a parameter value, a row value or a key value. On:

- parameters in the command log lines;
- key values in identity-conflict messages and in `DbUpdateException` messages;
- the value in epic 11's mapping errors (out-of-range enum, unknown enum name, enum value with no name; entity model
  register row 12), added by the code that catches the error with the reader or entity still at hand, so the binders'
  per-row path does not change.

### 3.11 Dependency injection

`AddDbContext<TContext>(configure, lifetime)` (R23) registers, with `lifetime` (scoped by default):

- `DbContextOptions<TContext>`, built by running `configure` on a new builder per resolution; when the options set no
  logger and the container holds an `ISimpleLoggerFactory`, the options get its logger for category
  `Darkraise.Data.DbContext`;
- `TContext`, constructed by the container (constructor injection, `DynamicallyAccessedMembers(PublicConstructors)`
  on `TContext`), so a context may take other services besides its options. The module invokes no constructor itself
  (G3).

A second `AddDbContext` for the same `TContext` throws `InvalidOperationException` naming it. The container itself
replaces a registration silently (`ServiceContainer.Register`), so `AddDbContext` checks `IsRegistered` first; the
throw follows the repository's CQRS registrations, where a different second handler for one request type throws,
rather than EF Core's `TryAdd`, which keeps the first (A19 asks the owner). The container disposes a scoped context with the scope
(`DisposeAsync` in an asynchronous scope).

### 3.12 The SQL dialect and finding by key

`SqlDialect` (`Darkraise.Data.Sql`, internal, abstract) turns a statement description into text: identifier quoting
(an embedded quote doubled), schema-qualified table names, placeholders, `RETURNING`, and two casts. Epic 13 extends
it with the query tree. `PostgresSqlDialect`:

- identifiers in double quotes; placeholders `$1`, `$2`, … in order of the parameters written;
- **parameter cast:** `$n::<store type>` whenever the column's store type is not the type its kind's codec writes,
  with the type's size removed (`character varying`, never `character varying(50)`; `numeric`, never
  `numeric(10,2)`); never on a `DateTime` parameter, whose written type follows its Kind (§3.6). So a `string`
  into `jsonb` or `citext`, and an `int` into `numeric`, are cast; an `int` into `integer` is not;
- **column cast:** a returned or selected column whose store type its kind's codec does not read (an enum stored as
  text in a column of another text type, `numeric` for an integer or floating-point property, `date` for `DateTime`)
  is cast to the kind's written type;
- store type names are compared after normalising PostgreSQL's aliases (`int4` and `integer`, `timestamptz` and
  `timestamp with time zone`, `varchar` and `character varying`, …) and case; an unknown store type is treated as
  differing, so it is cast.

These are the rules the PostgreSQL driver spec (§3.5) handed to the dialect (programme register row 13); this epic
applies them to the statements it generates, and epic 13 to queries. Statement text is cached in the model table's
entry beside the model (architecture §3.14: the model does not refer to it), in a concurrent dictionary keyed by
entity type, statement form and column set (the inserted columns, or the updated ones), shared by every context of
that model. It holds about 256 texts per entity type, checked without a lock and so approximate under races; past
that, text is built uncached. Epic 13's SQL cache joins it in the same entry.

`FindAsync` sends `SELECT <every column> FROM <table> WHERE <key columns> = <placeholders>`, materializes through
epic 11's materializer and tracks the row as `Unchanged`. A key already tracked returns its instance, whatever its
state, with no I/O, as EF Core documents. The key values must be as many as the key's properties and each of the
property's own type (an enum key as its enum type), or `FindAsync` throws `ArgumentException` before any I/O.

### 3.13 The behaviour suite

`tests/Darkraise.Data.Testing` gains, per announced PostgreSQL server:

- **a schema per test:** a disposable scope that creates `drt_<16 hex digits>` on the server, creates its own
  `PostgresSource` whose `Search Path` is that schema, gives `DbContextOptions<TContext>` built on it with
  `UsePostgres(source)` (never the process-wide `UsePostgres(string)` table, which would keep a pool per schema), and
  when disposed disposes the source, then drops the schema with `CASCADE`. Every behaviour test of this epic runs in its own schema, so a second run of the suite against the
  same servers (the NativeAOT app after the xUnit host, register 2026-11-29-data-aot-test-app row 8) meets nothing
  the first left. The tests create their tables with SQL until epic 14's `EnsureCreatedAsync`.
- the tests of this epic, listed in `BehaviourSuite.All`, so both hosts run them.

The xUnit host and the NativeAOT app run them unchanged, so the save, find, transaction and retry paths run under
NativeAOT in CI (R3), and the pool's `Data runs agree` step compares their counts. The `--minimum-expected-tests`
values of the pool's `data` and `data-aot` steps rise by the number of rows added.

### 3.14 Tests without a server

Failure paths a real server cannot produce on demand run against a scripted fake driver in `tests/Darkraise.Tests`:
a `DatabaseSource` subclass (the test assembly sees `Darkraise`'s internals and so the driver types' `private
protected` constructors) whose connections, batches and transactions return recorded results or throw a chosen
`DatabaseException` (with `IsTransient` and `OutcomeUnknown` set through its internal constructor) at a chosen step:
the rent, a statement, the `BEGIN`, the batch's results, the `COMMIT`. It also counts round trips. The state table,
detection, ordering, the outcome table of §3.7, the retry rules, the detector and the connection rules are tested
there; SQL text is tested as golden strings per statement form and cast.

### 3.15 Guards, NativeAOT and the README

- No new reflection invoke, `Compile`, suppression or runtime generic instantiation: the guard lists of
  `GuardRules.Production` do not change, and `ModuleGuardTests` stays green (R2, G1 to G6). `AddDbContext` passes
  `TContext` to the container's own type registration.
- The NativeAOT data test app publishes with zero warnings with this code reachable (R3).
- `src/Darkraise/Data/README.md` gains a "Saving" section: the sample of §3.1 (kept equal to code in
  `tests/Darkraise.Data.Testing` that a test runs, as the model sample is), the state table, generated values, round
  trips, the failure tables of §3.7, retries and their replay rule, and the sensitive-data option.
- `CLAUDE.md`'s data bullet names the new public types; programme register row 13's note and architecture §3.15 row
  13 are told that the dialect and its cast rules exist (a dated note on each).

### 3.16 Delivery and testing

One plan on `feat/data-context-saving`, executed inline. Tasks are verified with filtered `tools/test.sh --project
core` runs under the memory cap, with the database containers (`tools/data/servers.py up`) for behaviour tests, and
the NativeAOT data test app published and run against them before the end. The branch is pushed once at the end for
the pool run (portable suite, `data`, `data-aot`, `Data runs agree`, the NativeAOT publishes), and merged into local
`master` when green (Finish: merge). The data gates of `docs/dforge/gates.md` apply before the merge; this epic adds no
parser of bytes from a server, so gate 4 has no new fuzz target.

## Acceptance

A1. [test, high] Against postgres-14 and postgres-18, under the JIT and in the NativeAOT app, `Add` then `SaveChangesAsync` inserts one row per added entity and returns the number of rows written; an integer key generated on add that held 0 is omitted from the `INSERT` and the database's value is written into the entity; afterwards the entry is `Unchanged` and `FindAsync` with that key returns the same instance with no I/O.
A2. [test, high] A `Guid` key generated on add that holds `Guid.Empty` holds a version-7 GUID as soon as `Add` returns, before any I/O, and the row is inserted with that value.
A3. [test, high] A property with `HasDefaultValueSql` holding its CLR default is omitted from the `INSERT` and receives the database's default; holding another value, it is written; a property generated on add or update is never written and receives the database's value after every `INSERT` and `UPDATE` of its row.
A4. [test, high] After one property of an `Unchanged` entity changes, `Entry(e).State` is `Modified` and the save's `UPDATE` sets exactly that column, as the logged SQL and the row on the server show; a tracked entity whose values match its snapshot makes the save send nothing and return 0, renting no connection.
A5. [test, high] Every cell of the state table of §3.3 holds: each of `Add`, `Attach`, `Update`, `Remove` and `Entry(e).State = …` from each of the five states gives the state the table names, with all properties marked where it says so and the snapshot re-taken where it says so; each cell marked † throws `InvalidOperationException` for an entity whose generated key holds its CLR default and changes nothing.
A6. [test, neg, high] Tracking an instance whose key equals that of a different tracked instance, or whose reference-type key is null, throws `InvalidOperationException` naming the entity type and the key properties; neither instance's entry changes; the message holds the key value only when sensitive data logging is on.
A7. [test, high] `FindAsync` returns a tracked instance for its key, whatever its state, with no I/O; otherwise it sends one `SELECT` by key, tracks the row `Unchanged` and returns it, or returns null when no row has that key; a composite key takes its values in key order; a wrong number of values or a value of another type throws `ArgumentException` before any I/O.
A8. [test, high] A save of one statement sends one command and no `BEGIN`; a save of 2 to 1,000 small statements takes two round trips (`BEGIN` with the batch, then `COMMIT`); a save of 1,001 statements, and a save of 20 rows each holding a 1 MiB `byte[]`, each send more than one batch in one transaction; inside a user transaction a save sends neither `BEGIN` nor `COMMIT`; counted through the fake driver.
A9. [test, high] Deletes are sent before updates and updates before inserts, each in the order its entries began tracking, so one save can delete a row and insert another with the same unique value.
A10. [test, neg, high] An `UPDATE` or `DELETE` that affects no row makes `SaveChangesAsync` throw `DbUpdateConcurrencyException` whose `Entries` is that entry; on the server none of the save's other statements is committed.
A11. [test, neg, high] A server error in statement *i* of a save (a unique violation) throws `DbUpdateException` whose `Entries` is the entry statement *i* wrote and whose inner exception is the `DatabaseServerException`; on the server nothing of the save is committed.
A12. [test, neg, high] After any failed save (A10, A11, a broken connection, a cancelled token), every entry has the state, snapshot and properties to write it had before the save, no entity holds a value read back by that save, and calling `SaveChangesAsync` again after removing the cause writes the same rows with the same `Guid` keys.
A13. [test, high] The outcome table of §3.7 holds, through the fake driver: a connection that breaks before a save-owned transaction's `COMMIT` is written gives `IsTransient` true and `OutcomeUnknown` false, while a `DatabaseProtocolException` there gives both false; a `COMMIT` answered with an error gives `OutcomeUnknown` false; one that breaks once that `COMMIT` is written, or once a one-statement save is written, gives `OutcomeUnknown` true and `IsTransient` false; a failure renting the connection keeps the driver's flags.
A14. [test, neg, high] With `EnableRetryOnFailure(3)`, a save that fails transiently twice and then succeeds writes its rows once and returns their count; one that fails transiently four times makes four attempts and no fifth; a failure with `OutcomeUnknown`, a non-transient one and an `OperationCanceledException` are thrown after one attempt; a token cancelled during a retry delay ends the wait with `OperationCanceledException`; without `EnableRetryOnFailure` nothing is retried.
A15. [test, neg, high] With the retrying strategy, `BeginTransactionAsync` outside `CreateExecutionStrategy().ExecuteAsync` throws `InvalidOperationException` naming that method; inside it, on a context created in the delegate, a transient failure anywhere in the delegate (its `CommitAsync` included) rolls back the transaction and runs the whole delegate again, whose update is then committed exactly once; an operation inside the delegate is not retried on its own; a delegate that saved on the strategy's own context inside the failed attempt's transaction is not replayed and throws `InvalidOperationException`.
A16. [test, high] Against postgres-14 and postgres-18, `BeginTransactionAsync(level)` runs at that level (`SHOW transaction_isolation` inside it); saves inside it join it; `RollbackAsync` leaves none of their rows and `CommitAsync` keeps them all; disposing it without a commit rolls back; a second `BeginTransactionAsync` while one is open throws `InvalidOperationException`.
A17. [test, neg, high] A second operation on a context (a tracking member, a save, a find, a transaction call, disposal) started while one is in progress throws `InvalidOperationException` naming the operation in progress, and the first completes unaffected; started after it completed, it succeeds. While an internal stand-in for an open stream holds the connection, `Add`, `Remove` and `Entry` succeed and a save, a find or a transaction call throws `InvalidOperationException` naming the open stream.
A18. [test, high] Outside a transaction a context holds no connection between operations (the source's pool shows it returned after each save and find, failed ones included); `DisposeAsync` rolls back an open transaction and returns its connection, and the next rent of that connection sees no transaction; `Dispose()` returns without waiting and the connection reaches the pool; every member of a disposed context throws `ObjectDisposedException`.
A19. [test, medium] `AddDbContext<TContext>` registers `TContext` and `DbContextOptions<TContext>` with the lifetime given (scoped by default: one context per scope, a new one in each scope); the resolver overload reads registered services; with no logger configured and an `ISimpleLoggerFactory` registered, the context logs through a logger of category `Darkraise.Data.DbContext`; a second `AddDbContext` for the same `TContext` throws `InvalidOperationException`. Q: should a second `AddDbContext` for the same context type throw (the repository's rule for a second registration), or be ignored as EF Core's `TryAdd` does?
A20. [test, neg, high] Every command and batch a context executes is logged at `Information` with its SQL and elapsed time, and a failed one at `Error`; with sensitive data logging off, no log line, exception message or `ToString` produced by a test that saves, finds, conflicts and fails contains any parameter, row or key value the test used; with it on, the parameter values appear in the command lines.
A21. [test, high] With sensitive data logging on, the out-of-range enum, unknown enum name and enum value with no name errors, the identity conflict and `DbUpdateException` messages carry the offending value; off, they carry none (entity model register row 12).
A22. [test, neg, high] A `DateTime` property whose Kind does not match its column (`Utc` for `timestamp with time zone`, `Unspecified` for `timestamp without time zone`, `Local` for either) fails `SaveChangesAsync` with `DbUpdateException` naming that entry and property, before any I/O.
A23. [test, high] `PostgresSqlDialect` produces golden text for each statement form (insert with and without `RETURNING`, update, delete, select by key, single and composite keys, a schema-qualified table, an identifier holding a double quote) and for each cast rule of §3.12: a parameter cast with the unsized name, none on `DateTime`, none when the store type is the kind's own under any alias, a column cast for a type the codec does not read; and against postgres-14 and postgres-18 a save and a find of an entity with `jsonb`, `citext`, `numeric` and `varchar(n)` columns over `string`, `int` and `decimal` properties round-trip.
A24. [test, neg, high] Publishing the NativeAOT data test app for linux-x64 reports zero trim and AOT warnings, and on the pool its `data-aot` run of this epic's behaviour tests passes with the same counts as the xUnit `data` run (`Data runs agree`).
A25. [test, neg, high] `ModuleGuardTests` and `NamespaceGuardTests` pass with `GuardRules.Production`'s three allow lists unchanged.
A26. [test, high] Every behaviour test of this epic runs in its own schema, dropped when it ends, so running the suite twice in a row against the same servers passes both times and leaves no `drt_` schema behind.
A27. [test, neg, high] Changing a key property of a tracked `Unchanged` or `Modified` entity, or a property generated on add or update, makes the next `Entry(e).State` or `SaveChangesAsync` throw `InvalidOperationException` naming the entity and the property, before any I/O.
A28. [test, high] Adding entities of a type outside the model through `AddRange(params object[])` throws `InvalidOperationException` naming the type and tracks no entity of the range; entities of several model types in one range are each tracked under their own type.
A29. [test, high] The README's saving sample equals code in `tests/Darkraise.Data.Testing` that a behaviour test runs against PostgreSQL, checked by a documentation test as `ModelDocumentationTests` checks the model sample.
A30. [test, medium] When the last retry fails, `SaveChangesAsync` throws that attempt's `DbUpdateException` unchanged, so a caller catches the same type with or without retries. Q: throw the last failure unchanged, or wrap it in a `RetryLimitExceededException` as EF Core does, which ported `catch` blocks may name?
A31. [test, neg, high] A token cancelled at any step of a save, its `COMMIT` included, ends it with the driver's `OperationCanceledException` unwrapped and every entry as before the save; against postgres-14 and postgres-18, a one-row `UPDATE` blocked on a row lock that another connection holds ends within 5 s of its token being cancelled, with the row unchanged.
A32. [test, neg, high] Inside a user transaction, a save that fails (a zero-row `UPDATE` after a successful `INSERT` in the same save, and a unique violation) is undone back to its savepoint: a further save in the same transaction succeeds and, after `CommitAsync`, the server holds that further save's rows and none of the failed save's, each exactly once; a successful save sends no extra round trip for its savepoint.
A33. [test, neg, high] When an entity's setter throws while a committed save's results are applied, or a one-statement save's read-back value does not fit its property, the save throws `DbUpdateException` with both flags false and a message saying it committed, the entry at fault is `Detached`, every other entry of the save is `Unchanged` or detached as on success, and a second `SaveChangesAsync` writes nothing; a read-back key equal to another tracked instance's key rolls a save-owned transaction back.
A34. [test, high] `EnableRetryOnFailure`, `UseLogger` and `EnableSensitiveDataLogging` take effect whether they are called before or after `UsePostgres`.

## Riskiest assumption

That the PostgreSQL cast rule of §3.12 can be decided from a column's store type text alone: that a normalised name
tells whether a binary parameter of the kind's written type is accepted by the column (an implicit or assignment
cast exists, or the types are equal) and whether the kind's codec reads the column's binary result. If it cannot, a
save into a column declared with an alias, a size or a domain fails at the server (`42804`) or a read-back fails in
the codec, and the rule needs the server's catalog (`pg_type`, `pg_cast`) at model build instead of a name table.
Evidence: the PostgreSQL driver spec §3.5 states the rule for parameters and selected columns, but no code applies it
yet. unverified — the plan's first task verifies it: it saves and finds, on postgres-14 and postgres-18 through the
driver with hand-built statements from the dialect, a row for every R15 kind under its default store type, under each
alias, and under `jsonb`, `citext`, `numeric(p,s)`, `varchar(n)`, `date` for `DateTime`, and a domain over `text`,
before the save pipeline is built on the rule.

## Critic findings

One `dforge:judge-opus` round, 2026-12-02 (`.dforge/critic-2026-12-02-data-context-saving-design-report.md`): 2 Blocker,
1 High, 9 Medium, 3 Nit; every one fixed in the spec.

- Blocker, fixed: a failed save inside a user transaction left its other statements applied while the tracker said
  nothing was written; an internal savepoint now undoes it (decision 16, §3.6, §3.7, A32).
- Blocker, fixed: `ExecuteAsync` replayed the delegate on a context whose tracker had accepted a rolled-back save; the
  "inside" mark is an `AsyncLocal`, the README pattern creates the context in the delegate, and such a replay is
  refused (decision 17, §3.9, A15).
- High, fixed: one guard for both tracking and streams would make `Add` and `Remove` throw inside an `await foreach`;
  split into a detector and a connection hold (decision 18, §3.8, A17).
- Medium, fixed: decision 15 made most saves deaf to cancellation; the save now observes its token throughout and
  the driver's own cancel outcome is documented (decision 15, §3.7, A31).
- Medium, fixed: any connection break before `COMMIT` was transient, so protocol and limit failures were retried; now
  only a `DatabaseConnectionException` is made transient there (§3.7, A13).
- Medium, fixed: a setter or identity failure while applying a committed save's results was undefined; read-back keys
  are checked before the commit, and the apply phase finishes for every entry (§3.6, A33).
- Medium, fixed: a one-statement save's read-back failure left a committed row `Added`; now the entry is detached and
  the message says the save committed (§3.6, A33).
- Medium, fixed: disposal during an operation could return a connection mid-read; disposal enters the detector and
  leaves the return to the holder (§3.4, §3.8, A17).
- Medium, fixed: batches had no byte bound; a batch also closes at 8 MiB of estimated parameters (§3.6, A8).
- Medium, fixed: the statement cache had no owner; it sits beside the model in the model table's entry, concurrent and
  approximately capped (§3.12).
- Medium, fixed: logs did not show `COMMIT`, a save's outcome or a server error's constraint; added (§3.10).
- Medium, fixed: `UseProvider` replaced the options object, dropping earlier settings; the builder now accumulates
  (§3.1, A34).
- Nit, fixed: the citation for throwing on a second `AddDbContext` was wrong; corrected, A19 still asks the owner.
- Nit, fixed: the schema scope now owns and disposes its source (§3.13).
- Nit, fixed: an `Added` entry whose generated key holds its default can only be `Added` or `Detached` (§3.3, A5).

## Review rulings
