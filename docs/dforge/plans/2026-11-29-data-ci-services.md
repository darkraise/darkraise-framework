# Data CI Services and Provider Behaviour Suite Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the data programme a real PostgreSQL 18, MySQL 8.4 and SQL Server 2022 to test against, started by one command on the pool and on the dev host, and the provider behaviour suite's skeleton running against them in CI.

**Architecture:** One compose file (JSON) lists the servers; `tools/data/servers.py` checks its rules, starts and stops the servers and writes a servers file. A framework-free library, `Darkraise.Data.Testing`, reads that file through two environment variables and holds the behaviour tests; the core suite runs them through one xUnit theory marked `Category=Database`, which skips where no server is announced. The Linux CI job starts the servers after the core suite, runs the data tests and stops the servers.

**Tech Stack:** Docker Compose, Python 3 (standard library only, `unittest`), C# / .NET 10 (`net10.0`, `System.Net.Sockets`, `System.Text.Json`'s `JsonDocument`), xUnit v3 on Microsoft Testing Platform, GitHub Actions on the ghr pool.

**Spec:** docs/dforge/specs/2026-11-29-data-ci-services-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Tasks 2, 3, 6 and 7), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `python3 -m unittest discover -s tools/tests && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: the tool tests and a namespace filter on the suite's own dll, on the dev host under the memory cap (programme constraint 5)

**Integration check:** `ALLOW_PUSH=1 git push --force-with-lease origin HEAD:feat/data-ci-services && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Early CI:** after task 3 — consented 2026-11-29

**Worktree setup:** the plan, the spec and the register are committed on `master` in the primary checkout (`git add -f`, done by the planning session; no push); then `git worktree add ../darkraise-framework-data-ci-services -b feat/data-ci-services master` (spec `Worktree: worktree`). Nothing is installed; the first Task check restores and builds. Docker 29.5 and Compose 5.1 are already on the dev host.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 14 / coherence 15 / coverage 17 / assumptions 15 (round 1)

## Global Constraints

- No file under `src/` changes. `src/Darkraise/Data` stays free of types; core gains no package reference, native import or source generator.
- `tests/Darkraise.Data.Testing` has no `PackageReference`, references no test framework, sets `IsAotCompatible` and `TreatWarningsAsErrors`, and reads JSON with `JsonDocument` only (no reflection-based serializer). It has no project reference to `Darkraise`.
- `tools/data/servers.py` and its tests use the Python standard library only. The script reads `tools/data/compose.yml`, the file beside it, with `json.load`; it never passes a host port, never pulls by tag alone, and holds no state besides the servers file.
- Servers on the dev host (spec decision 9): start them only through the commands a task names, only while no build or test run of this session is active, and stop them (`servers.py down`, or the task's own `down -v`) as soon as the check ends. Before a task is reported complete, `docker ps -a --filter label=com.docker.compose.project=<project>` prints no container for every project the task started.
- Builds and tests on the dev host run only under the memory cap of the Task check line, with an explicit timeout, followed by `dotnet build-server shutdown`. A failed build piped into another command looks green without `set -o pipefail`.
- The branch is pushed exactly twice: once after Task 3 (Early CI, spec decision 8) as `ALLOW_PUSH=1 git push origin HEAD:feat/data-ci-services`, and once for the Integration check, whose command carries `--force-with-lease` because a rebase on `master` after the early push rewrites the branch; the lease is the early push's commit, which nobody else pushes to. A push to `feat/**` starts `ci.yml` itself, so the Early CI run is the push run, watched with `tools/ci-wait.sh`; no workflow dispatch is made. `master` and tags are never pushed.
- If `feat/gates-declared` has been merged into `master` before the Integration check, rebase this branch on `master` first, so the accepted run is the merged state. Never touch `../darkraise-framework-gates-declared`.
- xUnit's `--filter` cannot be combined with `--filter-trait`, `--filter-not-trait` or `--filter-namespace` in one run: use one kind per command.
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every C# file touched; never `dotnet csharpier`. `rg --files` instead of `fd`, which is not installed on the dev host.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: files there need `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. Compose file.** `tools/data/compose.yml` is JSON: `{"services": {<id>: <service>, ...}}`, services in the order `postgres-18`, `mysql-8.4`, `sqlserver-2022`, and no top-level `volumes`. Constants: user `darkraise`, password `Darkraise_test_1`, database `darkraise_test`; `MYSQL_ROOT_PASSWORD` and `MSSQL_SA_PASSWORD` hold the same password. Each service has:

| Key | Value |
|---|---|
| `image` | `<name>:<tag>@sha256:<64 hex>`: `postgres:18@…`, `mysql:8.4@…`, `mcr.microsoft.com/mssql/server:2022-latest@…` |
| `labels` | `darkraise.provider` (`postgres`, `mysql`, `sqlserver`), `darkraise.version` (`18`, `8.4`, `2022`), `darkraise.port` (`5432`, `3306`, `1433`), all strings |
| `environment` | postgres: `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB`; mysql: `MYSQL_USER`, `MYSQL_PASSWORD`, `MYSQL_DATABASE`, `MYSQL_ROOT_PASSWORD`; sqlserver: `ACCEPT_EULA` = `Y`, `MSSQL_PID` = `Developer`, `MSSQL_SA_PASSWORD`, and `DARKRAISE_USER`, `DARKRAISE_PASSWORD`, `DARKRAISE_DATABASE` (which the image ignores and the script reads) |
| `ports` | one object: `{"target": <the darkraise.port number>, "host_ip": "127.0.0.1", "protocol": "tcp"}`, with no `published` |
| `mem_limit` | `512m`, `1536m`, `2560m` |
| `volumes` | postgres: `[{"type": "tmpfs", "target": "/var/lib/postgresql", "tmpfs": {"size": 134217728}}]`; mysql: the same shape at `/var/lib/mysql` with size `536870912`; sqlserver: no `volumes` key |
| `healthcheck` | `test` (a `CMD-SHELL` list whose command connects to `127.0.0.1`), `interval` `2s`, `timeout` `5s`, `retries` `5`, `start_period` `180s` |

The script takes a server's user, password and database from `POSTGRES_USER`/`POSTGRES_PASSWORD`/`POSTGRES_DB`, `MYSQL_USER`/`MYSQL_PASSWORD`/`MYSQL_DATABASE`, or `DARKRAISE_USER`/`DARKRAISE_PASSWORD`/`DARKRAISE_DATABASE`, by provider.

**C2. Rule check.** `servers.py` exposes `load_compose()` (the parsed file beside the script) and `check_compose(document)`, which returns a list of `"<service id>: <problem>"` strings, empty when no rule is broken, in service order then the order below:

| Problem text | When |
|---|---|
| `image is not pinned by digest` | `image` does not match `^[^@\s]+:[^@\s]+@sha256:[0-9a-f]{64}$` |
| `label <name> is missing` | one line per missing label of the three |
| `unknown provider <value>` | `darkraise.provider` is not one of the three |
| `publishes no port` | `ports` is missing or empty |
| `port is not in the long form` | a `ports` entry is not an object |
| `publishes a port on <host_ip>, not 127.0.0.1` | `host_ip` is not `127.0.0.1`; a missing `host_ip` prints `every address` |
| `names a host port` | a `ports` entry has `published` |
| `has no memory limit` | `mem_limit` is missing or does not match `^\d+[mg]$` |
| `has a volume that is not a tmpfs mount` | a `volumes` entry is not an object with `type` `tmpfs` |
| `data directory is not a sized tmpfs mount` | provider `postgres` or `mysql` and no `tmpfs` entry with `tmpfs.size` above 0 |
| `has no health check` | `healthcheck.test` is missing |
| `health check does not connect to 127.0.0.1` | the joined `test` text does not contain `127.0.0.1` |
| `health check start_period is under 180 s` | `start_period` is missing or, read as `<n>s` or `<n>m`, under 180 s |

A top-level `volumes` key that is not empty is the problem `compose.yml: declares named volumes`. A service whose `darkraise.provider` label is missing gets `label darkraise.provider is missing` and neither `unknown provider` nor the data directory rule.

**C3. Command line.** `python3 tools/data/servers.py <command>`; exit 0 success, 1 a failure while starting, 2 a refusal before anything is started. Every error line goes to stderr and starts `servers: `.

- `list`: one stdout line per service, `<id> provider=<provider> version=<version> port=<port>`, with no call to `docker`.
- `up [--project NAME] [--out FILE] [--timeout SECONDS] [SERVICE...]` (timeout default 180; no service named means all). In order:
  1. Refusals, exit 2: `servers: compose.yml: <C2 problem>` (one line per problem), `servers: unknown service <name>`, `servers: invalid project name <name>`, `servers: docker is not installed`.
  2. Memory: reads the services already running with `docker compose -p P -f F ps --services --status running`, then prints `host <hostname>: <available> MB available, <needed> MB needed`, where `<needed>` is the `mem_limit` sum of the selected services that are not yet running plus 512 (0 when all of them run, and the check then passes) and `<available>` is `MemAvailable` of the file named by `DARKRAISE_DATA_MEMINFO` (default `/proc/meminfo`). Too little: `servers: not enough memory: <available> MB available, <needed> MB needed`, exit 1. No such file: the line `memory check skipped: <path> not found` and the run continues.
  3. Pull: `docker compose -p P -f F pull --policy missing <services>` under 600 s, in the module function `pull_images(project, services, bound_seconds=600)`, which returns `None` or the error line. Failure: `servers: image pull failed`; over the bound: `servers: image pull timed out after <bound> s`; exit 1, nothing started.
  4. Start, one service at a time in file order, each `docker compose -p P -f F up -d --wait --wait-timeout <seconds left> <service>`, measuring its time. Failure: `servers: <service> is not healthy after <timeout> s`.
  5. For provider `sqlserver`: the setup, through `docker compose -p P -f F exec -T <service> /opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -P <sa password> -C -b -Q <sql>`, which creates the database, the login and the user only where missing. Failure: `servers: <service>: setup failed`.
  6. Version: through `docker compose … exec -T <service> <client>`, connecting over TCP to `127.0.0.1` as the run's user to the run's database, compared by C7. Mismatch or a failed query: `servers: <service> reports version <reported>, expected <label>`.
  7. Port: `docker compose -p P -f F port <service> <darkraise.port>` prints `127.0.0.1:<port>`; then a TCP connection from the host to it within 5 s. Refused: `servers: <service> refuses a connection from the host on 127.0.0.1:<port>`.
  8. Writes the servers file (C5) listing every running service of the project, then prints the file's absolute path on the first of its result lines and, per server, `<id> 127.0.0.1:<port> version <reported> started in <seconds> s`.
  Any failure in steps 4 to 7 prints, for the failing service, `docker compose … logs --tail 40 <service>`, then `state: Status=<s> ExitCode=<n> OOMKilled=<bool>` and `last health probe: exit <n>: <output>` from `docker inspect` of its container; then runs `down` as below, writes no file and exits 1.
- `down [--project NAME] [--out FILE]`: `docker compose -p P -f F down -v` (never `--remove-orphans`), deletes the servers file if present, exit 0 also when the project does not exist. Without `docker`: prints `servers: docker is not installed; nothing to stop` to stdout and exits 0.
- `F` is the compose file beside the script. The default `--out` is `<repository root>/artifacts/data-servers.json`, where the repository root is two directories above the script.

**C4. Project name.** A valid name matches `^[a-z0-9][a-z0-9_-]*$`. With no `--project`: when `GITHUB_ACTIONS` is `true`, `COMPOSE_PROJECT_NAME` if it is set and not empty, otherwise `darkraise-data-<GITHUB_RUN_ID>-<GITHUB_RUN_ATTEMPT>-<GITHUB_JOB>` lower-cased with every other character replaced by `-`; when `GITHUB_ACTIONS` is not `true`, `darkraise-data-` followed by the first 8 hex digits of the SHA-256 of the repository root's real absolute path (UTF-8), whatever `COMPOSE_PROJECT_NAME` holds.

**C5. Servers file.** A JSON array with one object per running server, keys `id`, `provider`, `version` (the label, a string), `host` (`"127.0.0.1"`), `port` (a number), `user`, `password`, `database`.

**C6. Announcement.** `DARKRAISE_DATA_SERVERS` is the path of a servers file; `DARKRAISE_DATA_REQUIRE` is a comma-separated list of ids. An unset or empty variable counts as not set. The skip reason is exactly `no database server announced (DARKRAISE_DATA_SERVERS)`. Tests carrying the trait are marked `[Trait("Category", "Database")]`.

**C7. Version rule**, used by the script and by `ServerProbe.VersionMatches(provider, label, reported)`: `postgres`, the digits at the start of `reported` equal `label`; `mysql`, `reported` starts with `label` followed by `.`; `sqlserver`, the digits at the start of `reported` are the major version the table `{"2022": 16, "2019": 15}` gives `label`.

**C8. Library** `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj` (`net10.0`, root namespace `Darkraise.Data.Testing`, `InternalsVisibleTo` `Darkraise.Tests`), all types public unless noted:

- `sealed record DatabaseServer(string Id, string Provider, string Version, string Host, int Port, string User, string Password, string Database)`.
- `sealed record DatabaseAnnouncement(bool Announced, IReadOnlyList<DatabaseServer> Servers, IReadOnlyList<string> Problems)`.
- `static class DatabaseServers`: constants `ServersVariable`, `RequireVariable`, `NotAnnounced` (C6); `DatabaseAnnouncement Read(string? serversPath, string? require, Func<string, string> readAllText)`, pure over its arguments; `DatabaseAnnouncement FromEnvironment()`, which calls `Read` with the two variables and `File.ReadAllText`. A malformed entry makes the whole file one `not a servers file` problem with no server; otherwise `Servers` holds every entry with a known provider, the first of a repeated id. Problem texts, in this order: `<path>: cannot be read: <exception message>`; `<path>: not a servers file: <detail>`; `<path>: lists no server`; `<path>: lists <id> twice`; `<path>: <id> has the unknown provider <provider>`; `DARKRAISE_DATA_REQUIRE names <id>, which <path> does not list`; `DARKRAISE_DATA_REQUIRE names <id>, but DARKRAISE_DATA_SERVERS is not set`.
- `sealed class BehaviourFailedException(string message) : Exception(message)`.
- `static class Check`: `Equal<T>(T expected, T actual, string what)` throws `BehaviourFailedException` with `<what>: expected <expected>, actual <actual>`; `True(bool condition, string what)` throws it with `<what>`; `Task<TException> ThrowsAsync<TException>(Func<Task> action, string what)` returns the exception or throws `BehaviourFailedException` with `<what>: expected <TException name>, <actual exception type name or "nothing"> was thrown`.
- `static class ServerProbe` (Task 5): `TimeSpan DefaultLimit` (5 s); `Task<string?> OpenAsync(DatabaseServer server, TimeSpan limit, CancellationToken cancellation)` and the overload without `limit`; it returns the version the exchange reports (`null` for `postgres`) and throws `BehaviourFailedException` whose message starts with the server id; `bool VersionMatches(string provider, string label, string reported)` (C7). Internal parsers over bytes: `ParsePostgres(ReadOnlySpan<byte>)`, `string ParseMySql(ReadOnlySpan<byte>)`, `string ParseSqlServer(ReadOnlySpan<byte>)` (the last returns `<major>.<minor>`), each throwing `FormatException` with what it received.
- `sealed record BehaviourTest(string Name, Func<DatabaseServer, CancellationToken, Task> Run, IReadOnlyList<string> Providers)` with `bool AppliesTo(DatabaseServer server)` (an empty `Providers` means all); `static class BehaviourSuite` with `IReadOnlyList<BehaviourTest> All` and `BehaviourTest Test(Func<DatabaseServer, CancellationToken, Task> method, params string[] providers)`, whose `Name` is `method.Method.Name` (Task 6).
- `sealed record BehaviourRow(string Server, string Test, string? Skip, string? Fail)`; `static class BehaviourRows` with `IReadOnlyList<BehaviourRow> For(DatabaseAnnouncement announcement, IReadOnlyList<BehaviourTest> tests)`: not announced, one row `("-", "-", NotAnnounced, null)`; announced with no server, one row `("-", "-", null, "no usable database server: see Announcement_is_usable")`; otherwise one row per server and applicable test, in server then test order (Task 6).
- `static class BehaviourRunner` with `Task RunAsync(BehaviourTest test, DatabaseServer server, TimeSpan limit, CancellationToken cancellation)`: rethrows the test's failure; a test still running at the limit fails with `BehaviourFailedException` `<test name> on <server id> did not finish within <limit in seconds> s`, whether or not the test observes its token (Task 6).
- Behaviour tests are static methods `Task Name(DatabaseServer server, CancellationToken cancellation)` on classes in the namespace `Darkraise.Data.Testing.Behaviour`.

**C9. Workflow.** In the `linux` job of `.github/workflows/portable-tests.yml`: the step `Start database servers` has `id: data-servers`; the servers file is `$RUNNER_TEMP/data-servers.json` (`${{ runner.temp }}/data-servers.json` in an `env:` value); the data results directory is `$GITHUB_WORKSPACE/test-results/data`; `DARKRAISE_DATA_REQUIRE` is `postgres-18,mysql-8.4,sqlserver-2022`. Conditions: start `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`, Data tests `${{ !cancelled() && steps.data-servers.outcome == 'success' }}`, stop `${{ always() && inputs.database }}`.

## Assumptions (evidence)

- The pool can pull the three images, start them inside its hosts' memory and reach them on loopback: unverified — Tasks 1 to 3 verify it (spec, Riskiest assumption). Task 1 proves the compose file on the dev host, Task 2 the script, and the Early CI run after Task 3 the pool. One push lands on one of the two pool hosts, so one run shows one host.
- Image digests resolved on 2026-11-29 with `docker buildx imagetools inspect <image> --format '{{json .Manifest}}'`: postgres:18 `sha256:64c8b0d31e4ab6ea665e8426ea406a94bf52de3c05b3a4a8bf713704eefa9328`, mysql:8.4 `sha256:8c233bad33d520a7aae1c1e619c3a9775f4a1ba2d463d692fada04ec7f40be00`, mcr.microsoft.com/mssql/server:2022-latest `sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f`. Task 1 resolves them again and uses what the command prints that day.
- Compose reads a JSON file under a `.yml` name, accepts the long `ports` form without `published` (a free host port), a `tmpfs` volume with `size`, and `mem_limit`: unverified — Task 1's `config -q` and `up` verify it. `docker compose pull --policy missing` and `up --wait --wait-timeout` exist in Compose v5.1.4 (`docker compose pull --help`, `docker compose up --help`, 2026-11-29); whether the pool's Compose has them is unverified — the Early CI run verifies it.
- The `postgres:18` image keeps its data under `/var/lib/postgresql` and `mysql:8.4` under `/var/lib/mysql`; a fresh data directory fills less than half its mount; `sqlcmd` is at `/opt/mssql-tools18/bin/sqlcmd`: unverified — Task 1 verifies each on the pinned images.
- The dev host had 7.5 GB available on 2026-11-29 (`MemAvailable` in `/proc/meminfo`), against the 5,120 MB `up` needs for three servers, so servers are started only while no build runs (Global Constraints).
- `up` starts one service per `up -d --wait` call, in file order, instead of one call for all: each server's startup time is then measured, which the Early CI run must show (spec §3.6), and an unhealthy service is known by name. The spec's "under the timeout" is read as one deadline for the whole start.
- The Early CI procedure's `gh workflow run` is not used: `ci.yml` runs on every push to `feat/**` (`.github/workflows/ci.yml`, `on: push`), the push hook needs `ALLOW_PUSH=1`, and `tools/ci-wait.sh` waits for the push run and prints each job's conclusion (`tools/ci-wait.sh`, header, read 2026-11-29).
- `tools/test.sh` is a Windows tool; the Linux leg runs the suite's dll itself (`.github/workflows/portable-tests.yml`, the comment above its Test step). The Task check does the same.
- xUnit v3 4.0.2 and Microsoft Testing Platform 2.5.1 (`tests/Directory.Build.props`). `Assert.Skip` and `Assert.SkipUnless` are already used in the core suite (`tests/Darkraise.Tests/Settings/SettingsStoreTests.cs`). Whether a run filtered to `Category=Database` with no server announced exits 8 ("zero tests ran") is unverified — Task 6 verifies it and Task 7 records the answer in `CLAUDE.md`.
- xUnit v3 enumerates the `TheoryDataRow<string, string>` rows of a `[MemberData]` theory before the run, so each is counted as a test (`--minimum-expected-tests 4`) and a row's `Skip` is reported as a skipped test: from xUnit v3's documentation of `TheoryDataRow`, not from a run here; unverified — Task 6's three-server run with `--minimum-expected-tests 4` and its no-server run verify it.
- A TDS `PRELOGIN` carrying only the `VERSION` and `ENCRYPTION` options is answered by SQL Server 2022 with a type-4 packet: from the protocol's documentation (MS-TDS, PRELOGIN), not from a capture; unverified — Task 6's run against the local server verifies it.
- `BehaviourSuite.Test` takes a test's name from `Delegate.Method.Name` (spec §3.4, review ruling). That this works in a NativeAOT-published app is unverified — epic 7's app verifies it; this plan runs the suite only under the JIT.
- Existing tests find the repository root by walking up to `src/Darkraise/Darkraise.csproj` (`tests/Darkraise.Tests/Data/Guards/data-architecture.acceptance.cs`, `RepositoryRoot`-style helper, read 2026-11-29); Task 4's project test does the same.
- `artifacts/` is git-ignored (`.gitignore:65`), so the default servers file is never committed.
- The gates-declared plan is in flight in `../darkraise-framework-gates-declared` and edits `tools/tests/test_workflows.py` and the workflows (`git worktree list`, 2026-11-29). Tasks 3 and 7 keep their workflow test in one new test class and their YAML in new steps, to keep a rebase small.

## Task index

1. Compose file and its rule check
2. Server start and stop script
3. Start and stop steps in CI
4. Behaviour library project and the announcement
5. Opening-exchange probes
6. Behaviour suite and its xUnit host
7. Data tests in CI and the documentation

---

### Task 1: Compose file and its rule check

**Files:**
- Create: `tools/data/compose.yml`
- Create: `tools/data/servers.py`
- Test: `tools/tests/test_data_servers.py`

**Interfaces:**
- Consumes: nothing.
- Produces: the compose file (C1); `load_compose()`, `check_compose(document)` and the `list` command (C2, C3).

**Items:** 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Tests load `tools/data/servers.py` as a module with `importlib.util.spec_from_file_location`, and run it as a script with `sys.executable`.

- `tools/tests/test_data_servers.py::ComposeRulesTests::test_committed_file_breaks_no_rule` (unit): given `check_compose(load_compose())` on the committed file, asserts `[]`, and that the services are exactly `postgres-18`, `mysql-8.4`, `sqlserver-2022` in that order with the labels `(postgres, 18, 5432)`, `(mysql, 8.4, 3306)`, `(sqlserver, 2022, 1433)`; fails today because `tools/data/servers.py` does not exist.
- `tools/tests/test_data_servers.py::ComposeRulesTests::test_each_broken_rule_is_reported` (unit): given, for each row of C2's table, a deep copy of the committed document with one change to `postgres-18` (image tag without digest; each label removed; provider `oracle`; `ports` emptied; a string port `"5432:5432"`; `host_ip` `0.0.0.0`; `host_ip` removed; `published` `5432` added; `mem_limit` removed; a volume `{"type": "volume", "source": "pgdata", "target": "/var/lib/postgresql"}` added; the tmpfs entry's `size` removed; `healthcheck` removed; `127.0.0.1` replaced by `localhost` in the test command; `start_period` `60s`), asserts the result equals the one-item list `["postgres-18: <that row's problem text>"]` for that row (`every address` for the removed `host_ip`; for the removed provider label, `["postgres-18: label darkraise.provider is missing"]`), and that a top-level `"volumes": {"pgdata": {}}` gives `["compose.yml: declares named volumes"]`; fails today because `check_compose` does not exist.
- `tools/tests/test_data_servers.py::ComposeRulesTests::test_list_prints_services_without_docker` (integration): given `servers.py list` run with `PATH` set to an empty directory, asserts exit code 0 and stdout exactly the three lines `postgres-18 provider=postgres version=18 port=5432`, `mysql-8.4 provider=mysql version=8.4 port=3306`, `sqlserver-2022 provider=sqlserver version=2022 port=1433`; fails today because the script does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_data_servers.py' -v`
Expected: three errors, each because `tools/data/servers.py` is missing.

- [ ] **Step 3: Implement**

1. Resolve the three digests: `docker buildx imagetools inspect postgres:18 --format '{{json .Manifest}}'`, and the same for `mysql:8.4` and `mcr.microsoft.com/mssql/server:2022-latest`; the digest is the `digest` field. Put that command in the module docstring of `servers.py`, as the way to refresh a digest.
2. Write `tools/data/compose.yml` as C1 gives it, with these health check commands (`$$` keeps Compose from interpolating):
   - postgres: `pg_isready -h 127.0.0.1 -U darkraise -d darkraise_test && psql -h 127.0.0.1 -U darkraise -d darkraise_test -Atc 'select 1'`
   - mysql: `mysql -h 127.0.0.1 --protocol=TCP -u"$$MYSQL_USER" -p"$$MYSQL_PASSWORD" "$$MYSQL_DATABASE" -e 'select 1'`
   - sqlserver: `/opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U sa -P "$$MSSQL_SA_PASSWORD" -C -b -Q 'select 1'`
3. Write `servers.py` with `load_compose()`, `check_compose(document)` (C2) and an `argparse` command line whose only command so far is `list` (C3). Task 2 adds `up` and `down`.
4. Prove the file on the dev host, with no build running and `MemAvailable` above 5,120 MB, under the project `darkraise-data-task1`:
   - `docker compose -p darkraise-data-task1 -f tools/data/compose.yml config -q` exits 0 (Compose accepts the JSON file).
   - `docker compose -p darkraise-data-task1 -f tools/data/compose.yml up -d --wait --wait-timeout 180` exits 0: the three servers are healthy under their limits.
   - `docker compose -p darkraise-data-task1 -f tools/data/compose.yml port postgres-18 5432` prints `127.0.0.1:<port>`, and the same holds for `mysql-8.4 3306` and `sqlserver-2022 1433`.
   - `docker compose … exec -T postgres-18 sh -c 'df -m /var/lib/postgresql; du -sm /var/lib/postgresql'` shows a 128 MB tmpfs less than half full; the same for `mysql-8.4` at `/var/lib/mysql` and 512 MB.
   - `docker compose … exec -T sqlserver-2022 ls /opt/mssql-tools18/bin/sqlcmd` exits 0.
   - `docker compose -p darkraise-data-task1 -f tools/data/compose.yml down -v`, then `docker ps -a --filter label=com.docker.compose.project=darkraise-data-task1` prints no container.
5. If a mount point differs, or a fresh data directory fills half its mount or more, change the mount in the file, raise that service's `mem_limit` by the same amount, and update the table of the spec's §3.1 and the 4.5 GB total of its §3.8 in this task's commit. A server that does not start under these rules is debugged with dforge:systematic-debugging, not worked around by loosening a rule.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_data_servers.py' -v`
Expected: 3 tests, OK. Then the Task check.

- [ ] **Step 5: Commit**

```bash
git add tools/data/compose.yml tools/data/servers.py tools/tests/test_data_servers.py
git commit -m "feat(data): add the database servers compose file"
```

### Task 2: Server start and stop script

**Files:**
- Modify: `tools/data/servers.py`
- Test: `tools/tests/test_data_servers.py`

**Interfaces:**
- Consumes: the compose file and `check_compose` (C1, C2).
- Produces: the `up` and `down` commands (C3), the default project name (C4), the servers file (C5), the version rule (C7).

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

The tests put a fake `docker` first on `PATH`: an executable the test writes, which appends each call's arguments to a log file and answers from a scenario the test sets (exit codes and output per subcommand: `compose pull`, `compose up`, `compose exec`, `compose port`, `compose logs`, `compose ps`, `compose down`, `inspect`). A published port in a scenario is the port of a loopback listener the test opens, or of one it has just closed for the refusal case. Tests that change the compose file copy `tools/data` into `<temp>/tools/data` and run the copy.

- `tools/tests/test_data_servers.py::ServersUpTests::test_up_starts_checks_and_writes_the_file` (integration): given a healthy scenario, `--project p1 --out <temp>/s.json` and a `DARKRAISE_DATA_MEMINFO` file with `MemAvailable: 8388608 kB`, asserts exit 0; among the logged calls these appear in this relative order (read-only `ps` and `inspect` calls may sit between them): one `compose -p p1 -f <compose file> ps --services --status running`, one `compose -p p1 -f <compose file> pull --policy missing`, then per service in file order `compose -p p1 -f <compose file> up -d --wait --wait-timeout <n> <service>`, the SQL Server setup `exec` only for `sqlserver-2022` and before its version query, one version `exec` and one `port` per service; no logged argument contains a `published` port or `--remove-orphans`; stdout holds `host <hostname>: 8192 MB available, 5120 MB needed`, the absolute path of `s.json`, and per server `<id> 127.0.0.1:<port> version <reported> started in <n> s`; and `s.json` is the C5 array for the three servers with `version` `18`, `8.4`, `2022`, user `darkraise`, password `Darkraise_test_1` and database `darkraise_test`; fails today because `up` is not a command.
- `tools/tests/test_data_servers.py::ServersUpTests::test_second_up_needs_no_memory_for_running_servers` (integration): given a scenario whose `ps --services --status running` already lists the three services and a `DARKRAISE_DATA_MEMINFO` file with `MemAvailable: 1048576 kB`, asserts exit 0, the stdout line `host <hostname>: 1024 MB available, 0 MB needed`, and the same servers file as a first `up`; and given only `postgres-18` running, asserts the line ends `4608 MB needed` and exit 1 with `servers: not enough memory: 1024 MB available, 4608 MB needed`; fails today because `up` is not a command.
- `tools/tests/test_data_servers.py::ServersUpTests::test_up_failures_clean_up` (integration): given each of these scenarios, asserts exit 1, the stderr line named, a logged `compose -p p1 -f <compose file> down -v` (none for the first two rows, which start nothing), and no file at `--out`: `MemAvailable: 1048576 kB` gives `servers: not enough memory: 1024 MB available, 5120 MB needed` and no logged `pull` or `up` call; `compose pull` exiting 1 gives `servers: image pull failed` and no `compose up` call; `compose up` exiting 1 for `mysql-8.4` gives `servers: mysql-8.4 is not healthy after 180 s`, followed in the output by the fake's log tail, `state: Status=exited ExitCode=137 OOMKilled=true` and `last health probe: exit 1: <the fake's probe output>`; a version query answering `8.40.1` for `mysql-8.4` gives `servers: mysql-8.4 reports version 8.40.1, expected 8.4`; a `port` naming a closed port gives `servers: postgres-18 refuses a connection from the host on 127.0.0.1:<port>`; fails today because `up` is not a command.
- `tools/tests/test_data_servers.py::ServersUpTests::test_slow_pull_is_a_pull_failure` (unit): given `pull_images("p1", ["postgres-18"], bound_seconds=1)` and a fake `compose pull` that sleeps 5 s, asserts it returns `servers: image pull timed out after 1 s` within 3 s; fails today because the function does not exist.
- `tools/tests/test_data_servers.py::ServersUpTests::test_up_refuses_before_starting` (integration): given each of an unknown service `oracle-23`, `--project Bad.Name`, a `PATH` with no `docker`, and a copied compose file whose `postgres-18` has `host_ip` `0.0.0.0`, asserts exit 2, exactly one stderr line (`servers: unknown service oracle-23`, `servers: invalid project name Bad.Name`, `servers: docker is not installed`, `servers: compose.yml: postgres-18: publishes a port on 0.0.0.0, not 127.0.0.1`), and, where a fake `docker` is present, an empty call log; fails today because `up` is not a command.
- `tools/tests/test_data_servers.py::ServersDownTests::test_down_removes_only_this_file` (integration): given `down --project p1 --out <temp>/s.json` with `s.json` present, asserts exit 0, exactly one logged call `compose -p p1 -f <compose file> down -v` with no `--remove-orphans`, and `s.json` deleted; given the fake's `compose down` reporting no such project with exit 0, asserts exit 0; given a `PATH` with no `docker`, asserts exit 0 and the stdout line `servers: docker is not installed; nothing to stop`; fails today because `down` is not a command.
- `tools/tests/test_data_servers.py::ProjectNameTests::test_default_project_name` (integration): given `down` with no `--project` and the environment of each row, asserts the `-p` value of the logged call: `GITHUB_ACTIONS=true` with `COMPOSE_PROJECT_NAME=ghr-ab12` gives `ghr-ab12`; `GITHUB_ACTIONS=true`, no `COMPOSE_PROJECT_NAME`, `GITHUB_RUN_ID=77`, `GITHUB_RUN_ATTEMPT=2`, `GITHUB_JOB=Linux` gives `darkraise-data-77-2-linux`; no `GITHUB_ACTIONS` with `COMPOSE_PROJECT_NAME=mine` gives `darkraise-data-` plus the first 8 hex digits of the SHA-256 of the checkout's real path (computed in the test), not `mine`; and two copies of `tools/data` under two temporary roots give two different names; fails today because `down` is not a command.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest discover -s tools/tests -p 'test_data_servers.py' -v`
Expected: the seven new tests fail or error; Task 1's three pass.

- [ ] **Step 3: Implement**

1. Add `up` and `down` to `servers.py` exactly as C3 and C4 state them, with every `docker` call given a timeout. `up` holds one deadline for the whole start (`--timeout`): each `up -d --wait` call gets the seconds left as `--wait-timeout`, at least 1.
2. Version queries (C3 step 6), each through `docker compose … exec -T <service>`: postgres `psql -h 127.0.0.1 -U <user> -d <database> -Atc 'show server_version'`; mysql `mysql -h 127.0.0.1 --protocol=TCP -u<user> -p<password> <database> -N -e 'select version()'`; sqlserver `/opt/mssql-tools18/bin/sqlcmd -S 127.0.0.1 -U <user> -P <password> -d <database> -C -b -h -1 -W -Q "set nocount on; select serverproperty('ProductMajorVersion')"`. The compare is C7; keep the `{"2022": 16, "2019": 15}` table in one place.
3. The SQL Server setup SQL creates the database, then the login (with `check_policy = off` and the database as its default), then the user in that database as a member of `db_owner`, each guarded by `if not exists` on `sys.databases`, `sys.server_principals` and `sys.database_principals`, so a second `up` changes nothing.
4. The servers file lists every running service of the project: after the start, read the running services again with `docker compose -p P -f F ps --services --status running`, and run steps 6 and 7 for each of them, not only for the ones named on this call.
5. Prove it on the dev host (spec A13), with no build running:
   - `python3 tools/data/servers.py up` exits 0 and prints the path, the host line and three server lines; `cat artifacts/data-servers.json` shows the three entries.
   - `python3 tools/data/servers.py up` again exits 0 (idempotent).
   - `python3 tools/data/servers.py up --project darkraise-data-second --out <scratch>/second.json postgres-18`, with `<scratch>` the session's scratchpad directory, exits 0 with a port different from the first project's `postgres-18`.
   - `python3 tools/data/servers.py down --project darkraise-data-second --out <scratch>/second.json` and `python3 tools/data/servers.py down` exit 0; `docker ps -a --filter label=com.docker.compose.project=darkraise-data-second` and the same for the default project name print no container, and `docker volume ls --filter label=com.docker.compose.project=<each name>` and `docker network ls --filter label=com.docker.compose.project=<each name>` print no volume and no network.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest discover -s tools/tests -p 'test_data_servers.py' -v`
Expected: 10 tests, OK. Then the Task check.

- [ ] **Step 5: Commit**

```bash
git add tools/data/servers.py tools/tests/test_data_servers.py
git commit -m "feat(data): start and stop the database servers"
```

### Task 3: Start and stop steps in CI

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (inputs; the `linux` job, between `Corpus tests` and `Summary`)
- Modify: `.github/workflows/ci.yml` (the `portable` job's `with:`)
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: `servers.py up` and `down` (C3).
- Produces: the `database` input and the `data-servers` step (C9).

**Items:** 1
**Depends on:** Task 2
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 2 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::DatabaseServersTests::test_servers_start_after_the_suites_and_always_stop` (unit): given the two workflow files, asserts that `portable-tests.yml` declares a `workflow_call` input `database` of type boolean with default false; that the `portable` job of `ci.yml` contains the line `      database: true` and `publish.yml` contains no `database:` line; that in the `linux` job the step named `Start database servers` has `id: data-servers`, the condition `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}` and the script `python3 tools/data/servers.py up --out "$RUNNER_TEMP/data-servers.json"`, and comes after both the `Test` and the `Corpus tests` steps; that the step named `Stop database servers` has the condition `${{ always() && inputs.database }}` and the script `python3 tools/data/servers.py down --out "$RUNNER_TEMP/data-servers.json"`, and comes after the start step; and that the `macos` job has neither step; fails today because the input and the steps do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: `test_servers_start_after_the_suites_and_always_stop` fails; every existing test passes.

- [ ] **Step 3: Implement**

1. In `portable-tests.yml`, add the input below `corpus`:

   ```yaml
         database:
           description: Start the database servers and run the Category=Database tests on Linux.
           type: boolean
           default: false
   ```

2. In its `linux` job, between the `Corpus tests` and `Summary` steps:

   ```yaml
         # After both suites, so the servers never hold memory beside them. The script takes ghr's per-runner compose
         # project, which ghr removes when the runner ends, so a killed job leaves no server behind.
         - name: Start database servers
           id: data-servers
           if: ${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}
           run: python3 tools/data/servers.py up --out "$RUNNER_TEMP/data-servers.json"

         - name: Stop database servers
           if: ${{ always() && inputs.database }}
           run: python3 tools/data/servers.py down --out "$RUNNER_TEMP/data-servers.json"
   ```

3. In `ci.yml`, add `database: true` to the `portable` job's `with:` block, below `corpus`. `publish.yml` is not edited. The Test step, the Data tests step and the Summary step are Task 7's; nothing else in the workflows changes here.

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: every test passes. Then the Task check.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_workflows.py
git commit -m "ci(data): start the database servers on the pool"
```

- [ ] **Step 6: Early CI**

After this task's `Task 3: complete` line, the Early CI of the header runs: push with `ALLOW_PUSH=1 git push origin HEAD:feat/data-ci-services`, then `tools/ci-wait.sh` in the background. The run passes for this plan when the `Start database servers` step is green and its log shows the host line and three server lines with their startup times; record the host name, the available memory and the three times in the ledger. A red start step is debugged with dforge:systematic-debugging before Task 4's first step.

### Task 4: Behaviour library project and the announcement

**Files:**
- Create: `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj`
- Create: `tests/Darkraise.Data.Testing/DatabaseServer.cs`, `DatabaseAnnouncement.cs`, `DatabaseServers.cs`, `BehaviourFailedException.cs`, `Check.cs`
- Modify: `Darkraise Framework.slnx` (beside the `Darkraise.Imaging.Testing` entry)
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (one `ProjectReference`)
- Test: `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs`, `tests/Darkraise.Tests/Data/Behaviour/DataTestingProjectTests.cs`, `tests/Darkraise.Tests/Data/Behaviour/CheckTests.cs`

**Interfaces:**
- Consumes: the servers file format and the two variables (C5, C6).
- Produces: `DatabaseServer`, `DatabaseAnnouncement`, `DatabaseServers`, `BehaviourFailedException`, `Check` (C8).

**Items:** 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Tests are in the namespace `Darkraise.Tests.Data.Behaviour`. `P` below is the path `/x/servers.json`, and `Valid` is the text of a servers file listing `postgres-18`, `mysql-8.4` and `sqlserver-2022` as C5 gives them.

- `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs::Neither_variable_set_is_not_announced` (unit): given `Read(null, null, …)` and `Read("", "", …)` with a reader that throws if called, asserts `Announced` false, no server and no problem; fails today because `DatabaseServers` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs::A_listed_server_is_read_with_every_field` (unit): given `Read(P, null, _ => Valid)`, asserts `Announced` true, no problem, three servers in file order, and the first equal to `new DatabaseServer("postgres-18", "postgres", "18", "127.0.0.1", 49160, "darkraise", "Darkraise_test_1", "darkraise_test")`; fails today because `DatabaseServers` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs::A_bad_file_is_a_problem_and_never_a_skip` (unit, theory): given `Read(P, null, reader)` for each row, asserts `Announced` true and `Problems` exactly as listed: a reader throwing `FileNotFoundException("gone")` gives one problem `/x/servers.json: cannot be read: gone` and no server; the text `{` gives one problem starting `/x/servers.json: not a servers file: `; the text `{"id": 1}` (not an array) gives one starting the same way; an entry without `port` gives one starting the same way; the text `[]` gives `/x/servers.json: lists no server`; `Valid` with `postgres-18` repeated gives `/x/servers.json: lists postgres-18 twice` and three servers; `Valid` with an added entry `oracle-23` of provider `oracle` gives `/x/servers.json: oracle-23 has the unknown provider oracle` and the three known servers; fails today because `DatabaseServers` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DatabaseServersTests.cs::A_required_id_must_be_listed` (unit): given `Read(P, "postgres-18, mysql-5.7,sqlserver-2019", _ => Valid)`, asserts the problems are exactly `DARKRAISE_DATA_REQUIRE names mysql-5.7, which /x/servers.json does not list` and the same line for `sqlserver-2019`, with three servers; given `Read(null, "postgres-18", …)`, asserts `Announced` true, no server, and the one problem `DARKRAISE_DATA_REQUIRE names postgres-18, but DARKRAISE_DATA_SERVERS is not set`; fails today because `DatabaseServers` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/DataTestingProjectTests.cs::The_library_stays_free_of_test_frameworks` (unit): given `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj` read as XML from the repository root, asserts it has no `PackageReference` element and that its `IsAotCompatible` and `TreatWarningsAsErrors` elements both read `true`; and given `typeof(DatabaseServers).Assembly.GetReferencedAssemblies()`, asserts no name starts with `xunit` (ordinal, ignoring case); fails today because the project does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/CheckTests.cs::Failed_checks_name_what_was_expected` (unit): given `Check.Equal(16, 15, "major version")`, asserts a `BehaviourFailedException` with the message `major version: expected 16, actual 15`; given `Check.True(false, "server answered")`, the message `server answered`; given `Check.ThrowsAsync<FormatException>(() => Task.CompletedTask, "bad bytes")`, the message `bad bytes: expected FormatException, nothing was thrown`; and given `Check.Equal(1, 1, "x")`, `Check.True(true, "x")` and a `ThrowsAsync<FormatException>` whose action throws one, asserts nothing is thrown and the exception is returned; fails today because `Check` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0246 or CS0234 for `Darkraise.Data.Testing`.

- [ ] **Step 3: Implement**

1. Create the project after `tests/Darkraise.Imaging.Testing/Darkraise.Imaging.Testing.csproj`: the same property group without `AllowUnsafeBlocks` and without its comment, root namespace `Darkraise.Data.Testing`, no `ProjectReference`, and one `InternalsVisibleTo` for `Darkraise.Tests`. Add it to `Darkraise Framework.slnx` directly below the `Darkraise.Imaging.Testing` entry, and reference it from `tests/Darkraise.Tests/Darkraise.Tests.csproj` directly below that project's reference.
2. Write the five types of C8. `DatabaseServers.Read` parses with `JsonDocument`; every property of an entry is required and must have its JSON kind (`port` a number, the rest strings), otherwise the whole file is one `not a servers file` problem naming the entry's index and the property. A whitespace-only variable counts as not set; ids in `DARKRAISE_DATA_REQUIRE` are trimmed and empty ones dropped. The problem order is C8's.
3. Find the repository root in `DataTestingProjectTests` by walking up from `AppContext.BaseDirectory` to the directory that holds `src/Darkraise/Darkraise.csproj`.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the build has no warning or error; the `Darkraise.Tests.Data` tests pass, the new ones among them.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing "Darkraise Framework.slnx" tests/Darkraise.Tests/Darkraise.Tests.csproj tests/Darkraise.Tests/Data/Behaviour
git commit -m "feat(data): add the behaviour library and announcement"
```

### Task 5: Opening-exchange probes

**Files:**
- Create: `tests/Darkraise.Data.Testing/ServerProbe.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs`

**Interfaces:**
- Consumes: `DatabaseServer`, `BehaviourFailedException` (C8).
- Produces: `ServerProbe` (C8) and the version rule in C# (C7).

**Items:** 3
**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::Postgres_accepts_only_S_or_N` (unit): given `ParsePostgres` on the byte `S` and on `N`, asserts no exception; given no byte, the byte `E`, and the bytes `SN`, asserts `FormatException`; fails today because `ServerProbe` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::MySql_reads_the_version_of_a_protocol_10_handshake` (unit): given `ParseMySql` on a packet with a 3-byte little-endian payload length, sequence 0 and a payload of `0x0A`, the ASCII text `8.4.7`, a zero byte and 20 further bytes, asserts it returns `8.4.7`; given a payload whose first byte is `0xFF` (an ERR packet), a payload starting `0x09`, a version with no terminating zero, and a packet shorter than its declared length, asserts `FormatException` each time; fails today because `ServerProbe` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::SqlServer_reads_the_version_option_of_a_prelogin_response` (unit): given `ParseSqlServer` on a TDS packet of type `0x04` whose payload's option table holds the `VERSION` option (token `0x00`, big-endian offset and length 6) and the terminator `0xFF`, with the option data `10 00 10 EB 00 00`, asserts it returns `16.0`; given a packet of type `0x12`, a table with no `VERSION` option, an option whose offset points past the payload, and a table with no terminator, asserts `FormatException` each time; fails today because `ServerProbe` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::Versions_match_by_the_provider_rule` (unit, theory): given `VersionMatches`, asserts true for `("postgres", "18", "18.1 (Debian 18.1-1)")`, `("mysql", "8.4", "8.4.7")`, `("sqlserver", "2022", "16.0")`, `("sqlserver", "2019", "15.0")`, and false for `("postgres", "18", "17.6")`, `("postgres", "18", "180")`, `("mysql", "8.4", "8.40.1")`, `("mysql", "8.4", "8.0.44")`, `("sqlserver", "2022", "15.0")`, `("sqlserver", "2030", "16.0")`; fails today because `ServerProbe` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::A_peer_that_is_not_the_server_fails_within_the_limit` (integration, theory over the three providers): given a `DatabaseServer` of that provider pointing at a loopback `TcpListener` the test opens, a limit of 500 ms, and each peer in turn (the port of a listener the test has closed; a listener that accepts and closes at once; one that accepts and sends nothing; one that sends the 16 bytes `HTTP/1.1 400 Bad`), asserts `OpenAsync` throws `BehaviourFailedException` whose message starts with the server's id, within 3 s, and no other exception type; fails today because `ServerProbe` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs::A_listening_server_reports_its_version` (integration): given listeners that answer `N` to an 8-byte request, the MySQL handshake above, and the prelogin response above to a packet of type `0x12`, asserts `OpenAsync` returns `null`, `8.4.7` and `16.0`; and given a token cancelled before the call, asserts `OperationCanceledException`; fails today because `ServerProbe` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 for `ServerProbe`.

- [ ] **Step 3: Implement**

1. `ServerProbe.OpenAsync` picks the exchange by `server.Provider`: `postgres` sends the 8-byte `SSLRequest` (length 8, code 80877103, both big-endian) and reads one byte; `mysql` sends nothing and reads one packet; `sqlserver` sends a `PRELOGIN` packet (type `0x12`, status `0x01`) whose payload holds the `VERSION` option and the `ENCRYPTION` option with the value `0x02` (not supported) and reads one packet. An unknown provider throws `BehaviourFailedException` naming it.
2. The limit covers connect and read together: one `CancellationTokenSource` linked to the caller's token and cancelled after the limit. Read at most 4,096 bytes, and for the two packet protocols only until the declared length has arrived.
3. Map every failure to `BehaviourFailedException` with the message `<server id>: <what happened>`: a refused connection, a close before a full answer, the limit passing (`no answer within <ms> ms`), and a parser's `FormatException` (its message, which carries the first 16 bytes received in hex). The caller's own cancellation is the only `OperationCanceledException` that leaves the method.
4. The parsers are `internal static` and take `ReadOnlySpan<byte>`; `VersionMatches` implements C7 with the same release table as the script.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the `Darkraise.Tests.Data` tests pass, the new ones among them; the socket theory finishes in a few seconds.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing/ServerProbe.cs tests/Darkraise.Tests/Data/Behaviour/ServerProbeTests.cs
git commit -m "feat(data): probe each server's opening exchange"
```

### Task 6: Behaviour suite and its xUnit host

**Files:**
- Create: `tests/Darkraise.Data.Testing/BehaviourTest.cs`, `BehaviourSuite.cs`, `BehaviourRows.cs`, `BehaviourRunner.cs`
- Create: `tests/Darkraise.Data.Testing/Behaviour/OpeningExchange.cs`
- Create: `tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs`
- Create: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistration.cs`
- Test: `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs`, `tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistrationTests.cs`

**Interfaces:**
- Consumes: `DatabaseServers`, `Check`, `ServerProbe` (C8), the trait and skip reason (C6).
- Produces: `BehaviourTest`, `BehaviourSuite`, `BehaviourRows`, `BehaviourRunner` (C8) and the two `Category=Database` tests Task 7's CI step runs.

**Items:** 2, 3
**Depends on:** Task 4, Task 5
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

`S1` and `S2` below are `DatabaseServer`s `postgres-18` and `mysql-8.4`; `T1` is a `BehaviourTest` named `Works` for every provider and `T2` one named `Only_mysql` for `mysql`.

- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::Rows_follow_the_announcement` (unit): given `BehaviourRows.For` with `[T1, T2]`, asserts: for an announcement that is not announced, exactly one row `("-", "-", "no database server announced (DARKRAISE_DATA_SERVERS)", null)`; for one announced with no server and one problem, exactly one row `("-", "-", null, "no usable database server: see Announcement_is_usable")`; for one announced with `[S1, S2]`, exactly the rows `("postgres-18", "Works", null, null)`, `("mysql-8.4", "Works", null, null)`, `("mysql-8.4", "Only_mysql", null, null)` in that order; fails today because `BehaviourRows` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRowsTests.cs::A_test_past_its_limit_fails_and_does_not_hang` (unit): given `BehaviourRunner.RunAsync` with a limit of 200 ms and a test that awaits a `TaskCompletionSource` nobody completes and ignores its token, asserts `BehaviourFailedException` with the message `Works on postgres-18 did not finish within 0.2 s`, thrown within 3 s; given a test that throws `BehaviourFailedException("x")`, asserts that same exception; given a test that completes, asserts nothing is thrown; fails today because `BehaviourRunner` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistrationTests.cs::The_suite_lists_every_behaviour_test_once` (unit): given `BehaviourRegistration.Problems(methods, BehaviourSuite.All)` over the library's own methods, asserts no problem, and that `BehaviourSuite.All` holds exactly one test, named `Server_answers_its_opening_exchange`, for every provider; fails today because `BehaviourSuite` does not exist.
- `tests/Darkraise.Tests/Data/Behaviour/BehaviourRegistrationTests.cs::The_guard_reports_missing_repeated_and_same_named_tests` (unit): given three fixture methods of the behaviour shape, `A.First`, `A.Second` and `B.First`, in the test project, asserts `Problems` returns exactly `Second is not in BehaviourSuite.All` for the list `[Test(A.First)]` with the methods `[A.First, A.Second]`; exactly `First is listed 2 times in BehaviourSuite.All` for `[Test(A.First), Test(A.First)]` with `[A.First]`; and exactly `the name First is shared by 2 behaviour tests` for `[Test(A.First), Test(B.First)]` with `[A.First, B.First]`; fails today because `BehaviourRegistration` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the Task check.
Expected: the build fails with CS0103 or CS0246 for `BehaviourRows`, `BehaviourRunner`, `BehaviourSuite` and `BehaviourRegistration`.

- [ ] **Step 3: Implement**

1. Write `BehaviourTest`, `BehaviourSuite`, `BehaviourRows` and `BehaviourRunner` as C8 states them. `BehaviourSuite.All` is a hand-written list built with `BehaviourSuite.Test(<method group>)`; it uses no reflection beyond `Delegate.Method.Name`. `BehaviourRunner` awaits the test with `Task.WaitAsync(limit, cancellation)` and formats the limit in seconds with the invariant culture.
2. `tests/Darkraise.Data.Testing/Behaviour/OpeningExchange.cs`, namespace `Darkraise.Data.Testing.Behaviour`: the static method `Server_answers_its_opening_exchange(DatabaseServer server, CancellationToken cancellation)` calls `ServerProbe.OpenAsync(server, cancellation)` and, when the result is not null, `Check.True(ServerProbe.VersionMatches(server.Provider, server.Version, reported), …)` with a message naming the server id, the reported version and the expected one.
3. `BehaviourRegistration` (test project, `internal static`): `IReadOnlyList<string> Problems(IEnumerable<MethodInfo> methods, IReadOnlyList<BehaviourTest> all)` with the three problem texts of the test above, comparing each entry's `Run.Method` with the methods; and `IEnumerable<MethodInfo> BehaviourMethods(Assembly assembly)`, the public static methods returning `Task` with the parameters `(DatabaseServer, CancellationToken)` on types whose namespace is `Darkraise.Data.Testing.Behaviour`.
4. `BehaviourSuiteTests` (namespace `Darkraise.Tests.Data.Behaviour`), both tests marked `[Trait("Category", "Database")]`:
   - `Runs(string server, string test)`: a theory with `[MemberData]` over a static member that returns one `TheoryDataRow<string, string>` per row of `BehaviourRows.For(DatabaseServers.FromEnvironment(), BehaviourSuite.All)`, so each row is a test of its own in the run's count. A row with `Skip` sets the `TheoryDataRow`'s `Skip` to that reason and is reported skipped. The method computes the rows again: for a row with `Fail` (the server `-`) it calls `Assert.Fail` with that text; any other row finds its server and test by id and name and awaits `BehaviourRunner.RunAsync` with a limit of 60 s and the test context's cancellation token.
   - `Announcement_is_usable()`: skipped with the C6 reason when the announcement is not announced; otherwise fails with every problem, one per line, when there is any.
5. Verify on the dev host, with no build running:
   - No server: `timeout 300 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Behaviour"` with both variables unset exits 0 and reports 2 skipped, 0 failed, with the reason `no database server announced (DARKRAISE_DATA_SERVERS)` (spec A6); the namespace also holds passing tests, so the run is not empty. Run the same with `--filter-trait "Category=Database"` instead and note the exit code in the ledger: 0, or 8 for "zero tests ran". Task 7 writes that answer into `CLAUDE.md`.
   - Three servers: `python3 tools/data/servers.py up`, then the dll with `--filter-trait "Category=Database" --minimum-expected-tests 4`, `DARKRAISE_DATA_SERVERS` set to the path `up` printed and `DARKRAISE_DATA_REQUIRE=postgres-18,mysql-8.4,sqlserver-2022`: 4 passed. Then `python3 tools/data/servers.py down`, and `docker ps -a --filter label=com.docker.compose.project=<the default project name>` prints no container.
   - A required server that is absent: with `DARKRAISE_DATA_SERVERS` naming a file that does not exist, the same command reports `Announcement_is_usable` failed with the path, one failing `Runs` row, and nothing skipped.
   A probe that a real server refuses is debugged with dforge:systematic-debugging; the request bytes of Task 5 are the first suspect for SQL Server.

- [ ] **Step 4: Run test to verify it passes**

Run: the Task check.
Expected: the `Darkraise.Tests.Data` tests pass; the two `Category=Database` tests are reported skipped.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Data.Testing tests/Darkraise.Tests/Data/Behaviour
git commit -m "feat(data): run the behaviour suite from xUnit"
```

### Task 7: Data tests in CI and the documentation

**Files:**
- Modify: `.github/workflows/portable-tests.yml` (the header comment, the `linux` job's `Test` step, a new `Data tests` step, the `Summary` step)
- Modify: `.github/workflows/ci.yml` (the header comment only)
- Modify: `CLAUDE.md` (Build Commands, CI, Testing & Build Gotchas, Tests & Samples)
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: the `data-servers` step and the workflow values (C9), the two `Category=Database` tests of Task 6, the variables (C6).
- Produces: nothing a later task consumes.

**Items:** 1, 2, 3
**Depends on:** Task 3, Task 6
**Evaluation:** files 1 - spec 1 - coupling 2 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::DatabaseServersTests::test_data_tests_run_only_against_started_servers` (unit): given the workflow files and `tools/data/compose.yml`, asserts that the `linux` job's `Test` step contains `${{ inputs.database && '--filter-not-trait "Category=Database"' || '' }}` and still contains `--filter-not-trait "Category=Timing" --filter-not-trait "Category=Corpus"` and `--minimum-expected-tests 4000`; that the step named `Data tests` has the condition `${{ !cancelled() && steps.data-servers.outcome == 'success' }}`, sits after `Start database servers` and before `Stop database servers`, and contains `--filter-trait "Category=Database"`, `--minimum-expected-tests 4`, `--timeout 600s` and `--results-directory "$GITHUB_WORKSPACE/test-results/data"`; that its `env:` holds `DARKRAISE_DATA_SERVERS: ${{ runner.temp }}/data-servers.json` and a `DARKRAISE_DATA_REQUIRE` whose comma-separated ids equal, as a set, the service ids of `tools/data/compose.yml`; that no other step of either workflow file mentions `DARKRAISE_DATA_SERVERS` or `DARKRAISE_DATA_REQUIRE`; that the `Summary` step contains `--suite data=test-results/data`; and that the `macos` job's `Test` step does not mention `Category=Database`; fails today because the Data tests step does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: `test_data_tests_run_only_against_started_servers` fails; every other test passes.

- [ ] **Step 3: Implement**

1. In the `linux` job's `Test` step, append to the filter line, after the two existing exclusions: `${{ inputs.database && '--filter-not-trait "Category=Database"' || '' }}`. The `macos` job is not edited: the two tests skip there.
2. Between `Start database servers` and `Stop database servers`:

   ```yaml
         # The ids are written out here on purpose: a server missing from the file the script wrote fails the run.
         - name: Data tests
           if: ${{ !cancelled() && steps.data-servers.outcome == 'success' }}
           env:
             DARKRAISE_DATA_SERVERS: ${{ runner.temp }}/data-servers.json
             DARKRAISE_DATA_REQUIRE: postgres-18,mysql-8.4,sqlserver-2022
           run: >-
             dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll
             --no-ansi --filter-trait "Category=Database" --minimum-expected-tests 4
             --timeout 600s --report-trx --results-directory "$GITHUB_WORKSPACE/test-results/data"
   ```

3. In the `Summary` step, below the corpus line: `if [ -d test-results/data ]; then suites+=(--suite data=test-results/data); fi`. Both workflow files' header comments say "No build or test runs on the dev host"; replace that sentence in `portable-tests.yml` with "The pool run is the gate; the dev host runs only filtered checks." and in `ci.yml` with "The pool run is the gate for every change.", and add to the `portable-tests.yml` comment: "With database, the Linux leg then starts the database servers and runs the Category=Database tests as the suite data."
4. `CLAUDE.md`:
   - Build Commands, two lines after `tools/app.sh`: `python3 tools/data/servers.py up|down|list [--project NAME] [--out FILE] [SERVICE...]  # start or stop the PostgreSQL, MySQL and SQL Server test containers of tools/data/compose.yml; up prints the servers file's path`, and a second line showing a data test run: `DARKRAISE_DATA_SERVERS=<that path> dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-trait "Category=Database"`.
   - CI: replace the sentence "No build or test runs on the dev host: every check is a push." with "The pool run is the gate for every change; on the dev host, data work runs filtered builds and tests under a memory cap and the database containers (`tools/data/servers.py`)." Add: "On a push the Linux job then starts PostgreSQL 18, MySQL 8.4 and SQL Server 2022 with `tools/data/servers.py up`, runs the `Category=Database` tests against them as the suite `data`, and stops them; `publish.yml` does not."
   - Testing & Build Gotchas, in the Test traits entry: "`Category=Database` marks the tests that need a database server. `DARKRAISE_DATA_SERVERS` names the servers file `tools/data/servers.py up` writes and `DARKRAISE_DATA_REQUIRE` the server ids that must be in it; with neither set the tests skip, and a set variable with a missing or wrong file fails instead of skipping." Add the sentence Task 6 settled: either that a run filtered to the trait alone with no server exits 8 and the no-server check filters by namespace (`--filter "FullyQualifiedName~Darkraise.Tests.Data.Behaviour"`), or nothing if it exits 0. Add: "Image digests in `tools/data/compose.yml` are refreshed with `docker buildx imagetools inspect <image> --format '{{json .Manifest}}'`, one refresh per commit."
   - Tests & Samples, below `Darkraise.Imaging.Testing`: "**Darkraise.Data.Testing** - the data module's behaviour suite (`net10.0`, no test framework and no package, AOT-compatible): `DatabaseServers` reads the announced servers, `BehaviourSuite.All` lists the behaviour tests written once for every provider, and the core suite runs them through `Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests`. Not packed."

- [ ] **Step 4: Run test to verify it passes**

Run: `python3 -m unittest tools/tests/test_workflows.py -v`
Expected: every test passes. Then the Task check.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_workflows.py CLAUDE.md
git commit -m "ci(data): run the data tests against the servers"
```

- [ ] **Step 6: Run the Integration check**

Rebase on `master` first if `feat/gates-declared` has been merged there, and rerun the Task check after a rebase. Then run the Integration check (the push with `--force-with-lease`, which a rebased branch needs and an unrebased one tolerates, then `tools/ci-wait.sh`).
Expected: exit 0, and the Linux job's Summary step log has a `data` row with 4 passed and none skipped (spec A5). A red run is debugged with dforge:systematic-debugging.
