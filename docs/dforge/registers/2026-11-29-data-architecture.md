# Data module architecture — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 4, and the owner's answers of 2026-11-29
**Covers:** docs/dforge/specs/2026-11-29-data-architecture-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R1: all runtime code in src/Darkraise/Data under Darkraise.Data.*; core keeps zero PackageReferences and no native import; an app that selects one provider does not carry the others | docs/dforge/plans/2026-11-29-data-architecture.md | A5, A6, A8, A9 | planned | the publish half closes at epic 7 |
| 2 | R2: no runtime code generation and no reflection the AOT analyzers cannot prove; reflection at startup only; every UnconditionalSuppressMessage listed with its justification | docs/dforge/plans/2026-11-29-data-architecture.md | A1, A2, A3, A4, A11 | planned | - |
| 3 | R9: an architecture spec records namespaces and layering, the driver contract, the type-mapping model, typed accessors and what the trimmer keeps, the query pipeline and its SQL cache, the error model, pooling, synchronous operations, and what is ported from where | docs/dforge/plans/2026-11-29-data-architecture.md | A10 | planned | - |
| 4 | Owner: spec plus guard tests - an empty src/Darkraise/Data with its README and the tests that enforce R1 and R2 from day one | docs/dforge/plans/2026-11-29-data-architecture.md | A1 to A11 | planned | - |
