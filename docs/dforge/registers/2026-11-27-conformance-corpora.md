# Conformance corpora — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R9)
**Covers:** docs/dforge/specs/2026-11-27-conformance-corpora-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R9 Conformance corpora and reference outputs (from the native references) live in Git LFS under tests/assets, with a tolerance table per format. | docs/dforge/plans/2026-11-27-conformance-corpora.md | A1-A20 | doing | - |
| 2 | PngSuite tbbn0g04: sample differs at (0, 0) channel 0: 0 vs 65535; max delta 65535, mean delta 22271.66015625 (a tRNS-keyed gray pixel of 8 bits or fewer decodes as gray 0, alpha 0; libpng keeps its gray value under alpha 0) | - | - | open | for M2's PNG and APNG epic (R17) |
| 3 | Corpus triage: DstAnimScmlAcceptance fails on the pool (run 45942001365): a16_no_scml_path_starts_a_process: modder source not found at <workspace>/../darkraise-modder/src/DarkraiseModder; set DARKRAISE_MODDER_ROOT | - | - | open | triage only (spec Decision 6) |
