# Win32UI December improvements

**Source:** Owner, 2026-12-13, “Do all” on the four scope choices below. The December review and appendix measured revision 5572dfddb. The cards item covers both missing frame samples and local label measurement.
**Covers:** docs/dforge/specs/2026-12-13-win32ui-december-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Approve the Light/Dark startup fix and keep the unrelated baseline failures separate | - | A3, A4, A11 | open | See UX-1 |
| 2 | Prioritize numeric DataGrid sorting with a target of at most 100,000 key reads and under 2 MiB per warm Price sort | - | A7, A8, A11 | open | See UX-3 and OP-2. Overlaps R73 / P7. |
| 3 | Prioritize placeholder contrast across all 24 measured pairs | - | A5, A6, A11 | open | See UI-2 and UX-2. Repeat for Flat. |
| 4 | Prioritize reliable cards measurements before optimizing label layout | - | A1, A2, A9, A10, A11 | open | A1 and A2 precede all other changes. See UX-4 and OP-3. Preserve the original workload. |
