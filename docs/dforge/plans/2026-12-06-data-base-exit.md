# Data base exit: sample app and EF Core porting guide Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close stage D2: a NativeAOT sample app runs eleven self-checking scenarios against PostgreSQL in CI on linux-x64 and win-x64, a porting guide maps every member of the everyday EF Core types to Darkraise and is checked against a committed EF Core inventory, and the PostgreSQL benchmark rows get a recorded Darkraise side.

**Architecture:** `tools/data/servers.py` gains a throwaway PostgreSQL cluster built from installed binaries (`native-up`/`native-down`) and a `connection` command, so the Windows dispatch runs the data suites and the sample against PostgreSQL 17 without touching the runner's installed server. The sample (`samples/Darkraise.Data.Sample`) uses only the public data API through `AddDbContext`. The guide (`src/Darkraise/Data/PORTING.md`) is held to `tools/data/efcore-inventory.txt`, written by a hand-run tool, by guard tests in `tests/Darkraise.Tests/Data/Porting` that also read the sample's metadata.

**Tech Stack:** .NET 10 (BCL only in `Darkraise`), NativeAOT, xUnit v3 (`Darkraise.Tests`), `System.Reflection.Metadata`, Python 3 tool tests (`unittest`), GitHub Actions (`ubuntu-24.04`, `windows-latest`, `macos-latest`), PostgreSQL 14/18 containers and the Windows image's PostgreSQL 17, EF Core 10.0.15 with Npgsql's provider 10.0.4 (inventory tool only).

**Spec:** docs/dforge/specs/2026-12-06-data-base-exit-design.md

**Execution:** inline — `claude --model opus --effort high` — Task 1 scores 8 with risk 3 (a tool that deletes directories it derives from `--out` and must never touch an installed server, and the spec's riskiest assumption)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core --exclude-trait Category=Corpus && timeout 1200 python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 1 — consented 2026-12-06

**Worktree setup:** none — the plan works in place in `/root/repositories/darkraise-framework-ef` on `feat/data-base-exit`

**Plan review:** 2026-12-06 — dforge:judge-opus — executability 13 / coherence 13 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- `src/Darkraise` changes only for a defect the sample or the benchmark run exposes (spec §2): no new public type or member, no `PackageReference` in `src/Darkraise/Darkraise.csproj`, no new warning (`tools/warnings.sh core`). A defect is fixed test first (a failing test under `tests/Darkraise.Tests/Data` or a behaviour row in `tests/Darkraise.Data.Testing`), recorded as a row of `docs/dforge/registers/2026-12-06-data-base-exit.md` with `scripts/register add`, and reviewed under gate 9; a fix that is more than a local change goes to the ruling seat. A fix under a fuzz target's source paths owes that target a clean hour again (gate 4).
- No project under `tests/` or `samples/` gets a direct `PackageReference` to a `Microsoft.EntityFrameworkCore*` or `Npgsql*` package; only `tools/data/efcore-inventory/EfCoreInventory.csproj` and the existing `tools/benchmarks/efcore/EfCoreBench.csproj` reference them. No new project under `src/` (gate 2).
- The sample project carries `OutputType Exe`, `TargetFramework net10.0`, `AssemblyName darkraise-data-sample`, `PublishAot`, `IsAotCompatible`, `InvariantGlobalization`, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended`, `NoWarn DRDATA001`, `Nullable enable`, `ImplicitUsings enable`, `LangVersion latest`, and references `src/Darkraise/Darkraise.csproj` only.
- `DARKRAISE_DATA_TESTS` never appears in a workflow (`tools/tests/test_workflows.py:779`); CI runs every behaviour test.
- Every `initdb`, `pg_ctl`, `pg_isready` and `psql` call `servers.py` makes passes `-D <out>.cluster` or an explicit host `127.0.0.1`, port and user `darkraise`, and runs with every variable whose name starts with `PG` removed from its environment, `PGCLIENTENCODING=UTF8` added back on `psql` calls only (spec §3.6, ruling "A21").
- The sample never prints its connection string; CI passes it in `DARKRAISE_SAMPLE_CONNECTION`, never on a command line.
- Pushes: `ALLOW_PUSH=1 git push origin feat/data-base-exit` only, at the end of Task 1 (and its fix commits), at the start of Task 9 (the benchmark dispatch, which also carries the sample's first CI runs) and in Task 10 (spec Decision 9); never `master`, never a tag. A push run superseded by a later push is cancelled (`gh run cancel <id>`) unless it is the run a gate reads.
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` do it themselves). A filtered xUnit run is `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~<text>"`. One tool test module runs as `timeout 900 python3 -m unittest discover -s tools/tests -p '<file>' -v`.
- NativeAOT publishes on the dev host: check `df -h /tmp` first and give `mktemp -d` a directory under the worktree's `obj/` when under 2 GB is free; `export SAMPLE_OUT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1200 dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -r linux-x64 -o "$SAMPLE_OUT" -m:2'; dotnet build-server shutdown`. After a killed `ilc`, delete `obj/**/native/<name>.o` before the next publish.
- Local servers: `export SERVERS=$PWD/obj/data-servers.json; python3 tools/data/servers.py up --out "$SERVERS" postgres-14 postgres-18`, and `python3 tools/data/servers.py down --out "$SERVERS"` before the task ends. Kill only processes you started.
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative, no attribution; `docs/dforge` is git-ignored, so its files are staged with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

Spec sections are cited as §n; spec rulings as "ruling: <first words>" (spec `## Review rulings`, which govern §3 where they amend it).

- **C1 Throwaway cluster** (`tools/data/servers.py`). `native-up --out <file> [--bin <dir>] [--timeout <seconds>]` (default timeout 180) and `native-down --out <file>`. Paths: `<file>.cluster` (data directory, `server.log` inside), `<file>.certs` (`ca.crt` and the server pair from `_certificates`, plus `pg_hba.conf` copied from `tools/data/postgres/pg_hba.conf`). Binaries from `--bin`, else `PGBIN`; required names `initdb`, `pg_ctl`, `pg_isready`, `psql`, `postgres` (with `.exe` on Windows) in that directory and `openssl` on `PATH`. Messages on stderr, exit 1, nothing written: `servers: <name> not found in <dir>` (or `servers: openssl is not installed`; `servers: no PostgreSQL binaries: pass --bin or set PGBIN`), `servers: <file>.cluster exists; run servers.py native-down --out <file> first`. A failure after `initdb` started stops the cluster if `pg_ctl start` ran, deletes `<file>.cluster` and `<file>.certs`, writes no servers file, prints `servers: <what failed>` and exits 1; a readiness timeout also prints the last 50 lines of `server.log`. Every `psql` connection is the single `-d` argument `host=127.0.0.1 port=<port> user=darkraise dbname=<db> sslmode=verify-full sslrootcert=<file>.certs/ca.crt` (plan ruling, spec `## Review rulings`). On success stdout is `<file>` then `postgres-<major> 127.0.0.1:<port> version <server_version> started in <s> s`, and `<file>` holds a one-entry list `{"id": "postgres-<major>", "provider": "postgres", "version": "<major>", "host": "127.0.0.1", "port": <port>, "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test", "ca": "<file>.certs/ca.crt", "roles": ROLES}`. `native-down` runs `pg_ctl stop -D <file>.cluster -m fast` when `<file>.cluster` exists (a failing stop is printed, never fatal), then deletes the cluster, the certificates and the servers file; exit 0, also when nothing exists.
- **C2 Connection string** (`servers.py connection --out <file> [--database <name>] <id>`). Prints one line `Host=127.0.0.1;Port=<port>;Username=<user>;Password=<password>;Database=<database or the entry's>;SSL Mode=VerifyFull;Root Certificate=<ca>`, exit 0. No such entry: `servers: no server <id> in <file>`, exit 1; an entry whose provider is not `postgres`: `servers: <id> is not a PostgreSQL server`, exit 1.
- **C3 Sample command line** (`samples/Darkraise.Data.Sample`, executable `darkraise-data-sample`). `darkraise-data-sample [--connection <string>]`, else `DARKRAISE_SAMPLE_CONNECTION`. Neither, or any other argument: stderr `usage: darkraise-data-sample [--connection <string>]` and `       or set DARKRAISE_SAMPLE_CONNECTION`, exit 2, no connection opened. Scenario order and names: `schema`, `create`, `read`, `query`, `projection`, `update`, `delete`, `raw-sql`, `transaction`, `constraint`, `cleanup`. Each prints `ok <name>` or `FAIL <name>: <expected> / <read>`; an unexpected exception prints `FAIL <name>: <exception type name>: <message>`, with ` (SQLSTATE <code>)` appended for a `DatabaseServerException`; no stack trace. All passed: last line `11 scenarios passed`, exit 0. A failure: the remaining scenarios are skipped, `cleanup` runs (its own `FAIL cleanup:` line printed, the first failure kept), exit 1. Context: `CatalogueContext` registered with `AddDbContext<CatalogueContext>(o => o.UsePostgres(connection, p => p.ManageDatabase()))`; the database is the connection string's (`darkraise_sample` in CI).
- **C4 Inventory file** (`tools/data/efcore-inventory.txt`, written by `tools/data/efcore-inventory/EfCoreInventory.csproj`, assembly `efcore-inventory`). Line 1 `# EF Core 10.0.15, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4`; then per type of §3.3's list, sorted by full name ordinally, a line `<full type name>` followed by `<full type name>|<member>` lines sorted ordinally; generic types in C# form with their own parameter names (`Microsoft.EntityFrameworkCore.DbSet<TEntity>`); constructors `.ctor`; an attribute type has its type line only. Member definition: §3.3. `dotnet run --project tools/data/efcore-inventory -- <output>` writes it; `-- --check <file>` exits 0 when equal, else prints `inventory: <file> differs at line <n>` and exits 1; a missing type prints `inventory: type <name> not found` and a wrong loaded version `inventory: <assembly name> is <version>, the header names <version>`, both exit 1.
- **C5 Guide model** (`tests/Darkraise.Tests/Data/Porting/PortingGuide.cs`, namespace `Darkraise.Tests.Data.Porting`, all `internal`). `sealed record GuideRow(string? Section, string EfCore, string Status, IReadOnlyList<string> Darkraise, string Note, int Line)`: `Section` is the type's full EF Core name for a row under `## API tables`, null under `## Darkraise only`; cells are trimmed with code-span backticks removed; `Darkraise` is empty for `-` and split on `, ` otherwise. `sealed class PortingGuide` with `static PortingGuide Parse(string markdown)`, `IReadOnlyList<string> Sections` (every `###` heading under `## API tables`, backticks removed) and `IReadOnlyList<GuideRow> Rows`. `sealed class EfCoreInventory` with `static EfCoreInventory Parse(string text)`, `string Header` (line 1) and `IReadOnlyDictionary<string, IReadOnlyList<string>> Types` (an attribute type maps to an empty list). `static class DarkraiseMembers`: `string NameOf(Type type)` (no namespace, generic parameters by their own names: `DbSet<TEntity>`), `IReadOnlyList<string> Of(Type type)` (§3.3's member definition over public or protected members, `protected internal` included, `private protected` excluded, declared on the type). `static class PortingRules`: `IReadOnlyList<string> Check(PortingGuide guide, EfCoreInventory inventory, Assembly darkraise, bool requireEveryDarkraiseMember = true)` (rules 1-4, one line per offender naming the line and the cell; `false` skips rule 4, for fixtures only), `IReadOnlyList<string> CheckVersions(string header, string inventoryProject, string benchProject)` (rule 5; the project texts, not paths), `IReadOnlyList<string> CheckPackageReferences(string repositoryRoot)` (rule 6, one line per `<project path>: <package>`), `IReadOnlySet<string> Offered(PortingGuide guide)` (every Darkraise name on a `supported`, `different` or `darkraise-only` row) and `IReadOnlyDictionary<string, string> AttributeStatuses(PortingGuide guide)` (an attribute section's EF Core type full name to its row's status).
- **C6 Sample usage reader** (`tests/Darkraise.Tests/Data/Porting/SampleUsage.cs`, `internal static class SampleUsage`). `IReadOnlyList<string> Read(string assemblyPath, Assembly darkraise)`: the distinct uses of §3.4 as `Type.Member` names in C5's form (`DbSet<TEntity>.Add`, `DbContext.Database`, `DbContext.OnModelCreating`, `DbContextOptionsBuilder<TContext>..ctor`), only for declaring types in `Darkraise.Data*` namespaces, plus each `System.ComponentModel.DataAnnotations[.Schema]` attribute put on a type or member, as its full type name (`System.ComponentModel.DataAnnotations.KeyAttribute`). `IReadOnlyList<string> Unoffered(IReadOnlyList<string> uses, PortingGuide guide)`: each member use not in `PortingRules.Offered`, and each attribute whose `AttributeStatuses` entry is missing or not `supported`/`different`.
- **C7 Windows job steps** (`.github/workflows/ci.yml`, job `windows`, in this order after `Imaging editor tests`): `Publish the data test app` (id `data-aot`, unchanged), `Publish the data sample` (id `data-sample`, Task 4), `Data test app (no server)` (results `${{ github.workspace }}/test-results/data-aot-no-server/data-aot-no-server.trx`), `Installed server state` (id `installed-server`), `Start database server` (id `data-server`), `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`, `Data sample (win-x64)` (Task 4), `Stop database server`, `Installed server unchanged`, `Summary`. Servers file `${{ runner.temp }}/data-servers.json`; `DARKRAISE_DATA_REQUIRE: postgres-17`; result directories `test-results/data` and `test-results/data-aot`; Summary suites `data-aot-no-server`, `data`, `data-aot`, each added only when its directory exists.
- **C8 Linux job steps** (`.github/workflows/portable-tests.yml`, job `linux`): `Publish the data sample` (id `data-sample`) after `Data driver selection` and before `Start database servers`; `Data sample (linux-x64)` after `Data runs agree` and before `Stop database servers`.

## Assumptions (evidence)

- `windows-latest` ships PostgreSQL 17.12 under `C:\Program Files\PostgreSQL\17` with `PGBIN` (`C:\Program Files\PostgreSQL\17\bin`) and `PGDATA` (`C:\PostgreSQL\17\data`) set and the `postgresql-x64-17` service stopped (https://github.com/actions/runner-images/blob/main/images/windows/Windows2025-VS2026-Readme.md, read 2026-12-06). That `initdb`/`pg_ctl` run from the runner account, that `openssl` is on the job's `PATH`, that the repository's `pg_hba.conf` loads there, that `citext` and `md5` work, and that .NET's TLS client (SChannel) validates the test CA's certificate are unverified — Task 1 verifies them (spec §Riskiest assumption).
- ubuntu-24.04 has PostgreSQL 16 binaries under `/usr/lib/postgresql/16/bin` (spec §3.6, inference) — unverified, Task 1 verifies it in the push run's Tool tests step, where the round trip fails rather than skips without binaries.
- This host has no PostgreSQL binaries (`ls /usr/lib/postgresql` fails, 2026-12-06) and runs as root (`id -u` prints 0), and `initdb` refuses root, so the round-trip tool test skips locally and runs only in CI.
- The test server certificate names `IP:127.0.0.1` (`tools/data/servers.py:368`), and libpq checks IP subject names under `verify-full` since PostgreSQL 14, so `psql` reaches the cluster at `127.0.0.1` with `sslmode=verify-full`.
- The module has no `HasPrecision` (`src/Darkraise/Data/Metadata/Builders/PropertyBuilder.cs` offers `HasColumnName`, `HasColumnType`, `HasDefaultValueSql`, `HasMaxLength`, `IsRequired`, `ValueGeneratedNever`, `ValueGeneratedOnAdd`, `ValueGeneratedOnAddOrUpdate` and `HasConversion<string>` for enums, read 2026-12-06), so the sample sets its price column with `HasColumnType`.
- `DARKRAISE_DATA_TESTS` may not appear in a workflow (`tools/tests/test_workflows.py:779`), so the TLS client is isolated by the ruling in C1, not by a filtered run.
- The Windows job's `Build` step builds the solution in Release (`.github/workflows/ci.yml`, step `Build`, read 2026-12-06), so `tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll` and the sample's build output exist for the later steps.
- The Linux data steps use `--minimum-expected-tests 238` with four servers (`.github/workflows/portable-tests.yml`, steps `Data tests` and `Data tests (NativeAOT)`, read 2026-12-06); the Windows floor starts at 12 (one more than the 11 server-less rows) and Task 10 raises it to the first green run's counts (§3.6).
- `PlatformFixture` finds a built project under `bin/<configuration>/<tfm>/` named by this assembly's own output path (`tests/Darkraise.Tests/Testing/Platform/PlatformFixture.cs:9-13`), and `PlatformFixture.RunProcess(fileName, args, timeout, started)` returns exit code, standard output and standard error but takes no environment (`PlatformFixture.cs:24`); Task 8 adds an optional `environment` parameter and reuses both for the sample.
- EF Core 10.0.15, Relational 10.0.15 and Npgsql's provider 10.0.4 are in `~/.nuget/packages` and pinned by `tools/benchmarks/efcore/EfCoreBench.csproj` (read 2026-12-06); there is no `Directory.Packages.props`, so the inventory project pins versions in its own `PackageReference`s.
- `Darkraise.Tests` reaches EF Core 10.0.3 transitively through `Darkraise.Api` (spec §3.4 rule 6), which rule 6 leaves alone because it reads direct `PackageReference`s only.
- Plan review round 1 scored executability 13 and coherence 13 (borderline): every Important finding behind them is fixed in this revision (the Windows pin in `test_workflows.py`, pushes limited to the consented points, rule 4's parameter in C5, the enum stored as text, the `AddRange` receiver, `value__` excluded, `PlatformFixture`'s environment parameter), and the Minor ones too; no second round runs, since none was Critical and no score was 8 or below.

## Task index

1. Throwaway PostgreSQL cluster and the Windows data steps
2. Sample project, model and first scenarios
3. The remaining sample scenarios and its README
4. The sample in CI
5. EF Core inventory tool and version guards
6. Porting guide rules
7. The porting guide
8. Sample usage guard
9. Benchmark record
10. Documentation, register closures and the final dispatch

---

### Task 1: Throwaway PostgreSQL cluster and the Windows data steps

**Files:**
- Modify: `tools/data/servers.py` (`main`; new `native_up(args)`, `native_down(args)`, `connection(args)` and their helpers)
- Modify: `.github/workflows/ci.yml` (job `windows`)
- Test: `tools/tests/test_data_servers.py` (new classes `NativeServerTests`, `NativeRoundTripTests`, `ConnectionTests`), `tools/tests/test_data_base_exit.py` (new file, class `WindowsDataStepsTests`), `tools/tests/test_data_aot_test_app_acceptance.py` (`test_A10_no_step_of_the_job_sets_either_variable`, `test_A10_the_summary_step_adds_the_suite`), `tools/tests/test_workflows.py` (`test_windows_publishes_and_starts_the_app_with_no_server`)

**Interfaces:**
- Produces: C1, C2, C7 (all but the sample's two steps).

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-python

- [ ] **Step 1: Write the failing test**

Fake binaries are executable Python scripts written into a temporary `--bin` directory that append their argv and every environment variable starting with `PG` to a log file and answer as the real tool would (`postgres --version` prints `postgres (PostgreSQL) 17.12`; `psql ... -Atc "show server_version"` prints `17.12`; `pg_ctl start` writes 60 numbered lines to `<-D>/server.log`); the test sets `PGDATA`, `PGHOST`, `PGPORT` and `PGUSER` in its own environment before calling `servers.main`. `openssl` stays the real one.

- `tools/tests/test_data_servers.py::NativeServerTests::test_missing_binary_is_named_and_nothing_is_written` (unit): given a `--bin` directory with every fake except `initdb`, `main(["native-up", "--out", F, "--bin", D])` returns 1, stderr contains `servers: initdb not found in <D>`, and none of `F`, `F.cluster`, `F.certs` exists; fails today because `native-up` is not a command (argparse exits 2).
- `...::test_existing_cluster_refuses_and_changes_nothing` (unit): given `F.cluster/marker` exists, `native-up` returns 1, stderr contains `servers: <F>.cluster exists; run servers.py native-down --out <F> first`, the marker's bytes are unchanged and neither `F` nor `F.certs` exists; fails today for the same reason.
- `...::test_native_down_with_nothing_is_success` (unit): `main(["native-down", "--out", F])` returns 0 with none of the three paths present; fails today (no command).
- `...::test_calls_name_their_target_and_carry_no_pg_variable` (unit): with all fakes, `native-up` returns 0; every logged `initdb` and `pg_ctl` call contains `-D <F>.cluster`; every `pg_isready` call contains `-h 127.0.0.1`, `-p <port>` and `-U darkraise`; every `psql` call's `-d` value is `host=127.0.0.1 port=<port> user=darkraise dbname=<db> sslmode=verify-full sslrootcert=<F>.certs/ca.crt`; no logged environment holds a `PG*` variable except `PGCLIENTENCODING=UTF8` on `psql` calls; `initdb` got `-E UTF8 --locale=C -U darkraise --pwfile <path>` and that path no longer exists; `<F>.cluster/postgresql.conf` ends with lines setting `port`, `listen_addresses = '127.0.0.1'`, `ssl = on`, `ssl_cert_file`, `ssl_key_file` and `hba_file` (pointing into `<F>.certs`) and, off Windows, `unix_socket_directories`; `F` holds the one entry of C1 with `id` `postgres-17` and `version` `17` and the same keys as an `up` entry; fails today (no command).
- `...::test_a_failed_start_cleans_up_and_prints_the_log_tail` (unit): with a `pg_isready` fake that always exits 2 and `--timeout 1`, `native-up` returns 1, stderr holds lines 11 to 60 of `server.log` and not line 10, a `pg_ctl stop` call is logged, and none of `F`, `F.cluster`, `F.certs` exists; fails today (no command).
- `...::test_a_wrong_server_version_fails` (unit): with a `psql` fake answering `16.4` to `show server_version`, `native-up` returns 1, stderr names both `17` and `16.4`, and the three paths are gone; fails today (no command).
- `tools/tests/test_data_servers.py::NativeRoundTripTests::test_round_trip_changes_nothing_outside_its_paths` (integration): binaries from `PGBIN`, else the highest-numbered `/usr/lib/postgresql/*/bin`; skipped when none is found or the user is root, except under `GITHUB_ACTIONS=true`, where both fail the test; given `F` in a fresh temporary directory whose sibling file `keep.txt` is recorded with its bytes and mtime, `native-up --out F` returns 0, then the real `psql` with the entry's values and `sslmode=verify-full` returns `on` for `show ssl` and one row for `select 1 from pg_roles where rolname = 'darkraise_md5'` in `darkraise_test` and `select 1 from pg_extension where extname = 'citext'`; `native-down --out F` returns 0, the directory holds only `keep.txt`, unchanged; fails today (no command).
- `tools/tests/test_data_servers.py::ConnectionTests::test_prints_the_string_for_a_postgres_entry` (unit): given a servers file with a `postgres-18` entry, `main(["connection", "--out", F, "--database", "darkraise_sample", "postgres-18"])` prints exactly C2's line with `Database=darkraise_sample` and returns 0; without `--database` the entry's database is used; fails today (no command).
- `...::test_missing_and_non_postgres_entries_fail` (unit): `connection ... postgres-99` returns 1 with `servers: no server postgres-99 in <F>`; `connection ... mysql-8.4` returns 1 with `servers: mysql-8.4 is not a PostgreSQL server`; fails today (no command).
- `tools/tests/test_data_base_exit.py::WindowsDataStepsTests::test_steps_are_in_order` (unit): the `windows` job's step names hold, in this relative order, `Publish the data test app`, `Data test app (no server)`, `Installed server state`, `Start database server`, `Data tests`, `Data tests (NativeAOT)`, `Data runs agree`, `Stop database server`, `Installed server unchanged`, `Summary`; fails today because `Installed server state` is missing.
- `...::test_server_steps_run_only_after_the_server_started` (unit): `Start database server` has id `data-server`, `if` `${{ !cancelled() && steps.build.outcome == 'success' }}` and a run containing `servers.py native-up --out "${{ runner.temp }}/data-servers.json"`; `Data tests`, `Data tests (NativeAOT)` and `Data runs agree` each have an `if` containing `!cancelled()` and `steps.data-server.outcome == 'success'`, the last two also `steps.data-aot.outcome == 'success'`; both suites set `DARKRAISE_DATA_SERVERS` to `${{ runner.temp }}/data-servers.json` and `DARKRAISE_DATA_REQUIRE` to `postgres-17`, write to `test-results/data` and `test-results/data-aot`, and pass `--minimum-expected-tests` with an integer of at least 12; `Data runs agree` runs `--same-counts data=` and `data-aot=`; fails today (no such steps).
- `...::test_stop_and_comparison_always_run` (unit): `Stop database server` has `if: always()` and runs `native-down --out "${{ runner.temp }}/data-servers.json"`; `Installed server unchanged` has an `if` containing `always()` and `steps.installed-server.outcome == 'success'`; fails today.
- `...::test_no_server_run_keeps_its_own_suite` (unit): `Data test app (no server)` writes `test-results/data-aot-no-server/data-aot-no-server.trx`; the `Summary` run adds `--suite data-aot-no-server=`, `--suite data=` and `--suite data-aot=`, each behind a `[ -d <directory> ]` test; fails today because the step writes `test-results/data-aot/data-aot.trx`.

Extend `tools/tests/test_data_aot_test_app_acceptance.py`: `test_A10_no_step_of_the_job_sets_either_variable` checks only the steps up to and including `Data test app (no server)` (ruling: "Windows steps"), and `test_A10_the_summary_step_adds_the_suite` looks for `--suite data-aot-no-server=`; the second fails today. Extend `tools/tests/test_workflows.py::test_windows_publishes_and_starts_the_app_with_no_server` the same way: its `DARKRAISE_DATA_` check covers only the steps up to and including `Data test app (no server)`, and its Summary assertion expects `--suite data-aot-no-server=` instead of `--suite data-aot="$GITHUB_WORKSPACE/test-results/data-aot"`; the Summary assertion fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_servers.py' -v; timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_base_exit.py' -v; timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_aot_test_app_acceptance.py' -v`
Expected: the new tests FAIL (argparse `invalid choice: 'native-up'`, missing steps); `NativeRoundTripTests` is skipped on this host (root, no binaries).

- [ ] **Step 3: Implement**

1. `servers.py`: register `native-up` (`--out`, `--bin`, `--timeout`), `native-down` (`--out`) and `connection` (`--out`, `--database`, `id`) in `main`. `native_up` follows §3.6 steps 1-7 in order with C1's messages: check the binaries and `openssl` and the absent `<out>.cluster` before writing anything; the major version from `postgres --version`; `initdb -D <out>.cluster -E UTF8 --locale=C -U darkraise --pwfile <temporary file holding Darkraise_test_1>` (the file deleted in a `finally`); `_certificates(out, reuse=False)` (already writes into `certificate_directory(out)`, `<out>.certs`) and a copy of `POSTGRES_FILES/pg_hba.conf` there; the free port from binding `127.0.0.1:0`; the settings appended to the cluster's `postgresql.conf` with forward-slash paths, plus the WAL sizes the compose file gives PostgreSQL (`max_wal_size`, `min_wal_size`; read them from `compose.yml`'s postgres command so they never differ) and `unix_socket_directories = '<out>.cluster'` off Windows; `pg_ctl start -D <out>.cluster -l <out>.cluster/server.log -w -t <timeout>` with standard input, output and error set to `subprocess.DEVNULL` (no pipes the server could inherit); `pg_isready -h 127.0.0.1 -p <port> -U darkraise` polled until the deadline; then `psql` (C1's `-d` string, `-v ON_ERROR_STOP=1`) creating `darkraise_test` with `ENCODING 'UTF8' TEMPLATE template0`, running `POSTGRES_FILES/darkraise-roles.sql` against it with `-f`, and comparing `show server_version`'s major with step 1's. One helper builds every subprocess environment: `os.environ` minus every `PG*` name, plus `PGCLIENTENCODING=UTF8` for `psql`. Any failure after `initdb` starts runs the cleanup of C1 (stop if started, `shutil.rmtree` of exactly `<out>.cluster` and `<out>.certs`) before returning 1; `KeyboardInterrupt` cleans up the same way and re-raises. The servers file is written last, as `up` writes it.
2. `native_down` and `connection` as C1 and C2; `connection` reads the file `up` and `native-up` write and never prints anything but the one line or the error.
3. `ci.yml`, job `windows`: change `Data test app (no server)`'s results path to `test-results/data-aot-no-server/data-aot-no-server.trx` (keep `--minimum-expected-tests 11`). After it add, in C7's order: `Installed server state` (id `installed-server`, `if: ${{ !cancelled() && steps.build.outcome == 'success' }}`, PowerShell: the `postgresql-x64-17` service's `Status` and `StartType` and the `Get-FileHash` SHA256 of each of `postgresql.conf`, `postgresql.auto.conf`, `pg_hba.conf` and `pg_ident.conf` that exists under `$env:PGDATA`, one `name=value` line each, written to `${{ runner.temp }}/installed-server.txt`; the step fails when `PGDATA` is unset or none of the four files exists, so the later comparison never compares nothing); `Start database server` (C7, `python tools/data/servers.py native-up --out "${{ runner.temp }}/data-servers.json"`, `timeout-minutes: 10`); `Data tests` (`dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter-trait "Category=Database" --minimum-expected-tests 12 --timeout 600s --report-trx --results-directory "${{ github.workspace }}/test-results/data"`); `Data tests (NativeAOT)` (`& "${{ runner.temp }}/data-aot/darkraise-data-tests.exe" --results "${{ github.workspace }}/test-results/data-aot/data-aot.trx" --minimum-expected-tests 12`, `timeout-minutes: 10`); `Data runs agree` (`python tools/ci-summary.py --same-counts data=test-results/data data-aot=test-results/data-aot`); `Stop database server` (`if: always()`, `python tools/data/servers.py native-down --out "${{ runner.temp }}/data-servers.json"`); `Installed server unchanged` (`if: ${{ always() && steps.installed-server.outcome == 'success' }}`: recompute the same lines and fail, printing both sides, on any difference). The `if:` conditions are those of C7 and the tests above. The Summary step (bash) builds its `--suite` list like the Linux job's, with `[ -d ]` tests for the three data directories.
4. Run the module's tool tests, then every tool test.

- [ ] **Step 4: Run test to verify it passes**

Run: the three module runs of Step 2, then `timeout 1200 python3 -m unittest discover -s tools/tests -p 'test_workflows.py' -v` and `timeout 1200 python3 -m unittest discover -s tools/tests`.
Expected: PASS (`NativeRoundTripTests` skipped with its reason on this host).

- [ ] **Step 5: Commit**

```bash
git add tools/data/servers.py tools/tests/test_data_servers.py tools/tests/test_data_base_exit.py tools/tests/test_data_aot_test_app_acceptance.py tools/tests/test_workflows.py .github/workflows/ci.yml
git commit -m "feat(data): run PostgreSQL in the Windows dispatch"
```

- [ ] **Step 6: Push and verify on CI (Early CI)**

1. `ALLOW_PUSH=1 git push -u origin feat/data-base-exit`; `tools/ci-wait.sh --event push` must end green, its Tool tests step running `NativeRoundTripTests` (not skipped) on ubuntu-24.04 — that verifies the PostgreSQL 16 path assumption.
2. The verification dispatch (spec §Riskiest assumption, as amended by the plan ruling): `tools/ci-dispatch.sh --expect-step "Data test app (no server)" --expect-step "Installed server state" --expect-step "Start database server" --expect-step "Data tests" --expect-step "Data tests (NativeAOT)" --expect-step "Data runs agree" --expect-step "Installed server unchanged" windows=true`. Read, in this order: `Start database server`'s log (a failure there is the server side, the `psql` `verify-full` check included); then the `Tls.*` rows of the `data` suite (`gh run view <id> --log` around `Tls.`; a failure naming `SslPolicyErrors` or an `AuthenticationException` while `native-up` passed is the SChannel client); then the rest. A tool or workflow fault is fixed test first in a new commit, pushed and re-dispatched; a client TLS fault or any other module fault is a register row (`docs/dforge/registers/2026-11-30-data-postgres-driver.md`) and goes to the ruling seat before the next task. Record the green run id in the ledger: it is the evidence for data AOT test app register rows 4 and 11 (Task 10).

Expected: the push run green with `NativeRoundTripTests` passed; the dispatch exits 0 with every named step successful.

### Task 2: Sample project, model and first scenarios

**Files:**
- Create: `samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj`
- Create: `samples/Darkraise.Data.Sample/Program.cs`
- Create: `samples/Darkraise.Data.Sample/CatalogueContext.cs`
- Create: `samples/Darkraise.Data.Sample/Book.cs`
- Create: `samples/Darkraise.Data.Sample/Member.cs`
- Create: `samples/Darkraise.Data.Sample/Scenarios.cs`
- Modify: `Darkraise Framework.slnx` (`/samples/` folder)

**Interfaces:**
- Consumes: C2 (to build the local connection string).
- Produces: C3 (with four scenarios after this task).

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

These are command checks run by hand, not committed tests: Task 4 commits the CI step that holds the scenario output (A2) and Task 8 the exit-code test (A4).

- `samples/Darkraise.Data.Sample::four scenarios against postgres-14 and postgres-18` (e2e): with local containers up, `DARKRAISE_SAMPLE_CONNECTION="$(python3 tools/data/servers.py connection --out "$SERVERS" --database darkraise_sample <id>)" dotnet samples/Darkraise.Data.Sample/bin/Release/net10.0/darkraise-data-sample.dll` prints exactly `ok schema`, `ok create`, `ok read`, `ok cleanup`, `4 scenarios passed` and exits 0 for each id, and `select 1 from pg_database where datname = 'darkraise_sample'` returns no row afterwards; fails today because the project does not exist.
- `samples/Darkraise.Data.Sample::command line failures` (e2e): with no argument and the variable unset, exit 2 and C3's two usage lines on standard error, nothing on standard output; with `--connection "Host=127.0.0.1;Port=1;Username=u;Password=secret-x;Database=d"`, exit 1, a line starting `FAIL schema: `, a `FAIL cleanup: ` line, no line starting with whitespace followed by `at `, and `secret-x` absent from both streams; `--bogus` exits 2; fails today (no project).
- `samples/Darkraise.Data.Sample::NativeAOT publish` (e2e): the Global Constraints publish for linux-x64 succeeds under `TreatWarningsAsErrors` with no `IL` or `warning` line in its output; fails today (no project).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 dotnet build samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -m:2; dotnet build-server shutdown`
Expected: FAIL (`MSB1009: Project file does not exist`).

- [ ] **Step 3: Implement**

1. The project with the Global Constraints' properties; add it to the `/samples/` folder of `Darkraise Framework.slnx`.
2. `Book` (`long Id` identity key; `Isbn` with a unique index; `Title` and `Author` with `[Required]` and `[MaxLength]`; `DateOnly Published`; `decimal Price` with the fluent `HasColumnType("numeric(10,2)")` (the module has no `HasPrecision`, and EF Core's `[Precision]` is not reachable from a project that references `Darkraise` only); `Genre Genre` with `enum Genre { Fiction, History, Science }`, stored as text through the fluent `HasConversion<string>()`; `bool InStock`; `DateTimeOffset AddedAt`) and `Member` (`[Key] Guid Id` assigned by the client, configured `ValueGeneratedNever()`; `Name`; nullable `Email` with a unique index; `DateOnly JoinedOn`), annotations and the fluent API each for what it does best (§3.1). `CatalogueContext(DbContextOptions<CatalogueContext> options) : DbContext(options)` with `DbSet<Book> Books`, `DbSet<Member> Members` and `OnModelCreating` holding the fluent configuration (indexes, precision, table names).
3. `Program`: parse C3's arguments (exit 2 before any container is built); `ServiceContainer` with `AddDbContext<CatalogueContext>(o => o.UsePostgres(connection, p => p.ManageDatabase()))`; run the scenarios in order, each in a new scope resolving a new context, with a `finally` that awaits `context.DisposeAsync()` before the scope's `Dispose()`; a `ScenarioFailure` exception type carries `expected` and `read` for the `FAIL <name>: <expected> / <read>` form; other exceptions print C3's exception form, adding `(SQLSTATE <code>)` for `DatabaseServerException`; after a failure skip to `cleanup`, keep exit 1. Never print the connection string or an exception's stack trace.
4. `Scenarios`: `schema` (`EnsureDeletedAsync`, then `EnsureCreatedAsync` returns `true`), `create` (`context.Books.AddRange(...)` and `context.Members.AddRange(...)` of the fixed seed: at least six books across three genres and three members, every literal fixed, times in whole microseconds at offset zero; one `SaveChangesAsync`; every book's key is greater than 0 and every entry `Unchanged`), `read` (§3.1 item 3), `cleanup` (`EnsureDeletedAsync` returns `true`, a second call `false`). The seed lives in one static list the later scenarios compare against.
5. Run the three Step 1 checks with the containers up; stop them.

- [ ] **Step 4: Run test to verify it passes**

Run: the build of Step 2, the two e2e runs of Step 1 and the NativeAOT publish.
Expected: PASS: the exact four `ok` lines and `4 scenarios passed` on both servers, exit codes 2 and 1 as stated, a publish with no warning.

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Data.Sample "Darkraise Framework.slnx"
git commit -m "feat(samples): add the data sample's first scenarios"
```

### Task 3: The remaining sample scenarios and its README

**Files:**
- Modify: `samples/Darkraise.Data.Sample/Scenarios.cs`, `samples/Darkraise.Data.Sample/Program.cs` (the scenario list)
- Create: `samples/Darkraise.Data.Sample/Rows.cs`, `samples/Darkraise.Data.Sample/README.md`

**Interfaces:**
- Consumes: C3.
- Produces: C3 complete (eleven scenarios).

**Items:** 1
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `samples/Darkraise.Data.Sample::four scenarios against postgres-14 and postgres-18`**

- `samples/Darkraise.Data.Sample::eleven scenarios against postgres-14 and postgres-18` (e2e): the same run prints exactly `ok schema`, `ok create`, `ok read`, `ok query`, `ok projection`, `ok update`, `ok delete`, `ok raw-sql`, `ok transaction`, `ok constraint`, `ok cleanup`, `11 scenarios passed`, exit 0, and no `darkraise_sample` database remains; a second immediate run passes the same way; fails today because the run ends with `4 scenarios passed`.

- [ ] **Step 2: Run test to verify it fails**

Run: the e2e run against postgres-14.
Expected: FAIL (output ends `4 scenarios passed`).

- [ ] **Step 3: Implement**

1. `Rows.cs`: `GenreCount` (class, public parameterless constructor, settable `string Genre` and `long Count`) and `BookSummary` (a record whose constructor takes `Title`, `Author` and `Price`), as §3.1's table says.
2. Scenarios, inserted between `read` and `cleanup` in C3's order, each comparing with LINQ to Objects over the seed list and failing with `ScenarioFailure`: `query`, `projection`, `update`, `delete`, `raw-sql`, `transaction`, `constraint`, exactly as §3.1 items 4 to 10 say (orderings by `Published`, `Price` and the key only; `Select(b => new BookSummary(b.Title, b.Author, b.Price))`; `FromSql($"...{hole}...")` composed with `Where` and `OrderBy`; `SqlQuery<GenreCount>($"SELECT \"Genre\", count(*) AS \"Count\" FROM ... GROUP BY \"Genre\"")` compared as a set with the seed grouped by `Genre.ToString()` (the column holds the names `Fiction`, `History`, `Science`, Task 2's text conversion); `ExecuteSqlAsync` returning the changed row count; `await using` for each transaction; `Entry(book).State = EntityState.Detached` after the failed save).
3. `README.md`: what the sample shows, how to run it against a local server (`servers.py up`, `servers.py connection`, the variable), the exit codes, and a link to `src/Darkraise/Data/PORTING.md`.
4. Publish again with NativeAOT (no warning) and run the published binary against both servers.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 1 run, twice per server, with the JIT build and with the NativeAOT binary.
Expected: PASS: the eleven `ok` lines in order, `11 scenarios passed`, exit 0, no database left.

- [ ] **Step 5: Commit**

```bash
git add samples/Darkraise.Data.Sample
git commit -m "feat(samples): complete the data sample scenarios"
```

### Task 4: The sample in CI

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (job `linux`), `.github/workflows/ci.yml` (job `windows`)
- Test: `tools/tests/test_data_base_exit.py` (new classes `LinuxSampleStepsTests`, `WindowsSampleStepsTests`), `tools/tests/test_workflows.py` or `tools/tests/test_data_ci_services_acceptance.py` (only where a pinned step order breaks)

**Interfaces:**
- Consumes: C2, C3, C7.
- Produces: C7's two sample steps, C8.

**Items:** 1
**Depends on:** Task 1, Task 3
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_data_base_exit.py::LinuxSampleStepsTests::test_publish_step` (unit): `Publish the data sample` has id `data-sample`, `if` `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`, a run containing `dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -r linux-x64 -o "$RUNNER_TEMP/data-sample" -m:2`, and sits after `Data driver selection` and before `Start database servers`; fails today (no step).
- `...::test_run_step` (unit): `Data sample (linux-x64)` sits after `Data runs agree` and before `Stop database servers`; its `if` is `${{ !cancelled() && steps.data-servers.outcome == 'success' && steps.data-sample.outcome == 'success' }}`; its run names `postgres-14` and `postgres-18`, calls `servers.py connection` with `--database darkraise_sample`, sets `DARKRAISE_SAMPLE_CONNECTION`, runs `$RUNNER_TEMP/data-sample/darkraise-data-sample` under `timeout 300`, checks the last line equals `11 scenarios passed`, queries `pg_database` for `darkraise_sample` with `psql`, appends to `$GITHUB_STEP_SUMMARY`, and contains no `--connection`; fails today (no step).
- `tools/tests/test_data_base_exit.py::WindowsSampleStepsTests::test_publish_and_run_steps` (unit): `Publish the data sample` (id `data-sample`, `if` `${{ !cancelled() && steps.build.outcome == 'success' }}`, `-r win-x64 -o "${{ runner.temp }}/data-sample"`) sits after `Publish the data test app` and before `Installed server state`; `Data sample (win-x64)` sits after `Data runs agree` and before `Stop database server`, with an `if` containing `!cancelled()`, `steps.data-server.outcome == 'success'` and `steps.data-sample.outcome == 'success'`, a `timeout-minutes`, `postgres-17`, `servers.py connection`, `DARKRAISE_SAMPLE_CONNECTION`, `11 scenarios passed`, `pg_database`, `GITHUB_STEP_SUMMARY`, and no `--connection`; fails today (no steps).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_base_exit.py' -v`
Expected: the three new tests FAIL (step not found).

- [ ] **Step 3: Implement**

1. Linux (C8): `Publish the data sample` as tested, beside the data test app's publishes. `Data sample (linux-x64)` (`timeout-minutes: 12`, bash): for each of `postgres-14` and `postgres-18`, `DARKRAISE_SAMPLE_CONNECTION="$(python3 tools/data/servers.py connection --out "$RUNNER_TEMP/data-servers.json" --database darkraise_sample <id>)"` exported for one `timeout 300` run whose output is captured to a file and echoed; the step fails unless each run exits 0 and its last line is `11 scenarios passed`; then `psql` from the runner image, given the entry's host, port, user, password (in `PGPASSWORD`) and CA from the servers file (read with `python3 -c` and `json`) with `sslmode=verify-full`, connected to `darkraise_test`, must print nothing for `select 1 from pg_database where datname = 'darkraise_sample'`; each server's `ok`/`FAIL` lines are appended to `$GITHUB_STEP_SUMMARY` under a `### Data sample (<id>)` heading.
2. Windows (C7): `Publish the data sample` (win-x64) after `Publish the data test app`; `Data sample (win-x64)` (PowerShell, `timeout-minutes: 8`) doing the same against `postgres-17`, with `$env:PGBIN\psql.exe` for the check and the binary `${{ runner.temp }}/data-sample/darkraise-data-sample.exe`.
3. Update any pinned step list in `tools/tests/test_workflows.py` or `tools/tests/test_data_ci_services_acceptance.py` that the new steps break, keeping each test's intent.

- [ ] **Step 4: Run test to verify it passes**

Run: the Step 2 module, then `timeout 1200 python3 -m unittest discover -s tools/tests`.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_data_base_exit.py tools/tests/test_workflows.py tools/tests/test_data_ci_services_acceptance.py
git commit -m "ci(data): run the data sample on Linux and Windows"
```

The sample steps first run in CI on Task 9's push (Decision 9 consents to no push after Task 4).

### Task 5: EF Core inventory tool and version guards

**Files:**
- Create: `tools/data/efcore-inventory/EfCoreInventory.csproj`, `tools/data/efcore-inventory/Program.cs`, `tools/data/efcore-inventory.txt` (generated)
- Create: `tests/Darkraise.Tests/Data/Porting/PortingRules.cs` (rules 5 and 6 only), `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs`

**Interfaces:**
- Produces: C4; C5's `PortingRules.CheckVersions` and `PortingRules.CheckPackageReferences`.

**Items:** 2
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs::Rule5_a_version_other_than_the_projects_fails` (unit, theory): given the header `# EF Core 10.0.15, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4` and project texts referencing those versions, `CheckVersions` returns no line; with the inventory project at `Microsoft.EntityFrameworkCore` 10.0.16, or the bench project at `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.5, or the header naming 10.0.14, it returns one line naming the project or the header and both versions; fails today because `PortingRules` does not exist.
- `...::Rule6_a_direct_package_reference_under_tests_or_samples_fails` (unit): given a temporary root with `tests/A/A.csproj` holding `<PackageReference Include="Npgsql" Version="10.0.0" />`, `samples/B/B.csproj` holding `Microsoft.EntityFrameworkCore.Sqlite`, and `tools/C/C.csproj` holding `Microsoft.EntityFrameworkCore`, `CheckPackageReferences` returns exactly `tests/A/A.csproj: Npgsql` and `samples/B/B.csproj: Microsoft.EntityFrameworkCore.Sqlite`; fails today (no `PortingRules`).
- `...::The_committed_inventory_matches_both_tool_projects` (unit): `CheckVersions` over `tools/data/efcore-inventory.txt`'s first line and both committed project files returns no line, `CheckPackageReferences(CallSiteCensus.RepositoryRoot())` returns no line, and no inventory line ends with `|value__`; fails today because the inventory file does not exist.
- `tools/data/efcore-inventory::--check` (e2e): `dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt` exits 0 after the file is written, and exits 1 with `inventory: tools/data/efcore-inventory.txt differs at line <n>` after one member line is deleted from a copy; fails today (no project).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Porting"`
Expected: FAIL (compile error: `PortingRules` not found).

- [ ] **Step 3: Implement**

1. The tool project (`net10.0`, `Exe`, `AssemblyName efcore-inventory`, `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, `IsPackable false`; `PackageReference`s `Microsoft.EntityFrameworkCore` 10.0.15, `Microsoft.EntityFrameworkCore.Relational` 10.0.15, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4; a comment saying it is not in the solution and runs by hand). `Program.cs`: the type list of §3.3 as full names (generic ones with their arity, `DbSet`1`), each resolved with `Type.GetType` against the loaded assemblies (BCL attributes from `System.ComponentModel.Annotations`); the version check of each loaded EF Core, Relational and Npgsql provider assembly against the header through `AssemblyInformationalVersionAttribute` (the part before `+`); the member enumeration of §3.3 (`BindingFlags.DeclaredOnly | Public | NonPublic | Instance | Static`, keep public, family and family-or-assembly; drop `[Obsolete]`, `[EditorBrowsable(Never)]`, `RTSpecialName` fields (an enum's `value__`), special-name accessors and operators' backing names that are accessors, explicit implementations (name contains `.` other than `.ctor`), `[CompilerGenerated]`, nested types, overrides of `object`'s `ToString`/`Equals`/`GetHashCode`/`Finalize`; distinct names); C4's output and `--check`.
2. Write `tools/data/efcore-inventory.txt` with the tool and read it once for sense (every type line present, `DbContext|OnModelCreating` present, attribute types with no member lines).
3. `PortingRules.CheckVersions` (reads `Version` of the three package names out of both project texts) and `CheckPackageReferences` (every `*.csproj` under `tests/` and `samples/`, direct `PackageReference Include` starting with `Microsoft.EntityFrameworkCore` or `Npgsql`). Tests reach the repository through `CallSiteCensus.RepositoryRoot()`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run of Step 2; `timeout 900 dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt; dotnet build-server shutdown`.
Expected: PASS; `--check` exits 0.

- [ ] **Step 5: Commit**

```bash
git add tools/data/efcore-inventory tools/data/efcore-inventory.txt tests/Darkraise.Tests/Data/Porting
git commit -m "feat(data): add the EF Core inventory and its guards"
```

### Task 6: Porting guide rules

**Files:**
- Create: `tests/Darkraise.Tests/Data/Porting/PortingGuide.cs` (`GuideRow`, `PortingGuide`, `EfCoreInventory`, `DarkraiseMembers`)
- Modify: `tests/Darkraise.Tests/Data/Porting/PortingRules.cs` (`Check`, `Offered`, `AttributeStatuses`)
- Test: `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs`

**Interfaces:**
- Consumes: C4.
- Produces: C5 complete.

**Items:** 2
**Depends on:** Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Each test builds a small inventory text and guide text inline and calls `PortingRules.Check(guide, inventory, typeof(DbContext).Assembly)`; "fails" means the result holds a line containing the named cell, "passes" that it is empty. The valid base fixture holds the inventory types `Microsoft.EntityFrameworkCore.DbContext` (members `.ctor`, `Database`, `OnModelCreating`, `SaveChangesAsync`), `Microsoft.EntityFrameworkCore.EntityState` (`Added`, `Deleted`, `Detached`, `Modified`, `Unchanged`) and the attribute types `System.ComponentModel.DataAnnotations.KeyAttribute` and `Microsoft.EntityFrameworkCore.CommentAttribute`, with a guide marking each correctly; these tests pass `requireEveryDarkraiseMember: false` (the base fixture does not name every Darkraise member) except the rule 4 test.

- `PortingGuideTests::Rule1_every_inventory_member_and_attribute_needs_a_row` (unit, theory): removing the `OnModelCreating` row, the `Unchanged` row or the `[Key]` row from the base guide fails naming `DbContext|OnModelCreating`, `EntityState|Unchanged` or `KeyAttribute`; a row `NoSuchMember` under `DbContext`, or a section `` ### `Microsoft.EntityFrameworkCore.Nope` ``, fails naming it; a row in `## Darkraise only` with no inventory counterpart passes (A6); fails today because `PortingGuide` and `Check` do not exist.
- `...::Rule2_statuses_notes_and_cells` (unit, theory): `maybe` as a status, `darkraise-only` under `## API tables`, `supported` under `## Darkraise only`, a `different` row with an empty note, a `supported` row with `-`, `same attribute` on a row under `DbContext`, `same attribute` on `[Comment]` (an EF Core attribute), a `[Key]` row marked `supported` with a Darkraise cell other than `same attribute`, a `darkraise-only` row whose EF Core cell is not `-`, and a `darkraise-only` row naming `DbContext.SaveChangesAsync` that a `supported` row names, each fail; `same attribute` on a `different` `[Key]` row passes (A7); fails today (no `Check`).
- `...::Rule3_darkraise_cells_name_public_or_protected_members` (unit, theory): `DbContext.OnModelCreating` passes (protected); `DbContext.NoSuch`, a type outside the five namespaces (`ServiceContainer.Resolve`) and an internal type of `Darkraise.Data` fail; `DatabaseServerException.SqlState` passes (driver namespace) (A8); fails today (no `Check`).
- `...::Rule4_every_public_or_protected_member_is_offered` (unit): with `requireEveryDarkraiseMember: true` and the base guide, the result holds a line naming `DbSet<TEntity>.Add` (no row names it) and none naming `DbContext.OnModelCreating`; no line names a `Darkraise.Data.Drivers` member (A9); fails today (no `Check`).
- `...::DarkraiseMembers_follow_the_member_definition` (unit): `NameOf(typeof(DbSet<>))` is `DbSet<TEntity>`; `Of(typeof(DbContext))` contains `.ctor`, `OnModelCreating`, `Database`, `SaveChangesAsync` and no `get_Database`, `ToString` or member that is `private protected`; `Of(typeof(EntityState))` contains `Added` and not `value__`; fails today (no `DarkraiseMembers`).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Porting"`
Expected: FAIL (compile errors on `PortingGuide`, `DarkraiseMembers`, `PortingRules.Check`).

- [ ] **Step 3: Implement**

1. `PortingGuide.Parse`: track the current `##` and `###` headings; read the rows of each pipe table (skipping header and separator), C5's cell handling; `EfCoreInventory.Parse` per C4.
2. `DarkraiseMembers` with §3.3's definition, shared by rules 3 and 4 (rule 3 resolves `Type.Member` and `Type..ctor` against the public types of the five namespaces by `NameOf`; rule 4 walks the public types of `Darkraise.Data`, `Darkraise.Data.ChangeTracking` and `Darkraise.Data.Metadata.Builders`).
3. `PortingRules.Check` with rules 1 to 4 of §3.4 as amended by the round 2 rulings (`same attribute` only on `System.ComponentModel.DataAnnotations` and `.Schema` attribute sections, required on `supported`, accepted on `different`), every offender reported, never the first only; `Offered` and `AttributeStatuses` per C5.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run of Step 2.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Porting
git commit -m "test(data): add the porting guide rules"
```

### Task 7: The porting guide

**Files:**
- Create: `src/Darkraise/Data/PORTING.md`
- Modify: `src/Darkraise/Data/README.md` (opening section: links to `PORTING.md` and the sample)
- Test: `tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs`

**Interfaces:**
- Consumes: C4, C5.

**Items:** 2, 4, 5, 6, 8
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `PortingGuideTests::The_committed_guide_passes_every_rule` (unit): `PortingRules.Check` over `src/Darkraise/Data/PORTING.md`, `tools/data/efcore-inventory.txt` and `typeof(DbContext).Assembly` returns no line; fails today because `PORTING.md` does not exist.
- `PortingGuideTests::The_committed_guide_marks_the_named_rows` (unit): the row `OnModelCreating` under `Microsoft.EntityFrameworkCore.DbContext` is `supported` naming `DbContext.OnModelCreating`; the row `UseAdminDatabase` under `Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder` and the rows `EnableRetryOnFailure` under that type and `UseLoggerFactory` under `Microsoft.EntityFrameworkCore.DbContextOptionsBuilder` are `different` naming `PostgresContextOptionsBuilder.ManageDatabase`, `DbContextOptionsBuilder<TContext>.EnableRetryOnFailure` and `DbContextOptionsBuilder<TContext>.UseLogger`; `## Darkraise only` holds `DatabaseServerException.SqlState`; the `[StringLength]`, `[ForeignKey]` and `[InverseProperty]` rows are not `supported` (A8, A14); fails today (no file).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Porting"`
Expected: FAIL (`FileNotFoundException` for `PORTING.md`).

- [ ] **Step 3: Implement**

1. Part 1, `## Moving an app`: every step of §3.2 item 1, the `OnConfiguring` before and after (context saving register row 9), the zero-warning constructor and record projection forms beside the IL2026 anonymous-type form (architecture decision 3, register row 8), and what replaces each Npgsql and Relational model extension the base offers.
2. Part 2, `## Behaviour that differs`: one paragraph per note of programme register row 15 (LINQ queries spec 2026-12-03 §3.12 list and §3.6's differences; raw SQL spec 2026-12-05 §3.13 and its rulings) and entity model register row 13, each linking the type section it concerns (A14). Read those three sources and list each note before writing; a note with no section goes under the closest type.
3. Part 3, `## API tables`: one `###` section per inventory type, headed by its full name in a code span, one row per inventory member with C5's cell forms. For each member read the Darkraise counterpart in `src/Darkraise/Data` before marking it: `supported` only with the same name, arguments and behaviour; overloads that differ or are missing make the row `different` and its note names them; `unsupported` notes give the way around when there is one.
4. Part 4, `## Darkraise only`: the driver members the guide or sample names, `DatabaseServerException.SqlState` first (note: Npgsql's `PostgresException.SqlState`).
5. Iterate on the committed-guide test until it reports nothing; a member whose Darkraise behaviour is wrong (not merely absent) is a defect under the Global Constraints, not a guide row.
6. README: one paragraph in the opening section pointing at `PORTING.md` and `samples/Darkraise.Data.Sample`.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run of Step 2.
Expected: PASS: no rule offender, the named rows as stated.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Data/PORTING.md src/Darkraise/Data/README.md tests/Darkraise.Tests/Data/Porting/PortingGuideTests.cs
git commit -m "docs(data): add the EF Core porting guide"
```

### Task 8: Sample usage guard

**Files:**
- Create: `tests/Darkraise.Tests/Data/Porting/SampleUsage.cs`, `tests/Darkraise.Tests/Data/Porting/SampleUsageTests.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (`ProjectReference` to the sample with `ReferenceOutputAssembly="false"` and a comment like its neighbours')
- Modify: `tests/Darkraise.Tests/Testing/Platform/PlatformFixture.cs` (`RunProcess` gains a last optional parameter `IReadOnlyDictionary<string, string?>? environment = null`: each entry set on the start info, a null value removing the variable)

**Interfaces:**
- Consumes: C3, C5.
- Produces: C6.

**Items:** 1, 2
**Depends on:** Task 3, Task 7
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

The sample's build output is found as `PlatformFixture` finds its fixture: `samples/Darkraise.Data.Sample/bin/<configuration>/net10.0/darkraise-data-sample.dll` under `CallSiteCensus.RepositoryRoot()`, the configuration read from this assembly's own path.

- `SampleUsageTests::The_reader_decodes_every_kind_of_use` (unit): `SampleUsage.Read(<sample dll>, typeof(DbContext).Assembly)` contains `DbSet<TEntity>.AddRange` (a member reference on a generic instantiation), `DbContext.Database` (from `get_Database`), `DbContext.OnModelCreating` (an override), `DataQueryableExtensions.ToListAsync` (a generic method) and `System.ComponentModel.DataAnnotations.RequiredAttribute`, and no name containing `get_` or `` ` ``; fails today because `SampleUsage` does not exist.
- `SampleUsageTests::Unoffered_uses_are_named` (unit): given the uses `DbSet<TEntity>.AddRange` and `System.ComponentModel.DataAnnotations.StringLengthAttribute` and a guide with no `AddRange` row and a `[StringLength]` row marked `unsupported`, `Unoffered` returns both; with an `AddRange` row `supported` and the attribute `different`, it returns nothing; a use of an attribute with no row is returned (A10); fails today (no `SampleUsage`).
- `SampleUsageTests::The_sample_uses_only_offered_members` (unit): `Unoffered(Read(<sample dll>), <committed guide>)` is empty; fails today (no `SampleUsage`).
- `SampleUsageTests::The_sample_exits_2_without_a_connection_and_1_on_a_closed_port` (integration): `PlatformFixture.RunProcess("dotnet", [<sample dll>], TimeSpan.FromSeconds(60), environment: { ["DARKRAISE_SAMPLE_CONNECTION"] = null })` exits 2 with `usage: darkraise-data-sample` on standard error; with `--connection "Host=127.0.0.1;Port=1;Username=u;Password=secret-x;Database=d"` exits 1, its output holds a line starting `FAIL schema: `, no line matching `^\s+at `, and neither stream contains `secret-x` (A4); fails today (no reference to the sample, so its output is not built).

- [ ] **Step 2: Run test to verify it fails**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1800 tools/test.sh --project core "FullyQualifiedName~Darkraise.Tests.Data.Porting"`
Expected: FAIL (compile error: `SampleUsage` not found).

- [ ] **Step 3: Implement**

1. The `ProjectReference`, and `PlatformFixture.RunProcess`'s `environment` parameter as the Files list says (existing callers unchanged).
2. `SampleUsage.Read` with `System.Reflection.Metadata` (§3.4): member references whose parent is a type reference into `Darkraise`, or a type specification decoded to its generic type reference; method specifications through their method; accessor names (`get_`, `set_`, `add_`, `remove_`) mapped to the property or event the Darkraise type declares; constructors as `Type..ctor`; for every method definition marked virtual without `NewSlot`, and every `MethodImplementation`, the overridden member found by walking the definition's base type (a type reference into `Darkraise`, resolved with `darkraise.GetType`) by name; custom attributes on type, method, property, field and parameter definitions whose constructor's type is in `System.ComponentModel.DataAnnotations` or `.Schema`. Each Darkraise type resolved by its metadata name in `darkraise` and named with `DarkraiseMembers.NameOf`; the member's declaring type is the type that declares it (an inherited member is named on its declaring type).
3. `Unoffered` per C6.

- [ ] **Step 4: Run test to verify it passes**

Run: the filtered run of Step 2.
Expected: PASS: four tests green; no unoffered use in the sample.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Data/Porting tests/Darkraise.Tests/Darkraise.Tests.csproj tests/Darkraise.Tests/Testing/Platform/PlatformFixture.cs
git commit -m "test(data): guard the sample's use of the guide"
```

### Task 9: Benchmark record

**Files:**
- Modify: `tests/Darkraise.Benchmarks/results.jsonl` (one ledger line), `tests/Darkraise.Benchmarks/README.md` (the pending-rows paragraph)

**Interfaces:**
- Consumes: C7, C8 (read in the push run and the Windows dispatch).

**Items:** 3, 7
**Depends on:** Task 4
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because `tools/benchmarks/run.py ledger` refuses a report with a failed row and checks the line's shape, and `tools/tests/test_data_bench_acceptance.py` already pins the ledger's format**

- [ ] **Step 2: Run the dispatch**

Run: `ALLOW_PUSH=1 git push origin feat/data-base-exit`; `tools/ci-wait.sh --event push` (its `Data sample (linux-x64)` step is the sample's first CI run: both servers' lines in the step summary); `tools/ci-dispatch.sh --expect-step "Publish the data sample" --expect-step "Data sample (win-x64)" --expect-step "Installed server unchanged" windows=true`; a sample failure in either is fixed test first in a new commit before the bench dispatch, and that commit goes out with Task 10's push. Then `gh workflow run ci.yml --ref feat/data-base-exit -f bench=true -f bench_rows='data.postgres.*'`; wait for it with `tools/ci-wait.sh --event workflow_dispatch`; `gh run download <id> -n bench-report -D <dir>`.
Expected: every `data.postgres.*` row passes. A failed row is read before anything else (spec §3.7): a failure with no defect behind it gets one re-dispatch; a defect gets a register row and the Global Constraints' defect path, and is fixed before the ledger line is taken.

- [ ] **Step 3: Record**

1. `python3 tools/benchmarks/run.py ledger <dir>/<report>.json tests/Darkraise.Benchmarks/results.jsonl`.
2. README: the pending-rows paragraph names this run (its id and date) as the first recorded Darkraise side of the ten PostgreSQL rows, keeping the instability sentence.
3. `scripts/register set docs/dforge/registers/2026-11-29-data-benchmark-rows.md 9 done --note "<each row's ratio from the report>; run <id>; bars of programme §3 not applied (epic 29); row 12's instability applies"`.

- [ ] **Step 4: Verify**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_bench*.py' -v`; `tail -1 tests/Darkraise.Benchmarks/results.jsonl`.
Expected: PASS; the last line names the run.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/results.jsonl tests/Darkraise.Benchmarks/README.md
git add -f docs/dforge/registers/2026-11-29-data-benchmark-rows.md
git commit -m "chore(bench): record the PostgreSQL data rows"
```

### Task 10: Documentation, register closures and the final dispatch

**Files:**
- Modify: `CLAUDE.md` (Build Commands, CI paragraph, Tests & Samples), `.github/workflows/ci.yml` (the two Windows `--minimum-expected-tests` values)
- Modify: `docs/dforge/registers/2026-12-02-data-entity-model.md`, `docs/dforge/registers/2026-12-02-data-context-saving.md`, `docs/dforge/registers/2026-11-29-data-aot-test-app.md`, `docs/dforge/registers/2026-11-29-data-ci-services.md`, `docs/dforge/registers/2026-11-30-data-postgres-driver.md`, `docs/dforge/registers/2026-11-28-data-programme.md`

**Interfaces:**
- Consumes: C1, C2, C3, C7, C8.

**Depends on:** Task 1, Task 4, Task 7, Task 8, Task 9
**Evaluation:** files 2 - spec 1 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because the counts change only two integers that `WindowsDataStepsTests::test_server_steps_run_only_after_the_server_started` already bounds, and the rest is prose and register cells no script reads beyond `scripts/register check`**

- [ ] **Step 2: Write**

1. `ci.yml`: set both Windows suites' `--minimum-expected-tests` to the total count of the `data` suite in the latest green `windows=true` dispatch (Task 9's, else Task 1's) (read it from that run's Summary step log).
2. `CLAUDE.md` (§3.8): the sample under Tests & Samples (`Darkraise.Data.Sample`, `darkraise-data-sample`, self-checking, eleven scenarios); its publish and run lines under Build Commands; `servers.py native-up|native-down|connection` in the data servers line, named as a throwaway cluster from installed binaries; in the CI paragraph the Linux `Publish the data sample`/`Data sample (linux-x64)` steps and the Windows dispatch's PostgreSQL 17 steps, `data-aot-no-server` replacing the old no-server wording.
3. Registers (§3.9), each with its evidence through `scripts/register set`: entity model row 13 and context saving row 9 `done` (the guide's rows); data AOT test app row 4 and row 11 `done` (Task 1's dispatch run id: the no-server run and `python` found on `PATH`); data AOT test app row 5 and CI services row 4 stay `deferred` with the note "PostgreSQL done in epic 15 (run <id>); MySQL and SQL Server on Windows remain"; programme row 5 `done` (run 46854945264, AOT test app register row 6). This epic's own rows 1 to 8 and programme row 15 are closed at finish by dforge:finishing-a-development-branch, as are PostgreSQL driver row 15 (Step 6). Then `scripts/register check` on each file.
4. `dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt` on the dev host (A12); quote its exit code and output in this epic's register row 2 note.

- [ ] **Step 3: Verify**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -p 'test_data_base_exit.py' -v`; `scripts/register check` on each register touched.
Expected: PASS; every register check clean.

- [ ] **Step 4: Run the Integration check**

Run: the header's Integration check.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add CLAUDE.md .github/workflows/ci.yml
git add -f docs/dforge/registers
git commit -m "docs(data): document the sample and close D2 rows"
```

- [ ] **Step 6: Final push and dispatch at one HEAD**

Run (§3.10): `ALLOW_PUSH=1 git push origin feat/data-base-exit`; `tools/ci-wait.sh --event push`; `tools/ci-dispatch.sh --expect-step "Core tests" --expect-step "Data tests" --expect-step "Data tests (NativeAOT)" --expect-step "Data runs agree" --expect-step "Data sample (win-x64)" --expect-step "Installed server unchanged" windows=true macos=true`.
Expected: green. Check that `Darkraise.Tests.Data` (`TlsTests` included) passed in the windows job's core suite and in the macos job (A20); a failure outside the data module is a foreign register row and does not block. No commit follows this push: gate 5 reads this HEAD's push run, and gates 5 and 6 are run by dforge:running-gates here. PostgreSQL driver row 15 is set `done` with this dispatch's run id when the epic's registers are closed at finish, recorded now in the ledger.
