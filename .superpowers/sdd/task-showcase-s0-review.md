# Stage 0 review — showcase framework gaps + scaffold

Reviewer: Stage-0 gate · Date: 2026-07-17 · Range: `fe9f136..b7c96b6` (4 commits, FIXED at `b7c96b6`)
Isolated worktree: `.claude/worktrees/review-showcase-s0` @ `b7c96b6` (concurrent Stage-1 work in the main
tree was ignored).

## Verdict: APPROVED

All four framework items and the scaffold are correct, build clean, and are covered by non-vacuous
tests. One low-severity fidelity nit in the scaffold (an unused, mis-placed `center` zone) is noted for
Stage 1 to fold in when a consumer actually needs it. Nothing blocks Stage 1.

## Independent verification (all re-run in the worktree, not taken on report)

| Check | Expected | Observed | Result |
|---|---|---|---|
| Full solution build | "Build succeeded" | 0 Error(s), 389 Warning(s) | PASS |
| Test suite | 6,389 passed / 1 skipped / 0 failed | Failed: 0, Passed: 6389, Skipped: 1, Total: 6390 | PASS (exact) |
| DRUI020 diagnostics | 0, enforced at error | 0 in build log; `.editorconfig` `dotnet_diagnostic.DRUI020.severity = error` | PASS |
| Vacuity FW-1/2/4 | RED when reverted | 8 targeted assertions flip RED on mechanism-neutralization | PASS |

The 389 warnings are all pre-existing CS15xx XML-doc, CS8602, xUnit-analyzer, and IL2026 warnings. The
IL2026 pair on the showcase (`DarkraiseApplication.Run` and `DataTemplateBinder.CreateViewWithInstance`)
is the sanctioned ViewModel/View reflection-scan seam, identical to the demo — not a new AOT hole.

**Vacuity method.** Because the tests reference the new API, a full src revert breaks compilation
project-wide, so I neutralized each mechanism in place (kept the API, gutted the behavior) and re-ran the
three classes. Result: 8 failed / 8 passed. The failures are exactly the behavior-binding assertions —
FW-1 `Mono_PaintsWithMonoFontFamily` + `Mono_MeasuresWithMonoFamily`; FW-2
`Trailing_NonInteractive_IsHitTestTransparent`, `Trailing_ArrangesAtTheRowEnd` (the arrange-clobber
guard), `Collapsed_HidesTrailing_ExpandRestoresIt`; FW-4 `SliceColors_OverrideThePaletteByLabelIndex`,
`SliceColors_ShorterList_FallsBackToPaletteForTheRest`, `SliceColors_FlowToTheLegendSwatches`. The
still-green ones are API-presence / palette-fallback tests I intentionally left intact. Src restored via
`git checkout` afterward.

## Per-item findings

### FW-1 `Label.Mono` (3cccd0d, src) — CORRECT

- **Live, not snapshot.** `ResolvedFontFamily => Mono ? Tokens.FontFamilyMono : Tokens.FontFamily`
  (`Label.cs:127`) is a computed property read fresh on every paint and measure. (Note:
  `FontFamilyMono` is a compile-time constant `"Cascadia Mono"` that never changes at runtime, so the
  snapshot-vs-live class is inert here anyway — but the live pattern is correct regardless.)
- **Paint == measure family.** Both `OnPaintContent` (`Label.cs:140`) and `MeasureOverride`
  (`Label.cs:172`) route through `ResolvedFontFamily`. The measure uses the family-taking
  `ThemeRenderer.MeasureText(text, fontFamily, …)` overload, which genuinely measures with the passed
  family (`DWriteTextMeasurer.GetOrCreateFormat(fontFamily, …)`), so the two-text-APIs-disagree trap is
  avoided — mono glyphs cannot clip.
- **Invalidation.** The setter routes through `InvalidateAndRelayout()` (repaint + `RequestHostLayout`
  with the pinned-size shortcut) per the state-invalidation rule; same-value guard present.
- **No literal.** `LabelBuilder.Mono()` present. No DRUI020-adjacent color/font literal introduced.

### FW-2 `SidebarItem.Trailing` (0c06100, src) — CORRECT

- **Hit-test logic.** Non-focusable trailing → `IsHitTestVisible = false` (row stays the target);
  focusable trailing keeps its own hit-testing (`SidebarItem.cs:99-100`). Verified by the two
  interactive/non-interactive tests.
- **Collapsed hide + fade.** `IsCollapsed` toggles `_trailing.Visible` (`:143-144`); `SetLabelFade`
  also fades the trailing control (`:167-168`).
- **Arrange-clobber survived.** `PerformLayout` override calls `base.PerformLayout()` (stack arranges
  trailing after the label) then re-pins X to `Width - Padding.Right - trailing.Width`, preserving the
  stack's centered Y (`:253-263`). Because the re-pin runs *after* base every layout pass, it survives
  relayout — confirmed: neutralizing it flips `Trailing_ArrangesAtTheRowEnd` RED.
- **No regression.** The full suite (which includes the 41 existing Sidebar tests) is green; the
  vacuity run confirmed the neutralization touched only the new Trailing tests.

### FW-3 Menu bottom separator — VERIFIED-EXEMPT, corroborated

`MenuItem.IsSeparator` (`MenuItem.cs:13`) + `MenuItem.Separator()` factory (`MenuItem.cs:21`) ship
already; the implementer changed nothing. Corroborated cheaply — the claim holds. The doc's separate
titlebar-clash concern is correctly deferred to Stage 3 per the doc's own ruling.

### FW-4 `Chart.SliceColors` (65f8f75, src) — CORRECT; deviation ADJUDICATED VALID

- **Deviation upheld.** The shared doc claimed "one resolve-site change; legend/tooltip already consume
  the resolved color." That is wrong for the legend: `PaintLegend` resolved pie swatch colors
  independently from the raw palette. The implementer's correction — routing both `VisibleSlices`
  (`Chart.cs:700`) and the legend's pie branch (`Chart.cs:1342`) through one `ResolveSliceColor`
  (`Chart.cs:710`) — is the right call and is proven by `SliceColors_FlowToTheLegendSwatches`. Without
  it, legend swatches would ignore the override.
- **No missed site.** The only other `Tokens.ChartColors` use (`Chart.cs:638`, `ResolveVisible`) colors
  *cartesian series*, not pie slices, and is correctly left alone. Every pie plot path (fills, tooltip,
  center-total, hit-test) flows through `VisibleSlices → ResolveSliceColor`.
- **Fallback semantics all correct.** `ResolveSliceColor` falls back to the palette slot for: null list,
  index past a short list, a null entry, and an empty list (`index < 0` is never true). Cartesian kinds
  ignore `SliceColors` entirely. Setter guards on reference equality and repaints.

### Scaffold (b7c96b6, samples) — CORRECT; one low nit

- **`ShowcaseWindows`.** Relaunch activates (`TryActivate → window.Activate()`), stale-entry eviction on
  `Handle == 0`, `Get`/`CloseAll` for the harness. Activation-exception marshaling mirrors
  `ApplicationBootstrapper`. `OpenScreen<TVm>` is built but has no consumer yet (report deferral #1) —
  acceptable at Stage 0; Settings must exercise it in Stage 1.
- **Lifetime policy.** `App.cs` sets `ShutdownMode.OnLastWindowClose` and `PersistTheme = false` per the
  shared doc §1.2/§1.3. Launcher registers the showcase assembly for `[ViewModel]` scanning.
- **Shared pieces fidelity.** `StatusBarPanel` height = `Tokens.CellSm` = **24** (`DensityMetrics.cs:74`),
  `SurfaceHeader` fill, 1px `BorderSubtle` top hairline; `MonoCell` sets `Mono = true` (FW-1 exercised
  by every placeholder window's "Stage N of 5" cell). `FocusHotkey` is a thin wrapper over the verified
  `Window.PreviewKeyDown` seam (`Window.cs:209`). `AppMark` uses the `Primary.Base → Primary.Pressed`
  vertical gradient per §2.4. Launcher card grid = `WrapPanel` of focusable, Enter/Space-activatable,
  hover-stepped cards with hit-test-inert content.
- **csproj parity.** Byte-for-byte identical to `Darkraise.Win32UIDemo.csproj` except the
  `TrimmerRootAssembly` name (`net10.0-windows`, `PublishAot`, `AllowUnsafeBlocks`, generators as
  analyzer, drui/draml `AdditionalFiles`).
- **AOT.** No reflection outside the sanctioned view/VM scan seam; `TrimmerRootAssembly` present. DRUI020
  does not analyze samples (scoped to the `Darkraise.Win32UI` assembly), but the FW changes it does
  cover are clean.

## Ranked findings

1. **[LOW · scaffold]** `StatusBarPanel.Build`'s `center` zone is docked `DockPosition.Right`
   (`samples/Darkraise.Win32UIShowcase/Shared/StatusBarPanel.cs:33`), *after* the trailing cells — so a
   `center` control lands right-of-center, adjacent to the trailing group, not centered. Currently
   harmless (every call passes `center: null`) and no listed consumer clearly needs a true-centered
   zone, so this is a YAGNI-adjacent naming/placement inconsistency rather than a bug. Fix or drop the
   parameter when/if a consumer with a genuinely centered segment appears in Stages 1-3. Belongs in the
   scaffold (samples), not src.

2. **[INFO · scaffold]** The nine shared pieces have no automated coverage (only the three FW items got
   test files). The implementer's capture + interactive runs are documented in the report but are not
   reproducible in CI. Acceptable at Stage 0 (report deferrals #1-#2); Stage 1's first consumer
   (Settings) should be the point at which `ShowcaseWindows.OpenScreen`, `FocusHotkey`, and the status
   bar cells get real runtime exercise.

## Roadmap-recurring classes — all clear

Vacuous tests: none (8 targeted RED on neutralization). Snapshot-vs-live: FW-1 reads the token live.
Arrange-clobber: FW-2 re-pins after base every pass, verified RED-on-revert. Fabricated mechanism
comments: the load-bearing comments (measure-family, single-resolve-site, arrange re-pin, activation
marshaling) all match the code. NativeAOT: only the sanctioned scan-seam IL2026 warnings, `TrimmerRoot`
in place.
