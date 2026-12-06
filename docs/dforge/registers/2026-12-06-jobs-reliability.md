# Jobs reliability — requirements

**Source:** framework improvement programme spec (docs/dforge/specs/2026-12-06-framework-improvement-design.md) R64, epic M2 #1; audit defects D1 to D6 (docs/dforge/notes/2026-12-05-framework-audit.md); design notes docs/dforge/notes/2026-12-06-jobs-reliability-design-notes.md
**Covers:** docs/dforge/specs/2026-12-06-jobs-reliability-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | D1: A corrupt jobs.json is read as an empty dictionary and the next write persists it, so the queue is lost. The .corrupted copy is overwritten each time (recurring.json and history files included) | docs/dforge/plans/2026-12-06-jobs-reliability.md | A1, A2, A3, A4, A5, A6, A7, A8, A9, A10, A11, A40 | planned | - |
| 2 | D2: The abandoned-job sweep decides from StartedAt alone, with no lease or heartbeat. A job that runs longer than AbandonedJobTimeout is re-enqueued while still running and can execute twice | docs/dforge/plans/2026-12-06-jobs-reliability.md | A12, A13, A14, A15, A21, A26, A36, A39 | planned | - |
| 3 | D3: A stale worker can complete a job another worker has re-claimed: UpdateJobAsync compares only the state, and MarkSucceeded discards the update's boolean result before writing history and starting continuations (the other Mark methods, the shutdown re-enqueue and the continuation updates included) | docs/dforge/plans/2026-12-06-jobs-reliability.md | A15, A16, A17, A18, A19, A20, A22, A28, A37, A38 | planned | - |
| 4 | D4: Recurring jobs can fire twice when two servers share a store. The scheduler upserts unconditionally and nothing compares NextExecutionAt (TriggerRecurringAsync's stale upsert included) | docs/dforge/plans/2026-12-06-jobs-reliability.md | A23, A24, A25, A26 | planned | - |
| 5 | D5: FailContinuationsAsync fails only direct continuations; deeper ones stay in AwaitingParent forever | docs/dforge/plans/2026-12-06-jobs-reliability.md | A27, A29 | planned | - |
| 6 | D6: JobServer.StopAsync cancels running jobs at once and has no timeout, so a job that ignores cancellation blocks shutdown | docs/dforge/plans/2026-12-06-jobs-reliability.md | A30, A31, A32, A33, A34 | planned | - |
| 7 | Constraint: Darkraise.Jobs.EFCore maps JobRecord by convention and must not change before M14, so JobRecord gets no new public property | docs/dforge/plans/2026-12-06-jobs-reliability.md | A35 | planned | - |
| 8 | EfCoreJobStorage keeps D2, D3 and D4: no claim, no heartbeat and no conditional recurring advance | - | - | deferred | M14 epic EF Core bridge and job store (R97); Darkraise.Jobs.EFCore is the data programme's until then (spec 2) |
| 9 | Foreign (data programme): Microsoft.EntityFrameworkCore.Sqlite 10.0.3 pulls SQLitePCLRaw.lib.e_sqlite3 2.1.11, which NuGet reports as NU1903, a known high severity vulnerability (GHSA-2m69-gcr7-jv3q) | - | - | deferred | foreign: the data programme's code (Darkraise.DataProvider.EFCore.Sqlite references the same version); seen 2026-12-06 in the spec's scratch EF Core probe; outside this epic, reported to the owner at the spec review |
| 10 | ContinueWithAsync never checks its parent, so a continuation added to a finished or missing parent waits for ever | - | - | deferred | Fable spec review 2026-12-06: outside D1 to D6, not fixed in this epic |
