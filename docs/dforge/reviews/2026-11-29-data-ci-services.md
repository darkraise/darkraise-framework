# Review record: 2026-11-29-data-ci-services

Plan: docs/dforge/plans/2026-11-29-data-ci-services.md
Retained: 2026-11-29

Review depth: full (spec)
Acceptance QA: complete — 13 pass, 0 fail, 0 flaky, 0 cannot-test, 2 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 5 Important, 0 Minor; fixed 5, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 3307 test / 626 code lines (112e0cf..a7dbadb)
Final review: clean (commits 112e0cfb3..a7dbadb73)

## Amendments

## A1 — Task 1
Reason: a mount change in step 5 edits a git-ignored spec that the commit never stages, and it silently invalidates Task 2's memory figures.
Cost if wrong: one extra instruction on a branch of step 5 that usually never runs.
### Old
````text
5. If a mount point differs, or a fresh data directory fills half its mount or more, change the mount in the file, raise that service's `mem_limit` by the same amount, and update the table of the spec's §3.1 and the 4.5 GB total of its §3.8 in this task's commit. A server that does not start under these rules is debugged with dforge:systematic-debugging, not worked around by loosening a rule.
````
### New
````text
5. If a mount point differs, or a fresh data directory fills half its mount or more, change the mount in the file, raise that service's `mem_limit` by the same amount, and update the table of the spec's §3.1 and the 4.5 GB total of its §3.8 in this task's commit, staging the spec with `git add -f docs/dforge/specs/2026-11-29-data-ci-services-design.md`; write the new `mem_limit` values, and their sum plus 512 MB, into the ledger, since C1's `mem_limit` row and Task 2's memory figures then follow the committed file. A server that does not start under these rules is debugged with dforge:systematic-debugging, not worked around by loosening a rule.
````

## A2 — Task 2
Reason: the pool's Tool tests step runs with `GITHUB_ACTIONS=true` and ghr's `COMPOSE_PROJECT_NAME`, so tests that inherit the environment fail only on the pool; the memory figures are also hardcoded against limits that Task 1 may change.
Cost if wrong: none; a no-op on the dev host.
### Old
````text
The tests put a fake `docker` first on `PATH`: an executable the test writes, which appends each call's arguments to a log file and answers from a scenario the test sets (exit codes and output per subcommand: `compose pull`, `compose up`, `compose exec`, `compose port`, `compose logs`, `compose ps`, `compose down`, `inspect`). A published port in a scenario is the port of a loopback listener the test opens, or of one it has just closed for the refusal case. Tests that change the compose file copy `tools/data` into `<temp>/tools/data` and run the copy.
````
### New
````text
The tests put a fake `docker` first on `PATH`: an executable the test writes, which appends each call's arguments to a log file and answers from a scenario the test sets (exit codes and output per subcommand: `compose pull`, `compose up`, `compose exec`, `compose port`, `compose logs`, `compose ps`, `compose down`, `inspect`). A published port in a scenario is the port of a loopback listener the test opens, or of one it has just closed for the refusal case. Tests that change the compose file copy `tools/data` into `<temp>/tools/data` and run the copy.

Every run of the script, and every in-process call, gets an environment copied from `os.environ` with `GITHUB_ACTIONS`, `GITHUB_RUN_ID`, `GITHUB_RUN_ATTEMPT`, `GITHUB_JOB`, `COMPOSE_PROJECT_NAME` and `DARKRAISE_DATA_MEMINFO` removed, then the test's own values set: the pool's Tool tests step runs with `GITHUB_ACTIONS=true` and ghr's `COMPOSE_PROJECT_NAME`. The memory figures below (5120 and 4608 MB, from C1's limits) are computed in the tests as the committed file's `mem_limit` values in MB, summed over the services not yet running, plus 512, so a limit Task 1 raised changes them with it.
````

## A3 — Task 6
Reason: the step 5 dev-host runs of the suite's dll sit outside the memory cap, and two have no timeout, against the Global Constraints.
Cost if wrong: none; the cap is a limit and `systemd-run --scope` keeps the caller's environment.
### Old
````text
5. Verify on the dev host, with no build running:
````
### New
````text
5. Verify on the dev host, with no build running. Every `dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll …` run below goes under the Task check's cap with a timeout, as `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 300 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll …`, with the variables set on the `systemd-run` command line's environment, and is followed by `dotnet build-server shutdown`:
````

## A4 — Header
Reason: "pushed exactly twice" contradicts the red-run debugging that Task 3 step 6 and Task 7 step 6 require, which can only be checked by pushing a fix.
Cost if wrong: extra pool runs on a feature branch, which the standing `feat/**` CI-push rule already allows.
### Old
````text
- The branch is pushed exactly twice: once after Task 3 (Early CI, spec decision 8) as `ALLOW_PUSH=1 git push origin HEAD:feat/data-ci-services`, and once for the Integration check, whose command carries `--force-with-lease` because a rebase on `master` after the early push rewrites the branch; the lease is the early push's commit, which nobody else pushes to. A push to `feat/**` starts `ci.yml` itself, so the Early CI run is the push run, watched with `tools/ci-wait.sh`; no workflow dispatch is made. `master` and tags are never pushed.
````
### New
````text
- The branch is pushed twice when both runs are green: once after Task 3 (Early CI, spec decision 8) as `ALLOW_PUSH=1 git push origin HEAD:feat/data-ci-services`, and once for the Integration check, whose command carries `--force-with-lease` because a rebase on `master` after the early push rewrites the branch; the lease is the last pushed commit, which nobody else pushes to. A red Early CI or Integration run is fixed on the branch and the fix is pushed again with the same command as the run it replaces (the Integration check's command once the branch has been rebased), each extra push recorded in the ledger with its reason; nothing else is pushed. A push to `feat/**` starts `ci.yml` itself, so the Early CI run is the push run, watched with `tools/ci-wait.sh`; no workflow dispatch is made. `master` and tags are never pushed.
````

## A5 — Header
Reason: Task 1's test expects one problem for a removed health check and for a string port, which C2 as written does not guarantee.
Cost if wrong: none; it states what the test already pins.
### Old
````text
A top-level `volumes` key that is not empty is the problem `compose.yml: declares named volumes`. A service whose `darkraise.provider` label is missing gets `label darkraise.provider is missing` and neither `unknown provider` nor the data directory rule.
````
### New
````text
A top-level `volumes` key that is not empty is the problem `compose.yml: declares named volumes`. A service whose `darkraise.provider` label is missing gets `label darkraise.provider is missing` and neither `unknown provider` nor the data directory rule. A service with no `healthcheck.test` gets `has no health check` and neither the `127.0.0.1` rule nor the `start_period` rule. The `host_ip` and `published` rules apply only to `ports` entries that are objects; an entry that is not an object gets `port is not in the long form` alone.
````
