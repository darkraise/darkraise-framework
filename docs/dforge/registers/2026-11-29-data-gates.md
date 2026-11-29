# Data gates declared — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 8, R12 (and R4, R5, R6, R7); owner's answers of 2026-11-29 in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-29-data-gates-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R12: The gates every data epic passes before merge are declared: R1, R2, R4 with its fuzz target, R5, R6, R7 and the R3 run | - | - | open | - |
| 2 | Owner, 2026-11-29: Generalise + add (gates 7 and 8 are reworded to cover both modules, DatabaseException and Data paths, and new gates cover only what is data-specific) | - | - | open | - |
| 3 | Owner, 2026-11-29: Origin header, 3 lines (data ports use the existing Origin / Version / Licence lines without the attestation lines; the one scanner accepts that form under src/Darkraise/Data; architecture spec 3.13 is amended) | - | - | open | - |
| 4 | Owner, 2026-11-29: Yes, gate publish (publish.yml passes database: true, so a master or tag publish runs the Category=Database tests and the data-aot steps with the matching-counts check before packing) | - | - | open | - |
| 5 | Owner, 2026-11-29: Judgment now, tests later (R4 and R5 are reviewer verdicts with named evidence now; each driver epic adds its own machine checks) | - | - | open | - |
| 6 | Machine checks of R4 and R5 for the first driver: every driver namespace has a registered fuzz target, TLS validation is on by default, no log call carries a credential or parameter value without the opt-in | - | - | deferred | epic 10 (PostgreSQL driver) adds them with its parsers; decision 4 of this epic |
