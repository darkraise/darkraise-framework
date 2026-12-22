# Data gates declared — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 8, R12 (and R4, R5, R6, R7); owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-data-gates-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R12: The gates every data epic passes before merge are declared: R1, R2, R4 with its fuzz target, R5, R6, R7 and the R3 run | docs/dforge/plans/2026-11-29-data-gates.md | A1, A2, A3, A11 | done | - |
| 2 | Owner, 2026-11-29: Generalise + add (gates 7 and 8 are reworded to cover both modules, DatabaseException and Data paths, and new gates cover only what is data-specific) | docs/dforge/plans/2026-11-29-data-gates.md | A4 | done | one new gate, 9: R4 fits gate 7 whole (spec decision 4, confirmed at the spec review) |
| 3 | Owner, 2026-11-29: Origin header, 3 lines (data ports use the existing Origin / Version / Licence lines without the attestation lines; the one scanner accepts that form under src/Darkraise/Data; architecture spec 3.13 is amended) | docs/dforge/plans/2026-11-29-data-gates.md | A6, A7, A10 | done | - |
| 4 | Owner, 2026-11-29: Yes, gate publish (publish.yml passes database: true, so a master or tag publish runs the Category=Database tests and the data-aot steps with the matching-counts check before packing) | docs/dforge/plans/2026-11-29-data-gates.md | A8 | done | - |
| 5 | Owner, 2026-11-29: Judgment now, tests later (R4 and R5 are reviewer verdicts with named evidence now; each driver epic adds its own machine checks) | docs/dforge/plans/2026-11-29-data-gates.md | A4, A5, A12 | done | - |
| 6 | Machine checks of R4 and R5 for the first driver: every driver namespace has a registered fuzz target, TLS validation is on by default, no log call carries a credential or parameter value without the opt-in | - | - | deferred | epic 10 (PostgreSQL driver) adds them with its parsers; decision 7 of this epic |
| 7 | The header form for a file adapted from a 3.13 origin outside src/Darkraise/Data/ (tests, fuzz targets, tools) | - | - | deferred | Fable, spec: asked of the owner by the first epic that ports one |
| 8 | A9: the first Publish packages run after this epic reaches origin's master shows, on the Linux leg, the Data tests, Data tests (NativeAOT) and Data runs agree steps green | - | - | deferred | Fable, spec: only the owner pushes master and the macOS leg is refused for billing; closed on the owner's check |
| 9 | Every value from LINQ and the raw SQL API is a parameter, and only dialect-quoted identifiers are spliced into SQL: machine checks | - | - | deferred | Fable, spec: tests in epics 13 (basic LINQ) and 14 (raw SQL) |
| 10 | gates.md line 44 (gate 4's Applies, unchanged by this epic) is 123 characters, over the manifest's 120-character line form | - | - | deferred | Ruling at finish: cosmetic, gate 4's text belongs to the media programme; fixed by the next change to gate 4 |
