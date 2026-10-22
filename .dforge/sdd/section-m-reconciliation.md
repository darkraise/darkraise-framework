# Section M reconciliation — 2026-07-16 (HEAD de9726a)

Read-only sweep of every §M row not closed by Tasks 8.4/8.5, verified against the working tree.
Source table: `docs/win32ui/reviews/2026-07-10-implementation-polish-review.md` §M.

**Result: 0 still open. 25 silently fixed. 1 stale.** Nothing in §M warrants a further task.

Triggered by the #35 incident: an implementer was dispatched against a finding that commit
`a4c80f6` (2026-07-15) had already fixed. This sweep asked whether that was systemic. It was.

| # | Item (short) | True status | Evidence |
|---|---|---|---|
| 4 | TransitionEngine.Interpolate drops BackgroundGradient | ALREADY FIXED | `c3f41f6`; TransitionEngine.cs:52 `BackgroundGradient = to.BackgroundGradient` (snapped to `to`, like Radius/Shadows) |
| 5 | BoxStyle.Equals/GetHashCode omit BackgroundGradient | ALREADY FIXED | `c3f41f6`; BoxStyle.cs:89 `GradientEquals(...)` + :118-123 in GetHashCode; :97-104 compares Start/End/Stops content-wise |
| 7 | ScrollViewer wheel never re-evaluates hover | ALREADY FIXED | `51761ce`; ScrollViewer.cs:268 `RefreshHoverAfterScroll()` → `InputRouter?.RefreshHoverAtCursor()`, called :246/:258 |
| 8 | Scrollbar hover track Surface2 collisions | ALREADY FIXED | `f096a90`; ScrollbarPainter.cs:205-208 `// Surface3, not Surface2 (§M #8)` |
| 9 | Divider strokes Border (invisible on overlays) | ALREADY FIXED | `f096a90`; ThemeRenderer.cs:131-132 `DrawDivider(..., bool onOverlay = false)` → ForegroundSubtle on overlay; Divider.cs:55/64 pass `OnOverlay` |
| 11 | TagsInput double-bordered inner TextBox | ALREADY FIXED | `5ec5633` (TI-3, §M #11); TagsInput.cs:36 `Flat = true` |
| 12 | Diamond thumb ResetTransform detaches | ALREADY FIXED | `826860c`; Slider.cs:275-279 world-pivot via TransformPoint + SaveState/Translate/Rotate; no ResetTransform remains |
| 14 | Menu row highlight stuck on cursor-off | ALREADY FIXED | `51761ce`; MenuPopup.cs:502 `RouteMoveMiss()` → :509 `ClearMouseHighlight()`; `HighlightSource` enum preserves keyboard selections |
| 15 | Popover.LogicalClose never clears `_hoveredChild` | ALREADY FIXED | `51761ce`; Popover.cs:594-601 clears IsHovered + OnMouseLeave() + nulls; seams `HoveredChildForTest`/`LogicalCloseForTest`. **Controller-verified independently.** |
| 21 | Chart tooltip fills SurfaceRaised | ALREADY FIXED | `f096a90`; Chart.cs:1461-1465 Raise2 shadow + SurfaceOverlay fill + Border (data.md:208) |
| 26 | Year/Decade hover replaces today outline | ALREADY FIXED | `6fd370f`; Calendar.cs:824-828/:891-895 — fill first, outline on top, two separate `if`s |
| 27 | Year/Decade views ignore MinDate/MaxDate | ALREADY FIXED | `6fd370f`; Calendar.cs:941 `MonthTileEnabled` / :944 `YearTileEnabled`, dimmed via Dim45 |
| 28 | FileBrowserView bakes tokens into Icon.ColorOverride | ALREADY FIXED | `a9d00be`; three snapshot sites → role-based `ThemeColor.Muted`; :449 nulls ColorOverride so the role wins |
| 29 | ListBox wheel scroll keeps stale hover | ALREADY FIXED | `e5ade65` (§M #7/#29); ListBox.cs:72-74 `_pendingHoverRefresh`, consumed on animating→settled edge :243-247 |
| 32 | CodeDisplay gutter separator BorderSubtle | ALREADY FIXED | `78915b1`; CodeDisplay.Rendering.cs:197-198 → `Tokens.Border` |
| 36 | Light non-Neutral: BorderSubtle == BorderDefault | ALREADY FIXED | `7b18dfd`; SurfaceStyles.cs:57-59 `DeriveBorderSubtle` lerp |
| 37 | Dark HSL palettes: Border == Surface3 | ALREADY FIXED | `7b18dfd`; ThemeManager.cs:749-752 `Border = Lerp(At(7), At(6), 0.5f)` |
| 38 | ChartColors anchors Default at Red | ALREADY FIXED (restructured) | `c531988`; ChartColors.cs:26 `Get(Color primaryBase) => [primaryBase, ...]` — no IndexOf/ring walk in the tree. **Controller-verified independently.** |
| 39 | Window retained-mode wheel never re-evaluates hover | ALREADY FIXED | `51761ce`; Window.cs:1495-1498, only after a *consumed* scroll |
| 40 | GridLayout truncates star pos/width independently | ALREADY FIXED | `f5d0b7e` (§M #40/#41); GridLayout.cs:103-115 `BuildEdges` rounds each interior edge once, clamped monotonic |
| 41 | StackLayout measure offers full cross extent | ALREADY FIXED | `f5d0b7e`; StackLayout.cs:49-52 subtracts child margins as well as padding |
| 42 | FlowLayout/UniformGrid return available.Width verbatim | ALREADY FIXED | `f20d87e` (CL-7); FlowLayout.cs:67 unbounded-width guard; UniformGridLayout.cs:82/105 same |
| 44 | ToolBar trailing hairline BorderSubtle | ALREADY FIXED | `7af35e7` (+ `f096a90`); ToolBar.cs:148 `Tokens.Border` w/ per-edge thickness |
| T1 | No SelectionFill token; per-control lerp drift | ALREADY FIXED | `abe74a3` added ThemeTokens.cs:89 `SelectionFill`; ThemeManager.cs:351 `primary.Base.WithAlpha(36)`; drifting sites migrated (DataGrid.Selection.cs:196-197, TreeView.cs:253); WindowChrome 0.50 → OnColorHoverOverlay; 0.5 accent-border lerp → `AccentBorderFor()` |
| T2 | Synonyms Border≡BorderDefault, Cell*≡ControlHeight* | STALE / OBSOLETE | `BorderDefault` no longer exists as a token — only a recipe key (SurfaceStyleRecipe.cs:24) feeding the single `ThemeTokens.Border`. `ControlHeight*` remains but is assigned from one source (ThemeManager.cs:411-413), which the 2026-07-10 spec §1.4 explicitly permits |
| T3 | Vestigial elevation tokens | ALREADY FIXED | `fe3f770`; ThemeTokens.cs:213-214 documents the deletion; only Raise1/2/3 remain; zero `ShadowButton` matches |

## Why §M went stale

245 commits landed between the audit (2026-07-10) and this sweep. Three commits alone closed 14 of
the 23 numbered rows:

- `51761ce` — subject literally reads `(§M #7/#29/#39/#14/#15)`; five rows, incl. #15.
- `f096a90` — "contrast stragglers (§M lows)"; #8/#9/#21/#44, with contrast theories pinned in `ContrastFloorTests`.
- `f5d0b7e` — `(§M #40/#41)`.

The rest were closed **incidentally** by Phase 3-7 structural work that never cited a finding
number: `7b18dfd` (palette rebuild → #36/#37), `6fd370f` (Calendar rebuild → #26/#27), `c531988`
(chart-palette rewrite → #38), `c3f41f6` (#4/#5), `826860c` (#12), `a9d00be` (#28).

## Process lesson (adopted)

**Do not dispatch implementers against an audit table older than a phase.** In a repo landing ~40
commits/day, a 6-day-old finding list is fiction — #35 burned an implementer cycle proving a
finding had been fixed the day before.

Mitigations, in order of value:
1. **Reconcile the table at each phase boundary**, not at dispatch time. This sweep cost one
   read-only agent and would have saved the #35 dispatch.
2. `git log --grep="§M"` is a **partial** tripwire only — measured: 6 commits cite §M and account
   for ~14 rows; the other ~11 were closed by structural work that cited nothing. Useful as a first
   pass, not as proof of completeness.
3. Verify a finding is live (re-locate by pattern; confirm the defect exists) **inside the brief**
   before an implementer starts — the 8.5 briefs already told implementers to do exactly this, and
   the #35 implementer's refusal to invent a fix is the control working as designed.
