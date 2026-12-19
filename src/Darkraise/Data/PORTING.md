# Porting an EF Core app to Darkraise.Data

This guide moves an app written for EF Core 10 on Npgsql's provider to `Darkraise.Data`, the data module in the core
library (`README.md` beside this file). Part 1 lists the steps, part 2 the behaviour that differs, part 3 maps every
member of the everyday EF Core types, and part 4 lists what only Darkraise has. `samples/Darkraise.Data.Sample` is a
complete app written this way. The tables are held to `tools/data/efcore-inventory.txt`, which
`tools/data/efcore-inventory` writes from EF Core 10.0.15 and Npgsql's provider 10.0.4, by the tests in
`tests/Darkraise.Tests/Data/Porting`.

## Moving an app

**Packages.** Remove the `Microsoft.EntityFrameworkCore*` and `Npgsql.EntityFrameworkCore.PostgreSQL` references and
keep the one to `Darkraise`. Every public type of the module carries `[Experimental("DRDATA001")]`, so add `DRDATA001`
to the project's `NoWarn`.

**Namespaces.** `Microsoft.EntityFrameworkCore` becomes `Darkraise.Data`, which also holds the types EF Core keeps in
`.Infrastructure` and `.Storage` (`DatabaseFacade`, `IDbContextTransaction`, `IExecutionStrategy`);
`Microsoft.EntityFrameworkCore.ChangeTracking` becomes `Darkraise.Data.ChangeTracking`, which also holds `EntityState`;
`Microsoft.EntityFrameworkCore.Metadata.Builders` becomes `Darkraise.Data.Metadata.Builders`, and
`Microsoft.EntityFrameworkCore.Query` becomes `Darkraise.Data.Query` (`UpdateSettersBuilder<TSource>`). The PostgreSQL
driver is `Darkraise.Data.Drivers.Postgres`, its exceptions are in `Darkraise.Data.Drivers`.

**The provider.** `UseNpgsql(connectionString, npgsql => …)` becomes `UsePostgres(connectionString, postgres => …)`
on `DbContextOptionsBuilder<TContext>` ([`NpgsqlDbContextOptionsBuilderExtensions`](#microsoftentityframeworkcorenpgsqldbcontextoptionsbuilderextensions)).
The connection string takes Npgsql 10's keywords and aliases; one the driver does not support (`Multiplexing`,
`Load Balance Hosts`, a host list, a Unix-domain socket path) throws `ArgumentException` naming it, and a libpq URI
(`postgresql://app:…@db:5432/shop?sslmode=verify-full`) is accepted too. `UsePostgres(connectionString)` shares one
pooled source per exact string for the life of the process; an app whose strings vary (a database per tenant) builds
its own `PostgresSource` and passes it to `UsePostgres(source)`. `UseAdminDatabase` becomes `ManageDatabase`, and
`EnableRetryOnFailure` moves from the provider's builder to `DbContextOptionsBuilder<TContext>`
([`NpgsqlDbContextOptionsBuilder`](#npgsqlentityframeworkcorepostgresqlinfrastructurenpgsqldbcontextoptionsbuilder)).

**OnConfiguring.** A context cannot configure itself: `OnConfiguring` is not offered, because a context with no
`DbContextOptions<TContext>` could not discover its sets. Build the options once and pass them to the constructor
([`DbContext`](#microsoftentityframeworkcoredbcontext)). Before:

```csharp
public sealed class Shop : DbContext
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql("Host=db;Database=shop;Username=app;Password=…");
}

await using var db = new Shop();
```

After:

```csharp
public sealed class Shop(DbContextOptions<Shop> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

DbContextOptions<Shop> options = new DbContextOptionsBuilder<Shop>()
    .UsePostgres("Host=db;Database=shop;Username=app;Password=…")
    .Options;
await using var db = new Shop(options);
```

**Dependency injection.** `services.AddDbContext<Shop>(o => o.UseNpgsql(…))` on `IServiceCollection` becomes
`registry.AddDbContext<Shop>(o => o.UsePostgres(…))` on the framework's `IServiceRegistry` (`ServiceContainer`)
([`EntityFrameworkServiceCollectionExtensions`](#microsoftextensionsdependencyinjectionentityframeworkservicecollectionextensions)). The context is scoped by
default. A scope has no `CreateAsyncScope`: resolve the context from `scope.Resolver`, and dispose it with
`await context.DisposeAsync()` before the scope's `Dispose()`, as the sample does.

**Asynchronous calls.** Every call that reaches the database is asynchronous: `SaveChanges` becomes
`SaveChangesAsync`, `Find` becomes `FindAsync`, `ToList` becomes `ToListAsync`, `BeginTransaction` becomes
`BeginTransactionAsync`. Enumerating a query synchronously throws `NotSupportedException`.

**Migrations.** There are no migrations until stage D7. `Database.EnsureCreatedAsync` creates the model's tables
(and, with `ManageDatabase`, the database) for tests, samples and tools; a schema that changes is changed with
`ExecuteSqlRawAsync` ([`RelationalDatabaseFacadeExtensions`](#microsoftentityframeworkcorerelationaldatabasefacadeextensions)).

**NativeAOT.** The module publishes with NativeAOT. Projections into a record or a type built by a constructor
(`Select(b => new Listing(b.Title, b.Year))`) publish with no warning; an anonymous type or an object initializer in a
projection raises the trim warning IL2026 in the code that writes it, and so do the anonymous-type forms of `HasKey`
and `HasIndex`, whose names form (`HasKey(nameof(Order.CustomerId), nameof(Order.Number))`) raises none.
`[MaxLength]` raises IL2026 at the attribute, because the BCL marks its constructor `[RequiresUnreferencedCode]`; the
fluent `HasMaxLength` is the zero-warning form, and the one the sample uses.

**Model extensions outside the tables.** Npgsql's model extensions (`NpgsqlModelBuilderExtensions` and its property,
entity type and index siblings) and `RelationalModelBuilderExtensions` have no counterpart but `UseCollation`
(`ModelBuilder.UseCollation`, `PropertyBuilder<TProperty>.UseCollation`). What replaces each the
base can: a key of `short`, `int`, `long` or `Guid` is generated on add by convention, so `UseIdentityByDefaultColumn`
and `UseIdentityByDefaultColumns` need no call; a PostgreSQL enum (`HasPostgresEnum`) becomes an enum stored as its
integer or, with `HasConversion<string>()`, as text; `HasDefaultSchema` becomes the schema argument of
`ToTable(name, schema)` on each entity type; extensions
(`HasPostgresExtension`), sequences (`HasSequence`), index methods and included columns (`HasMethod`,
`IncludeProperties`) and table storage parameters are created with `ExecuteSqlRawAsync` after `EnsureCreatedAsync`.
Database functions (`HasDbFunction`) have no replacement.

## Behaviour that differs

**Terminal operators.** Only the asynchronous terminal operators of
[`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions) marked supported exist; the others are
unsupported, and their rows name the way around.

**Synchronous execution.** A query enumerated synchronously, or a synchronous terminal operator (`ToList`, `First`,
`Count`), throws `NotSupportedException` ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Every constant is a parameter.** `b.Year > 18` and `b.Year > 21` share one SQL text, so a statement the driver
prepares may get PostgreSQL's generic plan after five executions, which cannot use a partial index whose predicate
names a constant and estimates `LIMIT $n` without its value; `plan_cache_mode = force_custom_plan` on the server or
the role restores plans per value. `EF.Constant` and `EF.Parameter` have no counterpart ([`EF`](#microsoftentityframeworkcoreef)).

**Narrowing conversions.** A cast that narrows a column (`(int)b.Count` over a `long`) is refused rather than
translated ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Text enums.** An enum stored as text with `HasConversion<string>()` orders by its text, and an ordering comparison
on it (`o.Status > OrderStatus.Paid`) is refused ([`PropertyBuilder<TProperty>`](#microsoftentityframeworkcoremetadatabuilderspropertybuildertproperty)).

**Retried streams.** With `EnableRetryOnFailure`, a buffered terminal operator is retried on a transient failure, but
a stream (`AsAsyncEnumerable`) is retried only until it hands out its first row
([`NpgsqlDbContextOptionsBuilder`](#npgsqlentityframeworkcorepostgresqlinfrastructurenpgsqldbcontextoptionsbuilder)).

**Differences from LINQ to Objects.** Arithmetic overflow and division by zero raise the server's error; `Length`
counts characters, not UTF-16 code units; `ToLower` and `ToUpper` follow the database's collation, and `StartsWith`
and `EndsWith` compare ordinally; a null argument to `Contains`, `StartsWith` or `EndsWith` is false; a member on a
NULL receiver is NULL; string ordering and string `MinAsync`/`MaxAsync` follow the collation; `Distinct` drops
earlier orderings; `NaN == NaN` is true; a subexpression with no lambda parameter is evaluated once per execution;
decimal division and decimal `AverageAsync` carry PostgreSQL's numeric scale; `float` and `double` sums depend on row
order; `Min`, `Max` and `Average` of a group or a subquery over no row are NULL; a string `GroupBy` key and `Union`,
`Intersect` and `Except` compare by the collation; a group's `Count()` above `int.MaxValue` raises 22003.
`src/Darkraise/Data/README.md` §Queries lists each in full
([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Holes are values.** A hole in `FromSql`, `SqlQuery` or `ExecuteSqlAsync` is never a `DbParameter`: pass the value.
A `List<T>` hole is refused (pass `.ToArray()`), and so is an argument no hole uses
([`RelationalQueryableExtensions`](#microsoftentityframeworkcorerelationalqueryableextensions)).

**The text's own placeholders.** In `FromSqlRaw`, `SqlQueryRaw` and `ExecuteSqlRawAsync`, a `$n` the text writes
itself is not rewritten ([`RelationalQueryableExtensions`](#microsoftentityframeworkcorerelationalqueryableextensions)).

**Composed raw queries.** Composing an operator on a raw query makes its text a derived table, so a trailing
semicolon then fails, and a text that writes through a function is run again by a retrying strategy, as in EF Core:
run such a text uncomposed or through `ExecuteSqlAsync` ([`RelationalQueryableExtensions`](#microsoftentityframeworkcorerelationalqueryableextensions)).

**One statement per text with holes.** A text with holes is one statement; a script of several runs only without
holes ([`RelationalDatabaseFacadeExtensions`](#microsoftentityframeworkcorerelationaldatabasefacadeextensions)).

**Stored procedures.** On PostgreSQL and MySQL a raw text that begins with `CALL`, and on PostgreSQL one that begins with
`DO`, is not retried once it was sent, where EF Core sends it again after a deadlock and repeats what the procedure or
the block had committed: its failure has `OutcomeUnknown`.
Call a procedure that does not commit by itself in a transaction of yours inside `CreateExecutionStrategy().ExecuteAsync`
to keep the retries. A procedure that fails after its first result set fails `SqlQuery` and `FromSql`.

**Row counts.** `ExecuteSqlAsync` saturates at `int.MaxValue`, and a text that changes no row returns 0, not -1
([`RelationalDatabaseFacadeExtensions`](#microsoftentityframeworkcorerelationaldatabasefacadeextensions)).

**Raw rows.** `SqlQuery<T>` never tracks. Columns match by exact name, and PostgreSQL folds an unquoted alias to lower
case, so write `AS "Value"`. An ad hoc row type needs a parameterless constructor and settable properties, so a
positional record does not work. `[Keyless]` is `HasNoKey()`. An uncomposed read casts nothing, so a column the driver
does not read as its property's type needs a cast in the text (`"Name"::text AS "Name"`)
([`RelationalDatabaseFacadeExtensions`](#microsoftentityframeworkcorerelationaldatabasefacadeextensions)).

**Dropping.** `EnsureDeletedAsync` drops only the model's tables unless `ManageDatabase` is on, never a schema, and
never forces: no `CASCADE`, no `WITH (FORCE)` ([`DatabaseFacade`](#microsoftentityframeworkcoreinfrastructuredatabasefacade)).

**Composite keys and indexes.** The anonymous-type lambda of `HasKey` and `HasIndex` raises IL2026 under NativeAOT;
use the names form ([`EntityTypeBuilder<TEntity>`](#microsoftentityframeworkcoremetadatabuildersentitytypebuildertentity)).

**Attributes not read.** `[StringLength]` is not read
([`StringLengthAttribute`](#systemcomponentmodeldataannotationsstringlengthattribute)).

**Every related type is named.** Every entity type of a relationship must be in the model, through a `DbSet<T>`
property, `ModelBuilder.Entity<T>()`, or the generic `HasOne<T>`, `HasMany<T>` and `UsingEntity<T>`; a navigation to a
class the model does not hold fails the model build instead of adding it, because the module cannot reach a type's
members from a runtime `Type` under NativeAOT ([`EntityTypeBuilder<TEntity>`](#microsoftentityframeworkcoremetadatabuildersentitytypebuildertentity)).

**Delete behaviours.** `DeleteBehavior` is `Darkraise.Data.Metadata.DeleteBehavior`, with EF Core's seven values in
EF Core's order, its defaults, its table for tracked entities and Npgsql's referential actions; `CascadeDeleteTiming`
is always `Immediate` and `DeleteOrphansTiming` always `OnSaveChanges`, and `DeleteBehavior` cannot be set by an
attribute. An orphan waits for the save in the state it had, where EF Core reads it `Modified`; one the application
then removes, or a save deletes before it fails, stays `Deleted` (an `Added` one is detached) when a navigation takes it in again, where EF Core
brings it back ([`ChangeTracker`](#microsoftentityframeworkcorechangetrackingchangetracker)).

**Keys and keyless types.** The principal key is always the primary key: there is no `HasPrincipalKey` and no
alternate key. A keyless entity type takes no navigation, as principal or dependent, where EF Core allows a keyless
dependent; and a shadow property cannot be part of an application type's key ([`EntityTypeBuilder<TEntity>`](#microsoftentityframeworkcoremetadatabuildersentitytypebuildertentity)).
As in EF Core, an untracked entity has no shadow values: `Update` or `Attach` of an entity read with `AsNoTracking`
writes its shadow foreign key as NULL unless its navigation or `Property(...).CurrentValue` supplies the key.
A property the convention's names find (`CustomerId`) whose type does not match the key fails the model build, where
EF Core declares a shadow `CustomerId1` beside it and logs a warning.

**Include and the result.** An `Include` whose entity a later `Select` removes from the result throws
`NotSupportedException`, where EF Core ignores it; an `Include` before an aggregate (`CountAsync`, `AnyAsync`,
`SumAsync`, …) is ignored, as in EF Core. `Include` takes lambdas only: there is no `Include(string)`, since a
navigation path is part of the query's shape. Two filtered `Include` calls on one navigation must be the same filter
with no value in it: an identical filter that holds a constant (`o.Total > 5` twice) is refused, where EF Core accepts
it, since every value is a parameter. `AutoInclude` and `AsNoTrackingWithIdentityResolution` have no
counterpart ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Split queries buffer.** A split query reads each statement's rows to the end before it sends the next, because a
PostgreSQL connection reads one result at a time, so `AsAsyncEnumerable` yields once every statement ran; EF Core
streams split queries on servers that keep several results open. Outside a transaction, as in EF Core, rows may change
between the statements. As in EF Core, the warning about a single query loading several collections is logged only
when no splitting behaviour is configured: `UseQuerySplittingBehavior(SingleQuery)` silences it ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Navigations in queries.** Reading through a missing optional principal (`o.Customer.Name` with no customer) yields
`NULL` in a projection, as in EF Core, where LINQ to Objects throws. Entities compare by key (`o.Customer == o.Backup`,
`o.Customer == customer`, `c.Orders.Contains(order)`), as in EF Core; entities of different types, a keyless entity
type, an in-memory list of entities (`list.Contains(o.Customer)`) and an entity as a `GroupBy`, `OrderBy` or join key
are refused. A collection navigation inside a predicate or a projection (`c.Orders.Any()`, `c.Orders.Count()`) is a
subquery, as in EF Core ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**A final `GroupBy`.** A query whose result is the groups (`GroupBy(o => o.CustomerId).ToListAsync()`) is refused,
where EF Core 10 returns the groups: follow the `GroupBy` with a `Select` of each group's `Key`, aggregates
or elements. `g.Any`, `g.All` and `g.Contains` over a group, a `GroupBy` on an entity, and the `GroupBy` and set
operation overloads taking a comparer are refused too ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Groups and set results.** Groups arrive in no order unless the query orders them, and a set operation's result has
no order unless the query orders it after the operation, as in EF Core, where LINQ to Objects keeps first-occurrence
order ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**`Single` in a subquery.** `Single` and `SingleOrDefault` inside a lambda are written with no `LIMIT`, so a second
row fails the statement with SQLSTATE 21000, raised as the driver's `DatabaseException`, where LINQ to Objects
throws `InvalidOperationException`. `FirstOrDefault` and `SingleOrDefault` of a non-nullable `Guid`, `DateTime` or enum
inside a lambda are refused: select the nullable form (`Select(o => (Guid?)o.Id).FirstOrDefault()`)
([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**After a collection `Select`.** A projection that holds a collection (`Select(c => new { c.Name, Orders =
c.Orders.ToList() })`) is joined in the same statement; `AsSplitQuery` does not split it, where EF Core splits
projected collections too. After it, `Where`, `OrderBy`/`ThenBy`, `Skip`, `Take`, a further `Select` and the scalar
terminals translate; `Distinct`, `GroupBy`, `Join`, `GroupJoin`, `SelectMany`, a set operation and reading the
collection as a sequence (`Where(x => x.Orders.Any())`) are refused: filter on the navigation before the `Select`.
Two collections in one projection log a Warning whatever the splitting behaviour. A collection of DTOs or enums, and
one inside a nested object, are refused ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Ordered `SelectMany` inners.** A `SelectMany` inner that orders without paging
(`c.Orders.OrderBy(o => o.PlacedOn)`) is refused, because the ordering would not order the result: order after the
`SelectMany`. A paged inner (`c.Orders.OrderBy(o => o.PlacedOn).Take(3)`) translates with `ROW_NUMBER()`; one whose
lambdas read the outer row, and a paged set or captured query correlated by a predicate, are refused, since they need
`LATERAL`, which the module does not write ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Tracking inside a subquery.** `AsNoTracking`, `AsSplitQuery` and `AsSingleQuery` inside a subquery or a captured
query apply to the whole query, as in EF Core: a captured query built with `AsNoTracking()` makes the outer query's
entities untracked. A query captured in a variable must be typed `IQueryable<T>` to be spliced, and `FromSql` called
inside a lambda is refused: build it outside and capture it ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Date and time members.** `Year`, `Month`, `Day`, `DayOfYear`, `DayOfWeek`, `Hour`, `Minute`, `Second`, `Date` and
`DateOnly.FromDateTime` translate; a `timestamp with time zone` value is read in UTC whatever the session's time zone,
and a `DateTime` compared with a `Date` result must have the `Kind` of its store type.
`AddDays` and the other date methods, `Millisecond`, `Ticks`, `TimeOfDay` and `TimeSpan` members are refused. A member
over a column is not served by an ordinary index: compare the column with a range ([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions)).

**Chained saves.** On PostgreSQL, a save's inserts and foreign-key updates that need keys the same save generates are
sent as one statement per chain of data-modifying CTEs, where EF Core sends batches whose generated keys reach later
batches; `UseChainedSaves(false)` takes a round trip per dependency level instead
([`NpgsqlDbContextOptionsBuilder`](#npgsqlentityframeworkcorepostgresqlinfrastructurenpgsqldbcontextoptionsbuilder)).

**Bulk statements.** `ExecuteUpdateAsync` takes EF Core 10's `Action<UpdateSettersBuilder<TSource>>`; code written for
EF Core 7 to 9 over `SetPropertyCalls<T>` is rewritten to it. Refused before any I/O: a target picked out of a
projected pair (`Join(…).ExecuteUpdateAsync(s => s.SetProperty(x => x.o.Name, …))`), a property through a navigation,
an element that is not an entity, an entity type mapped to a view, a keyless entity type in a query that is more than
a plain filter, the row version as a target, a call with no `SetProperty`, and the same property set twice. An
`Include` before a bulk statement is ignored. A statement over anything but a plain filter is written through a keyed
subquery and does not re-check its rows against a concurrent commit (README, Bulk updates and deletes)
([`EntityFrameworkQueryableExtensions`](#microsoftentityframeworkcoreentityframeworkqueryableextensions),
[`UpdateSettersBuilder<TSource>`](#microsoftentityframeworkcorequeryupdatesettersbuildertsource)).

**Row versions.** `[Timestamp]` and `IsRowVersion()` take a `uint` property, mapped to PostgreSQL's system column
`xmin` as Npgsql's provider maps it; a `byte[]` (a row version on SQL Server only) fails the model build with a line naming
`uint` and `xmin`, and `uint` is mapped only as a row version. A column name other than `xmin`, a column type, a
default, a length or another value generation on a row version, by a fluent call or by `[Column]`, `[MaxLength]` or
`[DatabaseGenerated]`, fails the model build, and so does `IsConcurrencyToken(false)`, since a row version is always
a token; EF Core applies each of them. A raw SQL root of a row-versioned type selects the
column itself, `SELECT *, xmin FROM …`, because `SELECT *` returns no system column: adding a row version to a type
changes what every `FromSql` over it must select
([`PropertyBuilder<TProperty>`](#microsoftentityframeworkcoremetadatabuilderspropertybuildertproperty),
[`TimestampAttribute`](#systemcomponentmodeldataannotationstimestampattribute)).

**Resolving a conflict.** EF Core's documented resolution ports with two edits: `entry.GetDatabaseValues()` becomes
`await entry.GetDatabaseValuesAsync(…)`, and `entry.Metadata.Name`, which has no counterpart, becomes the entity's
type name (`entry.Entity.GetType().Name`). A `DbUpdateConcurrencyException` names one entry, the first whose statement
matched no row, so keep the `while (!saved)` loop of EF Core's sample: a save with several stale entries conflicts
once per entry
([`EntityEntry`](#microsoftentityframeworkcorechangetrackingentityentry)).

**`PropertyValues`.** `Properties` lists the properties' names (`IReadOnlyList<string>`), not `IProperty` metadata,
because the module has no public metadata type: `foreach (var property in values.Properties) … values[property]`
compiles unchanged, and `property.Name` becomes `property`. `SetValues(object)` takes an instance of the entry's entity
type only; a DTO or an anonymous object throws `ArgumentException`, because reading an arbitrary object's properties
by name needs reflection NativeAOT cannot keep. Copy from a DTO through `SetValues(IDictionary<string, TProperty>)`,
which sets the properties the dictionary names and ignores its other keys. A write of the original value of a
property generated on add or update (the row version) sets its current value too, and the current view skips such a
property whatever it is offered, so `entry.OriginalValues.SetValues(databaseValues)` leaves the entry ready for its
next save
([`PropertyValues`](#microsoftentityframeworkcorechangetrackingpropertyvalues)).

**Savepoints.** The transaction tracks the names of its savepoints: rolling back to or releasing a name it does not
hold throws `InvalidOperationException` before any I/O, where the server's refusal (SQLSTATE 3B001) would abort the
transaction. A name is a quoted identifier of at most 63 UTF-8 bytes on PostgreSQL and 64 characters on MySQL,
names beginning `darkraise_save_` are reserved, and a savepoint created by raw SQL text is not tracked
([`IDbContextTransaction`](#microsoftentityframeworkcorestorageidbcontexttransaction)).

**Out of scope.** Owned and complex types, inheritance mapping, lazy loading, `HasPrincipalKey` and alternate keys,
`AutoInclude` and the string `Include` are not offered; each is a candidate for a later release when an application
needs it. Of the query forms, these are out until a consumer needs one: a final `GroupBy` and `g.Any`, `g.All` and
`g.Contains` (the groups would be built on the client); `DistinctBy`, `UnionBy` and the other `*By` operators, `Last`,
`Reverse`, `ElementAt`, `SkipWhile`, `TakeWhile`, `Zip` and `Aggregate` (no consumer yet); `LATERAL` and the forms that
need it; collections of DTOs or enums, nested collections, and a collection over a set or a `GroupJoin` group (the
shapers build entities and scalars only); window functions beyond `ROW_NUMBER()`; an in-memory list of entities in
`Contains` and an entity as a join key; date methods (`AddDays`), `Millisecond`, `Ticks`, `TimeOfDay` and `TimeSpan`
members. Of bulk statements, concurrency tokens and savepoints, these are out until a consumer needs one: a bulk
statement whose target is picked out of a projected pair, `ExecuteUpdate` of a property through a navigation,
`RETURNING` from a bulk statement, a bulk `INSERT … SELECT` and the synchronous forms (every operation that reaches
the database is asynchronous); `uint` as an ordinary column, a row version of another type on PostgreSQL (the
provider maps it to `xmin`), a version the module increments by itself, and a token on a keyless entity type (it is
never saved); the `PropertyValues` members that need public metadata (`EntityType`, `StructuralType`, the `IProperty`
indexer and `GetValue<TValue>(IProperty)`), its complex-property members, `SetValues` from a DTO or an anonymous
object (reflection NativeAOT cannot keep), the synchronous `Reload` and `GetDatabaseValues`, and
`DbUpdateConcurrencyException`'s public constructors (the module throws it); `Database.AutoSavepointsEnabled` (a save
in a user transaction always takes its own savepoint), savepoints created by raw SQL text (the transaction's
bookkeeping does not see them), `IDbContextTransaction.TransactionId` and the synchronous savepoint methods.

**Get-only properties.** A get-only auto-property fails the model build; give it a `private set;`, or mark it
`[NotMapped]` ([`EntityTypeBuilder<TEntity>`](#microsoftentityframeworkcoremetadatabuildersentitytypebuildertentity)).

### MySQL

`UseMySql` (a connection string or a `MySqlSource`) replaces Pomelo's `UseMySql` and Oracle's `UseMySQL`; MySQL 8.4 and
9.7 are tested. `src/Darkraise/Data/README.md` §MySQL provider holds the store types and a sample.

**Collation.** No `COLLATE` is written unless the model asks for one (`ModelBuilder.UseCollation`,
`PropertyBuilder<TProperty>.UseCollation`), so comparisons, `GroupBy` keys, `Distinct` and ordering follow the
database's default collation: under MySQL's default `utf8mb4_0900_ai_ci`, `p.Name == "bob"` finds `"Bob"`. A foreign
key's string column without a collation takes its principal column's; two different collations on the pair fail
model building (MySQL error 3780).

**Connection collation.** The driver pins the connection to `utf8mb4_0900_ai_ci`, so a comparison with no column
operand (two captured strings, a function of a parameter) is case-insensitive on any database. A `CAST(x AS CHAR)`
compared with a column is written with `COLLATE utf8mb4_0900_bin`, which a `utf8mb4_general_ci` column would otherwise
refuse (error 1267).

**`DateTime` is UTC.** A `DateTime` column is `datetime(6)`, which holds no time zone: a value of `Kind` `Local` or
`Unspecified` is refused before any I/O, and every value read back through the model, raw SQL included, has `Kind`
`Utc`. A `timestamp` column type is refused at model building, since its values pass through the session `time_zone`.

**Raw `TIMESTAMP` reads.** A `TIMESTAMP` column of a table the model does not map, read by raw SQL into a `DateTime`,
carries the session time zone's wall clock with `Kind` `Unspecified`: convert it with the session's zone, or select
`CONVERT_TZ(col, @@session.time_zone, '+00:00')`.

**`DateTimeOffset` and fractional seconds.** A `DateTimeOffset` is stored as its UTC instant in `datetime(6)` and
read back with offset zero; the original offset is lost. Every date and time column keeps microseconds: the seventh
fractional digit of a .NET tick is rounded by the server.

**`TimeSpan` range.** `TimeSpan` and `TimeOnly` map to `time(6)`, which holds -838:59:59 to 838:59:59; PostgreSQL's
`interval` has no such limit, and a value outside it fails the save.

**The row-version counter.** A `uint` row version (`IsRowVersion`, `[Timestamp]`) is an `int unsigned NOT NULL
DEFAULT 0` column the ORM bumps on each update (wrapping from `uint.MaxValue` to 0), not the server's `xmin`: a write
outside the ORM that leaves the column unchanged (raw SQL, another application, the server's own `ON DELETE SET NULL`
or cascade) is not detected by the next save. Bump it in such writes (`SET Version = Version + 1`).

**Identity columns.** An identity is `AUTO_INCREMENT`, allowed only on a primary key's sole integer column and once
per entity; any other identity fails model building naming the property. A database-generated key that is not
`AUTO_INCREMENT` is refused too: nothing could read it back.

**`Guid` keys.** MySQL has no server-generated `uuid` key the provider can read back, so a `Guid` key is generated by
the application (`Guid.NewGuid()`, `ValueGeneratedNever`). It is stored as `char(36)`, or `binary(16)` when the
source's `GuidFormat` is `Binary16`.

**A schema is a database.** `ToTable(name, schema)` names a MySQL database: `EnsureCreatedAsync` creates it when
missing, and `EnsureDeletedAsync` never drops it.

**DDL is not transactional.** MySQL commits each `CREATE TABLE` at once, so a failed `EnsureCreatedAsync` drops the
tables that call created before it rethrows; when the user may not drop them, a Warning names the tables left, and the
next call refuses the partial set with the `DROP TABLE IF EXISTS` text to run.

**`DROP DATABASE` and other sessions.** `EnsureDeletedAsync` with `ManageDatabase()` drops the database while other
pooled connections may still name it as their default: their next statement fails with error 1046 (no database
selected) until they reconnect.

**`REPEATABLE READ` and the stale reload.** MySQL's default isolation level is `REPEATABLE READ`, and the provider does
not change it. Inside a transaction at that level `GetDatabaseValuesAsync` and `ReloadAsync` read the transaction's
snapshot, so the conflict loop (catch `DbUpdateConcurrencyException`, reload, save again) never converges there: roll
the transaction back and repeat it, or begin it at `READ COMMITTED` (`BeginTransactionAsync(IsolationLevel.ReadCommitted)`).
Outside a user transaction the loop works as on PostgreSQL.

**Strict `sql_mode`.** The provider requires `STRICT_TRANS_TABLES` or `STRICT_ALL_TABLES`: without it MySQL truncates
an over-long string, clips an out-of-range `TIME` and stores an invalid date as zero with only a warning. On the
first connection of a source it reads `@@SESSION.sql_mode` and refuses every operation of every context on that source,
naming the missing flag, until the server is fixed; the provider sets nothing. The check cannot see a global
`sql_mode` changed after it ran (a pooled connection's reset re-reads the globals), or a session mode the application
changed on a source with `Connection Reset=false`.

**`varchar(255)` in keys.** An unbounded string or byte array is `longtext` or `longblob`, which MySQL cannot index
without a prefix; one in a key, an index or a foreign key is `varchar(255)` or `varbinary(255)` instead. Set
`HasMaxLength` for a longer key.

**The 3,072-byte key limit.** InnoDB refuses an index whose columns pass 3,072 bytes (error 1071); a `utf8mb4`
character counts 4 bytes, so a key of `varchar(768)` is the longest. The provider does not check it: the server's error
reaches `EnsureCreatedAsync`'s cleanup.

**Long strings and byte arrays.** `HasMaxLength(n)` gives `varchar(n)` up to 16,383 characters and `varbinary(n)` up
to 65,535 bytes; above them the column is `longtext` or `longblob`, whose length the server does not enforce. The
`varchar` columns of one row share MySQL's 65,535-byte row limit (error 1118).

**Sorting `TEXT`.** Ordering and grouping by a `longtext` or `longblob` column compare only the first
`max_sort_length` bytes (1,024 by default), so two values equal in that prefix sort and group as equal.

**`Max Auto Prepare`.** Each connection keeps up to `Max Auto Prepare` (64) prepared statements, and every pooled
connection's statements count against the server's `max_prepared_stmt_count` (16,382 by default): a pool of
`Maximum Pool Size` connections can hold 64 times as many. Lower `Max Auto Prepare`, or raise the server limit, for a
large pool or several applications on one server.

**Bulk setter order.** MySQL's `UPDATE` assigns left to right, and a later setter reads the value an earlier one
wrote. The direct form of `ExecuteUpdateAsync` writes its setters so that every reader of a column comes before the
setter that assigns it; a cycle (a swap `SetProperty(x => x.A, x => x.B).SetProperty(x => x.B, x => x.A)`, a rotation)
is refused with `NotSupportedException` naming the two properties. The keyed form (a source with `OrderBy`, `Take` or
a join) refuses any setter that reads a column another setter assigns, the row version included. Remedies: run a keyed
cross-read as two statements in one transaction, the reader's first, or filter without paging so the direct form
applies; a swap has no single-statement form and goes through tracked entities or raw SQL, and so does a keyed read of
the row version, which every statement bumps.

**Subqueries on the target.** A bulk setter or filter whose subquery reads the target table itself
(`SetProperty(a => a.Rank, a => a.Branch!.Accounts.Count())`) is refused by the server with error 1093 in both forms.

**65,535 placeholders.** One statement takes at most 65,535 parameters. A `Contains` list is padded to a few fixed
lengths so its text is reused; a list whose padding would pass the limit is written at its exact length, and a query
whose lists still pass it is refused before any I/O: split the list in the application.

**Division by zero.** An integer division by zero in a query returns NULL on MySQL, where PostgreSQL raises error
22012.

**`char(n)` padding.** A `char(n)` column drops trailing spaces on read: `"ab "` saved to `char(3)` reads back
`"ab"`. Use `varchar(n)` where trailing spaces matter.

**`Trim()`.** `Trim()`, `TrimStart()` and `TrimEnd()` remove what C#'s do (tabs, line feeds, U+3000 among them) through
a regular expression.

### SQL Server

`UseSqlServer` (a connection string or a `SqlServerSource`) replaces the method of the same name in
`Microsoft.EntityFrameworkCore.SqlServer`; SQL Server 2022 and 2025 are tested, and an older server is refused.
`src/Darkraise/Data/README.md` §SQL Server provider holds the store types and a sample. Azure SQL, JSON columns,
temporal tables, sequences, included columns and `HasPrecision` are not supported.

**Collations named in the model.** A `varchar` key under one of the old `SQL_…` collations scans its index instead of seeking, because the
parameter is `nvarchar`. Check this first in a database that has such keys: name the column's collation in the model
(`UseCollation`), and the comparison seeks and stays exact. A Windows collation seeks without it. `EnsureCreatedAsync`
writes no collation the model does not ask for.

**String equality.** `==` and `Contains` over a list follow the column's collation and ignore trailing spaces, so under the
default case-insensitive collation `"bob "` finds `"Bob"`; `GroupBy`, `Distinct` and `Union` too. `StartsWith`,
`EndsWith` and `string.Contains` respect trailing spaces. `Length` counts UTF-16 units, as in C#.

**`varchar` code pages.** A character outside a `varchar` column's code page is stored as `?` without an error, as in EF Core. Map
the column as `nvarchar`, the default, where that matters.

**`DateTime` is UTC.** A `datetime2` column takes only `Kind` `Utc` and reads back as `Utc`, where EF Core accepts any `Kind`
and reads `Unspecified`: convert columns that hold local time, or map them as `datetime`. A column mapped as `datetime`
or `smalldatetime` takes and returns `Unspecified`, and an equality with it rounds the value to the column's type first;
a value the type cannot hold (before 1753, or for `smalldatetime` outside 1900 to 2079) fails with error 242.
A `DateTimeOffset`'s `Date` reads `Unspecified`, but `Utc` where a conditional or `??` pairs it with a `datetime2` or a value.

**`DateTimeOffset` keeps its offset.** It is `datetimeoffset(7)`, so a value reads back with the offset it was saved with, and
`Year`, `Hour` and the other members read that offset's clock; on PostgreSQL and MySQL they read UTC's.

**`TimeSpan` is a time of day.** It maps to `time(7)`, from zero to less than 24 hours; any other value fails the save. Store a
longer or negative span as `long` ticks.

**`decimal(38,18)`.** A `decimal` with no column type gets `decimal(38,18)`, where EF Core gives `decimal(18,2)` and rounds a
stored 1.005 to 1.01. It affects only tables `EnsureCreatedAsync` creates; `HasColumnType("decimal(18,2)")` gives EF
Core's column. The server keeps fewer decimals in a product or a quotient: 6 for two such columns, at least 8 for a
column times a value of up to 9 digits, 6 for a longer value, in a query and in what `ExecuteUpdateAsync` stores. A
`float` or `real` column mapped as `decimal` computes as `decimal(38,18)` too.

**`Guid` order.** `OrderBy` and `<` on a `uniqueidentifier` follow SQL Server's byte order, not C#'s, as in EF Core.

**Column types without a reader.** `text`, `ntext`, `image`, `xml`, `json` and `sql_variant` fail model building, naming the
type to use instead. EF Core maps `xml` and `text`.

**Row versions.** `byte[]` is the server's `rowversion`, as in EF Core. `uint` is a `bigint` counter the save increments, so a
model written for the other providers runs here; a write outside the module that does not bump it is not detected.

**Explicit identity values.** A value the application gives an identity key is stored, by turning `IDENTITY_INSERT` on around
that insert; EF Core refuses such a save (544). The login needs `ALTER` on the table, or the save fails with the server's
error.

**Identity keys in bulk updates.** `ExecuteUpdateAsync` cannot change an identity key (error 8102).

**Triggers.** `ToTable(t => t.HasTrigger("name"))` is needed where a save reads values back from a table with a trigger, as in
EF Core; without it the save fails with error 334 and a hint naming `HasTrigger`. With it the entity gets the values the
trigger left, not those from before it ran.

**Triggers and `NOCOUNT`.** A trigger without `SET NOCOUNT ON` sends row counts of its own. One that then raises an error
leaves a save of a single statement with an unknown outcome, so it is not retried: start triggers with
`SET NOCOUNT ON`.

**Lost transactions.** A deadlock, a conversion error, a command timeout, a cancelled command or another error that ends the
whole transaction makes every later command fail until `RollbackAsync`; a savepoint cannot recover it. A constraint,
length or overflow error leaves the transaction usable.

**Two cascade paths.** The server refuses a model in which a delete reaches one table by two cascade paths, or a table's
cascade to itself (error 1785), as in EF Core: give one of the relationships `DeleteBehavior.NoAction` or
`ClientCascade`. `Restrict` is written as no action.

**Unique indexes and NULL.** A unique index over nullable columns is filtered to rows with values, as EF Core writes it, so
several NULLs are allowed as on the other providers. An index created elsewhere without the filter admits one NULL.

**Keys of 450 characters.** An unbounded string in a key, an index or a foreign key is `nvarchar(450)`, and an unbounded byte
array `varbinary(900)`, as in EF Core. Elsewhere `HasMaxLength` above 4,000 characters or 8,000 bytes gives the `(max)`
type, whose length the server does not check.

**Long lists.** A `Contains` list that would take a statement past 2,098 parameters is sent as one JSON parameter read with
`OPENJSON`, as in EF Core 10, which needs database compatibility level 130 or later. Such a list of `float` or `double`
refuses a NaN, an infinity or a subnormal value, because the server would read it as another number.

**Lists in raw SQL.** A hole that holds an array is refused: SQL Server has no array parameter. Write one hole per value, or pass
JSON text and read it with `OPENJSON`.

**NULL in raw SQL.** A null hole is sent as `nvarchar`. Assigning it to a `varbinary` column fails (error 257): write
`CAST({value} AS varbinary(max))`.

**Composing on raw SQL.** A composed `FromSql` becomes a derived table, so its text may not end in an `ORDER BY` without
`TOP` or `OFFSET` (error 1033), start with `WITH`, or be an `EXEC` (error 156): order the composed query instead, or read
the text uncomposed.

**Several statements in one text.** A text with a hole may hold several statements here, where the other providers refuse it.
Outside a transaction of yours `ExecuteSqlAsync` runs it in one of its own, so a failure leaves nothing and a retry repeats
nothing; EF Core commits each statement alone. A procedure that rolls back therefore ends that transaction, and the call
fails although the procedure handled its error. `SqlQuery` and `FromSql` run the text in no transaction, each statement
committing alone, as in EF Core. With nothing composed they are not retried once the text was sent, where EF Core retries a
deadlock: the text may have written a part.

**`CREATE DATABASE` in a raw script.** `ExecuteSqlAsync` and `ExecuteSqlRawAsync` run every text in a transaction, with
holes or without, and `CREATE DATABASE`, `ALTER DATABASE` and `DROP DATABASE` are refused there (error 226). Use `ManageDatabase()`, or run them through a tool.

**`ManageDatabase` and `READ_COMMITTED_SNAPSHOT`.** A database that `EnsureCreatedAsync` creates gets `READ_COMMITTED_SNAPSHOT`
on, as in EF Core, which takes about three seconds and ends any session that had connected to it. One that already exists
is left as it is: without the setting readers wait for writers and can deadlock with them. A create interrupted between
its two statements can leave the database without it: check the setting, or drop the database and create it again.

**Dropping a database in use.** `EnsureDeletedAsync` with `ManageDatabase()` waits about 20 seconds and then fails (error 3702)
while another session is in the database; EF Core disconnects the other sessions instead.

**`Snapshot` isolation.** `IsolationLevel.Snapshot` needs `ALTER DATABASE … SET ALLOW_SNAPSHOT_ISOLATION ON`; without it the
first read fails (error 3952). An update conflict (3960) ends the transaction and is retried under
`EnableRetryOnFailure`.

**`DayOfWeek`.** It is right whatever first day of the week the login's language sets; raw SQL with `DATEPART(weekday, …)` is not.

## API tables

### `Microsoft.EntityFrameworkCore.BackingFieldAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[BackingField]` | unsupported | - | properties are read and written through their accessors |

### `Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | no change tracker API: read or set one entity's state through `DbContext.Entry(entity).State` |
| `AcceptAllChanges` | unsupported | - | |
| `AutoDetectChangesEnabled` | unsupported | - | |
| `CascadeChanges` | unsupported | - | |
| `CascadeDeleteTiming` | unsupported | - | cascade deletion happens at once, as EF Core's default `Immediate`; not configurable |
| `Clear` | unsupported | - | use a new context per unit of work |
| `Context` | unsupported | - | |
| `DebugView` | unsupported | - | |
| `DeleteOrphansTiming` | unsupported | - | orphans are deleted at the save, as with EF Core's `OnSaveChanges`, not at once as its default `Immediate` does; not configurable. So a one-to-one dependent taken from another principal and set back keeps its row and the taken one is deleted at the save, where `Immediate` deletes both. Unlike `OnSaveChanges`: a required relationship's nullable key set to null, detected and set back keeps the row, where EF Core deletes it; an orphan then removed with `Remove`, or deleted by a save that failed afterwards, stays deleted when put back, where EF Core keeps the row; an orphan reads in the state it had, not `Modified`, so put back under the same principal it sends no `UPDATE`; an `Added` orphan keeps its key until the save, so another entity with that key is refused |
| `DetectChanges` | unsupported | - | |
| `DetectedAllChanges` | unsupported | - | |
| `DetectedEntityChanges` | unsupported | - | |
| `DetectingAllChanges` | unsupported | - | |
| `DetectingEntityChanges` | unsupported | - | |
| `Entries` | unsupported | - | |
| `HasChanges` | unsupported | - | |
| `LazyLoadingEnabled` | unsupported | - | no lazy loading: use `Include` or explicit loading |
| `QueryTrackingBehavior` | unsupported | - | |
| `StateChanged` | unsupported | - | |
| `StateChanging` | unsupported | - | |
| `TrackGraph` | unsupported | - | |
| `Tracked` | unsupported | - | |
| `Tracking` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | an entry comes from `DbContext.Entry` |
| `Collection` | unsupported | - | |
| `Collections` | unsupported | - | |
| `ComplexCollection` | unsupported | - | |
| `ComplexCollections` | unsupported | - | |
| `ComplexProperties` | unsupported | - | |
| `ComplexProperty` | unsupported | - | |
| `Context` | unsupported | - | |
| `CurrentValues` | supported | `EntityEntry.CurrentValues` | |
| `DebugView` | unsupported | - | |
| `DetectChanges` | unsupported | - | |
| `Entity` | supported | `EntityEntry.Entity` | |
| `GetDatabaseValues` | unsupported | - | use `GetDatabaseValuesAsync` |
| `GetDatabaseValuesAsync` | supported | `EntityEntry.GetDatabaseValuesAsync` | |
| `InternalEntry` | unsupported | - | |
| `IsKeySet` | unsupported | - | |
| `Member` | unsupported | - | |
| `Members` | unsupported | - | |
| `Metadata` | unsupported | - | |
| `Navigation` | unsupported | - | |
| `Navigations` | unsupported | - | |
| `OriginalValues` | supported | `EntityEntry.OriginalValues` | |
| `Properties` | unsupported | - | |
| `Property` | different | `EntityEntry.Property` | the overload taking the property's name only; reading or setting a value needs a tracked entity |
| `Reference` | unsupported | - | |
| `References` | unsupported | - | |
| `Reload` | unsupported | - | use `ReloadAsync` |
| `ReloadAsync` | supported | `EntityEntry.ReloadAsync` | |
| `State` | supported | `EntityEntry.State` | |

### `Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<TEntity>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | an entry comes from `DbContext.Entry` |
| `Collection` | different | `EntityEntry<TEntity>.Collection` | the expression form only, no overload taking the navigation's name; a skip navigation included |
| `ComplexCollection` | unsupported | - | |
| `ComplexProperty` | unsupported | - | |
| `Entity` | supported | `EntityEntry<TEntity>.Entity` | |
| `Property` | unsupported | - | |
| `Reference` | different | `EntityEntry<TEntity>.Reference` | the expression form only, no overload taking the navigation's name |

### `Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | an entry comes from `EntityEntry.Property` |
| `IsModified` | different | `PropertyEntry.IsModified` | read-only: a property is marked by changing its value |
| `IsTemporary` | unsupported | - | no temporary values: an unassigned generated key holds its CLR default |
| `Metadata` | unsupported | - | no public model API |
| `OriginalValue` | supported | `PropertyEntry.OriginalValue` | |

### `Microsoft.EntityFrameworkCore.ChangeTracking.PropertyValues`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | values come from an entry's views or from `PropertyValues.Clone` |
| `Clone` | supported | `PropertyValues.Clone` | |
| `ComplexCollectionProperties` | unsupported | - | no complex types |
| `GetValue` | different | `PropertyValues.GetValue` | the overload taking the property's name only |
| `InternalEntry` | unsupported | - | no public model API |
| `IsNullableComplexPropertyNull` | unsupported | - | no complex types |
| `Item` | different | `PropertyValues.Item` | the indexer taking the property's name only |
| `NullableComplexProperties` | unsupported | - | no complex types |
| `Properties` | different | `PropertyValues.Properties` | the properties' names, not their metadata |
| `SetValues` | different | `PropertyValues.SetValues` | from an instance of the entity type, values of the same type or a dictionary; any other object, a DTO included, is refused: copy it through a dictionary |
| `StructuralType` | unsupported | - | no public model API |
| `ToObject` | supported | `PropertyValues.ToObject` | |
| `TryGetValue` | different | `PropertyValues.TryGetValue` | the overload taking the property's name only |

### `Microsoft.EntityFrameworkCore.CommentAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Comment]` | unsupported | - | not read: add comments with `ExecuteSqlRawAsync` (`COMMENT ON`) |

### `Microsoft.EntityFrameworkCore.DbContext`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | different | `DbContext..ctor` | only `DbContext(DbContextOptions)`; there is no parameterless constructor, since `OnConfiguring` is not offered |
| `Add` | different | `DbContext.Add` | the generic `Add<TEntity>(TEntity)` only; no `Add(object)` overload |
| `AddAsync` | unsupported | - | use `Add`: no value generator needs I/O on add |
| `AddRange` | supported | `DbContext.AddRange` | |
| `AddRangeAsync` | unsupported | - | use `AddRange` |
| `Attach` | different | `DbContext.Attach` | the generic `Attach<TEntity>(TEntity)` only; no `Attach(object)` overload |
| `AttachRange` | unsupported | - | call `Attach` for each entity |
| `ChangeTracker` | unsupported | - | no change tracker API: read or set one entity's state through `Entry(entity).State` |
| `ConfigureConventions` | unsupported | - | |
| `ContextId` | unsupported | - | |
| `Database` | supported | `DbContext.Database` | |
| `Dispose` | supported | `DbContext.Dispose` | |
| `DisposeAsync` | supported | `DbContext.DisposeAsync` | |
| `Entry` | different | `DbContext.Entry` | the generic `Entry<TEntity>(TEntity)` only; no `Entry(object)` overload |
| `Find` | unsupported | - | synchronous I/O is not offered: use `FindAsync` |
| `FindAsync` | different | `DbContext.FindAsync` | the generic overloads only; no `FindAsync(Type, …)` |
| `FromExpression` | unsupported | - | |
| `Model` | unsupported | - | the runtime model is internal |
| `OnConfiguring` | unsupported | - | pass the options to the constructor or register them with `AddDbContext` (see Moving an app) |
| `OnModelCreating` | supported | `DbContext.OnModelCreating` | |
| `Remove` | different | `DbContext.Remove` | the generic `Remove<TEntity>(TEntity)` only; no `Remove(object)` overload |
| `RemoveRange` | supported | `DbContext.RemoveRange` | |
| `SaveChanges` | unsupported | - | synchronous I/O is not offered: use `SaveChangesAsync` |
| `SaveChangesAsync` | different | `DbContext.SaveChangesAsync` | no `SaveChangesAsync(bool acceptAllChangesOnSuccess, …)` overload |
| `SaveChangesFailed` | unsupported | - | |
| `SavedChanges` | unsupported | - | |
| `SavingChanges` | unsupported | - | |
| `Set` | different | `DbContext.Set` | `Set<TEntity>()` only; no shared-type `Set<TEntity>(string)` |
| `Update` | different | `DbContext.Update` | the generic `Update<TEntity>(TEntity)` only; no `Update(object)` overload |
| `UpdateRange` | unsupported | - | call `Update` for each entity |

### `Microsoft.EntityFrameworkCore.DbContextOptions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `ContextType` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `Equals` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `Extensions` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `ExtensionsMap` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `FindExtension` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `Freeze` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `GetExtension` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `IsFrozen` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |
| `WithExtension` | unsupported | - | options are opaque: build them with `DbContextOptionsBuilder<TContext>` |

### `Microsoft.EntityFrameworkCore.DbContextOptions<TContext>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | built by `DbContextOptionsBuilder<TContext>.Options` |
| `ContextType` | unsupported | - | built by `DbContextOptionsBuilder<TContext>.Options` |
| `WithExtension` | unsupported | - | built by `DbContextOptionsBuilder<TContext>.Options` |

### `Microsoft.EntityFrameworkCore.DbContextOptionsBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | different | `DbContextOptionsBuilder<TContext>..ctor` | only the generic builder |
| `AddInterceptors` | unsupported | - | |
| `ConfigureLoggingCacheTime` | unsupported | - | |
| `ConfigureWarnings` | unsupported | - | |
| `EnableDetailedErrors` | unsupported | - | server errors carry their fields in `DatabaseServerException` |
| `EnableSensitiveDataLogging` | different | `DbContextOptionsBuilder<TContext>.EnableSensitiveDataLogging` | only on the generic builder |
| `EnableServiceProviderCaching` | unsupported | - | |
| `EnableThreadSafetyChecks` | unsupported | - | |
| `IsConfigured` | unsupported | - | `OnConfiguring` is not offered |
| `LogTo` | unsupported | - | use `UseLogger` |
| `Options` | different | `DbContextOptionsBuilder<TContext>.Options` | only on the generic builder, as `DbContextOptions<TContext>` |
| `ReplaceService` | unsupported | - | |
| `UseApplicationServiceProvider` | unsupported | - | |
| `UseAsyncSeeding` | unsupported | - | seed after `EnsureCreatedAsync` |
| `UseInternalServiceProvider` | unsupported | - | |
| `UseLoggerFactory` | different | `DbContextOptionsBuilder<TContext>.UseLogger` | takes the framework's `ISimpleLogger`, not an `ILoggerFactory` |
| `UseMemoryCache` | unsupported | - | |
| `UseModel` | unsupported | - | |
| `UseQueryTrackingBehavior` | unsupported | - | queries track; call `AsNoTracking` per query |
| `UseRootApplicationServiceProvider` | unsupported | - | |
| `UseSeeding` | unsupported | - | seed after `EnsureCreatedAsync` |

### `Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<TContext>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | different | `DbContextOptionsBuilder<TContext>..ctor` | no constructor taking existing options |
| `AddInterceptors` | unsupported | - | |
| `ConfigureLoggingCacheTime` | unsupported | - | |
| `ConfigureWarnings` | unsupported | - | |
| `EnableDetailedErrors` | unsupported | - | server errors carry their fields in `DatabaseServerException` |
| `EnableSensitiveDataLogging` | supported | `DbContextOptionsBuilder<TContext>.EnableSensitiveDataLogging` | |
| `EnableServiceProviderCaching` | unsupported | - | |
| `EnableThreadSafetyChecks` | unsupported | - | |
| `LogTo` | unsupported | - | use `UseLogger` |
| `Options` | supported | `DbContextOptionsBuilder<TContext>.Options` | |
| `ReplaceService` | unsupported | - | |
| `UseApplicationServiceProvider` | unsupported | - | |
| `UseAsyncSeeding` | unsupported | - | seed after `EnsureCreatedAsync` |
| `UseInternalServiceProvider` | unsupported | - | |
| `UseLoggerFactory` | different | `DbContextOptionsBuilder<TContext>.UseLogger` | takes the framework's `ISimpleLogger`, not an `ILoggerFactory` |
| `UseMemoryCache` | unsupported | - | |
| `UseModel` | unsupported | - | |
| `UseQueryTrackingBehavior` | unsupported | - | queries track; call `AsNoTracking` per query |
| `UseRootApplicationServiceProvider` | unsupported | - | |
| `UseSeeding` | unsupported | - | seed after `EnsureCreatedAsync` |

### `Microsoft.EntityFrameworkCore.DbFunctionsExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Like` | unsupported | - | use `StartsWith`, `EndsWith` or `Contains` |
| `Random` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.DbSet<TEntity>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | a set comes from `DbContext.Set<TEntity>()` or a set property |
| `Add` | supported | `DbSet<TEntity>.Add` | |
| `AddAsync` | unsupported | - | use `Add` |
| `AddRange` | supported | `DbSet<TEntity>.AddRange` | |
| `AddRangeAsync` | unsupported | - | use `AddRange` |
| `AsAsyncEnumerable` | different | `DataQueryableExtensions.AsAsyncEnumerable` | an extension on `IQueryable<TEntity>`, so `set.AsAsyncEnumerable()` compiles unchanged |
| `AsQueryable` | unsupported | - | a set is an `IQueryable<TEntity>`; `Queryable.AsQueryable` applies |
| `Attach` | supported | `DbSet<TEntity>.Attach` | |
| `AttachRange` | unsupported | - | call `Attach` for each entity |
| `EntityType` | unsupported | - | |
| `Entry` | different | `DbContext.Entry` | call it on the context |
| `Find` | unsupported | - | synchronous I/O is not offered: use `FindAsync` |
| `FindAsync` | supported | `DbSet<TEntity>.FindAsync` | |
| `GetAsyncEnumerator` | different | `DataQueryableExtensions.AsAsyncEnumerable` | enumerate `set.AsAsyncEnumerable()` |
| `Local` | unsupported | - | no local view of tracked entities |
| `Remove` | supported | `DbSet<TEntity>.Remove` | |
| `RemoveRange` | supported | `DbSet<TEntity>.RemoveRange` | |
| `Update` | supported | `DbSet<TEntity>.Update` | |
| `UpdateRange` | unsupported | - | call `Update` for each entity |

### `Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | thrown by `SaveChangesAsync`; applications do not construct it |

### `Microsoft.EntityFrameworkCore.DbUpdateException`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | thrown by `SaveChangesAsync`; applications do not construct it |
| `Entries` | supported | `DbUpdateException.Entries` | |

### `Microsoft.EntityFrameworkCore.EF`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `CompileAsyncQuery` | unsupported | - | translations are cached per query shape |
| `CompileQuery` | unsupported | - | translations are cached per query shape |
| `Constant` | unsupported | - | every value is a parameter |
| `Functions` | unsupported | - | no database functions in the base |
| `IsDesignTime` | unsupported | - | |
| `Parameter` | unsupported | - | every value is already a parameter |
| `Property` | different | `EF.Property` | the property name must be a constant: a variable or any other expression is refused before the query runs |

### `Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `AllAsync` | supported | `DataQueryableExtensions.AllAsync` | |
| `AnyAsync` | supported | `DataQueryableExtensions.AnyAsync` | |
| `AsAsyncEnumerable` | supported | `DataQueryableExtensions.AsAsyncEnumerable` | |
| `AsNoTracking` | supported | `DataQueryableExtensions.AsNoTracking` | |
| `AsNoTrackingWithIdentityResolution` | unsupported | - | use `AsNoTracking`, or a tracking query |
| `AsTracking` | unsupported | - | queries track unless `AsNoTracking` is called |
| `AverageAsync` | supported | `DataQueryableExtensions.AverageAsync` | |
| `ContainsAsync` | unsupported | - | use `AnyAsync(x => x == value)` |
| `CountAsync` | supported | `DataQueryableExtensions.CountAsync` | |
| `ElementAtAsync` | unsupported | - | use `Skip(n).FirstAsync()` after an `OrderBy` |
| `ElementAtOrDefaultAsync` | unsupported | - | use `Skip(n).FirstOrDefaultAsync()` after an `OrderBy` |
| `ExecuteDelete` | unsupported | - | use `ExecuteDeleteAsync` |
| `ExecuteDeleteAsync` | supported | `DataQueryableExtensions.ExecuteDeleteAsync` | |
| `ExecuteUpdate` | unsupported | - | use `ExecuteUpdateAsync` |
| `ExecuteUpdateAsync` | supported | `DataQueryableExtensions.ExecuteUpdateAsync` | |
| `ExecuteUpdateMethodInfo` | unsupported | - | a reflection handle for EF Core's own translator: call `ExecuteUpdateAsync` |
| `FirstAsync` | supported | `DataQueryableExtensions.FirstAsync` | |
| `FirstOrDefaultAsync` | supported | `DataQueryableExtensions.FirstOrDefaultAsync` | |
| `ForEachAsync` | unsupported | - | `await foreach` over `AsAsyncEnumerable()` |
| `IgnoreAutoIncludes` | unsupported | - | no `AutoInclude`: name each `Include` in the query |
| `IgnoreQueryFilters` | unsupported | - | there are no global query filters |
| `Include` | different | `DataQueryableExtensions.Include` | the lambda overload only; no `Include(string)` overload, since a navigation path is part of the query's shape |
| `LastAsync` | unsupported | - | reverse the ordering and use `FirstAsync` |
| `LastOrDefaultAsync` | unsupported | - | reverse the ordering and use `FirstOrDefaultAsync` |
| `Load` | unsupported | - | use `ToListAsync` and discard the list; its entities are tracked |
| `LoadAsync` | unsupported | - | use `ToListAsync` and discard the list; its entities are tracked |
| `LongCountAsync` | supported | `DataQueryableExtensions.LongCountAsync` | |
| `MaxAsync` | supported | `DataQueryableExtensions.MaxAsync` | |
| `MinAsync` | supported | `DataQueryableExtensions.MinAsync` | |
| `SingleAsync` | supported | `DataQueryableExtensions.SingleAsync` | |
| `SingleOrDefaultAsync` | supported | `DataQueryableExtensions.SingleOrDefaultAsync` | |
| `SumAsync` | supported | `DataQueryableExtensions.SumAsync` | |
| `TagWith` | unsupported | - | |
| `TagWithCallSite` | unsupported | - | |
| `ThenInclude` | supported | `DataQueryableExtensions.ThenInclude` | |
| `ToArrayAsync` | supported | `DataQueryableExtensions.ToArrayAsync` | |
| `ToDictionaryAsync` | unsupported | - | `ToListAsync`, then `ToDictionary` |
| `ToHashSetAsync` | unsupported | - | `ToListAsync`, then `ToHashSet` |
| `ToListAsync` | supported | `DataQueryableExtensions.ToListAsync` | |
| `ToQueryString` | unsupported | - | the SQL is logged at `Information` through the context's logger |

### `Microsoft.EntityFrameworkCore.EntityState`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Added` | supported | `EntityState.Added` | |
| `Deleted` | supported | `EntityState.Deleted` | |
| `Detached` | supported | `EntityState.Detached` | |
| `Modified` | supported | `EntityState.Modified` | |
| `Unchanged` | supported | `EntityState.Unchanged` | |

### `Microsoft.EntityFrameworkCore.ExecutionStrategyExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Execute` | unsupported | - | synchronous I/O is not offered: use `ExecuteAsync` |
| `ExecuteAsync` | different | `IExecutionStrategy.ExecuteAsync` | the four delegate forms are interface methods; no `TState` forms |
| `ExecuteInTransaction` | unsupported | - | synchronous I/O is not offered |
| `ExecuteInTransactionAsync` | unsupported | - | call `BeginTransactionAsync` inside `ExecuteAsync`; there is no `verifySucceeded` |

### `Microsoft.EntityFrameworkCore.IndexAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Index]` | different | `EntityTypeBuilder<TEntity>.HasIndex` | not read: declare the index with `HasIndex` |

### `Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | the facade comes from `DbContext.Database` |
| `AutoSavepointsEnabled` | unsupported | - | a save inside a user transaction always takes its own savepoint |
| `AutoTransactionBehavior` | unsupported | - | |
| `BeginTransaction` | unsupported | - | synchronous I/O is not offered: use `BeginTransactionAsync` |
| `BeginTransactionAsync` | supported | `DatabaseFacade.BeginTransactionAsync` | |
| `CanConnect` | unsupported | - | run a query and catch `DatabaseConnectionException` |
| `CanConnectAsync` | unsupported | - | run a query and catch `DatabaseConnectionException` |
| `CommitTransaction` | unsupported | - | synchronous I/O is not offered: commit the transaction with `CommitAsync` |
| `CommitTransactionAsync` | different | `DatabaseFacade.CurrentTransaction`, `IDbContextTransaction.CommitAsync` | commit the transaction `BeginTransactionAsync` returned |
| `CreateExecutionStrategy` | supported | `DatabaseFacade.CreateExecutionStrategy` | |
| `CurrentTransaction` | supported | `DatabaseFacade.CurrentTransaction` | |
| `EnsureCreated` | unsupported | - | synchronous I/O is not offered: use `EnsureCreatedAsync` |
| `EnsureCreatedAsync` | different | `DatabaseFacade.EnsureCreatedAsync` | creates the database only with `ManageDatabase`; throws when some but not all of the model's tables exist |
| `EnsureDeleted` | unsupported | - | synchronous I/O is not offered: use `EnsureDeletedAsync` |
| `EnsureDeletedAsync` | different | `DatabaseFacade.EnsureDeletedAsync` | drops only the model's tables (no `CASCADE`) unless `ManageDatabase`, then the database, never `WITH (FORCE)`; never a schema |
| `ProviderName` | unsupported | - | |
| `RollbackTransaction` | unsupported | - | synchronous I/O is not offered: roll back with `RollbackAsync` |
| `RollbackTransactionAsync` | different | `IDbContextTransaction.RollbackAsync` | roll back the transaction `BeginTransactionAsync` returned |

### `Microsoft.EntityFrameworkCore.KeylessAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Keyless]` | different | `EntityTypeBuilder<TEntity>.HasNoKey` | not read: `[Keyless]` is `HasNoKey()` |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `Builder` | unsupported | - | |
| `ComplexCollection` | unsupported | - | no owned or complex types |
| `ComplexProperty` | unsupported | - | no owned or complex types |
| `FindRelatedEntityType` | unsupported | - | no owned or complex types |
| `HasAlternateKey` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `HasBaseType` | unsupported | - | no inheritance mapping: an entity type's base class may not be another entity type |
| `HasChangeTrackingStrategy` | unsupported | - | |
| `HasData` | unsupported | - | seed after `EnsureCreatedAsync` |
| `HasDiscriminator` | unsupported | - | |
| `HasIndex` | different | `EntityTypeBuilder<TEntity>.HasIndex` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `HasKey` | different | `EntityTypeBuilder<TEntity>.HasKey` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `HasMany` | different | `EntityTypeBuilder<TEntity>.HasMany` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `HasNoDiscriminator` | unsupported | - | |
| `HasNoKey` | different | `EntityTypeBuilder<TEntity>.HasNoKey` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `HasOne` | different | `EntityTypeBuilder<TEntity>.HasOne` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `HasOneBuilder` | unsupported | - | |
| `HasQueryFilter` | unsupported | - | no global query filters: add the `Where` to each query |
| `HasTrigger` | different | `TableBuilder<TEntity>.HasTrigger` | declares the trigger and returns the table builder, with nothing more to configure; only SQL Server saves differently for it |
| `Ignore` | unsupported | - | put `[NotMapped]` on the property |
| `IndexerProperty` | unsupported | - | |
| `Metadata` | unsupported | - | |
| `Navigation` | unsupported | - | no navigation configuration (`AutoInclude`, access modes): relationships are configured with `HasOne` and `HasMany` |
| `OwnsMany` | unsupported | - | no owned or complex types |
| `OwnsOne` | unsupported | - | no owned or complex types |
| `PrimitiveCollection` | unsupported | - | no primitive collections |
| `Property` | different | `EntityTypeBuilder<TEntity>.Property` | only on `EntityTypeBuilder<TEntity>`, from `ModelBuilder.Entity<TEntity>()` |
| `UsePropertyAccessMode` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<TEntity>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `ComplexCollection` | unsupported | - | no owned or complex types |
| `ComplexProperty` | unsupported | - | no owned or complex types |
| `HasAlternateKey` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `HasBaseType` | unsupported | - | no inheritance mapping: an entity type's base class may not be another entity type |
| `HasChangeTrackingStrategy` | unsupported | - | |
| `HasData` | unsupported | - | seed after `EnsureCreatedAsync` |
| `HasDiscriminator` | unsupported | - | |
| `HasIndex` | different | `EntityTypeBuilder<TEntity>.HasIndex` | no overloads naming the index (use `HasDatabaseName`); the anonymous-type lambda raises IL2026 under NativeAOT, use the names form |
| `HasKey` | different | `EntityTypeBuilder<TEntity>.HasKey` | the anonymous-type lambda raises IL2026 under NativeAOT; use the names form for a composite key |
| `HasMany` | different | `EntityTypeBuilder<TEntity>.HasMany` | the generic expression form only: no overload naming the navigation or the related type by string or `Type` |
| `HasNoDiscriminator` | unsupported | - | |
| `HasNoKey` | supported | `EntityTypeBuilder<TEntity>.HasNoKey` | |
| `HasOne` | different | `EntityTypeBuilder<TEntity>.HasOne` | the generic expression form only: no overload naming the navigation or the related type by string or `Type` |
| `HasQueryFilter` | unsupported | - | no global query filters: add the `Where` to each query |
| `Ignore` | unsupported | - | put `[NotMapped]` on the property |
| `Navigation` | unsupported | - | no navigation configuration (`AutoInclude`, access modes): relationships are configured with `HasOne` and `HasMany` |
| `OwnsMany` | unsupported | - | no owned or complex types |
| `OwnsOne` | unsupported | - | no owned or complex types |
| `PrimitiveCollection` | unsupported | - | no primitive collections |
| `Property` | supported | `EntityTypeBuilder<TEntity>.Property` | |
| `UsePropertyAccessMode` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `IsDescending` | unsupported | - | create a descending index with `ExecuteSqlRawAsync` after `EnsureCreatedAsync` |
| `IsUnique` | supported | `IndexBuilder.IsUnique` | |
| `Metadata` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.IndexBuilder<T>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `IsDescending` | unsupported | - | create a descending index with `ExecuteSqlRawAsync` after `EnsureCreatedAsync` |
| `IsUnique` | different | `IndexBuilder.IsUnique` | `HasIndex` returns the non-generic `IndexBuilder` |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.KeyBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `Metadata` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `HasConversion` | different | `PropertyBuilder<TProperty>.HasConversion` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `HasField` | unsupported | - | properties are read and written through their accessors |
| `HasMaxLength` | different | `PropertyBuilder<TProperty>.HasMaxLength` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `HasPrecision` | unsupported | - | give the store type: `HasColumnType("numeric(10,2)")` |
| `HasSentinel` | unsupported | - | |
| `HasValueGenerator` | unsupported | - | |
| `HasValueGeneratorFactory` | unsupported | - | |
| `IsConcurrencyToken` | different | `PropertyBuilder<TProperty>.IsConcurrencyToken` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `IsRequired` | different | `PropertyBuilder<TProperty>.IsRequired` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `IsRowVersion` | different | `PropertyBuilder<TProperty>.IsRowVersion` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `IsUnicode` | unsupported | - | PostgreSQL text is Unicode in a UTF-8 database |
| `Metadata` | unsupported | - | |
| `UsePropertyAccessMode` | unsupported | - | |
| `ValueGeneratedNever` | different | `PropertyBuilder<TProperty>.ValueGeneratedNever` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `ValueGeneratedOnAdd` | different | `PropertyBuilder<TProperty>.ValueGeneratedOnAdd` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `ValueGeneratedOnAddOrUpdate` | different | `PropertyBuilder<TProperty>.ValueGeneratedOnAddOrUpdate` | only on `PropertyBuilder<TProperty>`, from `Property(e => e.X)` |
| `ValueGeneratedOnUpdate` | unsupported | - | |
| `ValueGeneratedOnUpdateSometimes` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<TProperty>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `HasConversion` | different | `PropertyBuilder<TProperty>.HasConversion` | only `HasConversion<string>()` on an enum that is not `[Flags]`, which stores the member name |
| `HasField` | unsupported | - | properties are read and written through their accessors |
| `HasMaxLength` | supported | `PropertyBuilder<TProperty>.HasMaxLength` | |
| `HasPrecision` | unsupported | - | give the store type: `HasColumnType("numeric(10,2)")` |
| `HasSentinel` | unsupported | - | |
| `HasValueGenerator` | unsupported | - | |
| `HasValueGeneratorFactory` | unsupported | - | |
| `IsConcurrencyToken` | supported | `PropertyBuilder<TProperty>.IsConcurrencyToken` | |
| `IsRequired` | supported | `PropertyBuilder<TProperty>.IsRequired` | |
| `IsRowVersion` | different | `PropertyBuilder<TProperty>.IsRowVersion` | only on a `uint` property, mapped to PostgreSQL's `xmin`; on MySQL a counter the module bumps (§MySQL) |
| `IsUnicode` | unsupported | - | PostgreSQL text is Unicode in a UTF-8 database |
| `UsePropertyAccessMode` | unsupported | - | |
| `ValueGeneratedNever` | supported | `PropertyBuilder<TProperty>.ValueGeneratedNever` | |
| `ValueGeneratedOnAdd` | supported | `PropertyBuilder<TProperty>.ValueGeneratedOnAdd` | |
| `ValueGeneratedOnAddOrUpdate` | supported | `PropertyBuilder<TProperty>.ValueGeneratedOnAddOrUpdate` | |
| `ValueGeneratedOnUpdate` | unsupported | - | |
| `ValueGeneratedOnUpdateSometimes` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.ModelBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | the context builds the model |
| `ApplyConfiguration` | unsupported | - | no `IEntityTypeConfiguration<T>`: call a static method with `modelBuilder.Entity<T>()` |
| `ApplyConfigurationsFromAssembly` | unsupported | - | nothing scans assemblies: configure each type in `OnModelCreating` |
| `Entity` | different | `ModelBuilder.Entity` | `Entity<TEntity>()` and `Entity<TEntity>(Action<EntityTypeBuilder<TEntity>>)` only; no `Type` or `string` forms |
| `FinalizeModel` | unsupported | - | |
| `HasAnnotation` | unsupported | - | |
| `HasChangeTrackingStrategy` | unsupported | - | |
| `HasEmbeddedDiscriminatorName` | unsupported | - | |
| `Ignore` | unsupported | - | put `[NotMapped]` on the property |
| `Model` | unsupported | - | |
| `Owned` | unsupported | - | no owned types in the base |
| `SharedTypeEntity` | unsupported | - | |
| `UsePropertyAccessMode` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `UseNpgsql` | different | `PostgresDbContextOptionsExtensions.UsePostgres` | a connection string or a `PostgresSource` on `DbContextOptionsBuilder<TContext>`; no `DbConnection` or `DbDataSource` overloads; Npgsql 10's keywords, an unsupported one throws |

### `Microsoft.EntityFrameworkCore.NpgsqlDbFunctionsExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Distance` | unsupported | - | |
| `GreaterThan` | unsupported | - | |
| `GreaterThanOrEqual` | unsupported | - | |
| `ILike` | unsupported | - | compare `ToLower()` values |
| `LessThan` | unsupported | - | |
| `LessThanOrEqual` | unsupported | - | |
| `Reverse` | unsupported | - | |
| `StringToArray` | unsupported | - | |
| `ToDate` | unsupported | - | |
| `ToTimestamp` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.PrecisionAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Precision]` | different | `PropertyBuilder<TProperty>.HasColumnType` | not read: `HasColumnType("numeric(10,2)")` |

### `Microsoft.EntityFrameworkCore.PrimaryKeyAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[PrimaryKey]` | different | `EntityTypeBuilder<TEntity>.HasKey` | not read: give a composite key to `HasKey` by names |

### `Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<TSource>`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | a builder comes from `ExecuteUpdateAsync`, which passes one to its delegate |
| `SetProperty` | supported | `UpdateSettersBuilder<TSource>.SetProperty` | |

### `Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `BeginTransaction` | unsupported | - | synchronous I/O is not offered: use `BeginTransactionAsync` |
| `BeginTransactionAsync` | supported | `DatabaseFacade.BeginTransactionAsync` | |
| `CloseConnection` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `CloseConnectionAsync` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `ExecuteSql` | unsupported | - | synchronous I/O is not offered: use the `Async` form |
| `ExecuteSqlAsync` | different | `DatabaseFacade.ExecuteSqlAsync` | saturates at `int.MaxValue`; a text that changes no row returns 0, not -1; a text with holes is one statement |
| `ExecuteSqlInterpolated` | unsupported | - | synchronous I/O is not offered: use the `Async` form |
| `ExecuteSqlInterpolatedAsync` | different | `DatabaseFacade.ExecuteSqlAsync` | use `ExecuteSqlAsync` |
| `ExecuteSqlRaw` | unsupported | - | synchronous I/O is not offered: use the `Async` form |
| `ExecuteSqlRawAsync` | different | `DatabaseFacade.ExecuteSqlRawAsync` | saturates at `int.MaxValue`; a text that changes no row returns 0, not -1; the text's own `$n` is not rewritten |
| `GenerateCreateScript` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `GetAppliedMigrations` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `GetAppliedMigrationsAsync` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `GetCommandTimeout` | unsupported | - | set `Command Timeout` in the connection string |
| `GetConnectionString` | unsupported | - | |
| `GetDbConnection` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `GetMigrations` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `GetPendingMigrations` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `GetPendingMigrationsAsync` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `HasPendingModelChanges` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `IsRelational` | unsupported | - | |
| `Migrate` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `MigrateAsync` | unsupported | - | no migrations until stage D7: `EnsureCreatedAsync` |
| `OpenConnection` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `OpenConnectionAsync` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `SetCommandTimeout` | unsupported | - | set `Command Timeout` in the connection string |
| `SetConnectionString` | unsupported | - | |
| `SetDbConnection` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `SqlQuery` | different | `DatabaseFacade.SqlQuery` | never tracks; columns match by exact name; an ad hoc row type needs a parameterless constructor and settable properties |
| `SqlQueryRaw` | different | `DatabaseFacade.SqlQueryRaw` | never tracks; columns match by exact name; an ad hoc row type needs a parameterless constructor and settable properties |
| `UseTransaction` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |
| `UseTransactionAsync` | unsupported | - | the context rents a connection per operation or transaction; there is no ADO.NET connection to share |

### `Microsoft.EntityFrameworkCore.RelationalEntityTypeBuilderExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `CanExcludeTableFromMigrations` | unsupported | - | |
| `CanHaveCheckConstraint` | unsupported | - | |
| `CanSetComment` | unsupported | - | |
| `CanSetFunction` | unsupported | - | |
| `CanSetJsonPropertyName` | unsupported | - | |
| `CanSetMappingStrategy` | unsupported | - | |
| `CanSetSchema` | unsupported | - | |
| `CanSetSqlQuery` | unsupported | - | |
| `CanSetTable` | unsupported | - | |
| `CanSetView` | unsupported | - | |
| `CanSetViewSchema` | unsupported | - | |
| `DeleteUsingStoredProcedure` | unsupported | - | |
| `ExcludeTableFromMigrations` | unsupported | - | |
| `HasCheckConstraint` | unsupported | - | add it with `ExecuteSqlRawAsync` after `EnsureCreatedAsync` |
| `HasComment` | unsupported | - | add it with `ExecuteSqlRawAsync` (`COMMENT ON`) |
| `HasJsonPropertyName` | unsupported | - | |
| `InsertUsingStoredProcedure` | unsupported | - | |
| `SplitToTable` | unsupported | - | |
| `SplitToView` | unsupported | - | |
| `ToFunction` | unsupported | - | |
| `ToSchema` | unsupported | - | give the schema to `ToTable(name, schema)` |
| `ToSqlQuery` | unsupported | - | |
| `ToTable` | different | `EntityTypeBuilder<TEntity>.ToTable` | `ToTable(name)`, `ToTable(name, schema)`, `ToTable(buildAction)` and each with a `buildAction`, on `EntityTypeBuilder<TEntity>` only; the table builder has `HasTrigger` alone |
| `ToView` | different | `EntityTypeBuilder<TEntity>.ToView` | `ToView(name)` and `ToView(name, schema)` on `EntityTypeBuilder<TEntity>` only; no view builder action |
| `ToViewSchema` | unsupported | - | |
| `UpdateUsingStoredProcedure` | unsupported | - | |
| `UseMappingStrategy` | unsupported | - | no inheritance mapping in the base |
| `UseTpcMappingStrategy` | unsupported | - | no inheritance mapping in the base |
| `UseTphMappingStrategy` | unsupported | - | no inheritance mapping in the base |
| `UseTptMappingStrategy` | unsupported | - | no inheritance mapping in the base |

### `Microsoft.EntityFrameworkCore.RelationalIndexBuilderExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `CanSetDatabaseName` | unsupported | - | |
| `CanSetFilter` | unsupported | - | |
| `HasDatabaseName` | supported | `IndexBuilder.HasDatabaseName` | |
| `HasFilter` | unsupported | - | create a partial index with `ExecuteSqlRawAsync` after `EnsureCreatedAsync` |

### `Microsoft.EntityFrameworkCore.RelationalKeyBuilderExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `CanSetName` | unsupported | - | |
| `HasName` | supported | `KeyBuilder.HasName` | |

### `Microsoft.EntityFrameworkCore.RelationalPropertyBuilderExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `CanSetCollation` | unsupported | - | |
| `CanSetColumnName` | unsupported | - | |
| `CanSetColumnOrder` | unsupported | - | |
| `CanSetColumnType` | unsupported | - | |
| `CanSetComment` | unsupported | - | |
| `CanSetComputedColumnSql` | unsupported | - | |
| `CanSetDefaultValue` | unsupported | - | |
| `CanSetDefaultValueSql` | unsupported | - | |
| `CanSetIsFixedLength` | unsupported | - | |
| `CanSetIsStoredComputedColumn` | unsupported | - | |
| `CanSetJsonPropertyName` | unsupported | - | |
| `HasColumnName` | supported | `PropertyBuilder<TProperty>.HasColumnName` | |
| `HasColumnOrder` | unsupported | - | |
| `HasColumnType` | supported | `PropertyBuilder<TProperty>.HasColumnType` | |
| `HasComment` | unsupported | - | add it with `ExecuteSqlRawAsync` (`COMMENT ON`) |
| `HasComputedColumnSql` | unsupported | - | no computed columns: compute in a projection |
| `HasDefaultValue` | unsupported | - | write the default as SQL with `HasDefaultValueSql` |
| `HasDefaultValueSql` | different | `PropertyBuilder<TProperty>.HasDefaultValueSql` | no parameterless overload |
| `HasJsonPropertyName` | unsupported | - | |
| `IsFixedLength` | unsupported | - | |
| `IsStoredComputedColumn` | unsupported | - | |
| `UseCollation` | different | `PropertyBuilder<TProperty>.UseCollation` | a string column only; it wins over `ModelBuilder.UseCollation`; on MySQL the name has only letters, digits and underscores, and a foreign key's string column with no collation takes its principal key column's |

### `Microsoft.EntityFrameworkCore.RelationalQueryableExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `AsSingleQuery` | supported | `DataQueryableExtensions.AsSingleQuery` | |
| `AsSplitQuery` | supported | `DataQueryableExtensions.AsSplitQuery` | |
| `CreateDbCommand` | unsupported | - | |
| `FromSql` | different | `DataQueryableExtensions.FromSql` | a hole is never a `DbParameter` (pass the value); a `List<T>` hole is refused (pass `.ToArray()`); see Behaviour that differs |
| `FromSqlInterpolated` | different | `DataQueryableExtensions.FromSql` | use `FromSql` |
| `FromSqlRaw` | different | `DataQueryableExtensions.FromSqlRaw` | the text's own `$n` is not rewritten, and an argument no hole uses is refused; see Behaviour that differs |

### `Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Commit` | unsupported | - | synchronous I/O is not offered: use `CommitAsync` |
| `CommitAsync` | supported | `IDbContextTransaction.CommitAsync` | |
| `CreateSavepoint` | unsupported | - | use `CreateSavepointAsync` |
| `CreateSavepointAsync` | supported | `IDbContextTransaction.CreateSavepointAsync` | |
| `ReleaseSavepoint` | unsupported | - | use `ReleaseSavepointAsync` |
| `ReleaseSavepointAsync` | supported | `IDbContextTransaction.ReleaseSavepointAsync` | |
| `Rollback` | unsupported | - | synchronous I/O is not offered: use `RollbackAsync` |
| `RollbackAsync` | supported | `IDbContextTransaction.RollbackAsync` | |
| `RollbackToSavepoint` | unsupported | - | use `RollbackToSavepointAsync` |
| `RollbackToSavepointAsync` | supported | `IDbContextTransaction.RollbackToSavepointAsync` | |
| `SupportsSavepoints` | supported | `IDbContextTransaction.SupportsSavepoints` | |
| `TransactionId` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.Storage.IExecutionStrategy`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `Execute` | unsupported | - | synchronous I/O is not offered: use `ExecuteAsync` |
| `ExecuteAsync` | different | `IExecutionStrategy.ExecuteAsync` | no state or `verifySucceeded` overload: use the delegate forms |
| `RetriesOnFailure` | unsupported | - | |

### `Microsoft.EntityFrameworkCore.UnicodeAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Unicode]` | unsupported | - | PostgreSQL text is Unicode in a UTF-8 database |

### `Microsoft.Extensions.DependencyInjection.EntityFrameworkServiceCollectionExtensions`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `AddDbContext` | different | `DataRegistration.AddDbContext` | on `IServiceRegistry`; `configure` gets a `DbContextOptionsBuilder<TContext>`, optionally with the `IServiceResolver`; one lifetime, scoped by default; no service and implementation pair |
| `AddDbContextFactory` | unsupported | - | resolve the context from a new scope |
| `AddDbContextPool` | unsupported | - | register with `AddDbContext` |
| `AddPooledDbContextFactory` | unsupported | - | resolve the context from a new scope |
| `ConfigureDbContext` | unsupported | - | |

### `Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `.ctor` | unsupported | - | `UsePostgres` passes a `PostgresContextOptionsBuilder` |
| `ConfigureDataSource` | different | `PostgresDbContextOptionsExtensions.UsePostgres` | build a `PostgresSource` from `PostgresSourceOptions` and pass it to `UsePostgres(source)` |
| `EnableRetryOnFailure` | different | `DbContextOptionsBuilder<TContext>.EnableRetryOnFailure` | on the options builder, as `EnableRetryOnFailure(maxRetryCount = 6, maxRetryDelay = null)`; no extra error codes |
| `MapEnum` | unsupported | - | store the enum as its integer, or as text with `HasConversion<string>()` |
| `MapRange` | unsupported | - | |
| `SetPostgresVersion` | unsupported | - | |
| `UseAdminDatabase` | different | `PostgresContextOptionsBuilder.ManageDatabase` | `ManageDatabase(maintenanceDatabase = "postgres")`, also the opt-in without which `EnsureCreatedAsync` and `EnsureDeletedAsync` neither create nor drop the database |
| `UseRedshift` | unsupported | - | |

### `System.ComponentModel.DataAnnotations.ConcurrencyCheckAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[ConcurrencyCheck]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.KeyAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Key]` | supported | same attribute | on one property; a composite key goes through `HasKey` |

### `System.ComponentModel.DataAnnotations.MaxLengthAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[MaxLength]` | different | same attribute | read as EF Core reads it, but it raises IL2026 under NativeAOT: `HasMaxLength` is the zero-warning form |

### `System.ComponentModel.DataAnnotations.RequiredAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Required]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.Schema.ColumnAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Column]` | different | same attribute | `Name` and `TypeName` are read; `Order` is not |

### `System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[DatabaseGenerated]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.Schema.ForeignKeyAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[ForeignKey]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.Schema.InversePropertyAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[InverseProperty]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.Schema.NotMappedAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[NotMapped]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.Schema.TableAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Table]` | supported | same attribute | |

### `System.ComponentModel.DataAnnotations.StringLengthAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[StringLength]` | different | `PropertyBuilder<TProperty>.HasMaxLength` | not read: give the length with `HasMaxLength` |

### `System.ComponentModel.DataAnnotations.TimestampAttribute`

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| `[Timestamp]` | different | same attribute | on a `uint` property, mapped to PostgreSQL's system column `xmin` (on MySQL a counter the module bumps, §MySQL); a `byte[]` fails the model build |


## Darkraise only

| EF Core | Status | Darkraise | Note |
|---|---|---|---|
| - | darkraise-only | `DatabaseServerException.SqlState` | Npgsql's `PostgresException.SqlState` |
| - | darkraise-only | `DatabaseServerException.ErrorNumber` | MySqlConnector's `MySqlException.Number`: the MySQL server's error number, null on PostgreSQL |
| - | darkraise-only | `DatabaseException.IsTransient` | Npgsql's `NpgsqlException.IsTransient` |
| - | darkraise-only | `PostgresSource..ctor` | Npgsql's `NpgsqlDataSource`; pass it to `UsePostgres(source)` |
| - | darkraise-only | `CollectionCollectionBuilder<TLeft, TRight>.UsingEntity` | EF Core: `CollectionCollectionBuilder<TLeftEntity, TRightEntity>.UsingEntity`; `UsingEntity(string)` returns the `CollectionCollectionBuilder`, not an `EntityTypeBuilder`, and `UsingEntity<TJoin>()` returns `EntityTypeBuilder<TJoin>`; no overloads taking configuration actions, the join type's two relationships or a `Type` |
| - | darkraise-only | `CollectionNavigationBuilder<TEntity, TRelated>.WithMany` | EF Core: `CollectionNavigationBuilder<TEntity, TRelatedEntity>.WithMany`; the expression form only, no overload taking the navigation's name as a string |
| - | darkraise-only | `CollectionNavigationBuilder<TEntity, TRelated>.WithOne` | EF Core: `CollectionNavigationBuilder<TEntity, TRelatedEntity>.WithOne`; the expression form only, no overload taking the navigation's name as a string |
| - | darkraise-only | `ReferenceCollectionBuilder<TPrincipal, TDependent>.HasConstraintName` | EF Core: `RelationalForeignKeyBuilderExtensions.HasConstraintName`, an extension method there |
| - | darkraise-only | `ReferenceCollectionBuilder<TPrincipal, TDependent>.HasForeignKey` | EF Core: `ReferenceCollectionBuilder<TPrincipalEntity, TDependentEntity>.HasForeignKey`; no `HasPrincipalKey`: the principal key is always the principal's primary key |
| - | darkraise-only | `ReferenceCollectionBuilder<TPrincipal, TDependent>.IsRequired` | EF Core: `ReferenceCollectionBuilder<TPrincipalEntity, TDependentEntity>.IsRequired` |
| - | darkraise-only | `ReferenceCollectionBuilder<TPrincipal, TDependent>.OnDelete` | EF Core: `ReferenceCollectionBuilder<TPrincipalEntity, TDependentEntity>.OnDelete`; `DeleteBehavior` is `Darkraise.Data.Metadata.DeleteBehavior`, with EF Core's values in EF Core's order |
| - | darkraise-only | `ReferenceNavigationBuilder<TEntity, TRelated>.WithMany` | EF Core: `ReferenceNavigationBuilder<TEntity, TRelatedEntity>.WithMany`; the expression form only, no overload taking the navigation's name as a string |
| - | darkraise-only | `ReferenceNavigationBuilder<TEntity, TRelated>.WithOne` | EF Core: `ReferenceNavigationBuilder<TEntity, TRelatedEntity>.WithOne`; the expression form only, no overload taking the navigation's name as a string |
| - | darkraise-only | `ReferenceReferenceBuilder<TEntity, TRelated>.HasConstraintName` | EF Core: `RelationalForeignKeyBuilderExtensions.HasConstraintName`, an extension method there |
| - | darkraise-only | `ReferenceReferenceBuilder<TEntity, TRelated>.HasForeignKey` | EF Core: `ReferenceReferenceBuilder<TEntity, TRelatedEntity>.HasForeignKey`; the generic forms `HasForeignKey<TDependent>` only, no overload naming the dependent by `Type` or by name; no `HasPrincipalKey`: the principal key is always the principal's primary key |
| - | darkraise-only | `ReferenceReferenceBuilder<TEntity, TRelated>.IsRequired` | EF Core: `ReferenceReferenceBuilder<TEntity, TRelatedEntity>.IsRequired` |
| - | darkraise-only | `ReferenceReferenceBuilder<TEntity, TRelated>.OnDelete` | EF Core: `ReferenceReferenceBuilder<TEntity, TRelatedEntity>.OnDelete`; `DeleteBehavior` is `Darkraise.Data.Metadata.DeleteBehavior`, with EF Core's values in EF Core's order |
| - | darkraise-only | `PostgresContextOptionsBuilder.UseChainedSaves` | no EF Core counterpart: EF Core sends a save's statements in batches whose generated keys reach later batches; `UseChainedSaves(false)` takes that round trip per dependency level instead of one statement per chain |
| - | darkraise-only | `PostgresContextOptionsBuilder.UseQuerySplittingBehavior` | EF Core: `RelationalDbContextOptionsBuilder<TBuilder, TExtension>.UseQuerySplittingBehavior`, which `NpgsqlDbContextOptionsBuilder` inherits |
| - | darkraise-only | `MySqlDbContextOptionsExtensions.UseMySql` | Pomelo's `UseMySql` and Oracle's `UseMySQL`; a connection string or a `MySqlSource` on `DbContextOptionsBuilder<TContext>`, with no `ServerVersion` argument |
| - | darkraise-only | `MySqlContextOptionsBuilder.ManageDatabase` | the opt-in without which `EnsureCreatedAsync` and `EnsureDeletedAsync` neither create nor drop a MySQL database |
| - | darkraise-only | `ModelBuilder.UseCollation` | EF Core: `RelationalModelBuilderExtensions.UseCollation`, which sets the database's default collation; here every string column without its own collation gets it in `EnsureCreatedAsync`'s DDL |
| - | darkraise-only | `MySqlContextOptionsBuilder.UseQuerySplittingBehavior` | EF Core: `RelationalDbContextOptionsBuilder<TBuilder, TExtension>.UseQuerySplittingBehavior`, as on `PostgresContextOptionsBuilder` |
| - | darkraise-only | `SqlServerDbContextOptionsExtensions.UseSqlServer` | EF Core: `SqlServerDbContextOptionsExtensions.UseSqlServer`; a connection string or a `SqlServerSource` on `DbContextOptionsBuilder<TContext>`, SQL Server 2022 or later |
| - | darkraise-only | `SqlServerContextOptionsBuilder.ManageDatabase` | the opt-in without which `EnsureCreatedAsync` and `EnsureDeletedAsync` neither create nor drop a SQL Server database |
| - | darkraise-only | `SqlServerContextOptionsBuilder.UseQuerySplittingBehavior` | EF Core: `RelationalDbContextOptionsBuilder<TBuilder, TExtension>.UseQuerySplittingBehavior`, as on `PostgresContextOptionsBuilder` |
| - | darkraise-only | `QuerySplittingBehavior.SingleQuery` | EF Core: `Microsoft.EntityFrameworkCore.QuerySplittingBehavior.SingleQuery`, the default as there |
| - | darkraise-only | `QuerySplittingBehavior.SplitQuery` | EF Core: `Microsoft.EntityFrameworkCore.QuerySplittingBehavior.SplitQuery`; the statements run one after another on one connection, each read to its end before the next is sent |
| - | darkraise-only | `PropertyEntry.CurrentValue` | EF Core: `MemberEntry.CurrentValue`, which `PropertyEntry` inherits; setting it detects the entity's changes at once; every member of a `PropertyEntry` throws for an entity the context does not track, where EF Core reads its CLR values |
| - | darkraise-only | `NavigationEntry.IsLoaded` | EF Core: `NavigationEntry.IsLoaded`; false for an entity the context does not track, and setting it on one throws |
| - | darkraise-only | `NavigationEntry.LoadAsync` | EF Core: `NavigationEntry.LoadAsync`; no `Load`, and no overload taking `LoadOptions` |
| - | darkraise-only | `ReferenceEntry<TEntity, TProperty>.CurrentValue` | EF Core: `ReferenceEntry<TEntity, TProperty>.CurrentValue` |
| - | darkraise-only | `ReferenceEntry<TEntity, TProperty>.Query` | EF Core: `ReferenceEntry<TEntity, TProperty>.Query`; the dependent of a one-to-one is queried through the navigation from the principal's key |
| - | darkraise-only | `CollectionEntry<TEntity, TProperty>.CurrentValue` | EF Core: `CollectionEntry<TEntity, TRelatedEntity>.CurrentValue` |
| - | darkraise-only | `CollectionEntry<TEntity, TProperty>.Query` | EF Core: `CollectionEntry<TEntity, TRelatedEntity>.Query`; the collection is queried through the navigation from the owner's key |
