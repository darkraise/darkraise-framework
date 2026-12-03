# Core suite migration — requirements

**Source:** row 7 of docs/dforge/registers/2026-12-01-core-aot.md (owner 2026-12-01: "Rest of portable core"; Imaging, Data, Testing, Aot, Benchmarks and Games/DontStarve stay on xUnit), started by the owner 2026-12-02 ("Start row 7 now")
**Covers:** docs/dforge/specs/2026-12-02-core-suite-migration-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Migrate the rest of the portable core suite off xUnit: Games/SpaceRanger moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 2 | Migrate the rest of the portable core suite off xUnit: Git moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A8, A11 | doing | - |
| 3 | Migrate the rest of the portable core suite off xUnit: Jobs moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 4 | Migrate the rest of the portable core suite off xUnit: Net moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 5 | Migrate the rest of the portable core suite off xUnit: Documents moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 6 | Migrate the rest of the portable core suite off xUnit: Settings moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 7 | Migrate the rest of the portable core suite off xUnit: DependencyInjection moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 8 | Migrate the rest of the portable core suite off xUnit: Mailing moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 9 | Migrate the rest of the portable core suite off xUnit: Crawling moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 10 | Migrate the rest of the portable core suite off xUnit: Mvvm moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 11 | Migrate the rest of the portable core suite off xUnit: Telegram moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 12 | Migrate the rest of the portable core suite off xUnit: Configurations moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 13 | Migrate the rest of the portable core suite off xUnit: Extensions moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 14 | Migrate the rest of the portable core suite off xUnit: Logging moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | - |
| 15 | Migrate the rest of the portable core suite off xUnit: Portability moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A4, A5, A6 | doing | - |
| 16 | Migrate the rest of the portable core suite off xUnit: the root files moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A5, A7, A11 | doing | - |
| 17 | Migrate the rest of the portable core suite off xUnit: Business moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | owner 2026-12-02: Business and Serialization move; Api stays on xUnit |
| 18 | Migrate the rest of the portable core suite off xUnit: Serialization moves into Darkraise.Core.Tests | docs/dforge/plans/2026-12-02-core-suite-migration.md | A1, A2, A4, A7, A11 | doing | owner 2026-12-02: Business and Serialization move; Api stays on xUnit |
| 19 | Owner, deferred from Task 12 (A12): fast-forward feat/core-suite-migration to auto/core-suite-migration; ALLOW_PUSH=1 git push -u origin feat/core-suite-migration; tools/ci-wait.sh --event push; then tools/ci-dispatch.sh windows=true and compare its failing test names with the latest windows=true run on master's commit (gh run list --workflow ci.yml --branch master; if none exists, push feat/core-suite-migration-base at master's commit and dispatch the same there); A12 holds when no failing name of the branch run is missing from the base run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A12 | deferred | auto run without Early CI consent |
| 20 | Owner, deferred from the Task check (ruling task-check-memory-cap): since Task 9 moved Git, tools/test.sh --project core -c Release --exclude-trait Category=Corpus no longer fits the dev host's 6 GB cap (the xUnit host, the tooling acceptance's darkraise-core-tests runs and its NativeAOT publish share one scope); the auto run took the Task and Integration checks in three capped runs; decide whether to raise the cap for this suite or run the tooling acceptance outside the core xUnit run | docs/dforge/plans/2026-12-02-core-suite-migration.md | A10 | deferred | memory cap |
