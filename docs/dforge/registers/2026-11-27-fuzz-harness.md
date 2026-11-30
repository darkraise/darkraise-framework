# Fuzz harness — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R11)
**Covers:** docs/dforge/specs/2026-11-27-fuzz-harness-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R11 A fuzz harness runs any decoder target on the ghr pool and keeps a corpus and crash repro per target. | docs/dforge/plans/2026-11-27-fuzz-harness.md | A1-A20 | done | - |
| 2 | Wall-clock tests flake on the ghr pool since the peak-input tests landed (AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server, RestClientBodyTimeoutTests streaming and header-stall cases); cause unmeasured | - | - | done | Category=Timing, feat/gates-declared Task 3 |
| 3 | run.py's coverage-growth condition withholds the ledger line from a valid campaign whose corpus already reaches every feature, so R3 can under-count | - | - | open | Task 12 final re-review minor (deferred); ruled 2026-11-30: a later register sweep 2 epic in a media worktree |
| 4 | Acceptance test a7_mode_1_reaches_the_bgra_unpack_and_mode_2_the_region_decode checks only the sink's chosen format for BGRA | - | - | open | Task 12 final re-review minor (deferred); ruled 2026-11-30: a later register sweep 2 epic in a media worktree |
| 5 | Acceptance test a9_a_committed_input_that_does_not_pass_fails_its_row writes into the checked-in test asset tree | - | - | open | Task 12 final re-review minor (deferred); ruled 2026-11-30: a later register sweep 2 epic in a media worktree |
| 6 | Neither pool host has libclang-rt-<N>-dev and jobs cannot sudo; installing it once per host would retire the fuzz job's rootless libFuzzer runtime fallback | - | - | open | Task 1 discovered; an owner action on the pool hosts |
| 7 | The fuzz job's Spike step still ran tools/fuzz/spike.sh against the new darkraise-fuzz Main | - | - | done | Task 5 minor; resolved in Task 10 (job rewritten, spike.sh deleted) |
| 8 | PsdChannelData inflated zlib channel data without refusing FDICT, so a preset-dictionary header threw ZLibException | - | - | done | Task 12 minor; fixed in 93b3a436 (fix(psd): refuse a preset zlib dictionary) |
| 9 | Preflight-26: whether to commit the finding campaign's ledger line and corpus written by run.py take --repros | - | - | done | Task 12 parked, ruled: commit both ledger lines and the clean campaign's corpus (spec §3.5; R3 excludes lines with findings) |
