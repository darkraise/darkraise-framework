# Data job storage — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 19, R32; the owner's answers of 2026-12-08 to the scope questions of this epic's brainstorm
**Covers:** docs/dforge/specs/2026-12-08-data-job-storage-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R32: A database-backed IJobStorage in core on this module, passing the existing job-storage behaviour tests on PostgreSQL | - | A1-A2, A24, A27 | open | - |
| 2 | Owner 2026-12-08: the store implements jobs-reliability's contract (claim ids, heartbeat renewal, the conditional recurring advance, the abandoned-job requeue); the plan waits until master holds auto/jobs-reliability | - | A3-A10 | open | - |
| 3 | Owner 2026-12-08: a job is claimed by a conditional update through the data module's public API, trying the next candidate on a lost race | - | A3, A12-A13, A18 | open | - |
| 4 | Owner 2026-12-08: own tables, an opt-in AutoCreateTables with TablePrefix and Schema options; a database created by Darkraise.Jobs.EFCore is not taken over and that project is untouched | - | A14-A17 | open | - |
| 5 | Critic 2026-12-08: RecurringJobScheduler advances a recurring job and then creates the job as two storage calls, so a storage failure between them loses that occurrence; fix in the Jobs server (create first under an id derived from the recurring id and the occurrence, then advance) | - | - | deferred | Improvement programme's code (auto/jobs-reliability); out of this epic's scope unless the spec review makes it a prerequisite |
