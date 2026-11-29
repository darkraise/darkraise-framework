# NativeAOT data test app — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 7, R3; owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-data-aot-test-app-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R3: a NativeAOT-published test app runs the provider behaviour suite (R11) against each supported provider and passes in CI on linux-x64 | - | A1, A2, A3, A4, A5, A6, A7, A8, A9, A11, A12, A13, A16, A17 | open | - |
| 2 | Owner, 2026-11-29: Steps in that job (publish before the servers start, run after the data tests against the same servers, a data-aot row in the summary table) | - | A9, A11 | open | - |
| 3 | Owner, 2026-11-29: Dispatch job now (the win-x64 dispatch job publishes with NativeAOT with zero warnings and runs the app with no server announced) | - | A10, A14 | open | - |
| 4 | A15: a dispatched windows run publishes the app for win-x64 and its no-server run exits 0 with two skipped results | - | - | deferred | Q: none; GitHub refuses hosted runners for billing (dispatch 46209387834, 2026-11-29). Once restored: tools/ci-dispatch.sh or gh workflow run ci.yml --ref master -f windows=true, then read the data-aot row of the Windows summary |
| 5 | R3: the app runs the behaviour suite against each supported provider and passes in CI on win-x64 | - | - | deferred | needs database servers reachable from the Windows job (register 2026-11-29-data-ci-services row 4) and hosted runners; the Windows step then sets the two variables as the Linux step does |
| 6 | R10, Windows half: typed accessors, a runtime-built model, expression translation and materialization publish with zero warnings and run on Windows | - | - | deferred | closes with the first green win-x64 run of this app at or after epic 11 (entity model and typed accessors), or by running feat/data-aot-spike on Windows; programme register row 5 |
| 7 | Owner, 2026-11-29: With the first driver (R1: the app built with one provider is smaller than with four and its symbol map holds no type from an unselected driver's namespace) | - | - | deferred | epic 10 (PostgreSQL driver) adds the per-provider build switch and the size and symbol-map check; programme register row 10 carries the note |
| 8 | Critic, 2026-11-29: a behaviour test passes when the suite has already run once against the same server in the same job (the NativeAOT run always follows the xUnit run) | - | - | deferred | epic 10 designs its tests that way: a test leaves the server as it found it or names what it creates per run; epic 12's per-test isolation then replaces the rule; programme register row 10 carries the note |
| 9 | Architecture decision 3: the data test app carries one anonymous-type projection with IL2026 suppressed on its method, and constructor projections elsewhere | - | - | deferred | epic 13 (basic LINQ queries); the project guard keeps the suppression at method level |
| 10 | CI services spec 3.4: a way to run one behaviour test, as a filter the row source applies so that the xUnit host and the NativeAOT app share it | - | - | deferred | epic 10, with the first tests beyond the skeleton |
