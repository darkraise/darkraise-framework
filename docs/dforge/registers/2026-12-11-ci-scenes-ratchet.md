# CI for scenes and ratchet — requirements

**Source:** docs/dforge/specs/2026-12-06-framework-improvement-design.md R7 (roadmap docs/dforge/roadmaps/framework-improvement.md, M1 #6)
**Covers:** docs/dforge/specs/2026-12-11-ci-scenes-ratchet-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R7: The fixed scenes and the ratchet run in CI and report the counters in the job summary. | docs/dforge/plans/2026-12-11-ci-scenes-ratchet.md | A1-A14 | done | merged into local master 2026-12-11 (5bc2c8263); A12 and A13 observed at e07d37d4e in the M1 close (owner accepted 2026-12-12): push run 48917145471 Scenes summary (counters table, budget block, report-only line) and Summary (core: native references, matches the baseline), scenes dispatch 48932597821 Scenes summary (budget: within) |
| 2 | Task 4 (A12, A13): push the branch as feat/ci-scenes-ratchet, wait with tools/ci-wait.sh --event push, then run tools/ci-dispatch.sh --expect-step "Fixed scenes" --expect-step "Scene budgets" scenes=true | - | - | deferred | the auto run never pushes or dispatches; the owner does |
| 3 | Gate 6 (full corpus, .github/workflows/ changed): tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true on feat/ci-scenes-ratchet | - | - | deferred | the auto run never dispatches; the owner does |
