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

Proposed by the author, to be answered by the owner at the spec review:

3. **Where the servers run** (§3.1): in containers the CI job itself starts with Docker Compose and removes when it
   ends, from one compose file in the repository; the dev host uses the same file. The alternative is servers the
   owner hosts permanently on the homelab, which a job reaches with credentials from repository secrets and in which
   each run creates and drops its own database. Containers need nothing set up or kept running, give every run a
   server nobody else has touched, and work the same on the dev host. The pool supports it as installed: ghr runs
   jobs natively on a host that has Docker, as a user in the `docker` group, and removes a job's compose projects
   when its runner ends (`/root/repositories/ghr/README.md:21`, `:28`, `:83`; `docs/toolchains.md:52`).
4. **The Windows half of R11 is deferred** (§2): R11 also asks that the servers be reachable from the Windows job.
   GitHub refuses hosted jobs on this account for billing (dispatch 46209387834, 2026-11-29), a hosted Windows
   runner cannot run Linux containers, and nothing written for it could be run. It becomes a deferred register row,
   picked up when hosted runners are restored. Until then the `Category=Database` tests skip on Windows, as on macOS.
   The route stays open: the Windows job will start servers installed natively on the runner and write the servers
   file of §3.3, which is the only thing tests read; `DatabaseServers` therefore assumes nothing about the host
   address or about ids being compose service names.
5. **Shape of the behaviour suite** (§3.4): the tests live in a library that references no test framework, and the
   core suite runs each of them through one xUnit theory. R3 has a NativeAOT-published app run the same suite
   (epic 7); a suite written as xUnit tests could only run there if xUnit v3 4.0 runs under NativeAOT, which is
   unverified, and a second copy of the tests for the app would break "written once" (R11).
6. **R11's wording** (§3.5): "a suite of `tools/test.sh` marked `Category=Database`" is read as: the data tests are
   part of the core suite, carry `Category=Database`, and skip where no server is announced. No `data` suite is
   added to `tools/test.sh`, which is a Windows tool this epic cannot run.
7. **Server versions** (§3.1): one version per provider now, the newest the programme names — PostgreSQL 18,
   MySQL 8.4, SQL Server 2022. PostgreSQL 14 to 17, MySQL 8.0 and SQL Server 2019 are each one more service in the
   compose file, added by the epic whose requirement names them (R13, D4, D5), together with whatever keeps the
   push run short.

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

`tools/data/compose.yml` is the one list of servers. Each service is one server and carries three labels the script
reads: `darkraise.provider` (`postgres`, `mysql`, `sqlserver`), `darkraise.version` (the version the tests expect,
`18`, `8.4`, `2022`) and `darkraise.port` (the server's port inside the container). The service name is the server's
id: `postgres-18`, `mysql-8.4`, `sqlserver-2022`.

| Service | Image | Memory limit |
|---|---|---|
| `postgres-18` | `postgres`, 18 | 512 MB |
| `mysql-8.4` | `mysql`, 8.4 | 1 GB |
| `sqlserver-2022` | `mcr.microsoft.com/mssql/server`, 2022 | 2.5 GB; SQL Server does not start below 2 GB |

Rules every service follows, each checked by a test that reads the file (A4):

- The image is pinned by digest (`name:tag@sha256:…`): a job on the pool is root-equivalent through Docker, so what
  it pulls must not change under a tag. The plan's first task resolves the three digests and records the command.
- Its port is published on `127.0.0.1` with no host port named, so Docker picks a free one: two runs on one host
  never collide, and the server is not reachable from the network with the credentials below.
- It has a memory limit and no named volume. The data directory of PostgreSQL and MySQL is a `tmpfs` mount, so it
  ends with the container and costs no disk I/O; SQL Server's is too if the plan's first task shows the server
  starts on one, and otherwise stays an anonymous volume that `down -v` removes.
- It has a health check that runs the server's own client inside the container over TCP to `127.0.0.1`
  (`pg_isready -h 127.0.0.1` then `psql -h 127.0.0.1`, `mysql -h 127.0.0.1 --protocol=TCP`, `sqlcmd -S 127.0.0.1`).
  A check over the image's Unix socket can pass against the temporary, socket-only server the PostgreSQL and MySQL
  entrypoints run while they create the user and database, before the real server listens on the published port.
  The PostgreSQL and MySQL checks connect to the run's database as the run's user; the SQL Server check connects
  as `sa` (below).

The user, the password and the database name are constants in the compose file (`darkraise`, a fixed throwaway
password that satisfies SQL Server's complexity rule, `darkraise_test`). They protect nothing: the server holds test
data, lives for one run and listens on loopback only. PostgreSQL and MySQL create the user and database from the
image's environment variables. SQL Server has no such variable, so its health check cannot ask for them: once
Compose reports the service healthy as `sa`, the script creates the login, the user and the database with
`sqlcmd`, and then connects once as the run's user to the run's database; `up` succeeds only if that connection
does. The plan's first task confirms the client's path in the pinned image (`/opt/mssql-tools18/bin/sqlcmd`, with
`-C` for the server's self-signed certificate).

"Each run using its own database" (R11) holds because each run has its own servers: the compose project name is
unique to the run (§3.2). Tests of later epics create what they need inside that database, or further databases
through the driver.

### 3.2 The script

`tools/data/servers.py`, Python like the repository's other CI tools, with unit tests under `tools/tests` that run
it against a fake `docker` on `PATH`.

- `servers.py up [--project NAME] [--out FILE] [--timeout SECONDS] [SERVICE...]` starts the named services, or all
  of them. In order: it checks that the host's available memory covers the selected services' limits plus 512 MB
  and exits 1 naming both figures if not; pulls the images with `docker compose pull` under its own 600 s bound,
  failing with a line that names the pull, so a slow registry is not reported as an unhealthy server; runs
  `docker compose -p NAME -f tools/data/compose.yml up -d --wait` under the timeout (default 180 s); runs the SQL
  Server setup of §3.1; asks each server for its version through its own client and compares it with the
  `darkraise.version` label; reads each published port with `docker compose port`; and writes the servers file
  (§3.3) to `FILE` (default `artifacts/data-servers.json`, git-ignored). It prints the path and one line per server.
- The default project name is `COMPOSE_PROJECT_NAME` when that is set: ghr sets it to a name unique to the runner
  instance and always removes that project (`ghr/internal/runner/lifecycle.go:161`, `cleanup.go:53`), so two pool
  jobs of one run never share servers. Otherwise it is `darkraise-data-<run id>-<attempt>-<job>` in a GitHub job
  and `darkraise-data-local` elsewhere.
- If a service is not healthy when the timeout ends, or any later step fails, `up` prints for each such service
  the last 40 lines of its log, the output and exit code of its last health probe, and the container's state
  (`Status`, `ExitCode`, `OOMKilled`); then it removes the project (`down -v`), writes no file and exits 1.
- `servers.py down [--project NAME]` runs `docker compose -p NAME down -v --remove-orphans` and deletes the servers
  file at the default path if it is there. It exits 0 when the project does not exist.
- `servers.py list` prints the services and their labels from the compose file, without Docker.
- A missing `docker`, a compose file that breaks a rule of §3.1, or an unknown service name exits 2 with one line
  saying which, before anything is started.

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
| `DARKRAISE_DATA_SERVERS` is set and the file is missing, unreadable, not the JSON above, or lists an unknown provider | the announcement test fails naming the path and what is wrong; nothing is skipped |
| `DARKRAISE_DATA_REQUIRE` names an id the file does not list, or is set while no file is announced | the announcement test fails naming each such id; nothing is skipped |

Skipping happens in the first state only. In the last two, the behaviour tests still run against every server the
file does list; when it lists none, the theory's single row fails and points at the announcement test.

### 3.4 The behaviour library

`tests/Darkraise.Data.Testing` (namespace `Darkraise.Data.Testing`, `net10.0`, not packed), the data counterpart of
`Darkraise.Imaging.Testing`. It has no `PackageReference` and references no test framework, sets `IsAotCompatible`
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
(A9); the list is written by hand because the NativeAOT app cannot discover methods by reflection.

**The skeleton.** Until a driver exists the suite holds one test, `Server_answers_its_opening_exchange`, written
once and run against every server: it calls `ServerProbe.OpenAsync(server)` and checks the version the server
reports against the server's `Version`, where the exchange carries one.

| Provider | Exchange | What it proves |
|---|---|---|
| `postgres` | send `SSLRequest` (8 bytes); read one byte | the byte is `S` or `N`: a PostgreSQL server is listening. The exchange carries no version; the health check's `psql` covers it |
| `mysql` | read the initial handshake packet | protocol version 10 and a server version string that starts with the expected `8.4` |
| `sqlserver` | send a TDS `PRELOGIN` packet; read the response | a tabular response (type 4) whose `VERSION` option has the major version of the expected release (16 for 2022) |

Each probe connects with a 5 s limit, reads at most 4,096 bytes, and fails with `BehaviourFailedException` naming
the server id and what it received when the peer refuses, closes early, stays silent or answers something else.
The parsers take bytes and are tested with recorded answers and malformed ones, with no server (A8).

The probes are scaffolding with an end date: the epic that adds a provider's driver replaces that provider's probe
with tests that connect through the driver, and deletes the probe.

**What later epics add here**, so that it is not built now: a way to get a `DatabaseSource` and context options for
a server (epics 10 and 12, when those types exist), per-test database or schema isolation through the driver
(epic 12), and the project reference to `Darkraise` itself, which the library does not need while the module is
empty.

### 3.5 The xUnit host

`tests/Darkraise.Tests/Data/Behaviour/BehaviourSuiteTests.cs` in the core suite, which gains a project reference to
the library:

- `Runs(string server, string test)`: one theory, marked `Category=Database`, with one row per pair of announced
  server and applicable behaviour test. It runs the test under a 60 s limit and rethrows its failure. With neither
  variable set it reports one skipped row with the reason of §3.3; with a variable set and no usable server, one
  failing row.
- `Announcement_is_usable`: marked `Category=Database`; fails listing every problem `DatabaseServers` found (§3.3,
  the last two states); skipped when neither variable is set.

Everything else is ordinary unit tests that need no server and run in the portable suite on every platform: the
states of §3.3 over text inputs, the registration guard, and the probe parsers.

The core suite therefore still passes on a machine with no server and no Docker: the two `Category=Database` tests
skip. `tools/test.sh` is unchanged (decision 6).

### 3.6 CI

`portable-tests.yml` gains a boolean input `database` (default false). `ci.yml` passes true for a push and for a
dispatch that runs the portable job; `publish.yml` does not pass it (epic 8). In the Linux job, when it is true:

1. The existing **Test** step also excludes `Category=Database`, so the core result does not depend on servers.
2. **Start database servers**, after the Test step and under the corpus step's condition
   (`!cancelled() && steps.build.outcome == 'success'`), so the servers do not hold memory beside the core suite:
   `python3 tools/data/servers.py up --out "$RUNNER_TEMP/data-servers.json"`. A host without Docker fails here with
   the script's own message; the job does not try to install it.
3. **Data tests**: the suite's dll with `--filter-trait "Category=Database"`, `--minimum-expected-tests 4` (three
   servers and the announcement test), its own results directory, and for this step only
   `DARKRAISE_DATA_SERVERS` set to that file and `DARKRAISE_DATA_REQUIRE` set to the three ids, written out in
   the workflow: the list is deliberately not taken from the script that wrote the file. It runs only when the
   start step succeeded, so a failed start is one red step that names its cause; a red core suite does not stop
   it.
4. **Stop database servers**: `python3 tools/data/servers.py down`, `if: always()`.
5. **Summary** adds the suite `data` to the table `tools/ci-summary.py` prints.

The macOS leg and the Windows job are unchanged: no server is announced there and the two tests skip.
`tools/tests/test_workflows.py` gains the checks of A10.

A job whose runner is killed, or whose cancellation grace period runs out, never reaches step 4. ghr removes a
job's compose projects when its runner ends (`ghr/README.md:28`, `ghr/internal/runner/cleanup.go:51`), which is why the servers are a compose project and not plain `docker run` containers, which
ghr removes only by a name prefix configured on the pool.

### 3.7 Documentation

`CLAUDE.md`: the two commands under Build Commands, the `Category=Database` trait and the two variables under
Testing & Build Gotchas, the CI section's sentence on the data step, `Darkraise.Data.Testing` under Tests &
Samples, and one line on refreshing the image digests: the command, and that a refresh is its own commit. The programme spec's R11 is reworded as decision 6 says, in the same change as this spec's approval, and
its Windows clause points at the deferred row.

### 3.8 Delivery and testing

One plan on `feat/data-ci-services` in the worktree `../darkraise-framework-data-ci-services`, cut from `master`.

Each task is verified on the dev host under the memory cap (programme constraint 5): the Python tool tests, a
filtered run of the core suite's dll, and, for the tasks that touch the servers, `servers.py up`, the
`Category=Database` tests against the three local servers, and `servers.py down`. The dev host has Docker 29.5 and
Compose 5.1 (`docker info`, `docker compose version`, 2026-11-29). The three containers are capped at 4 GB
together and are stopped as soon as the check ends.

The branch is pushed for the pool run once at the end of the epic, and once early, after the task that adds the CI
steps, if the owner consents at the spec review (Riskiest assumption). The last commit passes the push run with the
data step green on PostgreSQL 18, MySQL 8.4 and SQL Server 2022.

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

A1. [test, high] `servers.py up --out F` starts every service of `tools/data/compose.yml` in a compose project named for the run, returns only after each server's own client has connected over TCP to the run's database as the run's user and reported the version its label names, and writes F with one entry per server holding its id, provider, version, host `127.0.0.1`, published port, user, password and database.
A2. [test, neg, high] When a service is not healthy within the timeout, `servers.py up` exits 1, prints the tail of that service's log, its last health probe's output and the container's state, removes the project and leaves no servers file; a failed or slow image pull is reported as a pull failure, and too little available memory as that, before anything starts.
A3. [test, high] `servers.py down` removes the project's containers, networks and volumes and exits 0, also when the project does not exist.
A4. [test, neg, high] In `tools/data/compose.yml` no service publishes a port on an address other than `127.0.0.1` or names a host port, every image is pinned by digest, every service has a memory limit, a health check that connects over TCP to `127.0.0.1` and the three labels, and none has a named volume; `servers.py` exits 2 before starting anything when a rule is broken.
A5. [test, high] On the pool's push run the Data tests step runs the behaviour suite against PostgreSQL 18, MySQL 8.4 and SQL Server 2022 and passes: each server answers its protocol's opening exchange from the test process, and MySQL and SQL Server report the version the compose file names.
A6. [test, high] With neither variable set, the `Category=Database` tests are reported skipped with the reason naming `DARKRAISE_DATA_SERVERS`, and the core suite passes.
A7. [test, neg, high] With `DARKRAISE_DATA_SERVERS` naming a missing, unreadable or malformed file, or `DARKRAISE_DATA_REQUIRE` naming an id the file does not list, the announcement test fails naming the path or the id, and no test is skipped for that reason.
A8. [test, neg, high] Given a peer that refuses the connection, closes at once, sends nothing, or answers bytes that are not its protocol's opening, each probe fails within 5 s with a `BehaviourFailedException` naming the server id and what was received; it does not hang and throws no other exception type.
A9. [test, neg, high] A behaviour test method that is not in `BehaviourSuite.All`, one listed twice, and two with the same name are each reported by the registration guard; the library has no `PackageReference`, and its assembly references no xUnit assembly.
A10. [test, high] In the workflows the core Test step excludes `Category=Database`, the two variables are set on the Data tests step only, the ids in `DARKRAISE_DATA_REQUIRE` are exactly the services of `tools/data/compose.yml`, the start step runs after the Test step under the corpus step's condition, the Data tests step runs only when the start step succeeded, the stop step runs under `if: always()`, and `publish.yml` does not pass `database`.
A11. [test, high] Two `servers.py up postgres-18` runs with different project names on one host both succeed and are given different ports; with `COMPOSE_PROJECT_NAME` set and no `--project`, that name is the project.
A12. [demo, high] `CLAUDE.md` names the two commands, the `Category=Database` trait, the two variables and `Darkraise.Data.Testing`, and the programme spec's R11 reads as decision 6 says.

## Riskiest assumption

That a job on the pool can pull the three images, start them inside the hosts' memory, and reach them on the
loopback ports Docker publishes.

Evidence, from the pool's own documentation and not from a run: jobs run natively on the host, "so Docker, Docker
Compose and Testcontainers behave as they do on a developer machine" (`/root/repositories/ghr/README.md:21`); the
job user is in the `docker` group (`ghr/docs/toolchains.md:52`); compose projects are removed when a runner ends
(`ghr/README.md:28`). On the dev host the same commands exist (`docker compose version`: v5.1.4, 2026-11-29).

Not yet shown: that the two pool hosts have about 4.5 GB available for the containers after a build, that they can
reach Docker Hub and `mcr.microsoft.com` within Docker Hub's limit on anonymous pulls, and how long SQL Server
takes to accept connections there.

unverified — the plan's first task verifies it: it adds the compose file, the script and the CI steps before the
library, and the branch is pushed once at that point if the owner consents, so that a pool that cannot run the
servers is known before the suite is built on them.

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
