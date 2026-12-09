# Remote module: test servers, the behaviour suite and the Remote gates — design

**Written 2026-12-09.** Remote programme, register row 3 (`docs/dforge/registers/2026-12-07-remote.md`): R6 and R26 of
the programme spec (`docs/dforge/specs/2026-12-07-remote-module-design.md`, "the programme spec" below), with what
its §4.5, §4.12 and §4.14 hand to this row. darkraise-framework at `c61af473b` (branch `feat/remote`).

**Execution strategy:** sequential — inline execution; one plan in the workspace `../darkraise-framework-remote`
(branch `feat/remote`, §3.10).

**Depth:** full — new-subsystem

## Decisions

Inherited, not asked again:

1. **Process.** The full dforge flow, as a programme with an epic register (programme spec decision 2). No fast
   mode is offered.
2. **Finish and worktree.** `CLAUDE.md`: keep the branch at the end of a plan; Remote work has one worktree.

Asked in this epic's brainstorm (2026-12-09), with the owner's answers quoted:

3. **The two audit tools before a client exists.** The module has no SSH client until row 5. Asked how far this
   epic takes `ssh-audit` and the Terrapin scanner: run them now, run them against the servers only, or declare the
   gates as text. Owner: **"Run them now (Recommended)"**, whose option read: "Pin both tools and run them in the
   Linux CI job in this epic: against each test server (which is also how each server's key-exchange, host-key,
   cipher and MAC lists get recorded, and how the old server is shown to lack strict key exchange), and in client
   mode against OpenSSH's own ssh as a stand-in that row 5 swaps for the module's client."
4. **How the server images are made.** Distributions backport strict key exchange into old packages, so a
   distribution's old OpenSSH is not an OpenSSH from before it. Owner: **"Build from pinned source
   (Recommended)"**: Dockerfiles under `tools/remote` build each server from its upstream tarball, pinned by
   SHA-256, on a base image pinned by digest.
5. **Where the server tasks are checked.** The dev host is Windows; Docker Desktop is installed and stopped. Owner:
   **"Hosted runner only (Recommended)"**, whose option read: "Nothing is started locally. feat/remote is pushed for
   CI after the task that adds the servers and their CI steps, again as often as the images need fixing, and once at
   the end, instead of the standing one push per epic; this answer is the consent for those pushes. The script's
   unit tests run locally against a fake docker." That answer is the consent for the pushes of §3.10; it covers
   `feat/remote` and nothing else.
6. **Windows and macOS.** Hosted Windows and macOS runners cannot run the Linux containers. Owner: **"Defer to a
   register row (Recommended)"**: the server tests skip there, and a deferred row is picked up when row 5 has a
   client to run. This epic still records `MLKem.IsSupported` per CI runner (§3.8).

Decided by the author, each open to change at the spec review:

7. **Where the behaviour suite runs** (§3.5): in `darkraise-core-tests`, the host that runs the same tests under
   the JIT and as a NativeAOT binary, under the trait `Category=RemoteServer`. The data module needed a separate
   NativeAOT app because its host was xUnit; this module has none to add.
8. **The three servers** (§3.1): OpenSSH 10.6p2, the newest portable release; OpenSSH 8.9p1, the last release
   before the post-quantum default (9.0) and well before strict key exchange (9.6); Dropbear 2026.94, its newest
   release. All three build on one base image.
9. **The harness is a second small copy, not shared with the data module's** (§3.4): `tests/Darkraise.Data.*` is
   reserved to the worktree `../darkraise-framework-ef` (owner rule 2026-11-29), and a shared project would have to
   move types out of it. Likewise `tools/remote/servers.py` imports nothing from `tools/data/servers.py`.
10. **The servers start right after the build step and stay up for the job** (§3.7): three idle daemons under
    128 MB each, so an image that no longer builds shows in the first minutes of a run, not after the suites.
11. **`publish.yml` does not start the servers yet** (§3.7): the suite exercises no module code until row 5, and a
    publish must not wait on an upstream tarball host for a check of test scaffolding. Register row 32 has row 5
    decide it.
12. **The stand-in client is held to both verdicts** (§3.6): OpenSSH's client, run with no configuration file, must
    be reported good by the Terrapin scanner and by the never-offered rule. The violations are proved on recorded
    outputs, not live.
13. **Keys are made per run; the password is a constant** (§3.1): host keys are generated in each container when it
    starts and the client key by `up`; no private key is committed.
14. **The internals grant waits for row 5** (§3.4): nothing in this epic reads an internal of core, so
    `InternalsVisibleTo` for `Darkraise.Remote.Testing` is added with the scripted peers that need it.

Early CI: first — consented 2026-12-09

Finish: keep

Worktree: in-place

## 1. Goal

Give every later Remote epic real SSH servers to test against, started by one command on the CI runner; fix the
shape of the behaviour suite before the first client code exists, so the transport epic adds tests to it instead of
inventing a harness; record what each server offers, which row 5 fixes the order of `Modern` from; and declare the
gates every Remote epic passes before it merges.

## 2. Scope

In: the server images, the compose file and the script that starts and stops the servers (§3.1, §3.2); the file that
announces them to tests (§3.3); the support project with its harness, one probe and one skeleton test (§3.4); its
host in `darkraise-core-tests` (§3.5); the pinned audit tools, the record of each server's offers and the client
audit (§3.6); the CI steps (§3.7); `MLKem.IsSupported` per runner (§3.8); the gates (§3.9); the documentation and
register entries (§3.10).

Out, each left to the row that owns it:

- Any type under `src/Darkraise/Remote`. No protocol, parser or cryptography code is written here.
- The scripted peers and the internals grant (row 5, programme spec §4.12).
- Servers on the Windows and macOS jobs (decision 6, register row 31).
- What later epics need from a server: an SFTP subsystem for Dropbear (row 9), a PAM build for
  keyboard-interactive (row 7), encrypted and other-format client keys (rows 7 and 14), forwarding settings
  (row 10), old network gear (row 15), a server in the bench job (row 19). Each adds it to its server's entry.
- The exact-list comparison of the module's offer with `Modern` (row 5, which fixes `Modern`'s order).
- Gating `publish.yml` on the suite (decision 11, register row 32).

## 3. Design

### 3.1 The servers

`tools/remote/compose.yml` is the one list of servers, written in YAML's JSON subset as `tools/data/compose.yml`
is, so the script reads it with `json.load`. Each service is one server; its name is the server's id.

| Service | Built from | Why it is in the matrix (R6) |
|---|---|---|
| `openssh-10.6` | `openssh-10.6p2.tar.gz`, `cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/` | current OpenSSH |
| `openssh-8.9` | `openssh-8.9p1.tar.gz`, same directory | from before strict key exchange and the post-quantum default |
| `dropbear-2026.94` | `dropbear-2026.94.tar.bz2`, `matt.ucc.asn.au/dropbear/releases/` | Dropbear |

Two Dockerfiles, `tools/remote/images/openssh/Dockerfile` and `tools/remote/images/dropbear/Dockerfile`, each with a
build stage and a runtime stage and the build arguments `VERSION` and `SHA256`, which the compose file sets per
service. Each service carries three labels the script reads: `darkraise.software` (`openssh`, `dropbear`),
`darkraise.version` (the upstream release: `10.6p2`, `8.9p1`, `2026.94`) and `darkraise.port` (the port inside the
container).

Rules every service follows, each checked by a test that reads the files (A1):

- Every `FROM` that names an external image is pinned by digest (`name:tag@sha256:…`), and all three services use
  the same one: a Debian release whose OpenSSL is 3.0, which OpenSSH 8.9p1 builds against. The first task resolves
  the digest and confirms the three builds (Riskiest assumption).
- The source tarball is fetched over HTTPS from the host named in the table and checked against `SHA256` before it
  is unpacked; a mismatch fails the build. The first task takes each hash from the upstream release and records the
  command in the script's header, as the data script records its digest command.
- The server runs with its release's own default algorithm lists. No configuration file and no build option in
  `tools/remote/images` changes a key exchange, host key, cipher or MAC list: the record of §3.6 is what a user of
  that release meets.
- Its port is published on `127.0.0.1` with no host port named, so Docker picks a free one. `openssh-8.9` is a
  server with published weaknesses; it listens on loopback for the life of one job.
- It has a memory limit of 128 MB and no named volume.
- Its health check connects over TCP to `127.0.0.1` inside the container and reads a line that starts with
  `SSH-2.0-`, with a `start_period` of at least the startup timeout (120 s) and a short interval.
- The daemon runs in the foreground as the container's main process and logs to standard error, so
  `docker compose logs` holds what a failed start needs.

Each container generates three host keys when it starts: Ed25519, ECDSA over nistp256 and RSA of 3,072 bits, so
row 5 can test each host key algorithm against each server. Each has one account, `darkraise`, reachable two ways:
by public key and by a constant throwaway password held in the compose file. The password protects nothing: the
server holds no data, lives for one job and listens on loopback only. The client key pair (Ed25519, OpenSSH format,
no passphrase) is generated by `up` on the host, and its public half is installed into each container.

Building three servers from source costs minutes, so the images are cached by content. The script hashes every file
under `tools/remote/images` and the compose file into one 12-digit tag, and the compose file names each image as
`darkraise-remote/<service>:${DARKRAISE_REMOTE_TAG}`. A changed input is a different tag, so a stale image can never
be taken for a current one.

### 3.2 The script

`tools/remote/servers.py`, Python like the repository's other CI tools. It reaches `docker`, `ssh` and `ssh-keygen`
through one function, which its unit tests replace; it calls nothing that exists only on POSIX, so those tests run
under Windows Python on the dev host as well as on the runner (decision 5, A8).

- `servers.py up [--project NAME] [--out FILE] [--timeout SECONDS] [--image-cache DIR] [SERVICE...]` starts the named
  services, or all of them. In order:
  1. it checks the rules of §3.1 and that `docker`, `ssh` and `ssh-keygen` are on `PATH`;
  2. when the host lacks an image of the tag, it loads `DIR/<tag>.tar` when `--image-cache` names a directory that
     holds it, and otherwise builds every image of the compose file with `docker compose build` under its own 900 s
     bound, then saves them all to `DIR/<tag>.tar`, whichever services were named;
  3. it generates the client key pair into the material directory, `FILE` with `.keys` appended;
  4. it runs `docker compose -p NAME -f tools/remote/compose.yml up -d --wait` under the timeout (default 120 s);
  5. it installs the client's public key in each container and reads each container's three public host keys
     through `docker compose exec`, the one channel that needs no trust decision, and writes them to a
     `known_hosts` file in the material directory;
  6. it reads each published port with `docker compose port`;
  7. it reads each server's identification line from the host and compares it with the labels (below);
  8. it proves each server with OpenSSH's own client, run with `-F none`, `BatchMode` and that `known_hosts` file
     under `StrictHostKeyChecking=yes`: once by public key and once by password (through `SSH_ASKPASS` with
     `SSH_ASKPASS_REQUIRE=force`, public key authentication off), each running the command `true`;
  9. it writes the servers file (§3.3) to `FILE` and prints its absolute path, the client's `ssh -V` line and one
     line per server with its startup time.
  The default `FILE` is `artifacts/remote-servers.json` under the repository root (git-ignored).
- An identification line matches its labels by one rule, which the probe of §3.4 uses too: its software version is
  `OpenSSH_` followed by the version without its `p<n>` suffix (`OpenSSH_10.6` for `10.6p2`), or `dropbear_`
  followed by the version.
- `up` is idempotent: on a running project it starts what is missing and reuses the key pair that is there.
- The default project name is `darkraise-remote-<run id>-<attempt>-<job>`, lower-cased, in a GitHub job, and
  elsewhere `darkraise-remote-` followed by the first 8 hex digits of the SHA-256 of the checkout's absolute path.
  A `--project` value that is not a valid compose project name exits 2.
- A failed build is reported as a build failure, with the last 40 lines of its output, and never as an unhealthy
  server. If a service is not healthy when the timeout ends, or any later step fails, `up` prints for each such
  service the last 40 lines of its log, the output of its last health probe and the container's state; for a failed
  proof it prints the client's own output. Then it removes the project's services, the servers file and the
  material directory, and exits 1.
- `servers.py down [--project NAME] [--out FILE]` runs `docker compose -p NAME -f tools/remote/compose.yml down -v`
  and deletes the servers file and the material directory. It exits 0 when the project does not exist, and exits 0
  with a note when `docker` is missing.
- `servers.py list` prints the services and their labels, without Docker.
- For `up`, a missing tool, a broken rule of §3.1 or an unknown service name exits 2 with one line saying which,
  before anything is built or started.

The script never passes a host port and holds no state besides the servers file, the material directory and the
image cache it was given.

### 3.3 The servers file and the two variables

The servers file is JSON: an array with one object per running server.

```json
[{ "id": "openssh-10.6", "software": "openssh", "version": "10.6p2", "host": "127.0.0.1", "port": 49180,
   "user": "darkraise", "password": "…", "keyFile": "/…/remote-servers.json.keys/client_ed25519",
   "hostKeys": ["ssh-ed25519 AAAA…", "ecdsa-sha2-nistp256 AAAA…", "ssh-rsa AAAA…"] }]
```

Tests learn about servers from two environment variables and nothing else, with the states the data module's
variables have:

- `DARKRAISE_REMOTE_SERVERS`: the path of a servers file. Unset or empty means no server is announced.
- `DARKRAISE_REMOTE_REQUIRE`: a comma-separated list of server ids that must be in the file. CI sets it to the ids
  it started, written out in the workflow, so a server missing from the file fails the run instead of shrinking it.

| State | What the `Category=RemoteServer` tests do |
|---|---|
| both variables unset or empty | both tests of §3.5 are reported skipped, with the reason "no remote server announced (DARKRAISE_REMOTE_SERVERS)" |
| the file lists servers | every behaviour test runs once per listed server it applies to |
| `DARKRAISE_REMOTE_SERVERS` is set and the file is missing, unreadable, not the JSON above, lists no server, lists an id twice, names an unknown software, a port outside 1 to 65535 or a key file that does not exist | the announcement test fails naming the path and what is wrong; nothing is skipped |
| `DARKRAISE_REMOTE_REQUIRE` names an id the file does not list, or is set while no file is announced | the announcement test fails naming each such id; nothing is skipped |

Skipping happens in the first state only. In the last two, the behaviour tests still run against every server the
file does list; when it lists none, the theory's single row fails and points at the announcement test.

### 3.4 The support project

`tests/Darkraise.Remote.Testing` (namespace `Darkraise.Remote.Testing`, `net10.0`, not packed), added to
`Darkraise Framework.slnx`. It has no `PackageReference` and references no test framework, sets `IsAotCompatible`
and treats warnings as errors, and references `Darkraise` for `RemoteEndpoint`. It holds:

| Type | What it is |
|---|---|
| `RemoteServer` | one entry of the servers file: `Id`, `Software`, `Version`, `Endpoint` (a `RemoteEndpoint`), `User`, `Password`, `KeyFile`, `HostKeys` |
| `RemoteServers`, `RemoteAnnouncement` | read the two variables and the file into the list of servers and the list of problems (§3.3); pure over their inputs, so tests pass text instead of an environment |
| `BehaviourTest` | a name, the software it applies to (all by default), and `Func<RemoteServer, CancellationToken, Task>` |
| `BehaviourSuite` | `All`: every behaviour test, each listed once by hand |
| `BehaviourRows`, `BehaviourRunner` | the rows of a run as a pure function of the announcement and the suite; running one test under a limit that is a parameter |
| `Check`, `BehaviourFailedException` | the assertions behaviour tests use, and what they throw |
| `ServerProbe` | reads a server's identification line (below) |

A behaviour test is a static method `Task Name(RemoteServer server, CancellationToken cancellation)` on a class in
`Darkraise.Remote.Testing.Behaviour`. The list is written by hand because the NativeAOT binary cannot discover
methods by reflection; a guard test in `tests/Darkraise.Tests/Remote`, where the reflection guards live, fails when
a method of that shape is missing from `BehaviourSuite.All`, is listed twice, or shares its name with another (A13).

**The skeleton.** Until row 5 the suite holds one test, `Server_sends_its_identification`: it calls
`ServerProbe.ReadIdentificationAsync(server)` and checks the line against the server's `Software` and `Version` by
the rule of §3.2. The probe connects, skips lines that do not start with `SSH-`, and returns the first that does.
It has a limit of 5 s that covers the whole exchange and is a parameter, reads at most 4,096 bytes and lines of at
most 255 bytes, and fails with `BehaviourFailedException` naming the server id and what it received when the peer
refuses, closes early, stays silent, sends a longer line, or identifies itself with a protocol version other than
`2.0`. A cancelled caller's token surfaces as `OperationCanceledException`. Its line parser takes bytes and is
tested with recorded and malformed lines; its socket cases run against a loopback listener the test opens, with a
short limit.

The probe is scaffolding with an end date: row 5 replaces it with tests that connect through the module's transport,
and deletes it.

**What later epics add here**, so it is not built now: a way to get connection options for a server (row 5), the
two scripted peers and the internals grant (row 5), a filter that runs one behaviour test (the epic that first has
many).

### 3.5 The host

`tests/Darkraise.Core.Tests/Remote/Behaviour/BehaviourSuiteTests.cs`, on `Darkraise.Testing`; the project gains a
reference to the support project.

- `Runs(string server, string test)`: one theory, marked `Category=RemoteServer`, with one row per pair of announced
  server and applicable behaviour test. It runs the test under a 60 s limit and rethrows its failure. With neither
  variable set its one row skips with the reason of §3.3; with a variable set and no usable server, its one row
  fails.
- `Announcement_is_usable`: marked `Category=RemoteServer`; fails listing every problem (§3.3, the last two
  states); skipped when neither variable is set.

Only this class may carry the trait, because CI compares the two hosts' counts for it; a test in the same project
reads the generated registry and fails when any other test carries it (A15). The other tests of this epic are
ordinary tests of `tests/Darkraise.Core.Tests/Remote/Behaviour` that need no server and run on both hosts on every
platform: the states of §3.3 over text inputs, the row source, the runner's limit, and the probe's parser and
socket cases.

`darkraise-core-tests` therefore still passes on a machine with no server and no Docker: the two tests skip.

### 3.6 The audit tools, the record and the client audit

`tools/remote/tools.json` pins two tools, each by version, download URL and SHA-256: `ssh-audit` 3.9.0 (pure Python,
no dependency) and Terrapin-Scanner 1.1.3 (one static binary). `tools/remote/audit.py` uses them:

- `audit.py tools --dir DIR` downloads each tool into `DIR`, verifies its hash before anything of it runs, and
  prints each tool's own version line. A download that fails or a hash that differs exits 1 naming the tool.
- `audit.py offers --servers FILE --tools DIR [--scanned OUT] [--write]` scans every server of a servers file with
  both tools and builds, per server id: the identification line; the key exchange, host key, cipher and MAC lists
  in the order the server sends them; and whether it offers strict key exchange. It writes that to `OUT` when
  given, and compares it with the committed record, `tools/remote/offers.json`: equal exits 0; any difference, a
  missing record included, exits 1 listing each server and list that differs. `--write` replaces the record
  instead of comparing.
- `audit.py client --tools DIR [--report OUT] -- COMMAND…` audits an SSH client. For each tool in turn it starts the
  tool's listener on a free loopback port (`ssh-audit -c`, `Terrapin-Scanner --listen`), runs `COMMAND` with
  `{port}` replaced by that port, and reads the tool's JSON. The client's own exit code is ignored: the tools read
  its first packets and no session follows. It exits 0 only when both verdicts are good, and writes both tools' raw
  output to `OUT` for the reviewer.

The two verdicts:

- **Terrapin**: good when the scanner reports the peer not vulnerable.
- **Never offered**: good when the client's identification is protocol `2.0` and none of its four lists holds a
  name of the never-implemented list of programme spec §4.4 that a list can show: the cipher or MAC `none`; a CBC
  cipher; an `arcfour` cipher; a 3DES cipher; `ssh-dss` and its certificate form; an MD5-based MAC; a GSSAPI key
  exchange. Compression and host-based authentication do not appear in these lists and stay with the negotiation
  tests of rows 5 and 7.

`ssh-audit`'s own pass or fail is not the verdict. Its released version marks algorithms the programme's `Modern`
profile holds on purpose (the NIST curves) and warns on every key exchange that is not post-quantum; the gate is the
module's policy applied to the lists the tool reports, and the tool's full report is kept beside it.

The rules are pure functions, unit-tested on recorded tool output: the stand-in's own, and copies altered to hold
each forbidden name, a vulnerable Terrapin report, and a protocol-1 identification. A listener no client reaches
within its timeout, a tool that exits before it listens and output that is not the expected JSON each fail naming
the tool, and are tested with a fake tool.

**The record's properties.** A tool test reads the committed `tools/remote/offers.json` and fails unless
(A10):

- `openssh-10.6` offers `mlkem768x25519-sha256` and strict key exchange;
- `openssh-8.9` offers no strict key exchange and no key exchange named for ML-KEM or sntrup761;
- `dropbear-2026.94` offers strict key exchange;
- every server shares with `Modern`, as programme spec §4.4 lists it, at least one key exchange, one host key
  algorithm and one usable cipher: an AEAD cipher, or a counter-mode cipher together with a MAC of `Modern`, where
  `chacha20-poly1305@openssh.com` counts only for a server that offers strict key exchange.

The last property is the first evidence that `Modern` can reach the whole matrix. If the first record breaks it for
a server, this epic changes neither the server nor `Modern`: the test stays red for that server, the finding goes
to the owner, and row 5's spec settles it.

**The stand-in.** Until row 5, `COMMAND` is OpenSSH's own client, `ssh -F none -p {port} -o BatchMode=yes
-o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null 127.0.0.1`, and both verdicts must be good (decision
12). Row 5 replaces the command with the module's client and adds the comparison with `Modern`.

### 3.7 CI

`portable-tests.yml` gains a boolean input `remote` (default false). `ci.yml` passes true for a push and for a
dispatch that runs the portable job; `publish.yml` does not pass it (decision 11). In the Linux job, when it is
true:

1. **Remote tools**, after the Build step, under `${{ !cancelled() && inputs.remote && steps.build.outcome ==
   'success' }}`: `python3 tools/remote/audit.py tools --dir "$RUNNER_TEMP/remote-tools"`.
2. **Remote image cache**: `actions/cache` on `$RUNNER_TEMP/remote-images`, keyed by the hash of
   `tools/remote/images/**` and `tools/remote/compose.yml`. A wrong key costs a rebuild and nothing else: the
   script decides by its own tag.
3. **Start remote servers**, under the same condition:
   `python3 tools/remote/servers.py up --out "$RUNNER_TEMP/remote-servers.json" --image-cache "$RUNNER_TEMP/remote-images"`.
4. **Remote offers**, under `${{ !cancelled() && steps.<start step id>.outcome == 'success' && steps.<tools step
   id>.outcome == 'success' }}`: `audit.py offers` with `--scanned`; the scanned file is uploaded as the artifact
   `remote-offers` whether or not the comparison passed.
5. **Remote client audit**, under `${{ !cancelled() && steps.<tools step id>.outcome == 'success' }}`: the stand-in
   command of §3.6; its report is uploaded as the artifact `remote-client-audit`.
6. The existing **Framework tests (JIT)**, **Framework tests (linux-x64)** and **Framework coverage** steps also
   pass `--not-trait Category=RemoteServer`, so their result does not depend on servers, and their
   `--minimum-expected-tests` rises by the server-less tests this epic adds.
7. **Remote tests (JIT)**, after the Framework runs agree step, under `${{ !cancelled() && steps.<start step
   id>.outcome == 'success' && steps.core-tests.outcome == 'success' }}`: `dotnet test --project` on the core tests
   with `--trait Category=RemoteServer`, `--minimum-expected-tests 4` (three servers and the announcement test), its
   own results directory and journal, and for this step `DARKRAISE_REMOTE_SERVERS` set to that file and
   `DARKRAISE_REMOTE_REQUIRE` set to the three ids. Suite `remote`.
8. **Remote tests (linux-x64)**: the published binary with the same options and variables, under the start step's
   and the publish step's success. Suite `remote-aot`.
9. **Remote runs agree**: `tools/ci-summary.py --same-counts remote=… remote-aot=…`.
10. **Stop remote servers**, under `${{ always() && inputs.remote }}`:
    `python3 tools/remote/servers.py down --out "$RUNNER_TEMP/remote-servers.json"`.
11. **Summary** adds the suites `remote` and `remote-aot`.

The two variables are set by steps 7 and 8, with equal values, and by no other step. A failed start is one red step
that names its cause; the offers step, the client audit and the server tests each stand on their own condition, so
one red step does not hide the others.

The macOS leg and the Windows job are unchanged: no server is announced there and the two tests skip (decision 6).
`tools/tests/test_workflows.py` gains the checks of A16.

### 3.8 `MLKem.IsSupported` per runner

Programme spec §4.5 has this row record `MLKem.IsSupported` for each CI runner, because row 4's cross-check of the
managed ML-KEM against the platform's runs only where it is true. One test of
`tests/Darkraise.Core.Tests/Remote`, `Platform_reports_what_the_kernels_depend_on`, writes one line to its output
on every host: `MLKem.IsSupported`, the operating system's description, the process architecture, and whether
dynamic code is supported. It asserts only that the line was written, so it passes on every platform and its line
reaches each job's uploaded test results.

`docs/dforge/notes/2026-12-09-remote-test-servers.md` holds the table, one row per runner label that `ci.yml` and
`portable-tests.yml` use, each value with the run it was read from. The push run gives `ubuntu-24.04` under the JIT
and NativeAOT. The spike already measured the hosted macOS runner (false) and this dev host (true, on an
Insider-channel Windows build); a row with no run of this epic says so and cites the spike's note. Whether one
dispatch of the Windows, macOS and NativeAOT legs is run at the end to fill the remaining rows is A19's question.

The same note holds, per server, the record of §3.6 in a readable table and which algorithms of `Modern` it shares
per kind: what row 5's spec reads to fix `Modern`'s order.

### 3.9 The gates

`docs/dforge/gates.md` gains a third prefix on its requirement line: `remote R<n>` are the programme spec's.

| Requirement | Proved by | Change |
|---|---|---|
| remote R1, R2, R3 | gate 2 (no new project); gate 5 (the core build at zero warnings with CS1591 an error in the folder, `CorePortabilityTests`, guard rules RG1 to RG7 of `src/Darkraise/Remote/README.md`) | Why of gates 2 and 5 |
| remote R4 | gate 5 (guard RG8: a fuzz target per parsing namespace), gate 4 (that target's clean hour), gate 7 (each cap checked before its allocation) | Why of gates 4 and 5; gate 7 amended |
| remote R5 | gate 5 (the client audit and the Terrapin scan of §3.6), gate 11 (what no guard reads) | Why of gate 5; gate 11 |
| remote R6 on linux-x64 | gate 5 (the `Category=RemoteServer` tests under the JIT and as the NativeAOT binary against the three servers, with matching counts, and the comparison with the committed record) | Why of gate 5 |
| remote R26 | this table: the client audit, the Terrapin scan and the fuzz floor are gates 5 and 4; the amendments are gates 7 and 8; the review is gate 11 | all of the above |

The Why lines gain these clauses, each after the existing text:

- Gate 2: `remote R1 puts the Remote module in core as well.`
- Gate 4: `remote R4 gives every namespace that parses peer or file bytes a fuzz target (guard RG8); the epic that
  adds the parser registers it as a fuzz. asset, which this gate then reads.`
- Gate 5: `for the Remote module the run also holds guard rules RG1 to RG8 of src/Darkraise/Remote/README.md
  (remote R1 to R4), the Category=RemoteServer tests under the JIT and as the NativeAOT binary against the same
  servers with matching counts and the servers' offers equal to the committed record (remote R6 on linux-x64), and
  the client audit and the Terrapin scan (remote R5, remote R26).`

Gate 7, "Untrusted-input contract", keeps its title, Command and Evidence:

- **Applies** gains `, and a parser of bytes from a peer or a file under src/Darkraise/Remote/`.
- **Green** gains, in its list of what is checked per kind of parser, `for a Remote parser: the identification
  line and the lines before it, packet, name-list and message lengths, channel, entry and request counts, key file
  size and line lengths, each against its RemoteLimits member`; in its cancellation clause, `packet, message, entry
  and line loops`; `for a Remote parser of peer bytes the line where the phase deadline or the keep-alive deadline
  ends the read`; and among the failure types, `or a RemoteException subclass (a Remote parser)`.
- **Why** gains `and remote R4's`.

Gate 8, "Documentation", keeps its title, Command, Evidence and Applies. **Green** gains `; for
src/Darkraise/Remote/ the README is src/Darkraise/Remote/README.md: each change that adds a public entry point an
application calls first (a connection, a client, an endpoint, a forward, a store) adds or extends a section`, and
**Why** gains `and remote R3`.

Gate 11, "Remote review", is new and follows gate 10:

- **Command:** `true`
- **Evidence:** `judgment`
- **Applies:** `changes under src/Darkraise/Remote/ or src/Darkraise.Win32UI/Remote/`
- **Green:** `the reviewer names, for each kernel of Darkraise.Remote.Cryptography the change touches, every line
  where a secret could reach a branch, a table index, a division or another variable-time instruction, or that
  there is none, the line that compares a tag or MAC with CryptographicOperations.FixedTimeEquals before the payload
  is touched, and the line that clears each key and intermediate secret; for each public member the change adds
  that carries a password, a passphrase or a private key, its type, which is not string; for each log call and
  exception message the change adds that carries text a peer supplied, the call that escapes it, and that no
  payload byte and no secret is logged at any level; for each path the change adds that can complete a key
  exchange, the line where the host key verifier is called before the keys are used; for each hash, MAC or cipher
  the change names by value or by mode (HashAlgorithmName, CipherMode), that it is not MD5, and not SHA-1 or CBC in
  anything a connection negotiates; and for each type the change adds under src/Darkraise.Win32UI/Remote/, the core
  namespace that declares the contract it implements, that it references no other Remote namespace, and its
  [Experimental("DRREMOTE001")] attribute; a clause with nothing to name in the change is satisfied by saying so`
- **Why:** `remote R5 and the constant-time rule of the programme spec's §4.5 are not machine-checked; guard RG6
  sees types and not an algorithm named by value or a cipher's mode; and the guards scan Darkraise.dll only, so the
  Windows half's rules (§4.2) are seen only by a reviewer.`

Gate 11 uses no `Tier` field (branch level, as gates 7 to 9). It applies to this epic, whose change edits
`src/Darkraise/Remote/README.md`: its verdict is six "nothing to name" clauses. Its fifth clause is the review
half of register row 25; whether that closes the row is A20's question.

`tools/tests/test_gates_manifest.py` gains the eleventh title, and a new acceptance file pins the clauses above.

### 3.10 Documentation, registers and delivery

`CLAUDE.md`: the commands of §3.2 and §3.6 under Build Commands; the CI section's sentences on the Remote steps;
the trait and the two variables under Testing & Build Gotchas; `Darkraise.Remote.Testing` under Tests & Samples;
one line on refreshing a server (the tarball's hash from the upstream release, the service id, the record written
again from a run's `remote-offers` artifact, one refresh per commit) and on refreshing a tool's pin.
`src/Darkraise/Remote/README.md` gains a "Testing" section: where each kind of test goes, the servers, the
variables and the gates. The programme spec gains dated notes where this spec refines it: R26 (where each part is
proved), §4.12 (the host and the trait) and §4.14 (what row 3 decided).

The programme register: row 3 names this spec; row 31 (deferred) is the servers on the Windows and macOS jobs,
picked up by row 5; row 32 (deferred) is whether `publish.yml` starts the servers, decided by row 5.

One plan in the workspace, on `feat/remote`. Nothing is started on the dev host (decision 5). The plan opens with
the tasks the riskiest assumption needs, in this order:

1. The base digest, the three tarball hashes, the Dockerfiles and the compose file.
2. `servers.py` and its unit tests; the tools' pins and `audit.py tools` and `offers`, with their unit tests.
3. Steps 1 to 4 and 10 of §3.7, and nothing else in the workflows.

The first push follows task 3. It passes when the Start remote servers step is green, which is the three builds,
the health checks, the identification lines and both proofs with OpenSSH's client, and the `remote-offers` artifact
is uploaded. The Remote offers step is red on that run, because no record is committed yet; the next task commits
the record from the artifact. A push that fails for a reason in the images is fixed and pushed again, as decision 5
consents to. The support project, its host, the client audit, the remaining CI steps, the gates and the
documentation follow.

Each task is verified on the dev host by what runs there: the Python tool tests under Windows Python, and a
filtered `tools/test.sh --project core` run. The branch is pushed once more at the end; its last commit passes the
push run on `ubuntu-24.04` with every Remote step green. Register row 27 stands: the full core suite and two gate
commands are red on this dev host for reasons outside this epic, so the gates' evidence is the push run.

### 3.11 Approaches considered

- **Declare only (the do-less option).** The gates as text and three servers proved by hand once; no suite, no
  tools in CI. It meets "declared" and leaves row 5 to invent the harness, pin the tools and find out what the
  servers offer while it is also writing a transport.
- **Distribution images pinned by digest.** No build step. The old server would carry whatever a distribution
  backported, so R6's "from before strict key exchange" could not be promised (decision 4).
- **The suite as xUnit tests with a second NativeAOT app**, as the data module has. Two hosts and a counts check
  between them, where `darkraise-core-tests` is already one test body on both.
- **Built from pinned source, hosted in `darkraise-core-tests`, tools run now (chosen).**

## Acceptance

A1. [test, neg, high] In `tools/remote` every external `FROM` is pinned by digest and is the same image for the three services; each source tarball is fetched over HTTPS from its upstream host and checked against the compose file's SHA-256 before it is unpacked; no service publishes a port on an address other than `127.0.0.1` or names a host port; every service has a 128 MB memory limit, the three labels and a health check that reads the identification line over TCP to `127.0.0.1` with a `start_period` of at least 120 s; none has a named volume; no file under `tools/remote/images` sets a key exchange, host key, cipher or MAC list; `servers.py up` exits 2 before building or starting anything when a rule is broken.
A2. [test, high] With `docker`, `ssh` and `ssh-keygen` replaced, `servers.py up --out F` loads or builds the images of the content tag, generates the client key pair, starts every service in the compose project of §3.2 with `up -d --wait`, installs the public key, reads the three host keys of each container, compares each identification line with its labels, proves each server by public key and by password with OpenSSH's client under `StrictHostKeyChecking=yes` and `-F none`, and writes F with one entry per running service holding its id, software, version, host `127.0.0.1`, published port, user, password, key file and host keys.
A3. [test, neg, high] A failed image build is reported as a build failure with the tail of its output; a service not healthy within the timeout, an identification line that does not match its labels, and a proof that fails by public key or by password each make `up` exit 1 after printing that service's log tail, last health probe and container state, or the client's output for a proof; in every such case the project's services, the servers file and the material directory are removed.
A4. [test, high] `servers.py down` runs `down -v` with the project name and the compose file, deletes the servers file and the material directory, and exits 0, also when the project does not exist or `docker` is missing; `servers.py list` prints the services and their labels with no `docker` on `PATH`.
A5. [test, neg, high] `servers.py up` exits 2 with one line, before anything is built or started, when `docker`, `ssh` or `ssh-keygen` is missing, when a service name is unknown, or when `--project` is not a valid compose project name; it never passes a host port; with no `--project` the name is `darkraise-remote-<run id>-<attempt>-<job>` lower-cased in a GitHub job and elsewhere `darkraise-remote-` followed by 8 hex digits derived from the checkout's path, which differ between two checkouts.
A6. [test, neg, high] The image tag is derived from every file under `tools/remote/images` and the compose file, so changing one byte of either changes it; with `--image-cache DIR`, `up` loads `DIR/<tag>.tar` when it is there and builds nothing, builds and saves it when it is not, and never loads a file saved under another tag.
A7. [test, high] On the push run the Start remote servers step is green: `openssh-10.6`, `openssh-8.9` and `dropbear-2026.94` are built from their pinned tarballs, each sends the identification line its labels name, and each accepts OpenSSH's client by public key and by password with its host key checked against the keys read from the container.
A8. [test, high] The tool tests this epic adds pass under Windows Python on the dev host and under the runner's Python on the push run.
A9. [test, neg, high] `audit.py tools` runs nothing of a tool whose download does not match its pinned SHA-256 and exits 1 naming it; `audit.py offers` exits 0 when the scanned lists, identification lines and strict-key-exchange flags equal the committed record, exits 1 naming each server and list that differs or a missing record, writes the scanned result to `--scanned` in both cases, and replaces the record only with `--write`.
A10. [test, neg, high] The committed `tools/remote/offers.json` holds an entry for every service of the compose file and for no other id; `openssh-10.6` offers `mlkem768x25519-sha256` and strict key exchange; `openssh-8.9` offers no strict key exchange and no key exchange named for ML-KEM or sntrup761; `dropbear-2026.94` offers strict key exchange; and every server shares with `Modern`, as programme spec §4.4 lists it, at least one key exchange, one host key algorithm and one usable cipher as §3.6 defines it.
A11. [test, high] On the push run the Remote offers step is green: what the three live servers offer equals the committed record, and the scanned file is uploaded as the artifact `remote-offers`.
A12. [test, neg, high] On recorded tool output, the never-offered rule reports each of: a cipher `none`, a MAC `none`, a CBC cipher, an `arcfour` cipher, a 3DES cipher, `ssh-dss`, an MD5-based MAC, a GSSAPI key exchange and a protocol-1 identification, and reports nothing for the stand-in's own recorded offer; the Terrapin verdict is bad for a report that says vulnerable; `audit.py client` exits 1 naming the tool when a listener is reached by no client within its timeout, when a tool exits before it listens, and when a tool's output is not the expected JSON; the client command's own exit code changes nothing.
A13. [test, neg, high] A behaviour test method that is not in `BehaviourSuite.All`, one listed twice, and two with the same name are each reported by the registration guard; `Darkraise.Remote.Testing` has no `PackageReference`, its assembly references no test framework assembly, and its project sets `IsAotCompatible` and `TreatWarningsAsErrors`.
A14. [test, neg, high] With neither variable set the two `Category=RemoteServer` tests are reported skipped with the reason naming `DARKRAISE_REMOTE_SERVERS`; with `DARKRAISE_REMOTE_SERVERS` naming a file that is missing, unreadable or malformed, lists no server, lists an id twice, or names an unknown software, a port outside 1 to 65535 or a key file that does not exist, or with `DARKRAISE_REMOTE_REQUIRE` naming an id the file does not list or set while no file is announced, the announcement test fails naming the path or the id and no test is skipped for that reason; the behaviour tests still run against each server the file lists, and with none listed the theory reports one failing row.
A15. [test, neg, high] Given a peer that refuses the connection, closes at once, sends nothing, sends a line longer than 255 bytes, sends more than 4,096 bytes without an identification, or identifies itself as protocol 1, the probe fails within its limit (5 s by default) with a `BehaviourFailedException` naming the server id and what was received, and throws `OperationCanceledException` when the caller's token is cancelled; lines before the identification are skipped; a behaviour test that does not finish within the limit of `Runs` (60 s, shortened in the test) fails its row naming the server and the test; and a test outside `BehaviourSuiteTests` that carries `Category=RemoteServer` is reported by the trait guard.
A16. [test, high] In the workflows `ci.yml` passes `remote: true` and `publish.yml` does not pass `remote`; the tools, cache and start steps follow the Build step under `${{ !cancelled() && inputs.remote && steps.build.outcome == 'success' }}`; the offers step, the client audit step and the two Remote tests steps run under the conditions of §3.7; the Remote tests steps filter `Category=RemoteServer` with `--minimum-expected-tests 4`, each with its own results directory, and are the only steps that set the two variables, with equal values; the ids in `DARKRAISE_REMOTE_REQUIRE` are exactly the services of `tools/remote/compose.yml`; the three framework steps pass `--not-trait Category=RemoteServer`; the Remote runs agree step compares the suites `remote` and `remote-aot`; the stop step runs under `${{ always() && inputs.remote }}`; and the Summary step lists both suites.
A17. [test, high] On the push run the Remote tests (JIT) and Remote tests (linux-x64) steps each run four tests against the three servers and pass, the Remote runs agree step is green, and the Remote client audit step is green with OpenSSH's client as the stand-in: both tools were reached and both verdicts are good.
A18. [test, high] `docs/dforge/gates.md` holds eleven gates in order, the eleventh "Remote review" with the Command, Evidence, Applies, Green and Why of §3.9; gates 7 and 8 hold the Remote clauses of §3.9 and every clause they held before; the Why of gates 2, 4 and 5 hold their Remote clauses; and the requirement line names the `remote R<n>` prefix.
A19. [demo, medium] `docs/dforge/notes/2026-12-09-remote-test-servers.md` holds one row per runner label of the two workflows with its `MLKem.IsSupported` value and the run it was read from, the test of §3.8 having written that line on each host it ran on, and per server the record and what it shares with `Modern`. Q: At the end of the epic, is one dispatch of `ci.yml` with `windows=true macos=true aot=true` wanted, so the hosted Windows, macOS and arm64 rows hold values read in this epic, or are the push run's value and the spike's values for macOS and this dev host enough for row 4?
A20. [demo, medium] Gate 11's fifth clause (an algorithm named by value or by mode is not MD5, and not SHA-1 or CBC in anything a connection negotiates) settles register row 25 as "kept to review", and the row is closed with that ruling. Q: Is the review clause enough for row 25, or do you also want a forbidden-member rule added to guard RG6 before the key file and transport epics use a hash?
A21. [demo, high] `CLAUDE.md` names the commands of `tools/remote/servers.py` and `tools/remote/audit.py`, the `Category=RemoteServer` trait, the two variables, `Darkraise.Remote.Testing`, the CI section's sentences on the Remote steps and the refresh lines; `src/Darkraise/Remote/README.md` has the "Testing" section; the programme spec carries the dated notes of §3.10; and the programme register names this spec in row 3 and holds rows 31 and 32.

## Riskiest assumption

That a job on the hosted `ubuntu-24.04` runner can build the three servers from their pinned upstream tarballs and
start them, and that what comes out is what R6 asks for: an OpenSSH 8.9p1 that builds today, really lacks strict
key exchange, and still accepts the runner's own client with default lists.

Evidence, none of it from a run of these images:

- the tarballs are published: `openssh-8.9p1.tar.gz` (23 Feb 2022) and `openssh-10.6p2.tar.gz` (5 Nov 2026) are in
  `https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/`, and Dropbear's download page names 2026.94 (23 July 2026)
  as its latest (`https://matt.ucc.asn.au/dropbear/dropbear.html`); all read 2026-12-09;
- strict key exchange entered OpenSSH in 9.6 (`https://www.openssh.org/txt/release-9.6`), the post-quantum default
  in 9.0 (`https://www.openssh.org/txt/release-9.0`), and Dropbear in 2024.84
  (`https://raw.githubusercontent.com/mkj/dropbear/master/CHANGES`); read 2026-12-09;
- the runner starts a loopback `sshd` and reaches it with its own client: the crypto spike did so on 2026-12-08,
  with `OpenSSH_9.6p1 Ubuntu-3ubuntu13.20` (`docs/dforge/notes/2026-12-08-remote-crypto-spike.md`, "Reference");
- the runner has Docker with the compose plugin: the push run's Start database servers step uses both today
  (`.github/workflows/portable-tests.yml`).

Not yet shown:

- that OpenSSH 8.9p1 configures and compiles on a current base image. The inference is that it builds against
  OpenSSL 3.0, as Ubuntu 22.04's package of that release does, and may refuse a newer OpenSSL, which is why the base
  is a Debian release with 3.0; no build has been tried;
- that OpenSSH 10.6p2 and Dropbear 2026.94 build on that same base;
- that the runner reaches both upstream hosts within a job, and how long the three builds take without a cache;
- that `SSH_ASKPASS_REQUIRE=force` drives password authentication against all three servers from a job with no
  terminal;
- what the two tools report, and in which JSON shape: the names of the fields this spec calls lists, flags and
  verdicts are read from the first run, and the Linux asset name and hash of Terrapin-Scanner 1.1.3 from its
  release page;
- whether Dropbear's defaults share a usable cipher with `Modern` (A10's last property).

unverified — tasks 1 to 3 of the plan verify it (§3.10): the images, the script and the tools, and steps 1 to 4
and 10 of §3.7, pushed before anything is built on them (decision 5, consented 2026-12-09). If 8.9p1 cannot be
built, or its record breaks what A10 says of `openssh-8.9`, the server becomes the newest upstream release older
than 9.0 that builds and passes it, and the spec's table is corrected in the same commit. A server that shares no
usable algorithm with `Modern` is not fixed that way: it is the finding of §3.6, which the owner rules on before
the epic closes.
