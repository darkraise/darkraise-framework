# Verification: Remote part 1: land the finished foundation

**Plan:** docs/dforge/work/2026-12-22-0434-remote-land-foundation/plan.md · **Branch:** feat/remote-rm0 · **Head:** 60828a24f, pushed · **Date:** 2026-12-22

Both asked items are proved, here and on GitHub: the push run is green in every job, the three SSH servers start and answer
there, and the Remote tests pass on Linux, Windows and macOS, on x64 and arm64. One gate is red and keeps the plan open:
gate 10's macOS job failed in one WebP test that this branch does not touch.

## Choices made for the owner

None: the plan's Log has no `Owner choice` line, and the reviewers found no departure that the Log leaves out.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | The module's architecture, shared contracts and guard rules, as built, on today's `master` | done and checked | Push run 50968870593 at the head: `test (1/4)` to `(4/4)` green; `core-tests` and `core-tests-aot` 6,851 tests each, none failed, `6851 test outcomes agree`; `aot` and `aot-v3` 228 of 228 checks. Dispatch 50972132903: `darkraise-core-tests` natively on win-x64, linux-arm64 and osx-arm64, none failed, and 228 checks on each; the macOS job ran the guards and the README sample too, with no Remote test failed or skipped. On this Windows host the guards, the sample and `RemoteModuleAcceptanceTests` pass (53 and 35). A5: `git merge-base --is-ancestor 5e166392d HEAD` exits 1, 55 commits of 55 with equal trees, and phase 2's file check names the moved file alone |
| 2 | The SSH test servers in CI, the shape of the behaviour suite and the Remote gates, as built, on today's `master` | done and checked | Job `remote` of the push run, green in 567 s of 900 with no image cache, and again in the dispatch, 400 s with it: the three servers start; `every server offers what … offers.json records`; `the client offers nothing forbidden and is not vulnerable to Terrapin`; `remote` and `remote-aot` 4 passed each, none skipped, `same counts`. A4: `gates.md` holds 19 gates (`test_gates_manifest.py` 11 passed, `test_remote_gates_acceptance.py` 4 passed), on CI too |

**A6, that other branches do not pay for it:** `publish.yml` passes no `remote`, `test_remote_runs_only_on_remote_refs` passes,
and `aot-framework` is green at 714 s of its 900 (other green push runs took 678 to 882). The two summed times cannot be read
from CI, which uploads neither `core-tests.trx` nor `core-tests-aot.trx`. Measured here in Release under the JIT, the 94
server-less Remote tests sum to 8.95, 8.83 and 8.82 s against the limit of 10 s, 1.5 s of it refused connections, which only
Windows is slow at. CI's own log shows the largest, the 5 s wait, at 5.00 s on both hosts. No NativeAOT sum was measured.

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
| 5, 15, 16 Push run, core suite, tool tests | `tools/ci-wait.sh --event push` | pass: run 50968870593, every job; 1,705 tool tests in 107 files, 0 failed | 1188 s, the longest job (`serving-memory`) |
| 13 Scene budgets | `python tools/gates/scene_budgets.py` | pass: run 50972137312, steps `Fixed scenes` and `Scene budgets` green, `budget: within`. Read from the run: the script itself exited 2, because this session had started gate 10's dispatch in the same moment and it refuses two new runs | 190 s on the push run |
| 10 The legs a push does not run | the plan's `tools/ci-dispatch.sh … aot=true macos=true` | **fail** (at base: no, `master`'s macOS job of run 50663878018 passed): run 50972132903. The three native legs pass; `portable / macos` failed, see below | 2052 s |

**Gate 10's failure.** One test of 91,687 failed on macOS: `WebPCodecAcceptanceTests.A24_FuzzTargetRuns`, whose limit is a
decode in under 2 s of wall clock; it took 2,212 ms. The branch changes no imaging file, so a slow runner is the likely
cause, but a single run does not prove it. In the same run `portable / tools` was cancelled at its limit of 12 minutes: its
LFS download took 109 s where the push run's took 50 s. The push run holds gate 16. The plan allows one dispatch, so
nothing was run again.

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
  - R1.1 `tests/Darkraise.Core.Tests/Remote/remote-test-servers.acceptance.cs:249`: A6's sum is at its limit in Debug on this
    host; in Release it is under.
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
- The `tools` job is close to its 720 s on every branch: 654 s in this push run, 687 to 713 s in three others since 2026-12-19.
- `WebPDecodeTargetTests.Worst_seed_runs_under_two_seconds` holds a wall-clock limit without `Category=Timing`, so hosted
  runners are held to it.
- `feat/remote-spike` has five commits that are on this machine only, and part 2 reads them.

## Next

Part 2 waits for the landing, by decision 1.

1. **Recommended:** Run the dispatch's lost jobs again on the same commit — green settles gate 10, and a second failure of the same test means it needs a fix of its own · `gh run rerun 50972132903 --failed`
2. Land the branch once gate 10 is green or you accept it as it is — your decision 1; the local `master` is fast-forwarded first · `git -C ../darkraise-framework pull --ff-only && git -C ../darkraise-framework merge --no-ff feat/remote-rm0`
3. Plan the cryptography kernels after the landing — the design's part 2 · `Plan docs/dforge/work/2026-12-22-0433-remote-module/design.md part 2 with dforge:planning.`
