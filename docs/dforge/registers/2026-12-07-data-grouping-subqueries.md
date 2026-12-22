# Data grouping, set operations and subqueries — requirements

**Frozen 2026-12-17:** the data programme is tracked in docs/dforge/plans/2026-12-17-data-programme.md (dforge 6); this file is history and is not updated.

**Source:** data programme spec (docs/dforge/specs/2026-11-28-data-module-design.md), epic 17, R30; relationships spec (docs/dforge/specs/2026-12-06-data-relationships-design.md) decision 4, §2 Out and §3.6, which hand forms to epic 17; relationships register (docs/dforge/registers/2026-12-06-data-relationships.md) row 21
**Covers:** docs/dforge/specs/2026-12-07-data-grouping-subqueries-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | R30: `GroupBy` with aggregates | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A1-A5, A29, A35 | done | - |
| 2 | R30: set operations | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A6, A7 | done | - |
| 3 | R30: subqueries in LINQ | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A8-A13 | done | - |
| 4 | Owner 2026-12-06 (relationships decision 4): Collection navigations inside queries (`c.Orders.Any(…)`, `c.Orders.Count()`, `Select(c => c.Orders)`): Epic 17 | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A8, A18-A20 | done | - |
| 5 | Relationships spec §2 Out: `SelectMany` whose inner sequence pages or orders (it needs `LATERAL`; epic 17's subqueries) | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A16, A17 | done | - |
| 6 | Relationships spec §3.6: captured composed queries arrive with epic 17 | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A14, A15 | done | - |
| 7 | Relationships register row 21: the foreign-context check sees only DbSet roots; a FromSql root (RawQueryRootExpression.Create) carries no owner, so ctxA.Customers.Join(ctxB.Orders.FromSql(...)) runs unchecked | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A15 | done | - |
| 8 | Owner 2026-12-07: Date/time members: .Year, .Month, .Day, .Date, .Hour and similar on DateTime, DateOnly and DateTimeOffset columns, so a query can group by day or month | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A28, A29 | done | - |
| 9 | Owner 2026-12-07: Top-N per group: g.OrderBy(...).First(), g.Take(n) and g.ToList() inside a grouped Select | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A21, A23-A25 | done | - |
| 10 | Owner 2026-12-07: Entity equality: o.Customer == customer, c.Orders.Contains(order), comparing two entities by key | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A26, A27 | done | - |
| 11 | Owner 2026-12-07: collection projections hold entities and scalars (List<int>, List<string> and the other scalar kinds through a closed switch per kind; no enums, no DTOs) | docs/dforge/plans/2026-12-07-data-grouping-subqueries.md | A18, A19, A25, A32 | done | - |
| 12 | PageFinder walks lambda bodies of the GroupBy source (QueryTranslator.Grouping.cs PageFinder): a Skip/Take inside a subquery in the source's Where is refused | - | - | deferred | final review residual R3 — Ruling: keep, per decision 17 (two readings of one page need not hold the same rows); refuses before I/O, never a wrong result |
| 13 | tools/tests A18_BenchmarkLedger (test_data_base_exit_acceptance.py) asserts the branch adds one benchmark ledger line against master, so it fails on every data branch after data-base-exit merged | - | - | open | - |
| 14 | data-linq-queries.acceptance.cs a4_last_and_a_second_set_are_refused: its name still promises a second-set refusal after the captured-set and second-set forms left it | - | - | open | - |
| 15 | A parameterless multi-statement command goes through the extended protocol and fails with SQLSTATE 42601; GroupingProbes runs its script statement by statement | - | - | open | - |
| 16 | No test pins the server-less behaviour row count exactly; only CI's --minimum-expected-tests floor (13) holds it | - | - | open | - |
| 17 | Flaky: ServerProbeTests.A_mysql_peer_that_is_not_a_handshake_is_named_by_what_it_sent failed once under the full data run (500 ms socket timing), passed alone 23/23 | - | - | open | - |
| 18 | Flaky: the data a24 publish test can race on src/Darkraise/obj/Release/net10.0/Darkraise.pdb within a full data run | - | - | open | - |
| 19 | Flaky (Net, other programme): RestClientBodyTimeoutTests.DownloadStream_NonSuccessDoesNotUseRetryPolicy under the full suite (LocalServer.ServeAsync after Stop) | - | - | open | - |
| 20 | The row-numbered window may order by an OrderBy key and then the element key again (OrderBy(o => o.Id) gives ORDER BY Id, Id inside ROW_NUMBER): harmless redundancy, check and drop the repeat | - | - | open | - |
| 21 | 670 WebP LFS assets are unfetched pointers in ../darkraise-framework-ef, so ~1100 Imaging WebP rows fail in local core runs | - | - | deferred | environment only: CI fetches the commit gate's LFS objects; git lfs pull in the worktree clears it |
