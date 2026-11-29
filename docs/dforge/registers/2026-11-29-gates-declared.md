# Gates declared — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R14)
**Covers:** docs/dforge/specs/2026-11-29-gates-declared-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R14 docs/dforge/gates.md declares the gates every epic passes before merge (R1, R2, R3 per target, R5, R7). | docs/dforge/plans/2026-11-29-gates-declared.md | A1, A18, A19 | verify | docs/dforge/gates.md declares gates 1-8; running-gates at c0be61f7f: 1-6 green, 7 judged, 8 skipped |
| 2 | 1 clean hour (owner, 2026-11-29: each fuzz target has replay tests passing on push and at least 3600 CPU-seconds with zero findings at its current code hash; 24 hours wait for M13) | docs/dforge/plans/2026-11-29-gates-declared.md | A6-A10, A19 | verify | four campaigns of 3660 s, 0 findings; fuzz floor: met (4 targets) |
| 3 | No pending marks (owner, 2026-11-29: a format the change touches carries no pending mark, and the corpus=true dispatch is green) | docs/dforge/plans/2026-11-29-gates-declared.md | A2-A5, A11-A13, A17, A20 | verify | gate 3 none (png); corpus dispatch 46223492721 green, a16 skipped |
| 4 | Per-folder build error (owner, 2026-11-29: CS1591 none for core, error for Imaging/Codecs, Imaging/Pixels, IO and each later epic's module folder) | docs/dforge/plans/2026-11-29-gates-declared.md | A14 | verify | probe build: one CS1591, at src/Darkraise/IO |
| 5 | Add an R6 gate (owner, 2026-11-29: push-time scan of every origin header and its THIRD-PARTY-NOTICES.md entry) | docs/dforge/plans/2026-11-29-gates-declared.md | A15 | verify | PortedFileHeaderTests scans every origin header (13) |
| 6 | At patch releases (owner, 2026-11-29: publish.yml package validation for v2.<n>.<p>, p > 0, against v2.<n>.0) | docs/dforge/plans/2026-11-29-gates-declared.md | A16 | verify | test_patch_tags_validate_the_package_api; first real run on v2.0.1 (row 7) |
| 7 | Package validation first runs on the v2.0.1 tag; no publish run is possible while hosted runners are refused (A16) | - | - | deferred | publish.yml Pack step: restore fetches the 2.<n>.0 baseline, pack validates; first run on v2.0.1 |
| 8 | Fix it in this epic (owner, 2026-11-29: PNG tbbn0g04 tRNS gray decode fixed, mark removed, conformance-corpora row 2 closed) | docs/dforge/plans/2026-11-29-gates-declared.md | A20 | verify | tbbn0g04 conformance row passes; pending mark removed |
| 9 | Programme paths only (owner, 2026-11-29: fuzz-floor and push-run gates apply on programme paths only) | docs/dforge/plans/2026-11-29-gates-declared.md | A1 | verify | gates 4 and 5 Applies list the programme paths |
| 10 | Mark them Timing (owner, 2026-11-29: the eight tracked pool flakes carry Category=Timing) | docs/dforge/plans/2026-11-29-gates-declared.md | A21 | verify | TimingTraitTests pins the eight flakes |
