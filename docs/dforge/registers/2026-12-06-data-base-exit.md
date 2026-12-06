# Data base exit: sample app and EF Core porting guide — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 15, R28 and stage D2's exit; programme register row 15 note (porting-guide rows of the LINQ queries and raw SQL epics); register 2026-12-02-data-entity-model row 13; register 2026-12-02-data-context-saving row 9; register 2026-11-29-data-benchmark-rows row 9
**Covers:** docs/dforge/specs/2026-12-06-data-base-exit-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R28: A sample console app published with NativeAOT on win-x64 and linux-x64 runs create, read, update, delete and query scenarios against PostgreSQL in CI | docs/dforge/plans/2026-12-06-data-base-exit.md | A1, A2, A3, A4, A5, A10, A15, A16, A17, A21 | doing | - |
| 2 | R28: An EF Core porting guide lists each EF Core API as supported, different or unsupported | docs/dforge/plans/2026-12-06-data-base-exit.md | A6, A7, A8, A9, A10, A11, A12, A19 | doing | A12 (2026-12-06, dev host): dotnet run --project tools/data/efcore-inventory -- --check tools/data/efcore-inventory.txt exited 0 with no output (the committed inventory equals EF Core 10.0.15 and Npgsql provider 10.0.4) |
| 3 | R28: R8's PostgreSQL rows are recorded | docs/dforge/plans/2026-12-06-data-base-exit.md | A18 | doing | - |
| 4 | Programme row 15 note: porting-guide rows from the LINQ queries epic (spec 2026-12-03 §3.12) and the raw SQL and schema epic (spec 2026-12-05 §3.13 and its rulings) | docs/dforge/plans/2026-12-06-data-base-exit.md | A14 | doing | - |
| 5 | Entity model row 13: Porting guide items: composite keys and indexes by anonymous-type lambda raise IL2026 (use the names form); [StringLength], [ForeignKey] and [InverseProperty] are not read; get-only auto-properties need private set | docs/dforge/plans/2026-12-06-data-base-exit.md | A14 | doing | - |
| 6 | Context saving row 9: OnConfiguring is not in the base; epic 15's porting guide shows the change | docs/dforge/plans/2026-12-06-data-base-exit.md | A13, A14 | doing | - |
| 7 | Benchmark rows row 9: The Darkraise side of data.postgres.driver.* and data.postgres.orm.* recorded at epic 15 (R28) | docs/dforge/plans/2026-12-06-data-base-exit.md | A18 | doing | - |
| 8 | Programme spec 4.4 (architecture decision 3): the porting guide names constructor and record projections as the zero-warning form | docs/dforge/plans/2026-12-06-data-base-exit.md | A13 | doing | - |
| 9 | Foreign (Windows only): Imaging GifCodecQaAcceptanceTests.a24 fails in the windows=true dispatch | - | - | open | core suite on windows-latest in dispatches 47620811421 and 47624184930; outside the data module (spec A20) |
| 10 | Foreign (dev host, full core run): TestingPlatformToolingAcceptance a7, a10 and a14 fail under full-suite load and pass alone | - | - | open | the native and coverage runs of darkraise-core-tests that these tests start fail RestClientBodyTimeoutTests' 3 s bound while the xUnit suite loads the host; seen in this epic's Task 9 run and the final review's runs at f3cf4c075 and 997280414; the testing framework, outside the data module (spec A20) |
