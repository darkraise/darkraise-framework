# CI on ghr for feature branches — design

**Written 2026-11-25.** M1 epic #2 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R8). darkraise-framework at `9a3eb53b`.

**Execution strategy:** sequential — inline execution; one plan on `feat/ci-ghr`, each task verified by a push.

**Depth:** light — approach,asked

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-25).

1. **Process.** "Full dforge flow".
2. **Does a ghr pool exist for this repository (label `darkraise-linux`)?** Answer: **"exist and online"**.
3. **Windows and macOS legs, with hosted runners refused for billing.** Answer: **"Linux-only for now"**; asked what
   happens to those legs, **"Manual dispatch only"**: off the push trigger, kept behind `workflow_dispatch` for when
   billing returns.
4. **Pushing master.** Answer: **"You may push master"**, for this epic.
5. **Approach.** Asked: pin every push-triggered job to the pool, keep the selector and hosted fallback, or pin plus a
   manual hosted Linux leg. Answer: **"Pin to pool"**: delete `tools/select-runner.sh` and `runner-probe.yml`; a
   job waits in the queue while the pool is down instead of falling back.
6. **Local compile for iteration** (left open by the programme spec, §10). Answer: **"CI only"**: no build or test
   on the dev host; each TDD cycle is a push and a pool job. This replaces the codec-architecture plan's ruling
   ("CI skipped while GitHub billing blocks hosted jobs; every Task check runs locally instead"), which existed only
   because no CI could run.
7. **Per-suite reporting (R8).** Answer: **"Job summary"**: a step parses the TRX and writes a per-suite table to the
   job summary; failed test names go to the log as well. No TRX artifact.

8. **A8, an unfixable baseline failure.** Answer: **"Right: fix all"**: no quarantine trait.

Finish: merge

Worktree: worktree

Early CI: not asked. This epic's only verification is a pushed run, so every task pushes `feat/ci-ghr` (consented by
Decision 4 and programme spec §5.3).

## 1. Goal and scope

R8: pushing a feature branch runs the portable build and test suite on the ghr pool and reports per-suite results.
Win32UI stays on Windows CI, which for now means a manual dispatch (Decision 3).

In scope: `ci.yml`, `portable-tests.yml`, the call in `publish.yml`, a TRX summary script, deleting the selector and
probe, making the pool run green on master, measuring queue time, and the framework `CLAUDE.md` lines that describe CI.

Out of scope: the homelab side of ghr (registration, pool size, the runner image), owned by the owner; the LFS corpus
on CI (R9's epic); publishing (`publish.yml`'s Windows `publish` job stays hosted and stays blocked until billing
returns); making Windows or macOS run automatically.

## 2. Where it stands (checked 2026-11-25)

- No framework job has ever run on the pool. Every job of the codec-architecture runs (45352308093, 45354288479,
  45357209210, 45376111054) ran on `GitHub Actions <n>` hosted runners (`gh api …/runs/<id>/jobs`, `runner_name`).
- `tools/select-runner.sh` dispatches `runner-probe.yml`, which GitHub answers with 404 because the file is not on
  `origin/master` (local `master` is 57 commits ahead). So the selector always chose hosted.
- Since 2026-11-24 ~11:00 UTC every hosted job, the selector's included, is refused: "The job was not started because
  recent account payments have failed or your spending limit needs to be increased".
- The local portable suite (Release, `--filter-not-trait Category=Timing --filter-not-trait Category=Corpus`) has a
  baseline of failing tests recorded in the codec-architecture progress file: `GitDiffTests`, `ColorRows` MaxAndMin,
  `RestClient` DefaultTimeout (two), `AnimCorpusIndex` and `GitInteractiveRebaseTests` (git 2.47.3 todo text); the
  last local run on `37480951` had 5 failures out of 9410.

## 3. Design

### 3.1 Triggers

`ci.yml` runs on `push` to `feat/**` and on `workflow_dispatch`. The `pull_request` trigger is removed. A same-repo
pull request would run the same commit a second time on a one-job pool. A fork's pull request must never reach the
homelab, and hosted runners cannot take it.

A `concurrency` group per ref and event (`ci-${{ github.ref }}-${{ github.event_name }}`) with
`cancel-in-progress: true`: a newer push to the same branch cancels the push run in flight, because the pool takes
one job at a time and a superseded commit's result is worthless; a push never cancels a manual dispatch.

`workflow_dispatch` takes two boolean inputs, `windows` and `macos`, both default `false`. GitHub offers the button only
once `ci.yml` with these inputs is on the default branch, which is why master is pushed at the end of this epic
(Decision 4).

### 3.2 Jobs

- **`portable`** (always): `runs-on: [self-hosted, homelab, darkraise-linux]`, through `portable-tests.yml`. Steps:
  checkout (no LFS); **host check**: print hostname, kernel, the job cgroup's `cpu.max` and `memory.max`, then fail
  when the workspace has under 10 GB free (the rule `runner-probe.yml` held); **.NET setup** from a local composite
  action that installs SDK line `10.0.x` into the runner's shared `DOTNET_INSTALL_DIR` when it is writable and into
  `$RUNNER_TEMP/dotnet` otherwise, because the ghr tool cache is read-only to jobs (darkcloud's
  `.github/actions/setup-dotnet` faced the same constraint); **build** `tests/Darkraise.Tests` in Release with `-m:2`;
  **test** as today (`--filter-not-trait Category=Timing --filter-not-trait Category=Corpus`,
  `--minimum-expected-tests 4000`, `--timeout 3600s`, `--report-trx`); **summary** under `if: always()` (§3.3);
  `dotnet build-server shutdown` under `if: always()`. `timeout-minutes: 90`, as today.
- **`windows`** (`workflow_dispatch` with `windows: true` only): today's `build-test` job unchanged, on
  `windows-latest`, followed by the same summary step over its TRX directories.
- **`macos`** (`workflow_dispatch` with `macos: true` only): today's macOS matrix entry of `portable-tests.yml`.

`portable-tests.yml` becomes the reusable workflow for the portable suite: an input `macos` (default `false`) adds the
macOS leg; the Linux leg always runs on the pool. The `linux-runner` input is removed. `publish.yml` calls it with
`macos: true`, so a release still gates on both operating systems once billing returns.

Deleted: `tools/select-runner.sh`, `.github/workflows/runner-probe.yml`, the `runner` job.

### 3.3 Per-suite summary

`tools/ci-summary.py` (Python 3 standard library only) takes TRX directories, one per suite
(`--suite core=test-results/core …`), and appends Markdown to `$GITHUB_STEP_SUMMARY`:

- one table row per suite: total, passed, failed, skipped, duration;
- under it, each failed test's full name and the first line of its message, up to 50 per suite, and the 10 slowest
  tests;
- the job's queue time (job `created_at` to `started_at`, read from
  `GET /repos/{repo}/actions/runs/{run_id}/jobs` with `GITHUB_TOKEN`) and its run time so far. When the API call fails,
  the line says "queue time: unknown" and the step still succeeds.

It prints the failed names to the log too, and exits 0 whatever the results: the test step's own exit code fails the
job. A suite directory with no TRX produces a row reading "no results", which is how a build failure or a crashed test
host shows up.

### 3.4 Green on master

R8 is worth something only when the pool run on master is green, so the epic ends with the baseline gone. The plan's
first pool run on `feat/ci-ghr` lists the pool's own failures, which may differ from the dev host's. Each failure is
then fixed: test or environment drift (an assertion on git's output text, a timeout tuned to a dev machine) is
corrected in the test, a real defect in the code. None is quarantined (owner, A8, 2026-11-25).

### 3.5 Queue time and pool size

The programme spec (§10) assigns this epic to measure queue time and size the pool. Every summary carries its job's
queue time. At the end of the epic, `docs/dforge/records/2026-11-25-ci-on-ghr/queue-times.md` lists each pool run of
the epic (run id, queue time, run duration) and recommends a pool size for parallel tracks. Changing the pool is the
owner's.

### 3.6 Push and merge

Tasks push `feat/ci-ghr` (from its worktree `../darkraise-framework-ci-ghr`, programme spec §7) and read the run with
`gh run view`. After the final review the branch merges into `master` in the primary checkout, and `master` is pushed
once (Decision 4). That push carries the 57 unpushed commits, codec architecture included, and starts `publish.yml`:
its portable gate runs on the pool, and its hosted `publish` job is refused for billing, so no package is published.
The framework hook that denies `git push` is passed with `ALLOW_PUSH=1` under that authorization.

### 3.7 Documentation

Framework `CLAUDE.md`: a CI paragraph saying pushes to `feat/**` run the portable suite on the pool, Windows and macOS
run only through the dispatch inputs, and no build or test runs on the dev host (Decision 6). The comments at the top of
`ci.yml` and `portable-tests.yml` say the same.

### 3.8 Register follow-ups

Codec-architecture row #3 (Windows and macOS legs never ran) stays open: after this epic it is closed by one manual
dispatch with both inputs once billing returns. Its note records that.

## Acceptance

A1. [test, high] A push to a `feat/**` branch starts a run whose `portable` job runs on a runner labelled `self-hosted`, `homelab` and `darkraise-linux`, and the job builds and runs the portable suite with the Timing and Corpus traits excluded.
A2. [test, neg, high] A push-triggered run contains no job on a GitHub-hosted runner: no runner selection job, no Windows job, no macOS job; `tools/select-runner.sh` and `runner-probe.yml` no longer exist.
A3. [test, high] The job summary of every portable run, passing or failing, shows one row per suite with total, passed, failed and skipped counts and the duration, the failed tests' names, the 10 slowest tests, and the job's queue time (or "queue time: unknown" when the API call failed).
A4. [test, neg, high] A suite whose test step produced no TRX shows "no results" in the summary and the job fails; the summary step itself never turns a failing run green or a passing run red.
A5. [test, high] Dispatching `ci.yml` with `windows: true` runs the core, Win32UI and editor suites on `windows-latest`; with `macos: true` it runs the portable suite on `macos-latest`; with neither, only the pool job runs.
A6. [test, neg, high] A host check that finds under 10 GB free in the workspace fails the job before the build, naming the free space it found.
A7. [test, high] A second push to the same branch while a push-triggered run is in progress cancels that run; it does not cancel a dispatched run on the same branch.
A8. [test, confirmed] On the merged `master`, the pool's portable run passes with zero failed tests; every baseline failure is fixed, none is quarantined or excluded by a new trait.
A9. [test, neg, high] A `pull_request` event, from a fork or not, starts no job of `ci.yml`.
A10. [test, high] `publish.yml`'s portable gate runs its Linux leg on the pool and its macOS leg on `macos-latest`.
A11. [demo, high] `docs/dforge/records/2026-11-25-ci-on-ghr/queue-times.md` lists every pool run of the epic with its queue time and duration, and recommends a pool size.

## Riskiest assumption

That a job labelled `[self-hosted, homelab, darkraise-linux]` for this repository is picked up by the ghr pool, and
that the runner can install and run .NET 10 there. Evidence: the owner says the pool exists and is online (Decision
2). Against it: no framework job has ever run on the pool, and darkcloud's own pool has left every probe unanswered
since 2026-11-12 (`gh run list --workflow "Runner probe"` in darkcloud, 2026-11-25). Unverified: the plan's first
task verifies it with a push whose only job is the pool leg, before anything else is built.
