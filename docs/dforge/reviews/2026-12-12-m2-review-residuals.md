# Review record: 2026-12-12-m2-review-residuals

Plan: docs/dforge/plans/2026-12-12-m2-review-residuals.md
Retained: 2026-12-13

Review depth: full (spec,task-risk:4)
Acceptance QA: complete — 19 pass, 0 fail, 0 flaky, 0 cannot-test, 2 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 0 Minor; fixed 0, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,docs-comments=0
Test ratio: 1370 test / 247 code lines (bfda96f..1efe8a6)
Final review: clean (commits bfda96f..1efe8a6)

## Amendments

## A1 — Task 4
Reason: the A17 test's new forwarding decorator duplicates `RenewalProbeStorage`; a hook on the existing probe does the same with one member.
Cost if wrong: one nullable hook on a shared test helper; existing users and `Calls` are unchanged.
### Old
````text
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`

**Interfaces:**
- Consumes: none
- Produces: C2

**Items:** 36

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `T/Jobs/Server/JobServerShutdownTests.cs::Start_returns_while_a_fetch_blocks_and_a_stop_completes_after_it` (integration): given a `JobServer` over an `IJobStorage` decorator whose `FetchNextJobAsync` blocks its calling thread on a `ManualResetEventSlim` (forwarding the rest to the class's storage), asserts `StartAsync()` returns within the class's `Bound` without the event set; then `StopAsync()` returns a task without blocking (the call returns within `Bound`), the task is not completed before the event is set, completes within `Bound` after it, and `IsRunning` is false (A17); fails today because `JobWorker.Start` runs `RunAsync` up to the blocking fetch on the starting thread, so `StartAsync` never returns while the event is unset (run `StartAsync` on a separate task and bound the wait, so the red run fails instead of hanging; set the event and stop the server in a `finally`, so a red run leaks no blocked task or live server).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests"`
Expected: the new test fails on the bounded `StartAsync` wait.

- [ ] **Step 3: Implement**

In each of the four `Start` methods, assign the task of `Task.Run(() => RunAsync(...), CancellationToken.None)` (for `MaintenanceTask`, `Task.WhenAll` of its two loops, each started that way) instead of calling the loop method directly. Signatures and `WaitAsync` methods are unchanged (C2). No `CHANGELOG.md` line here: Task 5 writes the §3.4 line, which names this change.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS, the existing Jobs tests included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobWorker.cs src/Darkraise/Jobs/Server/ScheduledJobPoller.cs src/Darkraise/Jobs/Server/RecurringJobScheduler.cs src/Darkraise/Jobs/Server/MaintenanceTask.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs
````
### New
````text
- Test: `tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs`
- Modify: `tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs`

**Interfaces:**
- Consumes: none
- Produces: C2

**Items:** 36

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 3 = 6

**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

First add to `RenewalProbeStorage` a `public Action? OnFetch { get; set; }`, invoked synchronously on the calling thread at the start of `FetchNextJobAsync`, before the call is forwarded and counted (`Calls` is unchanged; extend the class's header comment to name `OnFetch` beside `OnGet`). Do not write a new `IJobStorage` decorator.

- `T/Jobs/Server/JobServerShutdownTests.cs::Start_returns_while_a_fetch_blocks_and_a_stop_completes_after_it` (integration): given the class's `Server()` (over `_probe`) with `_probe.OnFetch = () => gate.Wait()` on a `ManualResetEventSlim gate`, asserts `StartAsync()` returns within the class's `Bound` without the event set; then `StopAsync()` returns a task without blocking (the call returns within `Bound`), the task is not completed before the event is set, completes within `Bound` after it, and `IsRunning` is false (A17); fails today because `JobWorker.Start` runs `RunAsync` up to the blocking fetch on the starting thread, so `StartAsync` never returns while the event is unset (run `StartAsync` on a separate task and bound the wait, so the red run fails instead of hanging; set the event and stop the server in a `finally`, so a red run leaks no blocked task or live server).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~JobServerShutdownTests"`
Expected: the new test fails on the bounded `StartAsync` wait.

- [ ] **Step 3: Implement**

In each of the four `Start` methods, assign the task of `Task.Run(() => RunAsync(...), CancellationToken.None)` (for `MaintenanceTask`, `Task.WhenAll` of its two loops, each started that way) instead of calling the loop method directly. Signatures and `WaitAsync` methods are unchanged (C2). No `CHANGELOG.md` line here: Task 5 writes the §3.4 line, which names this change.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 tools/test.sh --project core "FullyQualifiedName~Jobs"`
Expected: PASS, the existing Jobs tests included.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Jobs/Server/JobWorker.cs src/Darkraise/Jobs/Server/ScheduledJobPoller.cs src/Darkraise/Jobs/Server/RecurringJobScheduler.cs src/Darkraise/Jobs/Server/MaintenanceTask.cs tests/Darkraise.Core.Tests/Jobs/Server/JobServerShutdownTests.cs tests/Darkraise.Core.Tests/Jobs/Server/RenewalProbeStorage.cs
````

## A2 — Task 5
Reason: the A12 start-line row's fetch counter fails on correct code (workers may fetch once before the catch cancels them), needs an unlisted helper file, and names a start line `ThrowOnce` never matches; the registry row omits spec A12's enqueued-job clause.
Cost if wrong: a rare flake if an in-flight fetch from the failed start claims the job enqueued after it.
### Old
````text
- Extend `T/Jobs/Server/JobServerShutdownTests.cs::A_start_that_throws_can_be_started_again` (integration, registry row: the existing public-constructor server over `FailingOnceScopeFactory`): add the assertion that `StopAsync()` after the failed start returns a completed task (A12; this row passes before the fix, a pin).
- `...::A_start_whose_start_line_throws_publishes_nothing` (integration): given the `Server()` helper and `_logger.ThrowOnce` set to throw on the `Job server started` line, asserts `StartAsync` throws that exception, `IsRunning` is false, `StopAsync()` returns a completed task, and a counter of `FetchNextJobAsync` calls on the test's storage decorator (add one to `RenewalProbeStorage` if it has none) stays 0 over a 200 ms wall-clock wait after a job is enqueued; then a second `StartAsync` runs the job exactly once (A12); fails today because the start line throws after every field is assigned, so the workers run and fetch.
````
### New
````text
- Extend `T/Jobs/Server/JobServerShutdownTests.cs::A_start_that_throws_can_be_started_again` (integration, registry row: the existing public-constructor server over `FailingOnceScopeFactory`): after the failed start, add the assertion that `StopAsync()` returns a completed task; then move the `QuickJob` enqueue before the second `StartAsync`, wait 200 ms of wall-clock time and assert the job's state (`StateAsync(id)`) is still `JobState.Enqueued` and `_gates.QuickStarted.Task` has not completed; the second `StartAsync` then runs it (`_gates.QuickStarted` within `Bound`) (A12; this row passes before the fix, a pin).
- `...::A_start_whose_start_line_throws_publishes_nothing` (integration): given the `Server()` helper and `_logger.ThrowOnce = "Job server started with 2 workers (server: server)"` (the whole start line: `JobsRecordingLogger` matches the entire message), asserts `StartAsync` throws `InvalidOperationException` with the message `The log sink failed.`, `IsRunning` is false and `StopAsync()` returns a completed task; then enqueues a `QuickJob`, waits 200 ms of wall-clock time, and asserts the job's state is still `JobState.Enqueued` and `_gates.QuickStarted.Task` has not completed (the class's 10 ms `PollingInterval` makes a live worker run it well inside the wait); then a second `StartAsync` runs it once: `_probe.UpdateReturned(id, JobState.Succeeded)` returns true within `Bound` and the job's history (`_storage.GetJobHistoryAsync(id)`) holds exactly one entry whose `State` is `JobState.Succeeded` (A12). Do not count `FetchNextJobAsync` calls and do not change `RenewalProbeStorage` for this test: after the fix the failed start's workers may fetch once on the thread pool before the catch cancels them, so a fetch count is not reliably 0. Fails today because the start line throws after every field is assigned, so the workers keep polling and run the job.
````

## A3 — Task 2
Reason: the planned A19 sequence passes before the fix because `SetCover`'s own `RemoveCover` removes the leftover item; a RemoveCover-only leg fails before the fix.
Cost if wrong: one extra leg in one test; if it does not fail before the fix, the ledger line reports it under the Global Constraint.
### Old
````text
- `...::Epub3_cover_property_outranks_the_legacy_meta_and_replacing_it_reads_back` (unit): given an EPUB 3 package whose `cover` meta names image A (id `legacy-cover`, path `images/a.png`) while the `cover-image` property is on image B (id `b`, path `images/b.png`), asserts `CoverImage` is B; then `RemoveCover`, `SetCover(newBytes, ImageFormat.Png)`, `Write()`, and `EpubReader` on the result opens it, its manifest ids are unique, its `CoverImage` is `newBytes`, and it still holds `images/a.png` (A19); fails today at the re-read: `RemoveCover` drops B's file but leaves its manifest item (`DeleteCoverItem("")` matches nothing), so `EpubReader` throws `EpubParseException` `manifest file … not found in archive`.
````
### New
````text
- `...::Epub3_cover_property_outranks_the_legacy_meta_and_replacing_it_reads_back` (unit): given an EPUB 3 package whose `cover` meta names image A (id `legacy-cover`, path `images/a.png`) while the `cover-image` property is on image B (id `b`, path `images/b.png`), asserts `CoverImage` is B; then `RemoveCover`, `SetCover(newBytes, ImageFormat.Png)`, `Write()`, and `EpubReader` on the result opens it, its manifest ids are unique, its `CoverImage` is `newBytes`, and it still holds `images/a.png` (A19). In the same method, a RemoveCover-only leg on a fresh read of the same package bytes: `RemoveCover()`, `Write()`, and `EpubReader` on the result opens it (no `EpubParseException`), its `CoverImage` is null, its manifest has no item whose href is `images/b.png`, and it still holds `images/a.png`. The replacing sequence alone passes today, because `SetCover` begins with its own `RemoveCover`, which finds no meta and removes B's item through `FindCoverItem`; the RemoveCover-only leg fails today at the re-read: `RemoveCover` drops B's file but leaves its manifest item (`DeleteCoverItem("")` matches nothing), so `EpubReader` throws `EpubParseException` `manifest file … not found in archive`. If that leg passes on the unfixed code too, keep it and report the test in the task's ledger line (Global Constraints).
````
