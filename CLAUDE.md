# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build Commands

```bash
tools/build.sh [project|solution]        # dotnet build; diagnostics printed once (MSBuild double-emits), errors never filtered
tools/test.sh [--project core|win32ui|editor|all] [text] [--shard <namespace>] [--exclude-trait Name=Value] [-c Debug|Release] [--no-build] [--timeout <seconds>] [--trx <dir>] [--junit <dir>] [--raw]  # each suite's own test executable (Microsoft Testing Platform), a timeout per process; default core,win32ui (off Windows core alone, and win32ui and editor are refused); the editor runs one namespace per process, and core runs the engine's tests too (about 3 minutes in Debug: use a filter text while iterating); a full core run (no filter text, no `--no-build`) first pulls the commit gate's LFS objects and exits 1 naming the `git lfs pull --include` command when `tools/lfs-pointers.py` still finds pointer files, so on a checkout without LFS pass a filter text, and `--exclude-trait Category=Corpus` leaves out the classes that read the whole corpus; core runs three processes, `Darkraise.Tests`, `Darkraise.Acceptance.Tests` (with a filter text only when an alternative contains `acceptance`, any case) and `darkraise-core-tests` (each `FullyQualifiedName~` alternative of the filter text becomes a `--filter`, `--exclude-trait` a `--not-trait`); failures once; leftover test processes killed; on Linux outside CI it re-runs itself in a systemd scope capped at `MemoryMax=6G` and `CPUQuota=800%` (`DARKRAISE_TEST_CAPPED=1` when the caller already holds a cap)
tools/warnings.sh core|win32ui [--except] [path prefixes]  # distinct warnings under the strict analysis level, per rule, optionally only under (or outside) folder prefixes
tools/bench-imaging.sh [row ids] [--force-gate]  # the engine's benchmark rows in Release; gated only on the reference machine
tools/assets-sweep.sh manifest [--out FILE] [--ignore NAME]... [--parent DIR]... [ROOT]...  # the asset-viewer corpus tool: a local, never committed manifest (default artifacts/assets-manifest.tsv) of the in-scope asset files of project folders, with totals per format
tools/assets-sweep.sh sweep [--manifest FILE] [--formats a,b] [--timeout S] [--workers N] [--failures FILE]  # runs the manifest's files through their readers in child processes; counts per format, failures grouped by reason; exit 1 when a file crashed or hung a reader (tests/Darkraise.Assets.Sweep/README.md)
python3 tools/assets/fixtures.py [--encoded] [--check] [--out DIR]  # the asset-viewer fixtures of tests/assets/verification/fixtures (origin and licence per file in its fixtures.json); --check compares the committed byte-for-byte ones; --encoded also writes the jpg, ogg and mp3 ones (Pillow, soundfile)
python3 tools/assets/gltf_conformance.py [--fetch | --check]  # the glTF conformance set of tests/assets/verification/conformance/gltf (Khronos sample models at a pinned commit; source.json holds licence and SHA-256 per file); writes expected.json from the glTF JSON, never from the reader; --check compares both with the files
python3 tools/assets/glb_validate.py [DIR]  # GlbWriter's output checked by the Khronos glTF-Validator (pinned npm gltf-validator, installed on first use into artifacts/tools; needs Node.js): runs GlbRoundTripTests keeping their GLBs, or validates the GLBs in DIR; any error fails, warnings print; dev host only, not CI
tools/scenes.sh [scene ids] [--frames N] [--jit] [--out DIR] [--machine NAME] [--keep] [--budget] [--from FILE]  # Windows only except `--keep --from` and `--budget --from`: publishes `win32ui-scenes` with NativeAOT, runs the five fixed scenes in a real window and writes `scenes.json` and `scenes.txt` (default `artifacts/scenes`); `--keep` appends a whole default run to `tests/Darkraise.Win32UI.Scenes/results.jsonl` through `tools/scenes/keep.py`; `--budget` checks the run's report, or with `--from` a downloaded one on any system, against `tests/Darkraise.Win32UI.Scenes/budgets.json` through `tools/scenes/budget.py`
tools/capture.sh <page label|index>...   # Windows only: headless PNG of demo pages (--mode dark,light --preset glass); prints the file paths
tools/ci-capture.sh [--preset P] [--density D] [--state S] [--size WxH] [--out DIR] <page>... | --showcase  # from Linux: the captures dispatch on the pushed branch; downloads the dark and light PNGs and prints their paths; --size is the window size, as with capture.sh, and may exceed the runner's 1024x768 desktop (the PNG is the client area: 1400x900 gives 1384x892)
node tools/webview/reference.mjs [--check] [--page NAME.html]... [--screenshots DIR]  # Chrome's element boxes for the web renderer's pages (tests/assets/verification/webview; needs google-chrome); --check compares them with the committed references
tools/ci-dispatch.sh --expect-step "WebView pixel comparison" webview=true  # every static web page captured by the NativeAOT viewer on windows-latest and compared with Chrome there (tools/webview/pixel_compare.py); artifact webview-pixels
tools/app.sh demo|modder start|stop|log  # run the Win32UI demo or the modder with a recorded PID
python3 tools/data/servers.py up|down|list [--project NAME] [--out FILE] [SERVICE...]  # start or stop the PostgreSQL, MySQL and SQL Server test containers of tools/data/compose.yml; up prints the servers file's path
python3 tools/data/servers.py native-up|native-down --out FILE [--bin DIR] [--timeout S]  # a throwaway PostgreSQL cluster from installed binaries (--bin, else PGBIN) in FILE.cluster, never the installed server; native-up writes the servers file, native-down stops the cluster and any native MySQL server and deletes them, their certificates and the file
python3 tools/data/servers.py native-up --provider mysql --version 8.4 --zip ZIP --out FILE [--timeout S]  # a throwaway mysqld from the noinstall zip tools/data/mysql/windows-8.4.json pins (SHA-256 checked) in FILE.mysql, a process and never a service; its entry joins the servers file (the Windows dispatch, beside the cluster)
python3 tools/data/servers.py connection --out FILE [--database NAME] [--role NAME] <id>  # one server of a servers file as a connection string (validated against the test CA); --role admin is the SQL Server login that may create databases
python3 tools/data/servers.py database-absent --out FILE --database NAME <id>  # exit 0 when a MySQL or SQL Server server (Compose or native) holds no database of the name
DARKRAISE_DATA_SERVERS=<that path> dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --filter-trait "Category=Database"
tools/data/load_run.sh [--quota PERCENT] [--runs N] [--servers FILE] [--no-build] [--timeout S]  # Linux: the data tests of both xUnit assemblies in Release under a CPU quota (default 100, one CPU), one process at a time; prints each process's counts, time and memory peak, then its failures; logs in artifacts/load
dotnet tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests.dll [--filter TEXT] [--trait N=V] [--not-trait N=V] [--workers N] [--test-timeout S] [--shard I/N] [--journal FILE] [--junit FILE] [--list-tests [json]] [--minimum-expected-tests N] [--results-directory <absolute dir>] [--report-trx [--report-trx-filename NAME]] [--report-from JOURNAL]  # the core suite's portable tests on Darkraise.Testing (every area but Imaging, Data, Api, Aot, Benchmarks, DontStarve and the reflection guards), run through the Microsoft Testing Platform adapter (build the project first); `dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` takes the same options, plus `--coverage --coverage-output-format cobertura --coverage-output FILE` under the JIT; exit codes (8 none ran, 10 a session failure) and the journal: src/Darkraise.Testing/README.md §Platform
dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o <dir>  # the same host with NativeAOT, under the memory cap; a trim or AOT warning fails it; <dir>/darkraise-core-tests takes the same options
timeout 3000 python3 tools/testing/compare.py [--runs N] [--only synthetic|slice] [--keep DIR]  # the framework's JIT and NativeAOT hosts against xUnit on 20,000 empty tests and on the IO and Text slice; exits 1 when a ratio gate fails (dev host only, run it under the memory cap)
dotnet publish tests/Darkraise.Data.AotTests/Darkraise.Data.AotTests.csproj -c Release -r linux-x64 -o <dir>  # the NativeAOT data test app; a trim or AOT warning fails the publish
DARKRAISE_DATA_SERVERS=<that path> <dir>/darkraise-data-tests [--results FILE] [--minimum-expected-tests N]  # the behaviour suite as a native binary; no variable set: 19 passed server-less rows and two skipped results, exit 0; publish it with `-p:DataDrivers=postgres|mysql|sqlserver|sqlite` for one driver alone, and set DARKRAISE_DATA_DRIVERS=<names> to leave the other drivers' server-less checks out of a build that holds them
DARKRAISE_SQLITE3=$(python3 tools/data/sqlite_reference.py fetch)  # the pinned reference sqlite3 (tools/data/sqlite/reference.json, SHA3-256 checked, installed into artifacts/tools), which the Category=SqliteReference tests run; unset, they skip
python3 tools/data/sqlite/fixtures.py [--check] [--out DIR]  # the SQLite engine's fixture databases, written by Python's sqlite3 module with the rows it reads back; --check regenerates them and compares rows and structure
dotnet publish samples/Darkraise.Data.Sample/Darkraise.Data.Sample.csproj -c Release -r linux-x64 -o <dir>  # the data sample with NativeAOT, under the memory cap; a trim or AOT warning fails it
DARKRAISE_SAMPLE_CONNECTION=<connection string> <dir>/darkraise-data-sample  # or --connection <string>; --provider mysql|sqlserver or DARKRAISE_SAMPLE_PROVIDER=mysql|sqlserver (default postgres); runs the eleven self-checking scenarios, prints ok or FAIL per scenario, exit 0 when all pass, 1 on a failure, 2 without a connection
pwsh -NoProfile -File tools/orphans.ps1  # list stray darkraise processes (-Kill only when the owner asks)
csharpier format <files>                 # standalone CLI (printWidth 130). NOT `dotnet csharpier`: no tool manifest, it fails and silently skips
tools/ci-dispatch.sh [--expect-step <name>]... <input>=<value>...  # dispatch ci.yml on the pushed branch at HEAD and wait for that run (refuses an unpushed HEAD or an ambiguous run); exits 1 unless every named step succeeded
export AOT_OUT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'  # NativeAOT publish of the check app
"$AOT_OUT/darkraise-aot" --expect v128 [--module PREFIX]...  # run it (the default build uses 128-bit paths only; the dev host and the hosted x64 runners have AVX2, which `-p:IlcInstructionSet=x86-64-v3` reaches); tests/Darkraise.AotTests/README.md
tools/gates/local_run.py run (--set push|sweep | --job NAME...) [--failed] [--lanes N] [--commit REV] [--tools ENVFILE]  # Linux: the Linux jobs of portable-tests.yml at a commit, on this machine, in detached worktrees and capped scopes (6 GB and 8 cores a lane, default two lanes); gates 5, 14, 15 and 16 accept its record in place of GitHub's Linux jobs (owner 2026-12-26), never of Windows, macOS or Arm; `show` lists what a commit still misses; logs in ~/.cache/darkraise-local-run/logs
tools/gates/*.py                         # merge-gate checks of docs/dforge/gates.md: conformance_pending.py (gate 3), fuzz_floor.py (gate 4), push_green.py (gate 5), start_gate.py (gate 11), ratchet_held.py (gate 12, rulings in ratchet-rulings.txt), scene_budgets.py (gate 13), sweep_green.py (gate 14)
python3 tools/tool-tests.py [--jobs N] [FILE ...]  # the Tool tests gate (16): each tools/tests/test*.py as its own process, N at a time (default min(cores, 8)); the files that build .NET (SERIAL) run one at a time in one lane
python3 tools/lfs-pointers.py [--root DIR] (--gate G)...  # the files under a gate's LFS asset globs that are still pointers; exit 0 none, 1 any, 2 bad arguments
```

Raw equivalents: `dotnet build "Darkraise Framework.slnx"`, `dotnet test --project tests/Darkraise.Tests/Darkraise.Tests.csproj` and `dotnet test --project tests/Darkraise.Acceptance.Tests/Darkraise.Acceptance.Tests.csproj` (portable core), `dotnet test --project tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj` (Win32UI, Automation, generators). The root `global.json` selects the Microsoft Testing Platform runner; test options follow a literal `--`, as in `-- --filter "FullyQualifiedName~Html"`.
Prefer the scripts: they encode the gotchas listed under "Testing & Build Gotchas".

## CI

Every job runs on a GitHub-hosted runner (the repository is public; the self-hosted ghr pool was retired 2026-12-05). A push to `feat/**` or `auto/**` starts the push run: the portable suite on `ubuntu-24.04` as parallel jobs, each bounded at 12 minutes except `test`, `aot-framework`, `data-selection` and `tools` (15 minutes) (target: the whole run within 900 s), and the fixed scenes on `windows-latest` (so gate 5 covers the scenes job for every programme); a newer push to the same branch cancels its older run. The Windows suites (core, Win32UI, editor) and macOS run only from `ci.yml`'s `workflow_dispatch` inputs `windows` and `macos`; `publish.yml` gates master and tags on Linux and macOS. The push run proves the core and tool suites (gates 15 and 16, `CI: ci.yml`); the dev host runs focused checks only. Builds and test runs on the dev host run under the memory cap (`systemd-run --scope -p MemoryMax=6G -p CPUQuota=800%`, `-m:2` and an explicit timeout; `tools/test.sh` and `tools/build.sh` no longer shut the build server down, and in the primary checkout a session runs `dotnet build-server shutdown` once when it ends (a linked worktree leaves the shared compiler server to its idle timeout); `tools/test.sh` applies the cap itself, the full suite included, and every other build, publish or direct test executable is wrapped by hand); CI runs once per epic, pushed at its end (owner rule 2026-11-29); a `feat/**` push made mid-epic to run a captures dispatch is allowed, its push run is not the epic's gate run, and the next push cancels it. An epic merges through `docs/dforge/gates.md`, whose CI gates run on the pushed branch at its end. On the dev host, data work also runs the database containers (`tools/data/servers.py`).

The push run's Linux jobs (`portable-tests.yml`) each build what they need, run their own `Summary` step where they run a test suite (its log holds the per-suite results table) and fetch only the commit gate's LFS objects (the `storage: lfs` assets of `tests/assets/verification/register.json`, through `tools/lfs-include.py`). `tools` runs the Python tool tests in parallel (`Tool tests`, `python3 tools/tool-tests.py`). `test (<k>/6)` runs `Darkraise.Tests` and `Darkraise.Acceptance.Tests` in six namespace shards (`Test (<k>/6)`: `--filter-namespace` of each namespace and its children, the last shard `--filter-not-namespace` of the others, each with its own `--minimum-expected-tests`, Timing, Corpus, Database, ServingMemory, SqliteFaults and Webview excluded, `DARKRAISE_CONFORMANCE_GATES=commit`). `serving-memory` runs the `Category=ServingMemory` tests of both assemblies alone, bounded at 140 minutes (step `Serving memory tests`), in the nightly's corpus leg, a corpus dispatch and a dispatch without inputs, never in a push run. `sqlite-reference` installs the pinned `sqlite3` and runs the `Category=SqliteReference` and `Category=SqliteFaults` tests against it (step `SQLite reference and fault tests`, suite `sqlite-reference`); no other CI step runs the fault matrix. `aot-app` publishes the NativeAOT check app (step `Publish the AOT test app`) and runs it (`AOT tests (linux-x64)`, `--expect v128`), then publishes it again at `-p:IlcInstructionSet=x86-64-v3` and runs that build (`AOT tests (linux-x64, x86-64-v3)`, `--expect v128,v256`), and rebuilds `darkraise-aot`'s report from its `<results>.journal` when the app crashed. `aot-framework` builds `darkraise-core-tests` (`Build the framework tests`), runs it under the JIT through `dotnet test --project` (`Framework tests (JIT)`, suite `core-tests`), publishes it with NativeAOT (`Publish the framework tests`) and runs the binary (`Framework tests (linux-x64)`, suite `core-tests-aot`), each with `--not-trait Category=Timing`, `--not-trait Category=Webview` and `--minimum-expected-tests 7500`, the platform's TRX report (`--results-directory`, `--report-trx`) and a journal; `Framework runs agree` fails unless both runs have the same counts and both `--list-tests json` listings the same uids (`tools/ci-list-uids.py`), and `Rebuild reports from journals` writes the report of any host that crashed (`--report-from`). `framework-coverage` builds the framework tests again and runs the JIT host with `--coverage` (`Framework coverage`), failing unless its Cobertura report covers `src/Darkraise/`; it is a job of its own because a third run of the suite does not fit `aot-framework`'s 15 minutes. `webview` builds `darkraise-core-tests` and runs its `Category=Webview` tests (the `Css`, `Layout`, `Scripting` and `Web` namespaces; `WebviewTraitTests` holds the rule) under the JIT only (`Webview tests (JIT)`, suite `webview`), with no LFS fetch. `data-jit` and `data-aot` each run five legs (PostgreSQL 14 and 18, MySQL 8.4 and 9.7, SQL Server 2022, SQL Server 2025, and SQLite, which needs no server and runs the 13 server-less checks a build with that driver alone holds, picked from the full build by `DARKRAISE_DATA_DRIVERS`); a leg with servers starts its own servers with `tools/data/servers.py up` and stops them afterwards: `data-jit` runs the `Category=Database` tests of the full build as the suite `data`, and `data-aot` publishes the data test app (`tests/Darkraise.Data.AotTests`) with NativeAOT and that provider alone (`-p:DataDrivers=<provider>`) before its servers start and runs it as the suite `data-aot`; each leg uploads its results, and `data-agree` fails in its `Data runs agree` step unless the two runs of every leg have the same total and skipped counts (`tools/ci-summary.py --same-counts`). `publish.yml` runs the data tests too. `data-selection` publishes the data test app for the map, then with `-p:DataDrivers=postgres`, with `-p:DataDrivers=mysql`, with `-p:DataDrivers=sqlserver` and with `-p:DataDrivers=sqlite`, and fails in `Data driver selection` unless `tools/data/map_check.py` finds each single-driver build free of the other drivers' and providers' symbols. `data-sample` publishes the data sample (`Publish the data sample`), starts the six database servers, and runs the sample against each (`Data sample (linux-x64)`: each run must end on `11 scenarios passed` and leave no `darkraise_sample` database; the same step checks that the sample exits 2 with no connection and 1 on a closed port). The macOS job runs both core assemblies and the framework tests under the JIT (`dotnet test --project`). `tools/ci-wait.sh [--until-started] [--event <push|workflow_dispatch>] [--run <id>] [<sha>]` waits for a pushed commit's run and prints each job's conclusion, runner and labels.

The nightly sweep (`nightly.yml`, scheduled at 14:17 UTC, which GitHub starts six to seven hours late, and on `workflow_dispatch`, a read-only token) calls `ci.yml`, which takes its dispatch inputs through `workflow_call` too (every event test reads `github.event_name != 'push'`), with `corpus=true`, with `aot=true` (each with `sweep=true`), and once with `fuzz=<id>` and `fuzz_minutes=61` per fuzz target that `tools/fuzz/pick.py` chooses, 8 jobs at a time: each registered `fuzz.` target whose newest result at its current code (ledgers and the last 14 nightlies) is not a clean hour, and on the schedule also one seventh of all targets, so each still gets an hour a week; gates 4, 6 and 10 are its `Tier: sweep` gates, and gate 14 (`tools/gates/sweep_green.py`) holds a merge until the newest `master` nightly succeeded within 36 hours or a nightly dispatched on the branch succeeded at its head or at an ancestor since which only `docs/` and `tests/assets/verification/fuzz/` changed. GitHub starts a schedule or a dispatch only for a workflow file on `master`. The push run is a commit's run of the portable suite, so a `windows`, `macos`, `aot` or `corpus` dispatch runs its own jobs without the rest of that suite, and a dispatch without inputs runs all of it. The Windows dispatch is two jobs, `windows (core)` (the SQLite engine and core tests) and `windows (rest)` (Win32UI, the editor and the data tests with their servers); after a failure rerun only the red one (`gh run rerun <id> --failed`). The other `ci.yml` dispatch inputs: `aot=true` runs the NativeAOT check app on win-x64 (twice, the second with `-p:IlcInstructionSet=x86-64-v3` and `--expect v128,v256`), linux-arm64 and osx-arm64 on hosted runners, and each leg publishes and runs `darkraise-core-tests` natively (`Framework tests (<rid>)`). The Windows dispatch publishes the data test app and the sample for win-x64, runs the app with no server announced as the suite `data-aot-no-server`, then records the installed PostgreSQL 17 service's status and the hashes of its configuration files, and any installed MySQL service with its option file (`Installed server state`), starts a throwaway cluster from its binaries with `servers.py native-up` (`Start database server`) and MySQL 8.4 from the pinned zip, cached by `actions/cache`, with `servers.py native-up --provider mysql` (`Start MySQL server`), installs SQL Server 2022 Express from the pinned installer (`tools/data/sqlserver/windows-2022-express.json`) as the integrated instance `sqlserver-express` with `servers.py native-up --provider sqlserver` (`Start SQL Server Express`), runs the `Category=Database` tests and the app against the three (`DARKRAISE_DATA_REQUIRE=postgres-17,mysql-8.4,sqlserver-express`) as the suites `data` and `data-aot` (`Data runs agree`), runs the sample on all three (`Data sample (win-x64)`), stops all three (uninstalling Express) and fails in `Installed server unchanged` if a service or a configuration file changed. `references=<format>` generates a conformance corpus with its native reference on Linux and uploads artifact `conformance-<format>` (`<format>:verify` fails on any strict difference from the committed corpus). `corpus=true` runs the `corpus` job (90 minutes), which fetches every LFS asset, generates the nightly corpora, adds the `Category=Corpus` tests as their own suite (`Corpus tests`) and runs every conformance gate (`Conformance tests (every gate)`). `bench=true` runs only the bench job on `ubuntu-24.04` (refusing any other input), publishes `darkraise-bench` with NativeAOT, runs `tools/benchmarks/run.py` against its native references (libpng, `stb-resize` and `lcms2` for the `resample.*` and `colour.*` rows, which run in the `self` compare mode on corpora the job generates with `tools/benchmarks/resample_colour_corpus.py`, and `efcore-bench` for the data rows) and uploads artifact `bench-report`; `bench_rows=<ids or prefixes ending in *>` selects rows (empty runs all), and a selection with data rows starts only the database servers it needs in the bench job and stops them afterwards; kept baselines go to `tests/Darkraise.Benchmarks/results.jsonl`. `captures=<pages>` (labels or indexes, comma-separated, or `--showcase`) with `captures_args` (`--preset`, `--density`, `--state`, `--size`) runs the `captures` job on `windows-latest`, which renders them through `tools/capture.sh --mode dark,light` and uploads artifact `captures` (the PNGs, `manifest.tsv` and the capture logs); it may share a run with `windows`, `macos`, `aot` and `webview` only, a captures-only dispatch skips the portable suite, and `tools/ci-capture.sh` dispatches it and downloads the PNGs. `scenes=true` runs only the scenes job on `windows-latest` (refusing any other input), whose step `Fixed scenes` runs `tools/scenes.sh`, step `Scene budgets` checks the report against `budgets.json` (failing a dispatch over a ceiling, a warning only on a push; skipped when `scenes_args` is set), the job uploads artifact `scenes-report`, and step `Scenes summary` writes the counters and the budget verdict to the job summary; `scenes_args="<ids> --frames N"` narrows the run; kept baselines go to `tests/Darkraise.Win32UI.Scenes/results.jsonl` (`tools/scenes.sh --keep --from <report>`).

## Git Workflow

**Merge finished work to master before starting a new branch.** Before cutting a branch
for new work, check whether the current branch holds finished, unmerged commits. If it
does, ask the owner to merge it to `master` first — never cut the new branch off a stale
`master`. `darkraise-modder` consumes this repo through a source `ProjectReference` to its
worktree `../darkraise-framework-modder`, so a fix stranded on an unmerged branch there
silently disappears from the app the moment any other branch is checked out, and the bug it
fixed comes back.

**One worktree per project.** Several projects share this repository: the modder works in
`../darkraise-framework-modder`, and sourced, automator and darkminal in their own
`../darkraise-framework-*` worktrees. The primary checkout (`../darkraise-framework`) stays on
`master` and is only where branches are merged into `master`: never switch it to another
branch or cut a branch there, because that changes what the other projects see.
doment keeps one framework worktree inside each doment checkout, at `external/darkraise-framework`, managed by doment's `tools/framework.sh`.

**Data module and Entity Framework work has one worktree: `../darkraise-framework-ef`** (owner rule
2026-11-29). It covers `src/Darkraise/Data`, its test projects (`Darkraise.Data.*`, `tests/Darkraise.Tests/Data`),
`Darkraise.DataProvider.EFCore*` and `Darkraise.Jobs.EFCore`, and every plan and epic of the data programme. Never
create another worktree for this work, however the plan or skill would place it. Each epic is a `feat/data-<slug>`
branch cut in that worktree from a fresh `git switch --detach master`; after it is merged into `master` in the
primary checkout, the worktree goes back to `git switch --detach master` (a branch checked out there cannot be
deleted) and idles detached at `master` until the next epic.

## Standing Rules (owner decisions, not derivable from the code)

- **Commits are local only. The owner pushes.** A hook denies `git push`; prefix `ALLOW_PUSH=1` only when the owner asked for a push in this conversation. Exception (programme spec §5.3): a `feat/**` branch may be pushed for CI with `ALLOW_PUSH=1`; `master` and tags stay the owner's.
- **A framework plan's integration check is the Core suite gate's command** (`tools/test.sh --project core --exclude-trait Category=Corpus`, gate 15), and its `**CI:**` line names `ci.yml`, so dforge's `ci-run` marks the core and tool suites (gates 15 and 16) covered by the push run and neither runs on the dev host. No plan names a per-plan wrapper script as its integration check.
- **End of a plan or phase:** commit locally, keep the branch, no merge and no push unless told. Do not ask.
- **Start gate (framework R1):** before committing a framework improvement epic's spec, run `python3 tools/gates/start_gate.py --start`; on `merge master first`, merge `master` into the branch and run it again; on an `owned:` line, stop and ask the owner (the `owned:` check sees only earlier epics of the stack; gate 11 checks the epic's own changes at the merge). The commit that first adds the spec also writes its path into the epic's `Assigned` cell of the milestone register the roadmap names, because the gate judges only specs a committed register names. Right after that commit, run `python3 tools/gates/start_gate.py` and check that it counts the spec among `specs judged`; on a `spec` line for that spec, while the commit is the branch tip and unpushed, undo it with `git reset HEAD~1` (after a soft reset the staged spec makes git refuse the merge), merge `master`, re-add the files with `git add -f` and commit again. Run `--start` again before any amend or rebase that rewrites that commit, because the rewrite gives it a new committer time. A `spec` line that can no longer be repaired stops the session and goes to the owner, whose ruling is recorded in the epic's register row; there is no waiver file.
- **A visual change is looked at before it is reported done:** `tools/capture.sh --mode dark,light "<Page>"`, then open the PNGs; on the Linux host, `tools/ci-capture.sh "<Page>"` on the pushed `feat/**` branch (`ALLOW_PUSH=1`). "Fixed" without a capture is not fixed.
- **Every new control, variant, size or state ships with a demo entry** (`/demo-entry`): `samples/Darkraise.Win32UIDemo/Demos/*Demos.cs`, sections via `ComponentDemos.Section(heading, code, ...)` so each has the code popover.
- **Sample app names:** Theme Demo = `Darkraise.ThemeDemo` (WPF); Win32UI Demo = `Darkraise.Win32UIDemo`; Showcase = `Darkraise.Win32UIShowcase`; Automation Helper = `Darkraise.AutomationHelper`. "Demo app" alone means the Win32UI Demo.
- **The modder** (`../darkraise-modder`) references this repo through `../darkraise-framework-modder` (its `Directory.Build.props` and `scripts/framework-root.ps1`). Modder cross-repo work is a branch in that worktree, cut from a fresh `git switch --detach master`; the worktree idles detached at `master` between branches. Work done in any other checkout never reaches the modder's build until it is merged and the worktree is refreshed.
- **Waiting** on subagents or long commands: background task plus the Monitor tool. Never `sleep N && echo tick` loops.
- **Process control from Git Bash:** `taskkill /F` is unusable (MSYS rewrites `/F` into a path). Use `pwsh -NoProfile -Command "Stop-Process -Id <pid> -Force"`. Kill only PIDs you started; `tools/app.sh` records them.
- **Recovery:** `/resume` after a usage limit, crash or connection drop; `/pause` before a limit or a machine switch. State lives in `.superpowers/sdd/<plan>/progress.md`, and `docs/superpowers/` is git-ignored (tracked files were force-added; new ones need `git add -f`).
- **Plans are executed subagent-driven** (`/next-phase`); specs and plans are reviewed to convergence (`/self-review`) before execution.

## Testing & Build Gotchas

- **Tests never create a real popup or window HWND.** Use the `*ForTest` seams (`MarkOpenForTest`, `HwndFreeOpenForTest`, `AttachSubmenuForTest`, drive handlers directly). A live HWND on an xUnit worker thread has no message pump: it leaks a ghost window per test and has crashed the machine.
- **Exception (owner-approved 2026-10-05): Automation window tests.** `tests/Darkraise.Win32UI.Tests/Automation/Windows/PumpedTestWindow.cs` creates hidden, never-activated raw `CreateWindowExW` windows that its own message-pumping thread creates, destroys and joins in `Dispose`. Only test classes in the non-parallel collections `"AutomationWindows"` and `"InputSink"` may use it (`"InputSink"`: owner-approved 2026-12-23). A test whose calls would show the window creates it on a `PrivateDesktop`. No test creates an HWND outside the exceptions listed here.
- **Exception (owner-approved 2026-10-21): `TextareaImeTests`.** It creates a message-only parent window and an `EDIT` child inside each test method and destroys both in `finally` (asserting `DestroyWindow` succeeded), in a non-parallel collection.
- **Exception (owner-approved 2026-12-02): `ClipboardTests`' contention theory.** Its contender thread creates a message-only `Static` window, opens the clipboard with it (`OpenClipboard(NULL)` excludes no other thread of the same process), and destroys it in `finally`, inside the non-parallel `RealClipboard` collection.
- **Exception (owner-approved 2026-12-23): `Clipboard` calls.** Each call of the Automation `Clipboard` opens the clipboard with a message-only `STATIC` window of its own and destroys it before it returns. Only test classes in the non-parallel collections `"RealClipboard"`, `"InputSink"` and `"AutomationWindows"` may call the real clipboard.
- **Exception (owner-approved 2026-12-23): input dialogs on a `PrivateDesktop`.** `InputDialogTests` and `AutomationDialogTests` open the real input dialog on `tests/Darkraise.Win32UI.Tests/Automation/Support/PrivateDesktop.cs`, a desktop of the test's own that is never switched to, on a thread that ends with the dialog. Only test classes in the non-parallel collection `"AutomationWindows"` may do so.
- **Real input needs `DARKRAISE_REAL_INPUT=1`.** A test that moves the real pointer, presses real keys or covers the screen is a `[RealInputFact]` (`tests/Darkraise.Win32UI.Tests/Automation/Support/RealInput.cs`), skipped without the variable; in such a run any other test that reaches the real `InputSink` fails. The hosted runners set it; on a desktop someone works at, ask first.
- Theme tests need `[Collection("ThemeManager")]`; `ThemeManager.Initialize` does not fire `TokensChanged`.
- **Trust the test run, not the build summary.** The printed error list can omit CS1061-class errors, and MSBuild double-emits every diagnostic (raw counts are 2x). `tools/build.sh` deduplicates and never filters.
- Kill a running demo before rebuilding it: it locks the output DLL, the copy fails silently and the stale binary keeps running.
- `tools/test.sh` and `tools/build.sh` no longer shut the build server down, and linked worktrees share the C# compiler server (`-nodeReuse:false` keeps MSBuild nodes per build). In the primary checkout a session runs `dotnet build-server shutdown` once when it ends (`tools/session-end.sh`); in a linked worktree that hook shuts nothing down, because siblings share the server, so the compiler server stays up until its idle timeout.
- Suite size is ~149,000 tests across four hosts (core 118,297 on xUnit, the six `test` shards of the push run, which leave out the Timing, Corpus, Database, ServingMemory, SqliteFaults and Webview tests, and 9,105 in `darkraise-core-tests`, 987 of them Webview, Win32UI 17,228, editor 4,636 in 11 shards; the core counts from a local run of 2026-12-30, the others from CI of 2026-12-22); the data behaviour suite is 698 xUnit results against PostgreSQL 14 and 18, 640 against MySQL 8.4 and 9.7 and 315 against one SQL Server version (979 against one PostgreSQL server, MySQL 8.4 and SQL Server Express, the Windows dispatch's set), and the same counts in the NativeAOT app `darkraise-data-tests`, built with that provider alone; a server-less check that needs the PostgreSQL provider is left out where only other providers' servers are announced; run `--project all` in the background with a timeout, and a namespace filter while iterating.
- **One framework per project.** A project runs on xUnit or on `Darkraise.Testing`, never both: the names are the same (`Assert`, `Fact`, `TestContext`), so a file of `tests/Darkraise.Tests` never writes `using Darkraise.Testing;` (its framework tests alias the root-namespace types). The runner never sets the culture, as xUnit does not; a test sees the culture its process started with.
- **The four xUnit suites are Microsoft Testing Platform executables** (xUnit v3): `tools/test.sh` runs `tests/<Suite>/bin/<Configuration>/<tfm>/<Suite>.exe` (no `.exe` off Windows), and there is no `testhost`. xUnit's VSTest-syntax `--filter` cannot be combined with any other filter option (`--filter-namespace`, `--filter-trait`, `--filter-not-trait`): put everything into the one expression, or use only the simple options.
- **Test traits:** `Category=Corpus` marks the classes that read the Git LFS corpus (`tests/assets/verification/corpus`), `Category=SystemFontDependent` the goldens pinned from a Windows font, `Category=Timing` the wall-clock gates, `Category=ServingMemory` the serving memory measures (the live-bytes meter and the memory probe, linux-x64 only), `Category=Webview` the renderer's tests in `darkraise-core-tests` (run by the push run's `webview` job alone); the portable CI jobs exclude Timing and Corpus, and the test shards ServingMemory too, which the nightly's `serving-memory` job runs. `Category=SqliteReference` marks the SQLite engine's tests against the reference `sqlite3` (skipped unless `DARKRAISE_SQLITE3` names it; a set variable with a missing or failing tool fails) and `Category=SqliteFaults` its full crash and failure matrix (47 s in Release on the dev host), which only the `sqlite-reference` job runs in CI. `Category=Conformance` marks the conformance theory over `tests/assets/verification/conformance` and its guards, which run on every push; `DARKRAISE_CONFORMANCE_GATES` (comma-separated `commit`, `nightly`, `milestone`; unset runs every gate and skips unfetched LFS files) selects which corpora's rows run (`tests/assets/verification/conformance/README.md`). Test assets live in `tests/assets/verification` and are reached only through `VerificationAssets.Path`. `Category=Database` marks `BehaviourSuiteTests`, whose rows run the server-less checks (`LocalChecks.All`, server `local`) always, except the six that need the PostgreSQL provider and the six of the SQLite engine where only other providers' servers are announced or `DARKRAISE_DATA_DRIVERS` names only other drivers, and the server tests only where servers are announced. Only it may carry the trait (a guard enforces it), because CI compares that run's counts with the NativeAOT app's. `DARKRAISE_DATA_SERVERS` names the servers file `tools/data/servers.py up` writes and `DARKRAISE_DATA_REQUIRE` the server ids that must be in it; with neither set the tests skip, and a set variable with a missing or wrong file fails instead of skipping. Image digests in `tools/data/compose.yml` are refreshed with `docker buildx imagetools inspect <image> --format '{{json .Manifest}}'`, one refresh per commit.
- `Win32UINativeReferenceTests` (portable core suite) counts native references in `src/Darkraise.Win32UI` outside the platform folders against `tests/Darkraise.Tests/Portability/win32ui-native-references.json`; any difference fails, a rise as an added native reference and a fall until the baseline is lowered; the failure names a measured file under the temporary directory, and lowering the baseline is copying that file over the committed one in the same commit, after fixing every `unresolved:` line the failure lists (a run with one undercounts). Its counts, against the baseline's, appear in every job summary that lists the core suite (`tools/ci-summary.py`).

## Win32UI Contracts (the recurring bug classes)

- A visual-state property setter must invalidate: `Invalidate()` if paint-only, `InvalidateBoxStyle()` if it feeds `ComputeBoxStyle`, plus `RequestHostLayout()` if it changes the measured size. "Only re-renders on hover" means a setter is missing this.
- Hit-testing returns the deepest hit-visible control and does not bubble. Display-only children over an interactive parent get `IsHitTestVisible = false`.
- Theme changes reach HWND-owning controls only. A host that manually attaches a persistent visual-node subtree overrides `OnThemeChanged`: `base` first, then `RefreshThemeTree(hostedRoot)`.
- `StackPanel`/`Inline.Wrap` is a no-op; real wrapping is `WrapPanel` (`FlowLayout`).
- Explicit `Width`/`Height` beats a stretching parent (`HasExplicitWidth`/`HasExplicitHeight`).
- Assigning `Width` or `Height` is an authored size, laid out once before the next paint (no manual layout call); re-asserting the same value does nothing. Code that places a child arranges it (`ArrangeOverride`) and does not assign its size, since an assignment that changes costs one host pass.
- A control that changes its own desired size walks to the render host and calls `PerformLayout()` (an explicit `Width` or `Height` assignment needs no such call); `Invalidate()` only repaints.
- Boolean `BoxStyle` toggles use `InvalidateBoxStyle(animate: false)`.
- Overlay hover fill is one visible step above the actual host surface (`HostSurface` + `HoverStepFor`), never a hardcoded surface.
- Glyphs meant to be seen use `Foreground`/`Muted`/`.Base`, never `Border`/`Surface*`.
- Debug order: usage site (demo, consumer, bindings, explicit property overrides) → data → template/style → framework.

## Key Design Principles

1. **Zero Dependencies in Core** - `Darkraise` uses only .NET BCL. Third-party dependencies go in separate projects.
1a. **The image engine is in core and is cross-platform; its Windows half is in Win32UI** - `src/Darkraise/Imaging` (namespaces `Darkraise.Imaging.*`) references only .NET and has no native import (`CorePortabilityTests`); images decode and encode through `IImageCodec` codecs in a `CodecRegistry` (`Darkraise.Imaging.Codecs`; PNG, BMP, ICO, CUR, GIF, JPEG, JPEG XL (decode and encode: a port of libjxl 0.11.2; decode has VarDCT and modular, animation, extra channels, HDR, and the original JPEG rebuilt from a `jbrd` box through `JpegXlCodec.TryReconstructJpeg`; encode is lossy or lossless at efforts 3 to 7, animation included, and `JpegXlCodec.TryRecompressJpeg` stores a JPEG so that it comes back byte for byte), WebP, TGA, PNM, QOI, DDS (decode only), AVIF (decode and encode: AV1 ports of libaom, the container and conversion of libavif over the shared HEIF image layer `Codecs/Heif`), HEIC (decode and encode: an HEVC intra decoder ported from HM, Main, Main 10 and Main Still Picture, and one-still encode with an HEVC intra encoder ported from Kvazaar 2.3.1, both over the same layer; `HeicCodec.GetAuxiliaryImages`/`DecodeAuxiliary` for alpha, depth and other auxiliary images), TIFF (`TiffCodec`: strips, tiles, BigTIFF and pages; None, PackBits, LZW, Deflate, CCITT G3/G4 ported from libtiff 4.7.1, and JPEG; encode of one page in None, PackBits, LZW or Deflate), JBIG2 (`Jbig2Codec`, decode only: every page of a sequential or random-access file as `Gray8`, the procedures ported from PDFium; the internal `Jbig2Document.OpenEmbedded` reads the globals and page streams a PDF holds) and JPEG 2000 (`Jpeg2000Codec`, a port of OpenJPEG 2.5.4: JP2 files and bare codestreams, decode of Part 1 and of high throughput JPEG 2000, halved decodes and regions; encode lossless, or to ratios or decibels) are portable and in the default registry; a host codec for one of their formats is added above `CodecPriority.Default`), and `EngineOptions.Codecs` is the engine's registry; metadata (`Imaging/Metadata`: `MetadataReader`, `MetadataWriter`, `MetadataEdit`, `MetadataFilter`; EXIF, XMP, IPTC-IIM and ICC read and rewritten in place without decoding pixels, CR3 and RAF read only) sits above the codec module like resizing and colour management; resizing (`Imaging/Resampling`: `Resampler`, `ResamplingSink`) and colour management (`Imaging/Color`, internals in `Imaging/Color/Icc`: ICC v2 and v4 profiles through `ColorProfile.Parse`, `ColorTransform`, `ColorConvertingSink`, checked against Little CMS 2.19.1) are portable modules above the codec module, applied only when a caller asks; the WIC codecs (added by `AddWindowsCodecs()` behind any portable codec, which skips WIC JPEG, WIC GIF and WIC TIFF because the portable codecs cover them; a host adds `new WicJpegCodec()`, `new WicGifCodec()` or `new WicTiffCodec()` above `CodecPriority.Default` to use WIC for that format) and text (DirectWrite, behind `ITextBackend` and `IFontCatalog`) are implemented in `src/Darkraise.Win32UI/Imaging` and selected with `EngineOptions.UseWindowsImaging()`; `EngineOptions.UsePortableText()` (`Darkraise.Imaging.Text.Portable`) sets text with the framework's own shaper and canvas on any system; without a backend text layers load and save unchanged and draw transparent. Camera raw decoding is `RawDecoder` (`Imaging/Formats/Raw`, namespace `Darkraise.Imaging.Formats.Raw`; internals in `Dng`, `Compression`, `Correction` and `Demosaic`, one folder a maker (`Canon`, `Nikon`, `Sony`, `Fujifilm`, `Panasonic`, `Olympus`, `Pentax`, `Samsung`, `MediumFormat`, `GoPro`, `Legacy`, `Sigma`), what they share in `Cameras`, and every file ported from LibRaw under CDDL-1.0 in `LibRaw`, a folder a build can leave out): every compression, level tag and opcode list of DNG up to 1.7.1.0 and the makers' own formats (CR2, CR3, CRW, NEF, NRW, ARW, SR2, RAF, ORF, RW2, RWL, PEF, SRW, GPR, IIQ, 3FR, FFF, KDC, DCR, MOS, MRW, ERF, X3F, with LibRaw 0.22.1's samples; the refused forms are in the module's README) to linear camera-space `Bgra16`, AHD and X-Trans interpolation ported from dcraw 9.28, stored previews through `DecodePreview`; it is not an `IImageCodec`, it is the engine's default, a host's `IRawDecoder` in `EngineOptions.RawDecoder` replaces it, and another maker's format adds an `IRawFormatReader` to `RawFormats`; third-party native libraries are not allowed. The engine's portable tests run in `Darkraise.Tests` on three operating systems, its Windows tests in `Darkraise.Win32UI.Tests`. `Darkraise.Imaging.Editor`, the embeddable editor, references only .NET, `Darkraise` and `Darkraise.Win32UI`, and grants internals only to `Darkraise.Imaging.Editor.Testing` and its tests, whose drivers are how a host's tests reach its seams; its suite runs with `tools/test.sh --project editor`.
2. **Core DI First** - Use `ServiceContainer` (`IServiceRegistry`, `IServiceResolver`). MS DI only for external frameworks (ASP.NET Core).
3. **Target Framework** - .NET 10 (`net10.0`), WPF projects use `net10.0-windows`; source generators target `netstandard2.0` (Roslyn requirement)
4. **Modern C#** - Primary constructors, file-scoped namespaces, collection expressions
5. **Repository Pattern** - `IRepository<TEntity>` extends `IQueryable<TEntity>`
6. **Business<TContext> Pattern** - Business services inherit from `Business<TContext>` for bounded context access

## Engineering Principles

### Core Tenets
- **DRY** — Extract shared logic into base classes (`Business<TContext>.Action`, `DarkraiseScreen`, `ListViewModelBase<T>`), extension methods, and `*Registration.cs` helpers. Duplication across modules signals a missing abstraction in the core library.
- **YAGNI** — No speculative features. Add capabilities when a concrete consumer requires them, not before. Each module starts minimal and grows by demand (e.g., `IRestClient` exposes only `ExecuteAsync`; verb helpers live on the concrete `RestClient`).
- **KISS** — Prefer the simplest correct solution. Pure triggers over Storyboards/VSM. Result types over exception hierarchies. Static extension methods over abstract registration frameworks.
- **SOLID**
  - **S** — Single Responsibility: one class = one reason to change. `*Registration.cs` handles only DI wiring; `*Builder` handles only configuration; `*Options` holds only settings.
  - **O** — Open/Closed: extend via `ILogSink`, `IProxyProvider`, `IOcrEngine`, `IJobStorage` implementations without modifying existing code. New database providers are separate projects, not conditionals in the core.
  - **L** — Liskov Substitution: `IRepository<T>` extends `IQueryable<T>` — any repository is usable wherever a queryable is expected. All result types honour their base contracts.
  - **I** — Interface Segregation: `IServiceRegistry` (write) and `IServiceResolver` (read) are separate interfaces on the same `ServiceContainer`. `IDispatcher` has 3 methods, not a god interface.
  - **D** — Dependency Inversion: modules depend on abstractions (`IEmailClient`, `IJobStorage`, `IBoundedContext`). Concrete implementations live in separate projects and are wired at composition root.

### Error Handling & Results
- **Result types over exceptions** — `ActionResult<T>` (class, `Success()`/`Failed()`), `OperationResult<T>` (record, `Ok()`/`Fail()`), `RestResponse<T>`, `GitRunResult`, `SendResult`. Exceptions only for disposal, invalid config, or truly unrecoverable conditions.
- **Init-only result properties** — Result types use `{ get; init; }` and collection expressions for defaults: `IReadOnlyList<string> Output { get; init; } = [];`

### API Design
- **Fluent builders return `this`** — `RestRequestBuilder`, `JobsBuilder`, `SimpleLoggerFactoryBuilder` all chain via `return this;`
- **Options pattern** — Plain classes (`JobsOptions`, `RestClientOptions`, `SmtpOptions`) configured via `Action<TOptions>` delegates
- **Method prefix conventions** — `Add*` = DI registration, `Configure*` = options mutation, `With*` = request/builder chaining, `Use*` = provider/storage selection, `TryAdd*` = idempotent registration

### Interface & Type Design
- **Generic constraints** — `where T : class` on DI methods, `where TEntity : class` on repository
- **Records for data transfer** — `OperationResult`, `GitProgress`, `Reporter`. Classes for mutable results (`ActionResult`, `SendResult`)
- **Nullable reference types** — `<Nullable>enable</Nullable>` in all projects. Guard with `ArgumentNullException.ThrowIfNull()`

### Async Conventions
- **CancellationToken last** — All async methods accept `CancellationToken cancellationToken = default` as final parameter
- **Task for public APIs** — `ValueTask` reserved for hot-path interfaces (`ILogSink.EmitAsync`, `IAuthenticator.AuthenticateAsync`) and `DisposeAsync`
- **No async void** — All async methods return `Task` or `Task<T>`
- **Async suffix** — All async methods end with `Async`

### Module Registration
- **Each feature has a `*Registration.cs`** — Static class with extension methods on `IServiceRegistry` (e.g., `LoggingRegistration.AddLogging()`, `CqrsRegistration.AddQueryHandler<TQuery, TResult, THandler>()`)
- **Explicit registration** — every handler, action and job is registered by its type (`AddQueryHandler<TQuery, TResult, THandler>()`, `AddCommandHandler<TCommand, THandler>()`, `AddBusinessAction<TAction>()`, `AddJob<TJob>()`/`AddJob<TJob, TArgs>()`); nothing scans assemblies, and a type that is only in the container is not dispatched or run
- **Lifetime defaults** — Scoped for handlers/jobs, Singleton for factories/clients/storage, Transient for loggers/stateless utils

### WPF Conventions
- **DynamicResource for theme-switchable values** (brushes, styles), **StaticResource inside theme dictionaries** (color-to-brush binding within a single theme file)
- **Resource key naming** — `Darkraise.Category.Subcategory.Variant` (e.g., `Darkraise.Brush.Primary.Hover`, `Darkraise.Spacing.Md`, `Darkraise.Style.Button.Icon`)
- **Convention-based MVVM** — `FooViewModel` resolves to `FooView` (namespace `.ViewModels` → `.Views`)
- **ViewModel lifecycle** — `OnInitializedAsync` (once) → `OnActivatedAsync` (each activation) → `OnDeactivatedAsync` (each deactivation)
- **Pure triggers for control states** — No Storyboards, no VisualStateManager in control templates

### Project Configuration
- **`Nullable enable`** in all `.csproj` files; **`ImplicitUsings enable`** and **`LangVersion latest`** in all except a few outliers (the source generator omits `ImplicitUsings`; `Darkraise.Tests` and `Darkraise.Win32UI.Tests` omit `LangVersion`)
- **File-scoped namespaces** throughout (no block-scoped namespaces)
- **`AllowUnsafeBlocks`** only in projects with pointer code or native/Direct2D/COM interop: `Darkraise` (pointer kernels only; core has no native import), `Darkraise.Win32UI`, `Darkraise.Imaging.Editor`, and the samples and test projects that need it
- **`TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`** in `Darkraise` (engine included), `Darkraise.Win32UI` and the Imaging editor; count what a change adds with `tools/warnings.sh core|win32ui`.

## Project Architecture

Modular .NET 10 framework. Zero third-party dependencies in core library, which is cross-platform (`net10.0`): CA1416 is an error there and `CorePortabilityTests` fails on any native import.

### Core Library (`Darkraise`)

- **DependencyInjection/** - `ServiceContainer` (implements `IServiceRegistry`, `IServiceResolver`, `IServiceScopeFactory`). Extensions: `AddSingleton<T>()`, `AddTransient<T>()`, `AddScoped<T>()`. Supports factory registration, `LazyService<T>`, `IInstantiation` post-construction init.
- **DataProvider/** - Repository pattern: `IBoundedContext`, `IRepository<T>` (extends `IQueryable<T>`), `IRepositoryContext`, `IDbExecutor`. Interceptors: `IDataEvent`, `IPropertyEvent`, `IInterceptor` with `ChangeSet`, `EntityChangeArgs`, `PropertyChangeArgs`.
- **Entities/** - `IEntity`, `EntityBase`, `ISoftDelete`, `Crud` flags. Tracking: `ITrackCreatedTime/By`, `ITrackUpdatedTime/By`, `ITrackDeletedBy`. Context: `IUserContext`, `IAppContext`.
- **Extensions/** - `StringExtensions`, `CollectionExtensions`, `DictionaryExtensions`, `HttpClientExtensions`, `AssemblyExtensions`, `IEnumerableExtension`, `ObjectExtensions`, `DateTimeExtensions`, `ExpressionExtensions`, `GenericExtensions`, `StreamExtensions`
- **Helpers/** - `StringHelper`, `ByteArrayHelpers`, `TaskHelper`, `UrlHelper`, `UuidHelpers`, `PathHelper`
- **Logging/** - `ISimpleLogger`, `ISimpleLoggerFactory`, `ILogSink`, `ILogFormatter`, `ILogEnricher`. Sinks: `SimpleConsoleSink`, `SimpleFileSink`, `SimpleDebugSink`. Formatters: `SimpleTextFormatter`, `SimpleJsonFormatter`. Builder via `LoggingRegistration`.
- **Business/** - CQRS: `IDispatcher`, `IQueryHandler<TQuery,TResult>`, `ICommandHandler<TCommand>`. Actions: `Business<TContext>.Action<TResult>`, `BusinessActionsRegistration`. Audit: `AuditInterceptor<TAudit>`.
- **Configurations/** - `IAppConfig<T>` / `AppConfig<T>` with `IConfigFileProvider` (`JsonConfigFileProvider`, which takes an `IJsonTypeInfoResolver`).
- **Translation/** - `ITranslator`, `ILanguageCodeMapper`, `Languages` (English, Russian, Vietnamese, Chinese, Japanese, Korean, French, German), `TranslationInput`, `TranslationResult`.
- **Text/** - INI parsing (`IniParser`, `IniFile`), Structured text (`StructuredTextReader`), HTML parsing after the standard with XPath and a sanitizer (`HtmlParser`, `HtmlDocument`, `XPathEvaluator`, `HtmlSanitizer`; README `src/Darkraise/Text/Html/README.md`; corpus `conformance/html`, fuzz target `html-parse`), `TextEncryptor`. **Fonts/** (namespace `Darkraise.Text.Fonts`): `FontFile` (`Load`, `ReadAsync`, `ReadInfoAsync`) reads TrueType, OpenType/CFF and CFF2, Type1, bare CFF, WOFF and WOFF2 fonts and collections into immutable `FontFace`s (`Names`, `Style`, `CharacterMap`, `Axes`, `TryGetTable`); `CreateInstance` gives a `FontInstance` (`Metrics`, advances, `GetOutline` to an `IGlyphOutlineSink`); `FontLimits` caps untrusted input, failures are the `FileFormatException` types. It references only the BCL, `Darkraise.IO` and those types (`FontLayeringTests`); internals in `Fonts/Sfnt`, `/TrueType`, `/Cff`, `/Type1`, `/Woff`, `/Variations`, `/Color` and `/Bitmaps`; `FontSubsetter` (`Fonts/Subsetting`) makes a font of some glyphs for embedding in PDF; its tests are in `tests/Darkraise.Tests/Fonts`, never under `Text/`; README `src/Darkraise/Text/Fonts/README.md`. **Unicode/** (namespace `Darkraise.Text.Unicode`): Unicode 16.0 algorithms that need no font, on generated tables (`Data/`, written by `tools/unicode/generate.py`, never by hand): `UnicodeScript`, `Graphemes`, `LineBreaks`, `ScriptRuns` (allocation-free enumerators over a span) and `BidiParagraph` (UAX #9: `Split`, `Create`, `GetVisualRuns`). **Shaping/** (namespace `Darkraise.Text.Shaping`): HarfBuzz 11.4.5's OpenType shaping, ported: `ShapingFont.Create` over a `FontInstance`, `TextShaper.Shape` to a `GlyphRun` of `ShapedGlyph`s, `ShapingOptions`, `FontFeature`, `ShapingLimits` (a call past one throws `ImageLimitExceededException`); `FontFallback`, `TextBlock.Create` and `BreakLines` lay out lines. Conformance against HarfBuzz's shaping tests (`conformance/shaping`, `shaping-nightly`), fuzz targets `text-shaping` and `text-paragraph`; tests in `tests/Darkraise.Tests/Unicode` and `/Shaping`; READMEs `src/Darkraise/Text/Unicode/README.md` and `src/Darkraise/Text/Shaping/README.md`. **FontCollections/** (namespace `Darkraise.Text.FontCollections`): `FontCollection` (`System`, `Match`, `MatchText`) and `FontCollectionBuilder` find fonts by family, style and characters without the system's font service (`src/Darkraise/Text/FontCollections/README.md`; tests in `tests/Darkraise.Tests/FontCollections`).
- **Mailing/** - Raw SMTP client (zero deps, `TcpClient` + `SslStream`): `IEmailClient`, `DefaultSmtpClient`, `EmailMessage`, `SmtpOptions` (`SmtpSocketType`: Auto/PlainText/StartTls/ImplicitTls), `SendResult`.
- **RateLimitation/** - `RateLimiter`, `ITrackingClient`, `ITrackingCache`, `ITrackingDataProvider`. Notion API provider included.
- **Net/** - Proxy rotation (`IProxyProvider`, `ProxyService`, built-in providers). Route tracing (`RouteTracer`). Ping watching (`PingWatcher`). DNS (`DnsHelper`). **Http/**: REST client (`IRestClient`, `RestClient`, `RestRequestBuilder` with fluent API), Auth (`Bearer/Basic/ApiKey`), Middleware, Retry (`RetryPolicy`, `BackoffStrategy`).
- **Telegram/** - Bot API client (zero deps, uses `IRestClient`): `ITelegramBotClient`, `TelegramBotClient`. Models, Keyboards (`InlineKeyboardBuilder`), Polling (`UpdatePoller`), Commands (`CommandDispatcher`, `ICommandHandler`). DI: `AddTelegramBot()`.
- **Git/** - Engine: `GitRunner`/`GitProcess` (`Execution`), `RepositoryLocator`/`RepositoryLayout` (`Layout`), `RefStore` (`Refs`), `GitLog`/`GitCommitDetails` (`Log`), `LaneLayoutBuilder` (`Graph`); `GitConfigFile` reads a local config file. Host containment: `Darkraise.Win32UI.Git.WindowsJobContainment`.
- **Settings/** - `SettingsStore` (one sectioned `settings.json`, AOT-safe), `IApplicationSettings<T>`. DI: `AddSettings()`, `AddSettingsSection<T>()`.
- **Jobs/** - Background job system: `IJob`, `IJobClient` (`EnqueueAsync`/`ScheduleAsync`/`AddRecurringAsync`/`ContinueWithAsync`), `IJobServer`, `IJobMonitor`. Cron: `CronExpression`. Storage: `IJobStorage`, `FileJobStorage` (backups, `JobStorageCorruptedException`), and `Darkraise.Jobs.Storage.Database` (every public type `[Experimental("DRDATA001")]`): `DatabaseJobStorage` on the data module's public API (PostgreSQL, MySQL and SQL Server; claims, heartbeats, the conditional recurring advance and the requeue as single conditional statements), `DatabaseJobStorageOptions` (`TablePrefix`, `Schema`, `AutoCreateTables`), `JobStorageContext` and `DatabaseJobStorageRegistration.UseDatabaseStorage`; its README is `src/Darkraise/Jobs/Storage/Database/README.md`, and `tests/Darkraise.Tests/Data/Jobs/JobStoreGuardTests.cs` holds its rules (the only Jobs namespace that references `Darkraise.Data`, no raw SQL, two transactions, fixed messages). Shutdown: `JobsOptions.ShutdownTimeout`. Builder: `AddJobs()`, then `AddJob<TJob>()`/`AddJob<TJob, TArgs>()` per job type.
- **Games/SpaceRanger/** - Mod management (scan, compare, export), DAT file encryption/decryption. DI: `AddSpaceRanger()`.
- **Mvvm/** - Shared, UI-framework-agnostic MVVM layer consumed by both WpfEx and Win32UI: `DarkraiseScreen` (lifecycle + `Resolve<T>`/`Logger`/`Dialog`/`IsBusy`), `IScreen`, `IConductor`, `OneActiveConductor`, `IApplicationContext`, `IUIDispatcher`, `RelayCommand`. Attributes: `[RootViewModel]`, `[ViewModel]`.
- **Modules/** - `IRegistrationModule` for self-contained, composable DI registration units.
- **Dialogs/** - UI-agnostic dialog abstraction (`IDialogService`, `DialogSettings`, dialog enums) shared by the WpfEx/Win32UI implementations.
- **Documents/** - books (`IBook`, `BookMetadata`; README `src/Darkraise/Documents/README.md`): **Epub/** (`Darkraise.Documents.Epub`: `EpubPackage`, `EpubReader`, `EpubWriter`, whose `Write(IBook, …)` makes an EPUB 3 of any book), **Epub/Validation/** (`EpubValidator`, in epubcheck's message numbers; corpus `conformance/epub`), **FictionBook/** (`FictionBookFile`: FB2 and FBZ, `From(IBook)`), **Kindle/** (`KindleBook`: MOBI, KF8 and PalmDOC, read only, after foliate-js; KFX, Topaz and protected books are refused; corpus `conformance/kindle`, fuzz target `kindle-read`), **Comics/** (`ComicBook`: the pictures of an archive in natural order, `ComicInfo`), **Djvu/** (`DjvuDocument`: `Pages` of `DjvuPage`s with `Render`, `GetText` and `GetLinks`, `GetOutline`; read only, after djvu-rs, full-size pages equal DjVuLibre's; corpus `conformance/djvu`, fuzz target `djvu-read`), **Markdown/** (`MarkdownDocument`: CommonMark and GitHub's additions to a tree and to harmless HTML, after cmark; corpus `conformance/markdown`, fuzz target `markdown-read`), **Office/** (`Darkraise.Documents.Office`: `OfficeFile` for the kind and the properties of a file, `.Word` `WordDocument`, `.Spreadsheet` `Workbook` with `Worksheet.ReadRows` and `NumberFormat`, `.Presentation` `SlideShow`: read to a model, text and harmless HTML, and new files written from the model; no formula evaluation, charts or macros; written from ECMA-376; corpus `conformance/office`, fuzz target `office-read`); fuzz target `book-read`.
- **Archives/** (namespace `Darkraise.Archives`) - `ArchiveFile` (`Open`, `Entries`, `OpenEntry`, `ReadEntry`; read only) for ZIP, 7z, RAR 2.9 to 5 and tar, volumes and self-extracting programs included, under `ArchiveOptions`' limits; `ArchiveEntry.Path` is safe to extract to. Passwords for 7z only. RAR is ported from libarchive, never from UnRAR or SharpCompress. Corpus `conformance/archives` (`tools/conformance/archives_generate.py`), fuzz target `archive-read`. `src/Darkraise/Archives/README.md`.
- **Ocr/** (namespace `Darkraise.Ocr`) - text recognition: `TextRecognizer` (`Open`/`Create` with `.traineddata` models, which are not in the package; `Read` a `PixelBuffer` to a `RecognizedPage` of blocks, lines and words with places and certainties), `TextRecognizerOptions`. A line is read exactly as Tesseract 5.5.0 does (`Models`, `Network`, `Recognition`, ported); the search for lines, columns, tables and the way up (`Layout`) is the module's own. Tests write a small model by hand (`tests/Darkraise.Core.Tests/Ocr/TinyModel.cs`); corpus `conformance/ocr` (`tools/conformance/ocr_generate.py`), fuzz target `ocr-read`. `src/Darkraise/Ocr/README.md`.
- **Media/** (namespace `Darkraise.Media`) - containers without decoding: `MediaReader` (`Open`, `Tracks`, `TryRead`, `Seek`) and `MediaWriter` (`Create`, `AddTrack`, `Write`, `CopyFrom`, `Finish`) for MP4 (fragments too), Matroska and WebM, MPEG transport streams, Ogg sound and IVF, and `.aac` files (read only); packets have one form per codec whatever the container (`MediaCodecs`). **Streaming/** (`Darkraise.Media.Streaming`): `StreamPackager.Write` (HLS and DASH from one or more sources, `StreamPackageOptions`), `CodecStrings`. Written from the specifications; references only the BCL, `Darkraise.IO` and the file-format failures (`MediaLayeringTests`). Tests write files of made-up tracks (`tests/Darkraise.Core.Tests/Media/SampleTracks.cs`); corpus `conformance/media` (`tools/conformance/media_generate.py`), fuzz target `media-read`. `src/Darkraise/Media/README.md`.
- **Video/** (namespaces `Darkraise.Video`, `.H264`, `.Hevc`, `.Encoders`) - video decoding, and VP9, AV1, H.264 and HEVC encoding; decoding is bit for bit as libvpx 1.15.0 and libaom: `VideoReader` (`Open`, `Track`, `TryRead`, exact `Seek`, `DamagedPackets`) over the files of `Darkraise.Media`, `VideoPacketDecoder` for a `MediaTrack`'s packets, `VideoFrame` (`CopyPlane`, `ToPixels`), `VideoDecodeOptions` and `VideoLimits`; VP8 (`Vp8`), VP9 (`Vp9`: 8 to 12 bits, every chroma layout) and AV1 (`Av1`, over AVIF's `Av1Decoder`), and H.264 (`H264`, written from the ITU text, bit for bit as FFmpeg) only after `VideoDecodeOptions.WithH264()` (`H264Video`; patents, so never by default), and HEVC Main and Main 10 (`Hevc`, over HEIC's decoder in `Imaging/Codecs/Heic/Hevc`, whose P and B slices are written from the ITU text, bit for bit as FFmpeg) only after `WithHevc()` (`HevcVideo`). **Encoders/** (`Darkraise.Video.Encoders`): `VideoPacketEncoder` over `VideoEncoderOptions` (`Vp9EncoderOptions`, `Av1EncoderOptions`, and `H264EncoderOptions` in `.H264` and `HevcEncoderOptions` in `.Hevc`, whose use is the explicit choice of those codecs; the encoders are the framework's own, in `Vp9/Encoding`, `Av1/Encoding`, `H264/Encoding` and `Hevc/Encoding`, over the shared `GroupEncoder` and `VectorSearch`). It references only `Darkraise.Media`, `Darkraise.IO`, the codec module, the pixels, the primitives and the file-format failures (`VideoLayeringTests`); tests' clips are in `tests/Darkraise.Core.Tests/Video/VideoSample.cs`; corpus `conformance/video` (`tools/conformance/video_generate.py`), fuzz target `video-decode`. `src/Darkraise/Video/README.md`.
- **Transcoding/** (namespace `Darkraise.Transcoding`) - `MediaTranscoder`: `Convert` (another codec, size or container; what has no conversion is copied), `WriteLadder` (HLS and DASH in several sizes, cut at the same pictures through the internal `VideoEncoderOptions.KeyEvery`) and `ReadPoster`, with `VideoConversion`, `AudioConversion`, `TranscodeOptions` and `LadderOptions`. One thread decodes for all sizes (`PictureFeed`), each encoder has its own (`Crew`), and `TrackMixer` puts the tracks in order. The only module above Media, Video and Audio together (`TranscodingLayeringTests`). `src/Darkraise/Transcoding/README.md`.
- **IO/** - `IByteSource` and `ByteSource` (namespace `Darkraise.IO`): thread-safe reads at any offset over memory, files and streams.
- **Audio/** - audio decoding, encoding and tags (namespaces `Darkraise.Audio`, `.Wav`, `.Vorbis`, `.Flac`, `.Mpeg`, `.Opus`, `.Aac`, `.Encoders`, `.Metadata`): `AudioDecoderRegistry` (`CreateDefault`, `With`, `Find`, `OpenFile`; DI `AddAudio()`), `IAudioDecoder`, `AudioStream` (interleaved float frames, `Read`, frame-exact `Seek`), `AudioDecodeOptions`/`AudioLimits`/`AudioLimitExceededException`; WAV (`WavDecoder`), Ogg Vorbis (`VorbisDecoder`, libvorbis within 2^-15), FLAC (`FlacDecoder`), MP3 and layers I and II (`MpegDecoder`, after minimp3) and, through `Darkraise.Media`, the sound of media files (`MediaAudioDecoder`, Opus after libopus 1.5.2 too), all portable; `AudioPacketDecoder` decodes a `MediaTrack`'s packets; AAC only after `AudioDecoderRegistry.WithAac()` (`AacAudio`; patents, so never in a default registry); channels come in WAVE order. **Encoders/** (`Darkraise.Audio.Encoders`): `AudioFileWriter` and `AudioPacketEncoder` over `AudioEncoderOptions` (`FlacEncoderOptions`, `OpusEncoderOptions` after libopus's CELT, `VorbisEncoderOptions`, and `AacEncoderOptions` in `.Aac`, whose use is the explicit choice of AAC); `AudioResampler` converts rates; corpora `conformance/audio` and `conformance/aac`, fuzz targets `wav-decode`, `vorbis-decode`, `sound-decode`. **Metadata/** (`Darkraise.Audio.Metadata`): `AudioTagFile` (`Read`, `Write`, `Save`) for the `AudioTags` of MP3 (ID3), MP4, FLAC, Ogg Vorbis and Opus files, chapters and pictures included, without touching the sound; corpus `conformance/audio-tags`, fuzz target `audio-tags`. `src/Darkraise/Audio/README.md`.
- **Imaging/** - the image engine (namespaces `Darkraise.Imaging.*`): documents, layers, history, compositing, colour, raw develop, `.dfp`/PSD formats, camera raw decoding (`Imaging/Formats/Raw`: `RawDecoder`, DNG and the makers' raws), text, the text seams (`ITextBackend`, `IFontCatalog`) and recovery; the portable codec module (`Imaging/Pixels`, `Imaging/Codecs`: `PixelBuffer`, `IImageCodec`, `CodecRegistry`, the PNG, BMP, ICO, CUR, GIF, JPEG, JPEG XL, WebP, TGA, PNM, QOI, DDS, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000 codecs, the shared HEIF image layer `Codecs/Heif`) references nothing else in the engine; metadata (`Imaging/Metadata`, internals in `Metadata/Exif`, `/Xmp`, `/Iptc`, `/Jxl` and `/Containers`: `MetadataReader`, `MetadataSet`, `MetadataProperties`, `MetadataWriter`, `MetadataEdit`, `MetadataFilter`, `MetadataScope`) reads and rewrites EXIF, XMP, IPTC-IIM and ICC across JPEG, PNG, WebP, GIF, TIFF and the TIFF raws, HEIF/AVIF and JPEG XL (CR3 and RAF read only) and references only `Darkraise.IO`, the codec module, `Pixels`, `Primitives` and `Color` of the engine; resizing (`Imaging/Resampling`: `Resampler`, `ResamplingSink`, `ResampleOptions`, `ResampleFilter`) and colour management (`Imaging/Color`, internals in `Imaging/Color/Icc`: `ColorProfile`, `ColorTransform`, `ColorConvertingSink`, `ColorConverter`, `DecodeToProfile`) sit above it, and it references neither. `Imaging/Svg` (`Darkraise.Imaging.Svg`): `SvgDocument` reads an SVG's intrinsic size and element names safely, and `ISvgRasterizer` is the drawing seam (`Darkraise.Graphics.Svg.SvgRasterizer` implements it on any system, Win32UI's `Direct2DSvgRasterizer` on Windows); DDS decodes BC1-BC7 and uncompressed surfaces with mips, cube faces and arrays (`Imaging/Codecs/Dds`, decode only).
- **Models/** - 3D models as plain data (namespaces `Darkraise.Models`, `.Gltf`, `.Wavefront`, `.Fbx`, `.Rendering`): `Model` (nodes, meshes, materials, textures, images, skins, clips, `ModelLoadReport`), `ModelReaderRegistry` (`CreateDefault`, `ReadFile`; DI `AddModels()`) over `IModelReader` (`GltfReader` for glTF 2.0 and GLB, `ObjReader` for OBJ with MTL, `FbxReader` for binary FBX 7.x), `ModelLimits`, `ModelPose` (clip sampling and skinning), `GlbWriter`; `Rendering`: `SoftwareRenderer` (`IModelRenderer`, `IPreparedModel`, `ModelCamera`, `RenderOptions`, `RenderQuality`) and `RenderScene` for another renderer. `src/Darkraise/Models/README.md`.
- **Assets/** - the asset catalogue (namespace `Darkraise.Assets`): `AssetCatalog` (`ScanAsync`/`OpenAsync`/`RefreshAsync`, an index file, `Query(AssetQuery)`, `FindByGuid`, `StartWatching`, `Changed`), `AssetEntry`/`AssetKind`; `ThumbnailService` over `IAssetPreviewProvider` (image, SVG, model, audio providers; disk cache; DI `AddAssets()`); `ImageExport`, `SpriteSlicing`, `ModelExport`; Unity projects: `.meta` GUIDs, `UnitySprites`, `UnityMaterials`. `src/Darkraise/Assets/README.md`; adding a format: `docs/assets/adding-a-format.md`.
- **Css/** (namespace `Darkraise.Css`) - CSS syntax (`StyleSheet`), selectors (`CssSelector`, `HtmlSelectorExtensions`) and the cascade (`StyleEngine`, `ComputedStyle`) over `Darkraise.Text.Html`; internals in `Syntax`, `Selectors`, `Values` and `Cascade`; limits in `CssLimits`. `src/Darkraise/Css/README.md`.
- **Graphics/** (namespace `Darkraise.Graphics`) - the vector canvas on `PixelBuffer`: `PathBuilder`/`GraphicsPath` (`Combine` for boolean operations), `Stroke`, the paints (`SolidPaint`, the gradients, `ImagePaint`, `MeshPaint`, a host's own `Paint`), `Canvas` (clips, blends, groups, masks, bands), `GraphicsLimits`; internals in `Rasterization` (FreeType's coverage), `Stroking` (Skia's stroker), `Compositing` and `PathOperations`. It references only the BCL, `Darkraise.IO`, the pixel buffers, the primitives and the file-format failures (`GraphicsLayeringTests`); **Text/** (namespace `Darkraise.Graphics.Text`): `GlyphPainter` (a font's glyphs or a shaped `GlyphRun`, unhinted, with `COLR` colour glyphs and `sbix`, `CBDT` and `EBDT` bitmaps), `PlacedGlyph`, `GlyphStyle` (bold, slant, palette); of the canvas's folders it alone also names the fonts, the shaper and the codecs. **Svg/** (namespace `Darkraise.Graphics.Svg`): `SvgRasterizer` (an `ISvgRasterizer`; `Default` is what Assets and Web use when the host names none), `SvgOptions`, `SvgLimits`; internals in `Syntax`, `Document`, `Scene`, `Rendering`, `Filters` and `Text`, after resvg 0.45.1; every loop and recursion is charged to `SvgWork`; corpus `conformance/svg`. References by `tools/graphics/*.py`; fuzz targets `graphics-canvas`, `graphics-glyphs` and `svg-draw`. `src/Darkraise/Graphics/README.md`.
- **Pdf/** (namespace `Darkraise.Pdf`) - PDF files read, drawn, written, filled and signed: `PdfDocument` (`Open`, `Pages`, `GetForm` to a `PdfForm` of `Darkraise.Pdf.Forms`, `GetSignatures` to `PdfSignature`s of `Darkraise.Pdf.Signatures`, whose `Check` gives a `PdfSignatureReport`, `GetOutline`, `GetAttachments`, `Permissions`, `IsRepaired`), `PdfPage` (`GetText` to a `PdfPageText` of `Darkraise.Pdf.Text`: `Text` and `Characters` as PDFium has them, `GetBlocks` of lines and words in reading order; `GetAnnotations` to `PdfAnnotation`s of `Darkraise.Pdf.Annotations`; `Render` to a `PixelBuffer` or on a `Canvas`, with `PdfRenderOptions`), `PdfLimits`, `PdfPasswordException`; **Writing/** (namespace `Darkraise.Pdf.Writing`): `PdfWriter` (a new file, or `Append` to one, whose bytes stay; `AddPage`, also of a page of another file, `MovePage`, `TurnPage`, `RemovePage`, `SetField`, `FlattenForm`, `RemoveAnnotation`, `DrawOn`, `AddPicture`, `AddJpeg`, `Attach`, `Bookmarks`, `Finish`), `PdfPageWriter` (used like a `Canvas`; `DrawText` embeds the glyphs that are used, `AddLink`, `AddAnnotation` of a `PdfMarkup`), `PdfWriterOptions` (`Signing`: a `PdfSigning` with a `PdfSigner`, a time authority or both), `PdfEncryption` (AES-256), written from the standard and byte-deterministic unless encrypted or signed; the rest is internal (`Objects`, `Filters`, `Security`, `Navigation`, `Content`, `Color`, `Rendering`, `Fonts`; the `Data` of the last and of `Color` is written by `tools/pdf/*_generate.py`, never by hand). Follows PDFium in what it takes of damaged files; **Ocr/** (namespace `Darkraise.Pdf.Ocr`): `PdfScans.AddScan` and `AddHiddenText` make scans searchable, and are the only part that names `Darkraise.Ocr`; the module references only `Darkraise.IO`, `Darkraise.Text.Fonts`, `Darkraise.Text.Unicode`, `Darkraise.Text.Shaping`, `Darkraise.Graphics`, the engine's codecs, colours, pixels and primitives, and the file-format failures (`PdfLayeringTests`); corpus `conformance/pdf` (`tools/conformance/pdf_generate.py`, checked against PDFium and qpdf, and `pdf_pages.py`, the pages' pictures against PDFium's); fuzz targets `pdf-read` (which adds to each file, copies its pages, and changes its notes and fills its form too), `pdf-draw` and `pdf-signature`. `src/Darkraise/Pdf/README.md`.
- **Layout/** (namespace `Darkraise.Layout`) - boxes for a styled document (block, inline, flex, grid, tables, positioning, scrolling; text through `ITextMeasurer`) and, in `Painting`, the display list a host draws. `src/Darkraise/Layout/README.md`.
- **Web/** (namespace `Darkraise.Web`) - the page runtime of the web renderer: `WebPage` (loading, input, selection, form fields, zoom, `Report`), `WebImageStore`, `LocalResourceLoader` (local files and `data:` only, never the network), the SVG sanitizer, and `ManualWebHost` for tests. One owner thread (`IWebHost`). `src/Darkraise/Web/README.md`.
- **Data/** - the data module (namespaces `Darkraise.Data.*`, every public type `[Experimental("DRDATA001")]`): `Darkraise.Data.Drivers` (the driver contract `DatabaseSource`/`DatabaseConnection`/`DatabaseCommand`/`DatabaseBatch`/`RowReader`/`DatabaseTransaction`, `ScalarKind`, `DatabaseLimits`, the `DatabaseException` family, the connection pool in `Drivers/Pooling`) `Darkraise.Data.Drivers.Postgres` (`PostgresSource`, `PostgresSourceOptions`, `PostgresSslMode`: a BCL-only asynchronous PostgreSQL client), `Darkraise.Data.Drivers.SqlServer` (`SqlServerSource`, `SqlServerSourceOptions`, `SqlServerEncrypt`: a BCL-only asynchronous TDS client for SQL Server 2022 and 2025; SQL login and integrated Negotiate, TLS inside pre-login or TDS 8.0 `Strict`, statements in `sp_executesql`, batches and scripts in a driver transaction, the `RESETCONNECTION` reset pipelined with the next command; README §SQL Server driver), `Darkraise.Data.Drivers.MySql` (`MySqlSource`, `MySqlSourceOptions`, `MySqlSslMode`, `MySqlGuidFormat`: a BCL-only asynchronous MySQL 8.4 and 9.7 client; MySqlConnector's keywords, every accepted statement prepared and read in the binary protocol, `COM_RESET_CONNECTION` before a used connection's next rent; `RowReader.LastInsertId` and `DatabaseServerException.ErrorNumber` are its contract additions), `Darkraise.Data.Drivers.Sqlite` (internal, no public type and no SQL yet: a storage engine for SQLite format-3 files, `SqliteDatabase`, `ReadTransaction`, `WriteTransaction`, `BTreeCursor`, `IntegrityCheck` over `.Storage`, `.Pager`, `.Wal`, `.Records`, `.BTree` and `.Freelist`; one process owns a file, every open of it shares one engine, rollback journal (`Truncate` by default) or write-ahead log, tested by `FaultFileSystem` crashes; README §SQLite storage engine), `Darkraise.Data` (the public `DbContext`, `DbSet<TEntity>`, `DbContextOptions`, `DbContextOptions<TContext>`, `DbContextOptionsBuilder<TContext>`, `ModelBuilder`, `PostgresDbContextOptionsExtensions.UsePostgres`, `DatabaseFacade`, `IDbContextTransaction`, `IExecutionStrategy`, `DbUpdateException`, `DbUpdateConcurrencyException` and `DataRegistration.AddDbContext`; the model table and set discovery, saving, finding, transactions with a savepoint per save, the execution strategies and the context's log), `Darkraise.Data.ChangeTracking` (the public `EntityState`, `EntityEntry`, `EntityEntry<TEntity>`, `PropertyValues`; internal: the state manager, identity map, concurrency detector and connection hold), `Darkraise.Data.Metadata` (internal: the runtime model, column binders, materializer, `ScalarValue`, snapshots and keys), `.Metadata.Builders` (the public `EntityTypeBuilder<TEntity>`, `PropertyBuilder<TProperty>`, `KeyBuilder`, `IndexBuilder`), `Darkraise.Data.Sql` (internal: `StoreTypeMapping`, `SqlDialect` and the statement forms), `Darkraise.Data.Providers` (internal: `DatabaseProvider`) `.Providers.Postgres` (internal: the PostgreSQL provider, its store types and shared sources) and `.Providers.MySql` (internal: the MySQL provider, its dialect, store types, schema part, server-settings check and shared sources; public: `MySqlDbContextOptionsExtensions.UseMySql` and `MySqlContextOptionsBuilder` (`ManageDatabase`, `UseQuerySplittingBehavior`) in `Darkraise.Data`, `UseCollation` on `ModelBuilder` and `PropertyBuilder<TProperty>`; the MySQL rules, store types and differences are in the README §MySQL provider and `PORTING.md` §MySQL) and `.Providers.SqlServer` (internal: the SQL Server provider for 2022 and later, its dialect, store types, schema part, JSON lists and shared sources; public: `SqlServerDbContextOptionsExtensions.UseSqlServer` and `SqlServerContextOptionsBuilder` (`ManageDatabase`, `UseQuerySplittingBehavior`) in `Darkraise.Data`, and `ToTable(t => t.HasTrigger(name))` through `TableBuilder<TEntity>`; README §SQL Server provider and `PORTING.md` §SQL Server), and LINQ queries: `DataQueryableExtensions` in `Darkraise.Data` (`ToListAsync` and the other asynchronous terminal operators, `AsNoTracking`, `AsAsyncEnumerable`) over `Darkraise.Data.Query` (internal: the translator, null semantics, the shape cache and the shapers; grouping with aggregates and `HAVING`, the set operations `Union`/`Concat`/`Intersect`/`Except`, subqueries in a lambda, paged `SelectMany` inners, collections and one element in a projection, per-group elements, captured queries spliced by `QuerySplicer`, entity equality and date and time members, through the internal SQL nodes `SqlScalarSubquery`, `SqlSetSource`, `SqlDatePart`, `SqlDateTruncate`, `SqlAtUtc`, `SelectExpression.GroupBy`/`Having` and the filtered and distinct `SqlAggregate`, with `SequenceSteps`, `CollectionBuilders` and `CollectionProjection`), relationships (`HasOne`/`HasMany` on `EntityTypeBuilder<TEntity>`, the public `ReferenceNavigationBuilder`, `CollectionNavigationBuilder`, `ReferenceCollectionBuilder`, `ReferenceReferenceBuilder` and `CollectionCollectionBuilder` in `.Metadata.Builders`, the public `DeleteBehavior` in `Darkraise.Data.Metadata`, `[ForeignKey]`/`[InverseProperty]`, shadow properties through `EntityEntry.Property` returning `PropertyEntry` and `EF.Property` in queries; internal: `RuntimeForeignKey`, `RuntimeNavigation`, `RuntimeSkipNavigation`, the navigation accessors, `JoinRow`, `RelationshipIndex`, `NavigationFixer`, `GraphWalker`, `DeleteBehaviors`, `SaveGraph`, `SaveLevels` and `SaveChain`, whose PostgreSQL chained save is `PostgresContextOptionsBuilder.UseChainedSaves`), joins and Include (`Include`, `ThenInclude`, `AsSplitQuery`, `AsSingleQuery` in `DataQueryableExtensions` over `Darkraise.Data.Query.IIncludableQueryable`, the public `QuerySplittingBehavior` set by `UseQuerySplittingBehavior`; internal: the SQL tree's `SqlJoinSource` and `SqlRowNumber`, `IncludeNode`), explicit loading (`EntityEntry<TEntity>.Reference`/`.Collection`, the public `NavigationEntry`, `ReferenceEntry<TEntity, TProperty>`, `CollectionEntry<TEntity, TProperty>`; internal: `INavigationLoader`, `NavigationLoader`), raw SQL (`FromSql`/`FromSqlRaw` in `DataQueryableExtensions`, `Database.SqlQuery<T>`/`SqlQueryRaw<T>`/`ExecuteSqlAsync`/`ExecuteSqlRawAsync`, keyless entity types through `HasNoKey()`/`ToView`; internal: `RawQueryRootExpression`, `RowTypes`, `RawBinder`, `RawSqlExecutor`), schema creation (`Database.EnsureCreatedAsync`/`EnsureDeletedAsync`, the public `PostgresContextOptionsBuilder.ManageDatabase`; internal: `SchemaManager`, `SchemaOperations`, the DDL operations of `Darkraise.Data.Sql`, `Providers.DatabaseSchema`), bulk statements (`ExecuteUpdateAsync`/`ExecuteDeleteAsync` in `DataQueryableExtensions` over the public `Darkraise.Data.Query.UpdateSettersBuilder<TSource>`, one parameterized `UPDATE` or `DELETE` in a direct or a keyed form; internal: `BulkMarkers`, `QueryTranslator.Bulk`, the SQL nodes `UpdateExpression` and `DeleteExpression`, `BulkExecutor`), concurrency tokens (`IsConcurrencyToken`/`IsRowVersion` on `PropertyBuilder<TProperty>`, `[ConcurrencyCheck]`/`[Timestamp]`; the row version is a `uint` mapped to PostgreSQL's `xmin`; a conflict is resolved through `EntityEntry.CurrentValues`/`OriginalValues`/`GetDatabaseValuesAsync`/`ReloadAsync` and the public `PropertyValues`; internal: `EntryPropertyValues`, `ArrayPropertyValues`, `IEntryReader`) and user savepoints (`SupportsSavepoints`, `CreateSavepointAsync`/`RollbackToSavepointAsync`/`ReleaseSavepointAsync` on `IDbContextTransaction`). Its layer table, guard rules G1 to G8, the driver's usage notes (sample, TLS, limits, reset, prepared statements), the model's mapping rules, store types and startup failures, saving (states, generated values, round trips, failures, cancellation, transactions, retries, sensitive data, concurrency tokens, savepoints), queries (grouping, set operations, subqueries, collections, captured queries, entity equality, date members, bulk updates and deletes), raw SQL, schema creation and relationships are in `src/Darkraise/Data/README.md`; `tests/Darkraise.Tests/Data/Guards` enforces the guards. The module references nothing in `Darkraise.Jobs`; the Jobs module's database store (`src/Darkraise/Jobs/Storage/Database`) uses it through its public API and the internal `DbContext.ModelVariant`, which puts the store's table prefix and schema into the model cache's key.
- Common utilities: `ActionResult<T>`, `OperationResult`, `PaginationData`, `PaginationParams`, `PaginationResult<T>`, `DebounceDispatcher`, `PauseToken`/`PauseTokenSource`, `InterruptionToken`/`InterruptionTokenSource`, `DarkraisePropertyChangedBase`, `IBuilder<T>`, `Reporter`, `ProgressStatus`, `Constants` (shared `JsonSerializerOptions`)

### Win32UI Framework (`Darkraise.Win32UI`)

Pure Win32/Direct2D desktop UI framework — zero WPF/WinForms dependencies, NativeAOT compatible (`IsAotCompatible`), `AllowUnsafeBlocks`.

- **Application/** - `DarkraiseApplication` (DI, ViewModel scanning, message loop, `Run(args)`/`RunAot(args)`, single instance with argument forwarding: `SingleInstance`, `ForwardArguments`, `OnArgumentsForwarded`), `ApplicationConfiguration`, `ApplicationBootstrapper`
- **Controls/** - 90+ controls (representative, not exhaustive): `Window`, `Button`, `Label`, `TextBox`, `CheckBox`, `RadioButton`, `ComboBox`, `ListBox`, `DataGrid`, `TreeView`, `Slider`, `ToggleSwitch`, `SegmentedControl`, `DatePicker`, `Calendar`, `Card`, `ProgressBar`, `Menu`, `ToolBar`, `ScrollViewer`, `Icon`, `Animate`, `Toast`, `Divider`, `ContextMenu`, plus `Sidebar`, `Popover`, `Tooltip`, `Drawer`/`Sheet`, `Dialog`/`AlertDialog`, `Accordion`, `Collapsible`, `Carousel`, `Panel`, `Alert`, `Banner`, `Avatar`, `Badge`, `ColorPicker`, `MultiSelect`, `TagsInput`, `RatingGroup`, `Steps`, `Resizable`, `Skeleton`, `Spinner`, `Chart`, `QrCode`, `WindowChrome`/`WindowTitleBar`, and **`CodeDisplay`** (a full syntax-highlighting code editor: completion, diagnostics, refactoring, multi-caret, folding, find/replace). Some controls live in subfolders, e.g. `TabControl` under `Controls/Tabs/` and `CodeDisplay`'s feature modules under `Controls/{CodeHighlighting,Completion,Diagnostics,Refactoring,Snippets,...}/`.
- **Builder/** - Fluent builder API via static `View` factory: `View.Button("OK")`, `View.Stack(Orientation.Vertical, ...)`, `View.Panel(...)`. Each control has a `*Builder` class
- **Layout/** - Layout managers: `StackLayout`, `DockLayout`, `GridLayout`, `FlowLayout`. Types: `Margin`, `Padding`, `Size`, `Rectangle`
- **Graphics/** - `IDrawingContext`, `ThemeRenderer`, `BoxStyle` (CSS-like box model), `BoxShadow`, `CornerRadius`, `Color`, `SvgPathParser`, `VisualTreeRenderer`, `TransitionEngine`, `FrameScheduler`. **Direct2D/**: COM interop for hardware-accelerated rendering (`D2DFactoryManager`, `Direct2DDrawingContext`, `D2DPathBuilder`, `DWriteTextMeasurer`)
- **Theming/** - `ThemeManager`, `ThemeTokens`, `SurfaceTokens`, `ColorSet`, `AccentColor`, `FontSize`, `AppTheme`, `ColorHelper`, `MotionSettings` (`Override` replaces the system's animation setting for the process)
- **Mvvm/** - `ViewBase<TViewModel>` (builds control tree via `BuildView`), `ViewLocator` (convention: `FooViewModel` → `FooView`), `DataTemplateBinder`
- **Binding/** - `BindingEngine`, `Binding`, `CollectionBinding`, `BindingExtensions`
- **Dialogs/** - `DialogService`, `MessageDialog`
- **Core/** - `MessageLoop`, `NativeWindow`, `WindowClass`, `InputRouter`, `HitTestEngine`, `FocusManager`, P/Invoke: every Win32 import of the assembly, Automation's included, in `NativeMethods.<Dll>.cs` (one entry point, one declaration; `InteropDeclarationTests` guards it), `NativeConstants`, `NativeStructs`
- **Input/** - `DragSession` (a drag from one control to another inside a window), `IDropTarget`, `DragData`, `DragEffects`; opting a control in: `docs/win32ui/extending-controls.md` section 6
- **Forms/** - Form-model infrastructure (`FormModel`) for structured form data
- **Registration/** - `Win32UIRegistration.AddWin32UI()`
- **Generators** (`Darkraise.Win32UI.Generators`) - Source generator project: `DruiGenerator` (`IIncrementalGenerator`) compiles `.drui` XML markup into Win32UI control trees (schema in `DruiSchema.xsd`)
- **Diagnostics/** - `CrashDump` (local minidumps: a self-dump runs a helper copy of the executable, which answers `CrashDump.HelperSwitch` through `TryRunHelper` first thing in `Main`; `TryWriteFor` dumps another process), `DumpKind`, `FrameTimings` (raised per painted frame by `Window.FrameTimed`: layout, record, paint and present time, counted only while the event has a subscriber). CS1591 is an error in this folder (its own `.editorconfig`).
- **Imaging/** - the engine's Windows half (WIC JPEG/TIFF/GIF codecs, DirectWrite text and fonts): `WindowsImaging`, `UseWindowsImaging()`, `AddWindowsCodecs()`, `WindowsCodecStore`, namespace `Darkraise.Win32UI.Imaging`; `Direct2DSvgRasterizer` (`ISvgRasterizer` through Direct2D, Windows 10 1703+).
- **Rendering/** - `Direct3DRenderer` (`IModelRenderer` on Direct3D 11, offscreen, agreeing with the software renderer within `models/direct3d`) and `ModelRenderers.CreateDefault()` (Direct3D when a device exists, else software), namespace `Darkraise.Win32UI.Rendering`.
- **Asset controls** (in `Controls/`, builders on `View`) - `ThumbnailGrid` (virtualised thumbnails through a loader), `ImageInspector`, `ModelView` (orbit camera, clips, skeleton), `ModelInspector` (a `TreeView` of a model), `WaveformView` (with `AudioPlayer`, WASAPI, in `Audio/`); README section "Asset controls" in `src/Darkraise.Win32UI/README.md`.
- **Controls/Web/** (namespace `Darkraise.Win32UI.Controls.Web`) - `WebView` over core's `WebPage`: Direct2D painting (`DisplayListPainter`), DirectWrite measuring, input, the live field editor and `AutoReload`; README section "Web pages".
- **Audio/** - MP3 through Media Foundation's source reader (`MediaFoundationAudioDecoder`; imports in `NativeMethods.Mfplat.cs`/`.Mfreadwrite.cs`), `WithWindowsAudio()` on an `AudioDecoderRegistry`, DI `AddWindowsAudio()`, namespace `Darkraise.Win32UI.Audio`.
- **Automation/** - Low-level Windows automation primitives (zero deps):
  - `Elements/` - `UIElement`, `UIElementFinder`, `ElementRole`, `ElementState`
  - `Windows/` - `WindowHandle` (Find, properties, actions; an action that takes a token posts its request and returns a `WindowActionResult`, so a hung window cannot hold the caller), `WindowFinder`, `ChildWindowFinder`, `WildcardMatcher`
  - `Input/` - `Clipboard` (each call opens it with a message-only window of its own), `Keyboard`, `Mouse`, `InputBlocker`, `KeyCode`, `RegisteredHotkey`, `InputBlockedException` (thrown for input Windows does not take when `AutomationSettings.ThrowOnBlockedInput` is set)
  - `Screen/` - `ScreenCapture`, `ScreenInfo`, `ImageFinder` (`TemplateMatcher`: averages of pixel blocks rule positions out, and the rest are scored exactly, so it finds what scoring every position finds), `ImageData`, `PixelColor`, `ColorFinder`
  - `Screen/`, graphics capture - `CaptureOptions.GraphicsCapture` reads a window through Windows Graphics Capture by vtable slots (`GraphicsCaptureInterop`), also while it is covered; `WindowCaptures` keeps at most four captures open, one per window
  - `Capture/` - `WindowPicker`, `ElementPicker`, `RegionPicker` (`PickedRegion.Window`: the window under the region's middle), `PointPicker` over a full-screen snapshot
  - `Ocr/` - `OcrFinder`, `OcrText`, `OcrResult`, `OcrWord`; `IOcrEngine` with `WindowsOcrEngine` (Windows.Media.Ocr by vtable slots, `WindowsOcrInterop`; `OcrTiles` for large pictures) and `TesseractOcrEngine` (an installed one, by function pointers)
  - `Triggers/` - `TriggerManager`, `HotkeyTrigger`, `AutotextTrigger` (its `Scope` is followed; `AddAutotext` takes one that has it set), `MouseTrigger`, `WindowTrigger`, `WinEventHook`
  - `Dialog/` - `AutomationDialog` (MessageBox, input, file dialogs, color picker, font chooser)
  - `FileSystem/` - `FileSystemHelper`, `ShortcutFile`, `SpecialFolders`, `PathName`, `FileWatcher`
  - `Os/` - `RegistryHelper`, `Sound`, `Computer`, `OsVersion`, `UacInfo`, `Osd`, `PopupMenu`
  - `Process/` - `ProcessHelper`, `ProcessLauncher` (`ProcessOutput.StartError`), `ConsoleProgram` (runs a console program without a window, within `ConsoleLimits`, and returns its output as bytes), `ProcessMemory`
  - `Types/` - `AutoPoint`, `AutoRect`, `Coord`
  - `AutomationSettings`, `AutomationWait`, `Timer`, `PerfTimer`

### Testing Framework (`Darkraise.Testing`, `Darkraise.Testing.Generators`, `Darkraise.Testing.Platform`)

The repository's own test framework (`net10.0`, no dependency, no reflection, AOT-compatible, not packed; `src/Darkraise.Testing/README.md`). A test project is one executable that runs the same way under the JIT and with NativeAOT.

- **Running/** (`Darkraise.Testing.Running`) - `TestCase` (id, display name, group, resources, traits, timeout, skip, body), `TestRunner.RunAsync` (a worker cap; one test per group, a resource held by one test, `RunsAlone`; timeouts and an early end, code 4, when a test does not stop), `TestHost.RunAsync` (the command line and exit codes; the two-argument overload listens for SIGINT and SIGTERM), `TestRunOptions`, `TestRunSummary`; `TestClassCases` and `TestCaseNames` are public for the generated registry only (the shared helpers every generated class calls).
- **Reporting/** (`Darkraise.Testing.Reporting`) - the journal (one line per event, flushed; `--report-from` rebuilds the reports after a crash), TRX (the subset `tools/ci-summary.py` reads) and JUnit.
- Root namespace `Darkraise.Testing` - xUnit's names: `Fact`, `Theory`, `InlineData`, `MemberData`, `Trait`, `Collection`, `CollectionDefinition`, `TheoryData<…>`, `Assert` (the overloads of the census in the README, same outcome as xUnit 4.0.2), `Record`, `TestContext`, `ITestOutputHelper`, `IAsyncLifetime`.
- **Darkraise.Testing.Generators** (`netstandard2.0`, Roslyn 4.8.0) - `TestRegistryGenerator` writes `DarkraiseTestRegistry.Build()` and a `Main` from the attributed methods, reports `DRTEST001`-`DRTEST014`, and an internal suppressor hides CA1822 on test methods. Its only public type is the generator. When the compilation references `Darkraise.Testing.Platform`, the `Main` it writes runs the platform instead.
- **Darkraise.Testing.Platform** (`net10.0`, AOT-compatible, not packed) - the Microsoft Testing Platform 2.5.1 adapter: `DarkraisePlatform.RunAsync(args, cases, addExtensions)` maps each case to a test node (uid = id, source location, traits) and runs `TestRunner` under the platform, so a project that opts in (README §Platform: `IsTestingPlatformApplication`, `GenerateTestingPlatformEntryPoint=false`, `GenerateSelfRegisteredExtensions`, the adapter and the platform packages) gets `dotnet test`, Test Explorer, the platform's TRX, coverage under the JIT, `--shard`, the journal and JUnit. Session failures exit 10.

### External Dependency Projects

- **Darkraise.DataProvider.EFCore** - EF Core `BoundedContext`, `DataProviderRegistration` (`AddBoundedContext<T>()`), repository/interceptor implementations
- **Darkraise.DataProvider.EFCore.{SqlServer,Postgresql,Sqlite,MySql}** - Database providers
- **Darkraise.Jobs.EFCore** - `EfCoreJobStorage` (`UseEfCoreStorage()` on `JobsBuilder`), `EfCoreJobStorageOptions` (TablePrefix, Schema, AutoCreateTables)
- **Darkraise.Logging.Serilog** - Serilog sink adapter
- **Darkraise.Logging.OpenTelemetry** - OpenTelemetry enricher
- **Darkraise.WpfEx** - WPF framework (zero third-party deps, custom MVVM):
  - `DarkraiseApplication`, `ApplicationBootstrapper`, `ApplicationConfiguration`, `ApplicationExitCodes`, `DarkraiseTheme` (static: `SetPrimaryColor`/`ResetPrimaryColor`, font customization), `RelayCommand`/`RelayCommand<T>`
  - **Mvvm/** - WPF-specific MVVM: `IWindowManager`, `WindowManager`, `ViewLocator` (convention: `FooViewModel` → `FooView`), `ViewModelPresenter`, `DataTemplateBinder` (the `IScreen`/`IConductor`/`OneActiveConductor` abstractions come from core `Darkraise.Mvvm`)
  - **Theming/** - `ThemeManager` (Light/Dark runtime switching), `AppTheme`, `AppAccent` (15 preset accents: Red→Rose), `AccentColor`, `DarkraiseThemeDictionary` (XAML Theme/Accent properties), `ColorHelper` (RGB↔HSL, WCAG luminance, contrast), `WindowChromeHelper`. 30 themed control styles in `Themes/Controls/`.
  - **Dialogs/** - `IDialogService`, `WindowDialogService` (default impl using `IWindowManager`), `DialogResult`, `MessageIcon`, `DialogButtons`, `DialogSettings`, `MessageDialogViewModel`/`MessageDialogView`
  - Uses core `DarkraiseScreen` (lifecycle: `OnInitializedAsync`/`OnActivatedAsync`/`OnDeactivatedAsync`, `Resolve<T>()`, `Logger`, `Dialog`, `IsBusy`/`RunBlockUITask`) — defined in `Darkraise.Mvvm`, not WpfEx
  - **Controls/** - `DarkraiseIcon` (`IconKind` ~1900 icons from the Lucide set, `IconData`, `GeometryKey` for custom geometry resources, `IsFilled`, `StrokeThickness`, static Geometry caching), `Animate` (`AnimationType`: Spin/Bounce/Pulse/Ping, `IsActive`, `Duration`), `HotKey` (record struct), `HotKeyTextBox`, `NumericTextBox`, `Pagination`
  - Converters (`BooleanConverterBase<T>`, `CasingConverter`, `EqualityToBooleanConverter`, `InverseBooleanToVisibilityConverter`, `NullableToVisibilityConverter`, `TotalPageToVisibilityConverter`), Extensions (`DataGridAssist`, `TextBoxAssist`)
  - ViewModel bases: `CollectionViewModelBase`, `ListViewModelBase` (with default `IDialogService`-based `ShowEditor`/`DeleteConfirmation`), `EditorViewModelBase`, `PaginationViewModel`
  - Utils: `ResourceMutex` (single-instance), `ViewModelDetector`, `ViewModelRegistration`
  - Attributes: `[Editor]` (WpfEx-specific, extends core `TransientViewModel`); `[RootViewModel]` and `[ViewModel]` come from core `Darkraise.Mvvm`
- **Darkraise.Api** - ASP.NET Core: `DarkraiseApi`/`DarkraiseApiBuilder`, extension methods for auth, logging, validation, business, CQRS, data provider. Swagger and its UI are mapped only in the Development environment unless `WithSwagger()` is called (`EnableSwagger` is `bool?`).

### Tests & Samples

- **Darkraise.Tests** - xUnit tests for the portable core (`net10.0`) that stay off the framework host, acceptance files apart: the engine's portable tests (`Imaging/`, against a fake text backend), Data, Api, Aot, Benchmarks, `Games/DontStarve`, the reflection guards (`CorePortabilityTests`, `CoreAotGuardTests`, `TimingTraitTests`, `ReflectionFallbackTests`, `EpubNamespaceTests`, `ManualClockGuardTests`), `QuestModelCopyTests`, `MigrationBaselineTests` (every test of the migration baseline runs on exactly one host) and the testing framework's own tests (`Testing/`, with `Xunit.Assert` as the oracle of every assertion); CI runs it on Windows, Ubuntu and macOS
- **Darkraise.Acceptance.Tests** - the portable core's acceptance tests (`net10.0`, xUnit v3 on the Microsoft Testing Platform, referencing `Darkraise.Tests` for its helpers): every C# file whose name contains `acceptance`, moved from `tests/Darkraise.Tests`; every test class's full name contains `Acceptance` (`AcceptanceNamingTests`). `tools/test.sh --project core` and the CI shards run it beside `Darkraise.Tests`. Not packed.
- **Darkraise.Core.Tests** - the core suite's portable tests on `Darkraise.Testing` (`net10.0`, executable `darkraise-core-tests`, NativeAOT-publishable, 9,105 tests): `IO`, `Text`, Assets, Audio, Models, Git, Jobs, Net, Settings, Helpers, `Games/SpaceRanger`, Documents, DependencyInjection, Mailing, Crawling, Mvvm, Telegram, Configurations, Extensions, Logging, Business, Serialization, the root files and the Timing guard, moved from `Darkraise.Tests` with only the edits of src/Darkraise.Testing/README.md §Moving a file from xUnit; `Darkraise.Tests.AskpassHost` is copied beside the binary and its NativeAOT publish; it runs on the Microsoft Testing Platform through `Darkraise.Testing.Platform` (under the JIT it keeps dynamic code on, for coverage); `tools/test.sh --project core`, `dotnet test --project` and the CI framework steps run it. Not packed.
- **Darkraise.Testing.Fixture** - the framework's fixture app (`darkraise-testing-fixture`): one class per kind (`pass`, `fail`, `skip`, `cancel`, `block`, `block-foreground`, `failfast`, `slow`, `readme`, `after`), started as a child process by `Darkraise.Tests.Testing.Containment` and `ReadmeTests`; `ReadmeSamples.cs` holds the README's samples. Not packed.
- **Darkraise.Testing.Platform.Fixture** - the same fixture classes on the platform adapter (`darkraise-testing-platform-fixture`, `IsTestingPlatformApplication` and `IsTestProject` false so no Test Explorer or solution-wide `dotnet test` runs it), started by `Darkraise.Tests.Testing.Platform.PlatformFixture`. Not packed.
- **Darkraise.Testing.Platform.AcceptanceHost** - the sharding acceptance app (`darkraise-testing-platform-acceptance-host`): twelve hand-built groups of four cases sharing two resources, run through `DarkraisePlatform.RunAsync`; the acceptance test A9 builds it and compares its `--shard` runs (`IsTestingPlatformApplication` and `IsTestProject` false). Not packed.
- **Darkraise.Win32UI.Scenes** - the fixed-scenes runner (`net10.0-windows`, executable `win32ui-scenes`, NativeAOT-publishable, public API only): five scenes (`cards-50`, `list-scroll`, `animation`, `code-edit-10mb`, `grid-sort-100k`) driven in a real window, reporting medians with their spread from `Window.FrameTimed`; run by `tools/scenes.sh` and the `scenes=true` dispatch (`tests/Darkraise.Win32UI.Scenes/README.md`). Not packed.
- **Darkraise.Win32UI.Tests** - xUnit tests for Win32UI (controls, layout, theming, the `CodeDisplay` editor), Automation, CrashDump, the source generators and the engine's Windows tests (WIC, DirectWrite, system codecs, benchmarks) (`net10.0-windows`)
- **Darkraise.Imaging.Benchmarks** - the engine's benchmark harness (`net10.0-windows`) and its twenty-two rows with their targets (`targets/imaging-benchmarks.json`), nineteen moved from darkfoto and three added since; `Darkraise.Imaging.Benchmarks.Runner` (`imaging-bench`) runs them through `tools/bench-imaging.sh`. darkfoto's `dfverify bench` measures them alongside its own rows.
- **Darkraise.Benchmarks** - the portable NativeAOT harness (`net10.0`, `darkraise-bench`) that times codec, resampling and colour rows against native references (libpng, `stb-resize`, `lcms2`, PDFium for JBIG2, libjxl, libtiff) from a `ci.yml` `bench=true` dispatch, driven by `tools/benchmarks/run.py` (`tests/Darkraise.Benchmarks/README.md`); distinct from the Windows editor harness `Darkraise.Imaging.Benchmarks`.
- **Darkraise.Imaging.Testing** - the engine's test support (`net10.0`, core only): image comparison, tolerance tables, asset registers, `VerificationAssets`, `TestEngines` (portable, with `FakeTextBackend`; a Windows test host registers the Windows backends with `TestEngines.Use`) and shared fixtures. Not packed.
- **Darkraise.AotTests** - the NativeAOT check app (`net10.0`, `darkraise-aot`, its checks run as cases of `Darkraise.Testing`'s runner, with a journal beside `--results`): every programme module of core and every SIMD kernel at the scalar, 128-bit and 256-bit widths, run natively in the Linux job and the `aot=true` legs and under the JIT by `Darkraise.Tests.Aot.CheckRegistryTests`; `ModuleGuardTests` and `SimdGuardTests` fail until a new module or kernel has its check (`tests/Darkraise.AotTests/README.md`). Not packed.
- **Darkraise.Data.Testing** - the data module's behaviour suite (`net10.0`, no test framework and no package, AOT-compatible): `DatabaseServers` reads the announced servers, `BehaviourSuite.All` lists the behaviour tests written once for every provider, and the core suite runs them through `Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests`. Not packed.
- **Darkraise.Data.AotTests** - the NativeAOT host of the behaviour suite (`net10.0`, console app `darkraise-data-tests`, no package): `SuiteHost` runs `BehaviourSuite.All` against the announced servers, prints one line per result and writes a TRX subset `tools/ci-summary.py` reads; the core suite tests it through internals (`tests/Darkraise.Tests/Data/Aot`). Not packed.
- **Darkraise.Data.Sample** - the data module's sample app (`samples/Darkraise.Data.Sample`, `net10.0`, executable `darkraise-data-sample`, NativeAOT-publishable, public data API only through `AddDbContext`): eleven self-checking scenarios (schema, create, read, query, projection, update, delete, raw SQL, transaction, constraint, cleanup) against PostgreSQL, MySQL or SQL Server, run in the Linux job and the Windows dispatch; `Darkraise.Tests.Data.Porting.SampleUsageTests` holds its uses to the porting guide (`src/Darkraise/Data/PORTING.md`). Not packed.
- **Darkraise.ThemeDemo** - WPF theming and UI component showcase (fonts, colors, typography, buttons, text input, selection, lists, containers, range, menus, icons, animation, dialogs, misc)
- **Darkraise.Win32UIDemo** - Win32UI framework demo app (inputs, theming, shell navigation)
- **Darkraise.WebViewer** - the web page viewer (`samples/Darkraise.WebViewer`, executable `darkraise-webview PAGE.html`, NativeAOT-publishable; `--capture` writes a PNG for the pixel comparison); its view is shared with the demo's "Web viewer" page (`samples/Shared/WebViewer`)
- **Darkraise.AutomationHelper** - Automation companion tool (Window Finder, Element Inspector, Screen Capture, Color Picker, Input Recorder)

## Common Patterns

### Dependency Injection

```csharp
var container = new ServiceContainer();
container.AddSingleton<IMyService, MyService>();
container.AddTransient<ITransient, TransientImpl>();
container.AddSingleton<IComplex>(r => new Complex(r.GetRequiredService<IDep>()));
container.AddLogging(b => b.MinimumLevel(LogLevel.Debug).AddConsoleSink().AddFileSink("logs/app.log"));
var service = container.GetRequiredService<IMyService>();
using var scope = container.CreateScope();
```

### WPF Application

```csharp
// App.xaml.cs — DarkraiseApplication handles DI, ViewModel scanning, view registration
public class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.AddSingleton<IMyService, MyService>();
    }
}

// ViewModel — use Resolve<T>(), Logger, lifecycle hooks, IsBusy
[RootViewModel]  // marks as the root shell ViewModel
public class ShellViewModel : OneActiveConductor<DarkraiseScreen>
{
    protected override async Task OnInitializedAsync(CancellationToken ct)
    {
        await ActivateItemAsync(Resolve<HomeViewModel>());
    }
}

public class HomeViewModel : DarkraiseScreen
{
    protected override async Task OnInitializedAsync(CancellationToken ct)
    {
        await RunBlockUITask(async () =>
        {
            var service = Resolve<IMyService>();
            Logger.Information("Loading data...");
        });
    }
}
```

### Business Actions

```csharp
public class CreateUserAction(MyContext context)
    : Business<MyContext>.Action<CreateUserArgs, User>(context)
{
    public override async Task<User> Handle(CreateUserArgs args, CancellationToken ct = default)
    {
        var repo = Repository<User>();
        repo.Add(new User { Name = args.Name });
        await SaveChangesAsync(ct);
        return user;
    }
}
container.AddBusinessAction<CreateUserAction>();  // also resolvable by its IBusinessAction sub-interfaces
```

### BoundedContext Registration

```csharp
registry.AddBoundedContext<MyContext>()
    .UseProvider(SqlServerProvider.Instance)
    .UseConnection(connectionString)
    .ConfigureModel(mb => mb.Entity<User>().ToTable("Users"))
    .AddInterceptor<AuditInterceptor>()
    .Build();
```

### CQRS

```csharp
container.AddQueryHandler<GetUserQuery, User, GetUserHandler>();          // one call per handler; a different second
container.AddCommandHandler<CreateUserCommand, CreateUserHandler>();      // handler for the same request type throws
using var scope = container.CreateScope();                               // the dispatcher and handlers are scoped
var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();
var result = await dispatcher.Query(new GetUserQuery(userId));
await dispatcher.Execute(new CreateUserCommand(userData));
```

### REST HTTP Client

```csharp
using var client = new RestClient(o => { o.BaseUrl = new Uri("https://api.example.com"); });
var response = await client.Get("users").AddQueryParameter("page", "1").AcceptJson().ExecuteAsync<UserList>();
var created = await client.Post("users").WithJsonBody(new { Name = "Alice" }).WithBearerToken("token").ExecuteAsync<User>();
container.AddRestClient(o => { o.BaseUrl = new Uri("https://api.example.com"); });
```

With a retry policy (`RestClientOptions.Retry`), GET, HEAD, OPTIONS, TRACE, PUT and DELETE replay as before, and any
other request only on 429 or on a failed name lookup or refused connection, unless it is built with
`WithSafeToRetry()`. The rule is the retry policy's alone: the .NET handler may still resend a request on a dead
pooled connection. `ExecuteAsync` reports a transport failure or timeout as status 0 with the cause in
`ErrorException`. `RestClientOptions.MaxResponseBytes` (64 MiB, counted after decompression, `ExecuteAsync` only)
caps the buffered body: a larger one leaves the status and headers, no content, and an `HttpRequestException` with
`HttpRequestError.ConfigurationLimitExceeded`. `RestClientOptions.PooledConnectionLifetime` (two minutes) closes a
pooled connection that long after it was opened.

### Mailing

```csharp
using var client = new DefaultSmtpClient(new SmtpOptions
{
    Host = "smtp.example.com", Port = 587, SocketType = SmtpSocketType.StartTls,
    Username = "user@example.com", Password = "password",
});
var message = new EmailMessage("Subject", "Body") { From = new MailAddress("sender@example.com") };
message.To.Add(new MailAddress("recipient@example.com"));
var result = await client.SendAsync(message);
```

### Background Jobs

```csharp
public class MyJob : IJob
{
    public async Task ExecuteAsync(JobContext context, CancellationToken ct = default) { /* ... */ }
}
public class ReportJob : IJob<ReportArgs> { /* ExecuteAsync(ReportArgs args, JobContext context, CancellationToken ct) */ }
[JsonSerializable(typeof(ReportArgs))] internal partial class JobsJsonContext : JsonSerializerContext;

container.AddJobs(o => { o.WorkerCount = 4; o.TypeInfoResolver = JobsJsonContext.Default; })
    .ConfigureFileStorage(f => f.Directory = "data/jobs")  // database: .UseDatabaseStorage(db => db.UsePostgres(connectionString)) or db.UseMySql(…) or db.UseSqlServer(…)
    .AddJob<MyJob>()
    .AddJob<ReportJob, ReportArgs>();
var server = container.GetRequiredService<IJobServer>();
await server.StartAsync();
var client = container.GetRequiredService<IJobClient>();
await client.EnqueueAsync<MyJob>();
await client.ScheduleAsync<MyJob>(TimeSpan.FromMinutes(30));
await client.AddRecurringAsync<MyJob>("daily", CronExpression.Predefined.Daily);
await client.EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs(2026));
```

Enqueueing a job type that was not registered with `AddJob` throws, and a stored job whose type no server registered
fails without retry, so every server sharing a job store registers every job type stored in it.
`JobsOptions.TypeInfoResolver`, `RestClientOptions.TypeInfoResolver` and `SettingsOptions.TypeInfoResolver` take a
source-generated `JsonSerializerContext` listing the types they serialize; a `PublishAot` project must supply one even
under the JIT, where reflection-based JSON is off too.

- **Claims:** `FileJobStorage.FetchNextJobAsync` gives a job an internal claim (`ClaimId`, `HeartbeatAt`); its
  worker renews it every `AbandonedJobTimeout / 4`. An update under another claim is refused, so a worker that lost its
  claim writes no outcome, and the sweep re-enqueues only a job whose claim went unrenewed for `AbandonedJobTimeout`.
  `DatabaseJobStorage` keeps the same claims in its `ClaimId` and `HeartbeatAt` columns and writes each claim, renewal
  and requeue as one conditional statement. `EfCoreJobStorage` has neither claims nor heartbeats until the EF Core
  bridge epic (M14).
- **Jobs in PostgreSQL:** `.UseDatabaseStorage(db => db.UsePostgres(connectionString), s => s.AutoCreateTables = true)`
  on the builder replaces the file storage (retries on, the database's default isolation level READ COMMITTED). The
  store's own three tables are frozen in shape and are not those of `Darkraise.Jobs.EFCore`, whose tables it refuses;
  a host that wants a wrong connection to fail its start-up calls `DatabaseJobStorage.EnsureCreatedAsync` before
  `IJobServer.StartAsync`. Servers sharing a database keep `AbandonedJobTimeout` equal and well above their clocks'
  skew (`src/Darkraise/Jobs/Storage/Database/README.md`).
- **Jobs in SQL Server** (`db.UseSqlServer(…)`): turn `READ_COMMITTED_SNAPSHOT` on for the database. Without it the store is
  still correct, but concurrent fetches deadlock and retry (sixteen workers claiming 200 jobs: about 100 deadlocks and 25 s,
  against none and 5 s).
- **A body that never returns** keeps its claim renewed, its job `Processing` and its worker busy until the process
  ends; the sweep does not run it again while its server runs. A `StopAsync` that times out stops renewing its
  claim, so a server started again in the same process may run it again once the sweep re-enqueues it.
- **A shared directory:** every process runs the same version (an older build drops every claim when it writes, so
  the newer servers' running jobs are cancelled and run again), the same `AbandonedJobTimeout`, and clocks that
  agree. Stop an older process before a newer one starts on the directory.
- **Corrupt files:** every write keeps the previous content as `<file>.bak`. An unreadable `jobs.json` or
  `recurring.json` is restored from it (the unreadable copy kept as `<file>.corrupted-<hash>`, a warning on the
  `Jobs.Storage` logger), or every operation throws `JobStorageCorruptedException` until both files are repaired or
  deleted; an unreadable history file with no readable backup restarts empty. Deleting `jobs.json` by hand restores
  it from `jobs.json.bak`: delete both to empty the queue. A restore loses the last write: a job whose completion was
  that write runs again, and an enqueue it acknowledged is gone.
- **Recurring jobs** advance with `TryAdvanceRecurringJobAsync` (compare-and-swap on `NextExecutionAt`), so an
  occurrence fires once across servers sharing a store, and one removed while firing stays removed.
- A store decorator forwards `RenewClaimAsync`, `RequeueAbandonedJobsAsync` and `TryAdvanceRecurringJobAsync`: their
  default interface bodies have no claims and no compare-and-swap.

### Job cancellation

- `IJobClient.CancelAsync(jobId)` is the only supported way to cancel a job.
- Cancellation is **terminal**: a cancelled job is never retried. Use `RequeueAsync` to run it again.
- A job body should observe its `CancellationToken` and return, or let `OperationCanceledException`
  propagate. Both reach `JobState.Cancelled`.
- `IJobCancellationSignal` is **process-local**. Cancelling a job running on another server records
  `CancellationRequestedAt` but does not interrupt it. Add a storage-polling signal when a
  multi-server deployment actually needs one.
- `DeleteAsync` on a running job stops it on any server (file store and database store): on this server at once,
  through its token; on another, at the next claim renewal, which finds the claim gone and cancels the body. A body
  on another server, or one that ignores its token, can still overlap a `RequeueAsync`.
- A cancelled, deleted or permanently failed parent fails its **whole continuation chain** (`Failed`, reason
  `Parent job '<id>' permanently failed`); `RequeueAsync` on the parent does not bring them back.
- `JobsOptions.ShutdownTimeout` (default 30 s) bounds `StopAsync`. A job still running at the timeout is named in a
  warning, loses its claim renewal and stays `Processing` until the sweep re-enqueues it after `AbandonedJobTimeout`;
  its late outcome is refused once the sweep has re-enqueued it (one written before then is kept).
  `Timeout.InfiniteTimeSpan` waits without a bound.

### Job timeouts and retries

- `[JobTimeout(seconds)]` applies to both `IJob` and `IJob<TArgs>`. A typed job's `ExecuteAsync`
  is invoked *inside* the timeout wrapper so it receives the timeout-linked token; do not
  refactor that invocation back out, which is what silently disabled the timeout before.
- A timed-out job is a **failure** and is retried; a cancelled job is terminal and is not.
- `[JobRetry(maxRetries, RetryBaseDelaySeconds = n)]` sets the per-job backoff base. Omit it and
  `JobsOptions.RetryBaseDelay` applies.
- Recovery of a job whose server died is bounded by `AbandonedJobSweepInterval` plus
  `AbandonedJobTimeout` after its last claim renewal, not by `MaintenanceInterval`.
- `AbandonedJobTimeout` takes a positive value or `Timeout.InfiniteTimeSpan`; `MaintenanceInterval` and
  `AbandonedJobSweepInterval` take 1 ms to 4,294,967,294 ms or Infinite (that loop never runs); a setter refuses any
  other value with `ArgumentOutOfRangeException`. Claims renew every quarter of the timeout, at least 1 ms apart. An
  Infinite timeout never re-enqueues and renews no claim: every server sharing the store must set it (a finite
  server's sweep runs an Infinite server's bodies again), a delete or cancel on another server no longer stops a
  body, and a lost claim is not detected.

### HTML Parsing + XPath

```csharp
var doc = HtmlParser.Parse("<html><body><div id='main'>Hello</div></body></html>");
var nodes = doc.SelectNodes("//div[@class='content']");
var div = doc.CreateElement("div");
div.SetAttribute("class", "container");
doc.Body?.AppendChild(div);
var html = doc.ToHtml();
```

### Telegram Bot

```csharp
container.AddTelegramBot(o => { o.BotToken = "TOKEN"; });
container.AddTelegramPolling();
container.AddTelegramCommand<StartCommand>();
// StartCommand : ICommandHandler { string Command => "start"; Task HandleAsync(CommandContext ctx, CancellationToken ct) {...} }
```

`UpdatePoller` passes an update whose handler throws to `HandleErrorAsync` once and does not deliver it again;
updates of the last batch before a stop can arrive again after a restart. With `TelegramBotOptions.Retry`, only the
`get*` methods are replayed after a failure that may have reached Telegram.

### Application Settings

```csharp
container.AddSettings(o => o.UserFolderName = "MyApp");  // omit for settings.json beside the executable
container.AddSettingsSection<MySettings>();
var settings = container.GetRequiredService<IApplicationSettings<MySettings>>();
settings.Settings.ApiKey = "new-key";
settings.Save();
```

A save replaces `settings.json` through a flushed temporary file and a rename (a symbolic link is written through),
and writes in place only where the system refuses the rename, logged once; on Linux and macOS the new file keeps the
mode bits but takes the saving process's user and group. An unreadable file, a non-object root or an
unreadable section is kept as `settings.json.corrupted-<hash>` before anything replaces it; a save is refused through
`SaveFailed` while that copy cannot be written, and for the whole run when the first read failed with an I/O error. A
process killed mid-save can leave a `settings.json.<hex>.tmp`; the store never removes it or a kept copy.

### Git Utilities

```csharp
var git = await GitExecutable.ResolveAsync() ?? throw new InvalidOperationException("Git not found");
var runner = new GitRunner(git);                       // argv, fixed environment, tree kill by parent id; on Windows pass Containment = new WindowsJobContainment()
var open = await RepositoryLocator.OpenAsync(runner, @"D:\repo");
if (!open.Success) return;                             // open.Error: NotFound, NotARepository, DubiousOwnership
var refs = await RefStore.ReadAsync(runner, open.Layout);
var lanes = new LaneLayoutBuilder();
await foreach (var commit in GitHistory.ReadAsync(runner, open.Layout, LogQuery.AllRefs(refs)))
{
    var row = lanes.Add(commit.Sha, commit.Parents);   // lane, color and edges for one graph row
}
```

Managed object reads start no git process. Fall back to the CLI when the check is not `None`, when `TryRead`
returns false, or when it throws `InvalidDataException` (corrupt or unsupported data). Neither `Check` nor `TryRead`
throws for a file or directory that is missing, locked or access-denied: `TryRead` treats it as absent and returns
`false`, and `Check` treats it as absent too, except that an unreadable `packed-refs` or `refs/replace` reports
`ReplaceRefs`. A session is not thread-safe: use one session per batch. `TryRead` returns the whole object in one array,
so a valid object costs at least its full size in memory (a corrupt declared size allocates nothing large): read blobs
you expect to be huge with `git cat-file` instead. After an `InvalidDataException` fall back to the CLI for the whole
session, not for that object alone, because one bad pack makes every later `TryRead` throw, loose objects included.
Dispose the session first:

```csharp
GitObject? obj = null;
if (ObjectStoreSupport.Check(open.Layout) == ObjectStoreUnsupportedReason.None)
{
    var objects = ObjectDatabase.Open(open.Layout);    // resolves alternates once
    using var session = objects.OpenSession();         // holds pack handles: dispose before any write or gc
    try { if (!session.TryRead(sha, out obj)) obj = null; }
    catch (InvalidDataException) { obj = null; }
}
// obj is null: the session is disposed, so read the object with git instead
```

`GitHistory.ReadAsync` reads history without `git log` (refs, commit-graph, multi-pack-index, objects) and reads its
settings with one `git config` call; it yields exactly what `git log --topo-order` would; it falls back to `GitLog` by
itself when `GitHistory.Resolve` says `Git` or the walk cannot finish, and `LogSource.Git` forces git.
`tests/Darkraise.Core.Tests/Git/CrossCheck/` holds the harness that enforces the equality; set
`DARKRAISE_GIT_CROSSCHECK_REPOS` to `;`-separated repository paths to check real ones.

Namespaces: `Darkraise.Git.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`, `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning`, `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing`, `.Branching`, `.Stash`, `.Reflog`, `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo`, `.Worktrees`, `.Submodules`, `.Lfs`, `.Signing`, `.Flow`, `.Cleaning`, `.Archiving`, `.Patches`, `.Config`, `.Maintenance`. Reads set `GIT_OPTIONAL_LOCKS=0`;
pass `IsRead = false` on a `GitInvocation` that writes. Tests use `GitRunnerOptions.Isolation` so they never read the
owner's git config.

Browsing readers are static classes over the same runner and layout: `GitDiff` + `UnifiedDiffParser`
(`FileDiff`/`DiffHunk`/`DiffLine`, truncated at `DiffOptions.MaxLines`/`MaxBytes`), `GitBlame`, `GitTree`,
`GitListing` (branches, remotes, tags, stashes, submodules, worktrees), `OperationStateReader` (files only) and
`RepositoryScanner`. `GitDiff.ReadCommitPageAsync` and `ReadRangePageAsync` read many files under one
`DiffPageBudget`: the `DiffPage` holds at least one file unless it is `Complete`, and the host passes the changes it
did not get as the next page's list. `WriteCommitFilePatchAsync` and `WriteWorkTreePatchAsync` copy one file's raw
patch, uncapped, to a stream. `GitBlame.StreamAsync` yields `BlameBlock`s in git's order, not line order, counting the
raw blob's lines; `ReadAsync` reads that blob and fills its lines from the stream. `RepositoryWatcher` raises
debounced `RepositoryChangeKind` flags on a thread-pool thread. It watches the work tree and the git directory as
separate roots: a work-tree overflow reports `WorkingTree` (with a back-off), a git root's `Full`. With
`RepositoryWatcherOptions.IgnoreCheck` (`GitIgnoreCheck.Create`) events under ignored paths are dropped. Wrap the
host's own writes in `SuppressDuringWrite()`: by default one `Full` change follows, and with `ReportFullAfterWrite =
false` none does and the host refreshes what the `WriteSuppression`'s `Observed` names (trusting it for the work tree
only when `IsWorkTreeObserved`). `PollingPaused` stops a polling watcher's captures while nothing needs them. The
`CommitGraph`, `DiffView` and `MergeView` controls live in `Darkraise.Win32UI.Controls`; `DiffView` paints one
`FileDiff` and reports selected lines as `DiffLineRef`s for `PartialPatchBuilder`. It lays out a diff over 20,000
lines or 1,000,000 characters on the thread pool, so a host that needs the layout (its changes, its height) waits for
`LayoutChanged`. A truncated diff offers "Show anyway" (`ShowFullDiffRequested`) or, with `TooLargeAction =
OpenExternally`, the host's `OpenExternally` task, whose token is cancelled when the diff is replaced. `MergeView`
resolves one `ConflictDocument` into the text `GitConflicts.ResolveAsync` writes.

Writes return `GitOperationResult` (`Run` plus a `GitErrorKind` from `GitErrorClassifier`): `GitStaging` (paths,
`ApplyPatchAsync` with a `PartialPatchBuilder` patch for hunks and lines, `CreateSnapshotAsync` for discard
backups), `GitCommits` (message through `-F -`), `GitRemoteOperations` (fetch, pull `--ff-only` by default, push,
with `IProgress<GitProgress>`). `GitStatus` reads porcelain v2; `GitDiff.ReadWorkTreeAsync`/`ReadUntrackedAsync`
read local changes. Pass long path lists through `PathspecArguments`. Run a host's writes through
`GitWriteQueue.For(layout)`, and take `RepositoryWatcher.SuppressDuringWrite()` inside the queued turn, not around
the wait for it. `GitOperationControl.AbortAsync` ends the operation `OperationStateReader` reports. A host that
wants in-app credential prompts runs an `AskpassServer`, sets `GitRunnerOptions.AskpassExecutable` to its own exe
and `AskpassPipeName` to the server's pipe, and returns `AskpassClient.Run(args)` from `Main` when
`AskpassClient.IsHelperInvocation()`; `GitRunnerOptions.Observer` sees every run for a command log.

Branching writes return `GitOperationResult` too: `GitBranching` (checkout, branches, tags, merge, rebase,
cherry-pick, revert, reset, and `ContinueAsync`/`SkipAsync`/`AbortAsync` for the operation `OperationStateReader`
reports) and `GitStash`; `DeleteBranchAsync` and `GitStash.DropAsync` also return the commit they removed, so the
host can offer to restore it. `GitReflog.ReadAsync` lists entries newest first with both values (from the log file;
through `reflog show` for reftable, where `PreviousSha` is the next older retained entry's `Sha` and zeros mean the
oldest retained entry, which can differ from git's stored old value after an expiry or a delete).

A host that edits git's to-do lists and messages runs an `EditorServer` with its `IGitEditor`, sets
`GitRunnerOptions.EditorExecutable` to its own exe and `EditorPipeName` to the server's pipe, and returns
`EditorClient.Run(args)` from `Main` when `EditorClient.IsHelperInvocation()` — checked before
`AskpassClient.IsHelperInvocation()`, since git starts the editor as `<exe> --darkraise-editor <file>` with the
askpass variables inherited. Only a `GitInvocation` with `UseEditor` reaches the bridge; every other write keeps git's
`true` editor. `GitInteractiveRebase.StartAsync`/`ContinueAsync`/`SkipAsync` opt in; `RebaseTodo` parses and formats the
to-do list. `GitConflicts` lists unmerged paths, builds a `ConflictDocument` from `git merge-file --diff3`, and
resolves by content or side; `GitBisect` wraps `git bisect`; `GitUndo` lists reflog steps and undoes them with
`reset --keep`, `switch` or `branch --force`, refusing when the ref has moved since the step (`UndoEntry.ResultSha`).

Repository structure: `GitWorktrees` adds, locks, unlocks, prunes and removes linked worktrees (a locked one is
never removed, even with force; `HasUnreachableHeadAsync` warns before a remove or prune orphans detached work); `GitSubmodules` adds (allowing the file transport only for the URL the user typed),
updates, deinits, syncs and re-points submodules; `GitLfs` reports whether git-lfs is installed and set up, reads LFS
pointers and tracked patterns, and wraps `git lfs install/track/untrack/fetch/pull`; `GitSigning` maps `%G?` to
`SignatureStatus`; `GitFlow` implements git-flow's feature/release/hotfix model with plain git commands and resumes a
finish stopped by a conflict; `GitClean` previews and removes exactly the chosen entries (untracked, or ignored
ones when asked; the host backs them up first); `GitArchive` writes zip/tar/tar.gz/tgz; `GitPatches` writes `format-patch` files and applies patches
with `git apply` (`--check`, `--3way`). Tests that need git-lfs or gpg use `[LfsFact]`/`[GpgFact]` and skip without
them.

Configuration and maintenance: `GitConfig.ReadAsync` returns the effective configuration (`config --list -z
--show-origin --show-scope`; git evaluates includes) as a `GitConfigSnapshot` (`Get` returns the last value, `GetAll`
every value, `GetBool` git's boolean spellings); a host keeps one `GitConfigCache` per repository and calls `Invalidate`
on the watcher's `Config` change. `GitConfigFile` reads the local file only; its `Get`/`GetAll`/`GetBool` follow git's
own syntax (comments, quoting, repeated keys). `GitCommitGraph` checks for a commit-graph, writes one
(`--reachable --changed-paths`) and turns on `fetch.writeCommitGraph`. `GitInvocation.Timeout` kills a run's process
tree and surfaces as `TimeoutException`; `GitInvocation.StandardInputStream` streams stdin (never together with
`StandardInput`).

Runners share `GitProcessScheduler.Shared` (8 gits at once, 4 per repository, `Interactive` before `Visible` before
`Background`, and `Background` holding at most half of either limit); a run's slot is freed when git exits.
`ForRepository(key, priority)` binds a runner to one scheduler key and a priority function for its reads.
`GitProcessScheduler.Prioritize(GitPriority.Interactive)` marks the awaited flow of a user action, and
`Prioritize(null)` clears it for detached work started inside it. `Start` takes no slot. A helper handler (askpass,
editor) runs git through a runner with `Scheduler = null`, because the git waiting on it holds a slot.
`GitInvocation.ExpectedOutputBytes` sizes `RunAsync`'s output buffer and `MaxOutputBytes` caps it (`IsTruncated`);
`GitTree.ReadBlobPreviewAsync` reads a capped blob.

### Proxy Service

```csharp
container.AddProxyService();
var proxyService = container.GetRequiredService<ProxyService>();
var proxy = await proxyService.GetNewProxyAsync(maxPing: 1000);
```

### Dialogs (WpfEx)

```csharp
// From any DarkraiseScreen ViewModel — use the Dialog property
await Dialog.ShowMessageAsync("Operation completed.", "Success", MessageIcon.Information);
await Dialog.ShowErrorAsync("Something went wrong.");
var confirmed = await Dialog.ShowConfirmationAsync("Delete this item?", "Confirm");
var result = await Dialog.ShowDialogAsync("Save changes?", "Unsaved", DialogButtons.YesNoCancel, MessageIcon.Warning);

// ListViewModelBase<T, TEditor> has default ShowEditor/DeleteConfirmation via IDialogService
// Override is no longer required — dialogs work out of the box
public class UsersViewModel : ListViewModelBase<User, UserEditorViewModel>
{
    protected override string EntityName => "User";
    protected override Task<bool> DeleteItem(User item) => _repo.DeleteAsync(item);
    protected override Task<DataSourceResult<User>?> GetDataSourceAsync(int page) => _repo.GetPageAsync(page);
}
```

### Icons (WpfEx)

```xml
<!-- Built-in icon by kind -->
<controls:DarkraiseIcon Kind="Heart" Size="24" IsFilled="True" />
<controls:DarkraiseIcon Kind="LoaderCircle" Size="16" StrokeThickness="2.5" />

<!-- System geometry resource -->
<controls:DarkraiseIcon GeometryKey="Darkraise.Geometry.Dialog.Information" Size="32" />

<!-- Icon button -->
<Button Style="{DynamicResource Darkraise.Style.Button.Icon}">
    <controls:DarkraiseIcon Kind="Save" Size="16" />
</Button>
```

### Animation (WpfEx)

```xml
<!-- Spin — loading spinner -->
<controls:Animate Type="Spin">
    <controls:DarkraiseIcon Kind="LoaderCircle" Size="24" />
</controls:Animate>

<!-- Pulse — skeleton/loading placeholder -->
<controls:Animate Type="Pulse" Duration="0:0:3">
    <Border Height="20" Background="{DynamicResource Darkraise.Brush.Surface.2}" CornerRadius="4" />
</controls:Animate>

<!-- Ping — notification badge -->
<controls:Animate Type="Ping">
    <Border Width="12" Height="12" CornerRadius="6" Background="{DynamicResource Darkraise.Brush.Error}" />
</controls:Animate>

<!-- Toggle animation on/off -->
<controls:Animate Type="Bounce" IsActive="{Binding IsAnimating}">
    <controls:DarkraiseIcon Kind="ArrowDown" Size="24" />
</controls:Animate>
```

### Theming (WpfEx)

```xml
<!-- App.xaml — apply theme via DarkraiseThemeDictionary -->
<Application.Resources>
    <theming:DarkraiseThemeDictionary Theme="Dark" Accent="Blue" />
</Application.Resources>
```

```csharp
// Runtime theme switching
ThemeManager.SetTheme(AppTheme.Dark);
ThemeManager.ToggleTheme();

// Custom primary color override
DarkraiseTheme.SetPrimaryColor(Colors.Teal);
DarkraiseTheme.ResetPrimaryColor();
```

## Namespace Conventions

Namespaces follow folder structure. Root: `Darkraise`. Key sub-namespaces:
`DependencyInjection`, `DataProvider` (`.Repository`, `.Interceptor`), `Entities` (`.Tracking`), `Extensions`, `Helpers`, `Logging`, `Business` (`.Cqrs`, `.Actions`, `.Audit`), `Configurations`, `Settings`, `Modules`, `Mvvm` (`.Attributes`), `Dialogs`, `Mailing`, `Translation`, `Text` (`.Ini`, `.Structured`, `.Html`+sub, `.Fonts`+sub, `.Unicode`, `.Shaping`+sub, `.FontCollections`), `Archives`, `Ocr`, `Documents` (`.Epub` (`.Validation`), `.FictionBook`, `.Kindle`+sub, `.Comics`, `.Djvu`+sub, `.Markdown`+sub, `.Office` (`.Word`, `.Spreadsheet`, `.Presentation`)), `IO`, `Audio` (`.Wav`, `.Vorbis`, `.Flac`, `.Mpeg`, `.Opus`, `.Aac`, `.Encoders`, `.Metadata`), `Media` (`.Streaming`), `Video` (`.H264`, `.Hevc`, `.Encoders`), `Transcoding`, `Graphics`, `Pdf` (`.Text`, `.Annotations`, `.Forms`, `.Signatures`, `.Writing`, `.Ocr`), `Imaging` (`.Codecs`+sub, `.Pixels`, `.Svg`, +sub), `Models` (`.Gltf`, `.Wavefront`, `.Fbx`, `.Rendering`), `Assets`, `Git` (`.Execution`, `.Layout`, `.Refs`, `.Log`, `.Graph`, `.Objects`, `.Watching`, `.Diff`, `.Blame`, `.Trees`, `.Listing`, `.State`, `.Scanning`, `.Status`, `.Staging`, `.Commits`, `.Remotes`, `.Credentials`, `.Errors`, `.Writing`, `.Branching`, `.Stash`, `.Reflog`, `.Editing`, `.Rebase`, `.Conflicts`, `.Bisect`, `.Undo`, `.Worktrees`, `.Submodules`, `.Lfs`, `.Signing`, `.Flow`, `.Cleaning`, `.Archiving`, `.Patches`, `.Config`, `.Maintenance`), `Net` (`.Http`+sub, `.Routing`, `.Watching`, `.ProxyProviders`), `Telegram` (+sub), `Jobs` (`.Cron`, `.Storage` (`.Database`), `.Server`, `.Client`), `RateLimitation`, `Games.SpaceRanger` (+sub), `Data` (`.Drivers` (`.Pooling`, `.Postgres`+sub, `.MySql`+sub, `.SqlServer`+sub, `.Sqlite`+sub), `.Sql`, `.Metadata` (`.Builders`), `.ChangeTracking`, `.Providers` (`.Postgres`, `.MySql`, `.SqlServer`), `.Query`; planned: `.Migrations` and the SQLite provider).

WpfEx root namespace: `Darkraise.WpfEx`. Key sub-namespaces: `Theming`, `Mvvm`, `Dialogs` (`.ViewModels`, `.Views`) (types exported to root namespace via file-scoped `namespace Darkraise.WpfEx`).

Win32UI root namespace: `Darkraise.Win32UI`. Key sub-namespaces: `Application`, `Controls`, `Builder`, `Layout`, `Graphics` (`.Direct2D`), `Theming`, `Mvvm`, `Binding`, `Dialogs`, `Core`, `Input`, `Registration`, `Audio`, `Imaging`, `Rendering`, `Automation` (+sub), `Diagnostics`.
