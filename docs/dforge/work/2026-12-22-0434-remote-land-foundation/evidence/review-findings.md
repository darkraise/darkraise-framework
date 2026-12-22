# Verify: the reviewers' findings

Six reviewers (dforge:judge-fable) read `git diff origin/master...HEAD` at `6094bf4df`, 2026-12-22. `R<part>.<n>` is the
reviewer's part and number: 1 the module and the test hosts, 2 the guard rules, 3 CI and gates, 4 `tools/remote`, 5 specs
and design, 6 old plans and notes. Pairs that name one defect stand together.

- **R6.1 [Medium]** `docs/dforge/work/2026-12-22-0433-remote-module/design.md:89`: says X25519, Ed25519 and ML-KEM-768 pass
  "for vectors, emitted code and cost"; the spike note, line 541, says "The emitted code of Ed25519, ChaCha20 and Poly1305
  was not read (out of the spec's scope)". Part 2's planner can take the constant-time reading of the signature kernel as done.
- **R4.1 [Medium]** `tools/remote/servers.py:197`: the pin rules of the test servers spec's §3.1 (A1) are applied only to a
  file named exactly `Dockerfile`, and in it only to the first `curl` line and the substring `sha256sum -c`;
  `_check_service` (line 123) never reads `build.dockerfile`. A service built from `Dockerfile.alt` (`FROM debian:latest`,
  no checksum), a second fetch over `http://`, a check ending in `|| true` and a check that does not use `${SHA256}` all
  pass `check_compose`. Probe: scratchpad `r4/probe1.py`.
- **R2.1 [Medium]** `tests/Darkraise.Tests/Remote/Guards/RemoteLayerTable.cs:48`: RG4 reports a type that uses
  `[GeneratedRegex]`, because the generator's class is in the same assembly under
  `System.Text.RegularExpressions.Generated`, which `LayerTable.IsCompilerOwn` (`Data/Guards/LayerTable.cs:109`) does not
  excuse. RG4 has no allow list, so a later Remote epic that uses the idiom (10 folders of `src/Darkraise` do) must edit the
  data programme's scanner. Probe output: scratchpad `r2/probe-output.txt`.
- **R2.2 [Low]** `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs:179`: `type.GetInterfaces()` charges a type with the
  interfaces its base class implements, so `Sftp` deriving from an `Ssh` type that implements an `Ssh.Channels` interface is
  reported by RG4.
- **R2.3 [Low]** `tests/Darkraise.Tests/Remote/Guards/RemoteLayerRuleTests.cs:116` and the README's "in every position
  metadata can hold a type": an enum value passed to an `object` or `object[]` attribute parameter is not seen by RG4 or RG6
  (`GuardScanner.cs:311` reads `argument.Value`, never `ArgumentType`).
- **R2.4 [Low]** `tests/Darkraise.Tests/Remote/Guards/RemoteLayerTable.cs:54`: `AllowsName` accepts any string that does not
  start with the root, so another core namespace's type named by a string passes RG4, though `typeof` of it is a violation.
- **R2.5 [Low]** `tests/Darkraise.Tests/Remote/Guards/ScannerSeamTests.cs:28`: pins the sizes of the data module's own
  fixtures (17, 7, 9, 1, 138, four type names), so a data branch that adds a guard fixture turns a Remote test red: the
  coupling D8 removed `a9_…` for.
- **R2.6 and R5.2 [Low]** `plan.md:150`: A1 says that the guards and the README sample pass "on Windows, arm64 and macOS —
  gate 10's dispatch", but that dispatch passes `aot=true macos=true` without `windows=true`: the guards run on macOS alone,
  and on win-x64 and linux-arm64 only `darkraise-core-tests` and the AOT app run.
- **R1.1 [Low]** `tests/Darkraise.Core.Tests/Remote/remote-test-servers.acceptance.cs:249`: the server-less Remote tests sum
  to 10.59 s, 9.56 s and 9.40 s in three Debug runs here (9.92 s in the session's own), at A6's limit of 10 s; the plan's
  remedy, a shorter wait, is not applied. CI may be lower: on Linux the refused-connection rows return at once.
- **R1.2 [Low]** `src/Darkraise/Remote/README.md:309`: "They run only in the Linux CI job, on a push": the job is `remote` now.
- **R1.3 [Low]** `tests/Darkraise.Remote.Testing/ServerProbe.cs:113` (with lines 62 and 64, and
  `Remote/Behaviour/ServerBehaviourTests.cs:22`): text the peer sent reaches an exception and an assertion message
  unescaped, though the class escapes the received bytes it shows.
- **R3.1 and R4.3 [Low]** `.github/workflows/portable-tests.yml:1194` and `tools/remote/servers.py:48`: `Start remote
  servers`, `Remote offers`, `Remote tools` and `Remote client audit` have no `timeout-minutes`, and `BUILD_SECONDS = 900`
  equals the job's 15 minutes. A stalled download on a cold image cache ends in a job cancel with an empty step log, never in
  the script's own "build failure" report. The Dockerfiles' `curl` has no time limit.
- **R3.2 [Low]** `tools/tests/test_workflows.py:2259` (`RemoteServersTests`) and `A16Workflows`
  (`test_remote_test_servers_qa_acceptance.py:1365`): neither catches `continue-on-error: true` on a proving step or on the
  job, which would keep gate 5 green while the servers, the offers, the audit or the behaviour tests fail.
- **R3.3 [Low]** `CLAUDE.md:120`: the refresh rule says that `offers.json` is written again "from a run's `remote-offers`
  artifact (`audit.py offers --write`)", but `--write` scans live servers (`--servers` is required, `audit.py:302-321`),
  which are CI only, and no step passes it. The rule also leaves out what a new service id must change:
  `DARKRAISE_REMOTE_REQUIRE` (`portable-tests.yml:1240`, `1252`) and `REMOTE_IDS` in `test_workflows.py`.
- **R4.2 [Low]** `tools/remote/servers.py:81`: `FORBIDDEN_SETTINGS` is case-sensitive, though sshd's keywords are not, and it
  scans only `tools/remote/images`, not a service's `entrypoint` or `command`. Probe: scratchpad `r4/probe2.py`.
- **R4.4 [Low]** `tools/tests/fixtures/remote/qa-run-48264318298.json:4`: the two recorded runs are of commits outside this
  history and of a job that no longer exists, so the tests that read them (A7, A8, A11, A17) stay green whatever the tools do.
- **R5.1 [Low]** `plan.md:181`: gate 11 is listed as "Not called for", but its `Paths` match five files of the change, and it
  is red on this host, because the script reads the local `master`, which is behind `origin/master`. (The session ran it in a
  scratch clone whose `master` is `origin/master`: `start gate: met (0 specs judged, 16 skipped, 180 changed paths)`.)
- **R6.2 [Low]** `docs/dforge/notes/2026-12-07-remote-research/report.md:3`: "works only on OpenSSL 3.5+ and Windows Insider
  builds" stated as fact, while line 286 says "Availability in retail builds as of December 2026 is unknown" and the servers
  note, line 68, measured it true on `windows-latest`; the programme spec's line 196 repeats "the research found retail
  Windows and macOS unsupported" as R9's reason.
- **R6.3 [Low]** `docs/dforge/notes/2026-12-08-remote-crypto-spike.md:16`: cites result files that are only in five local
  commits of `feat/remote-spike`, not on `origin`; the note does not say so.
- **R6.4 [Low]** `docs/dforge/plans/2026-12-09-remote-test-servers.md:3`: "It is not landed; what is left is …" is false the
  moment this branch is merged.
- **R6.5 [Low]** `docs/dforge/plans/completed.md:70`: "merged into `feat/remote` at 4176c3ed3" names a branch that decision 3
  deletes and a commit outside this history.
- **R6.6 [Low]** `src/Darkraise/Remote/README.md:112`: "Recent client vulnerabilities cluster in exactly these" (the
  never-implemented list), against the research report's line 3: "2026's client bugs cluster in the code that runs before the
  host key is trusted".
- **R6.7 [Low]** `docs/dforge/plans/2026-12-09-remote-test-servers.md:75` and `docs/dforge/plans/2026-12-08-remote-crypto-spike.md:74`
  point at review reports under `.dforge/`, which is not in the tree; 13 plans on `master` do the same.

Gate 8 "Documentation" and gate 19 "Remote review": green, by reviewer 1; the report quotes both.
