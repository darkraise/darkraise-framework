# Data entity model and typed accessors — design

**Written 2026-12-02.** Data programme epic 11 (`docs/dforge/registers/2026-11-28-data-programme.md` row 11; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R17, R18, R19), inside the architecture of
`docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.1, §3.3 to §3.5, §3.14, §3.15 row 11).
darkraise-framework at `0b03ebd7b`, branch `feat/data-entity-model` in `../darkraise-framework-ef`.

**Execution strategy:** sequential — inline execution

**Depth:** full — new-subsystem (also interface, approach)

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-02).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **Where the epic stops.** Asked: model plus a context shell, the shell plus a whole-set read, or the model with no
   context. Answer: **"Model + context shell (Recommended)"** — public `DbContext` (options, `OnModelCreating`,
   `Set<T>()`, the model built once per context type at first use), a bare `DbSet<T>` (no `Add`, no query),
   `ModelBuilder` and its builders, `DbContextOptions<TContext>`, a minimal `UsePostgres(...)` and the PostgreSQL
   store-type mapping. Binders, materializer, snapshots, comparison and key accessors are internal, tested directly
   and against rows the PostgreSQL driver reads. No public way to read entities until epic 13.
3. **Entity shapes.** Asked: parameterless constructor and setters only, or also constructor binding. Answer:
   **"Parameterless + setters (Recommended)"** — a public parameterless constructor, and mapped properties with a
   getter and a setter (public, private, protected or `init`). Constructor binding (positional records, get-only
   properties) is a candidate row.
4. **The Windows half of R10** (register 2026-11-29-data-aot-test-app row 6). Asked: dispatch at the end, or keep it
   deferred. Answer: **"Dispatch at the end (Recommended)"** — at the epic's end `ci.yml` is dispatched with
   `windows=true` and `aot=true` on the pushed branch; the row closes on a green win-x64 run of the data test app.
   If GitHub still refuses hosted runners, the row stays deferred with the run id and the epic is not held up.
5. **Snapshots and keys.** Asked: one scalar value struct, a shadow entity instance, or binders only (the do-less
   option). Answer: **"Scalar value struct (Recommended)"** — one internal union struct `ScalarValue`; a snapshot is a
   `ScalarValue[]`, a key one `ScalarValue` or a composite key over several (§3.5).

Proposed by the author, open at the spec review (each is an acceptance statement rated `medium`):

6. **A property with no setter is not mapped** (A9), as EF Core treats a computed property. EF Core also maps a
   get-only auto-property through its compiler backing field; here such a property is silently unmapped, and the
   porting guide (epic 15) tells the application to add `private set;`. The alternative, failing at startup when a
   get-only property has a compiler backing field, needs `NonPublicFields` added to the entity annotation of
   architecture §3.5.
7. **One runtime context type given options of different `TContext`** (§3.15 row 11). The model key gains the options'
   `TContext` (A15): `MyContext` built with `DbContextOptions<MyContext>` and with `DbContextOptions<BaseContext>`
   gets two models, each built from the properties its `TContext` declares, so neither depends on which instance
   came first. The alternative is to throw when a runtime type meets a second `TContext`.

Carried into this epic by the author on 2026-12-02 when programme row 10 was closed: register 2026-11-30-data-postgres-
driver row 87 (the Debug-build `Idle_rule_cases` timeout), because this epic's dev loop runs the behaviour suite in
Debug.

Early CI: none

The `Early CI:` line above is provisional: the spec review asks it.

Finish: merge

Worktree: in-place

The `Finish:` line follows the owner's rule of 2026-11-29: a green data branch is merged into local `master` in the
primary checkout and never pushed. The `Worktree:` line follows the owner's rule of the same day: data work happens
only in `../darkraise-framework-ef`, where this branch is already checked out.

## 1. Goal

Turn an application's entity classes and its `OnModelCreating` into a closed runtime model, once per context type,
with typed per-property code that reads a row into an entity, writes a property as a parameter, snapshots and
compares an entity, and extracts its key, with no boxing on any per-row path and nothing that NativeAOT refuses. Every
later D2 epic (change tracking, queries, schema creation) consumes this model.

## 2. Scope

In:

- `Darkraise.Data`: `DbContext` (constructor from `DbContextOptions`, `OnModelCreating(ModelBuilder)`, `Set<T>()`, the
  model table and first-use build of architecture §3.14), `DbSet<T>` as a bare type, `DbContextOptions`,
  `DbContextOptions<TContext>`, `DbContextOptionsBuilder<TContext>`, `ModelBuilder`, and the PostgreSQL extension type
  `PostgresDbContextOptionsExtensions` (`UsePostgres(string)`, `UsePostgres(PostgresSource)`).
- `Darkraise.Data.Metadata` and `.Metadata.Builders`: the runtime model (internal), the column binders, the
  materializer, `ScalarValue`, snapshots and comparison, key accessors (all internal), `EntityTypeBuilder<T>`,
  `PropertyBuilder<TProperty>`, `KeyBuilder`, `IndexBuilder` (public).
- `Darkraise.Data.Sql`: the abstract store-type mapping only (`SqlDialect` is epic 13's).
- `Darkraise.Data.Providers`: the abstract provider (a source, a store-type mapping and a model key).
  `Darkraise.Data.Providers.Postgres`: the PostgreSQL provider, its store-type mapping and its source table
  (architecture §3.14).
- Tests in `tests/Darkraise.Tests/Data/Model`, behaviour tests in `tests/Darkraise.Data.Testing`, the data test app's
  server-less model checks, the guard allow-list entry, the README section.
- Register 2026-11-30-data-postgres-driver row 87.

Out: `Add`, `Attach`, `Remove`, `FindAsync`, `Entry`, saving, transactions, `AddDbContext` and context logging (epic
12); LINQ, `SqlDialect`, the SQL cache, projections (epic 13); DDL and `EnsureCreated` (epic 14); a public read-only
model API (`DbContext.Model`, `IEntityType`), `Ignore(...)`, constructor binding, value converters other than enum to
string, navigations (candidate rows or D3).

## 3. Design

### 3.1 The public surface

Names and shapes follow EF Core 10 so that porting is replacing `Microsoft.EntityFrameworkCore` with `Darkraise.Data`.
Every public type carries `[Experimental("DRDATA001")]` (G6) and XML documentation (R7).

```csharp
public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();          // decision 7 of the architecture spec

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Order>(order =>
        {
            order.ToTable("orders", "sales");
            order.HasKey(o => new { o.CustomerId, o.Number });
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
            order.Property(o => o.Review).IsRequired(false);      // named: a nullable enum (architecture decision 11)
            order.Property(o => o.Note).HasColumnName("note").HasColumnType("varchar(200)");
            order.Property(o => o.CreatedAt).HasDefaultValueSql("now()");
            order.HasIndex(o => o.Placed).IsUnique();
        });
    }
}

var options = new DbContextOptionsBuilder<AppDb>().UsePostgres(connectionString).Options;
await using var db = new AppDb(options);
```

- `DbContext(DbContextOptions options)` takes the non-generic base, as EF Core does, so a derived context may pass
  `DbContextOptions<Base>`. It is the only constructor in this epic: a parameterless one arrives with `OnConfiguring`
  in epic 12 (architecture §3.15 row 12). Options built with no `Use<Provider>` call have no provider; any operation
  that needs the model then throws `InvalidOperationException` naming `UsePostgres`.
- In this epic no public member needs the model. The operations that do are two internal accessors, the context's
  model and a set's entity type, which tests call now and epics 12 to 14 call from `Add`, queries and `Database`.
  "The first operation that needs the model" below means the first call of either.
- `DbContext.Set<T>()` creates the context's set on first call and returns it afterwards; it never builds or reads the
  model (architecture §3.5, §3.14). `T` is annotated `PublicProperties | PublicParameterlessConstructor`, as on
  `DbSet<T>`, `ModelBuilder.Entity<T>()` and `EntityTypeBuilder<T>`.
- `DbContext` implements `IAsyncDisposable` and `IDisposable`; disposal marks it disposed (epic 12 adds what it
  returns). An operation on a disposed context throws `ObjectDisposedException`.
- `ModelBuilder.Entity<T>()` and `Entity<T>(Action<EntityTypeBuilder<T>>)`; `EntityTypeBuilder<T>`: `ToTable(name)`,
  `ToTable(name, schema)`, `HasKey(Expression<Func<T, object?>>)` (one member or an anonymous type of members, in
  order), `Property<TProperty>(Expression<Func<T, TProperty>>)`, `HasIndex(Expression<Func<T, object?>>)`;
  `PropertyBuilder<TProperty>`: `HasColumnName`, `HasColumnType`, `IsRequired(bool = true)`, `HasMaxLength(int)`,
  `HasDefaultValueSql(string)`, `HasConversion<TProvider>()` (only `string` on an enum property), `ValueGeneratedNever`,
  `ValueGeneratedOnAdd`, `ValueGeneratedOnAddOrUpdate`; `IndexBuilder`: `IsUnique(bool = true)`, `HasDatabaseName`.
  Builders return `this` for chaining.
- A builder lambda must be a member access on the lambda's parameter (`o => o.Status`) or an anonymous type of such
  accesses; anything else throws `ArgumentException` naming the expression, when `OnModelCreating` calls the builder.
- A runtime model, its entity types and properties are internal in this epic. Tests and later epics reach them through
  `InternalsVisibleTo`.

### 3.2 Which entity types and properties are mapped

- **Entity types:** the type of each public instance `DbSet<…>` property of the options' `TContext` (discovery,
  architecture §3.5: one `PropertyInfo.GetValue` per set property per model built), and each type `OnModelCreating`
  names with `Entity<T>()`. An entity type must be a non-abstract class with a public parameterless constructor;
  instances are created with `Activator.CreateInstance<T>()`.
- **Properties:** every public instance property that has a getter and a setter of any accessibility (`init`
  included), is not an indexer and does not carry `[NotMapped]`. A property with no setter is not mapped (decision 6).
- **Types:** the R19 types (R15's scalars and their nullable forms) and enums. An enum is stored as its underlying
  integer by default, widened to the next `ScalarKind` that holds it losslessly (`byte`, `sbyte`, `short` as
  `Int16`; `ushort`, `int` as `Int32`; `uint`, `long` as `Int64`); an enum over `ulong` fails. `HasConversion<string>()`
  stores an enum as its member name, written with `Enum.GetName` and read with `Enum.Parse<TEnum>` (or the nullable
  form), both through the property builder's statically typed `TProperty`; a name in a row that is no member of the
  enum throws `InvalidOperationException` naming the entity, the property and the text read.
- **Nullable enums** must be named with `Property(e => e.X)` (architecture decision 11); the property builder's
  generic call supplies the type the binder needs.

### 3.3 Conventions, annotations and fluent configuration

Precedence, as in EF Core: fluent beats annotation beats convention, per facet.

| Facet | Convention | Annotation | Fluent |
|---|---|---|---|
| Table | the set property's name; for a type named only by `Entity<T>()`, the type's name; no schema | `[Table(Name, Schema =)]` | `ToTable` |
| Column | the property's name | `[Column(Name, TypeName =)]` (`Order` ignored) | `HasColumnName`, `HasColumnType` |
| Key | a property named `Id` or `<TypeName>Id`, compared ignoring case as EF Core does | `[Key]` on exactly one property | `HasKey`, composite in the order given |
| Nullability | value types by `Nullable<T>`; reference types by their nullable annotation (`NullabilityInfoContext`, read once per property at the build); key columns are never nullable | `[Required]` | `IsRequired(bool)` |
| Length | none | `[MaxLength(n)]` on `string` or `byte[]` | `HasMaxLength` |
| Generation | a single-column key of `short`, `int` or `long` is generated on add | `[DatabaseGenerated(None \| Identity \| Computed)]` | `ValueGenerated…` |
| Default | none | — | `HasDefaultValueSql` |
| Index | none | — | `HasIndex`, `IsUnique`, `HasDatabaseName`; name `IX_<table>_<column>_…` by default |

The model records each facet; what a generated or defaulted column means at save time is epic 12's, and the DDL epic
14's. A `[Key]` on two properties without `HasKey` fails, as in EF Core.

**Store types.** Each property gets a store type: `HasColumnType` or `[Column(TypeName =)]` verbatim, otherwise the
provider's mapping for its kind and length. PostgreSQL's:

| Kind | Store type | Kind | Store type |
|---|---|---|---|
| Boolean | `boolean` | Bytes | `bytea` |
| Int16 | `smallint` | Guid | `uuid` |
| Int32 | `integer` | DateOnly | `date` |
| Int64 | `bigint` | TimeOnly | `time without time zone` |
| Single | `real` | DateTime | `timestamp with time zone` |
| Double | `double precision` | DateTimeOffset | `timestamp with time zone` |
| Decimal | `numeric` | TimeSpan | `interval` |
| String | `text`; `character varying(n)` with a length | enum as string | as String |

These match Npgsql's EF Core provider 10 defaults; what the dialect casts on the wire when a column's store type is not
its kind's written type is epic 13's (architecture §3.15 row 13).

### 3.4 Startup failures

The model is built by the first operation that needs it (architecture §3.14). Every failure below throws
`InvalidOperationException` whose message names the context type, the entity type and, where one is at fault, the
property, plus the fix; a failed build is not kept, so the next use fails the same way.

- no public parameterless constructor, or an abstract entity type;
- a mapped property of an unsupported type (the message suggests `[NotMapped]`), including an enum over `ulong`;
- a nullable enum property not named with `Property(...)` (architecture decision 11; the message shows the call);
- no key, `[Key]` on several properties without `HasKey`, or `HasKey` naming an unmapped or nullable-annotated
  property;
- `HasMaxLength` on a type other than `string` or `byte[]`; `HasConversion<string>()` on a non-enum property, or any
  `HasConversion` type other than `string`;
- two properties mapped to the same column of one table, or two entity types mapped to the same table;
- a set property whose getter returns null (architecture decision 7; the message names both fixes);
- options whose `TContext` is neither the context's runtime type nor a base of it.

An operation that needs a model from inside `OnModelCreating` or a set getter of that model's build, on any context
in the same asynchronous flow, throws instead of waiting on its own build (§3.15 row 11): the build marks its key in
an `AsyncLocal` set for its duration. Using a set whose entity type is not in the closed model throws naming the type
and both ways to add it.

### 3.5 Typed accessors, snapshots and keys

Built once per model, from the spike's design (programme spec §12):

- **Column binders.** One sealed generic class per kind and form (non-nullable, nullable, enum over each underlying
  width, nullable enum, enum as string), each holding the property's `Func<TEntity, TProperty>` and
  `Action<TEntity, TProperty>` made with `MethodInfo.CreateDelegate<T>()`. A binder reads its column from a
  `RowReader` into the entity, adds the property to a `ParameterWriter` (`AddNull(kind)` for null), reads the property
  into a `ScalarValue`, and compares the property with a `ScalarValue`. Binders are created by a switch on
  `ScalarKind` inside generic code over the entity type, so no runtime `Type` becomes generic code (G1).
- **Materializer.** For one entity type and a column-ordinal map, creates the entity and runs each binder. The ordinal
  map comes from the reader's field names once per result (`GetOrdinal`), not per row.
- **`ScalarValue`** (internal, `Darkraise.Data.Metadata`): a readonly struct of the kind, a 16-byte payload and one
  object field (`string`, `byte[]`), with `IEquatable<ScalarValue>` and a hash code. Equality follows each type's own
  `Equals` (so `1.0m` equals `1.00m`, a `DateTime`'s `Kind` is ignored, `NaN` equals `NaN`), except `byte[]`, compared
  by content. Null is its own value per kind.
- **Snapshot and comparison.** A snapshot is one `ScalarValue[]` in property order; a `byte[]` value is copied into it,
  so a change made in place is detected. Comparison returns which properties differ from the snapshot, as a bit set
  over property indexes.
- **Key accessors.** A key is one `ScalarValue` for a single-column key, or an internal `CompositeKey` struct over a
  `ScalarValue[]` in `HasKey` order, both usable as dictionary keys. A key read from an entity equals the key read from
  a row holding the same values.

No per-row path (materializing, writing parameters, snapshotting, comparing, extracting a key) boxes an R19 value or
calls `PropertyInfo.GetValue` or `SetValue` (R2, R17); allocation is the entity, the strings and arrays a row carries,
the snapshot array and, for a composite key, its array.

### 3.6 The model table and options

- `DbContextOptions` holds a provider and nothing expensive (architecture §3.14). `UsePostgres(string)` finds or creates
  the process-wide `PostgresSource` for that exact string; `UsePostgres(PostgresSource)` takes the application's.
- The model table is a static in `Darkraise.Data`, keyed by (context runtime type, options' `TContext`, provider model
  key) (decision 7). The PostgreSQL provider's model key is its type: no option of it changes type mapping yet.
- Concurrent first uses of one key wait for one build; `OnModelCreating` runs once per key on the context that started
  the build, and the model keeps no reference to that context.
- Constructing a context runs no reflection and no model work (architecture §3.14).

### 3.7 Guards, NativeAOT and the README

- G3's allow list gains one entry: the internal type `Darkraise.Data.SetDiscovery`, which reads the set properties
  (`PropertyInfo.GetValue`, once per set property per model built). G4's list stays empty. G5's layer table holds for the new namespaces; the layer table and
  its row for `Providers.Postgres` are unchanged.
- The data test app (`tests/Darkraise.Data.AotTests`) gains server-less model checks — build a model covering every
  R19 kind and form, materialize rows from a test `RowReader`, snapshot, compare, extract keys, and hit each startup
  failure of §3.4 that the trimmer could affect (discovery, nullable enum, nullability) — which run with no server
  announced, so the win-x64 dispatch executes them (decision 4). Server behaviour tests materialize rows the
  PostgreSQL driver reads from every announced server.
- `src/Darkraise/Data/README.md` gains a "Model" section: the sample above, the mapping rules of §3.2, the store-type
  table, the startup failures, and the new G3 entry in its rules table.

### 3.8 Register row 87

`BehaviourSuiteTests` `Idle_rule_cases` does not finish within 60 s on postgres-14 and postgres-18 in Debug. The first
step is a root-cause investigation (dforge:systematic-debugging); the fix makes the test finish within its bound in
Debug without weakening what it asserts. If the cause is outside the test and the driver (the host, the runner), the
row is answered with that evidence instead.

### 3.9 Delivery and testing

One plan on `feat/data-entity-model`, executed inline. Tasks are verified with filtered `tools/test.sh --project core`
runs under the memory cap, and with the database containers (`tools/data/servers.py up`) for behaviour tests. The
first task builds the binders for every kind and the named nullable enum binder inside `Darkraise.dll` and runs them
in the NativeAOT data test app on linux-x64 before the rest of the model is built on them. The branch is pushed once
at the end for the pool run (portable suite, `data` and `data-aot`, the NativeAOT publishes), and `ci.yml` is
dispatched with `windows=true aot=true` (decision 4).

## Acceptance

A1. [test, high] Under NativeAOT on linux-x64, the data test app builds the model of a context whose entities cover every R19 kind in its plain and nullable form, an enum over each supported underlying width, a named nullable enum and an enum stored as text, and its server-less checks materialize, snapshot, compare and key those entities correctly with no server announced.
A2. [test, high] Against postgres-14 and postgres-18, behaviour tests under the JIT and in the NativeAOT app read rows through the PostgreSQL driver into entities of that model whose every property equals the value inserted, nulls included.
A3. [test, neg, high] Publishing the data test app with NativeAOT for linux-x64 (and for win-x64 on the dispatch of A23) reports zero trim and AOT warnings with the model code included.
A4. [test, neg, high] In a Release build, materializing 1,000 rows of an entity holding every R19 kind, writing its properties as parameters, snapshotting it, comparing it with its snapshot and extracting its key allocate nothing beyond the entities, the strings and arrays the rows carry, the snapshot arrays and composite-key arrays.
A5. [test, high] `ScalarValue` round-trips every R19 kind and null exactly; its equality follows each type's `Equals` except `byte[]`, compared by content; equal values have equal hash codes.
A6. [test, high] Changing any one mapped property of a snapshotted entity, a `byte[]` changed in place included, makes the comparison report that property and no other; an unchanged entity reports none.
A7. [test, high] A single-column or composite key read from an entity equals the key read from a row with the same values, follows `HasKey` order, and finds the entity when used as a dictionary key.
A8. [test, high] Conventions map as §3.3 says: table from the set property's name or the type's name, column from the property's name, key `Id` or `<TypeName>Id` ignoring case, nullability from `Nullable<T>` and nullable annotations, key columns not nullable, and a single integer key generated on add.
A9. [test, medium] A property with no setter is not mapped and does not fail the build; private, protected and `init` setters are mapped. Q: accept that a get-only auto-property is silently unmapped (porting guide says add `private set;`), or fail at startup when one has a compiler backing field (needs `NonPublicFields` on the entity annotation)?
A10. [test, high] Each annotation of R18 (`[Table]` with schema, `[Column]` with type name, `[Key]`, `[Required]`, `[MaxLength]`, `[NotMapped]`, `[DatabaseGenerated]` with each option) maps as §3.3 says, and fluent configuration beats annotation, which beats convention, facet by facet.
A11. [test, high] Each fluent call of R18 and §3.1 (`ToTable`, composite `HasKey`, `HasColumnName`, `HasColumnType`, `IsRequired`, `HasMaxLength`, `HasDefaultValueSql`, `HasConversion<string>()`, `HasIndex`, `IsUnique`, `HasDatabaseName`, the `ValueGenerated…` calls) is recorded in the model.
A12. [test, high] Store types follow §3.3's PostgreSQL table: each kind's default, `character varying(n)` for a string with a length, an enum's underlying integer type, `text` for an enum stored as a string, and a configured type verbatim.
A13. [test, neg, high] Each startup failure of §3.4 throws `InvalidOperationException` at the first operation that needs the model, naming the context type, the entity type, the property where one is at fault, and the fix; the next use throws the same.
A14. [test, neg, high] A builder lambda that is not a member access on its parameter (or an anonymous type of them) throws `ArgumentException` naming the expression.
A15. [test, medium] A context type given `DbContextOptions<BaseContext>` discovers only `BaseContext`'s sets; the same runtime type given `DbContextOptions<TheType>` gets a second model with its own sets, and neither depends on which was built first. Q: key the model by the options' `TContext` too (decision 7), or throw when one runtime type meets a second `TContext`?
A16. [test, high] Under concurrent first use from 16 threads, `OnModelCreating` runs once per model key and every context gets the same model; constructing a context runs no set getter and no `OnModelCreating`.
A17. [test, neg, high] An operation that needs the model from inside `OnModelCreating` or a set getter of the building context throws `InvalidOperationException` within 5 s instead of waiting on its own build.
A18. [test, neg, high] Using a set whose entity type is not in the closed model throws `InvalidOperationException` naming the type and both ways to add it; an operation on a disposed context throws `ObjectDisposedException`; a context with no provider throws naming `UsePostgres`.
A19. [test, high] `UsePostgres(string)` given equal strings returns options sharing one `PostgresSource`; `UsePostgres(source)` uses the application's source.
A20. [test, neg, high] The data guard tests pass with the new types: G3's allow list holds exactly one new entry, the set discovery type, with its reason; G4's list is empty; G1, G5 and G6 report nothing; the core build stays warning-free.
A21. [demo, high] `src/Darkraise/Data/README.md` has a Model section with the sample, the mapping rules, the store-type table, the startup failures and the G3 entry.
A22. [test, high] `Idle_rule_cases` passes on postgres-14 and postgres-18 in a Debug build run by `tools/test.sh --project core`, with its assertions unchanged, or register row 87 is answered with evidence that the cause lies outside the test and the driver.
A23. [test, high] The pushed branch's last commit passes the pool run (portable suite, `data` and `data-aot` with equal counts, the NativeAOT publishes); a `ci.yml` dispatch with `windows=true aot=true` runs the data test app's server-less checks green on win-x64, or, when GitHub refuses hosted runners, register 2026-11-29-data-aot-test-app row 6 stays deferred with that run's id.

## Riskiest assumption

That the typed binders — above all the named nullable enum binder and the enum-as-string binder, which must turn an
integer or a name into `TProperty` without naming the enum type — run under NativeAOT when `Darkraise.dll` builds them
at first use from generic code over the entity type.

Evidence, 2026-12-02 (scratch probe, `dotnet publish -c Release -r linux-x64` with `PublishAot`, .NET SDK 10.0.404):
`MethodInfo.CreateDelegate` gives working typed delegates for public, private, protected and `init` setters; a
non-nullable enum binds as `Action<T, int>`; a nullable enum named through a generic `Expression<Func<T, TProperty>>`
call binds as `Action<T, TProperty>` and round-trips a value and null; `NullabilityInfoContext` reads `string`,
`string?` and `int?` as under the JIT, with no `NullabilityInfoContextSupport` switch; zero trim or AOT warnings. The
earlier spike runs (46173130088 and the two before it) showed set discovery through a getter and typed materializing.

Not yet shown: the conversion from an integer to a `TProperty` that is `Nullable<TEnum>` without naming `TEnum`
(either `Unsafe.As` over the layout-identical `Nullable` of the underlying type, or a `Property` overload over
`TEnum?` constrained to `struct, Enum` that names it), `Enum.Parse` for the string form, and any of it on Windows —
unverified — the plan's first task verifies it on linux-x64, and the end-of-epic dispatch on win-x64.
