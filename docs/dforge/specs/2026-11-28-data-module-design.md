# Data module — programme spec

**Written 2026-11-28** from a discovery conversation with the owner (questions and answers in §11).
darkraise-framework at `bdd6206d`. **Approved by the owner 2026-11-29.**

**Tracking since 2026-12-17:** `docs/dforge/plans/2026-12-17-data-programme.md` (dforge 6) replaces the register named below and
orders the remaining epics; CI runs on GitHub-hosted runners, not the ghr pool.

**Execution strategy:** parallel tracks beside the portable media programme — one branch per epic, all in the one
framework worktree `../darkraise-framework-ef` (owner rule 2026-11-29, `CLAUDE.md`), built and tested only on the
ghr runner pool through CI (§7). The programme is tracked by its own register
(`docs/dforge/registers/2026-11-28-data-programme.md`), not by rows in `docs/dforge/roadmap.md`: that file holds one
programme whose milestones close strictly in order, so data stages placed after M14 could not close while the media
milestones are open.

## 1. Problem

The framework's core, Win32UI and the Imaging editor are NativeAOT-compatible, but its data access is not: the
`Darkraise.DataProvider.EFCore*` and `Darkraise.Jobs.EFCore` projects sit on Entity Framework Core, whose query
pipeline, change tracker and model builder generate code at runtime. EF Core's own NativeAOT support is still
labelled experimental in EF Core 11 and does not cover dynamic queries, and Microsoft.Data.SqlClient does not officially
support NativeAOT publishing. An app on the framework that wants a database therefore either gives up NativeAOT or
writes SQL by hand against a third-party driver.

The product is a data module inside the core `Darkraise` package: an ORM with Entity Framework Core's programming
model (contexts, sets, change tracking, LINQ, migrations) rebuilt for NativeAOT, together with hand-written drivers
for PostgreSQL, MySQL, SQL Server and SQLite. It references only the BCL, publishes with NativeAOT with zero
warnings, and runs on Windows and Linux.

It is a new implementation shaped after EF Core, not a transplant of EF Core's source: the parts of EF Core that
need runtime code generation are replaced by code that runs without it: typed accessors built once at startup
through reflection that NativeAOT supports.

## 2. Users and their top tasks

| User | Top tasks |
|---|---|
| NativeAOT apps on the framework (Win32UI desktop apps, CLI tools, services) | declare entities, save and load them, query with LINQ, on SQLite or a server database, without leaving NativeAOT |
| Developers moving EF Core code | keep `DbContext`, `DbSet<T>`, `SaveChangesAsync` and LINQ; change a namespace and the provider call; read a porting guide for what differs |
| The framework itself | a database-backed `IJobStorage` that works under NativeAOT |
| Third-party users of the MIT `Darkraise` NuGet package | one package with ORM and drivers, no native assets, a documented API |

## 3. Success measures

- **Zero dependencies:** `src/Darkraise/Darkraise.csproj` still has no `PackageReference`, and
  `CorePortabilityTests` still passes (R1).
- **NativeAOT:** the module adds zero warnings to the core build, and a NativeAOT-published test app runs the data
  suite against every supported provider on win-x64 and linux-x64 (R3).
- **Behaviour:** one provider-independent behaviour suite passes against every supported server version of every
  provider in CI (R11).
- **Speed:** on the benchmark rows of R8, NativeAOT build, steady-state time is at most 1.2x the reference stack
  (EF Core 10 on the vendor's driver, JIT) and cold start (process start to first row) at most 0.5x. A miss is ruled by the
  owner.
- **Coverage of everyday use:** the EF Core porting guide (R28) lists every API in the base scope as supported, and
  the sample app uses only those.
  Note, 2026-12-06 (owner, base exit spec docs/dforge/specs/2026-12-06-data-base-exit-design.md Decision 8):
  "supported" here reads as offered, a `supported` or `different` row of the guide; the sample uses no `unsupported`
  member.

## 4. Non-goals

- Full feature parity with EF Core, or binary or source compatibility with the `Microsoft.EntityFrameworkCore`
  assemblies and their provider plug-in model.
- Lazy-loading proxies (they need runtime code generation; permanently out).
- Silent client-side evaluation: an expression that cannot be translated is an error (R24).
- The existing `Darkraise.DataProvider*`, `Darkraise.Jobs.EFCore` and `Darkraise.Api` data extensions: untouched by
  this programme; retiring them is a separate owner decision.
- Reverse-engineering a model from an existing database, non-relational providers, distributed transactions,
  interactive Microsoft Entra sign-in, SQLite extensions (full-text search, R-tree, encryption).
- A public provider plug-in API in the base: the four providers are built in.

## 5. Constraints

1. **Everything lives in the core `Darkraise` package** under `Darkraise.Data.*`, in `src/Darkraise/Data`. It
   references only the BCL, has no native import (`CorePortabilityTests`), is AOT-compatible, and keeps
   `TreatWarningsAsErrors` at `latest-recommended`. The four providers are built in: no project or package per
   provider.
2. **No source generator in the base.** The whole module is in `Darkraise.dll`. Per-entity access is built at
   startup through reflection into typed delegates (R17). A generator, which Roslyn would require as a separate
   build-time assembly, is a candidate row only if the spike (R10) or the benchmarks (R8) show the delegate path
   misses the speed bar.
3. **Platforms:** Windows and Linux are required (win-x64 and linux-x64 in CI). linux-arm64 and osx-arm64 follow
   the media programme's NativeAOT matrix (its R58) when their runners exist; the module must not stop core from
   building or passing its server-less tests there.
4. **Porting is allowed from permissively licensed sources** (EF Core, Npgsql, MySqlConnector, SqlClient: MIT or
   PostgreSQL licence; SQLite: public domain). Each ported file names its origin and version in a header comment,
   and `THIRD-PARTY-NOTICES.md` carries each origin's notice (R6).
5. **Builds and filtered tests run on the dev host under a memory cap, and CI runs once per epic**, as in the media
   programme since 2026-11-29 (owner, architecture epic): `systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, an
   explicit timeout, and the build server shut down afterwards. The epic's branch is pushed for a ghr pool run at
   its end; feature branches may be pushed for that purpose; `master` and tags stay the owner's.
6. **Base first.** Stages D1 and D2 are specified to requirement level here. Later stages carry one coarse
   requirement per epic, refined when the epic is brainstormed. Advanced features are added as register rows when a
   consumer needs them, not built ahead.
7. **Untrusted input:** every wire-protocol and file parser is bounded, cancellable and fails with a typed
   exception (R4).
8. **Runs alongside the media programme.** It reuses that programme's M1 harnesses (fuzz, benchmark, NativeAOT
   matrix, gates) once merged; a data epic that needs one before then waits for the merge.

## 6. Requirements

Every requirement belongs to exactly one epic (§8).

### Cross-cutting

- **R1** All runtime code of the module is in `src/Darkraise/Data` under `Darkraise.Data.*`; core keeps zero
  `PackageReference`s and no native import (`CorePortabilityTests` passes); the core build stays warning-free as
  AOT-compatible. An app that selects one provider does not carry the others: the NativeAOT test app built with
  one provider is smaller than with four, and its symbol map holds no type from an unselected driver's namespace.
- **R2** No runtime code generation and no reflection the AOT analyzers cannot prove: no `System.Reflection.Emit`,
  no `MakeGenericType` or `MakeGenericMethod` over types unknown at compile time, and entity members reached only
  through generic parameters annotated with `DynamicallyAccessedMembers`. Reflection runs at startup only: no
  per-row path calls `PropertyInfo.GetValue` or `SetValue` for a type of R19. Every `UnconditionalSuppressMessage`
  in the module is listed with its justification in the table of `src/Darkraise/Data/README.md`.
- **R3** A NativeAOT-published test app runs the provider behaviour suite (R11) against each supported provider and
  passes in CI on win-x64 and linux-x64.
- **R4** Every parser of bytes from a server or a database file checks declared lengths against caller-settable
  caps (packet, row, field) before allocating, honours cancellation and command timeouts, and fails malformed input
  only with a `DatabaseException` subclass of the module — never `IndexOutOfRangeException`, `OutOfMemoryException`,
  stack overflow or a hang. Each parser has a fuzz target.
- **R5** Connections support TLS with certificate validation on by default; credentials and parameter values are
  never logged unless the caller opts in; every value from LINQ and from the raw SQL API travels as a parameter,
  and the only text spliced into SQL is identifiers quoted by the dialect.
- **R6** Every ported file has an origin header and every origin appears in `THIRD-PARTY-NOTICES.md`.
- **R7** Every public type and member is XML-documented, and the module has a README section with a runnable sample.
- **R8** Benchmark rows exist per provider on the portable benchmark harness — cold start to first row, single row
  by key, 1,000-row list, 100-row batched insert, filtered and ordered page — each recorded beside the reference
  stack on the same server and machine, with allocations per operation.

### Foundations (D1)

- **R9** An architecture spec records: namespaces and layering; the driver contract; the type-mapping model; the
  way typed accessors are built and what the trimmer is told to keep; the query pipeline and its SQL cache; the
  error model; pooling; whether synchronous operations are offered; and what is ported from where.
- **R10** A spike app with typed accessors built at startup through reflection (one typed delegate per property,
  no boxing), a runtime-built model, expression-tree-to-SQL translation and row materialization publishes with
  NativeAOT with zero warnings and runs on Windows and Linux. It measures entity materialization through the
  delegate path against hand-written straight-line code (what a generator would emit) and against boxed
  reflection, and measures projections (anonymous types, DTOs). Its result decides how user-defined enums and
  structs are handled, how projections are materialized and whether a generator row is added, and is recorded
  before D2 starts. Result: §12.
- **R11** PostgreSQL, MySQL and SQL Server servers are reachable from CI jobs on the pool, each run using its own
  servers; reaching them from the Windows job is deferred (register `2026-11-29-data-ci-services`, row 4). The data
  tests are part of the core suite, are marked `Category=Database`, and skip where no server is announced, so the
  portable suite still passes where no server exists. The ORM's behaviour tests are written once and run against
  every provider.
- **R12** The gates every data epic passes before merge are declared: R1, R2, R4 with its fuzz target, R5, R6, R7
  and the R3 run.

### PostgreSQL driver (D2)

- **R13** Connects to PostgreSQL 14 to 18 over TCP: startup, TLS (off, required, verified), SCRAM-SHA-256, MD5 and
  cleartext-over-TLS authentication, options from a connection string or an options object, and server errors as
  typed exceptions carrying SQLSTATE.
- **R14** Executes through the extended query protocol with binary parameters and results: a prepared-statement
  cache per connection, several statements in one round trip, transactions with isolation levels, command timeout
  and cancellation. Reading a row allocates nothing beyond the values returned (shown by R8's allocation column).
- **R15** Round-trips, including NULL: `bool`, `short`, `int`, `long`, `float`, `double`, `decimal`, `string`,
  `byte[]`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`, JSON as text, enums as
  integer or text, and arrays of those scalars as parameters.
- **R16** A connection pool behind a data-source object: minimum and maximum size, idle lifetime, state reset
  before the next use, eviction of broken connections, correct under concurrent rent and return (stress test).
  (Amended 2026-11-30 by the owner at the PostgreSQL driver spec review, from "state reset on return": the reset is
  pipelined with the next command, as in Npgsql.)

### Entity model and typed accessors (D2)

- **R17** For every entity type of a context's `DbSet<T>` properties and every type named by `Entity<T>()`, the
  module builds once at startup, through reflection the AOT analyzers accept, a factory, typed property getters
  and setters, a row materializer, snapshot and compare functions and key accessors. No per-row path boxes a value
  of an R19 type. Unsupported shapes (no usable constructor, unsupported property type) fail at startup naming the
  entity and property.
- **R18** The model is built at startup from conventions (key `Id` or
  `<Type>Id`, table from the set name, column from the property name, nullability from annotations), data
  annotations (`[Table]`, `[Column]`, `[Key]`, `[Required]`, `[MaxLength]`, `[NotMapped]`, `[DatabaseGenerated]`)
  and an EF-style `OnModelCreating` (`Entity<T>()`, `ToTable`, `HasKey` including composite keys, `Property(...)`
  with `HasColumnName`, `HasColumnType`, `IsRequired`, `HasMaxLength`, `HasDefaultValueSql`, enum-to-string
  conversion, `HasIndex`, `IsUnique`). An invalid model fails at startup naming the entity and property.
- **R19** Supported property types in the base are those of R15 and their nullable forms.

### Context and saving (D2)

- **R20** `DbContext` and `DbSet<T>` offer `Add`, `AddRange`, `Update`, `Remove`, `Attach`, `FindAsync` and
  `Entry(...).State`; a context returns one instance per key; snapshot change detection yields `UPDATE`s that set
  only the changed columns.
- **R21** `SaveChangesAsync` writes inserts, updates and deletes in one transaction, batched into as few round
  trips as the protocol allows, reads store-generated keys and defaults back into the entities, checks affected
  row counts, and returns the number of rows written.
- **R22** `Database.BeginTransactionAsync` (with isolation level), commit and rollback; `SaveChangesAsync` joins an
  open transaction. A context is not thread-safe, and concurrent use is detected and throws.
- **R23** `DataRegistration.AddDbContext<TContext>(...)` registers a context on `IServiceRegistry` (scoped by
  default) with an options object and `UsePostgres(...)`; executed SQL is logged through `ISimpleLogger`.

### Queries (D2)

- **R24** LINQ over a `DbSet<T>` translates to parameterized SQL: `Where` (comparison, logic, null checks,
  arithmetic, `string` `Contains`/`StartsWith`/`EndsWith`/`Length`/`ToLower`/`ToUpper`/`Trim`, and
  `collection.Contains(x)`), `OrderBy`/`ThenBy` and their descending forms, `Skip`, `Take`, `Distinct`, `Select`
  to an entity, a scalar, an anonymous type or a DTO, `First`/`Single` and their `OrDefault` forms, `Any`, `All`,
  `Count`, `LongCount`, `Sum`, `Min`, `Max`, `Average`, `AsNoTracking`, and the async terminal operators including
  `ToListAsync` and `AsAsyncEnumerable`, which streams rows. An expression that cannot be translated throws
  `NotSupportedException` naming it when the query is executed, before any I/O; nothing is evaluated on the client
  silently.
- **R25** Translated SQL is cached by expression shape, so a repeated query skips translation (shown by a
  benchmark row).
- **R26** The PostgreSQL dialect (identifier quoting, paging, `RETURNING`, type names, string functions) has a
  golden SQL test per translated operator and an execution test on the server.

### Raw SQL and schema (D2)

- **R27** `FromSql`, `SqlQuery<T>` and `ExecuteSqlAsync` take interpolated strings whose holes become parameters,
  and map rows to entities or to row types registered with the model. `Database.EnsureCreatedAsync` and
  `EnsureDeletedAsync` create and drop tables, keys and indexes from the model.

### Base exit (D2)

- **R28** A sample console app published with NativeAOT on win-x64 and linux-x64 runs create, read, update, delete
  and query scenarios against PostgreSQL in CI. An EF Core porting guide lists each EF Core API as supported,
  different or unsupported. R8's PostgreSQL rows are recorded.

### Later stages (coarse; refined at each epic's brainstorm)

- **R29** Relationships: one-to-many, many-to-one and one-to-one with foreign keys, navigation fix-up in a
  context, `Include`/`ThenInclude`, and joins in LINQ.
- **R30** `GroupBy` with aggregates, set operations and subqueries in LINQ.
- **R31** `ExecuteUpdateAsync`/`ExecuteDeleteAsync`, concurrency tokens with a typed conflict exception, and
  savepoints.
- **R32** A database-backed `IJobStorage` in core on this module, passing the existing job-storage behaviour tests
  on PostgreSQL.
- **R33** A MySQL driver (MySQL 8.4 and 9.7: handshake, `caching_sha2_password` and `mysql_native_password`, TLS,
  binary protocol with prepared statements, pooling) meeting R4, R5 and the type list of R15 where MySQL has the
  type.
- **R34** The MySQL dialect and provider pass the provider behaviour suite.
- **R35** A SQL Server driver speaking TDS (SQL Server 2022 and 2025: pre-login, TLS, SQL login and integrated
  authentication through the BCL, parameterized RPC execution, transactions, cancellation, pooling) meeting R4, R5
  and R15 where SQL Server has the type.
- **R36** The SQL Server dialect and provider pass the provider behaviour suite.
- **R37** A managed SQLite storage engine that reads and writes format-3 database files: pager, B-trees, record
  format, rollback journal and write-ahead log, with atomic commit. Files it writes pass the reference `sqlite3`
  tool's `PRAGMA integrity_check`, and a fault-injection test shows a crash at any write leaves a valid database.
- **R38** A managed SQLite SQL front end (parser, planner, executor, built-in functions, constraints) that returns
  the reference `sqlite3` tool's results on a recorded statement corpus.
- **R39** The SQLite dialect and provider pass the provider behaviour suite.
- **R40** Migrations: a model snapshot, a diff into migration classes, a history table, apply and revert, and DDL
  for each provider.
- **R41** Every R4 fuzz target has run a campaign of at least 24 CPU-hours with zero crashes, hangs or over-cap
  allocations, and the authentication and TLS code of each driver has had a security review whose findings are
  resolved or ruled by the owner.
- **R42** R8's budget (§3) is met on every row of every provider, or each miss is ruled by the owner.
- **R43** The public API is declared stable: the experimental marking is removed, and the documentation and
  porting guide cover every provider.

## 7. Architecture direction

To be fixed by the architecture epic (R9); the direction known so far:

- **Namespaces in core:** `Darkraise.Data` (contexts, sets, model, change tracking), `Darkraise.Data.Query`
  (translation, SQL cache), `Darkraise.Data.Sql` (dialects, SQL generation), `Darkraise.Data.Drivers.Postgres`,
  `.MySql`, `.SqlServer`, `.Sqlite`, `Darkraise.Data.Migrations`. Types are named after their EF Core counterparts
  (`DbContext`, `DbSet<T>`, `ModelBuilder`, `EntityEntry`) so that moving code is mostly a namespace change.
- **Typed accessors, runtime model.** NativeAOT supports reflection but not runtime code generation, so the module
  uses reflection once per entity type at startup to create typed delegates for construction and property access,
  and composes materializers and snapshots from them. The supported property types are a fixed list, so core
  references each typed accessor statically and creates nothing over a type unknown at compile time; the trimmer
  keeps entity members through `DynamicallyAccessedMembers` on `DbSet<T>` and `Entity<T>()`. The model itself
  (tables, columns, keys, relationships) is built at startup by running conventions and `OnModelCreating`, with
  property lambdas resolved by inspecting the expression tree. This keeps EF Core's fluent configuration with no
  generator and no runtime code generation. The spike (R10) proves it under NativeAOT.
- **Queries are translated at runtime** by walking the expression tree, which NativeAOT permits and which keeps
  dynamic query composition working. Entities materialize through the typed accessors. Projections go through whichever
  mechanism the spike selects; build-time precompilation of static queries is a later optimization, not the base.
- **Layering:** driver (connection, protocol, pooling, type codecs) → SQL dialect → query translation and change
  tracking → context API. The ORM talks to drivers through one public contract with typed binary readers and
  writers, so values are not boxed (owner, 2026-11-29, architecture epic). A `System.Data.Common` facade over the
  drivers is a candidate row, not part of the base.
- **Provider selection** is a `Use<Provider>(...)` call on the options, so the code of providers an app never
  selects is unreachable and trimmed (R1).
- **Asynchronous only in the base** (owner, 2026-11-29, architecture epic): no synchronous I/O; a synchronous
  terminal operator throws `NotSupportedException` naming the asynchronous one.
- **Verification:** drivers and the ORM are tested against real servers in CI. SQLite's managed engine is checked
  against the reference `sqlite3` tool, which, like the media programme's native references, runs only in CI and
  is never a dependency of any project.
- **Parallel tracks:** each epic is one branch `feat/data-<slug>`, cut in the single data worktree
  `../darkraise-framework-ef` from a fresh `master` (owner rule 2026-11-29; epics 4, 6, 7 and 8 ran in their own
  worktrees before it), pushed for CI on ghr, merged into `master` in the primary checkout.

## 8. Epics

| # | Epic | Stage | Requirements |
|---|---|---|---|
| 1 | Programme brief approved | D0 | - |
| 2 | Requirement list approved | D0 | - |
| 3 | Non-goals approved | D0 | - |
| 4 | Architecture: module layout, driver contract, model and query pipeline | D1 | R1, R2, R9 |
| 5 | NativeAOT feasibility spike | D1 | R10 |
| 6 | CI database services and the provider behaviour suite | D1 | R11 |
| 7 | NativeAOT data test app | D1 | R3 |
| 8 | Data gates declared | D1 | R4, R5, R6, R7, R12 |
| 9 | Data benchmark rows and reference stack | D1 | R8 |
| 10 | PostgreSQL driver | D2 | R13, R14, R15, R16 |
| 11 | Entity model and typed accessors | D2 | R17, R18, R19 |
| 12 | Context, change tracking and saving | D2 | R20, R21, R22, R23 |
| 13 | Basic LINQ queries and the PostgreSQL dialect | D2 | R24, R25, R26 |
| 14 | Raw SQL and schema creation | D2 | R27 |
| 15 | Base exit: sample app and EF Core porting guide | D2 | R28 |
| 16 | Relationships, Include and joins | D3 | R29 |
| 17 | Grouping, set operations and subqueries | D3 | R30 |
| 18 | Bulk statements, concurrency tokens and savepoints | D3 | R31 |
| 19 | Job storage on the data module | D3 | R32 |
| 20 | MySQL driver | D4 | R33 |
| 21 | MySQL dialect and provider | D4 | R34 |
| 22 | SQL Server driver (TDS) | D5 | R35 |
| 23 | SQL Server dialect and provider | D5 | R36 |
| 24 | SQLite storage engine | D6 | R37 |
| 25 | SQLite SQL front end | D6 | R38 |
| 26 | SQLite dialect and provider | D6 | R39 |
| 27 | Migrations | D7 | R40 |
| 28 | Fuzz campaigns and security review | D8 | R41 |
| 29 | Performance budget met | D8 | R42 |
| 30 | Stable API and documentation | D8 | R43 |

Candidate rows, added to the register only when a consumer needs them: a source generator for per-entity code
(constraint 2), inheritance mapping, owned and complex
types, many-to-many, custom value converters, global query filters, JSON columns, save and query interceptors,
build-time precompiled queries, build-once compiled queries (§12 item 4), bulk copy, a `System.Data.Common` facade,
caller-supplied Entra access tokens, MariaDB.

## 9. Stages

| Stage | Name | Exit criteria |
|---|---|---|
| D0 | Discovery | brief, non-goals and requirement list approved |
| D1 | Foundations | architecture recorded; the spike's result recorded; database servers reachable from CI and the behaviour suite's skeleton running; the NativeAOT data test app in CI; gates and benchmark rows declared |
| D2 | PostgreSQL and the base ORM | R13 to R28 met; the sample app passes published with NativeAOT on win-x64 and linux-x64; the module ships marked experimental in the next tagged release |
| D3 | Relationships and query depth | R29 to R32 met on PostgreSQL |
| D4 | MySQL | the behaviour suite passes on MySQL 8.4 and 9.7 |
| D5 | SQL Server | the behaviour suite passes on SQL Server 2022 and 2025 |
| D6 | SQLite | the behaviour suite passes on the managed engine; files interchange with the reference `sqlite3` tool |
| D7 | Migrations | R40 met on every provider merged so far |
| D8 | Hardening and release | R41 to R43 met |

Within D2 the PostgreSQL driver (epic 10) starts first, as the owner asked; the entity model (epic 11)
can run beside it, and epics 12 to 15 follow once both contracts exist.

Stages D3 to D7 may run as parallel tracks in any order the owner sets once D2's contracts are merged; the order
above puts the three network protocols before SQLite because the managed SQLite engine is the largest and riskiest
piece.

## 10. Risks

- **Typed delegates under NativeAOT are unproven here.** Creating a typed delegate per property through reflection
  with zero analyzer warnings, and its per-row cost against straight-line code, are what the spike (R10) settles.
  User-defined enums and structs are value types core has never seen: they need a registration call or a slower
  boxed path. If the delegate path misses the speed bar, a generator comes back as a candidate row.
- **Projections under NativeAOT.** Constructing anonymous types and DTOs per row without runtime code generation
  goes through the expression interpreter or reflection, which is slower than generated code. The spike (R10)
  measures it before D2 commits to a design.
- **Driver speed.** The reference drivers are mature and heavily optimized; meeting the 1.2x bar with new drivers
  is unproven. Each driver epic measures early and brings a miss to the owner.
- **A managed SQLite engine can corrupt user data.** It is a database engine, not a driver: an error in the pager
  or journal loses files. R37's integrity and fault-injection evidence is the bar, and the epic fixes the supported
  concurrency mode first — the BCL offers exclusive byte-range file locks only, and not on macOS, so sharing a file
  with other processes the way native SQLite does may not be achievable (to be verified by the epic).
- **TDS is the largest protocol** (data types, large values, pre-login TLS wrapping), and Azure SQL adds its own
  requirements. The epic fixes the supported subset before building.
- **Hand-written authentication and TLS negotiation are security-sensitive.** R5 and R41 cover them; no driver
  ships as stable before its review.
- **CI capacity.** The pool runs one job per runner, and this programme's tracks queue with the media tracks.
  Database servers add memory load to the pool hosts.
- **The media M1 harnesses are still in flight** (gates and the NativeAOT matrix are not started). Data epics 7 to
  9 depend on them or duplicate a small part; epic 4 rules which.
- **Expectation of EF Core parity.** Names match EF Core but the feature set is a subset; the porting guide and
  explicit `NotSupportedException`s are the mitigation.
- **Size.** The base (D1, D2) is estimated at 25,000 to 35,000 production lines and the whole programme at over
  100,000 — an estimate, not a measurement; for scale, `src/Darkraise/Imaging` is 56,666 lines.

## 11. Discovery record

| Question | Owner's answer |
|---|---|
| What is this? | "porting Current EF core to nativeAOT, support SQL server, SQlite, My SQL and postgres" |
| The existing data projects | "No need to care about current existing Darkraise.DataProvider.* projects and module in this repo, you can redesign it from begining" |
| Where it lives | "include in Darkraise framework as a core data module and built-in support for above providers (no need separate project)" |
| Platforms | "can run in both windows, linux" |
| SQLite without a native library | "Can we rewrite the sqlite driver?" — taken as a managed engine in core (stage D6); approved 2026-11-29 |
| Drivers | "Yes, hand-written in core" |
| Sequencing against the media programme | "run alongside, they are not conflict to each other" |
| Database servers in CI | "yes, can host it" |
| Scope order | "let build the base, architecture and basic features, with the db driver first, to cover the basic usages of most developer first, then extend and implement more advanced features later" |
| Standing constraints | "Ensure to keep the core framework not depend to any other lib or packages and fully NativeAOT, focus on the performance and crossplatform" |
| Source generator | "why it needs soure generator? why we could not implement directly in core?" — then, on typed accessors built at startup through reflection with no generator in the base: "let go with that" (2026-11-29) |

Proposed by the author and approved by the owner on 2026-11-29 ("approve"): PostgreSQL as the first provider; the
order D3 to D7; the speed bars of §3; EF Core type names; the experimental marking until D8; job storage as the
in-repo consumer (R32).

## 12. Spike result (R10)

Recorded 2026-11-29. Throwaway code: `spikes/Darkraise.Data.AotSpike` on `feat/data-aot-spike` at `0bad9d78`, never
merged. Evidence: four runs of the `spike-linux` job on the ghr pool (.NET 10.0.15, linux-x64): 46171327078
(`5ca2b65a`), 46171852043 (`598f7fc9`), 46172100010 (`0bad9d78`) and, for item 6 alone, 46173130088 (`44c6a38b`).
Each run builds the app, publishes it with NativeAOT, and runs both builds.

**Windows is not verified.** The dispatched `spike-windows` run 46171327543 never started: GitHub refused the hosted
runner ("recent account payments have failed or your spending limit needs to be increased"). R10's Windows half
stays open until a hosted Windows job can run.

Note, 2026-11-29 (data AOT test app spec): R10's Windows half closes with a win-x64 run of the data test app at or after epic 11.

### What holds under NativeAOT (linux-x64)

- The code compiled on its first run with zero build warnings (AOT and trim analyzers on), and the last two runs pass
  every step on both builds.
- **Typed accessors:** one `Func<TEntity, TProperty>` and one `Action<TEntity, TProperty>` per property, created
  with `MethodInfo.CreateDelegate<T>()` over a `DynamicallyAccessedMembers(PublicProperties |
  PublicParameterlessConstructor)` type parameter, raise no warning and run. Building the 11 binders of one entity
  takes under 1 ms in the native build (637 to 905 µs across the runs).
- **Runtime model:** `Property(c => c.Name).HasColumnName(...)` resolved from the lambda's expression tree raises
  nothing and runs.
- **LINQ to SQL:** `System.Linq.Queryable` operators (`Where`, `OrderByDescending`, `ThenBy`, `Take`, `Select`) over
  a custom `IQueryProvider`, and `Expression.Compile`, raise no warning. The translator walks the tree and reads
  captured variables with `FieldInfo.GetValue`; no expression is compiled.
- The native binary is 3.2 MB.

### What the design must absorb

1. **Projections warn at the application's call site.** The C# compiler emits `Expression.New(ConstructorInfo,
   IEnumerable<Expression>, MemberInfo[])` for an anonymous type and `Expression.Bind(MethodInfo, Expression)` for
   a property initializer, and both carry `RequiresUnreferencedCode`. Each such lambda raises one IL2026 when the
   application is published (7 in the spike), in the application's code, where the module cannot suppress it. The
   build analyzer does not report them; only the publish does. A constructor projection (`new CustomerRecord(c.Id,
   c.Name, c.Balance)`) raises nothing. All three forms ran correctly.
2. **A projected type's other accessors are trimmed.** A DTO reached only through `Select` had all three property
   getters removed, and a binder that asked for both accessors threw `NullReferenceException`. `Queryable.Select`
   belongs to the BCL, so the module cannot annotate its result type: projection code may use only the members the
   expression tree itself references (the constructor, and each initializer's setter).
3. **`decimal` operators vanish silently.** `c.Balance >= x` failed at run time with "The binary operator
   GreaterThanOrEqual is not defined for the types 'System.Decimal' and 'System.Decimal'", with no warning at
   publish: C# passes no operator method for `decimal`, the expression library finds `op_*` by name, and the trimmer
   had removed it. `[DynamicDependency(PublicMethods, typeof(decimal))]` on a member every query reaches fixes it.
   `DateTime`, `DateTimeOffset`, `TimeSpan`, `DateOnly`, `TimeOnly`, `Guid`, `string`, enums and `int?` need nothing.
4. **Building the expression tree costs more than translating it.** Building the six-predicate, five-operator query
   takes 42 µs per execution in the native build, before the module sees it; translating it takes 4 µs. The SQL
   cache of R25 can only save the second figure. A build-once query API (EF Core's compiled queries) is the
   mitigation and is added to the candidate rows.
5. **A delegate created by reflection is slower than a lambda delegate:** 5.2 ns a call against 1.8 ns (direct
   call: 0.3 ns) in the native build.

6. **A set cannot be created from its property's type.** A context finds a set declared as
   `public DbSet<T> Name => Set<T>();` by invoking the getter at startup, which runs the application's own generic
   call: no warning, and it runs. For an auto-property (`{ get; set; }`) nothing names `T` statically, and
   `Activator.CreateInstance(property.PropertyType)` warns (IL2067) and fails in the native build with
   `MissingMethodException`, even when the application uses that set elsewhere. Entity types therefore reach the
   module only through `Set<T>()` or `Entity<T>()`; the architecture spec sets the rule for auto-properties.

### Measurements

NativeAOT build, ns per row over 100,000 rows, best of 7, from runs 46171852043 and 46172100010 (different pool
hosts). The fake row reader's getters are not inlined, as a real driver's are calls that do work. The JIT run of the
same project also has dynamic code switched off (`PublishAot` sets it), so it is not a JIT baseline and is not
quoted.

| Path | ns/row | against hand-written |
|---|---|---|
| Entity, 11 columns: hand-written straight-line (what a generator would emit) | 51.0 / 45.9 | 1 |
| Entity: typed delegates | 140.2 / 138.5 | 2.75x / 3.02x |
| Entity: typed delegates, enum bound through its underlying `int` | 144.3 / 143.6 | 2.83x / 3.13x |
| Entity: typed delegates, enum set through boxed reflection | 347.0 / 366.3 | 6.80x / 7.98x |
| Entity: boxed reflection for every property | 930.5 / 908.5 | 18.2x / 19.8x |
| Change detection, 11 properties: hand-written compare | 17.4 / 19.2 | 1 |
| Change detection: typed delegates | 175.9 / 179.6 | 10.1x / 9.3x |
| DTO with initializers, 3 columns: hand-written | 36.7 / 50.7 | 1 |
| DTO: `ConstructorInvoker` and typed setters | 57.8 / 62.3 | 1.58x / 1.23x |
| DTO: `ConstructorInfo.Invoke` and `PropertyInfo.SetValue` | 263.2 / 310.6 | 7.2x / 6.1x |
| DTO: `Expression.Compile` (the interpreter) | 652.1 / 710.0 | 17.8x / 14.0x |
| Record through its constructor, 3 columns: hand-written | 23.8 / 24.2 | 1 |
| Record: `ConstructorInvoker`, boxed arguments | 100.4 / 89.2 | 4.2x / 3.7x |
| Record: `Expression.Compile` | 526.5 / 487.2 | 22.1x / 20.1x |
| Anonymous type, 3 columns: hand-written | 23.2 / 24.8 | 1 |
| Anonymous type: `ConstructorInvoker`, boxed arguments | 94.6 / 88.0 | 4.1x / 3.6x |
| Anonymous type: `Expression.Compile` | 543.3 / 494.6 | 23.5x / 20.0x |

### Decisions

- **Enums.** A non-nullable enum property binds to delegates over its underlying integer type
  (`Action<TEntity, int>` on a setter that takes the enum) on both builds, with no registration and at the cost of
  any other typed property. A nullable enum does not: the runtime refuses `Action<TEntity, int?>` ("signature is
  not compatible"). Nullable enums therefore take either a call that names the type (a generic method gives the
  module a typed path) or the boxed path, about 200 ns a row slower; the architecture spec chooses.
- **User-defined structs** are outside R19 and stay out of the base; when custom value converters arrive (candidate
  row) they register through a generic call, as nullable enums would.
- **Projections.** Initializer DTOs materialize through `ConstructorInvoker` and typed setters (setters only, item
  2). Constructor projections, records and anonymous types materialize through `ConstructorInvoker` with boxed
  arguments. The expression interpreter is not used on a per-row path.
- **Generator.** No generator row is added. The delegate path costs about 90 ns a row more than straight-line code
  for an 11-column entity and about 160 ns per tracked entity in change detection. Whether that misses the bar of
  §3 can only be measured against the reference stack on R8's rows, so constraint 2 stands: the generator stays a
  candidate row.

### Open for the owner

- R10 asks for a publish with zero warnings. The module's own code has none; the 7 that remain are item 1's, in the
  application's projection lambdas. Whether applications are told to prefer constructor projections, to suppress
  IL2026 on those lambdas, or both, is asked in the architecture epic. Answered there (decision 3): every
  projection form is supported, and the porting guide names constructor and record projections as the
  zero-warning form.
- The Windows run (above). A second dispatch on 2026-11-29 (46209387834) was refused the same way. The Windows
  half of R10 is carried by the win-x64 job of the NativeAOT data test app (epic 7); the spike branch stays on
  `origin` should the owner want the spike itself run on Windows once hosted runners are restored.
