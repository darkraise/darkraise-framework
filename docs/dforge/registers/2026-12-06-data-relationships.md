# Data relationships, Include and joins — requirements

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 16, R29; owner answers of 2026-12-06 (spec Decisions 2 to 5); architecture spec (docs/dforge/specs/2026-11-29-data-architecture-design.md) §12, its first "not yet shown" case
**Covers:** docs/dforge/specs/2026-12-06-data-relationships-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R29: Relationships: one-to-many, many-to-one and one-to-one with foreign keys | docs/dforge/plans/2026-12-06-data-relationships.md | A1-A4 (model, DDL) | doing | - |
| 2 | R29: navigation fix-up in a context | docs/dforge/plans/2026-12-06-data-relationships.md | A6, A7 | doing | - |
| 3 | R29: Include/ThenInclude | docs/dforge/plans/2026-12-06-data-relationships.md | A17, A18 | doing | - |
| 4 | R29: joins in LINQ | docs/dforge/plans/2026-12-06-data-relationships.md | A15, A16 | doing | - |
| 5 | Owner 2026-12-06: Many-to-many (skip navigations with an implicit join table) | docs/dforge/plans/2026-12-06-data-relationships.md | A13 | doing | - |
| 6 | Owner 2026-12-06: Explicit loading (Entry(order).Reference(o => o.Customer).LoadAsync() and Entry(c).Collection(c => c.Orders).LoadAsync()) | docs/dforge/plans/2026-12-06-data-relationships.md | A21 | doing | - |
| 7 | Owner 2026-12-06: Filtered Include (Include(c => c.Orders.Where(...).OrderBy(...).Take(n))) | docs/dforge/plans/2026-12-06-data-relationships.md | A19 | doing | - |
| 8 | Owner 2026-12-06: Split queries (AsSplitQuery(): one statement per collection Include) | docs/dforge/plans/2026-12-06-data-relationships.md | A20 | doing | - |
| 9 | Owner 2026-12-06: shadow foreign keys: Support them | docs/dforge/plans/2026-12-06-data-relationships.md | A2, A12 | doing | - |
| 10 | Owner 2026-12-06: Can we make the CTE way is default for postgres, and round trip is default for others? | docs/dforge/plans/2026-12-06-data-relationships.md | A5, A22, A23 | doing | - |
| 11 | Architecture spec §12, not yet shown: an entity type reachable only through a navigation property, which must also be named by Entity<T>() or a set | docs/dforge/plans/2026-12-06-data-relationships.md | A27, model failure of Task 4 | doing | - |
| 12 | Task 2 ruling: R5, R6 and R25 follow EF Core 10 as probed; spec sections 3.2 step 5, 3.4, 3.5 and A2, A10 read as the notes file states | docs/dforge/plans/2026-12-06-data-relationships.md | A2, A10, A1 DDL | doing | docs/dforge/notes/2026-12-06-data-relationships-efcore.md |
| 13 | Final review [ci] A18: tools/tests/test_data_base_exit_acceptance.py:420 checks a branch-relative ledger and fails on every branch since before this epic | - | - | deferred | pre-existing, ruled foreign throughout the run |
| 14 | Final review Minor: AddRange rescans the collections of entities already tracked in the range (quadratic in the range size) | - | - | deferred | Task 10 deferred minor; no consumer adds thousands yet |
| 15 | Final review Minor: no server row saves a multi-level graph inside a user transaction with UseChainedSaves(false) (the savepoint path) and fails at level 2 | - | - | deferred | Task 15 deferred minor |
| 16 | Final review and silent-failures Minors: a failing tracking walk (RunDeferred drops later deferred behaviours; an undo step that throws loses the first exception; Severed clears Fixer.Orphan in finally) and the untested walk deferral and 3-cycle message | - | - | deferred | failure-path robustness of the graph walk; no observed failure |
| 17 | Final review Minor: concurrent NativeAOT publishes of Darkraise.Data.AotTests race on obj (CS0006), worked around in Tasks 25-26 | - | - | deferred | tools-side; serialise the publishes or give each its own obj |
| 18 | Conventional foreign-key name whose property type does not match the key fails the model build, where EF Core declares a shadow CustomerId1 | - | - | deferred | documented in PORTING.md; found by the fix wave's convention rows |
| 19 | A2: a nullable CLR int? CustomerId under a non-nullable navigation makes a required relationship and a NOT NULL column (this clause only) | - | - | deferred | rejection upheld by the final re-review: EF Core 10.0.15 keeps it optional (Task 2 Ruling R6, row 12); the spec clause awaits the owner's amendment |
| 20 | A10: removing an order from the collection of an optional Cascade relationship deletes it (this clause only) | - | - | deferred | rejection upheld by the final re-review: EF Core 10.0.15 nulls the key and leaves it Modified (Task 2 Ruling R5, row 12); the spec clause awaits the owner's amendment |
| 21 | Re-review Minor: the foreign-context check sees only DbSet roots; a FromSql root (RawQueryRootExpression.Create) carries no owner, so ctxA.Customers.Join(ctxB.Orders.FromSql(...)) runs unchecked | - | - | deferred | final review residual; give raw roots the owner and add a Captured_sets row |
| 22 | Re-review Minor: any join source numbers a collecting Include's element (derived table, ROW_NUMBER, row-number-first ORDER BY) even when the join cannot repeat the root, a costlier plan for many-to-one joins | - | - | deferred | final review residual; correct results, plan cost only |
| 23 | Re-review Minor (out of scope): the server-backed acceptance tests skip in CI, whose data step runs only Category=Database, so their A-statements have no CI evidence | - | - | deferred | the behaviour rows in BehaviourSuite carry CI's server evidence |
