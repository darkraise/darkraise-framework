# Verification speed — requirements

**Source:** owner, 2026-12-13 speed programme (register /root/repositories/darkraise-ai-plugins/docs/dforge/registers/2026-12-13-speed-programme.md row 1; roadmap docs/dforge/roadmaps/framework-improvement.md, M2 #8)
**Covers:** docs/dforge/specs/2026-12-13-verification-speed-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Design 1: the push run proves the integration check; Core suite and Tool tests gates carry CI: ci.yml | docs/dforge/plans/2026-12-13-verification-speed.md | A2 | done | - |
| 2 | Design 2: the Linux push work runs as parallel jobs under 900 s, none over 12 minutes; ci.yml runs on auto/** | docs/dforge/plans/2026-12-13-verification-speed.md | A6, A7 | done | A7 met: runs 49133471865 (auto/**, attempt 3), 49136908662 (attempts 2, 3): 605 s, 667 s, 645 s, longest job 666 s (docs/dforge/records/2026-12-13-verification-speed-demos.md) |
| 3 | Design 3: the Python tool tests run their files in parallel processes, local budget 120 s | docs/dforge/plans/2026-12-13-verification-speed.md | A8 | done | - |
| 4 | Design 4: every gate has Tier and Budget, Paths where Applies limits it; 4, 6, 10 sweep; 7, 8, 9 Evidence: review | docs/dforge/plans/2026-12-13-verification-speed.md | A1, A3 | done | - |
| 5 | Design 5: nightly.yml runs the corpus, the four NativeAOT legs and one 61-minute fuzz job per target | docs/dforge/plans/2026-12-13-verification-speed.md | A5 | done | - |
| 6 | Design 6: gate 14 Last sweep green (tools/gates/sweep_green.py) | docs/dforge/plans/2026-12-13-verification-speed.md | A4 | done | - |
| 7 | Design 7: linked worktrees share the compiler server; no per-run build-server shutdown | docs/dforge/plans/2026-12-13-verification-speed.md | A11 | done | - |
| 8 | Design 8: acceptance-named C# files move to Darkraise.Acceptance.Tests | docs/dforge/plans/2026-12-13-verification-speed.md | A14 | done | - |
| 9 | Design 9: a full core run fetches commit-gate LFS assets; VerificationAssets.Path refuses pointer files | docs/dforge/plans/2026-12-13-verification-speed.md | A9, A10 | done | - |
| 10 | Design 10: no pipelines inside tests, enforced by a guard test | docs/dforge/plans/2026-12-13-verification-speed.md | A13 | done | - |
| 11 | Dispatch nightly.yml on master right after the merge (gh workflow run nightly.yml --ref master) and record its URL and conclusion | docs/dforge/plans/2026-12-13-verification-speed.md | A4, A5 | verify | master pushed at 205ba2ff2; nightly dispatched 2026-12-14 01:57 UTC: run 49195118359 (https://github.com/darkraise/darkraise-framework/actions/runs/49195118359), queued at 02:00 UTC, concluded failure: job corpus / portable / corpus, step Conformance tests (every gate), one test of 38,097 in Darkraise.Tests: ManualClockGuardTests.The_test_assembly_has_one_manual_time_provider found a second manual TimeProvider, Darkraise.Tests.Testing.Running.TimeoutTests+DeferredClock (added by 5572dfddb on 2026-12-13, not in the guard's stepping-clock list); the acceptance assembly passed; why the push run's shard 4 did not catch it is unknown; until a master nightly succeeds, gate 14 prints sweep: red and holds every merge |
| 12 | A12: In a linked worktree, five focused runs of one unit test class, each after a one-line src/ change, have a median build time at most 15 s, against 39-54 s before | - | - | deferred | owner 2026-12-14: parked, branch merges without it; measured median 35.6 s against 91.6 s before (61 % less); server sharing cannot skip compiling Darkraise and Darkraise.Tests (docs/dforge/records/2026-12-13-verification-speed-demos.md) |
| 13 | Corpus job's Conformance tests (every gate) now runs both assemblies over every gate; its fit in the 90-minute bound is unmeasured | - | - | open | - |
| 14 | tools/tool-tests serial-lane test has a 6 s wall-clock bound that could flake on a busy runner | - | - | open | - |
| 15 | The tool-tests serial-set guard recognises only the literal ["dotnet", "build", ...] list form | - | - | open | - |
| 16 | CLAUDE.md suite-size line does not count Darkraise.Acceptance.Tests | - | - | done | no guide states a suite's size any more, because every part had to correct it: the summary of each CI run holds the counts, Darkraise.Acceptance.Tests among them (owner 2026-12-25, docs/dforge/work/2026-12-25-2244-small-claude-md/plan.md, Decision 2) |
| 17 | Foreign flakes seen on this branch's CI: PoolDriverTests.Idle_rule_order(notice), DataPostgresDriverAcceptance.a30 (1 s bound), JobsReliabilityAcceptanceTests.a38 | - | - | deferred | outside this branch; left to the data and jobs programmes (Task 12 deferred minors) |
