# Verification: Remote part 1: land the finished foundation

**Plan:** docs/dforge/work/2026-12-22-0434-remote-land-foundation/plan.md · **Branch:** feat/remote-rm0 · **Head:** f59aa570a · **Date:** 2026-12-22

The work is built and reviewed, and everything this machine can check is green. It is not proved yet: the SSH servers, the
new `remote` job and the other operating systems run only on GitHub, and the auto run was not allowed to push. No row
below failed; both wait for the first push.

## Choices made for the owner

None: the plan's Log has no `Owner choice` line, and the reviewers found no departure that the Log leaves out.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | The module's architecture, shared contracts and guard rules, as built, on today's `master` | not verified | Shown here (Windows, JIT, Debug, on the merged tree): the guards and README sample, 53 tests, and the AOT check registry with 228 checks, in a run of 306 passed; `RemoteModuleAcceptanceTests` 35 passed; `darkraise-core-tests --filter Darkraise.Tests.Remote` 94 passed, 2 server rows skipped as designed. A5 holds: `git merge-base --is-ancestor 5e166392d HEAD` exits 1, the replay has 55 commits of 55 with no difference between the trees, and phase 2's file check names the moved acceptance file alone. Missing: A1's CI half (jobs `test (1/4)` to `(4/4)`, `aot-framework`, `aot-app`, then gate 10's dispatch); owner: push the branch, step 1 of "Next" |
| 2 | The SSH test servers in CI, the shape of the behaviour suite and the Remote gates, as built, on today's `master` | not verified | Shown here: A4, `gates.md` holds 19 gates with "Remote review" as 19 (`test_gates_manifest.py` 11 passed, `test_remote_gates_acceptance.py` 4 passed); the servers' and audit tools' own tests (`test_remote_servers.py` 17, `test_remote_audit.py` 14, `test_remote_offers_record.py` 7 passed); the job runs on Remote branches only and `publish.yml` passes no `remote` (A6, first half). Missing: A2 and A3, since the `remote` job has never run, and A6's two times; owner: push the branch, step 1 of "Next" |

What the push has to show, line by line:

| Line | Read from | Note |
|---|---|---|
| A1 | jobs `test (1/4)` to `(4/4)`, `aot-framework`, `aot-app` (228 checks); gate 10's dispatch | The dispatch runs the guards on macOS only; on win-x64 and linux-arm64 it runs `darkraise-core-tests` and the AOT app. For Windows the guards' evidence is the run above. Adding `windows=true` to the dispatch would run them there on CI too |
| A2 | job `remote`: `Start remote servers`, `Remote offers`, `Remote client audit` | The first run has no image cache. A reviewer reckons about 700 of its 900 s from the sibling jobs' times |
| A3 | job `remote`: `Remote tests (JIT)`, `Remote tests (linux-x64)`, `Remote runs agree` | 4 or more each, none skipped |
| A6 | `core-tests.trx` and `core-tests-aot.trx`, the sum of `Darkraise.Tests.Remote` | Limit 10 s in each. On this host four Debug runs gave 9.40 to 10.59 s, 5.0 s of it one wait; about 1.5 s is a refused connection, which only Windows is slow at. Over the limit, the plan shortens the wait |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor origin/master HEAD` | pass (`origin/master` is `db408f9eb`) | 0.3 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff --strip-trailing-cr - tools/gates/src-projects.txt` | pass | 0.6 s |
| 3 Conformance pending | `GATES_BASE=origin/master python tools/gates/conformance_pending.py` | pass | 0.8 s |
| 8 Documentation | the reviewer | pass: the ten new public types are in `src/Darkraise/Remote`, whose `.editorconfig` makes CS1591 an error; the README's sample "Reading a terminal channel" equals its test's body, held by `Readme_sample_equals_the_test_body` | - |
| 11 Start gate | `python tools/gates/start_gate.py` in a scratch clone whose `master` is `origin/master` | pass: `start gate: met (0 specs judged, 16 skipped, 180 changed paths)`. The plan left it out, but its `Paths` match. In this checkout it is red, only because the local `master` is 568 commits behind | 2.2 s |
| 12 Ratchet held | `GATES_BASE=origin/master python tools/gates/ratchet_held.py` | pass | 1.9 s |
| 14 Last sweep green | `python tools/gates/sweep_green.py` | pass: run 50765832250, the nightly of `db408f9eb`. It counts for 36 hours, so it is read again at the landing | 1.9 s |
| 19 Remote review | the reviewer | pass, every clause with nothing to name: no `Cryptography` kernel, no public member with a password, passphrase or key, no log call, no path that completes a key exchange, no hash or cipher named by value, no `src/Darkraise.Win32UI/Remote` | - |
| 5, 15, 16 Push run, core suite, tool tests | the push run of `feat/remote-rm0`: `tools/ci-wait.sh --event push` | on CI, not pushed | - |
| 13 Scene budgets | `python tools/gates/scene_budgets.py` | on CI, not pushed | - |
| 10 The legs a push does not run | the plan's `tools/ci-dispatch.sh … aot=true macos=true` | on CI, not pushed | - |

Tool tests here, not a gate on this host: 12 files. Nine pass; `test_testing_framework_acceptance.py` and
`test_workflows.py` fail in the baseline's tests and no other (`evidence/tool-test-baseline.txt`), and
`test_remote_test_servers_qa_acceptance.py` in the one CRLF test phase 5 names. After the review's fix, gates 1, 3 and 12
and the gates' tests ran again and pass; the fix changes one document.

## UI

None: the work has no user interface.

**Demo list for the owner:** none.

## Review

Six reviewers (dforge:judge-fable), one an area, read the 180 files of `git diff origin/master...HEAD`; one judge
(dforge:judge-opus) ruled on their 24 findings: 1 Medium and 23 Low confirmed, none refuted, no Blocker or High. The
reviewers' words are in `evidence/review-findings.md`.

**Fixed:** R6.1 (Medium), `docs/dforge/work/2026-12-22-0433-remote-module/design.md:89`: the design said that the spike had
read Ed25519's emitted code, so part 2 could have taken the constant-time check of the signature kernel as done. It now says
what the spike measured, and that part 2 reads the rest. `f59aa570a`, confirmed by the judge.

**Lowered from Medium by the judge:** R4.1 and R2.1. Nothing on the branch meets either today.

**Low, listed and not fixed:**

- The new job
  - R3.1, R4.3 `.github/workflows/portable-tests.yml:1194`, `tools/remote/servers.py:48`: the four server steps have no time
    limit of their own, so a stalled download ends in a cancelled job with an empty log.
  - R3.2 `tools/tests/test_workflows.py:2259`: no test would notice a later `continue-on-error: true` on a step that proves
    the servers, the offers or the tests.
- The server tools
  - R4.1 `tools/remote/servers.py:197`: the pin rules read only a file named `Dockerfile` and its first `curl`; both present
    files keep them.
  - R4.2 `tools/remote/servers.py:81`: the forbidden server settings are matched by case and only in the image files.
  - R4.4 `tools/tests/fixtures/remote/qa-run-48264318298.json:4`: the tests that read the recorded runs of 2026-12-09 cannot
    fail when the tools change.
  - R1.3 `tests/Darkraise.Remote.Testing/ServerProbe.cs:113`: a server's text reaches a test message unescaped.
- The guards
  - R2.1 `tests/Darkraise.Tests/Remote/Guards/RemoteLayerTable.cs:48`: RG4 reports a type that uses `[GeneratedRegex]`; the
    first part that wants one excuses the generator's namespace there, in one line.
  - R2.2 `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs:179`: RG4 charges a type with the interfaces of its base class.
  - R2.3 `tests/Darkraise.Tests/Remote/Guards/RemoteLayerRuleTests.cs:116`: an enum value given to an `object` parameter of an
    attribute is not seen.
  - R2.4 `tests/Darkraise.Tests/Remote/Guards/RemoteLayerTable.cs:54`: another core module's type named by a string is not seen.
  - R2.5 `tests/Darkraise.Tests/Remote/Guards/ScannerSeamTests.cs:28`: pins the number of the data module's fixtures, so a
    data branch that adds one has to change it.
- Times and the plan
  - R1.1 `tests/Darkraise.Core.Tests/Remote/remote-test-servers.acceptance.cs:249`: A6's sum is at its limit on this host.
  - R2.6, R5.2 `plan.md:150`: A1 promises the guards on Windows and arm64 from a dispatch that runs them on macOS only.
  - R5.1 `plan.md:181`: gate 11 is listed as not called for, though its `Paths` match.
- Documents
  - R3.3 `CLAUDE.md:120`: the rule for refreshing a server names a command that needs live servers, not a run's artifact, and
    leaves out the two places that hold the server ids.
  - R1.2 `src/Darkraise/Remote/README.md:309`: says "the Linux CI job"; the job is `remote`.
  - R6.6 `src/Darkraise/Remote/README.md:112`: gives a reason for the never-implemented list that the research does not show.
  - R6.2 `docs/dforge/notes/2026-12-07-remote-research/report.md:3`, repeated by the programme spec's line 196: says retail
    Windows has no ML-KEM; a hosted Windows runner has it. The decision for a managed fallback stands.
  - R6.3 `docs/dforge/notes/2026-12-08-remote-crypto-spike.md:16`: cites results that are only in this machine's
    `feat/remote-spike`.
  - R6.4 `docs/dforge/plans/2026-12-09-remote-test-servers.md:3`: "It is not landed" is false once this branch lands.
  - R6.5 `docs/dforge/plans/completed.md:70`: names a commit of the old history and a branch that decision 3 deletes.
  - R6.7 `docs/dforge/plans/2026-12-09-remote-test-servers.md:75`, `docs/dforge/plans/2026-12-08-remote-crypto-spike.md:74`:
    point at review reports that are not in the repository, as 13 plans on `master` do.

## Not in scope, noticed

- The local `master` in `../darkraise-framework` is at `11182f972`, 568 commits behind `origin/master` and an ancestor of it.
  It has to be fast-forwarded before this branch is merged into it.
- `feat/remote-spike` has five commits that are on this machine only, and part 2 reads them.

## Next

Part 2 waits for the landing, by decision 1.

1. **Recommended:** Push the branch — both asked items wait for its run, and only you may push after an auto run · `git push -u origin feat/remote-rm0`
2. Have the run read, the other systems dispatched and the open rows closed — your decision 2 allows both; the plan gives each at most 45 minutes · `Continue docs/dforge/work/2026-12-22-0434-remote-land-foundation/plan.md`
3. Fix three Lows before the landing (the server steps' time limits, `CLAUDE.md`'s refresh rule, the README's job name) — if you want them, take this step first, since each correction after the push costs one more run · `Fix R3.1, R3.3 and R1.2 of docs/dforge/work/2026-12-22-0434-remote-land-foundation/verify.md on feat/remote-rm0`
