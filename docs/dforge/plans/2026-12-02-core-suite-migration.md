# Core Suite Migration Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move every portable core test area of row 7 from the xUnit project `Darkraise.Tests` into the framework host `Darkraise.Core.Tests` (`darkraise-core-tests`), running under the JIT and as a NativeAOT binary with the outcomes it had on xUnit, and lose no test case on the way.

**Architecture:** Files move with `git mv`, keeping path, namespace and class names; only the edits spec §3.2 names are allowed, and a tool test enforces that. A committed id baseline, captured from xUnit before the first move, and an xUnit test that checks every baseline id runs on exactly one host keep the move lossless at every task. Tests that need reflection (the guards and four JSON fallback tests) stay on xUnit; everything else that needs JSON metadata gets a source-generated context in its own file.

**Tech Stack:** .NET 10 (`net10.0`), `Darkraise.Testing` with its source generator and the Microsoft Testing Platform adapter, NativeAOT (`linux-x64`), xUnit v3 (`Darkraise.Tests`), Python `unittest` tool tests, GitHub Actions.

**Spec:** docs/dforge/specs/2026-12-02-core-suite-migration-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 7 (Task 4, the helper executable's wiring), which needs Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core -c Release --exclude-trait Category=Corpus --timeout 2400` — the full suite last passed in 245 s

**Integration check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 tools/test.sh --project core -c Release --exclude-trait Category=Corpus --timeout 2400`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux, Windows Git Bash, macOS — local: `tools/build.sh solution`; `tools/test.sh --project core -c Release --exclude-trait Category=Corpus` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-02 — dforge:judge-opus — executability 10 / coherence 14 / coverage 15 / assumptions 9 (round 1)

## Global Constraints

- In-place on branch `feat/core-suite-migration` in `/root/repositories/darkraise-framework-testing`; commits are local; no merge; never push `master` or tags; the branch is pushed only in Task 12, with `ALLOW_PUSH=1`, for its CI run and dispatch.
- Each file moves with `git mv tests/Darkraise.Tests/<path> tests/Darkraise.Core.Tests/<path>`, keeping path, namespace and class names, and loses its `using Xunit;` and `using Xunit.Sdk;` lines. Its body changes only where spec §3.2 or §3.3 says (C6 lists them); no file under `tests/Darkraise.Core.Tests` contains the text `Xunit`.
- A moved test that fails to compile or to pass for any reason §3.2 does not name is a framework defect: it is fixed in `src/Darkraise.Testing*` with a test in `tests/Darkraise.Tests/Testing`, never by editing the moved test. A defect not already planned is new work: it goes through the ruling ladder (auto-run.md §Rulings) and enters the plan through `scripts/plan-amend`.
- A file that stays in `tests/Darkraise.Tests` and stops compiling because a type it uses moved gets that type's file linked back (`<Compile Include="../Darkraise.Core.Tests/<path>" Link="<path>" />`), never an edit. The reverse case is a link too: a moved file that uses a type declared in a file that has not moved yet compiles that file as a link (`<Compile Include="../Darkraise.Tests/<path>" Link="<path>" />`) until the file moves, and each such link is named in the commit body. The only edits to staying tests are the ones this plan names: the tooling acceptance tests and `CoreTestsAdoptionTests` (Task 2), `ManualClockGuardTests` (Task 5), the xUnit `TimingTraitTests` and Imaging's a21 (Task 6).
- Foreign tests (Imaging, Data, DontStarve, Benchmarks) are never edited, except the a21 edit of Task 6 (spec decision 5), which is a commit of its own containing only `tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs`. Api and the folders row 7 excludes are untouched.
- `Darkraise.Core.Tests` keeps `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `IsAotCompatible` and `PublishAot`, and gains no trim or AOT suppression (`UnconditionalSuppressMessage`, `NoWarn` of an `IL` code, `SuppressTrimAnalysisWarnings`).
- `Darkraise.Tests.csproj` and `Darkraise.Core.Tests.csproj` never reference each other's assembly (`ReferenceOutputAssembly="false"` stays).
- Every build and filtered test run on the dev host runs under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit `timeout`, followed by `dotnet build-server shutdown` (the `tools/*.sh` scripts do the shutdown). Never run two core suites, or a core suite and a framework-host run, at once (earlyoom kills them, exit 143). Kill only processes you started.
- `docs/dforge` is git-ignored: stage its files with `git add -f`.
- Format touched C# files with the standalone `csharpier format <files>` (not `dotnet csharpier`); a moved file that csharpier would change beyond the removed using lines is left as it was.
- Comments: none by default; only a non-obvious why.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution lines. Moves use `test(<area>): move <area> to the framework host`.
- Windows Git Bash: a native program (`git.exe`, `jq.exe`) given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. Commands.**
- C1a build: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2; dotnet build-server shutdown` (builds both hosts and the helper).
- C1b framework pair (A2, A3), from the repository root:
  ```bash
  export CORE_AOT=$(mktemp -d)
  systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 1800 dotnet publish tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -r linux-x64 -o "$CORE_AOT/bin" -m:2' > "$CORE_AOT/publish.log" 2>&1; echo "publish exit $?"; dotnet build-server shutdown
  rg -n '\bIL\d{4}\b|warning' "$CORE_AOT/publish.log"   # expected: no output
  timeout 2400 dotnet test --project tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release --no-build --not-trait Category=Timing --results-directory "$CORE_AOT/jit" --report-trx --report-trx-filename core-tests.trx
  (cd "$CORE_AOT" && timeout 2400 "$CORE_AOT/bin/darkraise-core-tests" --not-trait Category=Timing --results-directory "$CORE_AOT/aot" --report-trx --report-trx-filename core-tests-aot.trx)
  python3 tools/ci-summary.py --same-counts core-tests="$CORE_AOT/jit" core-tests-aot="$CORE_AOT/aot"
  ```
  Green: publish exit 0, no `rg` output, both runs exit 0, `ci-summary.py` exit 0. `CORE_AOT` is outside the repository. Remove it afterwards.
- C1c tool tests: `timeout 600 python3 -m unittest tools/tests/test_core_suite_migration_acceptance.py -v`.
- C1d the Task check line's command (the full core suite, both hosts).

**C2. Baseline files** (Task 1), both under `tests/Darkraise.Core.Tests`, LF line ends, one entry per line, sorted ordinal:
- `migration-baseline.txt`: the framework id of every test case xUnit runs at `4fd027d7d` in the namespaces `Darkraise.Tests.Games.SpaceRanger*`, `Git*`, `Jobs*`, `Net*`, `Documents*`, `Settings*`, `DependencyInjection*`, `Mailing*`, `Crawling*`, `Mvvm*`, `Telegram*`, `Configurations*`, `Extensions*`, `Logging*`, `Portability*`, `Business*`, `Serialization*` and the root namespace `Darkraise.Tests` itself, every trait included. Id rule: `<namespace>.<outer types>.<type>.<method>` with nested types joined by `.`; a theory's rows are `<method>[0]` … `<method>[n-1]`, where `n` is the number of xUnit results for that method. A method is a theory when it has more than one result or its one result's display name ends with an argument list `(…)`.
- `migration-kept-on-xunit.txt`: the baseline ids that stay on xUnit, each as `<baseline id>` or, when its class changes, `<baseline id> -> <xUnit id>`. Contents: every id of `Darkraise.Tests.Portability.CorePortabilityTests`, `…CoreAotGuardTests`, `…Portability.TimingTraitTests` and `Darkraise.Tests.Documents.Epub.EpubNamespaceTests`; `Darkraise.Tests.ManualClockTests.The_test_assembly_has_one_manual_time_provider -> Darkraise.Tests.ManualClockGuardTests.The_test_assembly_has_one_manual_time_provider`; and the four fallback tests `Darkraise.Tests.Net.Http.RestClientJsonTests.No_resolver_falls_back_to_reflection`, `Darkraise.Tests.Extensions.HttpClientExtensionsJsonTests.Null_options_fall_back_to_reflection`, `Darkraise.Tests.Jobs.Server.JobRegistryExecutionTests.No_resolver_round_trips_arguments_by_reflection` and `Darkraise.Tests.Configurations.JsonConfigFileProviderTests.No_resolver_round_trips_through_reflection`, each `-> Darkraise.Tests.Portability.ReflectionFallbackTests.<same method>`. Task 10 adds `QuestModelCopyTests`' ids only if decision 9's fallback was taken.

**C3. `MigrationBaselineTests`** (xUnit) — `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs`, `public sealed class MigrationBaselineTests` in `Darkraise.Tests.Testing.Platform`:
- framework side: the uids of `darkraise-core-tests --list-tests json`, started and bounded (120 s) as `CoreTestsAdoptionTests` starts it;
- xUnit side: `Type.FullName` (with `+` read as `.`) + `.` + method name of every method of this assembly carrying an attribute derived from `Xunit.FactAttribute`;
- an id is *on xUnit* when its method part (the id without a trailing `[n]`) is an xUnit-side name, or its kept rename is.
- `Every_baseline_test_runs_on_exactly_one_host` (Task 1): fails listing every baseline id that is on both hosts or on neither, and every kept id that the framework lists.
- `No_moved_test_remains_on_xunit` (Task 10): fails listing every non-kept baseline id that is on xUnit, and every kept id whose final name (its rename, if any) is not an xUnit-side name.
- `The_moved_folders_hold_no_xunit_file` (Task 10, A4): fails listing every file A4 forbids under `tests/Darkraise.Tests`.

**C4. Migration diff check** — `tools/tests/test_core_suite_migration_acceptance.py` (Task 1), `BASE = "4fd027d7d"`:
- `test_a7_moved_files_are_renames`: for every `.cs` file `git ls-files tests/Darkraise.Core.Tests` lists (so `bin/` and `obj/` never count) outside `IO/` and `Text/` and not in `NEW_FILES`, `git show BASE:tests/Darkraise.Tests/<same path>` exists; unless the path is a key of `EDITED`, the file equals that original after removing every line that is exactly `using Xunit;` or `using Xunit.Sdk;` from the original and stripping leading blank lines from both.
- `NEW_FILES` (set) and `EDITED` (dict path → the spec section that allows the edit) are module constants; each task that creates or edits a moved file adds it there (C6).
- `test_a7_moved_files_name_no_xunit`: no `.cs` or `.csproj` file `git ls-files tests/Darkraise.Core.Tests` lists contains `Xunit`.

**C5. Attribute constructor** (Task 3) — `src/Darkraise.Testing/Attributes/FactAttribute.cs`: `public FactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)`, exposing `public string? SourceFilePath { get; }` and `public int? SourceLineNumber { get; }` (null when the line is below 1), as xUnit v3's `FactAttribute` does; `TheoryAttribute` gains the same constructor forwarding to it. Parameterless use compiles and behaves unchanged.

**C6. Allowed edits of moved files** (each added to `EDITED` with its reason):
- `ManualClockTests.cs`: the guard test removed (§3.3, Task 5).
- Files passing a JSON context (§3.2, Tasks 7 and 8): `Settings/SettingsStoreTests.cs`, `Settings/SettingsRegistrationTests.cs`, `Settings/SettingsStoreUserFolderTests.cs`, `Configurations/JsonConfigFileProviderTests.cs`, `Jobs/Client/JobClientTests.cs`, `Jobs/Server/JobExecutorTests.cs`, `Jobs/Server/JobRegistryExecutionTests.cs`, `Net/Http/RestRequestBuilderTests.cs`; and the files losing a fallback test to `ReflectionFallbackTests`: `Net/Http/RestClientJsonTests.cs`, `Extensions/HttpClientExtensionsJsonTests.cs` (and the two above that are already listed).
- `Games/SpaceRanger/Quests/QmConversionTests.cs` (decision 6), `Games/SpaceRanger/ScriptSchemaCorpusTests.cs` and `Games/SpaceRanger/Quests/Player/UpstreamPlayer.cs` (`XunitException` → `AssertionFailedException`), `Games/SpaceRanger/Quests/QuestModelCopyTests.cs` (annotations), Task 10.
- `NEW_FILES`: `Portability/TimingTraitTests.cs` (Task 6).

**C7. Helper wiring** (Task 4): after C1a, `Darkraise.Tests.AskpassHost` (`.exe` on Windows) is in `tests/Darkraise.Core.Tests/bin/Release/net10.0/`, and after the C1b publish it is in `$CORE_AOT/bin`, by the first form of spec §3.4 that Task 1's probe found working; `Darkraise.Tests.csproj` no longer references `Darkraise.Tests.AskpassHost`. CI's framework publish steps need no extra step unless the form is §3.4's third (a variable), in which case Task 11 sets it in each publish step.

**C8. Linked files.** `Darkraise.Core.Tests.csproj` compiles the seven Git helpers (`Git/GitTestEnvironment.cs`, `Git/BranchingFixture.cs`, `Git/CatFileOracle.cs`, `Git/BasicAuthGitServer.cs`, `Git/ObjectFixtures.cs`, `Git/CrossCheck/SyntheticHistory.cs`, `Git/CrossCheck/CrossCheckHarness.cs`) as links to `../Darkraise.Tests/Git/…` from Task 4 until Task 9 moves them. `Darkraise.Tests.csproj` compiles `../Darkraise.Core.Tests/ManualClock.cs` as a link from Task 5 for good, and `../Darkraise.Core.Tests/Serialization/RecordingResolver.cs` from Task 7 until Task 8, plus any link the Global Constraints rule requires (recorded in the commit body).

**C9. Timing rule** (Task 6) — `tests/Darkraise.Core.Tests/Portability/TimingTraitTests.cs`, `public sealed class TimingTraitTests` in `Darkraise.Tests.Portability`:
- `internal static IReadOnlyList<string> Unmarked(IEnumerable<Darkraise.Testing.Running.TestCase> cases, IEnumerable<string> ids)` returns, in `ids` order, `"<id>: no such test"` for an id that no case's `Id` equals or starts with `<id>[`, and `"<id>: missing Category=Timing"` for one whose matching case lacks the trait `Category`=`Timing`.
- `Flakes`: the seven ids `typeof(T).FullName + "." + nameof(T.M)` for `RestClientBodyTimeoutTests` (two methods), `AskpassServerTests`, `GitWriteSuppressionTests`, `EditorServerTests`, `Sourced11HardeningAcceptanceTests` and `CrawlClientTests`, the methods the xUnit guard names today.
- Tests: `The_moved_pool_flakes_are_timing_gated` (`Unmarked(DarkraiseTestRegistry.Build(), Flakes)` is empty) and `The_rule_reports_a_missing_flake_and_a_flake_without_the_trait`.

**C10. `ReflectionFallbackTests`** (xUnit) — `tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs`, `public sealed class ReflectionFallbackTests` in `Darkraise.Tests.Portability`; each fallback test keeps its method name and body, and the test types it uses are copied into the file as nested or file-local types (`RecordingResolver` included if used).

**C11. `ManualClockGuardTests`** (xUnit) — `tests/Darkraise.Tests/ManualClockGuardTests.cs`, `public sealed class ManualClockGuardTests` in `Darkraise.Tests`: `The_test_assembly_has_one_manual_time_provider` (the moved guard, body unchanged, reading `typeof(ManualClockGuardTests).Assembly`), and `The_framework_host_declares_one_manual_time_provider` over source text, through `internal static IReadOnlyList<string> ForeignClocks(IEnumerable<(string Path, string Text)> sources)`, which returns `<path>: <class>` for every `class <name> … : TimeProvider` declaration (the base list containing `TimeProvider`) whose name is not `ManualClock` (the guard's stepping clocks live in `Darkraise.Tests.Testing` and never move, so no other name is allowed); a third test, `ForeignClocks_reports_a_second_provider`, feeds it a hand-made source declaring `sealed class OtherClock : TimeProvider` and expects one entry.

## Assumptions (evidence)

- Two flake classes sit outside Git (`Crawling/CrawlClientTests.cs`, `Net/Http/RestClientBodyTimeoutTests.cs`), and the xUnit `Portability/TimingTraitTests.cs` names all six flake classes by `typeof` while a21 finds them by name in the xUnit assembly (`tests/Darkraise.Tests/Portability/TimingTraitTests.cs:12-33`, `Imaging/gates-declared.acceptance.cs:196-215`). Moving any of them breaks those two tests, so Task 6 moves all six files together with both guard edits; Task 5 holds `CrawlClientTests` (both partial files) back and Task 8 finds `RestClientBodyTimeoutTests.cs` already moved. This refines spec §3.9's order ("the guards and a21" after SpaceRanger), which would leave the suite red between tasks.
- The 37 reflection-off failures, by file (run of 2026-12-02 over the xUnit build with `IsReflectionEnabledByDefault=false`): `Settings/SettingsStoreTests.cs`, `Settings/SettingsRegistrationTests.cs`, `Settings/SettingsStoreUserFolderTests.cs` (23), `Configurations/JsonConfigFileProviderTests.cs` (4 plus 1 fallback), `Jobs/Client/JobClientTests.cs`, `Jobs/Server/JobExecutorTests.cs`, `Jobs/Server/JobRegistryExecutionTests.cs` (5 plus 1 fallback), `Net/Http/RestRequestBuilderTests.cs` (1), `Net/Http/RestClientJsonTests.cs` and `Extensions/HttpClientExtensionsJsonTests.cs` (1 fallback each).
- The AOT analyser warnings in moving folders (2026-12-02, `-p:IsAotCompatible=true`): the five guards, `QuestModelCopyTests.cs` lines 33, 46, 61, 158, 164 (IL2070, IL2067) and `JobExecutorTests.cs:475` (IL2026, IL3050). Warnings only `ilc` reports — unverified — Task 1's probe publish verifies it.
- The framework writes nested type names joined by `.` (`src/Darkraise.Testing.Generators/Model/ModelBuilder.cs:455-461`) and theory rows as `[i]` (`tests/Darkraise.Tests/testing-platform-tooling.core-tests-baseline.txt:5-6`).
- Inherited test methods, theory row counts and every other way the framework's discovery can differ from xUnit's for the moving files — unverified — Task 1 verifies it by comparing the probe's listing with the baseline.
- The four helper files, the git-process Git tests and the skip attributes behave under the framework's runner as under xUnit; a helper form of §3.4 works from a NativeAOT folder outside the repository; the host publishes under the 6 GB cap; skipped tests' treatment by `--minimum-expected-tests`; listing time against the 120 s bound; the JIT, native and coverage durations against the nested bounds of `testing-platform-tooling.acceptance.cs` (15, 25 + 15 and 20 minutes) — unverified — Task 1 verifies it (spec §Riskiest assumption).
- CI clones with `fetch-depth: 0` (`.github/workflows/portable-tests.yml:38`), so C4's `git show 4fd027d7d:…` works in the "Tool tests" step, as `test_testing_framework_qa_acceptance.py`'s `BASE` already relies on.
- `Darkraise.Tests.AskpassHost` is a plain JIT executable (no `PublishAot`, `tests/Darkraise.Tests.AskpassHost/Darkraise.Tests.AskpassHost.csproj`); §3.4's first form passes `PublishAot=true` to its publish.
- `test_a20_the_minimum_is_the_recorded_slice_count` (`tools/tests/test_testing_framework_acceptance.py:156`) requires every framework-host minimum to equal the number after `darkraise-core-tests --list prints` in row 5 of the 2026-11-30 register (line 12, "after it darkraise-core-tests --list prints 959"). As spec §3.6 says, both follow: Task 11 appends the new minimum to that row and makes the test read the latest recorded value.
- `--list-tests` ignores `--not-trait`: the adapter's `DiscoverAsync` applies only `request.Filter` and `NotTrait` is read only in `RunAsync` (`src/Darkraise.Testing.Platform/DarkraiseTestFramework.cs:77-79`, `:134`), and the JSON listing carries no traits (README:310). So no listing gives the Timing-free count; Task 2's tests take the expected count from the JIT run itself.
- xUnit v3's `--filter-namespace` semantics for a bare namespace (exact or with sub-namespaces) are not relied on: Task 1's capture keeps only results whose namespace is C2's, and checks the total against spec §2's 3,303.
- Review round 1 (dforge:judge-opus) scored executability 10 and assumptions 9, both borderline: every Critical and Important finding was fixed in the plan, and the cap at depth standard is one round, so execution proceeds; Task 1's probe is the remaining check on the assumptions.
- Rule S file counting: moved files are one shape whatever their number; a moved file's §3.2 edit belongs to that shape.

## Task index

1. Probe the migration and capture the baseline
2. The earlier tests follow the host's listing
3. Fact and Theory take xUnit's caller-info constructor
4. Helper-executable Git tests move, helper beside the binary
5. Small areas and the root files move
6. Timing flakes move with their guards
7. Settings, Configurations, Extensions and Serialization move
8. Jobs and Net move
9. The rest of Git moves
10. SpaceRanger moves, and the final migration checks
11. CI framework steps run the larger host
12. Documentation and the pushed run

---

### Task 1: Probe the migration and capture the baseline

**Files:**
- Create: `tests/Darkraise.Core.Tests/migration-baseline.txt`, `tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt`
- Create: `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs`
- Create: `tools/tests/test_core_suite_migration_acceptance.py`
- Scratch (never committed, removed at the end): `tests/Darkraise.Core.Tests.Probe/`

**Interfaces:**
- Consumes: none
- Produces: C2, C3 (`Every_baseline_test_runs_on_exactly_one_host`), C4, and the probe measurements in the ledger that Tasks 2, 4, 10 and 11 read

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs::Every_baseline_test_runs_on_exactly_one_host` (integration): given C2's two files and the built `darkraise-core-tests`, asserts the C3 violation list is empty, failing with the list in the message; fails today because `migration-baseline.txt` does not exist.
- `tools/tests/test_core_suite_migration_acceptance.py::test_a7_moved_files_are_renames` (unit): given C4's rule and empty `NEW_FILES`/`EDITED`, asserts no violation, failing with `<path>: differs from 4fd027d7d beyond the using lines` or `<path>: no original at 4fd027d7d`; fails today because the file does not exist. Prove the rule bites once: with a temporary copy of `tests/Darkraise.Tests/Mailing/SmtpClientTests.cs` at the same path under `tests/Darkraise.Core.Tests` with one assertion line changed, it must fail naming that path; delete the copy.
- `…::test_a7_moved_files_name_no_xunit` (unit): asserts no `.cs`/`.csproj` under `tests/Darkraise.Core.Tests` contains `Xunit`; fails today because the file does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C1a, then `timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-method "*MigrationBaselineTests*"`
Expected: FAIL, `migration-baseline.txt` not found.

- [ ] **Step 3: Implement**

1. **Capture.** With the C1a build, run the xUnit host over C2's namespaces with every trait (`--filter-namespace` per namespace, as `Darkraise.Tests.Games.SpaceRanger*` … `Darkraise.Tests`), `--report-trx --results-directory <scratch>`, timeout 1800. A scratch Python script reads the TRX (`UnitTest/TestMethod` `className` and `name`, and each result's display name) and keeps only results whose class namespace is exactly `Darkraise.Tests` or starts with one of C2's prefixes followed by `.` or the end (so `Darkraise.Tests.Imaging`, `.Data`, `.Testing`, `.Acceptance`, `.Api` and the rest never enter), writes `migration-baseline.txt` by C2's id rule, then `migration-kept-on-xunit.txt` by C2's list. The baseline holds at least 3,303 ids (spec §2's count with Timing, Corpus and Database excluded; this capture includes them) and no id outside C2's namespaces; check both before committing. Record the script's command in the commit body; the script is not kept.
2. **`MigrationBaselineTests`** and **C4's tool test** as contracted. Locate and start `darkraise-core-tests` exactly as `Testing/Platform/CoreTestsAdoptionTests.cs` does (reuse its helper if it has one; otherwise copy its start code).
3. **Probe** (the riskiest assumption). Create `tests/Darkraise.Core.Tests.Probe/` with a copy of `Darkraise.Core.Tests.csproj` (assembly name `darkraise-core-tests-probe`) and copies (not moves) of every file the plan moves: all `.cs` files under C2's folders and root namespace except the files C2 keeps on xUnit, `ManualClockTests.cs` without its guard method, the SpaceRanger fixtures with their `EmbeddedResource` items, and the IO and Text folders. Apply to the copies only §3.2's edits (using lines, `XunitException`, decision 6, and, scratch-only, drop the three skip attributes' `: base(sourceFilePath, sourceLineNumber)` so they compile before Task 3). Then, under the memory cap, record in the ledger as `Probe:` lines:
   1. every compile error and generator diagnostic (`DRTEST…`) and analyser error beyond §3.2's list, by file;
   2. the helper: try §3.4's forms in order (1: a publish target publishing `Darkraise.Tests.AskpassHost` with NativeAOT for the same runtime into the publish folder, plus a `ProjectReference` with `ReferenceOutputAssembly="false"` for the build output; 2: the same target publishing it framework-dependent; 3: a variable the tests read). Record the first form under which `Git/AskpassEndToEndTests`, `Git/AskpassHostTests`, `Git/EditorHostTests` and `Git/GitInteractiveRebaseTests` pass from the build output and from a publish folder made by `mktemp -d`;
   3. `QuestModelCopyTests.cs` with `[DynamicallyAccessedMembers]` annotations only: whether the publish is free of its warnings;
   4. the NativeAOT publish: exit, wall time, every `IL`/warning line (`ilc`-only ones included), and whether it stayed under the cap;
   5. the JIT run and the native run, `--not-trait Category=Timing`: total, passed, failed, skipped, duration; every failing id; failures other than the 37 known JSON ones (Assumptions) are new defects;
   6. whether a skipped test counts toward `--minimum-expected-tests`: run the native probe with `--minimum-expected-tests <the run's total>` and with `<total minus skipped>`, and record both exits;
   7. `--list-tests json` wall time against `CoreTestsAdoptionTests`' 120 s;
   8. a `dotnet test --project … --coverage --coverage-output-format cobertura` run's duration;
   9. the probe's listing compared with `migration-baseline.txt` minus the kept ids: every id on one side only, with its cause (a mapping error is fixed in the capture script and the baseline recaptured; a discovery difference is a framework defect).
4. **Decisions from the probe.** No helper form works: decision 10, stop the epic and report the measurement to the owner (the auto run's ruling ladder carries it). Annotations do not clear `QuestModelCopyTests`: decision 9, it stays on xUnit (Task 10 applies it). A new defect from 3.1, 3.5 or 3.9: new work, through the ruling ladder and `scripts/plan-amend` before the task that moves the file. Durations above the nested bounds: Task 2 raises them.
5. Delete `tests/Darkraise.Core.Tests.Probe/` and kill anything the probe started; `git status --short` shows no probe file.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a, then `timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-method "*MigrationBaselineTests*"`; C1c
Expected: PASS; the ledger holds the nine `Probe:` measurements.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Core.Tests/migration-baseline.txt tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(core): capture the migration baseline"
```

### Task 2: The earlier tests follow the host's listing

**Files:**
- Modify: `tests/Darkraise.Tests/testing-platform-tooling.acceptance.cs` (a1, a2's core-tests test, a7, a10, a14 and `QaTooling`'s `Jit`/`Aot` runs)
- Modify: `tests/Darkraise.Tests/Testing/Platform/CoreTestsAdoptionTests.cs`
- Modify: `tests/Darkraise.Tests/Testing/Census/SliceSources.cs`, `tools/testing/compare.py`
- Modify: `tools/tests/test_testing_compare.py` if it pins the copied folder

**Interfaces:**
- Consumes: Task 1's ledger measurements (durations, listing time, whether skipped tests count toward the minimum)
- Produces: nothing other tasks name

**Depends on:** Task 1
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/testing-platform-tooling.acceptance.cs::a2_the_core_tests_uid_array_equals_the_listing_captured_at_2c92ba388`**

The red state for every contract below is the same temporary move: `git mv tests/Darkraise.Tests/Mailing tests/Darkraise.Core.Tests/Mailing` (one file, `SmtpClientTests.cs`, which uses no shared helper; its using lines removed), kept through Step 4 and then undone with `git mv` back and `git checkout HEAD -- tests/Darkraise.Tests/Mailing`, before the commit. With it, today's tests fail on their literal 959.

- a2 (integration), renamed `a2_the_core_tests_listing_keeps_the_uids_captured_at_2c92ba388_in_order`: given the 959-line baseline, asserts it has 959 lines and is a subsequence of the listed uids (every baseline uid listed, in the baseline's relative order), failing with the first baseline uid missing or out of order; fails today under the temporary move because it asserts equality.
- `a1_dotnet_test_runs_every_core_test_and_exits_0` (integration): the listing ignores `--not-trait` (Assumptions), so the expected count comes from the run: asserts the JIT run (`--not-trait Category=Timing`) has `total` at least 959 and equal to its outcome count, 0 failed, 0 timeout, every outcome key among the listing's display names, and the listing has at least as many entries as `total`; fails today under the temporary move with `Assert.Equal(959, …)`.
- `a7_…` and `a10_…`: `a7` asserts the native counters equal the JIT run's counters (no literal 959); `a10` passes `--not-trait Category=Timing` and `--minimum-expected-tests <E>`, where `<E>` is the JIT run's `total` if Task 1 measured that skipped tests count toward the minimum and its `total` minus its skipped count otherwise (the rule Task 11 uses for `<M>`); `a7` fails today under the temporary move on its literal 959.
- `CoreTestsAdoptionTests`: keeps `uids.Length >= 959`; its listing bound becomes at least twice Task 1's measured listing time if that exceeds 60 s.

- [ ] **Step 2: Run test to verify it fails**

Run: with the temporary move, C1a then `--filter-class "Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance"` on the xUnit host (under the memory cap, timeout 3000).
Expected: a1, a2 and a7 FAIL on 959.

- [ ] **Step 3: Implement**

1. `QaTooling.Jit` and `QaTooling.Aot` pass `--not-trait Category=Timing` to their runs; their bounds (15, 25 and 15 minutes) and a10's 20 minutes become at least twice the durations Task 1 measured, where those exceed half the bound.
2. a14 keeps its body; it passes because both runs exclude Timing.
3. `SliceSources.Directories` becomes `["tests/Darkraise.Core.Tests/IO", "tests/Darkraise.Core.Tests/Text"]`; `SliceGuardTests` is not edited (its `MovedFiles` stays the first slice, its no-`Xunit` check still covers the whole folder).
4. `tools/testing/compare.py`'s slice copies only `tests/Darkraise.Core.Tests/IO` and `…/Text` into its generated projects; `test_testing_compare.py` follows if it asserts the copied set.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a; `timeout 3000 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class "Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance" --filter-class "*CoreTestsAdoptionTests" --filter-class "*SliceBindingTests" --filter-class "*SliceGuardTests"` (under the memory cap); `timeout 600 python3 -m unittest tools/tests/test_testing_compare.py`; `timeout 3000 python3 tools/testing/compare.py --runs 1 --only slice` (under the memory cap)
Expected: PASS with the temporary move in place, and compare.py exits 0 or 1 only for a ratio gate, not a build error; then undo the temporary move and check `git status --short` shows only this task's files.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/testing-platform-tooling.acceptance.cs tests/Darkraise.Tests/Testing/Platform/CoreTestsAdoptionTests.cs tests/Darkraise.Tests/Testing/Census/SliceSources.cs tools/testing/compare.py tools/tests/test_testing_compare.py
git commit -m "test(testing): read core host counts from its listing"
```

### Task 3: Fact and Theory take xUnit's caller-info constructor

**Files:**
- Modify: `src/Darkraise.Testing/Attributes/FactAttribute.cs`, `src/Darkraise.Testing/Attributes/TheoryAttribute.cs`
- Test: `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs` (through `GeneratorHarness`, as its neighbouring tests do)
- Modify: `src/Darkraise.Testing/README.md` (§The surface)

**Interfaces:**
- Consumes: none
- Produces: C5

**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs::A_derived_attribute_calling_the_caller_info_constructor_builds_a_case` (unit, through `GeneratorHarness.Run` and `GeneratorHarness.Execute`, as the file's other tests do): given a source declaring `sealed class ProbeFactAttribute : FactAttribute { public ProbeFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber) { Skip = "probe"; } }` and one `[ProbeFact]` method, asserts the compilation has no error, the registry has one case and that case's skip reason is `probe`; fails today with CS1729 (no constructor takes two arguments).
- Same file, `The_caller_info_constructor_records_file_and_line` (unit): the file aliases the framework's types (`using FrameworkFact = Darkraise.Testing.FactAttribute;`, `using FrameworkTheory = Darkraise.Testing.TheoryAttribute;`), because a bare `FactAttribute` there is xUnit's, which already has this constructor; `new FrameworkFact("a.cs", 7)` has `SourceFilePath == "a.cs"` and `SourceLineNumber == 7`; `new FrameworkTheory()` keeps `Skip`, `DisplayName` and `Timeout` defaults; fails today because the constructor does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: C1a
Expected: build FAIL with CS1729 in the new test.

- [ ] **Step 3: Implement**

1. C5's constructor and properties on `FactAttribute`; `TheoryAttribute` declares the same constructor calling `base(sourceFilePath, sourceLineNumber)`.
2. The generator needs no change if Step 4 passes; if the emitted `new <Attribute>()` fails for a derived attribute, fix the emitter in `src/Darkraise.Testing.Generators` and keep the test.
3. README §The surface lists the constructor and the two properties.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a; `timeout 1200 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-namespace "Darkraise.Tests.Testing*"` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Testing/Attributes src/Darkraise.Testing/README.md tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs
git commit -m "feat(testing): add the caller-info attribute constructor"
```

### Task 4: Helper-executable Git tests move, helper beside the binary

**Files:**
- Move: `Git/AskpassEndToEndTests.cs`, `Git/AskpassHostTests.cs`, `Git/EditorHostTests.cs`, `Git/GitInteractiveRebaseTests.cs`
- Modify: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (helper wiring, C8's Git links), `tests/Darkraise.Tests/Darkraise.Tests.csproj` (drop the AskpassHost reference)

**Interfaces:**
- Consumes: C2, C3 (Task 1), the probe's helper form (Task 1)
- Produces: C7, C8 (Git links)

**Items:** 2
**Depends on:** Task 1, Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Covered by Task 1's test `Every_baseline_test_runs_on_exactly_one_host`**

The fault it catches here: a moved file that the framework host does not list (wiring dropped a file, or the generator skipped a class), or a file left in both places. `AskpassHostTests` itself asserts the helper is beside the test binary, so a wrong C7 form fails it on both hosts.

- [ ] **Step 2: Implement**

1. `git mv` the four files (Global Constraints); remove their `using Xunit;` lines.
2. Add the helper wiring of the form Task 1 recorded (C7). Form 1: a target after `Publish` in `Darkraise.Core.Tests.csproj` that runs `MSBuild` on `../Darkraise.Tests.AskpassHost/Darkraise.Tests.AskpassHost.csproj` with `Targets=Publish` and `Properties="RuntimeIdentifier=$(RuntimeIdentifier);PublishAot=true;PublishDir=$(PublishDir)"`, and a `ProjectReference` with `ReferenceOutputAssembly="false"` whose output reaches the build folder (as `Darkraise.Tests.csproj`'s reference does today: verify the apphost lands there). Form 2 and 3 as spec §3.4.
3. C8's seven Git links in `Darkraise.Core.Tests.csproj`.
4. Remove `../Darkraise.Tests.AskpassHost/…` from `Darkraise.Tests.csproj` once `rg -l AskpassHost tests/Darkraise.Tests -g '*.cs'` lists no file that starts it.

- [ ] **Step 3: Run the checks**

Run: C1a; C1b; C1c; `timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-method "*MigrationBaselineTests*"`; then the Task check.
Expected: all green; the four classes' tests are in both TRX files of C1b and pass; `ls "$CORE_AOT/bin"` shows `Darkraise.Tests.AskpassHost`.

- [ ] **Step 4: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests
git commit -m "test(git): move the helper executable tests"
```

### Task 5: Small areas and the root files move

**Files:**
- Move: `DependencyInjection/`, `Mailing/`, `Crawling/` except the partial class `CrawlClientTests` (`CrawlClientTests.cs` and `CrawlClientTests.BodyLimits.cs`) and any file only it uses, `Mvvm/`, `Telegram/`, `Logging/`, `Business/`, `Documents/` except `Documents/Epub/EpubNamespaceTests.cs`, and the root files `DebounceDispatcherTests.cs`, `InterruptionTokenSourceTests.cs`, `PauseTokenSourceTests.cs`, `ManualClock.cs`, `ManualClockTests.cs`, `TestCulture.cs`, `fork-look.acceptance.cs`
- Create: `tests/Darkraise.Tests/ManualClockGuardTests.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (C8's `ManualClock.cs` link)
- Modify: `tools/tests/test_core_suite_migration_acceptance.py` (`EDITED` gains `ManualClockTests.cs`)

**Interfaces:**
- Consumes: C3, C4 (Task 1)
- Produces: C8 (`ManualClock.cs` link), C11

**Items:** 5, 7, 8, 9, 10, 11, 14, 16, 17
**Depends on:** Task 2, Task 4
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/ManualClockGuardTests.cs::ForeignClocks_reports_a_second_provider` (unit): given `[("x/OtherClock.cs", "internal sealed class OtherClock : TimeProvider { }")]`, asserts `ForeignClocks` returns exactly `["x/OtherClock.cs: OtherClock"]`, and given a source declaring only `public sealed class ManualClock : TimeProvider` returns empty; fails today because `ManualClockGuardTests` does not exist.
- `…::The_framework_host_declares_one_manual_time_provider` (unit): `ForeignClocks` over every `.cs` under `tests/Darkraise.Core.Tests` (bin and obj skipped) is empty.
- `…::The_test_assembly_has_one_manual_time_provider`: the guard moved from `ManualClockTests`, body unchanged but for `typeof(ManualClockGuardTests)`.

- [ ] **Step 2: Run test to verify it fails**

Run: C1a
Expected: build FAIL, `ManualClockGuardTests` missing from the new test's references (or the test file not yet present).

- [ ] **Step 3: Implement**

1. Create C11's `ManualClockGuardTests.cs`; remove the guard method from `ManualClockTests.cs` (C6) and add it to `EDITED`.
2. `git mv` the listed files; remove their using lines; link `ManualClock.cs` back into `Darkraise.Tests` (C8), plus any link the Global Constraints rule needs for a staying file (`TestCulture.cs` if a staying test uses it).
3. Build; any compile error or failure the probe did not record is handled by the Global Constraints rule.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a; C1b; C1c; the `MigrationBaselineTests` and `ManualClockGuardTests` filter run (`--filter-class "*MigrationBaselineTests" --filter-class "*ManualClockGuardTests"`); the Task check.
Expected: all green.

- [ ] **Step 5: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(core): move the small areas to the framework host"
```

### Task 6: Timing flakes move with their guards

**Files:**
- Move: `Crawling/CrawlClientTests.cs` and `Crawling/CrawlClientTests.BodyLimits.cs` (one partial class), `Net/Http/RestClientBodyTimeoutTests.cs`, `Git/AskpassServerTests.cs`, `Git/GitWriteSuppressionTests.cs`, `Git/EditorServerTests.cs`, the file declaring `Sourced11HardeningAcceptanceTests` (and any non-test file only these use)
- Create: `tests/Darkraise.Core.Tests/Portability/TimingTraitTests.cs`
- Modify: `tests/Darkraise.Tests/Portability/TimingTraitTests.cs` (only the `TileJobsTests` entry stays)
- Modify: `tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs` (a21; its own commit)
- Modify: `tools/tests/test_core_suite_migration_acceptance.py` (`NEW_FILES`)

**Interfaces:**
- Consumes: C3, C4, C8 (Git links, Task 4)
- Produces: C9

**Items:** 9, 15
**Depends on:** Task 4, Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Core.Tests/Portability/TimingTraitTests.cs::The_rule_reports_a_missing_flake_and_a_flake_without_the_trait` (unit): given two hand-made `TestCase`s, `A.B.Timed` with trait `Category=Timing` and `A.B.Untimed` with none, and ids `["A.B.Timed", "A.B.Untimed", "A.B.Gone"]`, asserts `Unmarked` returns exactly `["A.B.Untimed: missing Category=Timing", "A.B.Gone: no such test"]`; fails today because the file does not exist.
- `…::The_moved_pool_flakes_are_timing_gated` (unit): `Unmarked(DarkraiseTestRegistry.Build(), Flakes)` is empty.

- [ ] **Step 2: Run test to verify it fails**

Run: C1a
Expected: build FAIL (`TimingTraitTests.Unmarked` does not exist) — or, written before the moves, `The_moved_pool_flakes_are_timing_gated` fails naming all seven ids `no such test`.

- [ ] **Step 3: Implement**

1. `git mv` the seven files (six classes); remove their using lines; add `Portability/TimingTraitTests.cs` to `NEW_FILES`.
2. C9 in the new file, no reflection.
3. The xUnit `Portability/TimingTraitTests.cs` keeps only `(typeof(TileJobsTests), nameof(TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging))` and drops the usings of `Darkraise.Tests.Crawling`, `.Git` and `.Net.Http`.
4. In a commit of its own, `a21_the_eight_tracked_pool_flakes_carry_category_timing` becomes `a21_the_tracked_pool_flake_carries_category_timing`: `flakes` keeps only the `TileJobsTests` row and `Assert.Equal(8, …)` becomes `Assert.Equal(1, …)`; nothing else in the file changes.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a; C1b; C1c; `--filter-class "*TimingTraitTests" --filter-class "*GatesDeclaredAcceptance" --filter-class "*MigrationBaselineTests"` on the xUnit host; the Task check.
Expected: all green; the new rule's two tests pass on both framework runs.

- [ ] **Step 5: Commit**

```bash
git add -A tests/Darkraise.Core.Tests tests/Darkraise.Tests/Crawling tests/Darkraise.Tests/Net tests/Darkraise.Tests/Git tests/Darkraise.Tests/Portability tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(core): move the timing flakes with their guard"
git add tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs
git commit -m "test(imaging): track only the flake left on xUnit"
```

### Task 7: Settings, Configurations, Extensions and Serialization move

**Files:**
- Move: `Settings/`, `Configurations/`, `Extensions/`, `Serialization/`
- Create: `tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs`
- Modify (moved files, C6): the Settings and Configurations JSON files and `Extensions/HttpClientExtensionsJsonTests.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (C8's `RecordingResolver.cs` link), `tools/tests/test_core_suite_migration_acceptance.py` (`EDITED`)

**Interfaces:**
- Consumes: C2 (kept renames), C3, C4
- Produces: C10 (the file and its first two tests)

**Items:** 6, 12, 13, 18
**Depends on:** Task 2
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Covered by Task 1's test `Every_baseline_test_runs_on_exactly_one_host`**

The fault it catches here: a fallback test dropped instead of moved to `ReflectionFallbackTests` (its kept rename is then on neither host), or a moved test missing from the listing. The 27 JSON tests' own assertions catch a context that lacks a type (`NotSupportedException` under C1b's JIT run, where reflection is off).

- [ ] **Step 2: Implement**

1. Create C10's file with `JsonConfigFileProviderTests.No_resolver_round_trips_through_reflection` and `HttpClientExtensionsJsonTests.Null_options_fall_back_to_reflection`, bodies unchanged, test types copied beside them; remove the two methods from their files.
2. `git mv` the four folders; remove using lines.
3. Each Settings and Configurations test the Assumptions list declares, in its own file, `[JsonSerializable(typeof(<each type it serializes>))] internal sealed partial class <File>JsonContext : JsonSerializerContext;` and passes `<File>JsonContext.Default` through the existing option (`SettingsOptions.TypeInfoResolver`, `JsonConfigFileProvider(resolver)`); assertions unchanged. Add each edited file to `EDITED` (C6).
4. Link `Serialization/RecordingResolver.cs` back (C8) while `Net/Http/RestClientJsonTests.cs` and `Jobs/Server/JobRegistryExecutionTests.cs` still use it.

- [ ] **Step 3: Run the checks**

Run: C1a; C1b; C1c; `--filter-class "*ReflectionFallbackTests" --filter-class "*MigrationBaselineTests"` on the xUnit host; the Task check.
Expected: all green; C1b's JIT and native runs report no failure in Settings or Configurations.

- [ ] **Step 4: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(settings): move Settings and Configurations"
```

### Task 8: Jobs and Net move

**Files:**
- Move: `Jobs/`, `Net/` (`RestClientBodyTimeoutTests.cs` already moved)
- Modify: `tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs` (two more tests)
- Modify (moved files, C6): `Jobs/Client/JobClientTests.cs`, `Jobs/Server/JobExecutorTests.cs`, `Jobs/Server/JobRegistryExecutionTests.cs`, `Net/Http/RestRequestBuilderTests.cs`, `Net/Http/RestClientJsonTests.cs`
- Modify: `tests/Darkraise.Tests/Darkraise.Tests.csproj` (the `RecordingResolver.cs` link removed), `tools/tests/test_core_suite_migration_acceptance.py` (`EDITED`)

**Interfaces:**
- Consumes: C10 (Task 7)
- Produces: nothing other tasks name

**Items:** 3, 4
**Depends on:** Task 7
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Covered by Task 1's test `Every_baseline_test_runs_on_exactly_one_host`**

The fault it catches here: `RestClientJsonTests.No_resolver_falls_back_to_reflection` or `JobRegistryExecutionTests.No_resolver_round_trips_arguments_by_reflection` dropped instead of moved. The six JSON tests' own assertions catch a missing context type under C1b; C1b's publish catches the IL2026/IL3050 of `JobExecutorTests.cs:475` if it is left without a context.

- [ ] **Step 2: Implement**

1. Move the two fallback tests into `ReflectionFallbackTests` (C10), copying `RecordingResolver` beside them if they use it.
2. `git mv` `Jobs/` and `Net/`; remove using lines.
3. JSON contexts as Task 7 step 3, through `JobsOptions.TypeInfoResolver` and `RestClientOptions.TypeInfoResolver`; `JobExecutorTests`' direct `JsonSerializer.Serialize` call at its line 475 takes `<File>JsonContext.Default.<Type>`. Add each file to `EDITED`.
4. Remove the `RecordingResolver.cs` link.

- [ ] **Step 3: Run the checks**

Run: C1a; C1b; C1c; the `ReflectionFallbackTests`/`MigrationBaselineTests` filter run; the Task check.
Expected: all green.

- [ ] **Step 4: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(jobs): move Jobs and Net to the framework host"
```

### Task 9: The rest of Git moves

**Files:**
- Move: every remaining file under `Git/` (the seven helpers included)
- Modify: `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` (C8's Git links removed)

**Interfaces:**
- Consumes: C5 (Task 3), C7, C8 (Task 4)
- Produces: nothing other tasks name

**Items:** 2
**Depends on:** Task 3, Task 4, Task 6
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Covered by Task 1's test `Every_baseline_test_runs_on_exactly_one_host`**

The fault it catches here: a Git test, theory row or `[LfsFact]`/`[GpgFact]`/`[CrossCheckRepositoriesFact]` test missing from the framework listing (for example a skip attribute the generator no longer recognises), or a file left behind. Git's own tests catch a behaviour change under the framework's runner (parallelism, the one collection of `GitHistoryEnvironmentTests.cs`, environment isolation).

- [ ] **Step 2: Implement**

1. `git mv` the rest of `Git/`; remove using lines; remove C8's Git links.
2. A failure that appears only under the framework's runner (ordering, parallelism, environment) is a framework defect per the Global Constraints, unless Task 1's probe already recorded it with a planned fix.

- [ ] **Step 3: Run the checks**

Run: C1a; C1b; C1c; the `MigrationBaselineTests` filter run; the Task check.
Expected: all green; skip counts equal on both C1b runs.

- [ ] **Step 4: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests
git commit -m "test(git): move the Git tests to the framework host"
```

### Task 10: SpaceRanger moves, and the final migration checks

**Files:**
- Move: `Games/SpaceRanger/` (fixtures included)
- Modify (moved files, C6): `Quests/QmConversionTests.cs`, `ScriptSchemaCorpusTests.cs`, `Quests/Player/UpstreamPlayer.cs`, `Quests/QuestModelCopyTests.cs`
- Modify: both `.csproj` files (the SpaceRanger `EmbeddedResource` items move)
- Modify: `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs` (two tests), `tools/tests/test_core_suite_migration_acceptance.py` (`EDITED`); `migration-kept-on-xunit.txt` only under decision 9's fallback

**Interfaces:**
- Consumes: C2, C3, C4, Task 1's decision-9 measurement
- Produces: C3's `No_moved_test_remains_on_xunit` and `The_moved_folders_hold_no_xunit_file`

**Items:** 1
**Depends on:** Task 5, Task 6, Task 7, Task 8, Task 9
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `MigrationBaselineTests::No_moved_test_remains_on_xunit` (integration): C3's rule; fails before this task's move because every SpaceRanger id is still on xUnit.
- `MigrationBaselineTests::The_moved_folders_hold_no_xunit_file` (unit): asserts that under `tests/Darkraise.Tests` no `.cs` file is under `Games/SpaceRanger`, `Git`, `Jobs`, `Net`, `Settings`, `DependencyInjection`, `Mailing`, `Crawling`, `Mvvm`, `Telegram`, `Configurations`, `Extensions`, `Logging`, `Business` or `Serialization` (except `Games/SpaceRanger/Quests/QuestModelCopyTests.cs` under decision 9's fallback); `Documents` holds only `Epub/EpubNamespaceTests.cs`; `Portability` holds exactly `CorePortabilityTests.cs`, `CoreAotGuardTests.cs`, `TimingTraitTests.cs` and `ReflectionFallbackTests.cs`; the root's `.cs` files are exactly `ManualClockGuardTests.cs`, `register-sweep-2.acceptance.cs`, `testing-framework.acceptance.cs` and `testing-platform-tooling.acceptance.cs`; fails before the move naming the SpaceRanger files.

- [ ] **Step 2: Run test to verify it fails**

Run: C1a; `--filter-class "*MigrationBaselineTests"` on the xUnit host
Expected: FAIL, both tests naming SpaceRanger ids and files.

- [ ] **Step 3: Implement**

1. `git mv` `Games/SpaceRanger/`; remove using lines (and `using Xunit.Sdk;`).
2. Decision 6: `Assert.Equivalent(Load(), qm, strict: true);` becomes `Assert.Equal(QuestWriter.Write(Load()), QuestWriter.Write(qm));`. `Xunit.Sdk.XunitException` and `XunitException` become `AssertionFailedException`.
3. `QuestModelCopyTests.cs`: the annotations Task 1 found sufficient; under decision 9's fallback it stays in `tests/Darkraise.Tests` instead, unedited, and its ids join `migration-kept-on-xunit.txt`.
4. The two `EmbeddedResource` lines for `Games/SpaceRanger/Quests/Fixtures/*.qm(m)` move to `Darkraise.Core.Tests.csproj` with the same `LogicalName="Darkraise.Tests.Quests.%(Filename)%(Extension)"`; the DontStarve line stays.
5. Add the four edited files to `EDITED`.

- [ ] **Step 4: Run test to verify it passes**

Run: C1a; C1b; C1c; `--filter-class "*MigrationBaselineTests"`; the Task check.
Expected: all green; C1b's publish log has no warning (A3).

- [ ] **Step 5: Commit**

```bash
git add -A tests/Darkraise.Tests tests/Darkraise.Core.Tests tools/tests/test_core_suite_migration_acceptance.py
git commit -m "test(spaceranger): move SpaceRanger to the framework host"
```

### Task 11: CI framework steps run the larger host

**Files:**
- Modify: `.github/workflows/portable-tests.yml`, `.github/workflows/ci.yml` (every framework-host step)
- Modify: `tools/tests/test_workflows.py`, `tools/tests/test_testing_framework_acceptance.py` (`test_a20_the_minimum_is_the_recorded_slice_count`)
- Modify: `docs/dforge/registers/2026-11-30-testing-framework.md` (row 5's note)

**Interfaces:**
- Consumes: Task 1's skip-counting measurement, C7
- Produces: nothing other tasks name

**Depends on:** Task 10
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py`**

- `tools/tests/test_testing_framework_acceptance.py::test_a20_the_minimum_is_the_recorded_slice_count` (unit): reads the recorded minimum as the last `framework-host minimum is (\d+)` in row 5 when present, else the `darkraise-core-tests --list prints (\d+)` value, and asserts every framework-host minimum equals it; fails after Step 3's workflow edit until row 5 records `<M>`.
- (unit) In the tests that pin the framework-host commands (`Framework tests (JIT)`, `Framework tests (linux-x64)`, `Framework coverage`, the macOS JIT step, and `ci.yml`'s `aot` "Framework tests (<rid>)"): each pinned command string gains `--not-trait Category=Timing` and the new minimum `<M>`; fails today because the workflows still say 959 with no trait filter.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools/tests/test_workflows.py`
Expected: FAIL on the pinned framework commands.

- [ ] **Step 3: Implement**

1. `<M>`: from a fresh C1b on the final tree, the JIT run's `total` if Task 1 measured that skipped tests count toward the minimum; otherwise that total minus every git-lfs, gpg and cross-check skip (count them by listing their ids). The xUnit steps keep `--minimum-expected-tests 4000`.
2. Each framework-host step's command gains `--not-trait Category=Timing` and `--minimum-expected-tests <M>`, the `--list-tests json` commands included only if they take the minimum today.
3. Time each framework step's command on the dev host (C1b's JIT and native runs, the publish, and a coverage run); raise any `timeout-minutes` that the measured duration times two exceeds, and its pin in `test_workflows.py`.
4. If C7 is §3.4's third form, each framework publish step sets the variable.
5. Append to the Note cell of row 5 of `docs/dforge/registers/2026-11-30-testing-framework.md`: `; core suite migration 2026-12-02: the framework-host minimum is <M>`, and change `test_a20_the_minimum_is_the_recorded_slice_count` as Step 1 says.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest discover -s tools/tests -v` (the whole "Tool tests" step, A9)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/portable-tests.yml .github/workflows/ci.yml tools/tests/test_workflows.py tools/tests/test_testing_framework_acceptance.py
git add -f docs/dforge/registers/2026-11-30-testing-framework.md
git commit -m "chore(ci): run the migrated framework host"
```

### Task 12: Documentation and the pushed run

**Files:**
- Modify: `CLAUDE.md`, `THIRD-PARTY-NOTICES.md`, `src/Darkraise/Games/SpaceRanger/Quests/UPSTREAM.md`, `src/Darkraise.Testing/README.md`

**Interfaces:**
- Consumes: every earlier task's result
- Produces: nothing

**Depends on:** Task 11
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because the edits are prose that no script reads, and the pushed run's checks are the existing workflows**

- [ ] **Step 2: Implement**

1. CLAUDE.md: the suite sizes line (core xUnit count and `darkraise-core-tests` count, from the final C1b and the Task check's log), the `Darkraise.Core.Tests` and `Darkraise.Tests` descriptions under Tests & Samples, the CI paragraph's `--minimum-expected-tests` value, and `tests/Darkraise.Core.Tests/Git/CrossCheck/` for the cross-check harness path.
2. `CLAUDE.md`, `THIRD-PARTY-NOTICES.md` and `UPSTREAM.md`: every `tests/Darkraise.Tests/Games/SpaceRanger…` or `…/Git…` path that moved points at `tests/Darkraise.Core.Tests/…` (`rg -n 'tests/Darkraise.Tests/(Games/SpaceRanger|Git|Jobs|Net|Settings)'` over the three files is empty afterwards).
3. README: which projects run on the framework; §Moving a file from xUnit gains the rules of this epic (a source-generated JSON context in the test's file, reflection guards stay on xUnit, tests reading inputs outside the repository run only under a JIT run that has them, §3.8); §The surface already lists C5 (Task 3).
4. After Step 4's commit, push for CI: `ALLOW_PUSH=1 git push -u origin feat/core-suite-migration`; `tools/ci-wait.sh --event push` (A12's push run); then `tools/ci-dispatch.sh windows=true` and compare its failing test names with the latest `windows=true` run on `master`'s commit (`gh run list --workflow ci.yml --branch master`); if none exists, push `feat/core-suite-migration-base` at `master`'s commit and dispatch the same there. A12 holds when no failing name of the branch run is missing from the base run.
5. The epic's final report tells the owner, for the modder's and sourced's worktrees (CLAUDE.md §Git Workflow), that a branch of theirs adding a file under a moved folder merges `master` and moves the file by README §Moving a file from xUnit; `The_moved_folders_hold_no_xunit_file` (A4) catches one that does not.

- [ ] **Step 3: Run the checks**

Run: the Integration check (before the commit); after Step 4's commit, step 2.4's push, `tools/ci-wait.sh --event push` and the Windows comparison
Expected: all green; the Windows comparison lists no new failing name.

- [ ] **Step 4: Commit**

```bash
git add CLAUDE.md THIRD-PARTY-NOTICES.md src/Darkraise/Games/SpaceRanger/Quests/UPSTREAM.md src/Darkraise.Testing/README.md
git commit -m "docs(testing): describe the migrated core suite"
```
