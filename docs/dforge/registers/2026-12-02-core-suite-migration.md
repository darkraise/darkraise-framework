# Core suite migration — requirements

**Source:** row 7 of docs/dforge/registers/2026-12-01-core-aot.md (owner 2026-12-01: "Rest of portable core"; Imaging, Data, Testing, Aot, Benchmarks and Games/DontStarve stay on xUnit), started by the owner 2026-12-02 ("Start row 7 now")
**Covers:** docs/dforge/specs/2026-12-02-core-suite-migration-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Migrate the rest of the portable core suite off xUnit: Games/SpaceRanger moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 2 | Migrate the rest of the portable core suite off xUnit: Git moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A8, A11 | done | - |
| 3 | Migrate the rest of the portable core suite off xUnit: Jobs moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 4 | Migrate the rest of the portable core suite off xUnit: Net moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 5 | Migrate the rest of the portable core suite off xUnit: Documents moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 6 | Migrate the rest of the portable core suite off xUnit: Settings moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 7 | Migrate the rest of the portable core suite off xUnit: DependencyInjection moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 8 | Migrate the rest of the portable core suite off xUnit: Mailing moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 9 | Migrate the rest of the portable core suite off xUnit: Crawling moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 10 | Migrate the rest of the portable core suite off xUnit: Mvvm moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 11 | Migrate the rest of the portable core suite off xUnit: Telegram moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 12 | Migrate the rest of the portable core suite off xUnit: Configurations moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 13 | Migrate the rest of the portable core suite off xUnit: Extensions moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 14 | Migrate the rest of the portable core suite off xUnit: Logging moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | - |
| 15 | Migrate the rest of the portable core suite off xUnit: Portability moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A4, A5, A6 | done | - |
| 16 | Migrate the rest of the portable core suite off xUnit: the root files moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A5, A7, A11 | done | - |
| 17 | Migrate the rest of the portable core suite off xUnit: Business moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | owner 2026-12-02: Business and Serialization move; Api stays on xUnit |
| 18 | Migrate the rest of the portable core suite off xUnit: Serialization moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | done | owner 2026-12-02: Business and Serialization move; Api stays on xUnit |
| 19 | Owner, deferred from Task 12 (A12): fast-forward feat/core-suite-migration to auto/core-suite-migration; ALLOW_PUSH=1 git push -u origin feat/core-suite-migration; tools/ci-wait.sh --event push; then tools/ci-dispatch.sh windows=true and compare its failing test names with the latest windows=true run on master's commit (gh run list --workflow ci.yml --branch master; if none exists, push feat/core-suite-migration-base at master's commit and dispatch the same there); A12 holds when no failing name of the branch run is missing from the base run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A12 | done | done 2026-12-03: pushed feat/core-suite-migration; at 187c81cfe push run 47005318319 green, corpus run 47011219742 green, windows+aot run 47017156050: every AOT leg green, Windows failures all in base run 46854945264 except two intermittents seen on other branches (row below) |
| 20 | Owner, deferred from the Task check (ruling task-check-memory-cap): since Task 9 moved Git, tools/test.sh --project core -c Release --exclude-trait Category=Corpus no longer fits the dev host's 6 GB cap (the xUnit host, the tooling acceptance's darkraise-core-tests runs and its NativeAOT publish share one scope); the auto run took the Task and Integration checks in three capped runs; decide whether to raise the cap for this suite or run the tooling acceptance outside the core xUnit run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A10 | deferred | memory cap |
| 21 | Task 8 minor: a10's coverage run instruments darkraise-core-tests' output folder in place (*.orig beside each assembly); a killed or overlapping run leaves it instrumented and later a10 runs report no class | - | - | open | - |
| 22 | Task 8 minor: RestClientStreamTests.StartListener reserves a port, releases it, then binds HttpListener to it (time-of-check race, failed once natively) | - | - | open | - |
| 23 | Task 9 discovered: a VBCSCompiler started inside the suite survives dotnet build-server shutdown | - | - | open | - |
| 24 | Task 2 parked preflight-6: counts come from the JIT run and the 959 pins change in Task 11, departing from spec 3.6 | - | - | deferred | Ruling: both departures keep the spec's intent; --list-tests ignores --not-trait |
| 25 | Final re-review F1: test_core_suite_migration_acceptance.py reads each moved file as its adding commit wrote it, not as the tree at MIGRATED | - | - | open | - |
| 26 | Final re-review F2: core_suite_migration_acceptance.py test_A7_decision_6_line_is_the_only_change_to_qmconversion pins the pre-A10 assertion and cannot pass | - | - | open | - |
| 27 | Final re-review F3: src/Darkraise.Testing/README.md says QmConversionTests compares written bytes as decision 6 named; the shipped file follows amendment A10 | - | - | open | - |
| 28 | Final re-review F5: testing-platform-tooling.acceptance.cs total >= 959 is vacuous against a 4,000-test host | - | - | open | - |
| 29 | Final re-review F6: acceptance statements A1, A2, A3, A5, A6, A8, A10, A11 have no executed QA result | - | - | open | - |
| 30 | Windows intermittents seen on this and other branches: Win32UI WindowsProcessLauncherTests.A_child_started_meanwhile_does_not_hold_a_launched_processs_output_open and Imaging.Editor EditorTestUiThreadAcceptanceTests.a4 (exit 2) | - | - | open | - |
| 31 | master's publish.yml macOS job has failed since 2026-11-10; its Git failures are fixed by 187c81cfe, the rest (GitBisect, GitDiff, DontStarve AnimCorpusIndex on 2026-11-10) are unverified since later logs expired | - | - | open | - |
| 32 | CLAUDE.md suite sizes are stale: xUnit host lists 17,366 after the merge with master (CLAUDE.md says 11,009) and the framework host 4,218 | - | - | open | - |
