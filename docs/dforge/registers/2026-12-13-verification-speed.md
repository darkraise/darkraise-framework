# Verification speed — requirements

**Source:** owner, 2026-12-13 speed programme (register /root/repositories/darkraise-ai-plugins/docs/dforge/registers/2026-12-13-speed-programme.md row 1; roadmap docs/dforge/roadmaps/framework-improvement.md, M2 #8)
**Covers:** docs/dforge/specs/2026-12-13-verification-speed-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Design 1: the push run proves the integration check; Core suite and Tool tests gates carry CI: ci.yml | docs/dforge/plans/2026-12-13-verification-speed.md | A2 | doing | - |
| 2 | Design 2: the Linux push work runs as parallel jobs under 900 s, none over 12 minutes; ci.yml runs on auto/** | docs/dforge/plans/2026-12-13-verification-speed.md | A6, A7 | doing | A7 met: runs 49133471865 (auto/**, attempt 3), 49136908662 (attempts 2, 3): 605 s, 667 s, 645 s, longest job 666 s (docs/dforge/records/2026-12-13-verification-speed-demos.md) |
| 3 | Design 3: the Python tool tests run their files in parallel processes, local budget 120 s | docs/dforge/plans/2026-12-13-verification-speed.md | A8 | doing | - |
| 4 | Design 4: every gate has Tier and Budget, Paths where Applies limits it; 4, 6, 10 sweep; 7, 8, 9 Evidence: review | docs/dforge/plans/2026-12-13-verification-speed.md | A1, A3 | doing | - |
| 5 | Design 5: nightly.yml runs the corpus, the four NativeAOT legs and one 61-minute fuzz job per target | docs/dforge/plans/2026-12-13-verification-speed.md | A5 | doing | - |
| 6 | Design 6: gate 14 Last sweep green (tools/gates/sweep_green.py) | docs/dforge/plans/2026-12-13-verification-speed.md | A4 | doing | - |
| 7 | Design 7: linked worktrees share the compiler server; no per-run build-server shutdown | docs/dforge/plans/2026-12-13-verification-speed.md | A11 | doing | - |
| 8 | Design 8: acceptance-named C# files move to Darkraise.Acceptance.Tests | docs/dforge/plans/2026-12-13-verification-speed.md | A14 | doing | - |
| 9 | Design 9: a full core run fetches commit-gate LFS assets; VerificationAssets.Path refuses pointer files | docs/dforge/plans/2026-12-13-verification-speed.md | A9, A10 | doing | - |
| 10 | Design 10: no pipelines inside tests, enforced by a guard test | docs/dforge/plans/2026-12-13-verification-speed.md | A13 | doing | - |
| 11 | Dispatch nightly.yml on master right after the merge (gh workflow run nightly.yml --ref master) and record its URL and conclusion | docs/dforge/plans/2026-12-13-verification-speed.md | A4, A5 | open | - |
| 12 | A12: In a linked worktree, five focused runs of one unit test class, each after a one-line src/ change, have a median build time at most 15 s, against 39-54 s before | - | - | deferred | owner 2026-12-14: parked, branch merges without it; measured median 35.6 s against 91.6 s before (61 % less); server sharing cannot skip compiling Darkraise and Darkraise.Tests (docs/dforge/records/2026-12-13-verification-speed-demos.md) |
