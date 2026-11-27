# Many-cards render cost

**Source:** darkunel register docs/dforge/registers/2026-11-19-win32ui-client-auto.md row 5, and the spec review's critic findings, 2026-11-20
**Covers:** docs/dforge/specs/2026-11-20-many-cards-render-cost-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | A toast moved by Position out of a hovered deck never auto-dismisses (adjacent existing bug, Controls/Toast.cs; found by the spec critic) | - | - | deferred | out of scope for the render-cost spec; owner to schedule |
| 2 | A4: paint culling — a scrolled ScrollViewer of 50 cards records no more draw calls than the three visible cards | - | - | deferred | owner dropped part B (Tasks 4-5) on 2026-11-27: paint is 0.40% of the launch lag |
| 3 | A5: paint culling still paints partly visible, overscan, effect/transform, opted-out and switch-off cases | - | - | deferred | owner dropped part B (Tasks 4-5) on 2026-11-27: paint is 0.40% of the launch lag |
| 4 | The many-cards launch lag stays layout-bound (~55-60 s on 2026-11-27; window relayouts 97.5%): re-spec a layout fix, first counting whole-window relayouts during the fixture and running base d6266b75e in the same session to isolate Tasks 2-3 | - | - | done | root cause: theme propagation ran ~634 synchronous window relayouts; fixed in cb127d188, lag median 1.5 s dark and light (2026-11-27) |
| 5 | measure-lag.sh: the empty-PID check runs only after the 120 s wait, and a client that exited on its own makes taskkill fail and abort the series with no median (final re-review Minors) | - | - | done | PID check moved before the wait; an already-exited client is parsed, only a live one aborts (2026-11-27) |
| 6 | many-cards-render-cost.acceptance.cs: A2 post-hover leave is bounded only from above, its settle comment misdescribes the dwell clock, and the A6/A7 label tests duplicate LabelRelayoutTests (final re-review Minors) | - | - | done | A2 comment corrected, lower bound added; LabelRelayoutTests trimmed to mono toggle and never measured (2026-11-27) |
| 7 | Flaky tests seen on 2026-11-27: Win32UI OrganicIslandPackerTests.LargeHintedPackingStaysWithinBudget (timing), editor EditorTestUiThreadAcceptanceTests a4_PostOrRun_ThroughADirectRun (thread race), core GitRunnerTests.A_failed_start_returns_only_after_its_process_exits (temp dir locked) | - | - | deferred | owner 2026-11-27: unrelated to this spec; debug each with systematic-debugging if it recurs |
| 8 | One whole-window relayout of the worst-case fixture tree (~1,460 controls) costs 45-140 ms, about 30 us per control; window resizes still pay it (found 2026-11-27 while fixing row 4) | - | - | open | - |
