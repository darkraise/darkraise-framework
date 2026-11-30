# Conformance corpora — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R9)
**Covers:** docs/dforge/specs/2026-11-27-conformance-corpora-design.md, docs/dforge/specs/2026-11-29-register-sweep-2-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R9 Conformance corpora and reference outputs (from the native references) live in Git LFS under tests/assets, with a tolerance table per format. | docs/dforge/plans/2026-11-27-conformance-corpora.md | A1-A20 | done | - |
| 2 | PngSuite tbbn0g04: sample differs at (0, 0) channel 0: 0 vs 65535; max delta 65535, mean delta 22271.66015625 (a tRNS-keyed gray pixel of 8 bits or fewer decodes as gray 0, alpha 0; libpng keeps its gray value under alpha 0) | - | - | done | fixed by feat/gates-declared Task 2: keyed gray keeps its value under alpha 0 |
| 3 | Corpus triage: DstAnimScmlAcceptance fails on the pool (run 45942001365): a16_no_scml_path_starts_a_process: modder source not found at <workspace>/../darkraise-modder/src/DarkraiseModder; set DARKRAISE_MODDER_ROOT | - | - | done | skips without the modder checkout, feat/gates-declared Task 3 |
| 4 | Pool timing flakes seen on this branch's commits that do not touch those tests (runs 45936414028, 45938057839, 45940091114, 45943353349; each cleared by a re-run): RestClientBodyTimeoutTests.StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt and ResponseHeaders_StallObservesDeadline, AskpassServerTests.A_failing_pipe_creation_is_retried_rather_than_ending_the_server, GitWriteSuppressionTests.A_queued_write_under_suppression_ends_in_one_full_refresh, TileJobsTests.PreCancelledToken_ThrowsOceWithoutHanging | - | - | done | Category=Timing, feat/gates-declared Task 3 |
| 5 | Untested ci-tool-check.sh branches: usage exit, still missing after install, continue past a missing tool | - | - | deferred | parked: Task 1 code; the three tested paths cover the contract the pool depends on |
| 6 | Untested PamFile cases: trailing bytes, wrong magic, zero WIDTH | - | - | deferred | parked: the Contracts leave trailing-byte behaviour unspecified, so no test pins it |
| 7 | Native_is_a_tolerance_basis duplicates other coverage | - | - | deferred | parked: a redundant test is not a defect and pins A2's basis by name |
| 8 | Harden the A10, A12 and A17 tests to the spec's full statement: manifest library field, input-validation step run, multi-line imports | docs/dforge/plans/2026-11-29-register-sweep-2.md | A8-A10 | done | U4 (c6f69673a): A10 manifest field set with library none; A12 the ci.yml references validation step runs under bash -e for seven values; A17 the native reference scan reads whole files, so multi-line imports are caught |
