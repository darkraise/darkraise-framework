# Core suite migration — design

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

## Decisions

1. **Start.** Asked after the core-aot follow-ups merged (2026-12-02) whether to start register row 7 of
   `docs/dforge/registers/2026-12-01-core-aot.md`. Answer: **"Start row 7 now (Recommended)"**. Row 7's scope is the
   owner's ruling of 2026-12-01: Games/SpaceRanger, Git, Jobs, Net, Documents, Settings, DependencyInjection, Mailing,
   Crawling, Mvvm, Telegram, Configurations, Extensions, Logging, Portability and the root files move into
   `Darkraise.Core.Tests`; Imaging, Data, Testing, Aot, Benchmarks and Games/DontStarve stay on xUnit.
2. **Process.** Answer: **"Full dforge flow (Recommended)"**.
3. **Unlisted folders.** Business (10 tests), Serialization (7) and Api (3, references `Darkraise.Api`). Answer:
   **"Business and Serialization (Recommended)"**: both move; Api stays on xUnit.
4. **Reflection guards.** `CorePortabilityTests`, `CoreAotGuardTests`, `EpubNamespaceTests`, the guard test in
   `ManualClockTests` and `TimingTraitTests` read an assembly's types by reflection. Answer: **"Stay on xUnit, timing
   rewritten (Recommended)"**: the first four stay on xUnit; the timing guard splits, xUnit keeping its Imaging entry
   and `Darkraise.Core.Tests` checking the moved entries against the generated test registry's traits.
5. **Imaging a21.** `Imaging/gates-declared.acceptance.cs` test a21 finds eight timing-sensitive tests by class name in
   the xUnit assembly. Answer: **"Allow this one edit (Recommended)"**: a one-time exception to the owner's
   foreign-tests rule of 2026-12-02; this epic removes the moved entries from a21 in its own commit, and the new
   registry guard checks them. Correction made while writing this spec: the question said six entries and a count of 2;
   six classes move, but `RestClientBodyTimeoutTests` has two entries, so seven entries leave and a21's count becomes 1
   (only `TileJobsTests` stays).
6. **`Assert.Equivalent`.** `QmConversionTests` uses it once. Answer: **"Compare written bytes (Recommended)"**: the line
   becomes `Assert.Equal(QuestWriter.Write(Load()), QuestWriter.Write(qm))` and the file moves.
7. **Reflection fallback tests.** Four tests exist to prove the JIT's reflection-based JSON fallback. Answer: **"One
   xUnit file (Recommended)"**: they move, bodies unchanged, into `tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs`.
8. **Approach.** Answer: **"One host, area by area (Recommended)"**: everything into `Darkraise.Core.Tests`, one plan
   task per area, smallest first, Git and SpaceRanger last. Rejected: a second framework host for Git and SpaceRanger
   (a second CI publish, run and agreement chain), and moving only the friction-free areas (leaves most of row 7 open).

9. **`QuestModelCopyTests` fallback (spec review).** If annotations cannot make it publish warning-free with no
   suppression, answer: **"Stays on xUnit (Recommended)"**: it joins the reflection guards on xUnit and A4 names it as
   the one SpaceRanger file left.
10. **Helper fallback (spec review).** If no form of §3.4 runs the four helper-executable Git files from a NativeAOT
    publish folder, answer: **"Stop and report (Recommended)"**: the epic stops after the first task and returns to the
    owner with the measurement.
11. **Approval (spec review).** Answer: **"Approve, run unattended"**.

Early CI: none

Finish: keep

Worktree: in-place

`Finish` follows CLAUDE.md ("End of a plan or phase: commit locally, keep the branch, no merge and no push unless
told"); `Worktree` follows the owner's rule that testing work runs only in `../darkraise-framework-testing`, on a new
branch `feat/core-suite-migration` cut from `master` there.

## 1. Goal

`Darkraise.Core.Tests` (`darkraise-core-tests`) becomes the host of the whole portable core suite except what the
framework or NativeAOT cannot run: every test of the listed areas runs under the JIT and as a NativeAOT binary through
the Microsoft Testing Platform adapter, with the same outcome it had on xUnit. Done means: the moved tests pass on both
hosts with the counts the listings predict, CI's framework steps run them with updated minimums, `Darkraise.Tests` keeps
only Imaging, Data, Testing, Aot, Benchmarks, Games/DontStarve, Api and the files this spec names, and no test case is
lost (compared by id, §3.9).

## 2. What exists

Measured on 2026-12-02 at `4fd027d7d` (master), or read from source (marked):

- **Size.** The areas hold about 280 files. Run on xUnit with Timing, Corpus and Database excluded, the moving
  namespaces (plus the `Darkraise.Tests` root namespace) gave 3,303 test cases (Git and SpaceRanger are about 80%).
- **Framework surface.** Everything the moving files use exists in `Darkraise.Testing` (README §The surface) except:
  one `Assert.Equivalent` (`Games/SpaceRanger/Quests/QmConversionTests.cs`); two `Xunit.Sdk.XunitException` uses
  (`Games/SpaceRanger/ScriptSchemaCorpusTests.cs`, `Games/SpaceRanger/Quests/Player/UpstreamPlayer.cs`, the latter with
  `using Xunit.Sdk;`); and the `(string? sourceFilePath, int sourceLineNumber)` base constructor that `LfsFact`
  (`Git/GitLfsTests.cs`), `GpgFact` (`Git/GitSigningGpgTests.cs`) and `CrossCheckRepositoriesFact`
  (`Git/CrossCheck/RealRepositoryCrossCheckTests.cs`) call, which `src/Darkraise.Testing/Attributes/FactAttribute.cs`
  lacks. A skip set in a derived attribute's constructor is honoured (the generator's acceptance test
  `LaterSkipFactAttribute`). No moving file uses fixtures or `[ClassData]`; the one collection is defined and used in
  `Git/GitHistoryEnvironmentTests.cs`. No moving assertion was found to depend on xUnit comparing a non-statically-typed
  set as a set (README §The surface), by search, which is not exhaustive.
- **NativeAOT analysis.** `dotnet build tests/Darkraise.Tests -p:IsAotCompatible=true` reports 18 distinct trim/AOT
  warnings in moving folders: the five reflection guards of decision 4, `Games/SpaceRanger/Quests/QuestModelCopyTests.cs`
  (types reach it through `object[]` rows, `GetType()` and `GetGenericArguments()`, which annotations on a `Type`
  parameter may not satisfy; this project allows no suppression, `tests/Darkraise.Tests/Aot/AotProjectTests.cs`) and one
  reflection `JsonSerializer.Serialize` in `Jobs/Server/JobExecutorTests.cs`. Warnings only the native compiler reports
  at publish are not covered by this measurement.
- **Reflection-free JSON.** `Darkraise.Core.Tests` is `PublishAot`, which turns `JsonSerializer.IsReflectionEnabledByDefault`
  off under the JIT too. With that switch off in the xUnit build's runtimeconfig, 37 of the 3,303 cases fail, all with
  `NotSupportedException` for missing JSON metadata or reflection disabled: 33 tests that never pass a resolver for their
  own test types (Settings 23, Configurations 4, Jobs 5, Net 1) and the four fallback tests of decision 7.
- **Shared helpers.** `ManualClock` is used by moving tests and by `Testing/Running`, `Data/Drivers/Pooling/ConnectionPoolTests.cs`
  and `testing-framework.acceptance.cs` (all stay); the guard in `ManualClockTests.cs` reads only its own assembly.
  `TestCulture`, the Git helpers (`GitTestEnvironment`, `CrossCheckHarness`) and the `Serialization` helpers are used
  only by moving files; `fork-look.acceptance.cs` (namespace `Darkraise.Tests.Git`) is a Git test.
  `register-sweep-2.acceptance.cs` (Imaging), `testing-framework.acceptance.cs` and `testing-platform-tooling.acceptance.cs`
  (Testing) stay. Neither test project references the other's assembly (`Darkraise.Tests.csproj` references
  `Darkraise.Core.Tests` with `ReferenceOutputAssembly="false"`).
- **Helper executable.** `Git/AskpassEndToEndTests.cs`, `Git/AskpassHostTests.cs` (which asserts the executable is
  beside the test binary), `Git/EditorHostTests.cs` and `Git/GitInteractiveRebaseTests.cs` start
  `Darkraise.Tests.AskpassHost` from `AppContext.BaseDirectory`; the xUnit build has it there because
  `Darkraise.Tests.csproj` references `tests/Darkraise.Tests.AskpassHost` (an executable referencing only `Darkraise`).
- **Inputs outside the repository.** `Games/SpaceRanger/ScrReaderTests.cs`, `Games/SpaceRanger/ScriptSchemaCorpusTests.cs`
  and `fork-look.acceptance.cs` walk up from `AppContext.BaseDirectory` for inputs (the modder's fixtures, a real
  repository) and return without asserting when none is found, as they do in CI today.
- **Embedded fixtures.** `Darkraise.Tests.csproj` embeds `Games/SpaceRanger/Quests/Fixtures/*.qm(m)` under the logical
  names `Darkraise.Tests.Quests.<file>`, which `QuestFixtures.cs` reads.
- **Skips at start.** The generated registry reads each attribute's `Skip` while it builds (read from
  `src/Darkraise.Testing.Generators/Emit/ClassEmitter.cs`), so the git-lfs and gpg probes, each a static `Lazy`, run
  once per process start, `--list-tests` included, as they do at xUnit discovery today.
- **Timing.** 17 moving tests carry `Category=Timing` (Net, Git, Crawling). CI's framework steps pass no trait filter
  (`portable-tests.yml` "Framework tests (JIT)", "Framework tests (linux-x64)", "Framework coverage", the macOS job;
  `ci.yml` job `aot` "Framework tests (<rid>)"); the Windows job runs `tools/test.sh --project core --exclude-trait
  Category=Timing`, which `tools/test.sh` maps to `--not-trait`.
- **Consumers of the host and of the count 959.**
  - Both workflows: `--minimum-expected-tests 959` and the step command strings, pinned whole by
    `tools/tests/test_workflows.py`, which also pins step time limits and requires one minimum for all hosts.
  - `testing-platform-tooling.acceptance.cs`: a1, a7 and a10 assert 959 by equality and run the whole host as child
    processes with no trait filter; a2 compares the listing with `testing-platform-tooling.core-tests-baseline.txt`; a14
    runs the "Framework runs agree" script over both runs.
  - Register line 12 of `docs/dforge/registers/2026-11-30-testing-framework.md`, read by
    `tools/tests/test_testing_framework_acceptance.py`.
  - `tests/Darkraise.Tests/Testing/Platform/CoreTestsAdoptionTests.cs` (959, a 120 s listing bound) and CLAUDE.md.
  - The dual-compile guards: `Testing/Census/SliceSources.cs` feeds every source under `tests/Darkraise.Core.Tests` to
    `SliceBindingTests` and acceptance A32 of `testing-framework.acceptance.cs`, compiled against xUnit and against the
    framework without the SDK's source generators; `CallSiteCensus` throws on the first compile error.
  - `Testing/SliceGuardTests.cs` (its `MovedFiles` lists the IO and Text files) and
    `tools/tests/test_testing_framework_qa_acceptance.py` fail on the text `Xunit` anywhere under the host's folder.
  - `tools/testing/compare.py` copies every `.cs` under the host's folder into generated projects with no embedded
    resources, helper or adapter.
  - Documents naming moving paths: CLAUDE.md (`tests/Darkraise.Tests/Git/CrossCheck/`), `THIRD-PARTY-NOTICES.md`,
    `src/Darkraise/Games/SpaceRanger/Quests/UPSTREAM.md`.

## 3. Design

### 3.1 Moving a file

Each file moves with `git mv` from `tests/Darkraise.Tests/<path>` to `tests/Darkraise.Core.Tests/<path>`, keeping its
path, namespace and class names, and loses its `using Xunit;` and `using Xunit.Sdk;` lines (the project's global
`using Darkraise.Testing` supplies the names); no moved file contains the text `Xunit`. Its body does not change except
where §3.2 says so. A moved test that fails to compile or pass for any other reason is a framework defect, fixed in
`src/Darkraise.Testing*` with a test in `tests/Darkraise.Tests/Testing`, as README §Moving a file from xUnit says; the
first such defect known now is the missing constructor (§3.2).

### 3.2 The changes a moved file, or the framework, may need

- **Attribute constructor.** `FactAttribute` and `TheoryAttribute` gain xUnit's constructor
  `([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)` (parameterless use
  unchanged), with a generator test that a derived attribute calling it builds a case, and README §The surface lists it.
- **JSON metadata.** Each of the 33 tests that relied on reflection-based JSON passes a source-generated
  `JsonSerializerContext` declared in its own file (`[JsonSerializable(typeof(...))]` for the types it serializes)
  through the API's existing `TypeInfoResolver` option. What the test asserts does not change.
- **The four fallback tests** move into `tests/Darkraise.Tests/Portability/ReflectionFallbackTests.cs` (xUnit), bodies
  unchanged, with the test types they need copied beside them.
- **`QuestModelCopyTests`** gets `[DynamicallyAccessedMembers]` annotations so it publishes warning-free with no
  suppression; its assertions do not change. If annotations cannot do it, the spec review's answer applies (decision 9).
- **`JobExecutorTests`** passes a context for its one direct `JsonSerializer.Serialize` call.
- **`QmConversionTests`**: decision 6. **`XunitException`** becomes `AssertionFailedException` in the two SpaceRanger
  files.
- **Set comparison.** A moved assertion that relied on xUnit comparing a non-statically-typed set as a set gets the cast
  README §The surface prescribes (`(IEnumerable<T>)`); none is known.

### 3.3 What stays on xUnit

`CorePortabilityTests`, `CoreAotGuardTests`, `EpubNamespaceTests`, the guard test of `ManualClockTests` and the new
`ReflectionFallbackTests` stay in `tests/Darkraise.Tests` (`Portability/`, `Documents/Epub/` and, for
`ManualClockGuardTests.cs`, the project root; the clock behaviour tests of `ManualClockTests.cs` move). `ManualClockGuardTests`
gains a source-text check that no file under `tests/Darkraise.Core.Tests` declares a `TimeProvider` subclass other than
`ManualClock` (and the stepping clocks it already names), so the guard covers the assembly most clock users move to.
`TimingTraitTests` keeps only its `TileJobsTests` entry. Api and the folders row 7 excludes are untouched.

### 3.4 Shared helpers and project wiring

- `ManualClock.cs` moves to `Darkraise.Core.Tests`; `Darkraise.Tests.csproj` compiles it as a linked file.
- Git helpers (`GitTestEnvironment` and the other non-test files of `Git/`) are linked into `Darkraise.Core.Tests` while
  the first task's Git files live there and the rest of Git does not; the task that moves the rest of Git moves the files
  and removes the links.
- `Darkraise.Core.Tests.csproj` gains the SpaceRanger `EmbeddedResource` items (same logical names); `Darkraise.Tests.csproj`
  drops them, and drops its AskpassHost reference once no remaining test starts the helper.
- **The helper beside the test binary**, in the build output and in any NativeAOT publish folder, including a folder
  outside the repository as CI uses. Candidate forms, tried in this order by the first task:
  1. a `Darkraise.Core.Tests` publish target that also publishes `Darkraise.Tests.AskpassHost` with NativeAOT for the
     same runtime into the same folder (one native file; the helper references only `Darkraise`, which the last epic
     made NativeAOT-safe), and a `ProjectReference` with `ReferenceOutputAssembly="false"` for the build output;
  2. the same target publishing the helper framework-dependent (its dll, runtimeconfig, deps file and an IL
     `Darkraise.dll` in the folder);
  3. a variable the tests read for the helper's path, set by each CI publish step.
  If none works, decision 10 applies.
- `src/Darkraise/Darkraise.csproj` already grants internals to `darkraise-core-tests`, and the imaging grant list
  (`ImagingAssemblyTests`) already names it.

### 3.5 The timing guard

A new test in `Darkraise.Core.Tests` (`Portability/TimingTraitTests.cs`) lists the seven moved flakes, each id built
from `typeof(T).FullName` and `nameof`. Its rule is a function over a list of cases: it fails when an entry matches no
case or a matching case lacks the trait `Category=Timing`; the test applies it to `DarkraiseTestRegistry.Build()`, and a
second test applies it to a hand-made case without the trait and expects the failure. No reflection. Imaging's a21 keeps
only `TileJobsTests`, its expected count becomes 1 and its method name stops saying eight (decision 5), in a commit of
its own.

### 3.6 CI, tooling and counts

- **Minimum.** Every framework-host step in `portable-tests.yml` and `ci.yml` (JIT, NativeAOT, coverage, macOS, the
  `aot` legs) adds `--not-trait Category=Timing` and takes one `--minimum-expected-tests`, the smallest count that holds
  on all five hosts. The first task measures whether the platform counts skipped tests toward the minimum (the host has
  had none; 23 moving files skip by attribute or at run time); if it does not, the minimum is the count with every
  git-lfs, gpg and cross-check skip taken.
- **Time.** The task that edits CI records each framework step's duration on the dev host; a step limit that the larger
  host can exceed is raised, with the pinned limits in `tools/tests/test_workflows.py`.
- **xUnit core steps** keep `--minimum-expected-tests 4000`.
- **Earlier acceptance tests and tool tests**, changed in the first task so they never fail on a moved file: a1, a7 and
  a10 of `testing-platform-tooling.acceptance.cs` read the expected count from the host's own listing instead of 959
  and pass `--not-trait Category=Timing` to their child runs; a2 keeps its 959-uid baseline and asserts every baseline uid
  is listed, in the baseline's relative order; register line 12 of `2026-11-30-testing-framework.md`,
  `CoreTestsAdoptionTests`, `tools/tests/test_testing_framework_acceptance.py` and `tools/tests/test_workflows.py` follow.
- **Slice-bound guards stay on the first slice.** `SliceSources.Directories` becomes the `IO` and `Text` folders of
  `tests/Darkraise.Core.Tests`, the slice the binding guards and A32 were written for; `SliceGuardTests.MovedFiles`
  stays the first slice's list; `tools/testing/compare.py` copies only the `IO` and `Text` folders. The no-`Xunit`-text
  checks keep covering the whole folder.

### 3.7 Documentation

CLAUDE.md (suite sizes, the `Darkraise.Core.Tests` and `Darkraise.Tests` descriptions, the CI paragraph's counts, the
`Git/CrossCheck` path), `THIRD-PARTY-NOTICES.md`, `src/Darkraise/Games/SpaceRanger/Quests/UPSTREAM.md` and
`src/Darkraise.Testing/README.md` (which projects run on the framework, the new constructor, §Moving a file from xUnit
with the JSON-metadata, reflection-guard and inputs-outside-the-repository rules of this spec). The worktrees that use
these folders (the modder's and sourced's, CLAUDE.md §Git Workflow) are told in the final report: a branch of theirs
that adds a file in an old folder merges `master` and moves the file by the README's procedure; A4 stays as a permanent
test.

### 3.8 Inputs outside the repository

The three tests of §2 that return early stay unchanged (A7). Only a JIT run on a host with those inputs beside the
checkout covers them; CI runs neither host with them, and the native run never does. The README says so.

### 3.9 Order and the baseline

Before the first move, the xUnit listing of the moving namespaces (all traits included) is committed as
`tests/Darkraise.Core.Tests/migration-baseline.txt`, one framework id per line, mapped from xUnit's fully qualified
names by the rule the framework uses (`Namespace.Class.Method`, `[<row>]` for a theory row numbered from 0), captured on
Linux. Then one task per area, each ending with both hosts green for the area: the first task is a deliberate departure
from decision 8's "Git last": it changes the earlier acceptance and tool tests (§3.6), adds the attribute constructor,
moves the four helper-executable Git files with linked helpers, publishes the host with NativeAOT to a folder outside
the repository and measures the riskiest assumption; then the small areas, Settings and Configurations, Jobs and Net, the
rest of Git, SpaceRanger, the guards and a21, CI, and documentation last.

## Acceptance

A1. [test, high] Every id in `tests/Darkraise.Core.Tests/migration-baseline.txt`, minus the ids this spec keeps on xUnit
(listed in the same file's companion `migration-kept-on-xunit.txt`), is listed by `darkraise-core-tests --list-tests`
on Linux, and every kept id is listed by the xUnit host.
A2. [test, high] `darkraise-core-tests` run under the JIT (`dotnet test --project tests/Darkraise.Core.Tests`) and as a
NativeAOT binary published to a folder outside the repository report the same total, passed, failed and skipped
counts, with no failure, Timing excluded.
A3. [test, high] `dotnet publish tests/Darkraise.Core.Tests -c Release -r linux-x64` succeeds with no trim or AOT warning
and no suppression under the 6 GB memory cap.
A4. [test, neg, high] `tests/Darkraise.Tests` contains no file under `Games/SpaceRanger`, `Git`, `Jobs`, `Net`,
`Settings`, `DependencyInjection`, `Mailing`, `Crawling`, `Mvvm`, `Telegram`, `Configurations`, `Extensions`, `Logging`,
`Business` or `Serialization` (except `Games/SpaceRanger/Quests/QuestModelCopyTests.cs` when decision 9's fallback
was taken); `Documents` holds only `Epub/EpubNamespaceTests.cs`; `Portability` holds only
`CorePortabilityTests.cs`, `CoreAotGuardTests.cs`, `TimingTraitTests.cs` and `ReflectionFallbackTests.cs`; of the
root files only `ManualClockGuardTests.cs`, `register-sweep-2.acceptance.cs`, `testing-framework.acceptance.cs` and
`testing-platform-tooling.acceptance.cs` remain. The test that checks it stays in the suite.
A5. [test, high] On xUnit, `Portability/ReflectionFallbackTests` runs the four fallback tests and passes;
`CorePortabilityTests`, `CoreAotGuardTests`, `EpubNamespaceTests` and `ManualClockGuardTests` pass, and
`ManualClockGuardTests` fails on a second `TimeProvider` subclass added under `tests/Darkraise.Core.Tests`.
A6. [test, high] The `Darkraise.Core.Tests` timing rule fails on a case list where a listed test lacks `Category=Timing`
or is missing, and passes on the registry; the xUnit `TimingTraitTests` and Imaging's a21 pass with their one
`TileJobsTests` entry.
A7. [test, neg, high] Each moved file's diff against its xUnit original is a rename plus only the edits §3.1 and §3.2
name: `using Xunit;`/`using Xunit.Sdk;` removed, the decision 6 line, the exception type, a JSON context passed and
declared, and annotations; nothing else.
A8. [test, high] `Git/AskpassEndToEndTests`, `Git/AskpassHostTests`, `Git/EditorHostTests` and
`Git/GitInteractiveRebaseTests` pass from a NativeAOT publish folder outside the repository.
A9. [test, high] Every CI framework-host step passes `--not-trait Category=Timing` and the one measured
`--minimum-expected-tests`; the "Tool tests" step of `portable-tests.yml` passes.
A10. [test, high] a1, a2, a7, a10 and a14 of `testing-platform-tooling.acceptance.cs` pass, a2 with every baseline uid
listed in its relative order; `SliceBindingTests`, acceptance A32 and `SliceGuardTests` pass over the `IO` and `Text`
folders; `tools/testing/compare.py --only slice` builds and runs.
A11. [test, neg, high] No id of `migration-baseline.txt` is listed by neither host, and the xUnit core host lists no
moved id.
A12. [test, high] The pushed branch's push run is green, and a `windows=true` dispatch runs the moved tests through
`tools/test.sh --project core` with no failing test name that `master`'s Windows run does not also fail.

## Riskiest assumption

The Git tests that run `git` child processes and `Darkraise.Tests.AskpassHost` behave under the framework's runner as
they did under xUnit, from the build output and from a NativeAOT publish folder outside the repository; the larger host
publishes under the 6 GB cap with no warning only the native compiler reports; its coverage run and the earlier
epic's nested runs fit their time limits; and the platform's treatment of skipped tests allows one minimum on all
hosts. Evidence so far: the JSON and analyzer measurements of §2 (2026-12-02) cover the in-process behaviour only.
unverified — the plan's first task verifies it.

## Review rulings

- Fable, spec: no trait filter on the framework steps — confirmed (§2 Timing).
- Fable, spec: decision 5's corrected count — confirmed.
- Fable, spec: the timing guard needs no reflection — feasible; it fails when an entry matches no case (§3.5).
- Fable, spec: internals grant — confirmed; no foreign test needs an edit.
- Fable, spec: no fixtures or `[ClassData]` — confirmed.
- Fable, spec: embedded fixtures need the same logical names — confirmed.
- Fable, spec: the skip attributes need the `(string?, int)` constructor — applied (§2, §3.2).
- Fable, spec: four files start the helper, not three — applied (§2, A8).
- Fable, spec: 959 is pinned in more places — applied (§2, §3.6).
- Fable, spec: a1, a7, a10 read the count from the listing, nested runs exclude Timing, changed in the first task — applied.
- Fable, spec: the dual-compile guards — applied: pinned to the IO and Text folders (§3.6, A10).
- Fable, spec: moved files lose `using Xunit.Sdk;`; `SliceGuardTests.MovedFiles` stays the first slice's — applied.
- Fable, spec: `compare.py` pinned to the IO and Text slice — applied.
- Fable, spec: whether skips count toward the minimum is unmeasured — applied: the first task measures it, one minimum for all hosts.
- Fable, spec: annotations may not make `QuestModelCopyTests` warning-free — applied: fallback asked at the spec review (decision 9).
- Fable, spec: name the helper's candidate forms — applied (§3.4).
- Fable, spec: the first task departs from decision 8's order; Git helpers linked meanwhile — applied (§3.4, §3.9).
- Fable, spec: `ManualClock`'s other users and the guard's blind spot — applied (§2, §3.3, A5).
- Fable, spec: three tests return early without outside inputs — applied (§2, §3.8), bodies unchanged.
- Fable, spec: A1 needs a committed baseline and an id rule — applied (§3.9, A1).
- Fable, spec: A4 must constrain Documents and Portability — applied.
- Fable, spec: A7 must allow the edits §3.1 and §3.2 name — applied.
- Fable, spec: A8 names the four files and an outside folder — applied.
- Fable, spec: A9 covers the whole "Tool tests" step — applied.
- Fable, spec: A10 covers a1, a7, a10 and a14 — applied.
- Fable, spec: A11 compares ids, not totals — applied.
- Fable, spec: A12 compares by test name — applied.
- Fable, spec: A6's rule is a function a second test can call — applied (§3.5).
- Fable, spec: three more documents name moving paths — applied (§3.7).
- Fable, spec: the riskiest assumption is too narrow — applied.

## Critic findings

Folded into Fable's round 1: 0 Blocker, 3 High, 12 Medium, 5 Nit.

- [High] The list of what pins the host was incomplete and its fixes came last — fixed: §2, §3.6, §3.9.
- [High] The dual-compile guards could not compile the moved files — fixed: pinned to the IO and Text folders (§3.6).
- [High] The helper placement had no fallback — fixed: candidate forms in §3.4; the fallback is asked at the spec review (decision 10).
- [Medium] The framework-surface claim was false for the three skip attributes — fixed (§3.2).
- [Medium] The minimum relied on unmeasured skip counting — fixed (§3.6).
- [Medium] Annotation may not fix `QuestModelCopyTests` — asked at the spec review (decision 9).
- [Medium] A2 cannot see tests that pass without asserting natively — answered: §3.8 states which runs cover them; bodies stay unchanged (A7).
- [Medium] `compare.py` missing from the tooling list — fixed (§3.6).
- [Medium] The timing guard could pass checking nothing — fixed (§3.5).
- [Medium] A1 and A11 had no baseline — fixed (§3.9).
- [Medium] Skip probes run at every start of the host — answered: they ran at xUnit discovery too, once per process (static `Lazy`); the first task measures listing time against `CoreTestsAdoptionTests`' 120 s bound, and the framework does not change for it.
- [Medium] The one-`ManualClock` guard loses the moved assembly — fixed (§3.3, A5).
- [Medium] No duration measured against step limits — fixed (§3.6 Time).
- [Medium] The first task departs from decision 8 — recorded (§3.9).
- [Medium] Work in flight in other worktrees — answered (§3.7).
- [Nit] Four files start the helper — fixed.
- [Nit] Three documents name moving paths — fixed.
- [Nit] A4 left Documents and Portability open — fixed.
- [Nit] a2 as a subset drops order — fixed: relative order kept.
- [Nit] Set comparison not addressed — fixed (§2, §3.2).
