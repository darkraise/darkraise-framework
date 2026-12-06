# Data relationships, Include and joins — design

**Written 2026-12-06.** Data programme epic 16 (`docs/dforge/registers/2026-11-28-data-programme.md` row 16; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R29), inside the architecture of
`docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.1, §3.6, §12) and on the model, saving, query and schema
epics (`docs/dforge/specs/2026-12-02-data-entity-model-design.md`, `2026-12-02-data-context-saving-design.md`,
`2026-12-03-data-linq-queries-design.md`, `2026-12-05-data-raw-sql-schema-design.md`). darkraise-framework at
`b3cc19a36` (epic 15's tip), branch `feat/data-relationships` in `../darkraise-framework-ef`. Requirement register:
`docs/dforge/registers/2026-12-06-data-relationships.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-06).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **Scope past R29.** Asked which of four EF Core features just past R29 this epic also builds (recommendation: none,
   each a candidate row). Answer: **"Many-to-many, Explicit loading, Filtered Include, Split queries"** — all four
   (§3.3, §3.9, §3.7, §3.8).
3. **Shadow foreign keys.** Asked: support EF Core's shadow foreign key (a navigation with no foreign-key property gets
   a hidden column whose value lives in the tracker), or require a CLR foreign-key property. Answer: **"Support them
   (Recommended)"** (§3.2, §3.4).
4. **Collection navigations inside queries** (`c.Orders.Any(…)`, `c.Orders.Count()`, `Select(c => c.Orders)`). Asked:
   this epic, or epic 17 with the other subqueries. Answer: **"Epic 17 (Recommended)"** (§3.6). Reference navigations
   in queries are this epic's.
5. **How a save gives dependents the keys the database generates for their principals.** Offered: a round trip per
   dependency level (recommended, provider-neutral), one statement of chained CTEs (PostgreSQL only), or client-side
   keys (HiLo). Answer: **"Can we make the CTE way is default for postgres, and round trip is default for others?"**
   So the PostgreSQL provider chains by default, and the round trip per level is the provider-neutral path every
   later provider uses (§3.5). Both are built; the round-trip path is run against PostgreSQL through `UseChainedSaves(false)`
   (§3.5, critic M7) so the MySQL, SQL Server and SQLite epics inherit a tested path.

Proposed by the author, each recorded where the design states it:

6. **Every entity type of a relationship is named by the application** (§3.2): through a `DbSet<T>` property,
   `Set<T>()` or `ModelBuilder.Entity<T>()`. A navigation to a class the model does not hold is a model failure, never
   a discovered entity type. This is architecture §12's open case: the module cannot reach a type's members from a
   runtime `Type` under NativeAOT (README §How entity types reach the module). EF Core discovers such types; the
   porting guide gets the row.
7. **Relationship conventions are EF Core 10's** (§3.2): navigation discovery, inverse pairing, foreign-key names,
   required from nullability, the default delete behaviours, the foreign-key index and the constraint name. The module
   also reads `[ForeignKey]`, `[InverseProperty]` and `[Required]` on a reference navigation, which entity model
   register row 13 listed as not read.
8. **The principal key is the primary key** (§3.2). `HasPrincipalKey` and alternate keys are a candidate row.
9. **All seven `DeleteBehavior` values, EF Core's defaults and EF Core's tracked-entity table** (§3.4): `Cascade` for
   a required relationship, `ClientSetNull` for an optional one; cascade and orphan deletion happen at once
   (`Remove`, or the change detection that sees the orphan), as EF Core's default `CascadeDeleteTiming` and
   `DeleteOrphansTiming` (`Immediate`) do; the two timings are not configurable.
10. **Graph tracking and fix-up follow EF Core** (§3.4): `Add`, `Attach` and `Update` walk the reachable graph;
    change detection compares reference navigations and collection membership with snapshots; a navigation and a
    foreign key are kept in step; when both changed and disagree, the navigation wins.
11. **Statements are ordered per row by dependency** (§3.5); rows with no dependency between them keep today's order
    (deletes, updates, inserts, each in tracking order), so a model without relationships saves exactly as before. A
    cycle through an optional foreign key is broken there with a later update, as EF Core does; a cycle of required
    foreign keys fails before any I/O.
12. **Joins translate as EF Core translates them** (§3.6): `Join` to `INNER JOIN`, `GroupJoin`+`SelectMany`+
    `DefaultIfEmpty` to `LEFT JOIN`, `SelectMany` over a collection navigation or over a set with a correlated `Where`
    to `INNER`/`LEFT JOIN`, an uncorrelated `SelectMany` to `CROSS JOIN`, a reference navigation to `INNER JOIN` when
    the relationship is required and the navigation is on the dependent, else `LEFT JOIN`. A join key compares with
    SQL `=`, so a NULL key matches nothing, as `Enumerable.Join` skips null keys.
13. **Include runs as one statement by default** (§3.7): reference includes and collection includes are joins; rows
    are ordered by the query's orderings, then the root key, then each collection's key; a paged or distinct root is
    wrapped first (epic 13's derived table).
14. **A filtered Include pages with `ROW_NUMBER()`** (§3.7), not PostgreSQL's `LATERAL`: MySQL 8, SQL Server and
    SQLite all have window functions, and `LATERAL` has no SQLite or SQL Server form.
15. **A split query buffers** (§3.8): one connection reads one result at a time, so the root's rows are read to the end
    before the next statement is sent, and `AsAsyncEnumerable` over a split query yields once every statement has
    run. EF Core streams split queries on servers that allow several open results; PostgreSQL's protocol does not.
16. **Include and a projection** (§3.7): an Include whose entity a later `Select` removes from the result throws
    `NotSupportedException`, where EF Core ignores it; an Include before a terminal operator that returns no entity
    (`CountAsync`, `AnyAsync`, `SumAsync` and the others) is ignored, as EF Core ignores it, because paging code counts
    the same query it lists.
17. **Navigation accessors are typed delegates built through a two-level generic visitor** (§3.2): the entity type's
    visitor visits the related type, so code generic over both types builds `Func<TEntity, TRelated?>`,
    `Action<TEntity, TRelated?>` and the collection's typed operations. No `MakeGenericType` and no reflection invoke
    per row (G1, G3 unchanged). The riskiest assumption (§5) was probed under NativeAOT before this spec.
18. **The implicit many-to-many join entity has no application type** (§3.3): one runtime entity type per join table,
    all over one internal CLR class whose values are read and written by property index, tracked and saved through the
    same state manager and save path as every entity.
19. **Explicit loading and shadow values get EF Core's entry members, and only those the features need** (§3.1):
    `Reference`, `Collection` (each with `LoadAsync`, `IsLoaded`, `Query`, `CurrentValue`) and `Property(string)`
    (`CurrentValue`, `OriginalValue`, `IsModified`), plus `EF.Property<T>` for queries.
20. **Foreign keys are added after every table exists** (§3.10): `EnsureCreatedAsync` runs `CREATE TABLE` for each
    table, the indexes, then one `ALTER TABLE … ADD CONSTRAINT … FOREIGN KEY` per relationship, so table order and
    cycles need no sort. `EnsureDeletedAsync` is unchanged: one `DROP TABLE` naming every model table removes the
    constraints between them.
21. **Include takes lambdas only** (§3.7). The string overload `Include("Orders.Lines")` is a candidate row: its
    text would become a query value slot (epic 13's slot rule), and a navigation path belongs to the query's shape.

Early CI: none

Finish: merge

Worktree: in-place

The `Early CI:` line follows the owner's rule of 2026-11-29 (CI once per epic, on the branch pushed at its end) until
the spec review asks; the `Finish:` line follows the owner's rule of the same day: a green data branch is merged into
local `master` in the primary checkout and never pushed. The `Worktree:` line follows the owner's rule of the same day:
data work happens only in `../darkraise-framework-ef`, where this branch is cut.

## 1. Goal

Entities that refer to each other: the model holds one-to-many, one-to-one and many-to-many relationships with foreign
keys (shadow ones included) and enforces them in the schema; a context keeps navigations and foreign keys in step,
tracks and saves whole graphs in dependency order, giving dependents the keys their principals receive; and LINQ
reaches related rows through navigations, joins, `Include`/`ThenInclude` (filtered, single or split) and explicit
loading. All of it publishes with NativeAOT at zero warnings and runs against PostgreSQL 14 and 18.

## 2. Scope

In:

- R29: one-to-many, many-to-one and one-to-one relationships with foreign keys; fix-up; `Include`/`ThenInclude`;
  joins in LINQ (register rows 1 to 4).
- Decision 2's four: many-to-many with an implicit or explicit join entity, explicit loading, filtered Include, split
  queries (rows 5 to 8). Decision 3: shadow foreign keys (row 9). Decision 5: the two save paths (row 10).
  Architecture §12's navigation-only entity type (row 11, by decision 6).
- Foreign-key constraints and indexes in `EnsureCreatedAsync`.
- Golden SQL and DDL tests, behaviour-suite tests on postgres-14 and postgres-18 (run under the JIT and in the NativeAOT
  data test app), guard and README updates, the porting guide's rows for the members this epic offers.

Out:

- Collection navigations inside predicates and projections (decision 4: epic 17), and `SelectMany` whose inner
  sequence pages or orders (it needs `LATERAL`; epic 17's subqueries).
- `HasPrincipalKey` and alternate keys (decision 8), owned and complex types, inheritance mapping (TPH, TPT, TPC),
  lazy loading (programme non-goal), `AutoInclude`, `AsNoTrackingWithIdentityResolution`, the string `Include`
  (decision 21), entity equality against a value (`o.Customer == customer`; only comparison with `null` translates),
  `ChangeTracker.CascadeDeleteTiming`/`DeleteOrphansTiming` (decision 9), `DeleteBehavior` as an attribute: candidate
  rows, added when a consumer needs one.
- `ExecuteUpdateAsync`/`ExecuteDeleteAsync` and concurrency tokens (epic 18); grouping and set operations (epic 17);
  migrations (D7); new benchmark rows (the R8 rows stand; D8's budget may add an Include row).
- The other providers: their dialects use §3.5's round trip and §3.7's `ROW_NUMBER()` form when their epics come.

## 3. Design

### 3.1 The public surface

Names and shapes follow EF Core 10, in namespaces whose last segment is EF Core's (README §Layers). Every top-level
public type carries `[Experimental("DRDATA001")]` (G6).

`Darkraise.Data`:

- `enum DeleteBehavior { ClientSetNull, Restrict, SetNull, Cascade, ClientCascade, NoAction, ClientNoAction }`, EF
  Core's values in EF Core's order.
- `enum QuerySplittingBehavior { SingleQuery, SplitQuery }`.
- `static class EF` with `static TProperty Property<TProperty>(object entity, string propertyName)`: translated inside
  a query, throws `InvalidOperationException` when called outside one.
- `DataQueryableExtensions` gains `Include<TEntity, TProperty>(this IQueryable<TEntity>,
  Expression<Func<TEntity, TProperty>>)` returning `IIncludableQueryable<TEntity, TProperty>`, the two `ThenInclude`
  overloads (after a reference: `IIncludableQueryable<TEntity, TPrevious>`; after a collection:
  `IIncludableQueryable<TEntity, IEnumerable<TPrevious>>`), `AsSplitQuery` and `AsSingleQuery`. Each annotates
  `TEntity` as the existing operators do.
- `PostgresContextOptionsBuilder.UseQuerySplittingBehavior(QuerySplittingBehavior)` (default `SingleQuery`) and
  `UseChainedSaves(bool enabled = true)` (§3.5).

`Darkraise.Data.Query`: `interface IIncludableQueryable<out TEntity, out TProperty> : IQueryable<TEntity>`.

`Darkraise.Data.Metadata.Builders`:

- `EntityTypeBuilder<TEntity>` gains `HasOne<TRelated>(Expression<Func<TEntity, TRelated?>>? navigation = null)`,
  `HasMany<TRelated>(Expression<Func<TEntity, IEnumerable<TRelated>?>>? navigation = null)` (each `where TRelated :
  class`, `TRelated` annotated as `Entity<T>` annotates its type) and `Property<TProperty>(string propertyName)`, which
  configures a CLR property by name or declares a shadow property.
- `ReferenceNavigationBuilder<TEntity, TRelated>`: `WithMany(…)` and `WithOne(…)`.
- `CollectionNavigationBuilder<TEntity, TRelated>`: `WithOne(…)` and `WithMany(…)`.
- `ReferenceCollectionBuilder<TPrincipal, TDependent>`: `HasForeignKey(Expression<Func<TDependent, object?>>)`,
  `HasForeignKey(params string[])` (a name no CLR property has declares a shadow property), `IsRequired(bool = true)`,
  `OnDelete(DeleteBehavior)`, `HasConstraintName(string)`.
- `ReferenceReferenceBuilder<TEntity, TRelated>`: `HasForeignKey<TDependent>(…)` in both forms (`TDependent` must be
  one of the two), `IsRequired`, `OnDelete`, `HasConstraintName`.
- `CollectionCollectionBuilder<TLeft, TRight>`: `UsingEntity(string joinEntityName)` and `UsingEntity<TJoin>()`.

`Darkraise.Data.ChangeTracking`:

- `EntityEntry` gains `Property(string propertyName)` returning `PropertyEntry` (`object? CurrentValue { get; set; }`,
  `object? OriginalValue { get; }`, `bool IsModified { get; }`).
- `EntityEntry<TEntity>` gains `Reference<TProperty>(Expression<Func<TEntity, TProperty?>>)` returning
  `ReferenceEntry<TEntity, TProperty>` and `Collection<TProperty>(Expression<Func<TEntity, IEnumerable<TProperty>>>)`
  returning `CollectionEntry<TEntity, TProperty>`; both derive from `NavigationEntry` (`bool IsLoaded { get; set; }`,
  `Task LoadAsync(CancellationToken cancellationToken = default)`) and add `IQueryable<TProperty> Query()` and
  `CurrentValue` (get and set: the reference, or the collection object).

A composite foreign key by anonymous type (`HasForeignKey(o => new { o.A, o.B })`) raises IL2026 at the application's
call site as the anonymous `HasKey` does; the names form raises none (README §Model's NativeAOT paragraph, extended).

### 3.2 The model: navigations, foreign keys, relationships

**Runtime types** (`Darkraise.Data.Metadata`, internal). `RuntimeForeignKey`: dependent and principal entity types,
dependent properties (in principal-key order), the principal key, `IsRequired`, `IsUnique` (one-to-one),
`DeleteBehavior`, the constraint name, and its navigations: `DependentToPrincipal` and `PrincipalToDependent`, each a
`RuntimeNavigation` or null. `RuntimeNavigation`: name, declaring type, target type, `IsCollection`, its foreign key,
its inverse, and its accessor. `RuntimeSkipNavigation`: a many-to-many navigation, its join entity type, the two foreign
keys it crosses and its inverse. `RuntimeEntityType` gains `ForeignKeys` (as dependent), `ReferencingForeignKeys` (as
principal), `Navigations` and `SkipNavigations`, built in one pass after every entity type's properties and key exist
(the convention pass of `ModelConventions` gains a second stage; today each entity finishes alone). `RuntimeProperty`
gains `IsShadow`.

**Names** (critic H2). `RuntimeEntityType` gains `Name`: the CLR type's name for an application type, the join entity's
name for an implicit join type (§3.3). Model order, `ToDebugString`, every model, tracking and save message, and the
table collision check use `Name`; `RuntimeModel`'s lookup by CLR type holds application types only. `ToDebugString`
also prints one line per foreign key and navigation: dependent and principal, columns, required, delete behaviour,
constraint name, `shadow` where a property is, and the convention step or attribute that chose it (critic M10).

**Which properties are navigations.** A public instance property, not `[NotMapped]`, whose type is an entity type of
the model is a reference navigation; one whose type is `ICollection<T>`, `ISet<T>`, `HashSet<T>`, `IList<T>`, `List<T>`,
`IEnumerable<T>` or `IReadOnlyCollection<T>` of an entity type `T` is a collection navigation. Today both fail the build
as unsupported column types; that failure stays for any other class, with its Fix extended: "if it is a navigation, add
a `DbSet<T>` property or call `modelBuilder.Entity<T>()`" (decision 6). A reference navigation needs a setter (public,
private or `init`). A collection navigation needs a setter, or a getter whose object the class creates (`{ get; } =
new List<Order>()`); a `null` collection behind a get-only property fails at first use with `InvalidOperationException`
naming the navigation.

**Accessors** (decision 17). Each `RuntimeEntityType<TEntity>` builds its navigations through a visitor generic over
`TEntity` that the target's `RuntimeEntityType<TRelated>` accepts, so `ReferenceAccessor<TEntity, TRelated>` and
`CollectionAccessor<TEntity, TRelated, TCollection>` hold `MethodInfo.CreateDelegate` delegates typed over both. A
missing collection is created as `HashSet<TRelated>(ReferenceEqualityComparer.Instance)` for `ICollection<T>`, `ISet<T>`,
`HashSet<T>`, `IEnumerable<T>` and `IReadOnlyCollection<T>`, and as `List<TRelated>` for `IList<T>` and `List<T>`. A
collection object the application assigned is used if it is an `ICollection<TRelated>` that is not read-only; otherwise
the first add throws `InvalidOperationException` naming the navigation.

**Relationships by convention**, in EF Core 10's order:

1. **Pairing.** Between entity types A and B, a navigation from A to B and one from B to A pair when each is the only
   candidate on its side, or when `[InverseProperty]` or the fluent API pairs them. Two or more candidates on a side
   with nothing to pair them is a failure naming the candidates (Fix: `[InverseProperty]` or `HasOne`/`HasMany`).
2. **Kind.** Reference with collection, or a lone reference, or a lone collection: one-to-many, the collection's (or
   the referenced) type is the principal. Reference with reference: one-to-one. Collection with collection:
   many-to-many (§3.3).
3. **Foreign key** on the dependent, first match, names compared case-insensitively: `<navigation><key property>`,
   `<navigation>Id`, `<principal type><key property>`, `<principal type>Id`, where `<navigation>` is the dependent's
   navigation to the principal (absent for a lone collection) and each composite key property takes the prefix in key
   order. `[ForeignKey]` on the navigation (naming properties) or on a property (naming the navigation) overrides. With
   no match, a shadow property is declared, named `<navigation><key property>` (or `<principal type><key property>`),
   with the key's type made nullable, suffixed `1`, `2`… if the name is taken.
4. **One-to-one dependent.** The side with a matching foreign-key property, or the one `HasForeignKey<TDependent>` or
   `[ForeignKey]` names. Neither or both: failure (Fix: `HasForeignKey<TDependent>`). A one-to-one foreign key is
   unique.
5. **Required.** Every foreign-key property non-nullable, or `[Required]` on the dependent's navigation, or
   `IsRequired()`. `IsRequired()` on a nullable CLR foreign key makes the column `NOT NULL`.
6. **Delete behaviour** (decision 9): `OnDelete`, else `Cascade` when required, else `ClientSetNull`.
7. **Index.** One per foreign key whose columns are not a leading prefix of the primary key or of another index:
   `IX_<table>_<columns>`, unique for one-to-one, shortened by `IdentifierNames.Shorten` as today.
8. **Constraint name** `FK_<dependent table>_<principal table>_<columns joined by _>`, or `HasConstraintName`, shortened
   the same way.

Precedence is fluent over annotation over convention, per facet, as for properties and keys (`ColumnRules`).

**Shadow properties.** A shadow property is a `RuntimeProperty` with no CLR member: its value lives in the tracker
(§3.4). It is in `Properties` and shares their index and bit space (key properties first, then by name, as today), and
its `ColumnBinder<TEntity>` reads and writes the entry's value array instead of the entity (critic M5); the join row's
binders read and write the `JoinRow`'s array the same way. `Snapshot` and `Compare` take the entry with the entity, so
the one-binder-per-property invariant (`RuntimeEntityType.cs:118`) holds. Declared by step 3, by `HasForeignKey("Name")` or by `Property<T>("Name")`; it has a column, a store type and
nullability as any property, and `Property<T>("Name")` configures it with the existing `PropertyBuilder<T>`.

**Model failures** join the existing list (`ModelBuildFailures`, one line each with its Fix, no value named): a
navigation to a type outside the model; ambiguous pairing; an undetermined one-to-one dependent; a foreign key whose
count or types do not match the principal key (a nullable form of the key's type is accepted); a fluent or annotation
name that is not a property or navigation; `SetNull` on a required relationship; a navigation on a keyless entity type
or to a keyless principal; an unsupported collection type; a reference navigation without a setter; two relationships
whose foreign keys share a shadow property name the configuration fixed; a `UsingEntity<TJoin>` whose type lacks
exactly one foreign key to each side; and two entity types, join types included, mapped to one table (two
many-to-many relationships between one pair of types both default to `<Left><Right>`; Fix: `UsingEntity("Name")`)
(critic M8). A foreign key whose dependent or principal has no table (`ToView`) gets no constraint and no index, as in
EF Core (critic M9).

### 3.3 Many-to-many

**Implicit join entity** (decision 18). Two collection navigations paired as each other's inverse with no foreign key
between them make a many-to-many. Its join entity type is `<Left><Right>` (the two CLR type names in ordinal order),
mapped to a table of that name, with two shadow foreign-key properties named `<navigation on the other side><key
property>` (EF Core's `PostsId`, `TagsId` for `Post.Tags`/`Tag.Posts`), a composite primary key of both (left first),
two required foreign keys with `Cascade`, and an index on the second. `UsingEntity("Name")` renames the entity and its
table. Its CLR class is one internal `JoinRow` holding its values by index; `RuntimeModel.FindEntityType(Type)` never
returns a join type.

**Explicit join entity.** `UsingEntity<TJoin>()` maps the skip navigations over an entity type of the model whose two
foreign keys (by convention or configured on `TJoin`) reach the two sides. Its rows are ordinary entities; a row the
tracker creates for a skip navigation is `new TJoin()` with its foreign keys set and other properties at their
defaults.

Skip navigations take part in fix-up, graph tracking, saving (a join row is a dependent of both sides), `Include`,
`ThenInclude`, filtered `Include`, `SelectMany` (two joins) and explicit loading.

### 3.4 Change tracking

**Shadow values.** `InternalEntry` gains a `ScalarValue[]` of shadow values. A tracking query's shaper reads shadow
columns into the entry it creates; `Snapshot` and `Compare` cover them, so `ToWrite` marks a changed shadow property as
it marks a CLR one. A no-tracking query uses them only to connect the graph it returns.

**Graph tracking** (decision 10). `Add`, `Attach` and `Update` (and their `Range` forms, `DbSet` and `DbContext`) walk
reference and collection navigations depth-first from each argument; every untracked entity reached takes the
operation's state by today's table (`Attach` gives `Added` to an unassigned generated key), and an entity already
tracked keeps its state. `Remove` touches only its argument, then applies the delete behaviours below. The walk runs
under the concurrency detector, and a failure leaves no entity of the walk tracked.

**Fix-up.** Per foreign key, the state manager keeps an index from a dependent's foreign-key value to its tracked
dependents. When an entity starts being tracked (query, `FindAsync`, `Add`/`Attach`/`Update`, a save's read-back) it is
connected both ways: as a dependent, its reference navigation is set to the tracked principal with that key and it is
added to the principal's collection; as a principal, its tracked dependents are connected to it. An `Added` principal
whose generated key is still unassigned is connected through navigations only (the graph the application built), never
by key.

**Change detection** compares, besides scalar values, a snapshot of each reference navigation (the object) and of each
collection (its members by reference), taken when the scalar snapshot is:

- a changed foreign key moves the dependent: navigations to the tracked principal with the new key, or `null`;
- a changed reference navigation sets the foreign key from the new principal (or its pending generated key, §3.5) and
  moves the dependent between collections;
- an entity added to a collection gets its foreign key set; an entity reached this way that is untracked becomes
  `Added`;
- an entity removed from a collection, or whose required reference was set to `null`, is severed: an optional
  relationship sets its foreign key to `null`; a required one deletes it when the behaviour is `Cascade` or
  `ClientCascade` (orphan deletion), and otherwise fails at the save (below);
- a navigation and a foreign key that both changed and disagree: the navigation wins.

**Delete behaviours on tracked dependents** (EF Core's table). `Remove(principal)`: `Cascade` and `ClientCascade`
delete each tracked dependent (an `Added` one is detached), recursively; `SetNull` and `ClientSetNull` on an optional
relationship set each tracked dependent's foreign key and navigation to `null` (it becomes `Modified`); `Restrict`,
`NoAction` and `ClientNoAction` change nothing in the tracker. At the save, a tracked, non-deleted dependent of a
**required** relationship that is severed, or whose principal is `Deleted`, under `ClientSetNull`, `Restrict` or
`NoAction`, throws `InvalidOperationException` before any I/O, naming the two entity types and the navigation or
foreign key, and leaves every entry as it was (EF Core's "association has been severed"). `ClientNoAction`, and an
**optional** relationship under `Restrict` or `NoAction`, never fail in the client: the rows are sent as tracked and the
server's constraint decides (a violation is a `DbUpdateException`, §3.11). No message names a key value unless
sensitive data logging is on.

### 3.5 Saving

**Order** (decision 11). The save's commands form a graph per row: a principal's insert precedes its dependents'
inserts and any update that points a dependent at it; a dependent's delete, or the update that moves or nulls its
foreign key, precedes its principal's delete; a join row follows both sides' inserts and precedes either side's delete;
and a command that releases a value of a unique index (a delete, or an update that changes the indexed columns) precedes
a command that takes that value, when both values are known before the save (critic M1; a value still to be generated
adds no edge). A stable topological sort, keyed by today's order (kind, then tracking order), orders them, so unrelated
rows keep today's order.

**Cycles.** A cycle with an optional foreign key on it is broken there, as EF Core breaks it: that dependent is inserted
with the foreign key `NULL`, and one extra update, ordered after its principal's insert, sets it (critic M2). A cycle of
required foreign keys only throws `InvalidOperationException` before any I/O, naming the entity types and navigations on
it; a self-referencing tree is not a cycle when its rows are not.

**Values generated in the same save.** A parameter of a dependent's insert or update may be the principal's key that
the principal's `RETURNING` will produce; the command builder records it as a reference to that command's read-back
column instead of a value. Generated values still reach entities only after the commit (context saving decision 8):
references resolve against the staged read-backs, and the foreign keys of dependents, CLR and shadow, are applied with
the generated keys after the commit.

**Round trip per level** (the provider-neutral path, decision 5). A command that refers to a read-back goes into a later
batch than the command it refers to; before a batch is sent its references are resolved. A save whose graph needs no
generated value is one batch, as today.

**PostgreSQL: one statement per chain** (decision 5, the PostgreSQL default). A chain is a maximal set of inserts and
foreign-key updates connected by read-back references; the dialect writes it as one statement of data-modifying CTEs
whose result is **one row** (critic B1): one column per read-back value of each insert member, in member order, read by
the member's own codec, and one `count(*)` column per update member. An insert member always writes one row or fails;
an update member whose count is 0 fails the save with `DbUpdateConcurrencyException` naming its entry, as a lone
statement's row count does today. Columns are never unified across members, so members may read back different numbers
and types of values, or none:

```sql
WITH "c0" AS (INSERT INTO "Customer" ("Name") VALUES ($1) RETURNING "Id"),
     "c1" AS (INSERT INTO "Order" ("Id", "CustomerId") SELECT $2, "Id" FROM "c0" RETURNING "PlacedOn"),
     "c2" AS (UPDATE "Order" SET "CustomerId" = (SELECT "Id" FROM "c0") WHERE "Id" = $3 RETURNING 1)
SELECT (SELECT "Id" FROM "c0"), (SELECT "PlacedOn" FROM "c1"), (SELECT count(*) FROM "c2")
```

A server error inside a chain names the chain's entries (critic N1: narrowing them by the constraint's table is listed,
not built). A chain sits in the batch at its first member's place, with the save's other statements around it in
topological order. It is cut where a statement outside it must come between two members, at 1,000 members (the batch's
statement cap), at 1,600 result columns (under PostgreSQL's 1,664), and where it would pass 65,535 parameters or the
batch's 8 MiB estimate; a cut falls back to a round trip. A chain's text depends on the graph, so it is not kept in the
statement cache, and it is sent unprepared, so it takes no slot of the driver's prepared-statement cache.

Evidence (2026-12-06, postgres-14.25 and postgres-18.7 containers, each run rolled back): a customer inserted with two
orders chained from its `RETURNING`, an update re-pointing an existing order at it, and a three-level self-referencing
chain ran; a member naming a missing principal failed with SQLSTATE 23503. The one-row form above, with an `int`
identity principal, `uuid`-keyed dependents reading back a generated `timestamptz`, an update that matched one row and
one that matched none, returned `2, t, t, 1, 0`. Foreign-key checks run at the end of the statement, so a member may
refer to a row an earlier member inserted.

**The switch** (critic M7). `PostgresContextOptionsBuilder.UseChainedSaves(bool enabled = true)`, on by default, turns
chaining off for an application that meets a server, proxy or trigger that handles data-modifying CTEs differently. The
behaviour suite runs its saving tests both ways through it (§3.13). It is a Darkraise-only row of the porting guide.

### 3.6 Queries: navigations and joins

**SQL tree** (`Darkraise.Data.Sql`). `SqlJoinSource(Left, Right, Kind, On)` with `Kind` `Inner`, `Left` or `Cross`
nests sources; each table, derived table and join keeps a unique alias (`t0`, `t1`, … per select). `SqlRowNumber`
(`ROW_NUMBER() OVER (PARTITION BY … ORDER BY …)`) is the one window function. The save path's statement forms gain the
chained `WITH` statement (§3.5). `NullSemantics` rewrites an `ON` condition as a `WHERE` (`Filter`), and a column read
through a `LEFT JOIN` is `MayBeNull`.

**Navigation access.** `o.Customer.Name` in `Where`, `OrderBy`, `Select` or a join key adds a join to the principal's
table, once per navigation path per select: `INNER JOIN` when the relationship is required and the navigation is on the
dependent, `LEFT JOIN` otherwise. Reading through a missing optional principal yields `NULL` (C# would throw), and
`o.Customer == null`/`!= null` compares the foreign key (dependent side) or the joined key (principal side). A shadow
property is read by `EF.Property<T>(o, "CustomerId")`, which also accepts a CLR property name. Its name argument must be
a constant and is structure: part of the query's shape (`ShapeKey`), never a value slot, so two queries naming different
properties never share a text (critic H1); a name that is not a constant throws `NotSupportedException` before any I/O.

**LINQ joins** (decision 12):

| LINQ | SQL |
|---|---|
| `Join(inner, outerKey, innerKey, result)`, keys a member or an anonymous composite | `INNER JOIN … ON` one `=` per key member |
| `GroupJoin(…)` then `SelectMany(g => g.DefaultIfEmpty(), …)` | `LEFT JOIN` |
| `SelectMany(c => c.Orders)` (also through a skip navigation) | `INNER JOIN` (two for a skip navigation) |
| the same with `.DefaultIfEmpty()` | `LEFT JOIN` |
| `SelectMany(c => set.Where(o => <correlated>))`, optionally `.DefaultIfEmpty()` | `INNER`/`LEFT JOIN … ON <predicate>` |
| `SelectMany(c => set)` uncorrelated | `CROSS JOIN` |

An inner sequence composed with operators other than `Where` becomes a derived table (epic 13's wrapping). Two-parameter
result selectors build a composite element, and the operators after a join (`Where`, `OrderBy`, `Select`, `Skip`,
`Take`, `Distinct`, terminals) work over it. Entities in a joined row are shaped and tracked one by one.

**Refused before any I/O** with `NotSupportedException` (the existing message form): `GroupJoin` not followed by that
`SelectMany`; a collection navigation in a predicate or projection, with "collection navigations in queries arrive
with epic 17."; a `SelectMany` inner that orders, skips or takes; comparing an entity with anything but `null`.

### 3.7 Include

**Single query** (decision 13). An include tree (merged from every `Include`/`ThenInclude` of the query; a path named
twice is one node) attaches to the entity element and survives `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take`, `Distinct`,
`AsNoTracking`, `AsSplitQuery` and the entity terminals. A reference include is the navigation-access join with the
target's columns added to the projection; a collection include is a `LEFT JOIN` to the dependents (through the join
table for a skip navigation, as a nested `INNER JOIN` inside the `LEFT JOIN`). The `ORDER BY` is the query's orderings,
then the root key, then each collection level's key. A root that pages or is distinct is wrapped as a derived table
before the joins, so the page holds the same roots as without the include. When one level holds two or more collection
includes and no split behaviour is set, the context log writes one Warning per query shape naming the navigations and
`AsSplitQuery` (EF Core's `MultipleCollectionIncludeWarning`), because the rows multiply (critic M4).

**Shaping.** Rows of one root are consecutive; a root is complete when the next row's root key differs or the rows end,
so `ToListAsync` and `AsAsyncEnumerable` both stream. An absent optional principal or an empty collection is a row whose
key columns are `NULL`. Tracking: every entity is identity-resolved and tracked, fix-up fills the navigations, and each
loaded navigation's `IsLoaded` is set. `AsNoTracking`: the shaper builds the graph itself; a collection holds each key
once; a reference included from many rows is a new object per row (EF Core's no-tracking behaviour).

**Filtered include** (decision 2): the include lambda's collection may be followed by `Where`, `OrderBy`/`ThenBy`(`…
Descending`), `Skip` and `Take`, in that order. `Where` goes into a derived table of the dependents; `Skip`/`Take` number
the derived table's rows with `ROW_NUMBER() OVER (PARTITION BY <foreign key> ORDER BY <include orderings, key>)`
(decision 14) and keep `rn > skip AND rn <= skip + take`, each a parameter. The same navigation included with two
different filters throws `NotSupportedException`. Under tracking, a collection also holds dependents tracked before the
query that the filter would exclude (EF Core's documented behaviour); the README says so.

**Include and the result** (decision 16): a `Select` that drops an included entity throws `NotSupportedException`
("Include applies to the entity the query returns; …"); `CountAsync`, `LongCountAsync`, `AnyAsync`, `AllAsync`,
`SumAsync`, `AverageAsync`, `MinAsync` and `MaxAsync` ignore includes. Include is accepted on any entity element,
including one reached by `SelectMany`; an include lambda that is not a chain of navigations from that entity (a
filtered collection at its end excepted), or an Include on a query whose element is not an entity (a join's composite
result), throws `NotSupportedException`.

**Cache.** The include tree, the splitting flag and each `EF.Property` name are part of the query's shape (`ShapeKey`);
navigation members and those names are structure, not value slots; a filtered include's values are slots like any other.

### 3.8 Split queries

`AsSplitQuery()`, or `UseQuerySplittingBehavior(SplitQuery)` unless `AsSingleQuery()` overrides it, runs one statement
for the root with its reference includes (ordered by the query's orderings, then the root key), then one per collection
include in tree order: the root query's source, predicate, ordering and page (as a derived table when paged) joined to
the collection and its reference includes, ordered by the root key and the parent levels' keys. Decision 15: each
statement's rows are read to the end before the next is sent; the shaper assembles the graph once every statement ran.
The operation is retried as a whole under a retrying strategy, as a buffered terminal operator is (epic 13 decision
12). Outside a transaction, rows may change between the statements; the README says so, as EF Core's documentation
does. A collection row whose parent is not among the loaded roots (or parent rows) is discarded and not tracked, as in
EF Core, and the context log writes one Debug line with the count (critic M3). A query with no collection include is one statement whichever behaviour is set.

### 3.9 Explicit loading

`Reference(…).LoadAsync()` queries the principal by the entry's foreign key (nothing when it is `null`), or, on the
principal side of a one-to-one, the dependent by the entry's key; `Collection(…).LoadAsync()` queries the dependents
(through the join table for a skip navigation). Results are tracked and fixed up, and `IsLoaded` is set. `Query()`
returns that query uncomposed and unexecuted. On a `Detached` entry both throw `InvalidOperationException`; on an
`Added` entry `LoadAsync` sends nothing and sets `IsLoaded`. They run under the context's concurrency detector, retries
and log as any query.

### 3.10 Schema creation

`EnsureCreatedAsync` runs, in one transaction as today: `CREATE SCHEMA IF NOT EXISTS` per schema, `CREATE TABLE` per
table (join tables and shadow columns included), `CREATE [UNIQUE] INDEX` per index (foreign-key indexes included), then
`ALTER TABLE <dependent> ADD CONSTRAINT <name> FOREIGN KEY (<columns>) REFERENCES <principal> (<key columns>)` with
`ON DELETE CASCADE` for `Cascade`, `ON DELETE SET NULL` for `SetNull`, `ON DELETE RESTRICT` for `Restrict`, and no
clause (`NO ACTION`) for the other four. The existence check covers join tables. `EnsureDeletedAsync` is unchanged
(decision 20). A database created before a model gained relationships keeps its tables, and `EnsureCreatedAsync` returns
`false` without adding the new columns or constraints; the README says to drop and recreate until migrations (D7)
arrive (critic N2). The DDL operations stay in `Darkraise.Data.Sql` and the model-to-operation step in `Darkraise.Data`
(README §Layers).

### 3.11 Errors

| Situation | Exception | When |
|---|---|---|
| A relationship the model cannot build | `InvalidOperationException` listing every failure | first use of the context type |
| A cycle of required foreign keys among the save's rows; a severed required relationship (§3.4) | `InvalidOperationException` | the save, before I/O |
| A foreign-key violation on the server (23503) | `DbUpdateException` with the statement's entries | the save |
| A chain member with no row | `DbUpdateConcurrencyException` | the save |
| An untranslatable join or navigation form, a filtered include named twice, an Include a `Select` drops | `NotSupportedException` | before I/O |
| `EF.Property` outside a query; loading a detached entry; a null get-only collection; a read-only collection | `InvalidOperationException` | the call |

A failed save leaves every entity and entry as before it, navigations and collections included (context saving decision
8): fix-up after a save runs only once the save has committed.

### 3.12 Documentation

- `src/Darkraise/Data/README.md`: a `## Relationships` section (conventions, fluent API, shadow properties, delete
  behaviours, fix-up, saving order and the two key-flow paths), and in `## Queries` the navigation, join, Include, split
  query and explicit loading text, each new entry point with a sample held by a test between `// README:<name>` and
  `// README:end` (gate 8): `relationships`, `include`, `explicit-loading`.
- `src/Darkraise/Data/PORTING.md`: every inventory row for a member this epic offers moves from `unsupported` to
  `supported` or `different`, and the differences are rows: decision 6 (navigation types are named), decision 16
  (Include dropped by `Select`), decision 15 (split queries buffer), decision 21 (string Include), reading through a
  missing optional principal yields `NULL` in a projection (as EF Core) where LINQ to Objects throws, entity equality,
  and the out-of-scope members of §2 with their reasons. The porting guard tests hold it to the inventory as today.
- `CLAUDE.md`: the data module's Architecture entry names the relationship, Include and explicit loading types.

### 3.13 Testing

- **Model** (`tests/Darkraise.Tests/Data`): each convention step, each fluent and annotation form, precedence, each
  model failure, accessor creation of every collection type, shadow property declaration.
- **Golden SQL and DDL**: navigation joins, each row of §3.6's table, single and split include, filtered include,
  skip navigations, the chained save statement and its cut points, the round-trip batches, the `ALTER TABLE` lines.
  The existing golden tests of epics 12 to 14 stay byte-identical (no model of theirs has a navigation).
- **Tracking** (no server): graph walks, fix-up in every load order, change detection of each navigation change,
  delete behaviours, orphans, save ordering and cycles, the failed-save rollback of navigations.
- **Behaviour suite** (`tests/Darkraise.Data.Testing`, run by `BehaviourSuiteTests` against postgres-14 and
  postgres-18 and by the NativeAOT data test app, whose counts `Data runs agree` compares): graph insert with identity
  and with `Guid` keys, fix-up, cascade on the server and in the tracker, orphans, severed-relationship failures,
  shadow keys, many-to-many (implicit and explicit), navigation joins, every join form against LINQ to Objects over the
  same rows, single, split and filtered include, explicit loading, foreign-key violations.
- **Both key-flow paths**: the behaviour suite runs its save tests a second time with `UseChainedSaves(false)` (§3.5),
  so the JIT run and the NativeAOT app both cover the round-trip path; the chained tests include mixed key types (an
  `int` principal with `Guid` dependents, `int` with `bigint`, a generated timestamp) and a chain holding an update.
- **NativeAOT**: the data test app's publish stays warning-free with the relationship behaviour tests in it, which
  exercises the two-level visitor (§5) natively in CI on linux-x64 and in the Windows dispatch.
- **Guards**: G1 to G8 unchanged, with no new entry in the G2, G3 or G4 allow lists; the layer table unchanged.

### 3.14 Gates

Gates 1, 2 and 3 always; 4 and 5 (programme paths); 6 only if the change touches a corpus path (a `ci.yml` edit does);
8 (new public types: §3.12's README sections); 9 (data review: no connection opened, no log call carries a value, every
join, filter and paging value a parameter, nothing adapted from EF Core's source unless its origin header is added).
Gate 7 does not apply: no parser of external bytes changes.

## 4. Acceptance

A1. [test, high] With `Customer { Id; ICollection<Order> Orders }` and `Order { Id; CustomerId; Customer }` named by sets, the model holds one required one-to-many relationship with foreign key `Order.CustomerId` and delete behaviour `Cascade`, and `EnsureCreatedAsync` writes `CREATE INDEX "IX_Order_CustomerId"` and `ALTER TABLE "Order" ADD CONSTRAINT "FK_Order_Customer_CustomerId" FOREIGN KEY ("CustomerId") REFERENCES "Customer" ("Id") ON DELETE CASCADE` after both tables (golden DDL).
A2. [test, high] Each foreign-key name form of §3.2 step 3 is found; with none present a nullable shadow property `CustomerId` is declared and the relationship is optional with `ClientSetNull`; `[ForeignKey]`, `[InverseProperty]`, `[Required]` and each fluent form of §3.1 produce the relationship §3.2 states, fluent over annotation over convention.
A3. [test, neg, high] Each model failure of §3.2 (the shared-table failure of two many-to-many relationships between one pair included) fails the first use with one `InvalidOperationException` line holding its Fix, no key or row value in the text, and no partial model cached.
A4. [test, high] One-to-one: `Customer.Profile`/`Profile.CustomerId` builds a unique foreign key and a unique index; with no foreign-key property on either side the build fails naming `HasForeignKey<TDependent>`.
A5. [test, high] `Add(customer)` whose `Orders` holds two new orders, each with two new lines, tracks seven `Added` entries; `SaveChangesAsync` inserts them all against postgres-14 and postgres-18; afterwards every order's `CustomerId` equals the customer's generated `Id` and every line's foreign key its order's; with the PostgreSQL default the save is one round trip, and with chaining off it is three batches.
A6. [test, high] Tracking queries of orders and of customers, in either order, leave `customer.Orders` holding exactly the tracked orders of that customer and each `order.Customer` the tracked customer; an `AsNoTracking` query connects nothing to tracked entities.
A7. [test, high] Setting `order.Customer` to another tracked customer, setting `order.CustomerId`, adding a new order to `customer.Orders`, and removing one (optional relationship) are each reflected in the foreign keys, navigations, collections and states that change detection reports and in the rows the save writes.
A8. [test, high] `Remove(customer)` with tracked orders of a required `Cascade` relationship marks them `Deleted` at once; the save deletes the orders before the customer; orders that were not tracked are deleted by the server's `ON DELETE CASCADE`.
A9. [test, high] `Remove(principal)` of an optional `ClientSetNull` relationship sets each tracked dependent's foreign key and navigation to `null` (`Modified`); the save updates them before deleting the principal.
A10. [test, neg, high] Removing an order from `customer.Orders` of a required `ClientSetNull` (or `Restrict`) relationship makes the next save throw `InvalidOperationException` naming `Order` and `Customer` before any statement is sent, with every entry and navigation unchanged; under `Cascade` the same removal deletes the order.
A11. [test, neg, high] Two new entities that require each other fail the save with `InvalidOperationException` naming both types before any I/O; two new entities in a cycle through an optional foreign key save, the optional key set by a later update; a new three-level self-referencing tree saves parent before child in one save; moving a one-to-one dependent to a new principal and adding a new dependent for the old principal in one save does not violate the unique foreign-key index, in either tracking order.
A12. [test, high] A shadow foreign key round-trips: insert, tracking query, `Include`, `Where(o => EF.Property<int?>(o, "CustomerId") == id)` translated to the column, and `Entry(o).Property("CustomerId")` reading and setting it; calling `EF.Property` outside a query throws `InvalidOperationException`; two queries differing only in the `EF.Property` name produce different SQL, and a non-constant name throws `NotSupportedException`.
A13. [test, high] `Post.Tags`/`Tag.Posts` creates table `PostTag` with columns `PostsId` and `TagsId`, a composite key, two cascading foreign keys and `IX_PostTag_TagsId`; adding and removing tags inserts and deletes join rows; deleting a post deletes its join rows on the server; `UsingEntity("PostTags")` renames the table; `UsingEntity<PostTag>()` with a payload column saves and loads; a model with two implicit many-to-many relationships builds, and a save failure on a join row names the join entity, not its CLR class.
A14. [test, high] `Where(o => o.Customer.Name == name)` joins with `INNER JOIN` for a required relationship and `LEFT JOIN` for an optional one (golden SQL), and a projection of `o.Customer.Name` yields `null` for an order with no customer.
A15. [test, high] Each form of §3.6's table gives its golden SQL and, against postgres-14 and postgres-18, the rows LINQ to Objects gives over the same data, NULL join keys included.
A16. [test, neg, high] A `GroupJoin` without the `SelectMany`, `c.Orders.Any()`, `c.Orders.Count()`, `Select(c => c.Orders)`, a `SelectMany` inner with `Take`, a navigation included with two filters, an Include a later `Select` drops, `Include(o => o.Total)`, an Include on a `Join`'s composite result, and `o.Customer == customer` each throw `NotSupportedException` before a connection is rented; the collection-navigation message names epic 17.
A17. [test, high] `Include(c => c.Orders).ThenInclude(o => o.Lines).Include(c => c.Profile)` sends one statement whose rows are ordered by the customer key, then the order key, then the line key; each customer's `Orders` holds exactly its rows once, `IsLoaded` is true; with `OrderBy(…).Skip(2).Take(3)` the customers are the same three as without the include.
A18. [test, high] The same include under tracking yields one object per key across the whole result; under `AsNoTracking` the context tracks nothing afterwards and each collection holds each key once.
A19. [test, high] `Include(c => c.Orders.Where(o => o.Total > t).OrderBy(o => o.PlacedOn).Skip(1).Take(2))` loads exactly the orders LINQ to Objects selects per customer, and `t`, `1` and `2` are parameters in a `ROW_NUMBER()` statement (golden SQL).
A20. [test, high] `AsSplitQuery()` with two collection includes sends three statements and returns the graph the single query returns; `UseQuerySplittingBehavior(SplitQuery)` makes it the default and `AsSingleQuery()` overrides it; `AsAsyncEnumerable` over it yields the same entities.
A21. [test, high] `Entry(order).Reference(o => o.Customer).LoadAsync()`, `Entry(customer).Collection(c => c.Orders).LoadAsync()` and the skip-navigation form load, track, fix up and set `IsLoaded`; `Query()` composes with `Where` and runs; a detached entry throws `InvalidOperationException`; an added entry sends nothing.
A22. [test, high] The PostgreSQL save of a customer with two orders writes §3.5's one-row `WITH` statement (golden SQL), and a chain mixing an `int` identity principal, `Guid`-keyed dependents with a generated timestamp, and an update saves against postgres-14 and postgres-18; a chain member that is an update matching no row throws `DbUpdateConcurrencyException` naming that entry; a member that violates a foreign key throws `DbUpdateException` whose `Entries` are the chain's; after either failure every entity, entry, navigation and collection is as before the save.
A23. [test, high] With `UseChainedSaves(false)`, the save behaviour tests pass against postgres-14 and postgres-18, under the JIT and in the NativeAOT app.
A24. [test, neg, high] No generated statement of this epic (joins, includes, filtered includes, explicit loading, chained saves) carries a value of the application in its text: every value is a parameter and the only literals are the module's (gate 9's machine check extended to the new forms).
A25. [test, high] The NativeAOT data test app, published with zero warnings, runs every relationship behaviour test with the same totals as the JIT suite (`Data runs agree`) on linux-x64; no entry is added to the G2, G3 or G4 allow lists.
A26. [test, neg, high] For models without navigations, the golden SQL, save statements and DDL of epics 12 to 14 are byte-identical, and a save of unrelated rows keeps the order deletes, updates, inserts.
A27. [test, high] A `null` navigation declared `ICollection<T>` is filled with a `HashSet<T>` using reference equality, one declared `List<T>` with a `List<T>`, a get-only initialised collection is filled in place, and a read-only collection object throws `InvalidOperationException` naming the navigation at the first add.
A28. [test, high] The README samples `relationships`, `include` and `explicit-loading` equal their test bodies; every new public type carries `[Experimental("DRDATA001")]`; the porting guard tests pass with the rows of §3.12.
A29. [test, medium] `query.Include(c => c.Orders).CountAsync()` (and the other scalar terminals) ignores the include and counts as without it. Q: should an Include before a terminal that returns no entity be ignored, as EF Core does (decision 16), or refused like an Include a `Select` drops?
A30. [test, medium] `Include(c => c.Orders).Select(c => new { c.Name })` throws `NotSupportedException` before any I/O. Q: should an Include whose entity a `Select` drops be refused (decision 16), where EF Core ignores it?

## 5. Riskiest assumption

Typed navigation accessors over two application types can be built under NativeAOT with no `MakeGenericType`, no
reflection invoke per row and no warning, by having one entity type's generic visitor visit the related entity type's
`RuntimeEntityType<TRelated>` (decision 17). If it failed, every navigation read or written per row would need
`MethodInvoker` on the G3 allow list, against R2's no-reflection-per-row rule.

Evidence: a throwaway probe (2026-12-06, `/var/tmp/claude/claude-0/s/742784323321/scratchpad/navprobe`, not kept)
with `Customer.Orders` (`ICollection<Order>`), `Order.Customer` and `Order.Tags` (`List<Tag>`), types registered only
through an annotated generic call, built `ReferenceNavigation<TEntity, TRelated>` and
`CollectionNavigation<TEntity, TRelated, TCollection>` through the two-level visitor from `PropertyInfo`s found at run
time. `dotnet publish -c Release -r linux-x64` with `PublishAot`, `IsAotCompatible` and `TreatWarningsAsErrors`
succeeded with no warning, and the native binary set the reference, created a `HashSet` (reference equality) for the
`ICollection` and a `List` for the `List<T>`, and added to both. The plan's first task repeats the probe inside the
module and the data test app, so a difference between the probe and the real accessors fails before the rest is built.

## Critic findings

Architecture critic, 2026-12-06 (`.dforge/critic-2026-12-06-data-relationships-design-report.md`): 1 Blocker, 2 High,
10 Medium, 2 Nit.

- [Blocker] B1, the chained statement's `UNION ALL` result breaks when members read back different columns or types —
  fixed: the result is one row, one column per read-back value and one count per update member (§3.5), probed on
  postgres-14 and postgres-18 with mixed `int`, `uuid` and `timestamptz` members; A22 and §3.13 test mixed types.
- [High] H1, `EF.Property`'s name would be a value slot and share cached SQL across names — fixed: the name is a
  constant and part of the shape (§3.6, §3.7, A12).
- [High] H2, implicit join types share one CLR class while the model and messages key on it — fixed: entity types gain
  `Name`, used by model order, messages and the dump; the CLR lookup holds application types only (§3.2, A13).
- [Medium] M1, no unique-index edge in save ordering — fixed (§3.5, A11).
- [Medium] M2, every cycle throws where EF Core breaks one at an optional key — fixed: broken there (§3.5, decision 11,
  A11).
- [Medium] M3, split-query child rows without a loaded parent were undefined — fixed: discarded, not tracked, one Debug
  line (§3.8).
- [Medium] M4, no warning for multiplied rows of sibling collection includes — fixed: one Warning per shape (§3.7).
- [Medium] M5, shadow properties against the one-binder-per-property invariant — fixed: shadow properties are in
  `Properties` with binders over the entry's array (§3.2).
- [Medium] M6, chain size and caching — fixed in part: chains are cut at 1,000 members and 1,600 result columns and
  are sent unprepared and uncached (§3.5); multi-row sibling inserts and a chained-against-round-trip benchmark row are
  candidate rows for D8 (the register gets them at the plan).
- [Medium] M7, no production way back from chaining — fixed: public `UseChainedSaves(bool)` (§3.1, §3.5), which also
  replaces the internal test switch.
- [Medium] M8, join-table name collisions — fixed: a model failure with Fix `UsingEntity("Name")` (§3.2, A3).
- [Medium] M9, foreign keys to or from a view-mapped type — fixed: no constraint and no index, as EF Core (§3.2).
- [Medium] M10, conventions invisible when debugging — fixed: `ToDebugString` prints relationships and the step that
  chose them (§3.2).
- [Nit] N1, a chain's server error names all its entries — listed, not built (§3.5).
- [Nit] N2, `EnsureCreatedAsync` on a database from before the relationships — fixed: the README says so (§3.10).
