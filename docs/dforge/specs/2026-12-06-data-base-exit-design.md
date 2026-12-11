# Data base exit: sample app and EF Core porting guide — design

**Written 2026-12-06.** Data programme epic 15 (`docs/dforge/registers/2026-11-28-data-programme.md` row 15; programme
spec `docs/dforge/specs/2026-11-28-data-module-design.md` R28 and stage D2's exit), on the module as merged into
`master` at 3779eee8d (epics 10 to 14). darkraise-framework branch `feat/data-base-exit` in `../darkraise-framework-ef`.
Requirement register: `docs/dforge/registers/2026-12-06-data-base-exit.md`.

**Execution strategy:** sequential — inline execution

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-06).

1. **Process.** Full dforge flow, no fast-mode offer (owner, 2026-11-29: every data epic takes the full flow).
2. **What "each EF Core API" covers.** Asked: a fixed list of the EF Core 10.0.15 types an app touches, every public
   member of each enumerated from the EF Core assembly and checked by a test; feature topics written by hand with
   nothing checking completeness; or the whole public surface of EF Core and its Relational assembly. Answer:
   **"Everyday types, checked (Recommended)"**. The list is §3.3's.
3. **The sample's form.** Asked: a self-checking walkthrough that runs its scenarios in order and exits non-zero on a
   wrong result; an interactive CLI tool driven by a command script in CI; or both. Answer: **"Self-checking
   walkthrough (Recommended)"**.
4. **The Windows leg.** Asked, given that hosted Windows runners work again (the win-x64 AOT leg of run 47492746750
   passed on 2026-12-05) and `windows-latest` ships PostgreSQL 17.12 installed and stopped: start it in the
   `windows=true` job and run the sample, the NativeAOT data test app and the `Category=Database` tests against it; the
   sample only; or the sample now and the suites in a later sweep. Answer: **"Sample plus data suites
   (Recommended)"**. MySQL and SQL Server on Windows stay with their provider epics.
5. **Open review findings of epics 11 to 14** (about 35 data-owned rows). Asked: a separate sweep epic, fold them in,
   or only the possible correctness bugs. Answer: **"Separate sweep epic (Recommended)"**. This epic adds the
   programme register row (§3.9) and fixes none of them.
6. **How the guide is checked against EF Core.** Asked: a tool under `tools/data` that writes a committed inventory of
   EF Core's members, read by a guard in `Darkraise.Tests`; the guard loading EF Core itself on every run; or a check
   of the Darkraise side only. Answer: **"Committed inventory (Recommended)"**.
7. **Ruled without asking (conventional defaults).** The guide lives beside the module README as
   `src/Darkraise/Data/PORTING.md`; the sample is `samples/Darkraise.Data.Sample` with the executable
   `darkraise-data-sample`; the sample takes a connection string, as an application does, and CI builds it from the
   servers file; the sample owns its database through `ManageDatabase()`, so it never touches the tables the
   behaviour suite uses; "R8's PostgreSQL rows are recorded" means one `bench=true` dispatch of `data.postgres.*` on
   this branch whose ledger line is kept, with no gate (gating is epic 29, R42).

8. **What "supported" means in programme §3** ("the sample app uses only those"). Asked at the spec review: read it
   as offered (a `supported` or `different` row), one inventory line per overload, or `supported` with a
   missing-overloads note. Answer: **"Supported or different (Recommended)"**: the sample may use members whose row is
   `supported`, `different` or `darkraise-only`, never `unsupported`; recorded as a dated note under programme §3.
9. **Pushes before the epic's end.** Asked at the spec review, against the standing rule that CI runs once per epic
   at its end: push after the first task for the Windows verification dispatch and later the benchmark dispatch,
   cancelling the push runs of intermediate commits; midway; or no early run. Answer: **"After the first task
   (Recommended)"**.

Early CI: first — consented 2026-12-06

Finish: merge

Worktree: in-place

## 1. Goal

Close stage D2: an application built the way the programme intends (an entity model, a context registered with the
container, LINQ, raw SQL, schema creation) runs as a NativeAOT binary on win-x64 and linux-x64 against PostgreSQL in
CI; a developer with EF Core code can see, member by member, what carries over; and the PostgreSQL benchmark rows
have a recorded Darkraise side.

## 2. Scope

In: the sample app (§3.1), the porting guide (§3.2), the EF Core inventory and its tool (§3.3), the guard tests
(§3.4), the sample in the push job (§3.5), PostgreSQL on the Windows dispatch (§3.6), the benchmark record (§3.7),
documentation (§3.8) and the register rows this epic closes or opens (§3.9).

Out: any new feature or public API (a gap the guide or the sample finds is a guide row marked unsupported, or a
register row; a defect the sample or the benchmark run exposes is fixed here, test first, under gate 9); the open review findings of epics 11 to 14 (Decision
5); MySQL and SQL Server on Windows; gating any benchmark row; the tagged release that ships the module marked
experimental (the owner's, D2's exit row).

## 3. Design

### 3.1 The sample app

`samples/Darkraise.Data.Sample/` (`net10.0`, `OutputType Exe`, `AssemblyName darkraise-data-sample`, `PublishAot`,
`IsAotCompatible`, `InvariantGlobalization`, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`,
`NoWarn DRDATA001`), referencing `src/Darkraise` only, added to the solution's `/samples/` folder. Its files:

| File | Holds |
|---|---|
| `Program.cs` | arguments, the container, the scenario loop, exit codes |
| `CatalogueContext.cs` | the context: two sets, `OnModelCreating` with the fluent configuration |
| `Book.cs`, `Member.cs` | the entity types |
| `Rows.cs` | `GenreCount`, the row type of `SqlQuery<T>` (a class with a parameterless constructor and settable `Genre` and `Count`, `Count` a `long` since `count(*)` is `bigint` and an uncomposed read casts nothing), and `BookSummary`, the record of the projection |
| `Scenarios.cs` | one method per scenario, each checking its own result |
| `README.md` | how to run it against a local server, and where the guide is |

**The domain.** A book catalogue with no relationship between the two tables (relationships are D3): `Book` (identity
`long` key, unique `Isbn`, `Title`, `Author`, `Published` as `DateOnly`, `Price` as `decimal`, `Genre` as an enum,
`InStock`, `AddedAt` as `DateTimeOffset`) and `Member` (a `Guid` key generated by the client, `Name`, a nullable
`Email` with a unique index, `JoinedOn`). Data annotations and the fluent API are both used, each for what it does
best, so the guide can point at both. The seeded values are fixed literals (dates and times in whole microseconds at
offset zero, never the clock), so a value read back compares equal to the one written.

**Wiring.** `Program` builds a `ServiceContainer`, calls `AddDbContext<CatalogueContext>(o => o.UsePostgres(connection,
p => p.ManageDatabase()))`, and resolves a new context in a new scope for each scenario, as a request-scoped
application does. The logger stays the module's default (no `ISimpleLoggerFactory` registered), so the output holds
only the sample's lines. A transaction is held in `await using`, and each scenario's `finally` awaits
`context.DisposeAsync()` before the scope's `Dispose()` (`IServiceScope` has no asynchronous disposal, and a
synchronous `DbContext.Dispose()` returns before its connection is released), so no connection of a failed scenario
keeps the database in use when the next scenario or `cleanup` runs.

**Scenarios,** in order, each printing `ok <name>` or `FAIL <name>: <what was expected> / <what was read>`:

1. `schema` — `EnsureDeletedAsync` (a leftover database from a killed run goes), then `EnsureCreatedAsync` returns
   `true`.
2. `create` — `AddRange` of books and members, one `SaveChangesAsync`; every book has a generated key and every
   entry is `Unchanged`.
3. `read` — two `FindAsync` calls by one key in one context return the same instance; a second context's
   `FindAsync` returns an equal book; `FirstOrDefaultAsync` by `Isbn` finds it.
4. `query` — `Where` with a captured variable, `OrderBy`/`ThenByDescending`, `Skip`/`Take`, `CountAsync`,
   `AnyAsync`, `SumAsync`, a `string.StartsWith` filter and `AsNoTracking`, each compared with the same query run by
   LINQ to Objects over the seeded list; every ordering is by non-text columns only (`Published`, `Price`, the key),
   so no server collation can change the order.
5. `projection` — `Select` into `BookSummary`'s constructor (the zero-warning form, architecture decision 3) and
   `ToListAsync`.
6. `update` — change a tracked book, `SaveChangesAsync` writes one row; `Update` of a detached member; the change is
   read back by a new context.
7. `delete` — `Remove` and `SaveChangesAsync`; `AnyAsync` no longer finds the row.
8. `raw-sql` — `FromSql` with a hole, composed with `Where` and `OrderBy`; `SqlQuery<GenreCount>` over a `GROUP BY`
   text, compared as a set; `ExecuteSqlAsync` returns the rows it changed.
9. `transaction` — `BeginTransactionAsync`, a save, `RollbackAsync`: the row is absent afterwards; then a save inside
   `CreateExecutionStrategy().ExecuteAsync` with a committed transaction is present.
10. `constraint` — a second book with an existing `Isbn` makes `SaveChangesAsync` throw `DbUpdateException`, the
    entry stays `Added`, and the context still saves a valid book after the failed one is detached (`Entry(book).State = Detached`).
11. `cleanup` — `EnsureDeletedAsync` returns `true`, and a second call returns `false`.

The run ends with `<n> scenarios passed` and exit code 0. A failed check prints its `FAIL` line, runs `cleanup` (its
own failure printed, never masking the first) and exits 1. An exception a scenario does not expect prints
`FAIL <name>: <exception type>: <message>` without a stack trace and exits 1 after `cleanup` is attempted. A
`DatabaseServerException` adds its `SqlState` to the line, so a refused `DROP DATABASE` (55006) names itself.

**Arguments.** `darkraise-data-sample [--connection <string>]`; with no argument the variable
`DARKRAISE_SAMPLE_CONNECTION` is read. Neither given: usage on standard error, exit 2, no connection opened. The
sample never prints the connection string (it holds a password).

### 3.2 The porting guide

`src/Darkraise/Data/PORTING.md`, linked from the module README's first section. Its parts:

1. **Moving an app.** The steps for an EF Core 10 app on Npgsql: drop the packages and keep the `Darkraise`
   reference; the namespaces (`Microsoft.EntityFrameworkCore` → `Darkraise.Data`, `.ChangeTracking`,
   `.Metadata.Builders`); `UseNpgsql` → `UsePostgres` and its connection-string differences; `OnConfiguring` → options
   passed to the constructor or registered with `AddDbContext` (context saving register row 9, shown as a before and
   after); `AddDbContext` on `IServiceCollection` → `DataRegistration.AddDbContext` on `IServiceRegistry`, whose
   scopes have no `CreateAsyncScope` (dispose the context with `DisposeAsync` before the scope); every
   synchronous call → its asynchronous form; migrations → `EnsureCreatedAsync` until stage D7; NativeAOT: projections
   into constructors or records publish with no warning, anonymous types raise IL2026 (architecture decision 3);
   Npgsql's model extensions (`NpgsqlModelBuilderExtensions` and its property, entity type and index siblings) and
   `RelationalModelBuilderExtensions` are outside the tables, and the part says what replaces each that the base
   offers.
2. **Behaviour that differs.** One paragraph per carried note, each linking its type row: the LINQ queries epic's
   (programme register row 15's note: terminal operators not offered, synchronous execution, every constant a
   parameter and the generic plan, narrowing conversions, text enums, stream retries, the differences from LINQ to
   Objects of that spec's §3.6), the raw SQL epic's (the same note's raw SQL list), and the entity model's (register
   row 13: composite keys and indexes by anonymous-type lambda raise IL2026, `[StringLength]`, `[ForeignKey]` and
   `[InverseProperty]` not read, get-only auto-properties need a private setter).
3. **The API tables,** under one `## API tables` heading: one `###` section per inventory type, headed by the type's
   full EF Core name as the inventory writes it, in a code span, holding one table:

   `| EF Core | Status | Darkraise | Note |`

   `EF Core` is the member name as the inventory writes it, in a code span; `Status` is `supported`, `different` or
   `unsupported`; `Darkraise` names the counterpart in a code span as `Type.Member` (a type with generic parameters
   written as in C#, `DbSet<TEntity>.AddAsync`; a constructor `Type..ctor`), several separated by `, `, or `-`; `Note`
   says what differs (required on `different`), or for `unsupported` the way around it when there is one. `supported`
   means same name, same arguments, same behaviour as far as the base scope goes; anything else is `different`. An
   attribute type's section holds one row whose `EF Core` cell is the attribute's short name in brackets (`[Key]`); a
   `supported` attribute row's `Darkraise` cell is the literal `same attribute` (the module reads the BCL attribute
   itself); a `different` row of an attribute the module reads keeps `same attribute` and says in its note what is not
   read (`[Column]`'s `Order`); a `different` row of an attribute it does not read names the fluent member that
   replaces it.
4. **Darkraise only,** a `## Darkraise only` heading with one table of the same shape, status `darkraise-only` (valid
   here and only here), `EF Core` cell `-`, for public members with no counterpart among the inventory's members:
   `DatabaseServerException.SqlState` (its note names Npgsql's `PostgresException.SqlState`), and any other driver
   member the guide or the sample names. Members with an inventory counterpart are `different` rows there instead:
   `UseAdminDatabase` → `PostgresContextOptionsBuilder.ManageDatabase` (also the opt-in without which the ensure
   operations do not create or drop the database), `EnableRetryOnFailure` →
   `DbContextOptionsBuilder<TContext>.EnableRetryOnFailure`, `UseLoggerFactory` →
   `DbContextOptionsBuilder<TContext>.UseLogger`.

### 3.3 The EF Core inventory

`tools/data/efcore-inventory/` holds a console project (`EfCoreInventory.csproj`, `net10.0`, not in the solution, not
built by CI) referencing `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational` 10.0.15 and
`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4 directly, the versions `tools/benchmarks/efcore/EfCoreBench.csproj`
pins (Relational directly, so it is not the lower version Npgsql's provider would pull in), and writes `tools/data/efcore-inventory.txt`:

- a first line `# EF Core 10.0.15, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4`;
- then, per type in the list below, sorted by full name, one line `<full type name>` followed by one line
  `<full type name>|<member>` per member, sorted ordinally.

A member is a public or protected constructor (written `.ctor`), method, property, event or field (enum values and
constants) declared on the type,
grouped by name (overloads share one line: a name whose overloads are not all `supported` is `different`, and its note
names the overloads that differ or are missing), leaving out: members marked `[Obsolete]` or
`[EditorBrowsable(EditorBrowsableState.Never)]`, accessors, explicit interface implementations, compiler-generated
members, nested types, and the members of `object` a type overrides. An attribute type gets its type line only.
Generic types are written as in C# (`Microsoft.EntityFrameworkCore.DbSet<TEntity>`).

The types:

| Namespace | Types |
|---|---|
| `Microsoft.EntityFrameworkCore` | `DbContext`, `DbSet<TEntity>`, `DbContextOptions`, `DbContextOptions<TContext>`, `DbContextOptionsBuilder`, `DbContextOptionsBuilder<TContext>`, `ModelBuilder`, `EntityState`, `EF`, `DbFunctionsExtensions`, `EntityFrameworkQueryableExtensions`, `RelationalQueryableExtensions`, `RelationalDatabaseFacadeExtensions`, `RelationalEntityTypeBuilderExtensions`, `RelationalPropertyBuilderExtensions`, `RelationalKeyBuilderExtensions`, `RelationalIndexBuilderExtensions`, `ExecutionStrategyExtensions`, `DbUpdateException`, `DbUpdateConcurrencyException`, `NpgsqlDbContextOptionsBuilderExtensions`, `NpgsqlDbFunctionsExtensions`; attributes `IndexAttribute`, `KeylessAttribute`, `PrimaryKeyAttribute`, `PrecisionAttribute`, `UnicodeAttribute`, `CommentAttribute`, `BackingFieldAttribute` |
| `Microsoft.EntityFrameworkCore.Infrastructure` | `DatabaseFacade` |
| `Microsoft.EntityFrameworkCore.ChangeTracking` | `ChangeTracker`, `EntityEntry`, `EntityEntry<TEntity>`, `PropertyEntry`, `PropertyValues` |
| `Microsoft.EntityFrameworkCore.Metadata.Builders` | `EntityTypeBuilder`, `EntityTypeBuilder<TEntity>`, `PropertyBuilder`, `PropertyBuilder<TProperty>`, `KeyBuilder`, `IndexBuilder`, `IndexBuilder<T>` |
| `Microsoft.EntityFrameworkCore.Storage` | `IDbContextTransaction`, `IExecutionStrategy` |
| `Microsoft.Extensions.DependencyInjection` | `EntityFrameworkServiceCollectionExtensions` |
| `Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure` | `NpgsqlDbContextOptionsBuilder` |
| `System.ComponentModel.DataAnnotations` (BCL, as EF Core reads them) | attributes `KeyAttribute`, `RequiredAttribute`, `MaxLengthAttribute`, `StringLengthAttribute`, `ConcurrencyCheckAttribute`, `TimestampAttribute` |
| `System.ComponentModel.DataAnnotations.Schema` (BCL) | attributes `ColumnAttribute`, `TableAttribute`, `NotMappedAttribute`, `DatabaseGeneratedAttribute`, `ForeignKeyAttribute`, `InversePropertyAttribute` |

The tool runs by hand (`dotnet run --project tools/data/efcore-inventory -- <output>`) when the pinned versions move;
`--check <file>` exits 1 when the file differs from what it would write. A type of the list the assemblies do not hold
fails the tool naming it, and so does a loaded EF Core, Relational or Npgsql provider assembly whose version is not
the header's.

### 3.4 Guard tests

`tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs` reads `tools/data/efcore-inventory.txt` and
`src/Darkraise/Data/PORTING.md` through `CallSiteCensus.RepositoryRoot()`, as the existing guards do, and the Darkraise assembly
through reflection over public types. It fails, naming every offender, when:

1. an inventory member or attribute type has no row under its type's section, or a section under `## API tables`
   has a row or the guide such a section that the inventory does not list (the `## Darkraise only` table is exempt);
2. a status is not `supported`, `different` or `unsupported` under `## API tables` or not `darkraise-only` under
   `## Darkraise only`, a `different` row has an empty note, or a `supported`, `different` or `darkraise-only` row has
   `-` in its Darkraise cell; `same attribute` is required on a `supported` row and accepted on a `different` row of
   the `System.ComponentModel.DataAnnotations` and `.Schema` attribute sections, and rejected anywhere else; a
   `darkraise-only` row whose `EF Core` cell is not `-`, or that names a member a `supported` or `different` row also
   names, fails;
3. a Darkraise cell other than `same attribute` names a type or member that is not public or protected (`protected internal` counts,
   `private protected` does not), as §3.3 defines a member and declared on the named type, in `Darkraise.Data`,
   `Darkraise.Data.ChangeTracking`, `Darkraise.Data.Metadata.Builders`, `Darkraise.Data.Drivers` or
   `Darkraise.Data.Drivers.Postgres` (so `DbContext.OnModelCreating`, protected on both sides, is a `supported` row);
4. a public or protected member, as §3.3 defines a member and declared on its type, of a public type in
   `Darkraise.Data`, `Darkraise.Data.ChangeTracking` or `Darkraise.Data.Metadata.Builders` is named by no
   `supported`, `different` or `darkraise-only` row;
5. the inventory's first line names versions other than those `tools/data/efcore-inventory/EfCoreInventory.csproj`
   and `tools/benchmarks/efcore/EfCoreBench.csproj` reference;
6. a project under `samples/` or `tests/` has a direct `PackageReference` to a `Microsoft.EntityFrameworkCore*` or
   `Npgsql*` package (`Darkraise.Tests` reaches EF Core 10.0.3 transitively through `Darkraise.Api`, which this rule
   leaves alone).

`tests/Darkraise.Tests/Data/Porting/SampleUsageTests.cs` references the sample project
(`ReferenceOutputAssembly="false"`), finds its build output as `PlatformFixture` finds its fixture, and reads the
assembly with `System.Reflection.Metadata`; it fails, naming each, when the sample uses a member of a
`Darkraise.Data*` type that no `supported`, `different` or `darkraise-only` row names, or puts on its types or their
members an attribute from `System.ComponentModel.DataAnnotations` or `.Schema` whose row is not `supported` or
`different`, or that has no row. A use is: a member reference whose parent is a
type reference, or a type specification decoded to its open generic type (`DbSet<Book>.Add` is `DbSet<TEntity>.Add`);
an accessor reference counted as its property or event (`get_Database` is `Database`); a custom attribute's
constructor counted as the attribute type; and each method definition that overrides a `Darkraise.Data*` member
(`OnModelCreating`), read from the sample's method implementations and virtual overrides. A second test runs the built sample
with no connection (exit 2, usage) and with a connection string to a closed local port (exit 1, a `FAIL schema:` line,
no stack trace), with a 60-second bound.

The driver namespaces `Darkraise.Data.Drivers` and `Darkraise.Data.Drivers.Postgres` are allowed in Darkraise cells
(rule 3) because the guide maps Npgsql's connection options and exceptions there, but their members are not required
to have rows (rule 4): they map to ADO.NET, which is outside the inventory.

### 3.5 The sample in the push job

In `.github/workflows/portable-tests.yml`, beside the data test app (both run under the `database` input, so
`publish.yml` runs them too):

- **Publish the data sample** — before the servers start, with the data test app's publishes:
  `dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/data-sample" -m:2`.
  A trim or AOT warning fails it (`TreatWarningsAsErrors`).
- **Data sample (linux-x64)** — after `Data runs agree`, `if: !cancelled()` and both the publish and the servers
  steps succeeded; for each of `postgres-14` and `postgres-18`: the connection string from
  `python3 tools/data/servers.py connection --out <servers file> --database darkraise_sample <id>`, passed in
  `DARKRAISE_SAMPLE_CONNECTION` (never on the command line), then the binary run with a 5-minute bound; the step
  fails unless each run exits 0 and its last line is `11 scenarios passed`, and unless `psql` from the runner image,
  connected to `darkraise_test`, then finds no row in `select 1 from pg_database where datname = 'darkraise_sample'`;
  it appends each server's `ok`/`FAIL` lines to `$GITHUB_STEP_SUMMARY`.

The tool tests that pin these workflows' step names and order (`tools/tests/test_workflows.py`,
`test_data_ci_services_acceptance.py`, `test_data_aot_test_app_acceptance.py`, `test_aot_matrix_acceptance.py`) are
updated in the same change, with new tests for the new steps.

`servers.py connection` prints `Host=…;Port=…;Username=…;Password=…;Database=…;SSL Mode=VerifyFull;Root
Certificate=<ca>` for a PostgreSQL entry of the servers file, and exits 1 naming the id when the file has no such
entry or the entry is not PostgreSQL.

### 3.6 PostgreSQL on the Windows dispatch

`servers.py` gains `native-up` and `native-down`, which build a throwaway cluster from an installed PostgreSQL's
binaries and never touch an installed server, its data directory or its service (the critic's finding: reconfiguring
the image's service would leave a developer's own PostgreSQL changed). `native-up --out <file> [--bin <dir>]
[--timeout <seconds>]`:

1. Takes the binaries from `--bin`, else `PGBIN` (the runner image sets it to PostgreSQL 17's `bin`); a missing
   `initdb`, `pg_ctl`, `pg_isready`, `psql`, `postgres` or `openssl` exits 1 naming it, before anything is written. The major
   version is read from `postgres --version`.
2. Refuses (exit 1, naming it and `native-down`) when the cluster directory `<file>.cluster` already exists.
3. Runs `initdb -D <file>.cluster -E UTF8 --locale=C -U darkraise --pwfile <a file holding the container's password,
   deleted after>`, as the current user, so every file belongs to the user that runs the server and the encoding is
   the containers' UTF-8.
4. Creates the test CA and server certificate with the existing `_certificates` into `<file>.certs`, and copies the
   repository's `pg_hba.native.conf` there as `pg_hba.conf`: `pg_hba.conf`'s role lines, then one `scram-sha-256` line
   for 127.0.0.1 and no `trust` line, since every local user reaches a cluster on the host (final review, security lens).
5. Appends to the cluster's own `postgresql.conf` `port` (a free loopback port the script finds by binding port 0),
   `listen_addresses = '127.0.0.1'`, `ssl = on`, `ssl_cert_file`, `ssl_key_file`, `hba_file`, the containers' WAL
   sizes and, off Windows, `unix_socket_directories` set to the cluster directory; starts it with
   `pg_ctl start -D <file>.cluster -l <file>.cluster/server.log`, its output not captured through pipes (the server
   would inherit them and `pg_ctl` never return); waits up to `--timeout` seconds (default 180) for `pg_isready`; on a
   timeout prints the last 50 lines of `server.log`.
6. With `PGCLIENTENCODING=UTF8`, connects as `darkraise`, creates `darkraise_test` (`ENCODING 'UTF8' TEMPLATE
   template0`) and runs `darkraise-roles.sql` in it; checks that `SHOW server_version` has the major version of step 1.
7. Writes a servers file with one entry, id `postgres-<major>`, provider `postgres`, version `<major>`, port, the CA
   and the roles, exactly as `up` writes a container's entry.

Every `initdb`, `pg_ctl`, `pg_isready` and `psql` call passes `-D <file>.cluster` or
`-h 127.0.0.1 -p <port> -U darkraise` explicitly and runs with every `PG*` variable removed from its environment, so
no call can reach an installed server through `PGDATA`, `PGHOST`, `PGPORT` or `PGUSER`. Any failure after step 3 stops
the cluster if it started and deletes `<file>.cluster` and `<file>.certs`; no servers
file is written. `native-down --out <file>` runs `pg_ctl stop -m fast` when the cluster's `postmaster.pid` exists, then deletes the
cluster, the certificates and the servers file; with nothing there it exits 0. While a `postmaster.pid` remains (the
stop failed, or no `pg_ctl` was found) the server may still run: it keeps all three and exits 1 (final review). Neither command needs Windows: off it
they work wherever the binaries are. The tool tests drive the refusals with fake binary directories, and run one real
`native-up`/`native-down` round trip against the Linux runner image's PostgreSQL binaries (version 16 under
`/usr/lib/postgresql/16/bin` on ubuntu-24.04: inference, checked on the first push), checking that nothing outside the
three paths changed; in CI that test fails, not skips, when no binaries are found.

The `windows` job of `ci.yml`: the existing **Data test app (no server)** step stays first and writes to
`test-results/data-aot-no-server`, suite `data-aot-no-server` (kept: it closes data AOT test app row 4, §3.9);
**Publish the data sample** (win-x64) runs beside the data test app's publish, before any server; then **Installed
server state** records the `postgresql-x64-17` service's state and start type and the hashes of the configuration
files in the installed `PGDATA`; **Start database server** (`id`, `if: ${{ !cancelled() && steps.build.outcome ==
'success' }}`, `python tools/data/servers.py native-up --out "${{ runner.temp }}/data-servers.json"`); **Data tests**
(`Darkraise.Tests` with `--filter-trait "Category=Database"`, `DARKRAISE_DATA_REQUIRE=postgres-17`, results in
`test-results/data`); **Data tests (NativeAOT)** (results in `test-results/data-aot`); **Data runs agree**
(`ci-summary.py --same-counts data=… data-aot=…`); **Data sample (win-x64)** (as §3.5, against `postgres-17`);
**Stop database server** (`if: always()`); and **Installed server unchanged**, which compares the state and hashes
with those recorded and fails on any difference. Each step after the server start carries
`if: ${{ !cancelled() && steps.<server step>.outcome == 'success' }}` plus the outcome of the publish it runs, as the
Linux steps do; paths are written `${{ runner.temp }}` as the job's existing PowerShell steps write them. The Summary
step adds `data-aot-no-server`, `data` and `data-aot` each when its directory exists. The tool test
`test_A10_no_step_of_the_job_sets_either_variable` (`tools/tests/test_data_aot_test_app_acceptance.py`) is narrowed to
the steps up to and including **Data test app (no server)**. The minimum test counts are the counts the first green
run reports, written into the steps.

### 3.7 The benchmark record

One dispatch on the pushed branch: `gh workflow run ci.yml --ref feat/data-base-exit -f bench=true -f
bench_rows='data.postgres.*'`. Every selected row must pass, since `ledger` refuses a failed row. A failed row is read
before anything else is done: a failure with no defect behind it (a runner fault, a timeout under load) gets one
re-dispatch; a defect gets a register row and is fixed in this epic test first (§2), or, if the fix is more than a
local change, is ruled by the owner before the ledger line is taken. The report's ledger line is appended to `tests/Darkraise.Benchmarks/results.jsonl`
with `run.py ledger`, and the README's pending-rows paragraph names the run. Benchmark register row 9 is closed with
each row's ratio; the bars of programme §3 are not applied (epic 29), and row 12's instability is quoted beside them.

### 3.8 Documentation

- `src/Darkraise/Data/README.md`: a pointer to `PORTING.md` and the sample in its opening section.
- `CLAUDE.md`: the sample under Tests & Samples, its publish and run line under Build Commands, the new Linux and
  Windows steps in the CI paragraph, `servers.py native-up|native-down|connection` in the data servers line (named as
  a throwaway cluster from installed binaries).
- `tests/Darkraise.Benchmarks/README.md`: §3.7's paragraph.

### 3.9 Register rows

Closed by this epic, each with its evidence: this epic's register rows 1 to 8; benchmark rows row 9; entity model
row 13; context saving row 9; data AOT test app rows 4 (the no-server Windows run) and 11 (python on the Windows
`PATH`, seen in the dispatch); PostgreSQL driver row 15 (TLS on SChannel and the macOS core suite, by the final
`windows=true macos=true` dispatch); programme row 5 as `done` (the Windows half of R10 has no provider dimension and
was met by run 46854945264, AOT test app register row 6). For PostgreSQL only: data AOT test app row 5 and CI services
row 4 keep `deferred` with a note that MySQL and SQL Server remain.

Opened: programme register row 31, "D2 sweep: open review findings of epics 11 to 14" (Decision 5), added with this
spec's commit.

### 3.10 Delivery

Branch `feat/data-base-exit`, cut from `master` at 3779eee8d. Gates of `docs/dforge/gates.md` at the end: 1 to 4
(always or programme paths), 5 (the push run), 6 (a `corpus=true` dispatch, owed because `.github/workflows/`
changes: `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true`), 8 (only if a public type is added under
`src/`: none is planned) and 9 (data review: `PORTING.md` and any defect fix under `src/Darkraise/Data/`); a defect
fix under a fuzz target's source paths owes that target a clean hour again under gate 4. Order: the Windows
verification dispatch first (the plan's first task, §Riskiest assumption); then the benchmark dispatch and its ledger
commit; then the commit that writes the Windows minimum counts; then one final push, at whose HEAD gate 5, gate 6 and
a `tools/ci-dispatch.sh windows=true macos=true` dispatch are read. Any later commit re-runs gate 5, and gate 6 and
the Windows dispatch too when it touches `.github/workflows/`.

## Acceptance

A1. [test, high] `dotnet publish` of the sample for linux-x64 and win-x64 with NativeAOT succeeds under `TreatWarningsAsErrors` with no trim or AOT warning.
A2. [test, high] In the push job, the published sample run against `postgres-14` and against `postgres-18` prints `ok` for schema, create, read, query, projection, update, delete, raw-sql, transaction, constraint and cleanup in that order, ends with `11 scenarios passed` and exits 0.
A3. [test, high] In a `windows=true` dispatch, the win-x64 sample does the same against the runner's PostgreSQL 17.
A4. [test, neg, high] The sample with no connection string exits 2 with usage on standard error and opens no connection; with a connection string to a closed port it exits 1 with a `FAIL schema:` line and no stack trace; neither run prints the connection string.
A5. [test, neg, high] After a run that exits 0, the `darkraise_sample` database does not exist: the CI step's query of `pg_database` finds no row.
A6. [test, neg, high] The guard fails, naming the member, when an inventory member, enum value or attribute type has no row under its type, or a section under `## API tables` has a row the inventory does not list; the `## Darkraise only` table is not held to the inventory.
A7. [test, neg, high] The guard fails when a status is not valid for its table, a different row has no note, or a supported, different or darkraise-only row names no Darkraise member; `same attribute` passes on a supported or different row of a BCL attribute section and fails elsewhere; a darkraise-only row with an EF Core name, or naming a member a supported or different row names, fails.
A8. [test, neg, high] The guard fails when a Darkraise cell names a type or member that is neither public nor protected in the allowed namespaces; the committed guide's `DbContext.OnModelCreating` row is `supported` and passes.
A9. [test, neg, high] The guard fails when a public or protected member of `Darkraise.Data`, `.ChangeTracking` or `.Metadata.Builders` is named by no `supported`, `different` or `darkraise-only` row.
A10. [test, neg, high] The guard fails when the sample uses a `Darkraise.Data*` member that no supported, different or darkraise-only row names, whether through a member reference on a generic instantiation, a property accessor or an override, or puts on its types or their members a data annotation whose row is unsupported or missing.
A11. [test, neg, high] The guard fails when the inventory's version line differs from the EF Core or Npgsql provider version either tool project references.
A12. [test, high] On the dev host at the branch's final commit, `dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt` exits 0, its output is quoted in the register row, and the inventory holds every type of §3.3's list.
A13. [demo, high] The guide's "Moving an app" part covers each step of §3.2 item 1, including the `OnConfiguring` before and after and the zero-warning projection forms.
A14. [demo, high] Every note carried by programme register row 15, entity model register row 13 and context saving register row 9 appears in the guide at the row or section of the API it concerns.
A15. [test, high] In a `windows=true` dispatch, `servers.py native-up` starts a throwaway PostgreSQL 17 cluster with TLS from the test CA, the repository's `pg_hba.native.conf` and the roles, and the `Category=Database` tests and the NativeAOT data test app pass against `postgres-17` with equal counts (`Data runs agree`).
A16. [test, neg, high] `native-up` with a binaries directory missing `initdb` exits 1 naming it and writes nothing; with an existing cluster directory it exits 1 and changes nothing; `native-down` with nothing to stop exits 0; `connection` exits 1 naming the id for a missing or non-PostgreSQL entry (tool tests).
A17. [test, high] The `windows=true` dispatch still runs the data test app with no server first, and it exits 0 with its server-less rows passed and two skipped results.
A18. [test, high] A `bench=true` dispatch with `bench_rows='data.postgres.*'` on the branch passes every selected row, and its ledger line is in `tests/Darkraise.Benchmarks/results.jsonl`.
A19. [test, neg, high] `src/Darkraise/Darkraise.csproj` gains no `PackageReference`, the core build gains no warning, and no project under `tests/` or `samples/` has a direct `PackageReference` to an EF Core or Npgsql package (guard rule 6).
A20. [test, high] In the final `windows=true macos=true` dispatch the tests under `Darkraise.Tests.Data` (`TlsTests` included) pass in the windows job's core suite and in the macos job; a failure outside the data module is recorded as a foreign register row and does not block.
A21. [test, neg, high] `native-up` changes nothing outside `<file>.cluster`, `<file>.certs` and the servers file, and `native-down` leaves none of the three behind: checked by the Linux tool test's real round trip, and in the Windows dispatch by **Installed server unchanged** (the installed service's state and its data directory's configuration hashes equal before and after).

## Riskiest assumption

That a throwaway cluster built from the Windows image's PostgreSQL 17 binaries serves the behaviour suite as the
containers do, and that .NET's TLS client on Windows (SChannel) validates its certificate. Server side: `initdb` and
`pg_ctl` run from the runner's administrator account (PostgreSQL refuses to run as an administrator but drops to a
restricted token on Windows), the repository's `pg_hba.native.conf` loads, `citext` comes from the installer's contrib modules, and `md5` passwords work. The main user meets a `scram-sha-256` line natively, as it does through Docker's published port; the restricted server process must read certificate files the
script wrote from an administrator process. Client side: `SslStream` with
`SSL Mode=VerifyFull` and a `Root Certificate` file has never run against a real server on Windows (PostgreSQL driver
register row 15). Suite side: no behaviour test assumes a Linux server (a path, a locale, a version string). Evidence
so far: the image's documentation (https://github.com/actions/runner-images/blob/main/images/windows/Windows2025-VS2026-Readme.md,
read 2026-12-06) lists PostgreSQL 17.12 under `C:\Program Files\PostgreSQL\17` with `PGBIN` set. The rest is
unverified — the plan's first task verifies it with a `windows=true` dispatch that runs `native-up`, then one TLS
behaviour test on its own (so a client failure is told apart from a server one), then the `Category=Database` tests,
before the sample or the guide is built.

## Critic findings

`.dforge/critic-2026-12-06-data-base-exit-design-report.md`: 0 Blocker, 3 High, 9 Medium, 6 Nit; every High and
Medium finding and every Nit is fixed in the text:

- High: guard rules 3 and 4 accepted only public members while the inventory holds protected ones — rules 3 and 4
  and A8, A9 now take protected members, and `OnModelCreating` is a `supported` row.
- High: gate 6 does apply (`.github/workflows/` changes) — §3.10 lists gates 6 and 9.
- High: `native-up` reconfigured the installed server for good — §3.6 now builds a throwaway cluster; A21 added.
- Medium: encoding of `psql` and the database — `initdb -E UTF8`, `PGCLIENTENCODING=UTF8`, `TEMPLATE template0`.
- Medium: the service account's access to the certificate files — the cluster runs as the current user; the server
  log's tail is printed on a failed start.
- Medium: the Windows TLS client unverified — added to the riskiest assumption, with a TLS test run alone first.
- Medium: Windows result directories — named `data-aot-none`, `data`, `data-aot`.
- Medium: cleanup after a failed scenario — scopes and transactions disposed in a `finally`; SQLSTATE printed.
- Medium: "without a round trip" not observable — the claim is dropped.
- Medium: sample usage read from member references only — §3.4 defines type specifications, accessors, attributes
  and overrides; A10 extended.
- Medium: §3.7 against §2 and failed rows — §2 allows defect fixes; §3.7 defines the outcome of a failed row.
- Medium: A5's leftover-database case untested — the clause is removed from A5 (the `schema` scenario still drops a
  leftover first).
- Nits: the server version is checked; a failed `native-up` cleans up; the connection string goes in the
  environment; the sample's lines reach the step summary; the overload rule is stated; the Windows steps carry `if:`
  conditions.

## Review rulings

Fable, round 1 (`.dforge/spec-review-2026-12-06-data-base-exit-design-1-report.md`): 20 rulings, 2 undecided, open 0
Blocker and 1 High (its own, closed by the attribute, Darkraise-only and driver-namespace rulings), every one applied:

- Critic High 1, 2 and 3: the answers hold.
- A12: the inventory `--check` runs by hand on the dev host at the final commit; A12 raised to high.
- A20: the final dispatch is `windows=true macos=true`; A20 raised to high; driver register row 15 joins §3.9.
- Attribute rows: `[Key]` in the EF Core cell, `same attribute` on a supported attribute row.
- Darkraise-only rows: a fourth status `darkraise-only`, only under `## Darkraise only`, exempt from the inventory.
- `Darkraise.Data.Drivers` joins rule 3's namespaces; `DatabaseServerException.SqlState` is a darkraise-only row.
- Member definition: fields (enum values, constants) are members; rules 3 and 4 use §3.3's definition; `Type..ctor`.
- A19: no direct EF Core or Npgsql `PackageReference` under `tests/` or `samples/` (guard rule 6).
- Windows steps: `Start database server` carries an `id` and `if:`; `test_A10_no_step_of_the_job_sets_either_variable`
  is narrowed; the workflow-pinning tool tests are updated.
- Sample disposal: `await using` transactions, `DisposeAsync` before the scope's `Dispose()`.
- Sample determinism: non-text orderings, fixed seeded literals, `read` reworded.
- A21: explicit flags and no `PG*` variables on every call, socket directory off Windows, a real Linux round trip, and
  the Windows before/after comparison.
- Delivery order: Windows verification, benchmark and ledger, counts commit, final push with gates 5 and 6 and the
  `windows=true macos=true` dispatch at one HEAD.
- Inventory versions: Relational 10.0.15 referenced directly; a mismatched loaded assembly fails the tool.
- Programme register row 5 closes `done`.
- Windows no-server results: `data-aot-no-server`.
- `native-up` start mechanics: settings in the cluster's `postgresql.conf`, no captured pipes, `openssl` checked.
- Nits: `GenreCount`'s shape and set comparison; code-span headings under `## API tables`; `ReferenceOutputAssembly="false"`
  and fixture lookup; data annotations on sample types checked; `${{ runner.temp }}` paths; the Windows sample published
  before the server and conditional Summary suites; the trust-line and certificate-reading differences in the riskiest
  assumption; A5 checked by a `pg_database` query; gate 4 after a fuzz-path fix; Npgsql model extensions named in the
  guide's first part.
- Round 2 (`.dforge/spec-review-2026-12-06-data-base-exit-design-2-report.md`): 6 rulings, 0 undecided, open 0
  Blocker and 0 High. Round 1's High is closed. `ManageDatabase`, `EnableRetryOnFailure` and `UseLogger` are
  `different` rows of their Npgsql and EF Core counterparts, so the `## Darkraise only` table holds driver members;
  rule 2 fails a darkraise-only row with an EF Core name or one a supported or different row also names; `same
  attribute` is required on supported and accepted on different rows of the BCL attribute sections only; A9 and A10
  and the usage test's attribute clause reworded to match rule 4 and the BCL-only scope.
- Kept as written: `**Execution strategy:** sequential — inline execution` is the dforge plan form, one worktree and
  one task at a time.
- Plan ruling (Opus, 2026-12-06, `.dforge/rulings-preexec-1796524435-3444801-17777-1-report.md`): the Windows TLS
  client is told apart from the server by §3.6 step 6's `psql` calls connecting with `sslmode=verify-full` and the
  test CA to `127.0.0.1` (libpq, an independent client, proves the server side, and a failure fails `native-up`), and
  the `Tls.*` rows of the Data tests results are read first in the verification dispatch. This replaces "one TLS
  behaviour test on its own" in §Riskiest assumption: `DARKRAISE_DATA_TESTS` may not appear in any workflow
  (`tools/tests/test_workflows.py:779`).
