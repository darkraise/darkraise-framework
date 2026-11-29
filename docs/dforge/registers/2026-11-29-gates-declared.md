# Gates declared — requirements

**Source:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md (R14)
**Covers:** docs/dforge/specs/2026-11-29-gates-declared-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R14 docs/dforge/gates.md declares the gates every epic passes before merge (R1, R2, R3 per target, R5, R7). | - | - | open | - |
| 2 | 1 clean hour (owner, 2026-11-29: each fuzz target has replay tests passing on push and at least 3600 CPU-seconds with zero findings at its current code hash; 24 hours wait for M13) | - | - | open | - |
| 3 | No pending marks (owner, 2026-11-29: a format the change touches carries no pending mark, and the corpus=true dispatch is green) | - | - | open | - |
| 4 | Per-folder build error (owner, 2026-11-29: CS1591 none for core, error for Imaging/Codecs, Imaging/Pixels, IO and each later epic's module folder) | - | - | open | - |
| 5 | Add an R6 gate (owner, 2026-11-29: push-time scan of every origin header and its THIRD-PARTY-NOTICES.md entry) | - | - | open | - |
| 6 | At patch releases (owner, 2026-11-29: publish.yml package validation for v2.<n>.<p>, p > 0, against v2.<n>.0) | - | - | open | - |
| 7 | Package validation first runs on the v2.0.1 tag; no publish run is possible while hosted runners are refused (A16) | - | - | deferred | Fable spec review 1: verify the restore-time baseline fetch on the first patch tag |
| 8 | Fix it in this epic (owner, 2026-11-29: PNG tbbn0g04 tRNS gray decode fixed, mark removed, conformance-corpora row 2 closed) | - | - | open | - |
| 9 | Programme paths only (owner, 2026-11-29: fuzz-floor and push-run gates apply on programme paths only) | - | - | open | - |
| 10 | Mark them Timing (owner, 2026-11-29: the eight tracked pool flakes carry Category=Timing) | - | - | open | - |
