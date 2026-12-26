# Data module architecture — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 4, and the owner's answers of 2026-11-29
**Covers:** docs/dforge/specs/2026-11-29-data-architecture-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R1: all runtime code in src/Darkraise/Data under Darkraise.Data.*; core keeps zero PackageReferences and no native import; an app that selects one provider does not carry the others | docs/dforge/plans/2026-11-29-data-architecture.md | A5, A6, A8, A9 | done | the publish half closes at epic 7 |
| 2 | R2: no runtime code generation and no reflection the AOT analyzers cannot prove; reflection at startup only; every UnconditionalSuppressMessage listed with its justification | docs/dforge/plans/2026-11-29-data-architecture.md | A1, A2, A3, A4, A11 | done | - |
| 3 | R9: an architecture spec records namespaces and layering, the driver contract, the type-mapping model, typed accessors and what the trimmer keeps, the query pipeline and its SQL cache, the error model, pooling, synchronous operations, and what is ported from where | docs/dforge/plans/2026-11-29-data-architecture.md | A10 | done | owner closed on check, 2026-11-29; A10 is a demo statement: read src/Darkraise/Data/README.md and the Data entries of CLAUDE.md |
| 4 | Owner: spec plus guard tests - an empty src/Darkraise/Data with its README and the tests that enforce R1 and R2 from day one | docs/dforge/plans/2026-11-29-data-architecture.md | A1 to A11 | done | owner closed on check, 2026-11-29; A1 to A9 and A11 passed acceptance QA; A10 is a demo statement for the owner (the README and the CLAUDE.md entries) |
| 5 | Acceptance test a9 only checks that Darkraise.csproj sets TreatWarningsAsErrors (re-review Minor, Task 5) | - | - | done | a9 now requires TreatWarningsAsErrors, IsAotCompatible and AnalysisLevel set once and unconditionally, no WarningsNotAsErrors, and no NoWarn code other than CS1591 |
| 6 | GlobalSuppressions has no test for a module-level attribute or an empty Target (re-review Minor, Task 5) | - | - | done | module-level and no-Target cases run against a dynamic assembly (ModuleGuardTests) |
| 7 | GlobalSuppressions unwraps a Target of the form X: and not Roslyn's ~M: form; inferred, not run (re-review Minor, Task 5) | - | - | done | a leading ~ is stripped before the kind prefix; it was a real escape, shown red first |
| 8 | The narrowed compiler-own exemption reports a generator's top-level types in a named namespace as G5 (re-review Minor, Task 5) | - | - | deferred | cost accepted in amendment A5 |
| 9 | The function-pointer fixture covers a parameter type and not the return type (re-review Minor, Task 5) | - | - | done | FunctionPointerReturnPosition fixture |
| 10 | The plan's Task check runs Darkraise.Tests.dll directly instead of spec 3.12's tools/test.sh --project core (parked, Task 1) | - | - | deferred | ruling: stands; tools/test.sh runs only .exe suites and the dev host is Linux |
| 11 | The guard scanner does not read attributes on a return parameter or on generic parameters; C8 lists parameters only (discovered, Task 3) | - | - | done | already read and tested since the final-review commit (ReturnAttributePosition, GenericParameterAttributePosition) |
| 12 | CrawlClientTests.RobotsLoad_AllCancelledBodyWaitersLeaveBoundedProducerAndPermitRetry failed once on the merged head (run 46207048988, 4.33 s against its 4 s wall-clock safety token) and passed at the next head with no code change; tag it Timing or widen the budget | - | - | done | the guard is a hang guard, not a speed assertion: widened from 4 s to 30 s instead of excluding the test as Timing |
| 13 | IlTypeReferences.cs was not csharpier-clean on master: two lines ran over 130 columns (discovered, Task 1) | - | - | done | rewrapped in the task's own commit |
