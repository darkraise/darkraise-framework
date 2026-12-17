# M1 foundations — epics

**Frozen 2026-12-16:** the programme is tracked in docs/dforge/plans/2026-12-16-portable-media-stack.md (dforge 6); this file is history and is not updated.

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Architecture: module layout, pixel buffer, codec registry | docs/dforge/specs/2026-11-24-codec-architecture-design.md | R1, R13 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 2 | CI on ghr for feature branches | docs/dforge/specs/2026-11-25-ci-on-ghr-design.md | R8 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 3 | Conformance corpora and reference outputs | docs/dforge/specs/2026-11-27-conformance-corpora-design.md | R9 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 4 | Portable benchmark harness | docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md | R10 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 5 | Fuzz harness | docs/dforge/specs/2026-11-27-fuzz-harness-design.md | R11 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 6 | Shared codec primitives | docs/dforge/specs/2026-11-28-shared-codec-primitives-design.md | R12 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 7 | Gates declared | docs/dforge/specs/2026-11-29-gates-declared-design.md | R14 | done | audit 2026-11-30 at 525111f, re-check 2026-12-01: MET; owner sign-off 2026-12-01 at 078944a97 |
| 8 | NativeAOT platform matrix | docs/dforge/specs/2026-11-29-aot-matrix-design.md | R58 | done | audit 2026-11-30 at 525111f: MET by the owner's 2026-11-30 billing ruling (only linux-x64 ran; win-x64, linux-arm64, osx-arm64 wait for the hosted check, ci-on-ghr #12, whose failure reopens this row); owner sign-off 2026-12-01 at 078944a97 |
| 9 | Gates 7 and 8 at the M1 close: pre-gate gaps in code written before the gates (declared 0ab599255, 2026-11-29) | - | gate 7, gate 8 | deferred | owner ruling A 2026-11-30: gates 7-8 judged at this close on programme code changed since 0ab599255; earlier gaps moved to M2 (PNG, BMP, WebP, GIF), M8 (HEIC) and M13 (WIC, format readers, documentation) rows |
