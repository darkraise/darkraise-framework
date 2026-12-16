# Win32UI December improvements

**Source:** Owner, 2026-12-13, “Do all” on the four scope choices below. The December review and appendix measured revision 5572dfddb. The cards item covers both missing frame samples and local label measurement.
**Covers:** docs/dforge/specs/2026-12-13-win32ui-december-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Approve the Light/Dark startup fix and keep the unrelated baseline failures separate | docs/dforge/plans/2026-12-13-win32ui-december.md | A3, A4, A11 | verify | See UX-1. Owed: the owner's E2E check |
| 2 | Prioritize numeric DataGrid sorting with a target of at most 100,000 key reads and under 2 MiB per warm Price sort | docs/dforge/plans/2026-12-13-win32ui-december.md | A7, A8, A11 | verify | See UX-3 and OP-2. Overlaps R73 / P7. Owed: the owner's E2E check |
| 3 | Prioritize placeholder contrast across all 24 measured pairs | docs/dforge/plans/2026-12-13-win32ui-december.md | A5, A6, A11 | verify | See UI-2 and UX-2. Repeat for Flat. Owed: the owner's E2E check |
| 4 | Prioritize reliable cards measurements before optimizing label layout | docs/dforge/plans/2026-12-13-win32ui-december.md | A1, A2, A9, A10, A11 | verify | A1 and A2 precede all other changes. See UX-4 and OP-3. Preserve the original workload. Owed: the owner's E2E check |
| 5 | Owner ruling on the native-reference ratchet: the Win32UI baseline rises for the 17 references this branch adds (direct2d 138 to 148, pinvoke 530 to 534, type 155 to 158) | docs/dforge/plans/2026-12-13-win32ui-december.md | gate 12 | done | Owner, 2026-12-14, answered "Raise the baseline (Recommended)" when asked how to resolve the 17 native references added in Controls/Label.cs (8), Core/UpdateRegion.cs (6), Controls/Window.cs (1) and Graphics/ShapePath.cs (2). The three lines are in tools/gates/ratchet-rulings.txt |
