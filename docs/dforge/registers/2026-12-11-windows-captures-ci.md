# Windows captures in CI — requirements

**Source:** docs/dforge/specs/2026-12-06-framework-improvement-design.md R62 (roadmap docs/dforge/roadmaps/framework-improvement.md, M1 #8)
**Covers:** docs/dforge/specs/2026-12-11-windows-captures-ci-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R62: A ci.yml dispatch input captures named demo pages on a Windows runner in dark and light and uploads the PNGs, so a visual change made on the Linux host is looked at before it is reported done. | docs/dforge/plans/2026-12-11-windows-captures-ci.md | A1-A17 | done | A14 run 48712896611 (pages ok; 1400x900 unmet on windows-latest, 1008x712; --size 800x600 honoured, run 48714355548; larger sizes in row 2), A16 run 48713364978: PNGs checked; merged with gate 5 red on baseline tests (owner ruling 2026-12-11) |
| 2 | Captures larger than the windows-latest desktop (1008x712 client area): A14's 1400x900 clause, unmet because the hosted runner's desktop limits the window | 267acb693, 2b3c02621 | - | done | a hidden window keeps its requested size (work-area clamp, CreateWindowEx cap and KeepInsideWorkArea lifted); run 48738210195 still 1008x712 after the first fix, run 48739356229 at 2b3c02621 gave four 1384x892 PNGs (the client area of 1400x900), opened and checked 2026-12-11 |
| 3 | Baseline-red tests on master: SimpleFormatsQaAcceptanceTests.a29, PngApngQaAcceptanceTests.a27 (two), MalformedCorpusTests.MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard, TestingPlatformToolingAcceptance.a10, Git Ep04 A12 (and a1/a7/a14 through A12), red in push runs 48555685541 and 48716320869 and corpus run 48722523908; tool tests core_suite_migration A3/A4/A7/A9, test_data_postgres_sweep, test_jpeg_codec, test_data_base_exit, test_simple_generate red on the dev host | docs/dforge/registers/2026-12-11-master-baseline-green.md | - | done | owner ruling 2026-12-11: moved to its own epic, one row per failure |
| 4 | Light-mode rows in test_workflows fixtures left from the reverted per-mode check | - | - | deferred | parked Task 4: harmless, real manifests carry both modes |
| 5 | ci-capture.sh exits 0 only when every listed PNG was downloaded, stricter than spec §3.4 step 6 | - | - | deferred | parked Task 4: matches spec §1 and the silent-failures fix the re-review accepted |
| 6 | Capture manifest index column is zero-padded (017); the page check compares numbers | - | - | done | discovered Task 1, fixed in bcddf918e |
