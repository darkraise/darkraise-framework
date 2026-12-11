# Imaging parallel tracks — requirements

**Source:** owner request 2026-11-30 in the register sweep 4 session
**Covers:** docs/dforge/specs/2026-11-30-imaging-parallel-tracks-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | add the rule for framework imaging implementation and related plans: always use one worktree darkraise-framework-imaging as worktree | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A1-A3, A7, A10 | done | 10be1c6: CLAUDE.md imaging paragraph (owner ruling 2026-12-11 "Merge docs, drop rule": not merged into master; the merge kept master's CLAUDE.md and its programme spec prose and took only the §8 Waits for and Wave columns and their paragraph) |
| 2 | Revise the remaining plans to make them can run parallel, dforge will run them in parallel via sub-session and sub-agent | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A4-A6, A11-A13 | done | bd0d2dd: programme spec parallel tracks and dependency map (owner ruling 2026-12-11: only the dependency map merged; master's parallel-tracks prose kept) |
| 3 | Home + temp worktrees (owner, 2026-11-30: darkraise-framework-imaging is the only persistent imaging worktree and runs the orchestrating session; each parallel epic runs as a sub-session or sub-agent in a temporary isolated worktree on its own feat/<slug> branch, created by the harness and removed after the merge) | docs/dforge/plans/2026-11-30-imaging-parallel-tracks.md | A2, A12 | done | 10be1c6: home and temporary epic worktrees (owner ruling 2026-12-11 "Merge docs, drop rule": not merged into master; the merge kept master's CLAUDE.md and its programme spec prose and took only the §8 Waits for and Wave columns and their paragraph) |
| 4 | Programme spec §10 bullet 'CI-only builds lengthen each TDD cycle' is stale now that builds and tests run locally under the memory cap | - | - | deferred | preflight ruling preflight-5: outside the spec's deliverable list |
| 5 | A8: apply .dforge/sdd/2026-11-30-imaging-parallel-tracks/deferred-memory.md to the owner's memory directory (new imaging-work-single-worktree.md, MEMORY.md line, media-plan-fast-track.md point 3) | - | - | done | applied 2026-11-30 after the run: imaging-work-single-worktree.md, MEMORY.md line, media-plan-fast-track.md point 3 |
| 6 | Gate 5 (Push run green): push this branch as a feat/** branch for its CI run and rerun tools/ci-wait.sh --event push before merging | - | - | done | pushed as feat/imaging-parallel-tracks; push run 46435176398 at 13903ef green |
