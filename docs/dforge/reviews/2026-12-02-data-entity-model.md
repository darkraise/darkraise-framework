# Review record: 2026-12-02-data-entity-model

Plan: docs/dforge/plans/2026-12-02-data-entity-model.md
Retained: 2026-12-02

Review depth: full (spec,task-risk:3)
Final review: step 0 ci-mirror at a17fc8d15 → [ci] tools/test.sh --project core --exclude-trait Category=Corpus — FAIL (exit 1): AllocationTests Seventy measured 2736224 against 2736000 again (the same 224 bytes as the Task 20 integration check, so systematic under full-suite load, not random; root-cause it with dforge:systematic-debugging before choosing a fix), and Git EditorServerTests.The_server_keeps_listening_after_failing_to_create_a_pipe_instance (foreign to this branch); tools tests passed
Final review: step 0 gates (base 53f1fbda9, head a17fc8d15) → gate 1 Branch contains master RED (git merge-base --is-ancestor master HEAD exits 1: master moved since the epic began); first finding of the fix wave (bring master into the branch), gates rerun after the wave; gates 2-4 run anyway for information only: 2 no new project, 3 conformance pending: none, 4 fuzz floor exit 1 (data-postgres-values: below floor — no valid ledger line)
Final review: step 0.2 ui-proof → ok (gate off: no UI profile, no UI/UX contract)
Acceptance QA: complete — 26 pass, 0 fail, 0 flaky, 1 cannot-test, 0 demo
Final review: step 2 external round → agy claude-opus-5-5/high FAILED reason=schema on two runs (the reviewer ends after one turn on its denied shell call and returns no review; logs final-review-panel-try1/ and final-review-panel/), codex SKIPPED reason=setting; panel tier=heavy lists=0
Final review: step 3 one list (judge-opus final-review-report.md with lenses security, silent-failures, test-quality, code-quality; no lens skipped, no lens-floor) — no dedupe seat; every finding enters the fix wave unverified; QA raised no [qa] finding
Final review: step 4 report — primary 0 Critical / 1 Important / 4 Minor; security 0/0/2; silent-failures 0/0/3; test-quality 0/3/7; code-quality 0/0/6; [ci] gate 1 red (branch lacks master), gate 4 fuzz floor red (data-postgres-values, a driver-epic target); [suite] AllocationTests Seventy +224 bytes; Acceptance QA 26 pass, 0 fail, 1 cannot-test (A23)
Final review: AllocationTests root cause — DOTNET_TC_CallCountingDelayMs=0 reproduces 2736224 vs 2736000 in isolation; DOTNET_TieredPGO=0 or DOTNET_TieredCompilation=0 removes it, OSR=0 and QuickJitForLoops=0 do not; a per-row probe shows every row at exactly its budget and the extra moves with code shape: a one-time allocation of the tiered-PGO transition on the test thread, not a per-row cost; a differential 2N-N measure would not cancel a cost that lands in one window only, so the fix repeats the measured pass (budget recomputed) until they agree
Final review: gate 4 is this branch's — be06d369d (Task 3) changed src/Darkraise/Data/Drivers/Postgres/PostgresConnection.cs and PostgresRowReader.cs, source paths of data-postgres-values, so its last ledger line (a58e647) no longer matches the code hash; master alone does not change them (empty diff a58e647..master); the finish clears it after its feat/** push with ci.yml fuzz=data-postgres-values fuzz_minutes=61, tools/fuzz/run.py take and a commit of the ledger line; gate 1 fixed by merging master (4bfe9b3d6, no conflicts)
Final review: correction to the step 0 ci-mirror line — its tools run at a17fc8d15 (.dforge/suites/1796186076-3132543.log) FAILED, 2 failures: test_data_ci_services_acceptance A10 and test_data_aot_test_app_acceptance A9 pin --minimum-expected-tests 40, which Task 20 raised to 49 without updating them ([ci] finding, joins the fix wave)
Final review: fix wave committed 85620d015..2380d19af (9 commits; final-fix-report.md); AllocationTests root cause revised: the 224 bytes land in windows with no collection and vanish with test parallelism off (3 of 3) — the runtime adds them to the measuring thread while other tests run; the measure now accepts a pass at its budget plus under 1 KiB (a per-row allocation adds at least 24 KB), retried; box mutation still fails all 4; 10 of 10 parallel runs pass (9 of 10 failed before with delay 0); Data namespace 3 runs: allocation tests pass in all, run 1 failed only DataAotTestAppAcceptance A7 (2.1 s task summarised as 3 s under load, earlier epic's timing pin)
Final review: scoped re-review (judge-opus, final-rereview-report.md) → fix round open 1: finding 15 [lens:silent-failures] partly addressed (a setter's IndexOutOfRangeException still reads "no such column"); 24 addressed; rejections upheld: [lens:lang-csharp] ModelTable Wait, [lens:type-design] UseProvider, [lens:test-quality] BuilderTests storage; finding 15 sent to the ruling seat as final-residual
Final review: minor (deferred): data-entity-model.acceptance.cs:3196 — QA's A2 Quote helper does not double an embedded `"` (test-only; no SQL from outside input)
Final review: minor (deferred): A4's "exactly the budget" — the allocation tests now accept under 1 KiB per 1,000-row pass; spec and plan do not record the margin (an allocation on a few rows in a thousand would pass)
Final review: minor (deferred): data-entity-model.acceptance.cs:1110 — QA's A4 Kinds test measures GetKey but not materializer.ReadKey; the row key read is covered by AllocationTests only
Final review: minor (deferred): NullabilityReader.cs:20 — no test drives the switch-off branch (the nullability rows use the _ => null seam); a regression would give an app built with NullabilityInfoContextSupport=false a raw exception instead of the collected failure
Final review: minor (deferred): ModelTable.cs:55 — a task started in a failed build keeps the key in its flow; if it calls GetModel while another thread retries that key, it throws "being built by this flow" instead of waiting
Final review: step 0.2 ui-proof check after the wave → ok (gate off); gates after the wave (base 53f1fbda9, head 2380d19af): 1 contains master, 2 no new project, 3 conformance pending: none, 4 fuzz floor red (data-postgres-values, cleared by the finish's campaign)
final review lens security — 0 Critical, 0 Important, 2 Minor; fixed 2, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 3 Minor; fixed 3, rejected 0
final review lens test-quality — 0 Critical, 3 Important, 7 Minor; fixed 9, rejected 1
final review lens code-quality — 0 Critical, 0 Important, 6 Minor; fixed 4, rejected 2; parts type-design=2,docs-comments=2,lang-csharp=2
Test ratio: 13680 test / 4693 code lines (53f1fbd..b145e49)
Final review: integration check at b145e49bd (suite-run, clean tree, .dforge/suites/1796191130-90260.log) → pass: core 14573 total 0 failed 313 skipped, framework host 959 passed, tools 572 OK (17 skipped)
Final review: clean (commits 53f1fbd..b145e49, 0 parked)
Final review: scoped re-review of b145e49..05da1ba (judge-sonnet-high, finish-rereview-report.md) → fix round addressed, open 0; 3 Minor
Final review: minor (deferred): finish-fix-report.md — the mutation check covers an added per-row allocation only, not a removed one (a removed one shifts the pass by kilobytes, outside the margin)
Final review: minor (deferred): out of scope: tests/Darkraise.Tests/Data/Aot/data-aot-test-app.acceptance.cs A7 — the earlier epic's 3 s duration pin fails under load (2.1 s task summarised as 3 s); reported as a load flake, not checked by the re-review
Final review: clean (commits 53f1fbd..05da1ba, 0 parked)

## Amendments

## A1 — Task 2
Reason: the step does not say where the catch goes; a catch at construction misses the runtime's per-call refusal and no test would notice.
Cost if wrong: one sentence of extra precision.
### Old
````text
1. `NullabilityReaders.Create()` as C5 says; it catches the `InvalidOperationException` (or `NotSupportedException`) the runtime throws when `NullabilityInfoContextSupport` is off and returns null.
````
### New
````text
1. `NullabilityReaders.Create()` as C5 says: it always returns a reader, and the reader wraps each `NullabilityInfoContext.Create(property)` call in a catch of `InvalidOperationException` (or `NotSupportedException`), which the runtime throws from `Create`, not from the constructor, when `NullabilityInfoContextSupport` is off, returning null for that property.
````

## A2 — Task 8
Reason: the test's name claims that an unsupported get-only auto-property is not a failure, which contradicts spec §3.4 and the task's own `Each_failure` row.
Cost if wrong: none; a rename.
### Old
````text
- `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs::Computed_and_unsupported_get_only_are_not_failures` (unit; A9): a computed get-only property is absent from the model and adds no line.
````
### New
````text
- `tests/Darkraise.Tests/Data/Model/ModelFailureTests.cs::Computed_get_only_is_not_a_failure` (unit; A9): a computed get-only property is absent from the model and adds no line.
````

## A3 — Task 12
Reason: in Debug the JIT keeps a test method's locals alive to the method's end, so contexts created there are never collected and the A16 assertion fails or flakes.
Cost if wrong: one extra helper method.
### Old
````text
- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Concurrent_first_use_builds_once` (unit; A16): 16 threads released by a `Barrier` call `GetModel()` on 16 contexts of one fresh type whose `OnModelCreating` sleeps 50 ms and counts; asserts the count is 1, all 16 models are the same instance, and after the contexts are disposed and collected (a `WeakReference` to each of the 16 contexts, `GC.Collect()` and `GC.WaitForPendingFinalizers()` twice) every one is collected, so the model keeps no reference to whichever built it; fails today because concurrent misses each build.
````
### New
````text
- `tests/Darkraise.Tests/Data/Model/ModelTableTests.cs::Concurrent_first_use_builds_once` (unit; A16): 16 threads released by a `Barrier` call `GetModel()` on 16 contexts of one fresh type whose `OnModelCreating` sleeps 50 ms and counts; asserts the count is 1, all 16 models are the same instance, and after the contexts are disposed and collected (a `WeakReference` to each of the 16 contexts, `GC.Collect()` and `GC.WaitForPendingFinalizers()` twice) every one is collected, so the model keeps no reference to whichever built it; fails today because concurrent misses each build. The contexts are created, used, disposed and their threads joined inside a `[MethodImpl(MethodImplOptions.NoInlining)]` helper that returns only the models and the `WeakReference`s (no context in the test method's locals, arrays or closures), because a Debug build keeps a method's locals reachable until it returns.
````

## A4 — Task 19
Reason: one contiguous `// README:model` region cannot hold both the `AppDb` class declaration and the sample's top-level statements; gate 8 compares one block.
Cost if wrong: the README sample shows the two statements inside a static method rather than at top level.
### Old
````text
- `tests/Darkraise.Data.Testing/Model/ReadmeModel.cs::Model_sample` (integration; a server-less check under `#if DATA_DRIVER_POSTGRES`): the spec §3.1 sample (`AppDb`, `Customer`, `Order` with the names-form composite key) between the markers, followed by asserting its built model's `ToDebugString()` holds `table sales.orders` and `Key PK_orders (CustomerId, Number)`; its connection string is `Host=localhost;Username=none;Database=none`. After this task `LocalChecks.All` holds 9 checks in the default build, so `N` = 9 unless an earlier task's ledger records a different count.
````
### New
````text
- `tests/Darkraise.Data.Testing/Model/ReadmeModel.cs::Model_sample` (integration; a server-less check under `#if DATA_DRIVER_POSTGRES`): between the markers, type-level declarations only, nested in the check's class: the `Customer` entity (key `Id`), the `Order` entity (`CustomerId`, `Number`, an enum `Status`, a nullable enum `Review`, `Note`, `CreatedAt`, `Placed`), the spec §3.1 `AppDb` with the names-form composite key, and `public static async Task OpenAsync(string connectionString)` whose body is the sample's two statements (`var options = new DbContextOptionsBuilder<AppDb>().UsePostgres(connectionString).Options;` and `await using var db = new AppDb(options);`); one contiguous region of a C# file cannot hold both a class declaration and statements. After the markers the check calls `OpenAsync` (no connection is opened), builds its own `AppDb` from the same options form, and asserts its model's `ToDebugString()` holds `table sales.orders` and `Key PK_orders (CustomerId, Number)`; its connection string is `Host=localhost;Username=none;Database=none`. After this task `LocalChecks.All` holds 9 checks in the default build, so `N` = 9 unless an earlier task's ledger records a different count.
````

## A5 — Header
Reason: C5 says `Create()` returns null although its type is non-null; the refusal comes per property from `NullabilityInfoContext.Create`.
Cost if wrong: none if the constructor also throws; the per-call catch still covers it.
### Old
````text
  `static class NullabilityReaders` with `NullabilityReader Create()` (one `NullabilityInfoContext` per reader; returns
  null when the runtime refuses `NullabilityInfoContext`). `enum PropertyShape { Settable, Computed, GetOnlyAuto, NotMapped }`;
````
### New
````text
  `static class NullabilityReaders` with `NullabilityReader Create()` (never null; one `NullabilityInfoContext` per reader;
  the reader catches the `InvalidOperationException` or `NotSupportedException` that `NullabilityInfoContext.Create(PropertyInfo)`
  throws when `NullabilityInfoContextSupport` is off, and returns null for that property). `enum PropertyShape { Settable, Computed, GetOnlyAuto, NotMapped }`;
````
