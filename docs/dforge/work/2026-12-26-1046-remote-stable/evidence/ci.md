# CI, gates, scripts and the draft's conflicts

"Draft" is 2bb72eac8. W = `.github/workflows/portable-tests.yml`, TW = `tools/tests/test_workflows.py`, SC = `tools/tests/test_remote_ci_scope.py`, QA = `tools/tests/test_remote_test_servers_qa_acceptance.py`. "Tried" = Python tool tests run on the merged tree in a scratch folder.

## Faults

- **C-1 High.** The draft's job `remote-sample` has `if: inputs.remote && inputs.only == ''`. A push to `feat/remote*` now passes `only: remote`, so **the sample would run in no push run**. The merge shows no conflict there and SC stays green (tried); only `RemoteSampleJobTests.test_it_runs_where_the_remote_job_runs` is red. Mend: the condition of `remote`, W:1424: `${{ inputs.remote && (inputs.only == '' || inputs.only == 'remote') }}`.
- **C-2 Medium.** Contract rule 36 (the marking goes) misses places, so its own check `git grep -l DRREMOTE001 -- . ':!docs/dforge'` stays red: `tests/Darkraise.Remote.Dev/Darkraise.Remote.Dev.csproj:22`, `tests/Darkraise.Tests/Remote/CoreTestsPartsTests.cs:131`, `Guards/RemoteSurfaceRules.cs`, `src/Darkraise/Remote/CLAUDE.md:7`, and part 10's `Darkraise.Win32UI.Remote.Dev`. The id is in 355 `.cs` files of the module and 51 of `tests/Darkraise.Remote.Testing`.
- **C-3 Medium.** The job's two steps may take 8 + 5 minutes, the job 12: a hang loses the report. Mend: publish 7, run 4, job 15 (nothing is raised, the job is new; 15 is the default of `job_times.py` and SC).
- **C-4 Medium.** The draft's publish lacks `RunAnalyzers: false` and `DOTNET_TieredPGO: 0` (`Darkraise.dll` compiles in 140 s without, 47 s with both, by the CI plan) and deletes the image's .NET (up to 46 s) where today's jobs move it; for that `RemoteSampleJobTests.test_its_steps_and_their_bounds` is red (tried). Mend: take both; `test-remote` still analyzes the sample, because `Darkraise.Tests.csproj` builds it.
- **C-5 Medium.** Two lists of benchmark ids are outside the push run: `test_bench_run.py` (`REST` of `tool-tests.py`) and A13 of `register-sweep-2.acceptance.cs` (namespace `Darkraise.Tests.Acceptance`, not in `test-remote`). A forgotten one is red only in gate 20, and `remote-check.sh` and `before_push.sh` run no list of ids at all. Mend: this part's `before_push.sh` adds `Benchmarks` and `RegisterSweep2`, and `rest=true` is started with the push that brings the rows.
- **C-6 Medium.** Contract rule 37 dispatches `nightly.yml` after the unmarking, "20 at a time". Today it is 8 at a time, about 10 hours for all 71 targets, and plans 9 and 10 leave gates 4, 6 and 13 to the programme's last branch. Still true: the commit voids the ledger lines of all 14 `fuzz.remote-*` targets. Mend: no campaign here, say it in the report.
- **C-7 Low.** `sample.py` allows 180 s a server, one after another: 540 s for three, the step has 300. Mend: the servers side by side, output in order.
- **C-8 Low.** Contract rule 40 and the draft write into the root `CLAUDE.md`, now a small map; a guide holds 20,000 bytes (`test_guides.py`). See section 1.
- **C-9 Low.** `publish.yml` never passes `remote`: on `master` neither server tests nor sample run. `docs/guides/ci.md` should say it.

## 1. Conflicts

`git merge-tree --write-tree --merge-base=2bb72eac8~1 HEAD 2bb72eac8`: three files, the other 23 merge.

| File | Today / draft | Solve |
|---|---|---|
| W:11-15 and 45-48, comments | explain `only`, new limits / name `remote-sample`, old limits | today's text, `remote-sample` beside `remote` |
| `CLAUDE.md` | small map / 5 changes in the big file | today's whole. The 3 commands to `docs/guides/commands.md:43` (13,934 bytes now), the job to `docs/guides/ci.md` (15,840; "nine jobs" goes up), the project to `docs/guides/projects.md:33`, its name to the root's `In samples/` |
| `test_nightly_sweep.py`, `test_a_sweep_call_runs_only_its_leg` | `workflow_dispatch`, `["remote"]` / `push`, `["remote", "remote-sample"]` | today's event and comment, the draft's names |

Merged but wrong: C-1, C-4. With both mended exactly two tests are red and must change (tried): SC `RemotePushTests.test_a_push_to_a_remote_branch_runs_the_short_set`, `.test_the_job_limits_of_the_short_set`.

## 2. The push run

Minutes from the papers: run 51891301684, part 9's last push (its Log has the time at 1.6; I divided). * = run 51836581828, older.

| Job | Limit | Measured | At 1.6 |
|---|---|---|---|
| `remote` | 20 | 7.3 (8.2 with images to build) | 11.7 (13.2) |
| `aot-app` | 15 | 8.1 | **13.0**, the least room |
| `test-remote` | 15 | 6.4 | 10.2 |
| `framework-aot` ssh / remote / others | 15 | 2.7 / 2.3 / 4.9 | 4.3 / 3.7 / 7.9 |
| its longest step | 8 | 2.9 | 4.6 |
| `framework-jit` *, `tools` * | 15 | 5.0, 3.0 | 8.0, 4.8 |
| `remote-windows`, two legs (part 10) | 15 | not built, aim 9 | - |
| `remote-sample` (this part) | 15 | **my estimate** 4, first push 6 | 6.5, 10 |

- The draft adds this one job, with no measured second in its papers. `test-remote` also builds the sample and runs `RemoteSampleTests`.
- **Keep it a job of its own.** Inside `remote` it would make about 16.5 of 20 at 1.6, more on a first push, with no room for new server tests. Beside the others it lengthens nothing.
- No split is needed; `aot-app` has 1.2 measured minutes left, and more needs its two instruction sets as a matrix.
- **Benchmarks: no step in a push run,** and the draft adds none. Job `bench`, `ci.yml:541`, 45 minutes, by dispatch alone. From the pushed head, in the background, one after the other (two at once can end in exit 2):
  - `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.sftp-*'`
  - `tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.connect-*,remote.keystroke,remote.channels,remote.rekey-*'`
- The contract guesses 20 minutes for all eleven rows; SFTP moves 240 GiB, hence two dispatches. `results.jsonl` has no `remote.` line: **today's two connect rows have no kept run**, and by the old plan the OpenSSH reference was never built. Dispatch `remote.connect-*` early. To keep a run (artifact `bench-report`): `python3 tools/benchmarks/run.py ledger <report.json> tests/Darkraise.Benchmarks/results.jsonl`. A missed bar leaves the run green.

## 3. Tests that pin, to change in the same commit

- The job: SC `REMOTE` (line 18), `.test_the_builds_of_the_short_set_run_without_the_tiered_profile_and_the_tests_with_it` (list of jobs; count 6 becomes 7), `.test_only_the_native_publishes_skip_the_analyzers` (`"remote-sample": 1`); TW `WorkflowTests.test_push_run_fetches_the_commit_gate`, `RemoteServersTests.test_remote_runs_only_on_remote_refs`, `RemoteSampleJobTests` (new); `test_nightly_sweep.py`. `DARKRAISE_REMOTE_SERVERS` and `_REQUIRE` may not occur in the job, comments included: QA `A16Workflows.test_a16_the_remote_tests_steps_and_the_two_variables` counts them.
- Benchmark ids: `BenchCommandTests.List_prints_the_row_ids`; `BenchRowsTests.cs:344` (68 becomes 77); `a2_list_prints_exactly_the_registrys_ids` in `DataBenchmarkRows.acceptance.cs`; A13 in `register-sweep-2.acceptance.cs`; `REMOTE_ROWS`, `test_data_benchmark_rows_acceptance.py:54`; `SshRowTests`, `test_bench_run.py`. The draft has all six.
- A new tool test file runs in the push run unless `REST` of `tool-tests.py` and `REST_FILES` of SC name it: leave `test_remote_sample.py` out of both.

## 4. Scripts

- `tools/remote-check.sh [text]... | --list`: module and tests as one program, with the analyzers, no Timing; 43 to 48 s, 17 s when nothing compiles. Exit 0, 1, 2 bad arguments, 75 nothing was run. **Not** in it: the sample, the benchmarks, xUnit guards, native builds. Part 10 adds `--windows`.
- `tools/dq/dq [--limit S] [--builds] COMMAND...`: one heavy command at a time; default limit 540 s, waits 420 s. Exit 75 or 76 nothing was run, 124 over the limit.
- `tools/ci-wait.sh [--until-started] [--event push|workflow_dispatch] [--run ID] [SHA]`: only with `--event push` on `feat/remote*` it cancels, at 30 minutes. Exit 0, 1 red or late, 2 no run or bad usage.
- `tools/ci-dispatch.sh [--expect-step NAME]... INPUT=VALUE...`: HEAD must be origin's branch; waits, never cancels; 1 when a named step succeeded in no job.
- `tools/tool-tests.py [--jobs N] [--part all|remote|rest] [FILE ...]`: a process a file; `--part` or FILE, not both.
- `before_push.sh [servers|guards]` (part 8's `evidence/`): through `dq`, 900 s a command. `servers` builds `RemoteServerTestsOnly`; `guards` runs the three test programs with `Remote`, `Imaging.Tests.Fuzzing`, `FuzzHarnessAcceptance`, no Timing. No native publish.
- `job_times.py RUN_ID [--measured]` (`2026-12-25-2243-remote-ci-time/evidence/`): exit 1 when a job is not green, the run passed 30 minutes, or at 1.6 a job or a long step of `framework-aot` passes its limit or the longest chain 25. `--measured` for dispatches.
- **Not on the Windows PC:** `test_bench_openssh` (`/proc`), most of `test_bench_run` ("Windows is not Linux", tried), `test_tool_tests` (`python3`), 4 of 16 in `test_remote_sample`, and `tool-tests-windows-baseline.txt` (318 lines, `test_ci_wait` among them), most for want of `bash`, which `gitbash_tests.py MODULE...` beside that file lends. The workflow tests of section 3 run here in 2 s.

## 5. Gates

| Gate | Command, time |
|---|---|
| 2, 3, 12 | the `bash -c '…'` line of part 9's Gates; 10 s |
| 11, if a file of `docs/dforge/specs` changes | `python tools/gates/start_gate.py`; 5 s; red in part 9 by two guides of others |
| 5, 15, 16 | `tools/ci-wait.sh --event push '@{u}'`; part 9's runs took 8 to 28 minutes with the queue |
| 20 | `tools/ci-dispatch.sh --expect-step "Data runs agree" --expect-step "Webview tests (JIT)" rest=true`; 11 to 24 min |
| 7, 8, 19 | review; 8 wants a README section for each new public entry point |
| others | 1, 14 red until landing; 4, 6, 13: C-6; 9, 17 do not apply; 18 by path only |

**No gate asks for a benchmark run, the sample or the unmarking;** the plan has to. For the unmarked Windows half: `gh workflow run ci.yml --ref feat/remote-stable -f windows=true` once (55 minutes).

**Gate 19** ends today (`gates.md:334`): "…that it references no other Remote namespace, and its `[Experimental("DRREMOTE001")]` attribute; a clause with…". Part 10 makes it "no other Remote namespace but the root" and adds `src/Darkraise.Win32UI/Platform/Windows/Remote/` to `Paths`, `Applies` and the clause. This part takes out the attribute alone, word for word in three places: `gates.md`, `GATE_19` of `test_remote_gates_acceptance.py:43`, QA `A18Gates.test_a18_the_gates_in_order_the_nineteenth_remote_review`.

## 6. The floor of the server tests

248, in five places: W:1541, W:1553, TW:2465 (`REMOTE_FILTER`), QA:1506 (docstring), QA:1511; raised to the count of a green run. Each new **theory** also moves `BehaviourTests = 91`, `tests/Darkraise.Core.Tests/Remote/remote-test-servers.acceptance.cs:18-19`. The sample adds none.

## 7. Files shared, by the plans of parts 10 and 12

- **Part 10:** W, TW, SC, `docs/guides/{ci,commands,projects}.md`, root `CLAUDE.md`, `gates.md` with the two tests of gate 19, both READMEs, the `CLAUDE.md` of Remote and Win32UI, `CHANGELOG.md`, §4.2 of the spec, `design.md`, `Darkraise.Remote.{Dev,Testing}.csproj`, `Darkraise.Win32UI.Tests.csproj`, `tools/remote-check.sh`, `RemoteReadmeTests`; its new types, which this part unmarks; `RemoteMarkingTests`, which turns round.
- **Part 12:** the `framework-*` jobs of W with their pins, `CHANGELOG.md`, `docs/guides/{commands,projects,samples}.md`, `src/Darkraise/{README,CLAUDE}.md`, `Darkraise.csproj`, `register.json`, root `CLAUDE.md`, `design.md`.

## Not settled by reading

- The sample's times, and whether it publishes without a warning: the first push. Whether the rows fit 45 minutes: the dispatches.
- Step times of run 51891301684: `gh`. In this checkout `origin` is no GitHub address and there is no local `master`, so `gh` and gates 3 and 12 fail (tried).

## Not read

Most of `ci.yml`, the draft's C#, part 12's contract.
