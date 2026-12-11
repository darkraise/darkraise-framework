# Review record: 2026-12-02-core-suite-migration

Plan: docs/dforge/plans/2026-12-02-core-suite-migration.md
Retained: 2026-12-03

Review depth: standard (spec,task-risk:4)
Acceptance QA: complete — 1 pass, 1 fail, 1 flaky, 8 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 0 Minor; fixed 0, rejected 1
final review lens test-quality — 0 Critical, 5 Important, 0 Minor; fixed 1, rejected 4
final review lens code-quality — 0 Critical, 2 Important, 0 Minor; fixed 0, rejected 2; parts lang-csharp=1,lang-python=1,type-design=0,docs-comments=0
Test ratio: 37757 test / 12874 code lines (4fd027d..005c50d)
Final review: clean (commits 4fd027d..005c50d)

## Amendments

## A1 — Task 2
Reason: `MigrationBaselineTests` starts the same listing and must get the same raised bound.
Cost if wrong: a no-op sentence when the listing stays under 60 s.
### Old
````text
- `CoreTestsAdoptionTests`: keeps `uids.Length >= 959`; its listing bound becomes at least twice Task 1's measured listing time if that exceeds 60 s.
````
### New
````text
- `CoreTestsAdoptionTests`: keeps `uids.Length >= 959`; its listing bound becomes at least twice Task 1's measured listing time if that exceeds 60 s, and `MigrationBaselineTests` (Task 1), which starts the listing the same way, takes the same bound (through the shared helper if Task 1 reused one; otherwise edit its copied constant and stage `tests/Darkraise.Tests/Testing/Platform/MigrationBaselineTests.cs` in this task's commit).
````

## A2 — Task 10
Reason: forward links added under the Global Constraints link rule have no removal step.
Cost if wrong: one search that finds nothing to remove.
### Old
````text
5. Add the four edited files to `EDITED`.
````
### New
````text
5. Add the four edited files to `EDITED`.
6. Remove from `tests/Darkraise.Tests/Darkraise.Tests.csproj` every `<Compile Include="../Darkraise.Core.Tests/…" Link="…" />` other than `ManualClock.cs` (C8) whose types no file left in `tests/Darkraise.Tests` uses, and check that `tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj` has no `../Darkraise.Tests/` link left; name each removed link in the commit body.
````

## A3 — Task 6
Reason: the link rule may edit `Darkraise.Tests.csproj`, which the task's commit does not stage.
Cost if wrong: staging an unchanged file.
### Old
````text
git add -A tests/Darkraise.Core.Tests tests/Darkraise.Tests/Crawling tests/Darkraise.Tests/Net tests/Darkraise.Tests/Git tests/Darkraise.Tests/Portability tools/tests/test_core_suite_migration_acceptance.py
````
### New
````text
git add -A tests/Darkraise.Core.Tests tests/Darkraise.Tests/Crawling tests/Darkraise.Tests/Net tests/Darkraise.Tests/Git tests/Darkraise.Tests/Portability tests/Darkraise.Tests/Darkraise.Tests.csproj tools/tests/test_core_suite_migration_acceptance.py
````

## A4 — Task 12
Reason: no Early CI consent in the header, so the push and dispatch are deferred to the owner while the documentation work still runs.
Cost if wrong: A12 is reported unverified at the end of the run; the owner runs one push and one dispatch.
### Old
````text
4. After Step 4's commit, push for CI: `ALLOW_PUSH=1 git push -u origin feat/core-suite-migration`; `tools/ci-wait.sh --event push` (A12's push run); then `tools/ci-dispatch.sh windows=true` and compare its failing test names with the latest `windows=true` run on `master`'s commit (`gh run list --workflow ci.yml --branch master`); if none exists, push `feat/core-suite-migration-base` at `master`'s commit and dispatch the same there. A12 holds when no failing name of the branch run is missing from the base run.
5. The epic's final report tells the owner, for the modder's and sourced's worktrees (CLAUDE.md §Git Workflow), that a branch of theirs adding a file under a moved folder merges `master` and moves the file by README §Moving a file from xUnit; `The_moved_folders_hold_no_xunit_file` (A4) catches one that does not.

- [ ] **Step 3: Run the checks**

Run: the Integration check (before the commit); after Step 4's commit, step 2.4's push, `tools/ci-wait.sh --event push` and the Windows comparison
Expected: all green; the Windows comparison lists no new failing name.
````
### New
````text
4. Do not push or dispatch: the plan header carries no `**Early CI:**` consent, so A12 is deferred to the owner. Unless the run's deferral step already wrote a row naming these operations, append to the table of `docs/dforge/registers/2026-12-02-core-suite-migration.md` the row `| 19 | Owner, deferred from Task 12 (A12): fast-forward feat/core-suite-migration to auto/core-suite-migration; ALLOW_PUSH=1 git push -u origin feat/core-suite-migration; tools/ci-wait.sh --event push; then tools/ci-dispatch.sh windows=true and compare its failing test names with the latest windows=true run on master's commit (gh run list --workflow ci.yml --branch master; if none exists, push feat/core-suite-migration-base at master's commit and dispatch the same there); A12 holds when no failing name of the branch run is missing from the base run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A12 | deferred | auto run without Early CI consent |` and stage it with `git add -f` in Step 4's commit. The final report lists A12 as unverified, deferred to the owner.
5. The epic's final report tells the owner, for the modder's and sourced's worktrees (CLAUDE.md §Git Workflow), that a branch of theirs adding a file under a moved folder merges `master` and moves the file by README §Moving a file from xUnit; `The_moved_folders_hold_no_xunit_file` (A4) catches one that does not.

- [ ] **Step 3: Run the checks**

Run: the Integration check (before the commit)
Expected: all green; the register holds the deferred A12 row.
````

## A5 — Header
Reason: the commit-subject pattern contradicts the literal commit commands of Tasks 4, 6 and 7.
Cost if wrong: none.
### Old
````text
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution lines. Moves use `test(<area>): move <area> to the framework host`.
````
### New
````text
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period, no attribution lines. Each task commits with the message its Commit step names.
````

## A6 — Header
Reason: the list of permitted staying-test edits omits edits and new files that tasks mandate.
Cost if wrong: none.
### Old
````text
- A file that stays in `tests/Darkraise.Tests` and stops compiling because a type it uses moved gets that type's file linked back (`<Compile Include="../Darkraise.Core.Tests/<path>" Link="<path>" />`), never an edit. The reverse case is a link too: a moved file that uses a type declared in a file that has not moved yet compiles that file as a link (`<Compile Include="../Darkraise.Tests/<path>" Link="<path>" />`) until the file moves, and each such link is named in the commit body. The only edits to staying tests are the ones this plan names: the tooling acceptance tests and `CoreTestsAdoptionTests` (Task 2), `ManualClockGuardTests` (Task 5), the xUnit `TimingTraitTests` and Imaging's a21 (Task 6).
````
### New
````text
- A file that stays in `tests/Darkraise.Tests` and stops compiling because a type it uses moved gets that type's file linked back (`<Compile Include="../Darkraise.Core.Tests/<path>" Link="<path>" />`), never an edit. The reverse case is a link too: a moved file that uses a type declared in a file that has not moved yet compiles that file as a link (`<Compile Include="../Darkraise.Tests/<path>" Link="<path>" />`) until the file moves, and each such link is named in the commit body. The only edits to staying tests are the ones this plan names: the tooling acceptance tests, `CoreTestsAdoptionTests`, `Testing/Census/SliceSources.cs` and `MigrationBaselineTests`' listing bound (Task 2), `Testing/Generators/RegistryTests.cs` (Task 3), the xUnit `TimingTraitTests` and Imaging's a21 (Task 6), and the xUnit files this plan creates: `MigrationBaselineTests.cs` (Tasks 1 and 10), `ManualClockGuardTests.cs` (Task 5) and `Portability/ReflectionFallbackTests.cs` (Tasks 7 and 8).
````

## A7 — Header
Reason: the auto run works on `auto/core-suite-migration` and has no Early CI consent, so it neither commits to `feat/core-suite-migration` nor pushes.
Cost if wrong: the owner runs the push and dispatch by hand.
### Old
````text
- In-place on branch `feat/core-suite-migration` in `/root/repositories/darkraise-framework-testing`; commits are local; no merge; never push `master` or tags; the branch is pushed only in Task 12, with `ALLOW_PUSH=1`, for its CI run and dispatch.
````
### New
````text
- In-place in `/root/repositories/darkraise-framework-testing` on the auto run's branch `auto/core-suite-migration`, cut from `feat/core-suite-migration` (the run never commits to `feat/core-suite-migration`); commits are local; no merge; nothing is pushed and no workflow is dispatched in this run (the header carries no `**Early CI:**` consent): Task 12 records the push and dispatch as a deferred register row for the owner.
````

## A8 — Task 3
Reason: The framework's `TheoryData<T1>` rejects a collection expression that xUnit's accepts, and SpaceRanger's `QmConversionTests` and `QmReaderTests` use one.
Cost if wrong: The new failing test shows at once if the enumerator change does not satisfy the compiler, before any file moves.
### Old
````text
- Modify: `src/Darkraise.Testing/Attributes/FactAttribute.cs`, `src/Darkraise.Testing/Attributes/TheoryAttribute.cs`
````
### New
````text
- Modify: `src/Darkraise.Testing/Attributes/FactAttribute.cs`, `src/Darkraise.Testing/Attributes/TheoryAttribute.cs`
- Modify (Step 6): `src/Darkraise.Testing/TheoryData.cs`; Test: `tests/Darkraise.Tests/Testing/Authoring/AuthoringTests.cs` and `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs` (the Global Constraints' framework-defect rule allows these tests)
````

## A9 — Task 3
Reason: The `TheoryData<T1>` fix needs its own test, implementation and commit before Task 10 moves SpaceRanger.
Cost if wrong: One extra commit in Task 3.
### Old
````text
```bash
git add src/Darkraise.Testing/Attributes src/Darkraise.Testing/README.md tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs
git commit -m "feat(testing): add the caller-info attribute constructor"
```
````
### New
````text
```bash
git add src/Darkraise.Testing/Attributes src/Darkraise.Testing/README.md tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs
git commit -m "feat(testing): add the caller-info attribute constructor"
```

- [ ] **Step 6: One-column `TheoryData` takes a collection expression (Task 1's probe, ruling td-spread)**

1. Failing tests first:
   - `tests/Darkraise.Tests/Testing/Authoring/AuthoringTests.cs::Theory_data_of_one_column_takes_a_collection_expression` (unit): `Darkraise.Testing.TheoryData<string> data = [.. new[] { "a", "b" }];` (the type fully qualified, as the file's other tests write it), then `X.Equal([["a"], ["b"]], ((IEnumerable<object?[]>)data).ToArray())`. Today the build fails with CS0029.
   - `tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs::A_member_built_by_a_spread_yields_one_case_per_value` (unit, through `GeneratorHarness.Run` and `GeneratorHarness.Execute` as the file's other tests do): the source is a class with `public static TheoryData<string> Rows() => [.. new[] { "a", "b" }];` and a `[Theory] [MemberData(nameof(Rows))] public void M(string s)` that asserts `s` is `"a"` or `"b"`. The test asserts the compilation has no error, the registry has exactly the cases `<class id>.M[0]` and `<class id>.M[1]`, and both pass. Today it fails with CS0029.
2. Implement in `src/Darkraise.Testing/TheoryData.cs`, for `TheoryData<T1>` only. Store the values in a `List<T1>`. `Add(T1 p1)` appends. The public `IEnumerator<T1> GetEnumerator()` returns the list's enumerator, so `T1` becomes the iteration type a collection expression converts to. `IEnumerator<object?[]> IEnumerable<object?[]>.GetEnumerator()` is an explicit implementation yielding `new object?[] { value }` per value, in order, and the non-generic `IEnumerable.GetEnumerator()` returns that one. The class still implements `IEnumerable<object?[]>`, so the generator's cast and `ReadsRows` are unchanged. The two- to eight-column types do not change. Keep the XML docs on the public members.
3. README: under the paragraph that introduces `TheoryData` members (§Writing tests, "A theory over a static member that returns `TheoryData`…"), add one sentence: a one-column `TheoryData<T>` also takes a collection expression such as `[.. names]`, as xUnit's does, and enumerating it directly yields the values (the rows are its `IEnumerable<object?[]>`).
4. Run: C1a; `timeout 1200 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-namespace "Darkraise.Tests.Testing*"` (under the memory cap). Expected: PASS, `Theory_data_yields_its_rows_in_order` and `Theory_data_exists_for_one_to_eight_columns` included.
5. Commit:

```bash
git add src/Darkraise.Testing/TheoryData.cs src/Darkraise.Testing/README.md tests/Darkraise.Tests/Testing/Authoring/AuthoringTests.cs tests/Darkraise.Tests/Testing/Generators/RegistryTests.cs
git commit -m "fix(testing): let TheoryData<T> take a spread"
```
````

## A10 — Task 10
Reason: Decision 6's literal line throws (`QuestWriter` refuses the qm header 0x423A35D4). The ruled replacement compares written bytes under the qmm header `V7`.
Cost if wrong: The test still fails if `QuestWriter` cannot write a raw qm document's dense lists, and the item returns.
### Old
````text
2. Decision 6: `Assert.Equivalent(Load(), qm, strict: true);` becomes `Assert.Equal(QuestWriter.Write(Load()), QuestWriter.Write(qm));`. `Xunit.Sdk.XunitException` and `XunitException` become `AssertionFailedException`.
````
### New
````text
2. Decision 6, as ruled (qm-decision-6): `QuestWriter.Write` refuses a qm header, so the spec's literal line throws `Unknown quest header 0x423A35D4`. In `Converting_leaves_the_qm_document_alone_and_normalises_the_copy`, add this local function right after the `Load` local function:
   ```csharp
   static byte[] Written(QuestDocument doc)
   {
       uint header = doc.Header;
       doc.Header = QmmHeaders.V7;
       try
       {
           return QuestWriter.Write(doc);
       }
       finally
       {
           doc.Header = header;
       }
   }
   ```
   and replace `Assert.Equivalent(Load(), qm, strict: true);` with the two lines `Assert.Equal(Load().Header, qm.Header);` and `Assert.Equal(Written(Load()), Written(qm));`. `V7` has the version block, so the mutated versions and change log reach the bytes. No other line of the file changes (`using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;` is already there). `Xunit.Sdk.XunitException` and `XunitException` become `AssertionFailedException`.
````

## A11 — Task 7
Reason: A fifth reflection-fallback test, `JsonResolutionTests.Reflection_without_resolver_round_trips_an_unlisted_type`, fails natively because trimming removes `Unlisted`'s constructor. Under decision 7 it joins `ReflectionFallbackTests`.
Cost if wrong: Spec A5 and C2 say four fallback tests while five run on xUnit, and the final report must say so.
### Old
````text
- Modify (moved files, C6): the Settings and Configurations JSON files and `Extensions/HttpClientExtensionsJsonTests.cs`
````
### New
````text
- Modify (moved files, C6): the Settings and Configurations JSON files, `Extensions/HttpClientExtensionsJsonTests.cs` and `Serialization/JsonResolutionTests.cs` (its fallback test leaves, ruling json-resolution-fallback)
- Modify: `tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt` (one kept rename added)
````

## A12 — Task 7
Reason: The step that creates `ReflectionFallbackTests` must take the fifth fallback test, its kept rename and its `EDITED` entry.
Cost if wrong: Spec A5 and C2 say four fallback tests while five run on xUnit, and the final report must say so.
### Old
````text
1. Create C10's file with `JsonConfigFileProviderTests.No_resolver_round_trips_through_reflection` and `HttpClientExtensionsJsonTests.Null_options_fall_back_to_reflection`, bodies unchanged, test types copied beside them; remove the two methods from their files.
````
### New
````text
1. Create C10's file with `JsonConfigFileProviderTests.No_resolver_round_trips_through_reflection`, `HttpClientExtensionsJsonTests.Null_options_fall_back_to_reflection` and `Serialization/JsonResolutionTests.Reflection_without_resolver_round_trips_an_unlisted_type`, bodies unchanged, with the test types they use copied beside them (for the third, `Unlisted` as `file sealed class Unlisted { public string? Name { get; set; } }`, plus the `System.Text.Json` and `Darkraise.Serialization` usings). Remove the three methods from their files; `Listed`, the contexts and every other test of `JsonResolutionTests.cs` move with it. Add `Serialization/JsonResolutionTests.cs` to `EDITED` (reason: decision 7, a reflection-fallback test moved to `ReflectionFallbackTests`). Insert into `tests/Darkraise.Core.Tests/migration-kept-on-xunit.txt`, at its sorted ordinal position, the line `Darkraise.Tests.Serialization.JsonResolutionTests.Reflection_without_resolver_round_trips_an_unlisted_type -> Darkraise.Tests.Portability.ReflectionFallbackTests.Reflection_without_resolver_round_trips_an_unlisted_type` (C2's four fallback renames plus this fifth). The epic's final report says five fallback tests stay on xUnit, not four (spec A5).
````

## A13 — Task 9
Reason: Six moved Git theory rows have a raw U+0000 in their display names, which TRX cannot carry, so a1 fails. The fix belongs in the framework's value formatter, with its own test and commit.
Cost if wrong: Assertion messages for control and non-character code points may still differ from xUnit's, while display names become XML-safe.
### Old
````text
1. `git mv` the rest of `Git/`; remove using lines; remove C8's Git links.
2. A failure that appears only under the framework's runner (ordering, parallelism, environment) is a framework defect per the Global Constraints, unless Task 1's probe already recorded it with a planned fix.
````
### New
````text
1. `git mv` the rest of `Git/`; remove using lines; remove C8's Git links.
2. A failure that appears only under the framework's runner (ordering, parallelism, environment) is a framework defect per the Global Constraints, unless Task 1's probe already recorded it with a planned fix.
3. Framework fix (ruling nul-display-names): a theory row's display name must hold no character XML 1.0 cannot carry, because the platform's TRX report rewrites such names and a1 then finds them unlisted (six Git rows: `GitLogFilterTests.A_blank_or_NUL_path_is_refused_rather_than_dropping_the_filter` and `LooseObjectReaderTests.A_corrupt_loose_object_is_invalid_data`). This is its own commit, made before Step 4's.
   - Failing test first, in `tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs`: a new `[Fact] Values_escape_the_characters_xml_cannot_carry` asserting with `X.Equal` that `ValueFormatter.Format` gives `"a\0b"` → `"a\\0b"` (quoted), `"\a\b\f\v"` → `\a\b\f\v` as two-character escapes (quoted), `"\u0001"` → `"\\x01"`, `"\u001f"` → `"\\x1f"`, `"\ud800"` → `"\\xd800"`, `"x\udc00"` → `"x\\xdc00"`, `"￾"` → `"\\xfffe"`, `"￿"` → `"\\xffff"`, the pair `"😀"` unchanged, and the char `'\0'` → `'\\0'`; and that `TestCaseNames.WithArguments("m", ["a\0b"])` is `m("a\0b")` written with a backslash and a zero (C# literal `"m(\"a\\0b\")"`). The existing `Values_are_formatted_without_reflection` rows stay unchanged.
   - Implement in `src/Darkraise.Testing/Internal/ValueFormatter.cs`: `Escape` adds `'\0'` → `\0`, `'\a'` → `\a`, `'\b'` → `\b`, `'\f'` → `\f`, `'\v'` → `\v`; any other char below U+0020 → `\x` + `((int)c).ToString("x2", CultureInfo.InvariantCulture)`; `char.IsSurrogate(c)`, U+FFFE or U+FFFF → `\x` + `x4` of the same value. `Quote` walks the string by index and appends a high surrogate immediately followed by a low surrogate as the two chars unchanged; every other char goes through `Escape`. No other file changes; the generator needs none (it calls `TestCaseNames.WithArguments` at run time).
   - Run under the memory cap, after C1a: `timeout 1200 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-namespace "Darkraise.Tests.Testing*"` (the new fact fails before the change and passes after; nothing else regresses), then `timeout 2400 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance` (every test passes, a1 included).
   - Commit only these two files:

```bash
git add src/Darkraise.Testing/Internal/ValueFormatter.cs tests/Darkraise.Tests/Testing/Assertions/FailureMessageTests.cs
git commit -m "fix(testing): escape control chars in values"
```
````

## A14 — Header
Reason: Since Task 9, the full core Task check no longer fits the 6 GB scope. The xUnit host, the tooling acceptance's `darkraise-core-tests` runs and its NativeAOT publish together exceed the cap.
Cost if wrong: A failure that appears only under the combined load is seen first in the owner's uncapped pushed CI run.
### Old
````text
- Every build and filtered test run on the dev host runs under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit `timeout`, followed by `dotnet build-server shutdown` (the `tools/*.sh` scripts do the shutdown). Never run two core suites, or a core suite and a framework-host run, at once (earlyoom kills them, exit 143). Kill only processes you started.
````
### New
````text
- Every build and filtered test run on the dev host runs under `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800%`, with `-m:2` and an explicit `timeout`, followed by `dotnet build-server shutdown` (the `tools/*.sh` scripts do the shutdown). Never run two core suites, or a core suite and a framework-host run, at once (earlyoom kills them, exit 143). Kill only processes you started.
- Task check and Integration check when memory kills them (ruling task-check-memory-cap, from Task 9 on): run the one-line command once, with no other build, publish or test run of yours going and at least 8 GB in `MemAvailable` of `/proc/meminfo`. A memory kill means earlyoom's exit 143, exit 137, or the scope's `killed by the OOM killer` line. If such a kill ends the run and no test was reported failed, the evidence is instead these three runs, one after another, each exiting 0 with no failed test, after C1a: (1) `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --no-ansi --filter-not-trait Category=Corpus --filter-not-class Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance`; (2) the same command with `--filter-class Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance` in place of the `--filter-not-class` option; (3) `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 2400 tests/Darkraise.Core.Tests/bin/Release/net10.0/darkraise-core-tests --no-ansi --not-trait Category=Corpus`. After the three runs, run `dotnet build-server shutdown` and kill any test process they left that you started. Before run (1), if any `*.orig` file is under `tests/Darkraise.Core.Tests/bin/Release`, delete that folder and rerun C1a (a killed a10 leaves the host instrumented). Task 9's three memory-killed runs of 2026-12-02 count as its attempt. A test that fails in any form fails the check; memory never justifies skipping or filtering a test. The ledger line names which form passed. The first task that uses the three runs appends to the table of `docs/dforge/registers/2026-12-02-core-suite-migration.md` the row `| 20 | Owner, deferred from the Task check (ruling task-check-memory-cap): since Task 9 moved Git, tools/test.sh --project core -c Release --exclude-trait Category=Corpus no longer fits the dev host's 6 GB cap (the xUnit host, the tooling acceptance's darkraise-core-tests runs and its NativeAOT publish share one scope); the auto run took the Task and Integration checks in three capped runs; decide whether to raise the cap for this suite or run the tooling acceptance outside the core xUnit run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A10 | deferred | memory cap |` and stages it with `git add -f` in its commit.
````

## A15 — Task 11
Reason: Task 1 measured that skipped tests do not count, so spec §3.6 calls for the smallest executed count across hosts; the plan subtracts from the total and cannot be met.
Cost if wrong: one dispatch leg with a skip nobody found exits 9; the fix is one number in the workflows, test_workflows.py and register row 5.
### Old
````text
1. `<M>`: from a fresh C1b on the final tree, the JIT run's `total` if Task 1 measured that skipped tests count toward the minimum; otherwise that total minus every git-lfs, gpg and cross-check skip (count them by listing their ids). The xUnit steps keep `--minimum-expected-tests 4000`.
````
### New
````text
1. `<M>`: Task 1 measured that a skipped test does not count toward the minimum, so `<M>` is the smallest executed count (total minus skipped) that every framework host is sure of, from a fresh C1b on the final tree with JIT and native agreeing. Let `X` be the dev host's executed count. A Linux or macOS host (the pool's JIT, native and coverage steps, macOS, linux-arm64, osx-arm64) runs `X` minus every `[LfsFact]` and `[GpgFact]` test that passed on the dev host. The cross-check fact already skips everywhere, and the `ObjectDirectoriesTests` case-sensitivity pair skips exactly one test on any volume. win-x64 runs at least `X`, plus every `Assert.SkipUnless(OperatingSystem.IsWindows(), …)` test, minus the same git-lfs and gpg tests, minus the link tests that skip without symlink rights: the two link rows of `GitWorkTreeDiffTests.An_untracked_read_refuses_a_path_that_leaves_the_work_tree`, `An_untracked_file_link_never_shows_the_file_it_points_to`, `RepositoryScannerTests`' two link tests and `GitConflictResolutionTests.Resolving_a_conflicted_symbolic_link_replaces_the_link_instead_of_writing_through_it`. The 8.3 short-name row counts as skipped. `<M>` is the smaller of the two counts. On the 2026-12-02 tree that is 4152 = 4156 − 2 − 2, against at least 4165 on win-x64. Count each set by listing its ids, and record the derivation and both host counts in the ledger. The xUnit steps keep `--minimum-expected-tests 4000`.
````

## Acceptance evidence after the run (register row 29, ruled 2026-12-03)

The statements QA could not run hold on executed results outside the QA seat:

- A1, A11: `MigrationBaselineTests` (xUnit host) passed in push run 47005318319 and corpus run 47011219742, and again locally on 2026-12-03. QA's host-gated listing tests were not run: they wait for 7.5 GB free, which the shared host did not reach.
- A2: `Framework runs agree` (same counts, JIT and a NativeAOT binary in `$RUNNER_TEMP`, Timing excluded, no failure) passed in both runs.
- A3: Task 9's capped `dotnet publish -r linux-x64` exited 0 with no IL or AOT warning line; CI's `Publish the framework tests` passed in both runs.
- A5, A6: the guards pass on both hosts in both runs, and locally on 2026-12-03 (`ManualClockGuardTests`, both `TimingTraitTests`).
- A8: `Framework tests (linux-x64)` ran the four Git helper test classes from the publish folder in `$RUNNER_TEMP` in both runs.
- A10: a1, a2, a7, a10 and a14 passed in Task 9's capped tooling-acceptance part (26 passed) and again on 2026-12-03 after the follow-up fixes (26 passed with a private `QA_SCRATCH`; a1 and a10 rerun after the last edit).
- A7: QA's QmConversionTests test now pins amendment A10's form, QA's A7 checks read the moved files at the migration commit, and all 13 of QA's A4 and A7 tests pass.
