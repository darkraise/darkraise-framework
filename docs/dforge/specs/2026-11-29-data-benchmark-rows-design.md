# Data module: benchmark rows and reference stack — design

**Written 2026-11-29.** Data programme epic 9 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R8), the last
D1 epic, after the data gates epic (`docs/dforge/specs/2026-11-29-data-gates-design.md`). darkraise-framework at
`1f1386693`, branch `feat/data-benchmark-rows` in the data worktree `../darkraise-framework-ef`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-benchmark-rows` (§3.11).

**Depth:** standard — interface

---

## Decisions

Inherited, not asked again:

1. **Process.** The full dforge flow (owner, 2026-11-29: every remaining data epic; no fast mode is offered).
2. **Where rows live** (architecture decision 5, "Build the small part now"): data rows register on the portable
   benchmark harness already on `master` (`tests/Darkraise.Benchmarks`, `tools/benchmarks/run.py`); architecture
   spec §3.11 hands this epic the harness extension (a database server in the bench job, an EF Core reference
   process, a same-work check over rows) and §3.15 the projection-row question.
3. **The bars** (programme spec §3): steady state at most 1.2x the reference stack (EF Core 10 on the vendor's
   driver, JIT), cold start at most 0.5x; a miss is ruled by the owner. Rows stay `gated: false` until R42 (D8).
4. **Builds, tests and CI** (programme constraint 5): builds and filtered tests on the dev host under the memory
   cap; the branch is pushed for one pool run at the epic's end.

Asked in this epic's brainstorm (2026-11-29), with the owner's answers quoted:

5. **Scope with no driver yet.** Answer: **"All 4 providers, reference now (Recommended)"** — the harness is
   extended for data rows; R8's rows are declared for PostgreSQL, MySQL, SQL Server and SQLite; the EF Core
   reference side of all four runs and is recorded now; the Darkraise side of each row is `pending` and each driver
   epic fills it in.
6. **Driver-level rows.** Answer: **"Yes, add driver rows (Recommended)"** — the Darkraise driver against the
   vendor's ADO.NET driver, no ORM on either side: single row by key, a 1,000-row read and a 100-row batched insert,
   bar 1.2x.
7. **Projection row** (architecture §3.15, the owner's to add). Answer: **"Add a projection row (Recommended)"** —
   the 1,000-row list projected to a three-column record through its constructor.
8. **Tracking.** Answer: **"No tracking, plus one tracked row (Recommended)"** — list and page rows use
   `AsNoTracking` on both sides; one 1,000-row tracked list row covers change tracking.
9. **Shared harness code.** Answer: **"Fix row 6, extend in place (Recommended)"** — `BenchCommand`'s two parallel
   lists become one row registry, which fixes media benchmark register row 6; `run.py` grows additively so the PNG
   rows and their reports are unchanged. The other open media rows stay with the media programme.
10. **Bench host.** Answer: **"Same rule as PNG rows (Recommended)"** — data rows run in the same x86-64-v3 binary
    under the same host check; a dispatch on the host without AVX2 fails with the existing harness error and is
    dispatched again; the owner's ruling on media row 17 covers both programmes.
11. **Approach.** Offered A (the reference as a native tool of the harness), B (declare only; the do-less option)
    and C (a separate data harness or BenchmarkDotNet). Answer: **"A: reference tool as native (Recommended)"**.

Asked at the spec review (2026-11-29), with the owner's answers quoted:

12. **Driver use in the driver rows** (Fable undecided). Answer: **"As shipped (Recommended)"** — a new command per
    unit of work on a pooled connection, typed getters, no explicit `PrepareAsync` (§3.1).
13. **A pool miss of A12** (Fable undecided). Answer: **"Stop and ask (Recommended)"** — no ledger line, no merge;
    the spreads go to the owner (§3.11).
14. **Stability band** (A12). Answer: **"±10% band (Recommended)"**.
15. **Timeout** (A16). Answer: **"Raise the timeout (Recommended)"** — set from the probe's both-sides projection.

Recorded from standing owner rules, not asked:

Finish: merge

(owner, 2026-11-29: a green data branch is merged into local `master` by the session.)

Worktree: worktree

(owner, 2026-11-29, `CLAUDE.md`: every data epic runs in the one worktree `../darkraise-framework-ef`; this branch
is cut there and no other worktree is created.)

Early CI: none

(owner at the spec review, 2026-11-29: **"No early run (Recommended)"**; uncovered platforms: Windows and macOS.
The spec was approved there with **"Approve and run unattended"**, and `Finish: merge` was confirmed.)

## 1. Goal

Every row R8 names, plus the driver, tracked-list and projection rows of decisions 6 to 8, exists for each of the
four providers on the portable harness; a bench dispatch runs their EF Core reference side against the CI database
servers on the pool, proves each result against the generated dataset, and records a baseline in the ledger. When a
driver epic lands, it adds the Darkraise side of its rows and the harness reports their ratio against the bars of
programme §3 with no further harness work.

## 2. Scope

In: the 40 rows (§3.1); the dataset and the benchmark's own two tables (§3.2); the reference tool
`tools/benchmarks/efcore` (§3.3); the data-row protocol, row checksum, cold-start timing and allocation column
(§3.4, §3.5); `run.py` (§3.7, §3.8); `BenchCommand`'s registry (§3.9); the bench job (§3.10); the dev-host probe
and one end-of-epic bench dispatch with its ledger line (§3.11).

Out: any Darkraise data code (`src/Darkraise/Data` keeps no types; §3.12 lists who adds each Darkraise side); the
R25 SQL-cache row (epic 13's); gating (R42, D8); media rows other than 6; more than one server version per provider
(PostgreSQL 18, MySQL 8.4, SQL Server 2022 from `tools/data/compose.yml`); Windows.

## 3. Design

### 3.1 The rows

Row ids are `data.<provider>.<layer>.<op>` and the row's `operation` is `<layer>.<op>`; `<provider>` is one of
`postgres`, `mysql`, `sqlserver`, `sqlite`. Each provider has the same ten rows. `key`, `start`, `country` and
`page` come from fixed sequences in `BenchDataset` (§3.2), captured locals on both sides; no compiled queries.

| Operation | One pass (unit of work in brackets) | Options | Bar |
|---|---|---|---|
| `orm.coldstart` | one launch: build the model, open a connection, `AsNoTracking().FirstOrDefaultAsync(c => c.Id == key)`; timed to the first row (§3.5) | `{}` | 0.5 |
| `orm.bykey` | 1,000 × [`AsNoTracking().FirstOrDefaultAsync(c => c.Id == key)`] | `{"lookups":1000}` | 1.2 |
| `orm.list` | 20 × [`AsNoTracking().Where(c => c.Id >= start).OrderBy(c => c.Id).Take(1000).ToListAsync()`] | `{"rows":1000,"queries":20}` | 1.2 |
| `orm.list-tracked` | as `orm.list` without `AsNoTracking` | `{"rows":1000,"queries":20}` | 1.2 |
| `orm.page` | 100 × [`AsNoTracking().Where(c => c.Country == country && c.IsActive).OrderByDescending(c => c.Created).ThenBy(c => c.Id).Skip(page * 50).Take(50).ToListAsync()`] | `{"pageSize":50,"pages":100}` | 1.2 |
| `orm.projection` | as `orm.list`, ending `.Select(c => new CustomerSummary(c.Id, c.Name, c.Balance)).ToListAsync()` | `{"rows":1000,"queries":20}` | 1.2 |
| `orm.insert` | 10 × [`AddRange` of 100 new entities, `SaveChangesAsync`], into an emptied `bench_insert` | `{"batch":100,"batches":10}` | 1.2 |
| `driver.bykey` | 1,000 × [`SELECT <11 columns> FROM bench_customer WHERE id = @id`, typed getters] | `{"lookups":1000}` | 1.2 |
| `driver.list` | 20 × [`SELECT <11 columns> FROM bench_customer WHERE id >= @start ORDER BY id` limited to 1,000 in the dialect's form, typed getters] | `{"rows":1000,"queries":20}` | 1.2 |
| `driver.insert` | 10 × [one `INSERT` of 100 parameterized rows (1,100 parameters, under SQL Server's 2,100)], into an emptied `bench_insert` | `{"batch":100,"batches":10}` | 1.2 |

- **Units of work.** Options, model and data source or connection string are built once per process. A context is
  new per unit of work and is not pooled; connections come from the provider's default pool, opened and closed per
  unit of work. Asynchronous calls only (architecture decision 4).
- **Driver use** (decision 12). The reference runs the vendor driver as shipped: a new command per unit of work on
  a pooled connection, typed getters, no explicit `PrepareAsync`. The README says the Darkraise side may use its own
  statement cache, since that is its default (R14).
- **Untimed setup.** The insert rows empty `bench_insert` before each pass, outside the timing and the allocation
  count.

Every row carries `"provider"`, `"managed": "pending"` (§3.7), `"native": "efcore"`, `"corpus": null`,
`"compare": "exact"` and `"gated": false`.

### 3.2 Dataset and the benchmark's tables

- **Generator.** `tests/Darkraise.Benchmarks/Data/BenchDataset.cs`: row *i* of 10,000 is a pure function of *i* and
  a fixed seed through SplitMix64, and the file holds the fixed key, start, country and page sequences. Ten
  countries; three quarters of rows active, so every country holds at least 15 full pages of 50 active rows, and a
  test asserts every fixed page is full. Doubles are finite with no negative zero; strings are non-empty BMP text
  with no leading or trailing space; `Created` is UTC at whole milliseconds; `Notes` is null on every third row.
  The reference tool compiles this file as a linked source.
- **The entity** `BenchCustomer`: `long Id` (key, `ValueGeneratedNever`), `string Name`, `string Email`, `string
  Country`, `bool IsActive`, `int Visits`, `decimal Balance`, `double Score`, `DateTime Created`, `Guid ExternalId`,
  `string? Notes`, all R15 types; `CustomerSummary(long Id, string Name, decimal Balance)` is the projection record.
- **Tables.** `bench_customer` (10,000 rows) and `bench_insert` (same columns, emptied per insert pass), with an
  index on `(country, created)` on `bench_customer`. Store types are pinned per provider, set in the reference model
  with `HasColumnName`/`HasColumnType`, so no package default decides them:

| Column | PostgreSQL | MySQL | SQL Server | SQLite |
|---|---|---|---|---|
| `id` | `bigint` | `bigint` | `bigint` | `INTEGER` |
| `name` | `varchar(64)` | `varchar(64)` | `nvarchar(64)` | `TEXT` |
| `email` | `varchar(128)` | `varchar(128)` | `nvarchar(128)` | `TEXT` |
| `country` | `char(2)` | `char(2)` | `nchar(2)` | `TEXT` |
| `is_active` | `boolean` | `tinyint(1)` | `bit` | `INTEGER` |
| `visits` | `integer` | `int` | `int` | `INTEGER` |
| `balance` | `numeric(18,2)` | `decimal(18,2)` | `decimal(18,2)` | `TEXT` |
| `score` | `double precision` | `double` | `float` | `REAL` |
| `created` | `timestamp with time zone` | `datetime(6)` | `datetime2` | `TEXT` |
| `external_id` | `uuid` | `char(36)` | `uniqueidentifier` | `TEXT` |
| `notes` | `varchar(256)` | `varchar(256)` | `nvarchar(256)` | `TEXT` |

  The MySQL `Guid` and the SQLite `decimal`, `DateTime` and `Guid` forms are this spec's choice where the server has
  no native type; epics 21 and 26 may change them with a new baseline.
- **Seed.** `efcore-bench seed <connection.json>` never creates or drops a database: it drops the two tables if they
  exist, creates them from a model holding only these two tables (EF Core's `IRelationalDatabaseCreator.
  CreateTablesAsync`, or the model's generated script), inserts the rows in chunks of 1,000, and prints the
  server's reported version (`sqlite_version()` for SQLite). For SQLite it first deletes the file. It runs once per
  provider per dispatch, untimed, before that provider's first row; a failed seed fails every row of that provider
  and no other.
- **SQLite storage.** The file lives under `/dev/shm`, as the PostgreSQL and MySQL data directories are tmpfs
  (`tools/data/compose.yml`); journal mode and `synchronous` are the engine defaults on both sides. SQL Server's data
  is on the container layer, so the probe reports its insert rows' spread on its own.

### 3.3 The reference tool

- **Project.** `tools/benchmarks/efcore/EfCoreBench.csproj` (`efcore-bench`, `net10.0`). It is not in `Darkraise
  Framework.slnx`, not packed, references no Darkraise project, and links `BenchDataset.cs`, `RowChecksum.cs` and
  `BenchProtocol.cs` from `tests/Darkraise.Benchmarks`. The project file fixes its build: framework-dependent
  `dotnet publish -c Release -r linux-x64`, no ReadyToRun, no trimming, tiered compilation and dynamic PGO at their
  defaults, workstation GC, globalization on. ReadyToRun would lower the cold-start reference; the programme's bar
  says "JIT", and the owner can revisit it at R42.
- **Packages,** pinned exactly as found on nuget.org on 2026-11-29: `Microsoft.EntityFrameworkCore` 10.0.15;
  `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4; `MySql.EntityFrameworkCore` 10.0.12 (Oracle's provider on
  Oracle's `MySql.Data`; Pomelo's newest is 9.0.0, with no EF Core 10 release); `Microsoft.EntityFrameworkCore.
  SqlServer` 10.0.15; `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15. The driver rows use the ADO.NET driver each
  provider brings (Npgsql, MySql.Data, Microsoft.Data.SqlClient, Microsoft.Data.Sqlite). `MySql.Data` is GPL with
  Oracle's exception and is not a porting source (programme constraint 4 names MySqlConnector); nothing built from
  this tool is distributed, so no notice is added to `THIRD-PARTY-NOTICES.md`. Epic 20 may add MySqlConnector as an
  unbarred row.
- **Commands.** `efcore-bench <operation> --warmup <w> --passes <p> --options <json> <connection.json>`, the argv
  `run.py` already builds for a native (`tools/benchmarks/run.py`, `side_command`), the provider taken from the
  connection file; and `efcore-bench seed <connection.json>`.
- **Warm-up.** The tool warms until both the `--warmup` passes and a wall-time floor have run. The floor is the
  tool's own constant, set from the probe (§3.11), printed in its result and recorded in the report; it applies to
  the reference only, since the NativeAOT side does not tier. No environment variable changes tiering.
- **Build.** On the runner only, through `natives.efcore` in `rows.json`: `source` is the project, `build` a `dotnet
  publish --disable-build-servers` into a directory with `{out}` linked to the binary, `tools` empty (the .NET set-up
  step provides `dotnet`). No push run compiles it: an epic that changes a linked file dispatches its rows.

### 3.4 Data-row protocol

- **Connection file.** `run.py` writes one `connection.json` per provider, mode 0600 in its temporary directory,
  from the servers file: `{"id","provider","host","port","user","password","database","tls"}`, or
  `{"provider":"sqlite","path"}`. `tls` is `off` for all three servers (Npgsql `SSL Mode=Disable`; MySql.Data
  `SslMode=Disabled` with `AllowPublicKeyRetrieval=true`; SqlClient `Encrypt=false`, which still encrypts the
  login), so the rows measure the data path; a side that cannot honour the value exits 2. Both sides take the file
  in the existing `<file>...` slot and the row's `options` unchanged.
- **Output.** The existing keys (`row`, `side`, `passesMs`, `checksum`, `bytesOut: null`, `runtime`, `aot`, `simd`)
  plus `allocBytesPerOp`, and on the reference side `versions` (each package's name and informational version, the
  build settings of §3.3 and the warm-up floor). The reference's `aot` is false; `run.py` requires `aot: true` only
  of the managed side, as today.
- **Shared timing.** `BenchProtocol` gains `TimeAsync(warmup, passes, Func<Task>? setup, Func<Task> pass)`,
  returning the pass times and the bytes allocated inside the timed passes; both sides call it and await throughout.
- **Allocation column.** `allocBytesPerOp` is the sum over timed passes of the `GC.GetTotalAllocatedBytes(precise:
  true)` difference around each pass (setup outside), divided by the units of work of §3.1. It is null for
  `orm.coldstart`. The harness's own hashing allocates nothing, so R14 can read the column.

### 3.5 Same-work check and cold start

- **Row checksum.** `RowChecksum` is FNV-1a 64 (the function of `Checksum.Of`) over every row a timed pass read, in
  result order, each column in declared order, hashed inline without allocating. Null is `0x00`; a present value is
  `0x01` and then: `long`, `int`, `bool` as an 8-byte big-endian `long`; `double` as its IEEE 754 bits big-endian;
  `decimal` with trailing zeros removed, then a sign byte, a scale byte and the 96-bit integer big-endian
  (`decimal.GetBits`); `string` as a 4-byte big-endian length and its UTF-8; `DateTime` as `Ticks`, 8 bytes
  big-endian, `Kind` ignored and never converted; `Guid` through `TryWriteBytes(bigEndian: true)`. Output: 16
  lowercase hex digits; the reported checksum is the last timed pass's.
- **Against the dataset.** Each side computes the expected checksum of the row from `BenchDataset` in process,
  untimed, and exits non-zero when a pass differs ("checksum differs from the dataset: expected …, got …"). An
  insert row reads `bench_insert` back ordered by key after each pass, untimed, and expects the generated batch
  rows. `run.py` still requires every result of a row, both sides and every round, to carry one checksum.
- **Cold start.** `run.py` launches the child itself, `--warmup 0 --passes 1`, under the same `taskset` pinning, and
  times from before `Popen` to reading the line `first-row`, which the child flushes at once. After it the child
  prints its JSON result with an empty `passesMs` and exits; that tail is untimed, and `run.py` fills `passesMs`
  with its launch times. `run.py` runs `--warmup` untimed and `--passes` timed launches, reads with a `--timeout`
  deadline per launch and kills the process group when it passes. A first line other than `first-row`, a non-zero
  exit after it, or no JSON object fails the row with its stderr kept. The `passesMs` length check gains a
  cold-start branch that requires an empty list. The README says the page cache is warm.

### 3.6 Statistics

Unchanged: rounds alternate which side runs first, medians, ratio and spread as today. A pending row has no ratio;
`allocBytesPerOp` is the median across a side's rounds.

### 3.7 Pending rows

`managed` is a new optional row key, `"pending"` or absent. For a pending row `run.py` leaves it out of the
table-against-`list` comparison, and a pending row that `darkraise-bench list` prints is a harness error ("row <id>
is pending but darkraise-bench lists it"), so a driver epic cannot add a Darkraise side without removing the mark.
It runs only the native side, for the same rounds, and reports `managedMs`, `ratio` and `spread` null and
`pending: true`. The summary shows `pending` beside the reference median. `ledger` gains a real check: it accepts
nulls in those three fields only on pending rows.

### 3.8 `run.py`

Additive: a run selecting only PNG rows writes today's report, summary and ledger fields exactly.

- **Table.** Schema version 1. A row may have `corpus: null` only when it names a `provider`. A top-level `servers`
  map names each provider's Compose service id (`postgres` → `postgres-18`, `mysql` → `mysql-8.4`, `sqlserver` →
  `sqlserver-2022`), so a second version of a provider is a new map entry. A natives entry may name a project, built
  through its recipe like a C source. `--tools` adds nothing for data rows.
- **Modes.** `--preflight` runs the x86-64-v3 host check alone. `--plan --rows <selection>` prints the corpus asset
  ids and the service ids the selection needs.
- **Selection.** `--rows` takes ids and prefixes ending in `*` (`data.postgres.*`); an id or prefix matching no row is
  bad arguments, exit 2.
- **Servers.** `--servers <file>` names the servers file; a selected server row without one is a harness error.
  The connection file of §3.4 is built from the servers-file entry whose id the `servers` map names.
- **Pinning, only if the probe asks for it** (§3.11): `--compose-project <name>`; before the first data row `run.py`
  runs `docker update --cpuset-cpus` on every container labelled `com.docker.compose.project=<name>` with the job's
  CPUs other than `host.pinnedCpu`, reads `HostConfig.CpusetCpus` back with `docker inspect` and records what it
  read; a non-zero exit, a different value, or an affinity mask of fewer than two CPUs is a harness error with
  docker's stderr, and no row runs. Nothing is restored. Without pinning, `host.servers` records no CPU set.
- **Network path, only if the probe asks for it** (§3.11): the container's bridge address and port in place of the
  published `127.0.0.1` port, recorded in `host.servers`; otherwise the README says the path includes Docker's
  userland proxy.
- **Seeding and cold start** as §3.2 and §3.5.
- **Report, written again after each row** so a job that times out still uploads what ran. Per row
  `allocBytesPerOp {managed, native}` and `pending`; `toolchain.natives.efcore` is `{runtime, versions}`;
  `host.servers` lists id, reported version, address and CPU set. The ledger line adds `pending` and
  `allocBytesPerOp` per row and `servers`. All of these appear only when a data row is selected.

### 3.9 `BenchCommand`

One registry, from row id to a runner taking the parsed inputs, options, warmup and passes. `list` prints its keys
and `run` dispatches through it, so a registered third row runs its own runner, never `PngEncodeRow`, and an id the
registry lacks is "unknown row" (exit 2). This is media row 6. The PNG rows keep their "takes no options" check and
outputs. No data row is registered: each driver epic registers its own (§3.12).

### 3.10 The bench job

- **Input.** `bench_rows` (string; empty means every row) reaches the shell only through `env:`, as `references`
  and `fuzz` do; a step refuses a value outside `^[a-z0-9.*,-]*$`; `inputs.bench_rows` joins the concurrency group.
- **Order.** Checkout; host check with `run.py --preflight` (so a host without AVX2 stops before anything expensive);
  `run.py --plan`; LFS for the planned corpora only, nothing when there are none; .NET set-up and the NativeAOT
  publish; then, when the plan names services, `tools/data/servers.py up <services> --out "$RUNNER_TEMP/servers.json"`
  with ghr's per-runner Compose project (no `--project`; when pinning is kept the job passes `--compose-project
  "$COMPOSE_PROJECT_NAME"` and fails if it is unset); the Benchmark step with `--servers` and `--rows`; and
  `servers.py down --out "$RUNNER_TEMP/servers.json"` in an `if: always()` step.
- **Timeout.** 45 minutes stays unless the probe's projection (§3.11) exceeds it; then the plan raises it to that
  projection (decision 15).
- The job still refuses combined inputs and runs alone.

### 3.11 Delivery and testing

One plan on `feat/data-benchmark-rows` in `../darkraise-framework-ef`.

**First task: the dev-host probe,** before `run.py` changes. It builds `efcore-bench`, starts the servers in a
Compose project and servers file of its own (`servers.py up --project darkraise-bench --out <scratch>/servers.json`,
then `down`), never the worktree's default project that the data tests use, and runs every row's reference side
under the protocol, under the memory cap. It records: each row's round spread and the first-against-last timed pass
medians (A12); the warm-up floor that settles them; `bykey` and `insert` with the containers unpinned and pinned;
`data.postgres.driver.bykey` through the published port and through the bridge address; SQL Server's insert spread
on its own; seconds per row, and the projected wall time of a full run with both sides present (twice the
measuring time plus set-up and floor). Pinning, its flags, A11 and its tests are built only if pinned is tighter or
unpinned misses A12; the bridge address only if it is reachable and tighter. If A12 is missed, warm-up floor and
pass sizes may change, and nothing else in §3.1.

**Tests,** extending the existing files: `tools/tests/test_bench_run.py` (pending rows, data-row table checks,
`servers` map, `--plan`, `--preflight`, prefix selection, connection files, seed failure, cold start through a fake
child, pinning through a fake `docker` if built, report rewritten per row, new report and ledger fields, PNG-only
report unchanged); `tools/tests/test_workflows.py` (input, validation, concurrency, step order, conditional servers
and LFS, `down` in `if: always()`); `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs` (the registry);
`tests/Darkraise.Tests/Benchmarks/BenchRowsTests.cs` (the 40 rows' shape, goldens of `RowChecksum`, `BenchDataset`
and each operation's expected checksum, full pages).

**End of the epic.** The branch is pushed; after its push run is green, `gh workflow run ci.yml --ref
feat/data-benchmark-rows -f bench=true -f bench_rows='data.*'`; the report is downloaded and its ledger line is
committed to `tests/Darkraise.Benchmarks/results.jsonl`. If that dispatch misses A12 on the pool (decision 13), no
ledger line is committed, the branch is not merged, and the spreads go to the owner with the options: longer passes,
another host, a wider band.

### 3.12 Handed to later epics

| Epic | Adds the Darkraise side of |
|---|---|
| 10 (PostgreSQL driver) | `data.postgres.driver.*` |
| 13 (basic LINQ), recorded at 15 (R28) | `data.postgres.orm.*` (`orm.insert` needs epic 12) |
| 20, 21 (MySQL) | `data.mysql.driver.*`, then `data.mysql.orm.*` |
| 22, 23 (SQL Server) | `data.sqlserver.driver.*`, then `data.sqlserver.orm.*` |
| 24 to 26 (SQLite) | `data.sqlite.driver.*`, then `data.sqlite.orm.*` |
| 29 (R42) | `gated: true` on every data row, or the owner's ruling per miss |

For each of its rows, an epic registers a runner in `BenchCommand` that reads §3.4's connection file and runs the
row's query of §3.1 through `TimeAsync`, then removes the row's `managed` key.

## Acceptance

A1. [test, high] `rows.json` declares exactly the 40 rows of §3.1, ten per provider, each with its `operation`, `provider`, options, bar (0.5 for `orm.coldstart`, 1.2 otherwise), `"managed": "pending"`, `"native": "efcore"`, `"corpus": null` and `"gated": false`, and the `servers` map names a Compose service of `tools/data/compose.yml` for each server provider.
A2. [test, neg, high] With a registry holding a third row, `darkraise-bench run <third>` runs that row's runner and not `PngEncodeRow`; an id the registry does not hold exits 2 with "unknown row"; `list` prints exactly the registry's ids.
A3. [test, neg, high] A run selecting only `png.decode` and `png.encode` writes a report, summary and ledger line with exactly today's fields; no `servers`, `allocBytesPerOp`, `pending` or `versions` key appears.
A4. [test, high] For a pending row, `run.py` runs only the native side for every round and reports `managedMs`, `ratio` and `spread` null and `pending: true`; the ledger accepts it, and refuses a report with those nulls on a row that is not pending.
A5. [test, neg, high] A pending row that `darkraise-bench list` prints is a harness error naming the row, and no row runs.
A6. [test, high] Golden values in `BenchRowsTests`: `RowChecksum` of a fixed set of rows covering null and every column type of §3.2 (including `1.5` and `1.50`, which hash equal, and `DateTime` values of different `Kind`, which hash by ticks), the checksum of `BenchDataset`'s 10,000 rows, and each operation's expected checksum; every fixed page of `orm.page` holds 50 rows.
A7. [test, neg, high] A row whose results carry different checksums (between rounds or sides) fails with a checksum error, and a side whose pass differs from the dataset's expectation exits non-zero and fails the row; the other rows still run.
A8. [test, high] For an `orm.coldstart` row, each timed pass is the time from launching the child to reading its `first-row` line; warm-up launches are untimed; a child that prints another first line, exits non-zero after it, or outlives `--timeout` fails the row with its stderr kept and its process group killed.
A9. [test, high] A steady-state data row reports `allocBytesPerOp.native` as a positive number, and an `orm.coldstart` row reports it null.
A10. [test, high] `--rows` accepts ids and `*`-suffixed prefixes; `data.postgres.*` selects exactly the ten PostgreSQL rows; an id or prefix matching no row exits 2; `--plan` prints the corpora and services of the selection.
A11. [test, high] If pinning is built (§3.11): with a server row selected, `run.py` pins every container of the named project to CPUs excluding `host.pinnedCpu`, records the CPU set it read back, and a failed or differing update, or a mask of one CPU, is a harness error before any row.
A12. [demo, confirmed] On the dev-host probe and on the end-of-epic dispatch, every steady-state data row's reference round medians lie within ±10% of their median, and each row's first-timed-pass median is within 5% of its last-timed-pass median.
A13. [test, high] A seed failure for one provider fails every row of that provider with the seed's stderr kept, and the other providers' rows still run.
A14. [test, high] The bench job runs `run.py --preflight` before the publish and the servers, takes the LFS corpora and services from `run.py --plan`, starts `servers.py up` only when a service is planned and without `--project`, runs `servers.py down` with the same `--out` in an `if: always()` step, passes `bench_rows` through `env:` with the pattern check, and has `bench_rows` in its concurrency group.
A15. [test, neg, high] `tools/benchmarks/efcore/EfCoreBench.csproj` is not in `Darkraise Framework.slnx` and no project references it; `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` and `src/Darkraise/Darkraise.csproj` have no `PackageReference`.
A16. [demo, confirmed] The end-of-epic dispatch with `bench_rows='data.*'` finishes inside the bench job's timeout with every data row green and pending, each with a reference median, `allocBytesPerOp` and `versions`, and its ledger line is committed; if the probe projects that a full run with both sides present exceeds 45 minutes, the plan raises the job's timeout to that projection (decision 15).
A17. [demo, high] `tests/Darkraise.Benchmarks/README.md` documents data rows (connection file and TLS off, tables and store types, row checksum encoding, dataset check, cold-start timing with a warm page cache, warm-up floor, pending rows, `bench_rows`, the network path, the two steps of §3.12), and `CLAUDE.md`'s CI section names `bench_rows` and the servers in the bench job.
A18. [test, high] Media benchmark register row 6 reads `done` with a note naming this epic, and data programme register row 9 names this spec.
A19. [test, neg, high] `efcore-bench seed` issues no `CREATE DATABASE` or `DROP DATABASE`: it drops and creates only `bench_customer` and `bench_insert` (and for SQLite deletes only its own file), and the dev-host probe uses its own Compose project, never the worktree's default one.
A20. [test, high] The connection file `run.py` writes is mode 0600, carries `id` and `tls: "off"` for each server provider, and a side given a `tls` it cannot honour exits 2.

## Riskiest assumption

That a database row's timing on the pool is stable enough to compare against a 1.2x bar while the server runs on
the same host, and that the JIT reference reaches steady state within its warm-up floor. If either is wrong, the
baselines measure noise or warm-up, and every later ratio inherits that. Evidence: none yet; the PNG rows' spreads
(`tests/Darkraise.Benchmarks/results.jsonl`: 1.44 to 1.52 around 1.48) come from CPU-only work. **unverified — the
plan's first task verifies it** on the dev host (§3.11) before `run.py` changes, and the end-of-epic dispatch
confirms it on the pool (A12).

## Critic findings

Folded into Fable's round 1 (`.dforge/spec-review-2026-11-29-data-benchmark-rows-design-1-report.md`): 1 Blocker,
3 High, 18 Medium, 9 Nit; every finding is fixed in the text above by the ruling named.

- [Blocker] Seed's `EnsureDeleted`/`EnsureCreated` cannot recreate the database on SQL Server and drops one other
  work uses — fixed: §3.2 Seed and §3.11's own project (rulings "Seed scope", "Local runs' servers"; A19).
- [High] Connection file has no transport-security setting — fixed: §3.4 `tls: off` (A20).
- [High] Row checksum depends on representation and checks the reference only against itself — fixed: §3.5
  canonical encoding and dataset check (A6, A7).
- [High] A15 false on today's tree — fixed: A15 reworded.
- [Medium] JIT warm-up by pass count — fixed: §3.3 warm-up floor. Pinning built before proven, failure undefined —
  fixed: §3.8, §3.11. `docker-proxy` path — fixed: §3.8 network path, §3.11. Fixed Compose project — fixed: §3.10.
  Job cannot learn corpora and services — fixed: `servers` map, `--plan`. Reference argv contradicts `run.py` —
  fixed: §3.3 Commands. Rows in prose, `page` a scan — fixed: §3.1 expressions, §3.2 index and full pages. Driver
  use unstated — owner, decision 12. Killed run loses its report; host check late — fixed: §3.8
  report per row, §3.10 `--preflight`. Setup overload uncalled and protocol duplicated — fixed: §3.4 `TimeAsync`
  linked. Allocation unit undefined — fixed: §3.4. SQLite on disk — fixed: §3.2 `/dev/shm`. Reference build
  unstated — fixed: §3.3. Pool half of the risk has no outcome — owner, decision 13. Ledger fields
  unnamed — fixed: §3.8. `bench_rows` free string, cancels itself — fixed: §3.10. A2 passes today — fixed: A2.
  Cold-start failure cases open — fixed: §3.5.
- [Nit] `docker` in the tool line; reference identity (`sqlite_version()`, reported server version); build servers
  during measurement; column names and `Notes` bound; A17 README only; `down` without `--out`; register row 7's
  acceptance; MySQL reference licence and strength; no push run compiles `efcore-bench` — each fixed in §3.2, §3.3,
  §3.8, §3.10, A14 or A17; the last accepted as designed (§3.3 Build).

## Review rulings

Fable, spec review round 1 (2026-11-29), 26 rulings, applied above:

- Seed scope: only the two tables, never a database (§3.2).
- EF Core's schema is fair only with pinned store types per provider (§3.2 table).
- Local runs use their own Compose project and servers file (§3.11).
- The bench job takes ghr's per-runner project; `--compose-project "$COMPOSE_PROJECT_NAME"` only with pinning (§3.10).
- `docker update` pinning by `run.py` is sound, built only if the probe shows it helps, with read-back and failure rules (§3.8).
- Network path: probe published port against bridge address; use the bridge only if reachable and tighter (§3.8).
- Cold start timed in `run.py` from `Popen` to `first-row`, with deadline, kill and failure rules (§3.5).
- JIT warm-up: a wall-time floor in the reference tool, set from the probe, recorded (§3.3).
- Reference build settings fixed in the project file; JIT without ReadyToRun (§3.3).
- 40 rows fit 45 minutes reference-only by estimate; the probe projects the both-sides run (§3.11, A16).
- One connection file per provider, with `id` and `tls`, mode 0600 (§3.4).
- Value-canonical checksum encoding; hashing inline in every timed pass (§3.5).
- Each side checks its result against the dataset's expected checksum (§3.5).
- Allocation column per unit of work, setup excluded (§3.4).
- Reference argv is the existing native argv with `operation` = `<layer>.<op>` (§3.3).
- Exact LINQ and SQL per row, fixed sequences, ten countries, index on `(country, created)`, full pages (§3.1, §3.2).
- SQLite on `/dev/shm`, engine defaults stated; SQL Server insert spread reported alone (§3.2).
- `servers` map in `rows.json` and `run.py --plan` for corpora and services (§3.8).
- `bench_rows` through `env:`, pattern-checked, in the concurrency group (§3.10).
- No `docker` or `dotnet` in the tool line (§3.3, §3.8).
- `BenchProtocol.cs` linked with `TimeAsync` (§3.4).
- Ledger and report fields named; `ledger` checks nulls (§3.7, §3.8).
- Report rewritten after each row; `--preflight` step first (§3.8, §3.10).
- MySQL reference stays Oracle's; not a porting source (§3.3).
- A15 reworded.
- A2 reworded.
