# Data job storage — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 19, R32; the owner's answers of 2026-12-08 to the scope questions of this epic's brainstorm
**Covers:** docs/dforge/specs/2026-12-08-data-job-storage-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R32: A database-backed IJobStorage in core on this module, passing the existing job-storage behaviour tests on PostgreSQL | docs/dforge/plans/2026-12-09-data-job-storage.md | A1-A2, A24, A27 | planned | - |
| 2 | Owner 2026-12-08: the store implements jobs-reliability's contract (claim ids, heartbeat renewal, the conditional recurring advance, the abandoned-job requeue); the plan waits until master holds auto/jobs-reliability | docs/dforge/plans/2026-12-09-data-job-storage.md | A3-A10 | planned | - |
| 3 | Owner 2026-12-08: a job is claimed by a conditional update through the data module's public API, trying the next candidate on a lost race | docs/dforge/plans/2026-12-09-data-job-storage.md | A3, A12-A13, A18, A36 | planned | - |
| 4 | Owner 2026-12-08: own tables, an opt-in AutoCreateTables with TablePrefix and Schema options; a database created by Darkraise.Jobs.EFCore is not taken over and that project is untouched | docs/dforge/plans/2026-12-09-data-job-storage.md | A14-A17, A35 | planned | - |
| 5 | Critic 2026-12-08: RecurringJobScheduler advances a recurring job and then creates the job as two storage calls, so a storage failure between them loses that occurrence; the fix is in the Jobs server and needs a create-if-absent member on IJobStorage (false when the id exists; the file store's CreateJobAsync overwrites), called before the advance with an id of at most 32 characters derived from the recurring id and the occurrence | - | - | deferred | Improvement programme's code (auto/jobs-reliability); out of this epic's scope unless the spec review makes it a prerequisite |
| 6 | Fable 2026-12-08: JobWorker writes a history entry after the claim and before the body; when that write throws, the job waits Processing under a claim nobody renews until the sweep | - | - | deferred | Improvement programme's code (auto/jobs-reliability); found by Fable's spec review 2026-12-08; out of this epic's scope |
| 7 | Fable 2026-12-08: JobExecutor reads the job before the body; when that read throws, the storage exception is recorded as the job's failure and consumes a retry for a body that never ran | - | - | deferred | Improvement programme's code (auto/jobs-reliability); found by Fable's spec review 2026-12-08; out of this epic's scope |
