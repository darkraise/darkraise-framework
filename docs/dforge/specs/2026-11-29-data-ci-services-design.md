# Data module: CI database services and the provider behaviour suite — design

**Written 2026-11-29.** Data programme epic 6 (`docs/dforge/specs/2026-11-28-data-module-design.md`, R11), after the
architecture epic (`docs/dforge/specs/2026-11-29-data-architecture-design.md`). darkraise-framework at `f21706c7`.

**Execution strategy:** sequential — inline execution; one plan on `feat/data-ci-services` (§3.8).

**Depth:** full — new-subsystem

---

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-29).

1. **Process.** Asked: the full dforge flow, fast mode for the session, or fast mode for the CI epics only. Answer:
   **"Full dforge flow (Recommended)"**, for every remaining data epic.
2. **Merging.** Asked who merges a finished data branch whose pool run is green into local `master`. Answer:
   **"Claude merges locally (Recommended)"** — in the primary checkout, with no push of `master` or tags.

Proposed by the author and answered by the owner at the spec review (2026-11-29):

3. **Where the servers run** (§3.1): in containers the CI job itself starts with Docker Compose and removes when it
   ends, from one compose file in the repository; the dev host uses the same file. The alternative is servers the
   owner hosts permanently on the homelab, which a job reaches with credentials from repository secrets and in which
   each run creates and drops its own database. Containers need nothing set up or kept running, give every run a
   server nobody else has touched, and work the same on the dev host. The pool supports it as installed: ghr runs
   jobs natively on a host that has Docker, as a user in the `docker` group, and removes a job's compose projects
   when its runner ends (`/root/repositories/ghr/README.md:21`, `:28`, `:83`; `docs/toolchains.md:52`). Answer:
   **"Containers per job (Recommended)"**.
4. **The Windows half of R11 is deferred** (§2): R11 also asks that the servers be reachable from the Windows job.
   GitHub refuses hosted jobs on this account for billing (dispatch 46209387834, 2026-11-29), a hosted Windows
   runner cannot run Linux containers, and nothing written for it could be run. It becomes a deferred register row,
   picked up when hosted runners are restored. Until then the `Category=Database` tests skip on Windows, as on macOS.
   The route stays open: the Windows job will start servers installed natively on the runner and write the servers
   file of §3.3, which is the only thing tests read; `DatabaseServers` therefore assumes nothing about the host
   address or about ids being compose service names. Answer: **"Defer it (Recommended)"**.
5. **Shape of the behaviour suite** (§3.4): the tests live in a library that references no test framework, and the
   core suite runs each of them through one xUnit theory. R3 has a NativeAOT-published app run the same suite
   (epic 7); a suite written as xUnit tests could only run there if xUnit v3 4.0 runs under NativeAOT, which is
   unverified, and a second copy of the tests for the app would break "written once" (R11). Answer:
   **"Framework-free library (Recommended)"**.
6. **R11's wording** (§3.5): "a suite of `tools/test.sh` marked `Category=Database`" is read as: the data tests are
   part of the core suite, carry `Category=Database`, and skip where no server is announced. No `data` suite is
   added to `tools/test.sh`, which is a Windows tool this epic cannot run. Answer: **"Reword R11 (Recommended)"**.
7. **Server versions** (§3.1): one version per provider now, the newest the programme names — PostgreSQL 18,
   MySQL 8.4, SQL Server 2022. PostgreSQL 14 to 17, MySQL 8.0 and SQL Server 2019 are each one more service in the
   compose file, added by the epic whose requirement names them (R13, D4, D5), together with whatever keeps the
   push run short. Answer: **"Newest only (Recommended)"**.
8. **A second push for CI** (§3.8): programme constraint 5 has an epic's branch pushed once, at its end. This epic
   pushes once more, early, after the task that adds the Start and Stop steps (task 3 of §3.8), so that a pool that
   cannot run the servers is known before the library is built on them. The alternative is no early push: the pool
   is first tried at the end of the epic, and a failure there costs the epic's whole verification round. Answer:
   **"After task 3 (Recommended)"**, which is the consent for that push.
9. **Servers on the dev host, outside the memory cap** (§3.8): constraint 5 runs builds and filtered tests under
   `systemd-run … MemoryMax=6G`. The containers run under Docker's own cgroup, so during a server check the dev host
   carries up to 4.5 GB beside that cap, guarded by `up`'s memory precheck and stopped as soon as the check ends.
   The alternatives are one server at a time on the dev host (`up SERVICE`, at most 2.5 GB), with the three together
   left to the pool, or no servers on the dev host at all, which removes every local check of §3.1 to §3.5 against
   a real server. Answer: **"Allow all three (Recommended)"**.
10. **Approval.** Asked at the spec review: approve and run unattended, approve and keep the normal stops, or
    changes needed. Answer: **"Approve and run unattended"**.

Early CI: after task 3 — consented 2026-11-29

Finish: merge

Worktree: worktree

## 1. Goal

Give every later data epic a real PostgreSQL, MySQL and SQL Server to test against, on the pool and on the dev
host, started by one command; and fix the shape of the provider behaviour suite before the first driver exists, so
that drivers and the ORM add tests to it instead of each inventing a harness.

## 2. Scope

In: the compose file and the script that starts and stops the servers (§3.1, §3.2); the file that announces them to
tests (§3.3); the behaviour library with its three opening-exchange probes and its skeleton test (§3.4); its xUnit
host in the core suite (§3.5); the CI steps (§3.6); the `CLAUDE.md` entries (§3.7).

Out:

- Any driver, ORM or SQL code: `src/Darkraise/Data` stays empty of types.
- The NativeAOT app that runs the suite and its CI job (epic 7).
- The Windows job (decision 4): a deferred register row.
- TLS material, extra authentication methods and older server versions (decision 7): the epic that needs one adds it
  to its server's entry.
- Gating `publish.yml` on the data tests: epic 8 declares the data gates.
- A database server in the bench job (epic 9, architecture spec §3.11).

## 3. Design

### 3.1 The servers

`tools/data/compose.yml` is the one list of servers. It is written in YAML's JSON subset, which Compose reads
unchanged, so that the script and the tests read it with `json.load` and no rule can hide in syntax a hand-written
parser does not know; task 1 confirms Compose accepts it. Each service is one server and carries three labels the script
reads: `darkraise.provider` (`postgres`, `mysql`, `sqlserver`), `darkraise.version` (the version the tests expect,
`18`, `8.4`, `2022`) and `darkraise.port` (the server's port inside the container). The service name is the server's
id: `postgres-18`, `mysql-8.4`, `sqlserver-2022`.

| Service | Image | Data directory | Memory limit |
|---|---|---|---|
| `postgres-18` | `postgres`, 18 | `tmpfs` of 128 MB at `/var/lib/postgresql` | 512 MB: 384 MB for the server and the mount |
| `mysql-8.4` | `mysql`, 8.4 | `tmpfs` of 512 MB at `/var/lib/mysql` | 1.5 GB: 1 GB for the server and the mount |
| `sqlserver-2022` | `mcr.microsoft.com/mssql/server`, 2022 | no `tmpfs`; removed with the container | 2.5 GB; SQL Server does not start below 2 GB |

The SQL Server service sets `ACCEPT_EULA=Y` and runs the Developer edition, which Microsoft licenses for
development and test only: committing the file accepts that licence for this use.

Rules every service follows, each checked by a test that reads the file (A4):

- The image is pinned by digest (`name:tag@sha256:…`): a job on the pool is root-equivalent through Docker, so what
  it pulls must not change under a tag. Task 1 resolves the three digests and records the command.
- Its port is published on `127.0.0.1` with no host port named, so Docker picks a free one: two runs on one host
  never collide, and the server is not reachable from the network with the credentials below.
- It has a memory limit and no named volume. The data directory of PostgreSQL and MySQL is a `tmpfs` mount with a
  `size`, so it ends with the container and costs no disk I/O. Its pages count against the container's memory
  limit, which is why each limit above is the server's memory plus the mount, and why the mount is sized: a data
  directory that outgrows it fails with "no space" instead of an out-of-memory kill that looks like a server crash.
  Task 1 confirms the two mount points on the pinned images (the `postgres` image moved its data under
  `/var/lib/postgresql` in 18; 14 to 17 use `/var/lib/postgresql/data`) and that a fresh data directory fills less
  than half its mount. SQL Server gets no `tmpfs`: its 2 GB floor leaves no room for one under the limit, and
  whether it starts on one depends on the host's kernel. Its data lives in the container or an anonymous volume of
  it, which `down -v` and ghr (`docker rm -f -v`, `ghr/internal/system/system.go:274`) both remove.
- It has a health check that runs the server's own client inside the container over TCP to `127.0.0.1`
  (`pg_isready -h 127.0.0.1` then `psql -h 127.0.0.1`, `mysql -h 127.0.0.1 --protocol=TCP`, `sqlcmd -S 127.0.0.1`).
  A check over the image's Unix socket can pass against the temporary, socket-only server the PostgreSQL and MySQL
  entrypoints run while they create the user and database, before the real server listens on the published port.
  The PostgreSQL and MySQL checks connect to the run's database as the run's user; the SQL Server check connects
  as `sa` (below).
- Its health check sets `start_period` to at least the default startup timeout (180 s) and a short `interval`.
  Docker marks a container unhealthy after `retries` failures outside `start_period`, and `up --wait` fails the
  moment one is unhealthy; with this rule a server is never marked unhealthy while it initialises, and the only
  start failures are the timeout and a container that exits.

The user, the password and the database name are constants in the compose file (`darkraise`, a fixed throwaway
password that satisfies SQL Server's complexity rule, `darkraise_test`). They protect nothing: the server holds test
data, lives for one run and listens on loopback only. PostgreSQL and MySQL create the user and database from the
image's environment variables. SQL Server has no such variable, so its health check cannot ask for them: once
Compose reports the service healthy as `sa`, the script creates the login, the user and the database with
`sqlcmd`, and then connects once as the run's user to the run's database; `up` succeeds only if that connection
does. Task 1 confirms the client's path in the pinned image (`/opt/mssql-tools18/bin/sqlcmd`, with
`-C` for the server's self-signed certificate).

The PostgreSQL password is not proved in this epic: the image trusts connections from `127.0.0.1` inside the
container, so the health check and the version query succeed with any password, and the probe of §3.4 does not
authenticate. The epic that adds the PostgreSQL driver is the first to use it.

"Each run using its own database" (R11) holds because each run has its own servers: the compose project name is
unique to the run (§3.2). Tests of later epics create what they need inside that database, or further databases
through the driver.

### 3.2 The script

`tools/data/servers.py`, Python like the repository's other CI tools, with unit tests under `tools/tests` that run
it against a fake `docker` on `PATH`.

- `servers.py up [--project NAME] [--out FILE] [--timeout SECONDS] [SERVICE...]` starts the named services, or all
  of them. In order: it checks that the host's available memory covers the selected services' limits plus 512 MB
  and exits 1 naming both figures if not; pulls the images the host does not have yet (`docker compose pull
  --policy missing`, or no pull when `docker image inspect` finds every digest) under its own 600 s bound, failing
  with a line that names the pull, so a slow registry is not reported as an unhealthy server and a registry outage
  does not fail a run whose images are already on the host; runs
  `docker compose -p NAME -f tools/data/compose.yml up -d --wait` under the timeout (default 180 s); runs the SQL
  Server setup of §3.1; asks each server for its version through its own client and compares it with the
  `darkraise.version` label (below); reads each published port with `docker compose port`; opens a TCP connection
  from the host to `127.0.0.1:<port>` of each server, failing the start and naming the server if it is refused; and
  writes the servers file (§3.3) to `FILE`. The file lists every running service of the project, not only the ones
  named on this call. The default `FILE` is `artifacts/data-servers.json` under the repository root (git-ignored).
  It prints the file's absolute path, because a test process runs from its dll's directory and would resolve a
  relative `DARKRAISE_DATA_SERVERS` elsewhere, and one line per server with its startup time.
- `up` is idempotent: on a project that is already running it starts what is missing, and the SQL Server setup
  creates the login, the user and the database only if they are missing.
- A version matches its label by one rule, which `ServerProbe` (§3.4) uses too: for PostgreSQL the major version
  equals the label; for MySQL the reported version starts with the label followed by a dot, so `8.40` does not
  match `8.4`; for SQL Server the reported major version is the one a release-to-major table gives the label
  (2022 is 16, 2019 is 15).
- The default project name is `COMPOSE_PROJECT_NAME` when `GITHUB_ACTIONS` is `true` and that variable is set: ghr
  sets it to a name unique to the runner instance and always removes that project
  (`ghr/internal/runner/lifecycle.go:161`, `cleanup.go:53`), so two pool jobs of one run never share servers. The
  variable is not adopted outside a GitHub job, where it would be a developer's own project. Otherwise the default
  is `darkraise-data-<run id>-<attempt>-<job>`, lower-cased, in a GitHub job, and elsewhere
  `darkraise-data-<the first 8 hex digits of the SHA-256 of the checkout's absolute path>`, so two worktrees on the
  dev host never share servers. A `--project` value that is not a valid compose project name (lower-case letters,
  digits, hyphens and underscores) exits 2.
- If a service is not healthy when the timeout ends, or any later step fails, `up` prints for each such service
  the last 40 lines of its log, the output and exit code of its last health probe, and the container's state
  (`Status`, `ExitCode`, `OOMKilled`); then it removes the project's services (as `down` does), writes no file and
  exits 1.
- `servers.py down [--project NAME] [--out FILE]` runs `docker compose -p NAME -f tools/data/compose.yml down -v`
  and deletes the servers file at `FILE` (the same default as `up`) if it is there. It passes the compose file and
  no `--remove-orphans`, so it removes this file's services and nothing else that shares the project name: on the
  pool that name is the job's own default compose project. It exits 0 when the project does not exist, and exits 0
  with a note when `docker` is missing, since nothing can exist to remove and the stop step must not add a second
  red step to a start that already failed for that reason.
- `servers.py list` prints the services and their labels from the compose file, without Docker.
- For `up`, a missing `docker`, a compose file that breaks a rule of §3.1, or an unknown service name exits 2 with
  one line saying which, before anything is started.

The script never pulls with a tag alone and never passes a host port. It holds no state besides the servers file.

### 3.3 The servers file and the two variables

The servers file is JSON: an array with one object per running server.

```json
[{ "id": "postgres-18", "provider": "postgres", "version": "18", "host": "127.0.0.1", "port": 49160,
   "user": "darkraise", "password": "…", "database": "darkraise_test" }]
```

Tests learn about servers from two environment variables and nothing else:

- `DARKRAISE_DATA_SERVERS`: the path of a servers file. Unset or empty means no server is announced.
- `DARKRAISE_DATA_REQUIRE`: a comma-separated list of server ids that must be in the file. CI sets it to the ids it
  started, so that a server silently missing from the file fails the run instead of shrinking it.

| State | What the `Category=Database` tests do |
|---|---|
| both variables unset or empty | both tests of §3.5 are reported skipped, with the reason "no database server announced (DARKRAISE_DATA_SERVERS)" |
| the file lists servers | every behaviour test runs once per listed server it applies to |
| `DARKRAISE_DATA_SERVERS` is set and the file is missing, unreadable, not the JSON above, lists no server, lists an id twice, or lists an unknown provider | the announcement test fails naming the path and what is wrong; nothing is skipped |
| `DARKRAISE_DATA_REQUIRE` names an id the file does not list, or is set while no file is announced | the announcement test fails naming each such id; nothing is skipped |

Skipping happens in the first state only. In the last two, the behaviour tests still run against every server the
file does list; when it lists none, the theory's single row fails and points at the announcement test.

### 3.4 The behaviour library

`tests/Darkraise.Data.Testing` (namespace `Darkraise.Data.Testing`, `net10.0`, not packed), the data counterpart of
`Darkraise.Imaging.Testing`, and like it added to `Darkraise Framework.slnx`. It has no `PackageReference` and references no test framework, sets `IsAotCompatible`
and treats warnings as errors, so code that the NativeAOT app of epic 7 could not run fails this project's build.
It holds:

| Type | What it is |
|---|---|
| `DatabaseServer` | one entry of the servers file: `Id`, `Provider`, `Version`, `Host`, `Port`, `User`, `Password`, `Database` |
| `DatabaseServers` | reads the two variables and the file into the list of servers and the list of problems (§3.3); pure over its inputs, so tests pass it text instead of an environment |
| `BehaviourTest` | a name, the providers it applies to (all by default), and `Func<DatabaseServer, CancellationToken, Task>` |
| `BehaviourSuite` | `All`: every behaviour test, each listed once by hand |
| `Check` | the assertions behaviour tests use (`Equal`, `True`, `Throws`), throwing `BehaviourFailedException` with the expected and actual values |
| `ServerProbe` | the opening exchange of each wire protocol, enough to prove a server answers (below) |

A behaviour test is a static method `Task Name(DatabaseServer server, CancellationToken cancellation)` on a class
in `Darkraise.Data.Testing.Behaviour`. A guard test in the core suite reflects over that namespace and fails when
a method of that shape is missing from `BehaviourSuite.All`, is listed twice, or shares its name with another
(A9); the list is written by hand because the NativeAOT app cannot discover methods by reflection. Each entry of
`BehaviourSuite.All` is built from the method group and its name is the method's name, so the guard compares each
entry's `Delegate.Method` with the methods it found.

**The skeleton.** Until a driver exists the suite holds one test, `Server_answers_its_opening_exchange`, written
once and run against every server: it calls `ServerProbe.OpenAsync(server)` and checks the version the server
reports against the server's `Version`, where the exchange carries one.

| Provider | Exchange | What it proves |
|---|---|---|
| `postgres` | send `SSLRequest` (8 bytes); read one byte | the byte is `S` or `N`: a PostgreSQL server is listening. The exchange carries no version; `servers.py up` compares it with the label (§3.2) |
| `mysql` | read the initial handshake packet | protocol version 10 and a server version string that starts with the expected `8.4` |
| `sqlserver` | send a TDS `PRELOGIN` packet; read the response | a tabular response (type 4) whose `VERSION` option has the major version of the expected release (16 for 2022) |

Each probe has a limit of 5 s that covers the whole exchange, connect and read, and is a parameter; it reads at
most 4,096 bytes, and fails with `BehaviourFailedException` naming the server id and what it received when the
peer refuses, closes early, stays silent or answers something else. A cancelled caller's token surfaces as
`OperationCanceledException`. The parsers take bytes and are tested with recorded answers and malformed ones, with
no server; a MySQL ERR packet (first payload byte `0xFF`) in place of the handshake is one of the malformed cases.
The socket cases of A8 run against a loopback listener the test opens, with a short limit, so the silent-peer case
does not wait 5 s.

The probes are scaffolding with an end date: the epic that adds a provider's driver replaces that provider's probe
with tests that connect through the driver, and deletes the probe.

**What later epics add here**, so that it is not built now: a way to get a `DatabaseSource` and context options for
a server (epics 10 and 12, when those types exist), per-test database or schema isolation through the driver
(epic 12), a way to run one behaviour test, as a filter the row source applies so that the xUnit host and the
NativeAOT app share it (epic 10, with the first tests beyond the skeleton), and the project reference to
`Darkraise` itself, which the library does not need while the module is empty.

### 3.5 The xUnit host

`tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs` in the core suite, which gains a project reference to
the library:

- `Runs(string server, string test)`: one theory, marked `Category=Database`, with one row per pair of announced
  server and applicable behaviour test. It runs the test under a 60 s limit and rethrows its failure. With neither
  variable set it reports one skipped row with the reason of §3.3; with a variable set and no usable server, one
  failing row.
- `Announcement_is_usable`: marked `Category=Database`; fails listing every problem `DatabaseServers` found (§3.3,
  the last two states); skipped when neither variable is set.

The theory's rows come from a pure function over `DatabaseServers`' result, which is unit-tested for the skipped
row, the failing row and the pairs. The 60 s limit is a parameter of the code that runs one behaviour test, so its
test uses a short one (A15).

Everything else is ordinary unit tests that need no server and run in the portable suite on every platform: the
states of §3.3 over text inputs, the row source, the registration guard, and the probe parsers.

The core suite therefore still passes on a machine with no server and no Docker: the two `Category=Database` tests
skip. `tools/test.sh` is unchanged (decision 6).

### 3.6 CI

`portable-tests.yml` gains a boolean input `database` (default false). `ci.yml` passes true for a push and for a
dispatch that runs the portable job; `publish.yml` does not pass it (epic 8). In the Linux job, when it is true:

1. The existing **Test** step also excludes `Category=Database`, so the core result does not depend on servers.
2. **Start database servers**, after the Test step and the Corpus tests step, so the servers do not hold memory
   beside either suite, under `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`:
   `python3 tools/data/servers.py up --out "$RUNNER_TEMP/data-servers.json"`. Its log shows the host name, the
   available memory and each server's startup time. A host without Docker fails here with the script's own message;
   the job does not try to install it.
3. **Data tests**, under `${{ !cancelled() && steps.<start step id>.outcome == 'success' }}`: the suite's dll with
   `--filter-trait "Category=Database"`, `--minimum-expected-tests 4` (three servers and the announcement test),
   `--timeout 600s`, its own results directory, and for this step only `DARKRAISE_DATA_SERVERS` set to that file
   and `DARKRAISE_DATA_REQUIRE` set to the three ids, written out in the workflow: the list is deliberately not
   taken from the script that wrote the file. A failed start is one red step that names its cause; a red core
   suite does not stop the data tests.
   Note, 2026-11-29 (data AOT test app spec): the two variables are set by the `Data tests` and `Data tests (NativeAOT)` steps, with equal values, and by no other step.
4. **Stop database servers**, under `${{ always() && inputs.database }}`:
   `python3 tools/data/servers.py down --out "$RUNNER_TEMP/data-servers.json"`.
5. **Summary** adds the suite `data` to the table `tools/ci-summary.py` prints.

Steps 2 and 4 are added by task 3 and steps 1, 3 and 5 with the library (§3.8), so the early push has no step that
needs a test which does not exist yet.

Note, 2026-11-29 (data gates spec): `publish.yml`'s `portable` job now passes `database: true`, so a `master` or tag
publish runs the Data tests, the NativeAOT data run and `Data runs agree` before `publish`, which needs `portable`,
packs.

The macOS leg and the Windows job are unchanged: no server is announced there and the two tests skip.
`tools/tests/test_workflows.py` gains the checks of A10.

A job whose runner is killed, or whose cancellation grace period runs out, never reaches step 4. ghr removes a
job's compose projects when its runner ends (`ghr/README.md:28`, `ghr/internal/runner/cleanup.go:51`), which is
why the servers are a compose project and not plain `docker run` containers, which ghr removes only by a name
prefix configured on the pool (`ghr/README.md:85`).

### 3.7 Documentation

`CLAUDE.md`: the two commands under Build Commands, the `Category=Database` trait and the two variables under
Testing & Build Gotchas, the CI section's sentence on the data step, `Darkraise.Data.Testing` under Tests &
Samples, and one line on refreshing the image digests: the command, and that a refresh is its own commit. The same
change corrects the CI section's sentence "No build or test runs on the dev host: every check is a push", which
programme constraint 5 and §3.8 contradict: filtered builds and tests, and the servers, do run on the dev host.

The programme spec's R11 is reworded in the same change as this spec's approval. It reads:

> **R11** PostgreSQL, MySQL and SQL Server servers are reachable from CI jobs on the pool, each run using its own
> servers; reaching them from the Windows job is deferred (register `2026-11-29-data-ci-services`, row 4). The data
> tests are part of the core suite, are marked `Category=Database`, and skip where no server is announced, so the
> portable suite still passes where no server exists. The ORM's behaviour tests are written once and run against
> every provider.

### 3.8 Delivery and testing

One plan on `feat/data-ci-services` in the worktree `../darkraise-framework-data-ci-services`, cut from `master`.

The plan opens with three tasks in this order, which is what the riskiest assumption needs:

1. The three digests and the compose file, proved on the dev host: Compose accepts the file, the three servers
   start under their limits and pass their health checks, and the mount points, the fresh data directories' sizes
   and the `sqlcmd` path are confirmed.
2. The script and its unit tests.
3. The Start and Stop steps of §3.6, and nothing else in the workflows.

The early push of decision 8 follows task 3. It passes when the Start database servers step is green, which
includes the host's connection to each published port, and its log shows the host name, the available memory and
each server's startup time. The library, its host, the remaining CI steps and the documentation follow.

Each task is verified on the dev host under the memory cap (programme constraint 5): the Python tool tests, a
filtered run of the core suite's dll, and, for the tasks that touch the servers, `servers.py up`, the
`Category=Database` tests against the three local servers, and `servers.py down` (decision 9). The dev host has
Docker 29.5 and Compose 5.1 (`docker info`, `docker compose version`, 2026-11-29). The three containers are capped
at 4.5 GB together and are stopped as soon as the check ends. A run filtered to the `Category=Database` trait
alone, with no server announced, holds only skipped tests, which Microsoft Testing Platform may report as "zero
tests ran" (exit code 8); the first such run on the dev host settles it, and if so the no-server check filters by
the `Data` namespace instead, and `CLAUDE.md` says so.

The branch is pushed for the pool run once at the end of the epic, and once early as decision 8 says. The last
commit passes the push run with the data step green on PostgreSQL 18, MySQL 8.4 and SQL Server 2022.

The gates-declared plan, in flight in `../darkraise-framework-gates-declared`, also edits the workflow tests and
the CI tools. If it merges first, this branch is rebased on `master` before its last push, so the run that is
accepted is the merged state.

### 3.9 Approaches considered

- **Services only (the do-less option).** The compose file, the script and a CI step that checks the three ports
  with the servers' own clients; no library and no test until the first driver. It meets "reachable from CI" and
  nothing else: D1's exit also asks for the behaviour suite's skeleton running, and the first two driver and model
  epics would each have to invent the suite's shape while building on it.
- **The suite as xUnit tests in the core suite.** The least code today. It leaves epic 7 with either xUnit under
  NativeAOT, unverified, or a second copy of every behaviour test.
- **A framework-free library with an xUnit host (chosen).** About six small types more than the option above, and
  one hand-written list guarded by a test; in return the suite's shape is fixed once, and R3 runs the same tests.

## Acceptance

A1. [test, high] Against a fake `docker`, `servers.py up --out F` checks the available memory, pulls only missing images, starts every service of `tools/data/compose.yml` in the compose project of §3.2 with `up -d --wait`, runs the SQL Server setup, compares each server's reported version with its label, opens a TCP connection from the host to each published port, and writes F with one entry per running service holding its id, provider, version, host `127.0.0.1`, published port, user, password and database; against real servers the same is shown by A5 and A13.
A2. [test, neg, high] When a service is not healthy within the timeout, `servers.py up` exits 1, prints the tail of that service's log, its last health probe's output and the container's state, removes the project's services and leaves no servers file; a server that reports a version other than its label and a published port that refuses the host's connection fail the same way; a failed or slow image pull is reported as a pull failure, and too little available memory as that, before anything starts.
A3. [test, high] Against a fake `docker`, `servers.py down` runs `down -v` with the project name and the compose file and without `--remove-orphans`, so it removes nothing that is not a service of the compose file, deletes the servers file, and exits 0, also when the project does not exist or `docker` is missing.
A4. [test, neg, high] In `tools/data/compose.yml` no service publishes a port on an address other than `127.0.0.1` or names a host port, every image is pinned by digest, every service has a memory limit, the three labels and a health check that connects over TCP to `127.0.0.1` with a `start_period` of at least 180 s, none has a named volume, and the PostgreSQL and MySQL data directories are sized `tmpfs` mounts; `servers.py` exits 2 before starting anything when a rule is broken.
A5. [test, high] On the pool's push run the Data tests step runs the behaviour suite against PostgreSQL 18, MySQL 8.4 and SQL Server 2022 and passes: each server answers its protocol's opening exchange from the test process, and MySQL and SQL Server report the version the compose file names.
A6. [test, high] With neither variable set, the `Category=Database` tests are reported skipped with the reason naming `DARKRAISE_DATA_SERVERS`, and the core suite passes.
A7. [test, neg, high] With `DARKRAISE_DATA_SERVERS` naming a file that is missing, unreadable or malformed, lists no server, lists an id twice or lists an unknown provider, or with `DARKRAISE_DATA_REQUIRE` naming an id the file does not list or set while no file is announced, the announcement test fails naming the path or the id, and no test is skipped for that reason; the behaviour tests still run against each server the file lists, and with none listed the theory reports one failing row.
A8. [test, neg, high] Given a peer that refuses the connection, closes at once, sends nothing, or answers bytes that are not its protocol's opening (a MySQL ERR packet among them), each probe fails within its limit (5 s by default) with a `BehaviourFailedException` naming the server id and what was received; it does not hang and throws no other exception type, except `OperationCanceledException` when the caller's token is cancelled.
A9. [test, neg, high] A behaviour test method that is not in `BehaviourSuite.All`, one listed twice, and two with the same name are each reported by the registration guard; the library has no `PackageReference`, its assembly references no xUnit assembly, and its project sets `IsAotCompatible` and `TreatWarningsAsErrors`.
A10. [test, high] In the workflows `ci.yml` passes `database: true` and `publish.yml` does not pass `database`; the core Test step excludes `Category=Database`; the start step comes after the Test and Corpus tests steps under `${{ !cancelled() && inputs.database && steps.build.outcome == 'success' }}`; the Data tests step runs under `${{ !cancelled() && steps.<start step id>.outcome == 'success' }}`, filters `Category=Database` with `--minimum-expected-tests 4`, a timeout and its own results directory, and is the only step that sets the two variables; the ids in `DARKRAISE_DATA_REQUIRE` are exactly the services of `tools/data/compose.yml`; the stop step runs under `${{ always() && inputs.database }}`; and the Summary step adds the suite `data`.
Note, 2026-11-29 (data AOT test app spec): A10's only-step clause now reads: the two variables are set by the `Data tests` and `Data tests (NativeAOT)` steps, with equal values, and by no other step.
A11. [test, high] `servers.py` never passes a host port and passes the project name through; with no `--project` the name is `COMPOSE_PROJECT_NAME` when `GITHUB_ACTIONS` is `true` and that variable is set, otherwise `darkraise-data-<run id>-<attempt>-<job>` lower-cased in a GitHub job, and elsewhere `darkraise-data-` followed by 8 hex digits derived from the checkout's path, which differ between two checkouts.
A12. [demo, high] `CLAUDE.md` names the two commands, the `Category=Database` trait, the two variables, `Darkraise.Data.Testing`, the CI section's sentence on the data step and the digest-refresh line, and the programme spec's R11 reads as §3.7 gives it.
A13. [demo, high] On the dev host `servers.py up` starts the three servers and returns only after each server's own client has connected over TCP to the run's database as the run's user and reported the version its label names; a second `up postgres-18` under another project name succeeds beside it on a different port; and `servers.py down` for each project leaves no container, network or volume of that project.
A14. [test, neg, high] `servers.py up` exits 2 with one line, before anything is started, when `docker` is missing, when a service name is unknown, or when `--project` is not a valid compose project name; `servers.py list` prints the services and their labels with no `docker` on `PATH`.
A15. [test, neg, high] A behaviour test that does not finish within the limit of `Runs` (60 s, shortened in the test) fails its row naming the server and the test, and does not hang the suite.

## Riskiest assumption

That a job on the pool can pull the three images, start them inside the hosts' memory, and reach them on the
loopback ports Docker publishes.

Evidence, from the pool's own documentation and not from a run: jobs run natively on the host, "so Docker, Docker
Compose and Testcontainers behave as they do on a developer machine" (`/root/repositories/ghr/README.md:21`); the
job user is in the `docker` group (`ghr/docs/toolchains.md:52`); compose projects are removed when a runner ends
(`ghr/README.md:28`). On the dev host the same commands exist (`docker compose version`: v5.1.4, 2026-11-29).

Not yet shown:

- that the two pool hosts have about 5 GB available for the containers after a build, that they can reach Docker
  Hub and `mcr.microsoft.com` within Docker Hub's limit on anonymous pulls, and how long SQL Server takes to accept
  connections there;
- anything started anywhere: that the three images start under these limits, pass the TCP health checks and carry
  `sqlcmd` at the stated path is unshown on the dev host too, until task 1;
- both hosts: one push lands on one of the two pool hosts, so one run shows one host;
- that Docker on the pool hosts, which run inside LXC containers with nesting, enforces container memory limits,
  allows `tmpfs` mounts, and has a Compose version with `--wait` and the pull option used;
- how many jobs one host runs at once: the containers sit outside the runner's `MemoryMax`
  (`ghr/internal/runner/lifecycle.go:152`), so a second job's build can take the memory the precheck saw as
  available.

unverified — tasks 1 to 3 of the plan verify it (§3.8): the compose file proved on the dev host, the script, and
the Start and Stop steps, before the library. The branch is pushed once at that point (decision 8, consented
2026-11-29), so that a pool that cannot run the servers is known before the suite is built on them.

## Critic findings

Architecture critic, 2026-11-29 (`.dforge/critic-2026-11-29-data-ci-services-design-report.md`): 1 Blocker, 2 High,
7 Medium, 5 Nit.

- **Blocker, fixed.** SQL Server's health check needed a login the script created only after the health wait. It
  now checks as `sa`; the script sets up and verifies the run's user afterwards (§3.1, §3.2).
- **High, fixed.** The default project name was unique per run, not per job. It is now ghr's per-runner
  `COMPOSE_PROJECT_NAME`, or includes the job (§3.2, A11).
- **High, fixed.** Health checks over the Unix socket could pass against the images' temporary startup server.
  Every check connects over TCP to `127.0.0.1` (§3.1, A4).
- Medium, fixed: the image pull has its own bound and message (§3.2, A2); a memory precheck and the container's
  state on failure (§3.2, A2); the start step's position and condition (§3.6, A10); the health probe's output on
  failure (§3.2, A2); `tmpfs` data directories (§3.1); the Windows route named in decision 4.
- Medium, not taken: a `DARKRAISE_DATA_TESTS` filter to run one behaviour test. The suite holds one test now; the
  epic that first adds many (10) adds the filter with them.
- Nit, fixed: the reason given for relying on ghr's cleanup (§3.6); A10 no longer repeats an existing check;
  SQL Server's limit raised to 2.5 GB; every server's version is compared with its label (§3.2, A1); a digest
  refresh line in `CLAUDE.md` (§3.7).

## Review rulings

Fable's spec review, round 1, 2026-11-29 (`.dforge/spec-review-2026-11-29-data-ci-services-design-1-report.md`):
46 rulings, 2 undecided (decisions 8 and 9), no Blocker or High open, so no second round ran. Every ruling below is
applied.

- Decision 1 — sound as written; the spec takes no fast-mode shortcut.
- Decision 2, `Finish: merge`, `Worktree: worktree` — sound as written; only the feature branch is pushed.
- Decision 3 — sound as proposed, no text change; ghr's installer installs the compose plugin and ghr finds a
  job's compose projects by working directory as well as by name.
- ghr citations — all confirmed by opening the files; `README.md:85` added for the name-prefix rule (§3.6).
- Decision 4 — sound as proposed; the register's row 4 gains the Windows route.
- Decision 5 — sound as proposed.
- Decision 6 — sound as proposed; §3.7 gives R11's replacement text verbatim so A12 can be checked.
- Decision 7 — sound as written.
- Conformance with R11, the D1 exit, R3, R13, D4, D5 and architecture spec §3.11 — conforms; the two departures
  from constraint 5 became decisions 8 and 9.
- Protocol claims of §3.4 — correct; a MySQL ERR packet joins the malformed cases (§3.4, A8).
- Container claims of §3.1 — correct; whether SQL Server starts on `tmpfs` is uncertain, so it gets none.
- Critic Blocker (SQL Server health check) — closed by the current text.
- Critic High (project name per job) — closed; the fix opened the two project-name findings below.
- Critic High (health checks over the Unix socket) — closed; it left the `start_period` gap below.
- Critic Mediums listed as fixed — confirmed; the two partly applied ones (`tmpfs` in A4, the register's Windows
  route) are now applied.
- Critic Medium not taken (`DARKRAISE_DATA_TESTS`) — stands; named in §3.4 as epic 10's to add.
- Critic Nits listed as fixed — confirmed; §3.4's stale sentence on the PostgreSQL version corrected.
- Riskiest assumption — the right one, honestly evidenced; four items added to "Not yet shown".
- [Medium] The early push could not go green and "the plan's first task" was overloaded — tasks 1 to 3 named in
  §3.8; the early push follows task 3 and needs only the Start step green; the Data tests and Summary steps come
  with the library (§3.6).
- [Medium] `up` never connected from the host to a published port — it now does, and fails the start if refused
  (§3.2, A1, A2).
- [Medium] Health-check timing unspecified — every check sets `start_period` to at least 180 s (§3.1, A4).
- [Medium] `COMPOSE_PROJECT_NAME` with `down -v --remove-orphans` could remove other containers — the variable is
  adopted only in a GitHub job; `down` passes the compose file and no `--remove-orphans` (§3.2, A3).
- [Medium] The local default project was shared by every worktree — it is derived from the checkout's path
  (§3.2, A11).
- [Medium] How `compose.yml` is read without Docker was not stated — the file is YAML's JSON subset, read with
  `json.load` (§3.1).
- [Medium] `tmpfs` mounts were unsized and charged to the limits — each mount has a size and each limit counts it;
  MySQL's limit is 1.5 GB; SQL Server gets no `tmpfs` (§3.1, A4).
- [Medium] `up` pulled on every run — it pulls only missing images (§3.2).
- [Medium] A file that lists no server read two ways — "lists no server" and "lists an id twice" are problems
  (§3.3, A7).
- [Medium] The step conditions read two ways — the three conditions are written out, and the start step follows
  the Corpus tests step (§3.6, A10).
- [Medium] The parser tests did not cover A8's socket cases — the limit covers the whole exchange and is a
  parameter; the socket cases use a loopback listener (§3.4, A8).
- [Medium] A1, A3 and A11 read two ways — each says what the fake-`docker` test proves; the real behaviour is A5
  and the new demonstration A13.
- [Medium] Rules of the design with no statement — added to A2, A3, A7, A9, A10 and A12, and as A14 and A15.
- [Nit] Version comparison rule — stated once, for the script and the probe (§3.2).
- [Nit] The PostgreSQL password is never proved — said so in §3.1.
- [Nit] The servers file's content and path — every running service; absolute path printed; `down --out` (§3.2).
- [Nit] A missing Docker gave two red steps — `down` exits 0 with a note (§3.2, A3).
- [Nit] Project names not validated — the built name is lower-cased; an invalid `--project` exits 2 (§3.2, A14).
- [Nit] A second `up` on a running project — `up` is idempotent (§3.2).
- [Nit] How the guard matches an entry to a method — entries are built from the method group (§3.4).
- [Nit] The new project and the solution — added to `Darkraise Framework.slnx` (§3.4).
- [Nit] The SQL Server licence — `ACCEPT_EULA=Y` and the Developer edition named (§3.1).
- [Nit] The Data tests step had no timeout — `--timeout 600s` (§3.6, A10).
- [Nit] How A6 is tested, and a trait-only run with no server — the row source is a pure, unit-tested function
  (§3.5); the dev-host run settles the "zero tests ran" question (§3.8).
- [Nit] A1's "a compose project named for the run" — now "the compose project of §3.2".
- [Nit] `CLAUDE.md`'s "No build or test runs on the dev host" — corrected in the same change (§3.7).
- [Nit] Register row 3 — cites A5.
- Internal consistency otherwise — sound as written.
