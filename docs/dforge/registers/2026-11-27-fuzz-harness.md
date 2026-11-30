# Fuzz harness — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R11)
**Covers:** docs/dforge/specs/2026-11-27-fuzz-harness-design.md, docs/dforge/specs/2026-11-29-register-sweep-2-design.md, docs/dforge/specs/2026-11-30-register-sweep-3-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R11 A fuzz harness runs any decoder target on the ghr pool and keeps a corpus and crash repro per target. | docs/dforge/plans/2026-11-27-fuzz-harness.md | A1-A20 | done | - |
| 2 | Wall-clock tests flake on the ghr pool since the peak-input tests landed (AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server, RestClientBodyTimeoutTests streaming and header-stall cases); cause unmeasured | - | - | done | Category=Timing, feat/gates-declared Task 3 |
| 3 | run.py's coverage-growth condition withholds the ledger line from a valid campaign whose corpus already reaches every feature, so R3 can under-count | docs/dforge/plans/2026-11-29-register-sweep-2.md | A3-A5, A26 | done | U2 (70f0bb881): the ledger line is written for every clean ended campaign with a finding, and for a finding-free one with Done, execs and featuresFinal above zero; flat features print a no new coverage warning |
| 4 | Acceptance test a7_mode_1_reaches_the_bgra_unpack_and_mode_2_the_region_decode checks only the sink's chosen format for BGRA | docs/dforge/plans/2026-11-29-register-sweep-2.md | A6 | done | U3 (f53bb35b5): A7 asserts Pass, BeginSeen and four rows for selectors 1 and 4 |
| 5 | Acceptance test a9_a_committed_input_that_does_not_pass_fails_its_row writes into the checked-in test asset tree | docs/dforge/plans/2026-11-29-register-sweep-2.md | A7 | done | U3 (f53bb35b5): A9 runs in a temporary store through internal CommittedInputs(storeRoot, targets) and Replay(storeRoot, input) |
| 6 | Neither pool host has libclang-rt-<N>-dev and jobs cannot sudo; installing it once per host would retire the fuzz job's rootless libFuzzer runtime fallback | - | - | n/a | owner ruling 2026-11-29: won't do; the rootless libFuzzer runtime fallback works on both pool hosts, so no host install is needed |
| 7 | The fuzz job's Spike step still ran tools/fuzz/spike.sh against the new darkraise-fuzz Main | - | - | done | Task 5 minor; resolved in Task 10 (job rewritten, spike.sh deleted) |
| 8 | PsdChannelData inflated zlib channel data without refusing FDICT, so a preset-dictionary header threw ZLibException | - | - | done | Task 12 minor; fixed in 93b3a436 (fix(psd): refuse a preset zlib dictionary) |
| 9 | Preflight-26: whether to commit the finding campaign's ledger line and corpus written by run.py take --repros | - | - | done | Task 12 parked, ruled: commit both ledger lines and the clean campaign's corpus (spec §3.5; R3 excludes lines with findings) |
| 10 | run.py take and fuzz_floor.unique_runs key on runId alone, so a re-run attempt of a taken clean campaign that finds a crash is refused by take and gate 4 passes over it (Fable, register sweep 2 spec review) | docs/dforge/plans/2026-11-30-register-sweep-3.md | A1-A5,A14 | planned | out of register sweep 2; the bench ledger's run-id-plus-attempt fix (C22) is the model |
| 11 | A harness error inside classify (run.py:367, :371) is raised before the first write_report, so a campaign with an artifact in findings/ can end with no report (Fable, register sweep 2 spec review) | docs/dforge/plans/2026-11-30-register-sweep-3.md | A6-A8 | planned | out of register sweep 2; the job fails with exit 2, so it is visible |
