# Remote test servers Implementation Plan

**Built 2026-12-09** under dforge 5: all 12 tasks, final review clean at `babac2599`. It is not landed; what is left is
`docs/dforge/work/2026-12-22-0434-remote-land-foundation/plan.md`. Do not run this plan again.

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the Remote programme three real SSH servers started by one command in the Linux CI job, the shape of its behaviour suite with the first test, the pinned audit tools with the record of what each server offers, and the Remote gates.

**Architecture:** `tools/remote` holds a compose file, two Dockerfiles that build each server from a pinned upstream tarball, `servers.py` (start, prove, announce, stop) and `audit.py` (pinned tools, the servers' offers, the client audit). `tests/Darkraise.Remote.Testing` reads the announcement; behaviour tests are theories of `darkraise-core-tests` under `Category=RemoteServer`. `portable-tests.yml` runs all of it on `feat/remote*` refs only, and `docs/dforge/gates.md` gains the Remote clauses and gate 11.

**Tech Stack:** Python 3 (standard library only, `unittest`), Docker Compose (on the runner only), C# on .NET 10 with `Darkraise.Testing`, GitHub Actions, `gh`.

**Spec:** docs/dforge/specs/2026-12-09-remote-test-servers-design.md

**Execution:** inline — `claude --model opus --effort high` — Tasks 4 and 9 score 7: they edit the workflow every programme's push runs through

**Parallelism:** sequential — inline execution

**Task check:** `python -m unittest discover -s tools/tests -p "test_remote_*.py" && tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.'` — rule 4 does not fit and rules 1 to 3 do not apply (no gate has `Tier: task`, no `suites.tsv` row, no impact selection for these runners); the owner's rule (spec §3.10) verifies each task by the Python tool tests and a filtered core run

**Integration check:** `tools/test.sh --project core --timeout 3600`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted ubuntu-24.04, ubuntu-24.04-arm, Windows Git Bash, macOS — local: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2`; `dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2` — uncovered: macOS

**Early CI:** after task 4 — consented 2026-12-09

**Worktree setup:** none — the plan works in place in `D:/Repositories/Personal/darkraise-framework-remote` on `feat/remote`

**Plan review:** 2026-12-09 — dforge:judge-opus — executability 12 / coherence 14 / coverage 17 / assumptions 11 (round 1)

## Global Constraints

- Work only in `D:/Repositories/Personal/darkraise-framework-remote` on `feat/remote`. Never create another worktree; never edit `tests/Darkraise.Data.*` or `tools/data/`.
- Nothing is started on the dev host: no Docker Desktop, no WSL distribution, no container (owner, 2026-12-08 and 2026-12-09). Every server check is a push run on `ubuntu-24.04`.
- Pushes: only `ALLOW_PUSH=1 git push -u origin feat/remote`, only at the points Tasks 4 and 12 name, plus one per correction when a Remote step 1 to 4 or 10 fails (spec decisions 5 and 19). One `aot=true` dispatch in Task 12 (decision 17). `master` and tags are never pushed.
- No type is added under `src/Darkraise/Remote`. `src/Darkraise/Remote/README.md` is the only file under `src/` this plan edits.
- `python3` on the dev host is the Windows Store stub: run tool tests with `python`. The workflows use `python3`. Every tool test this plan adds passes on both (A8): no POSIX-only call, no `os.chmod`-dependent fake, no shell script on `PATH`; external commands are reached through one replaceable function.
- A red tool test stops the Linux job before Build. Every tool test is green at every push: a test lands in the commit that adds what it reads (spec §3.10).
- Downloads made while writing pins (tarballs, tools) go each into its own new empty directory under the session scratch directory, never into the repository; scripts are run from elsewhere.
- Every `dotnet` build or test runs through `tools/build.sh` or `tools/test.sh`, or with an explicit `timeout` and `-m:2`, followed by `dotnet build-server shutdown`.
- `docs/dforge` is git-ignored: stage its files with `git add -f`.
- Commit messages: `<type>(remote): <subject>`, subject at most 50 characters, imperative, no period, no attribution line. Commits are local except the pushes named above.
- C# formatting: `csharpier format <files>` (standalone CLI). Comments only where the why is not obvious.
- Server images run each release's default algorithm lists and connection limits; the one allowed setting is `PerSourcePenaltyExemptList`, and only when a push shows it is needed (spec §3.1).
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **C1 Compose.** `tools/remote/compose.yml`, JSON subset of YAML, read with `json.load`. Services `openssh-10.6`, `openssh-8.9`, `dropbear-2026.94`. Each: `image: darkraise-remote/<service>:${DARKRAISE_REMOTE_TAG}`; `build` with `context` `images/openssh` or `images/dropbear` and args `VERSION`, `SHA256`; labels `darkraise.software` (`openssh`|`dropbear`), `darkraise.version` (`10.6p2`, `8.9p1`, `2026.94`), `darkraise.port`; `ports: ["127.0.0.1::<port>"]`; `mem_limit: 128m`; a `healthcheck` whose test reads a line starting `SSH-2.0-` from `127.0.0.1:<port>`, `start_period` at least `120s`; an `environment` entry `DARKRAISE_PASSWORD` holding the constant throwaway password. Dockerfiles: `tools/remote/images/openssh/Dockerfile`, `tools/remote/images/dropbear/Dockerfile`; each external `FROM` is `debian:<tag>@sha256:<digest>`, the same in both; the fetch is `curl -fsSL --retry 3` of an `https://` URL on the upstream host, then `sha256sum -c` against `${SHA256}`, then `tar`. The account is `darkraise`; the entry point generates Ed25519, ECDSA nistp256 and RSA 3072 host keys, sets the password from `DARKRAISE_PASSWORD`, and runs the daemon in the foreground logging to standard error.
- **C2 `tools/remote/servers.py`.** `list`; `up [--project NAME] [--out FILE] [--timeout SECONDS] [--image-cache DIR] [SERVICE...]`; `down [--project NAME] [--out FILE]`. Exit 0 done, 1 a failed build, start, identification or proof (after cleanup), 2 a missing tool, a broken rule of C1, an unknown service or an invalid `--project` (before anything is built or started). Default `FILE`: `artifacts/remote-servers.json`. Importable functions: `load_compose()`, `check_compose(document, images_dir) -> list[str]`, `image_tag(root) -> str` (12 hex digits over every file under `tools/remote/images` and the compose file), `default_project(environ, root)`, `identification_matches(software, version, line) -> bool` (`OpenSSH_<version without p<n>>` or `dropbear_<version>` is the software version of the line), and the seam `run(command, seconds, **options)`, the only caller of `subprocess`, which tests replace.
- **C3 Servers file and material.** `FILE`: a JSON array of `{id, software, version, host: "127.0.0.1", port, user: "darkraise", password, keyFile, hostKeys: [three "<type> <base64>" strings]}`. Material directory `FILE.keys`: `client_ed25519`, `client_ed25519.pub`, `known_hosts` (entries under the service id), `askpass` (prints the password).
- **C4 Announcement.** `DARKRAISE_REMOTE_SERVERS` (path of a servers file), `DARKRAISE_REMOTE_REQUIRE` (comma-separated ids). Skip reason, exact: `no remote server announced (DARKRAISE_REMOTE_SERVERS)`. Trait `Category=RemoteServer`; collection `RemoteServers`; placeholder row `(none)`.
- **C5 Tools and record.** `tools/remote/tools.json`: an array of `{name: "ssh-audit"|"terrapin-scanner", version, url, sha256, file}`. `tools/remote/audit.py`: `tools --dir DIR`; `offers --servers FILE --tools DIR [--scanned OUT] [--write]`; `client --tools DIR [--report OUT] -- COMMAND…` (`{port}` replaced). Exit 0 good, 1 a failed download, hash, comparison, verdict or tool. `tools/remote/offers.json` and a scanned file: `{"<id>": {"identification": s, "kex": [..], "hostKeys": [..], "ciphers": [..], "macs": [..], "strictKex": bool}}`, lists in the server's order. Raw tool output beside `OUT`: `<OUT>.<id>.<tool>.txt`. Pure functions: `never_offered(identification, lists) -> list[str]` and `terrapin_good(report) -> bool`. Like `servers.py`, the seam `run` runs a tool to completion; a second seam `start(command) -> handle` starts a listener in the background, with `handle.alive() -> bool`, `handle.wait(seconds) -> (exit code, stdout, stderr)` (raising `TimeoutError` at the bound) and `handle.stop()`. Tests replace both. A tool entry of `tools.json` also carries `kind`: `binary` (run directly) or `archive` (unpacked into `DIR/<name>` and run with `python3` and the entry point its `entry` field names).
- **C6 Workflow names.** Input `remote` of `portable-tests.yml`; `ci.yml` passes `remote: ${{ startsWith(github.ref_name, 'feat/remote') }}`. Linux steps and ids: `Restore remote tools` (`remote-tools-cache`), `Remote tools` (`remote-tools`), `Save remote tools`, `Restore remote images` (`remote-images-cache`), `Start remote servers` (`remote-servers`), `Save remote images`, `Remote offers`, `Upload remote offers` (artifact `remote-offers`), `Remote client audit`, `Upload remote client audit` (artifact `remote-client-audit`), `Remote tests (JIT)`, `Remote tests (linux-x64)`, `Remote runs agree`, `Stop remote servers`. Paths: `$RUNNER_TEMP/remote-tools`, `$RUNNER_TEMP/remote-images`, `$RUNNER_TEMP/remote-servers.json`, `$RUNNER_TEMP/remote-offers.json`. Suites `remote` (`test-results/remote`) and `remote-aot` (`test-results/remote-aot`).
- **C7 C# names.** Project `tests/Darkraise.Remote.Testing/Darkraise.Remote.Testing.csproj`, namespace `Darkraise.Remote.Testing`: `RemoteServer` (`Id`, `Software`, `Version`, `Endpoint`, `User`, `Password`, `KeyFile`, `HostKeys`), `RemoteAnnouncement` (`Servers`, `Problems`, `Announced`), `RemoteServers.Read(string? serversVariable, string? requireVariable, Func<string, string?> readFile, Func<string, bool> fileExists)` and `RemoteServers.FromEnvironment()`, `ServerProbe.ReadIdentificationAsync(RemoteServer server, TimeSpan? limit = null, CancellationToken cancellationToken = default)`, `ServerProbe.ParseLine(ReadOnlySpan<byte>)`, `ServerProbe.Matches(RemoteServer, string line)`, `ServerProbeException`. In `tests/Darkraise.Core.Tests`: namespace `Darkraise.Tests.Remote.Behaviour` (`AnnouncedServers.Ids`, `AnnouncedServers.Rows(RemoteAnnouncement)`, `AnnouncedServers.Get(string id)`, `ServerBehaviourTests`, `AnnouncementTests`) and `Darkraise.Tests.Remote.Servers` (server-less tests).
- **C8 Platform line.** `platform: MLKem.IsSupported=<true|false>; os=<RuntimeInformation.OSDescription>; arch=<ProcessArchitecture>; dynamicCode=<true|false>`, written by `Darkraise.Tests.Remote.PlatformTests.Platform_reports_what_the_kernels_depend_on`.
- **C9 Counts.** `K`: the number of tests Tasks 6 and 7 add to `darkraise-core-tests` that do not carry `Category=RemoteServer`, which are the listed tests whose id starts with `Darkraise.Tests.Remote.Servers.` plus the platform test of C8. Task 9 counts it and writes `4152 + K` into the five steps of spec §3.7 step 6.
- **C10 Note.** `docs/dforge/notes/2026-12-09-remote-test-servers.md`: the runner table of spec §3.8, the uncached build time, and per server the record and what it shares with `Modern`.

## Assumptions (evidence)

- `ci.yml` and `publish.yml` are the only callers of `portable-tests.yml`; `ci.yml` lines 715 to 721, `publish.yml` line 36 (read 2026-12-09).
- The Tool tests step runs before Build and the Test step has no `if`; `portable-tests.yml` lines 71 to 101 (read 2026-12-09).
- Five steps pass `--minimum-expected-tests 4152` and four of them `--journal`; `portable-tests.yml` lines 152, 170, 186, 379 and `ci.yml` line 649 (read 2026-12-09).
- `test_gates_manifest.py` line 82 excludes only the `data ` prefix (read 2026-12-09).
- A registry guard needs no reflection: `tests/Darkraise.Core.Tests/Portability/TimingTraitTests.cs` reads `DarkraiseTestRegistry.Build()` (spec review ruling, 2026-12-09).
- OpenSSH 8.9 offers sntrup761 after the ECDH methods, and batch mode disables password authentication; `https://www.openssh.org/txt/release-8.9` and `sshconnect2.c` of 9.6p1 (read 2026-12-09).
- The three servers build from their tarballs on one Debian base with OpenSSL 3.0, start, and accept the runner's client by key and by password: unverified — Task 4 verifies it (the first push).
- The tools' JSON field names and the Terrapin-Scanner Linux asset: unverified — Task 3 reads them from the pinned tools' source and release page, and Task 4's push confirms them.
- ssh-audit 3.9.0 is released as a source archive that runs from its unpacked tree through `ssh-audit.py` with no dependency: unverified — Task 3 Step 3.1 verifies it by reading the archive.
- A `[Collection]` name reaches a case's `Resources`, and `Group` is the class's full name: `src/Darkraise.Testing/Running/TestClassCases.cs` lines 10 and 67-68, `src/Darkraise.Testing.Generators/Emit/ClassEmitter.cs` lines 41-43 (plan review, 2026-12-09).
- Plan review round 1 scored executability 12 and assumptions 11 (borderline): its seven Important findings are fixed in the text, no second round ran (no Critical finding, no score of 8 or below), and its 17 Minor findings are advisory, left in `.dforge/sdd/2026-12-09-remote-test-servers/plan-review-round-1-report.md` for the session to read before each task.
- Every server shares a usable algorithm of each kind with `Modern`: unverified — Task 5 verifies it on the first record.
- The Early CI line names task 4, not task 1: the spec's decision 5 consents to the first push after the task that adds the servers and their CI steps, which Rule S splits into Tasks 1 to 4.
- The Integration check is red on this dev host for reasons outside this epic (register row 27); the gates' evidence is the push run (spec §3.10).

## Task index

1. Server images, the compose file and its rules
2. servers.py up and down
3. The pinned audit tools and the offers scan
4. The first CI steps and the first push
5. The committed record and its properties
6. The support project and the server-less tests
7. The behaviour suite's shape and the platform line
8. The client audit and its two verdicts
9. The remaining CI steps
10. The Remote gates
11. Documentation and registers
12. The final push, the dispatch and the note

---

### Task 1: Server images, the compose file and its rules

**Files:**
- Create: `tools/remote/compose.yml`
- Create: `tools/remote/images/openssh/Dockerfile`
- Create: `tools/remote/images/openssh/entrypoint.sh`
- Create: `tools/remote/images/dropbear/Dockerfile`
- Create: `tools/remote/images/dropbear/entrypoint.sh`
- Create: `tools/remote/servers.py`
- Test: `tools/tests/test_remote_servers.py`

**Interfaces:**
- Consumes: nothing.
- Produces: C1; of C2 `list`, `load_compose`, `check_compose`, `image_tag`.

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_remote_servers.py::ComposeRulesTests.test_committed_files_break_no_rule` (unit): given `check_compose(load_compose(), <tools/remote/images>)`, asserts it returns `[]`, and that the three service ids and their labels are exactly those of C1; fails today because `tools/remote/servers.py` does not exist.
- `…::ComposeRulesTests.test_each_broken_rule_is_named` (unit): for each altered copy in a temporary directory (a `FROM` with no `@sha256:`; two different base digests; an `http://` tarball URL; a Dockerfile whose `tar` precedes `sha256sum -c`; a fetch without `--retry 3`; a port `0.0.0.0::22`; a port naming a host port `127.0.0.1:2222:22`; `mem_limit` absent or not `128m`; a missing label; a health check without `SSH-2.0-` or `127.0.0.1`; `start_period: 60s`; a named volume; a file under the images directory holding `KexAlgorithms`, `Ciphers`, `MACs`, `HostKeyAlgorithms` or `MaxStartups`), asserts `check_compose` returns one problem that names the service or file and the rule; fails today for the same reason.
- `…::ImageTagTests.test_one_changed_byte_changes_the_tag` (unit): given a copied tree, asserts `image_tag` is 12 lower-case hex digits, equal for equal trees, and different after one byte changes in a Dockerfile and after one byte changes in the compose file.
- `…::ListTests.test_list_prints_the_services_without_docker` (unit): given `main(["list"])` with the seam `run` replaced by one that raises, asserts exit 0 and one line per service `<id> <software> <version> <port>`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest tools.tests.test_remote_servers -v` (from the repository root; if the package form is not importable, `python -m unittest discover -s tools/tests -p "test_remote_servers.py" -v`)
Expected: errors importing `tools/remote/servers.py`.

- [ ] **Step 3: Implement**

1. Resolve the pins, each in its own scratch directory, and record the commands in the header comment of `servers.py`: the base image digest of a Debian release whose OpenSSL is 3.0 (`debian:bookworm-slim`), read from the registry's manifest endpoint with `curl` (no Docker is started); the SHA-256 of `openssh-10.6p2.tar.gz` and `openssh-8.9p1.tar.gz` from `https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/` and of `dropbear-2026.94.tar.bz2` from `https://matt.ucc.asn.au/dropbear/releases/`, each downloaded once, hashed with `sha256sum`, and compared with the hash the upstream release publishes.
2. Write the two Dockerfiles as C1 says: a build stage that installs the compiler and libraries from the base image's package source, fetches, checks and unpacks the tarball, configures with the release's defaults (OpenSSH against the base's OpenSSL, with privilege separation's `sshd` user and directory created; Dropbear's default `localoptions`) and installs into a prefix; a runtime stage on the same base that copies the prefix and the entry point. The entry point creates the `darkraise` account's password from `DARKRAISE_PASSWORD`, generates the three host keys, and executes the daemon in the foreground logging to standard error (`sshd -D -e`; `dropbear -F -E`) with no configuration that changes an algorithm list or a connection limit. Dropbear takes its Ed25519, ECDSA and RSA keys from `dropbearkey`.
3. Write `compose.yml` as C1 says, with the health check reading the identification line from inside the container.
4. In `servers.py`: `load_compose`, `check_compose` (every rule of spec §3.1 and A1, each problem one string naming the service or file and the rule), `image_tag`, `list`, and the seam `run`. `up` and `down` are Task 2's.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2. Expected: OK, 4 tests.

- [ ] **Step 5: Commit**

`git add tools/remote tools/tests/test_remote_servers.py && git commit -m "feat(remote): add the test server images"`

### Task 2: servers.py up and down

**Files:**
- Modify: `tools/remote/servers.py`
- Test: `tools/tests/test_remote_servers.py`

**Interfaces:**
- Consumes: C1, and of C2 what Task 1 produced.
- Produces: the rest of C2; C3.

**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

All tests replace the seam `run` with a recorder that answers by command prefix (`docker image inspect`, `docker load`, `docker compose … build|up|exec|port|logs|ps|down`, `docker save`, `docker inspect`, `ssh-keygen`, `ssh`) and replace the identification read with a function returning a given line. Every recorded `docker compose` call must carry `DARKRAISE_REMOTE_TAG=<image_tag(root)>` in its environment: `test_up_starts_proves_and_announces`, `test_image_cache` and `test_down_removes_everything` each assert it for every compose call they record.

- `…::UpTests.test_up_starts_proves_and_announces` (unit): given a healthy fake, `main(["up", "--out", F])` exits 0; asserts, in order, an image lookup for the content tag, `docker compose -p <project> -f tools/remote/compose.yml up -d --wait`, one `ssh-keygen -t ed25519` writing `F.keys/client_ed25519`, the public key installed and three host keys read per service through `compose exec`, `F.keys/known_hosts` holding three lines per service id, one `compose port` per service, and per service exactly two `ssh` runs with `-F none`, `-o HostKeyAlias=<id>`, `-o StrictHostKeyChecking=yes`, `-o UserKnownHostsFile=<F.keys/known_hosts>`, standard input the null device and the command `true`: one with `-o BatchMode=yes -o PreferredAuthentications=publickey -o IdentitiesOnly=yes -i <key>`, one with `-o BatchMode=no -o PreferredAuthentications=password -o PubkeyAuthentication=no -o NumberOfPasswordPrompts=1` and the environment `SSH_ASKPASS=<F.keys/askpass>`, `SSH_ASKPASS_REQUIRE=force`; F is the C3 array with one entry per service and the fake's ports; no recorded command holds a host port; fails today because `up` is not defined.
- `…::UpTests.test_failures_clean_up_and_exit_1` (unit): four cases — `compose build` exits 1 (output holds "build failure" and the last 40 lines of the build output, and no health text); `up --wait` times out (output holds that service's log tail, last health probe and state); an identification line `SSH-2.0-OpenSSH_9.9` for `openssh-8.9`; a password proof that exits 255 (output holds the client's output). Each asserts exit 1, `compose down -v` recorded, and neither F nor `F.keys` exists.
- `…::UpTests.test_refusals_exit_2_before_docker` (unit): `docker`, `ssh` or `ssh-keygen` missing from `PATH` (the lookup function replaced); an unknown service name; `--project Bad_Name!`; a compose file with a broken rule — each exits 2 with one line and records no `docker` command.
- `…::UpTests.test_image_cache` (unit): with `--image-cache D` and `D/<tag>.tar` present, asserts `docker load` ran and no build; absent, a build then `docker save -o D/<tag>.tar` of all three images; a load that exits 1, or after which an image is still missing, falls back to the build and overwrites the tar; a tar of another tag is never loaded; without `--image-cache` neither load nor save runs.
- `…::DownTests.test_down_removes_everything` (unit): `main(["down", "--out", F])` records `docker compose -p <project> -f tools/remote/compose.yml down -v`, deletes F and `F.keys`, exits 0; exits 0 when the project does not exist; exits 0 with a note when `docker` is missing.
- `…::ProjectNameTests.test_default_project_names` (unit): `default_project` with `GITHUB_RUN_ID=7`, `GITHUB_RUN_ATTEMPT=2`, `GITHUB_JOB=Linux` returns `darkraise-remote-7-2-linux`; without them `darkraise-remote-` plus 8 hex digits that differ for two root paths.
- `…::IdentificationTests.test_identification_matches_its_labels` (unit): `identification_matches` is true for (`openssh`, `10.6p2`, `SSH-2.0-OpenSSH_10.6`), (`openssh`, `8.9p1`, `SSH-2.0-OpenSSH_8.9`), (`dropbear`, `2026.94`, `SSH-2.0-dropbear_2026.94`) and false for (`openssh`, `8.9p1`, `SSH-1.99-OpenSSH_8.9`), (`openssh`, `8.9p1`, `SSH-2.0-OpenSSH_9.9`) and (`dropbear`, `2026.94`, `SSH-2.0-OpenSSH_10.6`).

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_remote_servers.py" -v` — Expected: the new tests fail (`up`, `down`, `default_project`, `identification_matches` missing).

- [ ] **Step 3: Implement**

1. `up`: the nine ordered steps of spec §3.2 exactly, with the build under its own 900 s bound and `up -d --wait` under `--timeout` (default 120). The identification read from the host is a plain socket read in a function tests replace. The `askpass` helper is a file in the material directory that prints the password; write it so the runner executes it (a `#!/bin/sh` script, mode set where the platform supports it) without the tests depending on that mode.
2. Failure handling as spec §3.2: a build failure reported as such; for an unhealthy service or a failed later step, the log tail (40 lines), last health probe and state of each such service, or the client's output for a proof; then `compose down -v`, delete F and the material directory, exit 1.
3. `down`, `default_project`, project-name validation (compose's rule: lower-case letters, digits, `-`, `_`, starting with a letter or digit), `identification_matches`.
4. At the end `up` prints F's absolute path, the client's `ssh -V` line and one line per server with its startup time. The script never passes a host port.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2. Expected: OK.

- [ ] **Step 5: Commit**

`git add tools/remote/servers.py tools/tests/test_remote_servers.py && git commit -m "feat(remote): start and stop the test servers"`

### Task 3: The pinned audit tools and the offers scan

**Files:**
- Create: `tools/remote/tools.json`
- Create: `tools/remote/audit.py`
- Create: `tools/tests/fixtures/remote/` (recorded tool output, written from the tools' source formats)
- Test: `tools/tests/test_remote_audit.py`

**Interfaces:**
- Consumes: C3.
- Produces: of C5 `tools.json`, `audit.py tools`, `audit.py offers`, the scanned-file format.

**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_remote_audit.py::ToolsTests.test_a_wrong_hash_runs_nothing` (unit): given a replaced download function returning bytes whose SHA-256 differs from the pin, `main(["tools", "--dir", D])` exits 1 naming the tool and the seam `run` recorded nothing; fails today because `audit.py` does not exist.
- `…::ToolsTests.test_a_present_tool_is_not_downloaded` (unit): with a file of the pinned hash already in D, the download function is not called for it, and each tool's version command is run once.
- `…::ToolsTests.test_a_failing_download_is_tried_three_times` (unit): a download function that raises is called exactly 3 times, then exit 1 naming the tool.
- `…::OffersTests.test_offers_compare_with_the_record` (unit): given recorded output of both tools for two servers, `offers --servers F --tools D --scanned OUT` with an equal record exits 0; with one cipher removed from the record exits 1 and prints the server id and `ciphers`; with no record exits 1 saying the record is missing; OUT is written in all three cases in the C5 format with lists in the recorded order, and `OUT.<id>.<tool>.txt` holds each raw output; the record file is unchanged unless `--write`, which replaces it with OUT's content.
- `…::OffersTests.test_unparsable_output_keeps_the_raw_file` (unit): a tool output that is not JSON exits 1 naming the tool and server, and `OUT.<id>.<tool>.txt` still holds it.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_remote_audit.py" -v` — Expected: import error.

- [ ] **Step 3: Implement**

1. Pins: `ssh-audit` 3.9.0 and Terrapin-Scanner 1.1.3. Read ssh-audit's release asset first (a source archive of a package, not one file): pin the archive as `kind: archive` with `entry` the script that runs it from the unpacked tree (the archive's `ssh-audit.py`), and Terrapin-Scanner's Linux amd64 binary as `kind: binary`. Download each release asset once into its own scratch directory, hash it, and write `tools.json` (C5) with the URL and hash; record the commands in `audit.py`'s header. For Terrapin-Scanner take the Linux amd64 asset name from its release page.
2. Read the JSON field names from the pinned tools' own source (ssh-audit's JSON output for `kex`, `key`, `enc`, `mac` and the banner; Terrapin-Scanner's JSON report for strict key exchange support and vulnerability) and write the fixtures from them. These names are confirmed by Task 4's push.
3. `audit.py`: `tools` (keep a file whose hash matches, download the others with three tries, verify every hash before any run, print each version line), `offers` (scan every server of a servers file with both tools through the seam `run`, write raw output, build and write the scanned file, compare or `--write`).

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2. Expected: OK, 5 tests.

- [ ] **Step 5: Commit**

`git add tools/remote/tools.json tools/remote/audit.py tools/tests/test_remote_audit.py tools/tests/fixtures/remote && git commit -m "feat(remote): pin the audit tools and scan offers"`

### Task 4: The first CI steps and the first push

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: C2, C5 (`tools`, `offers`).
- Produces: of C6 the input, the two cache pairs, `Remote tools`, `Start remote servers`, `Remote offers`, `Upload remote offers`, `Stop remote servers`; the first run's `remote-offers` artifact.

**Depends on:** Task 1, Task 2, Task 3
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::RemoteServersTests.test_remote_runs_only_on_remote_refs` (unit): asserts `portable-tests.yml` declares the boolean input `remote` defaulting to false, the `portable` job of `ci.yml` holds `      remote: ${{ startsWith(github.ref_name, 'feat/remote') }}`, and `publish.yml` holds no `remote:` input; fails today because the input does not exist.
- `…::RemoteServersTests.test_first_remote_steps` (unit): in the Linux job, `Remote tools`, `Start remote servers` follow `Build` and precede `Test`, each under `if: ${{ !cancelled() && inputs.remote && steps.build.outcome == 'success' }}`; their scripts are `python3 tools/remote/audit.py tools --dir "$RUNNER_TEMP/remote-tools"` and `python3 tools/remote/servers.py up --out "$RUNNER_TEMP/remote-servers.json" --image-cache "$RUNNER_TEMP/remote-images"`; each is preceded by an `actions/cache/restore@v4` step and followed by an `actions/cache/save@v4` step under that step's success and `steps.<restore id>.outputs.cache-hit != 'true'`, keyed by `hashFiles('tools/remote/tools.json')` and `hashFiles('tools/remote/images/**', 'tools/remote/compose.yml')`; `Remote offers` runs under `if: ${{ !cancelled() && steps.remote-servers.outcome == 'success' && steps.remote-tools.outcome == 'success' }}` with `--scanned "$RUNNER_TEMP/remote-offers.json"`; `Upload remote offers` uploads `remote-offers` under `!cancelled()` and the start step's success whatever the comparison's result; `Stop remote servers` runs under `if: ${{ always() && inputs.remote }}` with `servers.py down --out "$RUNNER_TEMP/remote-servers.json"`.
- `…::RemoteServersTests.test_the_core_suite_runs_after_a_red_remote_step` (unit): the Linux job's `Test` step holds `if: ${{ !cancelled() && steps.build.outcome == 'success' }}`.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_workflows.py" -v` — Expected: the three new tests fail; every existing test passes.

- [ ] **Step 3: Implement**

1. Add the input, the `ci.yml` line and the steps exactly as C6 and the tests name them; add the `if` to `Test`. Change nothing else in the workflows. The upload steps use `actions/upload-artifact@v4` with `retention-days: 7` and include the raw files beside the scanned file.
2. Run the whole tool suite: `python -m unittest discover -s tools/tests` — every test passes (a red tool test would stop the pushed job before Build).
3. Commit (Step 5), then push: `ALLOW_PUSH=1 git push -u origin feat/remote`. Wait for the run as a background task with `tools/ci-wait.sh --event push <sha>` and the Monitor tool; read the step conclusions with `gh run view <run id> --json jobs`.
4. The push passes when `Start remote servers` succeeded and the artifact `remote-offers` is uploaded. `Remote offers` is red on this run by design (no record yet), so the job is red. Record the run id, whether the image cache missed, and the start step's duration in the ledger for Task 5.
5. When a Remote step 1 to 4 or 10 fails: read its log (`gh run view <run id> --log-failed`), fix the cause in `tools/remote` or the workflow with its test, commit, push again (decisions 5 and 19). The allowed image changes are those of spec §3.1 and its Riskiest assumption: a second digest-pinned base for a server that does not build on the first (correct A1's test and the spec in the same commit); a release older than 9.0 in place of 8.9p1 when it does not build or shows strict key exchange; `PerSourcePenaltyExemptList` when OpenSSH 10.6 refuses the runner. A wrong tool field name is fixed from the raw files in the artifact.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2, and `python -m unittest discover -s tools/tests`. Expected: OK. Push run: `Start remote servers` success, artifact present.

- [ ] **Step 5: Commit**

`git add .github/workflows tools/tests/test_workflows.py && git commit -m "ci(remote): start the test servers on Remote refs"`

### Task 5: The committed record and its properties

**Files:**
- Create: `tools/remote/offers.json`
- Create: `docs/dforge/notes/2026-12-09-remote-test-servers.md`
- Test: `tools/tests/test_remote_offers_record.py`

**Interfaces:**
- Consumes: the `remote-offers` artifact of Task 4's last run; C5's record format.
- Produces: `tools/remote/offers.json`; the note of C10 with its server tables and build time.

**Depends on:** Task 4
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_remote_offers_record.py::RecordTests.test_the_record_names_exactly_the_services` (unit): the keys of `tools/remote/offers.json` equal the service ids of `tools/remote/compose.yml`; fails today because the record does not exist.
- `…::RecordTests.test_what_each_server_offers` (unit): `openssh-10.6` has `mlkem768x25519-sha256` in `kex` and `strictKex` true; `openssh-8.9` has `strictKex` false, no `kex` name containing `mlkem`, and a first `kex` name containing neither `mlkem` nor `sntrup`; `dropbear-2026.94` has `strictKex` true.
- `…::RecordTests.test_every_server_shares_modern` (unit): with `Modern`'s key exchange, host key, cipher and MAC names copied into the test from programme spec §4.4 (a comment names the section), every server shares at least one key exchange, one host key algorithm and one usable cipher: an AEAD cipher of `Modern`, or a counter-mode cipher of `Modern` together with a MAC of `Modern`, where `chacha20-poly1305@openssh.com` counts only when `strictKex` is true.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_remote_offers_record.py" -v` — Expected: failures naming the missing record.

- [ ] **Step 3: Implement**

1. Download the artifact into a new scratch directory (`gh run download <run id> -n remote-offers -D <dir>`) and copy its scanned file to `tools/remote/offers.json` unchanged.
2. If a property fails: strict key exchange on `openssh-8.9` replaces the server as Task 4 Step 3.5 says (and pushes again); another line of A10 is corrected in the test and the spec, and listed for the final report; a server that shares no usable algorithm with `Modern` is the owner's finding: add it with `scripts/auto-run decision add`, keep the test as written, mark that one case `@unittest.expectedFailure` naming the pending decision so the tool suite stays green, and say so in the note.
3. Write the note (C10): the run id and whether it missed the cache, the uncached build time against the 90-minute limit, and per server a table of its identification, four lists and strict key exchange, with the names it shares with `Modern` per kind.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2 and `python -m unittest discover -s tools/tests`. Expected: OK.

- [ ] **Step 5: Commit**

`git add tools/remote/offers.json tools/tests/test_remote_offers_record.py && git add -f docs/dforge/notes/2026-12-09-remote-test-servers.md && git commit -m "feat(remote): record what the test servers offer"`

### Task 6: The support project and the server-less tests

**Files:**
- Create: `tests/Darkraise.Remote.Testing/Darkraise.Remote.Testing.csproj`
- Create: `tests/Darkraise.Remote.Testing/RemoteServer.cs`
- Create: `tests/Darkraise.Remote.Testing/RemoteServers.cs`
- Create: `tests/Darkraise.Remote.Testing/RemoteAnnouncement.cs`
- Create: `tests/Darkraise.Remote.Testing/ServerProbe.cs`
- Create: `tests/Darkraise.Remote.Testing/ServerProbeException.cs`
- Modify: `Darkraise Framework.slnx`
- Modify: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`
- Test: `tests/Darkraise.Core.Tests/Remote/Servers/RemoteServersTests.cs`
- Test: `tests/Darkraise.Core.Tests/Remote/Servers/ServerProbeTests.cs`
- Test: `tools/tests/test_remote_support_project.py`

**Interfaces:**
- Consumes: C3, C4.
- Produces: of C7 the support project's types.

**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Core.Tests/Remote/Servers/RemoteServersTests.cs::Nothing_announced_is_not_a_problem` (unit): `RemoteServers.Read(null, null, …)` and `Read("", "", …)` give `Announced` false, no server and no problem; fails today because the type does not exist.
- `…::A_good_file_lists_its_servers` (unit): a two-server file in the C3 format gives two `RemoteServer` values with every field, `Endpoint` holding `127.0.0.1` and the port, three host keys each, and no problem.
- `…::Each_broken_announcement_is_a_problem` (theory, one row each): a missing file; a file that cannot be read; text that is not JSON; `[]`; an id listed twice; `"software": "putty"`; port 0 and port 65536; a `keyFile` that does not exist; a missing field; `DARKRAISE_REMOTE_REQUIRE` naming an id the file lacks; `DARKRAISE_REMOTE_REQUIRE` set with no file announced. Each asserts one problem whose text holds the path or the id and what is wrong, and that `Servers` holds each readable entry once and no unreadable one.
- `tests/Darkraise.Core.Tests/Remote/Servers/ServerProbeTests.cs::ParseLine_reads_an_identification` (theory): `SSH-2.0-OpenSSH_8.9\r\n` parses to protocol `2.0` and software `OpenSSH_8.9`; a line with comments after a space keeps the software version; `SSH-1.99-x`, `SSH-1.5-x`, a line with no `SSH-`, an empty span and 256 bytes are each rejected with a reason.
- `…::Matches_follows_the_labels` (theory): true for (`openssh`, `10.6p2`, `SSH-2.0-OpenSSH_10.6`), (`openssh`, `8.9p1`, `SSH-2.0-OpenSSH_8.9`), (`dropbear`, `2026.94`, `SSH-2.0-dropbear_2026.94`); false for (`openssh`, `8.9p1`, `SSH-1.99-OpenSSH_8.9`), (`openssh`, `8.9p1`, `SSH-2.0-OpenSSH_9.9`), (`dropbear`, `2026.94`, `SSH-2.0-OpenSSH_10.6`).
- `…::Probe_fails_within_its_limit` (theory, against a loopback `TcpListener` the test opens, limit 500 ms): a closed port; a peer that accepts and closes; a peer that sends nothing; a peer that sends a 300-byte line; a peer that sends 5,000 bytes of lines with no `SSH-`; a peer that sends `SSH-1.5-old\r\n`. Each throws `ServerProbeException` whose message holds the server id and what was received, within 2 s.
- `…::Probe_skips_lines_before_the_identification` (unit): a peer sending `hello\r\nSSH-2.0-dropbear_2026.94\r\n` returns that line.
- `…::Probe_passes_a_cancelled_token_through` (unit): a token cancelled while the peer is silent throws `OperationCanceledException`.
- `tools/tests/test_remote_support_project.py::ProjectTests.test_the_project_file_keeps_its_rules` (unit): the committed project file holds no `PackageReference`, exactly one `ProjectReference` (to `src/Darkraise/Darkraise.csproj`), `<IsAotCompatible>true</IsAotCompatible>` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`; four altered copies (a package reference added, a second project reference, each property removed) are each reported by the test's check function.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` — Expected: compile errors for the missing types. `python -m unittest discover -s tools/tests -p "test_remote_support_project.py" -v` — Expected: failure, no project file.

- [ ] **Step 3: Implement**

1. The project: `net10.0`, namespace `Darkraise.Remote.Testing`, not packed, `IsAotCompatible`, `TreatWarningsAsErrors`, `Nullable`, `ImplicitUsings`, `LangVersion latest`, one reference to `Darkraise`, modelled on `tests/Darkraise.Data.Testing/Darkraise.Data.Testing.csproj`. Add it to `Darkraise Framework.slnx` beside that project and reference it from `Darkraise.Core.Tests.csproj`. No `InternalsVisibleTo` is added (decision 14).
2. `RemoteServers.Read` is pure over its four arguments and reads the file with `JsonDocument` (no reflection-based serialization). An entry that cannot be read into a `RemoteServer` is a problem and gives no server; an id listed twice is a problem and is taken once; the two states of spec §3.3's last two rows are problems. `FromEnvironment` passes the two variables and the file system.
3. `ServerProbe`: `ParseLine` over bytes; `Matches` by the rule of C2; `ReadIdentificationAsync` with a limit (default 5 s) over the whole exchange, at most 4,096 bytes read and lines of at most 255 bytes, `ServerProbeException` naming the server id and what was received, and the caller's cancellation passed through as `OperationCanceledException`.
4. Mark the public types that touch `RemoteEndpoint` as the module requires for `DRREMOTE001` (suppress the experimental diagnostic in the project file, as the existing Remote tests' project does for its uses).

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.'` and the Python command of Step 2. Expected: all pass.

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Remote.Testing tests/Darkraise.Core.Tests "Darkraise Framework.slnx" tools/tests/test_remote_support_project.py && git commit -m "test(remote): add the servers announcement reader"`

### Task 7: The behaviour suite's shape and the platform line

**Files:**
- Create: `tests/Darkraise.Core.Tests/Remote/Behaviour/AnnouncedServers.cs`
- Create: `tests/Darkraise.Core.Tests/Remote/Behaviour/ServerBehaviourTests.cs`
- Create: `tests/Darkraise.Core.Tests/Remote/Behaviour/AnnouncementTests.cs`
- Create: `tests/Darkraise.Core.Tests/Remote/PlatformTests.cs`
- Test: `tests/Darkraise.Core.Tests/Remote/Servers/AnnouncedServersTests.cs`
- Test: `tests/Darkraise.Core.Tests/Remote/Servers/RemoteServerTraitTests.cs`

**Interfaces:**
- Consumes: C4; of C7 the support project's types.
- Produces: of C7 the `Behaviour` namespace; C8.

**Depends on:** Task 6
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Core.Tests/Remote/Servers/AnnouncedServersTests.cs::Rows_follow_the_announcement` (theory): for an announcement with servers `b`, `a` the rows are `b`, `a` in that order; with an id listed twice it appears once; with nothing announced, and with a variable set and no usable server, the rows are the single placeholder `(none)`; `Rows` throws for none of them; fails today because `AnnouncedServers` does not exist.
- `…::Get_skips_or_fails_on_the_placeholder` (unit, through an overload taking the announcement): with nothing announced `Get("(none)")` throws the framework's skip with the exact reason of C4; with a variable set and no usable server it throws an assertion failure whose message names `Announcement_is_usable`; for a listed id it returns that server.
- `tests/Darkraise.Core.Tests/Remote/Servers/RemoteServerTraitTests.cs::Only_the_behaviour_namespace_carries_the_trait` (unit): over `DarkraiseTestRegistry.Build()`, every case whose id starts with `Darkraise.Tests.Remote.Behaviour.` carries `Category=RemoteServer`, holds `RemoteServers` in its `Resources` (the generator puts a `[Collection]` name there; `Group` is the class's full name) and has a timeout greater than zero and at most 60 s, and no other case carries the trait; a second test runs the same check function over three hand-built `TestCase` values (the trait outside the namespace; inside without the trait; inside with no timeout) and asserts each is reported by name.
- With neither variable set, `tools/test.sh --project core 'Darkraise.Tests.Remote.Behaviour.'` reports exactly two skipped tests with the reason of C4 (checked in Step 4; A14).
- `tests/Darkraise.Core.Tests/Remote/PlatformTests.cs::Platform_reports_what_the_kernels_depend_on` (unit): asserts the line it writes to the test output matches the form of C8, with `MLKem.IsSupported` equal to the property's value.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` — Expected: compile errors for the missing types.

- [ ] **Step 3: Implement**

1. `AnnouncedServers`: `Rows(RemoteAnnouncement)` pure; `Ids` a `TheoryData<string>` built from `RemoteServers.FromEnvironment()` once, never throwing (a failure to read is the placeholder row; the announcement test reports it); `Get(id)` as the test says, with the skip through `Assert.Skip`.
2. `ServerBehaviourTests`: class attributes `[Trait("Category", "RemoteServer")]` and `[Collection("RemoteServers")]`; `[Theory(Timeout = 60000)] [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))] public async Task Server_sends_its_identification(string server)`: first statement `AnnouncedServers.Get(server)`, then the probe with `TestContext.Current.CancellationToken`, then `Assert.True(ServerProbe.Matches(…))` with the line in the message.
3. `AnnouncementTests.Announcement_is_usable`: same class attributes, `[Fact(Timeout = 60000)]`; skipped with the reason of C4 when nothing is announced; otherwise fails listing every problem.
4. Declare the collection `RemoteServers` (`[CollectionDefinition("RemoteServers")]`) in the `Behaviour` folder.
5. `PlatformTests` writes the line of C8 through the test's output helper. The MLKem type is experimental in .NET 10: suppress its diagnostic at the one use.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.'` — Expected: every test passes, and the two tests of the `Behaviour` namespace are reported skipped with `no remote server announced (DARKRAISE_REMOTE_SERVERS)`.

- [ ] **Step 5: Commit**

`git add tests/Darkraise.Core.Tests/Remote && git commit -m "test(remote): fix the shape of a behaviour test"`

### Task 8: The client audit and its two verdicts

**Files:**
- Modify: `tools/remote/audit.py`
- Create: fixtures under `tools/tests/fixtures/remote/`
- Test: `tools/tests/test_remote_audit.py`

**Interfaces:**
- Consumes: C5 (`tools.json`, the seam `run`).
- Produces: of C5 `audit.py client`, `never_offered`, `terrapin_good`.

**Depends on:** Task 3
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_remote_audit.py::NeverOfferedTests.test_the_stand_in_offer_is_clean` (unit): `never_offered` over the recorded offer of OpenSSH's client returns `[]`; fails today because the function does not exist.
- `…::NeverOfferedTests.test_each_forbidden_name_is_reported` (unit, one sub-test each): the recorded offer altered to hold the cipher `none`; the MAC `none`; `aes128-cbc`; `arcfour256`; `3des-cbc`; the host key `ssh-dss`; `ssh-dss-cert-v01@openssh.com`; `hmac-md5`; `hmac-md5-etm@openssh.com`; `gss-group14-sha256-…`; and the identification `SSH-1.99-old` — each returns one entry naming the list and the name (or the protocol version).
- `…::TerrapinTests.test_a_vulnerable_report_is_bad` (unit): `terrapin_good` is false for a report that says vulnerable and true for the stand-in's recorded report.
- `…::ClientTests.test_both_tools_are_run_and_the_client_exit_is_ignored` (unit): with the seam `start` replaced by a fake whose handle opens a loopback listener on the given port and returns the recorded output from `wait`, and a client command that exits 255, `main(["client", "--tools", D, "--report", OUT, "--", "ssh", "-p", "{port}", "127.0.0.1"])` exits 0, the client ran once per tool with `{port}` replaced by that tool's port, and OUT holds both raw outputs.
- `…::ClientTests.test_plumbing_failures_name_the_tool` (unit): a listener no client reaches within the timeout (shortened), a tool that exits before it listens, and output that is not the expected JSON each exit 1 with the tool's name; a bad verdict exits 1 naming the verdict and what was found.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_remote_audit.py" -v` — Expected: the new tests fail.

- [ ] **Step 3: Implement**

1. `never_offered`: the identification's protocol must be `2.0`; no name in the four lists may be the cipher or MAC `none`, a cipher ending `-cbc`, a cipher starting `arcfour`, a cipher starting `3des`, `ssh-dss` or `ssh-dss-cert-v01@openssh.com`, a MAC containing `md5`, or a key exchange starting `gss-`. The compression list is not checked (spec §3.6).
2. `terrapin_good`: true when the scanner's report says the peer is not vulnerable.
3. `client`: for each tool in turn pick a free loopback port, start the tool's listener (`ssh-audit -c`, `Terrapin-Scanner --listen`) through the seam `start`, wait until it listens (the port accepts a connection, within 10 s, or `handle.alive()` turns false: a tool that exited before it listens), run the command with `{port}` replaced, read the tool's JSON, ignore the client's exit code, write both raw outputs to `--report`, exit 0 only when both verdicts are good.
4. The stand-in's fixtures are written from the tools' formats now and replaced by the files of Task 12's `remote-client-audit` artifact if they differ.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2. Expected: OK.

- [ ] **Step 5: Commit**

`git add tools/remote/audit.py tools/tests && git commit -m "feat(remote): audit a client with both tools"`

### Task 9: The remaining CI steps

**Files:**
- Modify: `.github/workflows/portable-tests.yml`
- Modify: `.github/workflows/ci.yml`
- Test: `tools/tests/test_workflows.py`
- Test: `tools/tests/test_remote_client_swap.py`

**Interfaces:**
- Consumes: C4, C5 (`client`), C6, C8, C9.
- Produces: the rest of C6; the number `4152 + K`.

**Depends on:** Task 4, Task 7, Task 8
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_workflows.py::RemoteServersTests.test_remote_tests_run_on_both_hosts` (unit): `Remote tests (JIT)` follows `Framework runs agree` under `if: ${{ !cancelled() && steps.remote-servers.outcome == 'success' && steps.core-tests.outcome == 'success' }}` and runs `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --trait Category=RemoteServer --minimum-expected-tests 4` with `--results-directory "$GITHUB_WORKSPACE/test-results/remote"` and its own journal; `Remote tests (linux-x64)` runs the published binary with the same options into `test-results/remote-aot` under the start step's and `steps.core-tests-aot`'s success; both set `DARKRAISE_REMOTE_SERVERS: ${{ runner.temp }}/remote-servers.json` and the same `DARKRAISE_REMOTE_REQUIRE`, whose ids equal the services of `tools/remote/compose.yml`, and no other step of any workflow sets either variable; fails today because the steps do not exist.
- `…::RemoteServersTests.test_remote_runs_agree_and_summary` (unit): `Remote runs agree` runs `python3 tools/ci-summary.py --same-counts remote=test-results/remote remote-aot=test-results/remote-aot` under `if: ${{ !cancelled() && steps.remote-servers.outcome == 'success' && steps.core-tests.outcome == 'success' && steps.core-tests-aot.outcome == 'success' }}`; the Summary step adds `--suite remote=test-results/remote` and `--suite remote-aot=test-results/remote-aot`, each only when its directory exists.
- `…::RemoteServersTests.test_framework_steps_leave_the_trait_out` (unit): the five steps `Framework tests (JIT)`, `Framework tests (linux-x64)` and `Framework coverage` of the Linux job, `Framework tests (JIT)` of the macOS job and `Framework tests (${{ matrix.rid }})` of `ci.yml` each pass `--not-trait Category=RemoteServer` and the same number, which is greater than 4152, and every other step of the two files that runs `darkraise-core-tests` with `--minimum-expected-tests` is one of the two Remote tests steps; the four that pass `--journal` end with a `grep -h 'platform: MLKem.IsSupported=' <that journal>` line.
- `…::RemoteServersTests.test_client_audit_step` (unit): `Remote client audit` runs under `if: ${{ !cancelled() && steps.remote-tools.outcome == 'success' }}` the command `python3 tools/remote/audit.py client --tools "$RUNNER_TEMP/remote-tools" --report "$RUNNER_TEMP/remote-client-audit.txt" -- ssh -F none -p {port} -o BatchMode=yes -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null 127.0.0.1`, and `Upload remote client audit` uploads `remote-client-audit`.
- `tools/tests/test_remote_client_swap.py::SwapTests.test_the_stand_in_goes_when_the_transport_lands` (unit): the check function, given a source root with no `.cs` file under `src/Darkraise/Remote/Ssh`, reports nothing for a workflow whose client command starts with `ssh `; given a root with `Ssh/Transport/Packet.cs`, it reports the step `Remote client audit`; over the committed tree it reports nothing.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_workflows.py" -v` and `python -m unittest discover -s tools/tests -p "test_remote_client_swap.py" -v` — Expected: the new tests fail.

- [ ] **Step 3: Implement**

1. Count `K` (C9): build the core tests (`tools/build.sh tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj`), list them with `dotnet tests/Darkraise.Core.Tests/bin/Debug/net10.0/darkraise-core-tests.dll --list-tests json`, and count the ids that start with `Darkraise.Tests.Remote.Servers.` plus the platform test's id. Write `4152 + K` into the five steps.
2. Add steps 5 to 9 and 11 of spec §3.7 with the names of C6; convert the four journal steps' folded scripts to literal blocks ending with the `grep` line.
3. Keep every existing workflow test green; change no other step.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `python -m unittest discover -s tools/tests` — Expected: OK.

- [ ] **Step 5: Commit**

`git add .github/workflows tools/tests && git commit -m "ci(remote): run the server tests and the audit"`

### Task 10: The Remote gates

**Files:**
- Modify: `docs/dforge/gates.md`
- Modify: `tools/tests/test_gates_manifest.py`
- Test: `tools/tests/test_remote_gates_acceptance.py`

**Interfaces:**
- Consumes: nothing.
- Produces: gate 11 and the Remote clauses of gates 2, 4, 5, 7 and 8.

**Depends on:** none
**Evaluation:** files 1 - spec 1 - coupling 0 - risk 1 = 3

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_remote_gates_acceptance.py::GatesTests.test_gate_11_is_the_remote_review` (unit): `gates.md` holds eleven gates in order; the eleventh is titled `Remote review` with Command `true`, Evidence `judgment`, Applies and Green and Why word for word as spec §3.9 gives them, and no `Tier` field; fails today because gates.md holds ten gates.
- `…::GatesTests.test_the_amended_gates_keep_their_text` (unit): gates 7 and 8 hold every clause spec §3.9 adds (each quoted in the test) and every sentence they held at `HEAD~` of this task (the test holds the previous Applies, Green and Why text as constants and asserts each is still a substring after the additions are removed); the Why of gates 2, 4 and 5 end with their Remote clauses, gate 5's naming `feat/remote` and the stand-in; the requirement line names `remote R<n>` as the programme spec's.
- `tools/tests/test_gates_manifest.py::…test_the_manifest…` (extend): `TITLES` gains `Remote review`, and the unprefixed-requirement check uses a look-behind that refuses both `data ` and `remote `; a new assertion feeds it a Why list holding only `remote R1` and expects `R1` not to be found.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `python -m unittest discover -s tools/tests -p "test_*gates*.py" -v` — Expected: the new and extended tests fail.

- [ ] **Step 3: Implement**

Edit `docs/dforge/gates.md` exactly as spec §3.9 says: the requirement line's third prefix; the three Why clauses; gate 7's Applies, Green and Why additions; gate 8's Green and Why additions; gate 11 after gate 10. Add nothing else.

- [ ] **Step 4: Run the tests to verify they pass**

Run: the command of Step 2. Expected: OK.

- [ ] **Step 5: Commit**

`git add -f docs/dforge/gates.md && git add tools/tests && git commit -m "docs(remote): declare the Remote gates"`

### Task 11: Documentation and registers

**Files:**
- Modify: `CLAUDE.md`
- Modify: `src/Darkraise/Remote/README.md`
- Modify: `docs/dforge/specs/2026-12-07-remote-module-design.md`
- Modify: `docs/dforge/registers/2026-12-07-remote.md`

**Interfaces:**
- Consumes: C1 to C10 (the names the documents state).
- Produces: nothing a task consumes.

**Items:** 25
**Depends on:** Task 9, Task 10
**Evaluation:** files 2 - spec 1 - coupling 1 - risk 0 = 4

- [ ] **Step 1: No new test, because the files are prose no script parses, except the register, which `scripts/register check` validates**

- [ ] **Step 2: Write the documents**

1. `CLAUDE.md` (spec §3.10, A21): under Build Commands the `tools/remote/servers.py` and `tools/remote/audit.py` commands; in the CI section the Remote steps, the `feat/remote` scope, and the new `--minimum-expected-tests` number and suite size; under Git Workflow that a Remote epic's branch is `feat/remote` or `feat/remote-<slug>`; under Testing & Build Gotchas the trait `Category=RemoteServer`, the two variables and the refresh lines (a server: the tarball's hash from the upstream release, the service id, the record written again from a run's `remote-offers` artifact, one refresh per commit; a tool: its pin in `tools.json`); under Tests & Samples `Darkraise.Remote.Testing` and the Remote folders of `Darkraise.Core.Tests`.
2. `src/Darkraise/Remote/README.md`: a "Testing" section (where each kind of test goes, the servers, the variables, the gates).
3. The programme spec: dated notes (2026-12-09) at R26, §4.12 and §4.14 as spec §3.10 words them.
4. The register, by hand: row 5's note gains the hand-overs of spec §3.10; row 25 becomes `done` with the note `closed 2026-12-09 as kept to review: gate 11's fifth clause (test servers spec decision 18)`. Validate with `bash <plugin-root>/scripts/register check docs/dforge/registers/2026-12-07-remote.md` (0 errors).

- [ ] **Step 3: Verify**

Run: `tools/test.sh --project core --timeout 1800 'Darkraise.Tests.Remote.'` and `python -m unittest discover -s tools/tests` — Expected: all pass.

- [ ] **Step 4: Commit**

`git add CLAUDE.md src/Darkraise/Remote/README.md && git add -f docs/dforge/specs/2026-12-07-remote-module-design.md docs/dforge/registers/2026-12-07-remote.md && git commit -m "docs(remote): document the test servers"`

### Task 12: The final push, the dispatch and the note

**Files:**
- Modify: `docs/dforge/notes/2026-12-09-remote-test-servers.md`
- Modify: `tools/tests/fixtures/remote/` (only if the stand-in's recorded output differs from the run's)

**Interfaces:**
- Consumes: everything above; C10.
- Produces: the push run every Remote gate reads; the finished note.

**Items:** 3
**Depends on:** Task 11
**Evaluation:** files 0 - spec 1 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Covered by Task 9's test `test_remote_tests_run_on_both_hosts`**

The fault this task's run would show and that test pins: a Remote step with a wrong condition, option or variable. The run itself is the check for A7, A11 and A17.

- [ ] **Step 2: Push and read the run**

1. `python -m unittest discover -s tools/tests` passes; then `ALLOW_PUSH=1 git push -u origin feat/remote`; wait with `tools/ci-wait.sh --event push <sha>` as a background task and the Monitor tool.
2. From `gh run view <run id> --json jobs`: `Start remote servers`, `Remote offers`, `Remote client audit`, `Remote tests (JIT)`, `Remote tests (linux-x64)` and `Remote runs agree` are `success`, each Remote tests step ran four tests (its log's result line), and the job is green. A failure is fixed with its test and pushed again; a failure outside the Remote steps that register row 27 already records is noted, not fixed here.
3. Read the platform line from the logs of `Framework tests (JIT)` and `Framework tests (linux-x64)`.
4. If the raw outputs in the `remote-client-audit` artifact differ from Task 8's stand-in fixtures, replace the fixtures, run `python -m unittest discover -s tools/tests`, commit `test(remote): record the stand-in audit output`, push again and read that run as in point 2; that run is then the gates' evidence.

- [ ] **Step 3: Dispatch the NativeAOT legs**

`tools/ci-dispatch.sh aot=true` on the pushed `feat/remote` (decision 17), waited for the same way. Read the platform line of each leg (`win-x64`, `linux-arm64`, `osx-arm64`) from its `Framework tests (<rid>)` step log.

- [ ] **Step 4: Finish the note**

Fill the runner table (C10): one row per runner label of `ci.yml` and `portable-tests.yml`, each with its `MLKem.IsSupported` value and the run it was read from; a row no run of this epic read says so and cites `docs/dforge/notes/2026-12-08-remote-crypto-spike.md`. Add the push run's id as the evidence of A7, A11 and A17.

- [ ] **Step 5: Commit**

`git add -f docs/dforge/notes/2026-12-09-remote-test-servers.md && git commit -m "docs(remote): record the runners and the last run"` — local only: the note is not pushed again, and the gates' evidence is the run of the pushed commit.
