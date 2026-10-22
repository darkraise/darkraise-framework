# Win32UI Design-Polish Implementation Plan (Roadmap)

> ## ⇨ RESUMING? START HERE: [`docs/superpowers/handoff/2026-07-14-win32ui-phase8-resume.md`](../handoff/2026-07-14-win32ui-phase8-resume.md)
>
> Self-contained handoff written 2026-07-14 (HEAD `a134eb4`, Phases 0–7 complete, Phase 8 in progress at
> Task 8.3 Wave 1a). It carries the guardrails, the environment/tooling facts, the recurring bug classes and
> the open user decisions — much of which previously lived ONLY in machine-local Claude memory and does not
> travel with a `git push`. The full record is `.superpowers/sdd/progress.md` (force-added to git for exactly
> this reason; `.gitignore:376` would otherwise hide it).

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
> This is a **roadmap-grade plan**: phases 1–6 and 8 are directly executable as written; each Phase 7 rebuild is
> deliberately scoped to be expanded into its own spec + task plan (superpowers:writing-plans) at execution time,
> exactly like the existing `docs/superpowers/{specs,plans}` pairs.

**Goal:** Bring the `Darkraise.Win32UI` implementation into conformance with the locked design guidelines
(`docs/win32ui/design-system.md` §1–§13 + the 16 category specs + the 2026-07-10 universal-token-model spec) by
executing the findings of the 2026-07-10 implementation polish review — 394 findings (4 P0 / 80 P1 / 178 P2 / 132 P3)
plus the verified prior-audit backlog.

**Evidence base:** [`docs/win32ui/reviews/2026-07-10-implementation-polish-review.md`](../../win32ui/reviews/2026-07-10-implementation-polish-review.md)
— finding IDs used below (`T-*` theming, `A-*` actions, `TI-*` text input, `DR-*` date/range, `S-*` selection,
`SF-*` status/feedback, `ON-*` overlays/nav, `MS-*` modals/shell, `CL-*` containers/layout, `D-*` data, `C-*` code,
`M-*` motion, review §M = prior-audit site tables with current `file:line` for every open item).

**Architecture:** Fix by *mechanism*, not by control. (1) Land every missing token/constant centrally in
`ThemeTokens`/`ThemeManager.RebuildTokens` and adopt the documented palette; (2) burn down the literal/hand-rolled
sites mechanically against the §M tables; (3) convert selection/marker/semantic treatments to the §2/§3.4 recipes;
(4) add the missing framework seams — key bubbling, focus scopes, Esc routing, activation synthesis, state-tempo
mapping, unbounded-measure guards, per-container Overflow — then wire controls to them; (5) rebuild the handful of
structurally-below-spec controls; (6) lock it all with the DRUI020 analyzer, invariant tests, and demo coverage.

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), pure Win32/Direct2D, NativeAOT-compatible (`IsAotCompatible`),
xUnit + `RecordingDrawingContext`, Roslyn analyzer in `Darkraise.Win32UI.Generators` (netstandard2.0).

## Global Constraints

Copy these into every expanded task; they bind all phases.

- **Docs win.** design-system.md preamble: "If a control and this document disagree, this document wins." The
  working-tree docs (2026-07-10 state) are the contract. Doc changes happen only via Phase 0.
- **Build:** `dotnet build "Darkraise Framework.slnx"` — 0 errors.
- **Test:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — baseline 4,489 green (2026-07-10); suite must
  stay green at every commit. Tests that pin superseded values (e.g. `ThemeTokenTests.cs:14-15` pins `RadiusMd == 8`,
  `FontSizeMd == 14f`) move **in the same commit** as the value change.
- **Format (standalone CLI, NOT `dotnet csharpier`):** `csharpier format <changed files>` (printWidth 130).
- **Framework rules:** file-scoped namespaces; `Nullable enable`; zero WPF/WinForms deps; NativeAOT-safe (no
  reflection); `InternalsVisibleTo(Darkraise.Tests)` — tests may use internals.
- **Visual verification:** every visual phase ends with a both-themes capture pass of the demo app (offscreen capture
  harness, `DRUI_CAPTURE_*`) plus a live run of `samples/Darkraise.Win32UIDemo`.
- **No new literals:** every value introduced by this plan resolves from a token or a §3.6 named rule — new code must
  be DRUI020-clean before Phase 8 turns the analyzer on.
- **Commits:** conventional format, atomic per task (`feat(win32ui):` / `fix(win32ui):` / `refactor(win32ui):` /
  `test(win32ui):` / `docs(win32ui):`).
- **Motion tempo vocabulary (§7):** 90 micro / 150 state / 180 open / 240 expressive / 320 large; hover 90 in / 140
  out; press 0 in / 90 out; exits ≈60% of entrance (open 180 → close ~110; 240 → ~145); **no 120ms closes.**

## Sequencing and dependencies

```
Phase 0 (decisions/docs)  ──► Phase 1 (tokens+palette) ──► Phase 2 (mechanical swaps) ──► Phase 3 (recipes)
                                                        └─────────────────────────────► Phase 8 (analyzer lock)
Phase 4 (keyboard/focus)  — independent, start any time
Phase 5 (motion)          — independent (uses Phase 1 duration constants when available)
Phase 6 (layout)          — independent (Task 6.3's Density default finalizes with Task 1.6's StackGap = 12)
Phase 7 (rebuilds)        — after Phases 1/3/4 land the recipes + key seams each rebuild consumes
```

Rough sizing (single implementer): Phase 0 ~1d · Phase 1 ~4d · Phase 2 ~2d · Phase 3 ~5d · Phase 4 ~5d ·
Phase 5 ~3d · Phase 6 ~4d · Phase 7 ~12d across seven sub-plans · Phase 8 ~5d. ≈ 6–8 weeks sequential; Phases 4/5/6
parallelize freely against 1/2/3.

---

## Phase 0 — Decision gates and doc corrections

Everything here is a small, explicit decision that later phases consume. Each gets a one-line resolution recorded in
this file (edit the Decision column) before dependent work starts. Recommendations follow the docs-win rule.

| # | Decision | Findings | Recommendation | Decision |
|---|---|---|---|---|
| G1 | Adopt the §3.1–§3.4 reference palette (Raise values) wholesale — a deliberate, visible restyle of every app | T-6, T-10 | **Yes.** The docs were hand-ratified 07-08/07-10; code adopts them. §10 contrast re-verification is Task 1.7. | **Accepted 2026-07-10** |
| G2 | Default body size 13px (today 14) — every default-size control visibly shrinks 1px | T-2 | **Yes**, per §4; flag in release notes. | **Accepted 2026-07-10** |
| G3 | Disabled mechanism: §6's 45% opacity dim vs the shipped color-swap recipe | T-8, A-5 | **Implement the pure dim.** The renderer opacity seam (`VisualTreeRenderer.cs:60-66`, currently 0.5) wraps border + fills + content, so a separate border swap would be double-dimmed to invisibility. Dim everything at `DisabledOpacity` 0.45, drop per-control recolor branches, and drop the border swap — `Border` × 0.45 composites within ~2/channel of `BorderSubtle`; amend §6's Disabled row accordingly (Task 0.1). | **Accepted 2026-07-10** |
| G4 | Press-above-`Surface3`: add a `Surface4` step vs ratify "at Surface3, press = `BorderHover`-as-fill" | T-15 | **Ratify the rule** in §3.6 (existing precedent: TreeView, Button ghost); no new palette values. | **Accepted 2026-07-10** |
| G5 | Display-700: no token carries weight 700 once `FontWeightMedium` dies | T-3 | Add `FontWeightDisplay = 700`, documented as paired exclusively with `FontSizeDisplay`. | **Accepted 2026-07-10** |
| G6 | Vertical Slider: build or trim the spec | DR-1 | **Build** (spec is unhedged); RangeSlider stays proposed (Appendix B). | **Accepted 2026-07-10** |
| G7 | `Stack.Wrap` / `Grid.Responsive` inert stubs | CL-6 | Mark `[Obsolete("No-op — use WrapPanel / not implemented")]`, default `Responsive` to `false`; real implementations deferred (§13.5: wrapping is WrapPanel-only). | **Accepted 2026-07-10** |
| G8 | Marquee: catalog names it a removal candidate | M-26, catalog | Keep in 1.0, fix its idle 120fps tick (Task 5.5); removal is a future-major decision. | **Accepted 2026-07-10** |
| G9 | DataGrid selection column couples "checked" to row selection and suppresses the selection fill (`EffectiveShowSelectionHighlight`, DataGrid.SelectionColumn.cs:67) — data.md forbids both | D-3 | **Decouple** the checked set from row selection and stop suppressing `SelectionFill` (data.md is newer and explicit); amending data.md is the fallback. Selection-column tests move with the decision. | **Accepted 2026-07-10** |

**Task 0.1 — Doc corrections (docs only, one commit)**

**Files:** `docs/win32ui/design-system.md`, `docs/win32ui/design/modals.md` or `design/window-shell.md`,
`docs/win32ui/known-limitations.md`.

- [x] §3.4 on-color table vs algorithm conflict (T-13): regenerate the table's on-color hexes from the stated
  2:1-floor/0.42-ceiling rule (dark teal `#14B8A6` → near-white, not `#06211D`), or mark the tinted hexes
  illustrative; one source of truth.
- [x] Blocked-owner scrim contradiction (MS-4): modals.md says "no scrim on the owner", window-shell.md + code say
  ~40% black dim. Pick window-shell.md's dim (matches shipped behavior + Win32 convention), fix modals.md.
- [x] §3.6: add the G4 top-of-ladder press rule; pin `HighlightFill` = `Primary` @ 14% (α=36) and note code.md's
  current-match derivation (25% + 1px `Primary` outline); name the pressed on-color wash `OnColorPressedOverlay` =
  `Foreground` @ ~28% (α≈72, one step past the 19% hover); reword §6's Disabled row per G3 ("borders read as
  `BorderSubtle` via the 45% dim").
- [x] known-limitations.md: add the §13 layout-contract [gap] section (per §13 preamble, gaps "belong in
  known-limitations") — no-shrink, all-or-nothing clip until Phase 6 lands, no min-content, no measure cache.
- [x] Record G1–G9 resolutions in this plan; commit `docs(win32ui): resolve polish decision gates + spec corrections`.

---

## Phase 1 — Token foundation and palette adoption

The bottleneck phase: every later swap references these names. All changes in `src/Darkraise.Win32UI/Theming/` unless
noted. Full current-state evidence: review §A (T-1…T-18).

**Task 1.1 — Tier-2 state tokens (T-1)**

**Files:** Modify `Theming/ThemeTokens.cs`, `Theming/ThemeManager.cs` (`RebuildTokens`, after `primary` is built
~line 267). Test: `tests/Darkraise.Tests/Win32UI/ThemeTokenTests.cs`.

- [x] Write failing tests: `SelectionFill == Primary.Base.WithAlpha(36)`, `SubtleHoverFill == Foreground.WithAlpha(26)`,
  `OnColorHoverOverlay == Foreground.WithAlpha(48)`, `OnColorPressedOverlay == Foreground.WithAlpha(72)`,
  `HighlightFill == Primary.Base.WithAlpha(36)` (14% per code.md/feedback.md — deliberately NOT today's α60 literal),
  `AccentBorderFor(set) == Color.Lerp(Border, set.Base, 0.5f)` — for both themes and a non-default accent.
- [x] Add to `ThemeTokens`: `Color SelectionFill`, `Color SubtleHoverFill`, `Color OnColorHoverOverlay`,
  `Color OnColorPressedOverlay`, `Color HighlightFill`, and `Color AccentBorderFor(ColorSet variant)` (instance
  helper — variant-parameterized per §3.6). Compute the five colors in `RebuildTokens`.
- [x] Rename the unrelated `MenuRendering.HighlightFill` helper → `MenuRowFill` first (T-16) so greps stay clean.
- [x] Commit `feat(win32ui): add Tier-2 state tokens to ThemeTokens`.

**Task 1.2 — System constants + focus halo (T-1, T-7, A-4)**

**Files:** Modify `Theming/ThemeTokens.cs`, `Graphics/FocusRing.cs`.

- [x] Add constants: `float DisabledOpacity => 0.45f`, `float FocusHaloAlpha => 0.25f`, `float FocusHaloWidth => 3f`,
  and the §7 duration scale as named constants (`MotionMicroMs 90`, `MotionStateMs 150`, `MotionOpenMs 180`,
  `MotionExpressiveMs 240`, `MotionLargeMs 320`, `HoverOutMs 140`, exit factor 0.6) — consumed by Phase 5. Also add
  `string FontFamilyMono => "Cascadia Mono"` with the renderer-side Consolas fallback (DWrite format creation tries
  Cascadia Mono first), so Task 2.1 is a pure site swap.
- [x] `FocusRing.Default` → 1px `BorderFocus` outline + halo `Primary.Base.WithAlpha(255 * FocusHaloAlpha)` at
  `FocusHaloWidth`, drawn **outside** bounds; delete the `Inset` variant (Button switches to Default — A-4); keep
  `Input` as §6's plain `BorderFocus` outline for text wells.
- [x] Commit `feat(win32ui): tokenize focus halo + system constants per §3.6`.

**Task 1.3 — Type ramp + weights (T-2, T-3, A-8, G2, G5)**

**Files:** Modify `Theming/ThemeTokens.cs`, `Theming/DensityMetrics.cs`, `Theming/FontSize.cs`,
`Controls/Control.cs` (`ResolveFontSize`), `Theming/ThemeManager.cs`.

- [x] Add the 7 ramp tokens (`FontSizeCaption` 11 … `FontSizeDisplay` 28), density-scaled in `DensityMetrics`; legacy
  aliases map to explicit steps — `FontSizeSm = FontSizeSmall` (12), `FontSizeMd = FontSizeBody` (13 — the G2
  change), `FontSizeLg = FontSizeTitle` (16, was 18), `FontSizeXl = FontSizeHeading` (20, was 24). The Lg/Xl
  step-downs are acknowledged visible shifts (InputOTP digits, ModalDialog title measure); any test pinning Lg/Xl
  moves in the same commit.
- [x] Delete `FontWeightMedium`; add `FontWeightDisplay = 700` (G5). Swap the ~21 consumer sites (list: review T-3) to
  `FontWeightBold`; rewrite the three `Tokens.FontWeightMedium >= 600 ? 1 : 0` conditionals (Button.cs:98,
  AppBar.cs:129, WindowTitleBar.cs:238) to intent, not threshold.
- [x] Update pinned tests in the same commit. Commit `feat(win32ui): 7-step FontSize ramp; retire weight 500`.

**Task 1.4 — Default accent Teal (T-4)**

**Files:** Modify `Theming/AccentColor.cs:36-38`, `Theming/ThemeManager.cs:44` (+ `ThemeState` default).

- [x] Failing test: default-initialized tokens ⇒ `Primary.Base != Info.Base` in both themes; default accent resolves
  Teal `#14B8A6`-family.
- [x] Map `AccentPreset.Default` → `AccentPreset.Teal`; change `Initialize`/persisted-state defaults.
- [x] Commit `fix(win32ui): default accent is Raise Teal, not Blue (§1 semantic leakage)`.

**Task 1.5 — Chart palette (T-5, D-4, review §M low #38)**

**Files:** Modify `Theming/ChartColors.cs`, `Theming/ThemeManager.cs`; `Controls/Chart.cs:564/612/1042`;
`Controls/Window.cs:1407-1409` (T-11).

- [x] Failing test: `ChartColors[0] == Primary.Base` (live accent); slots 1–4 equal the §3.5 hexes
  (`#5B6EF0`, `#8B7CF6`, `#D2A828`, `#F06292`); no slot equals any semantic `.Base`.
- [x] Replace the ring-walk with slot 0 := live `Primary.Base` + a fixed 4-hex table (deletes the Default→Red anchor
  bug too); Chart reads `Tokens.ChartColors` (3 lines) instead of calling the static; Window gradient midTint blends
  from `Tokens.Primary.Base`, not `ChartColors[2]`.
- [x] Commit `feat(win32ui): §3.5 chart palette — fixed offsets, slot 0 tracks accent`.

**Task 1.6 — Raise palette + surface roles + metrics (G1; T-6, T-10; §M lows #36, #37)**

**Files:** Modify `Theming/ThemeManager.cs` (Neutral dark ~:391-402, light ~:486-497, semantic shades :274-277, HSL
builders :659-691), `Theming/SurfaceStyles.cs`, `Theming/SurfaceTokens.cs`, `Theming/RadiusTokens.cs`,
`Theming/DensityMetrics.cs`.

- [x] Failing invariant test first (this is the sign-off T7 test), **mode-aware**: dark — ladder strictly ordered
  `SurfaceSunken < SurfaceBase < SurfaceRaised < SurfaceOverlay` (by luminance) and all six §3.1 roles pairwise
  distinct; light — `SurfaceSunken < SurfaceBase`, and roles assert the authored §3.1 values (the table itself sets
  `SurfaceRaised == SurfaceOverlay == #FFFFFF`, so assert authored equality there, never blanket distinctness);
  `BorderSubtle != Border != BorderHover` in both modes.
- [x] Extend `SurfaceTokens` with authored per-role steps (sunken/sidebar **below** base in dark; light base off-white
  `#F7F8FA` with raised/overlay `#FFFFFF`, header `#FAFBFC`); update `SurfaceStyles` recipes; adopt §3.1–§3.4
  reference hexes for the default palette; semantic bases per §3.4 (Destructive `#F0564A`/`#DC2626`, Warning, Success,
  Info); accent light-mode rule stated for ALL presets — base = shade 500 dark / shade 600 light (mirrors §3.4's
  teal `#14B8A6`/`#0D9488` pair), so `AccentColor.GetBaseColor` gains a theme parameter; extend the 5 HSL-scale
  builders with the new steps (fixes BorderSubtle==Border collisions, §M #36/#37).
- [x] Metrics: radii 4/6/8/12 + `RadiusButton = RadiusMd` (code today 6/8/10/14, Button 8); `CellSm 24` (today 28);
  `StackGap 12` (today 8 — CL-4). Update pinned tests same commit.
- [x] Commit `feat(win32ui): adopt §3 Raise reference palette + §5 metrics`.

**Task 1.7 — Contrast verification + remaining token hygiene (T-10, T-12, T-14, T-17)**

- [x] Add the §10 floor test: `Foreground`/`ForegroundMuted` ≥ 4.5:1 against every role surface, both modes, all 12
  palettes + 17 accents (programmatic — promote the private `ColorHelper.GetContrastRatio` to `internal` so the test
  can call it); chart slots ≥ 3:1 against
  `SurfaceRaised` (clears the §3.5 PROVISIONAL flag; if a hex fails, adjust per §10 and update design-system.md).
- [x] Prune dead tokens: `ElevationFlat/Low/Medium/High`, `CardElevationLow/High`, `BorderDefault` (zero consumers —
  T-12/T-14); collapse to `Raise1/2/3` aligned to the §5 shadow table; delete `ShadowButton` + `Button.cs:84`
  consumer + `ElevationRamps.GetButtonShadow` (A-1).
- [x] Footguns (T-17): `Presets.For` switches explicitly; `ThemeManager.Current` getter throws "call Initialize
  first"; decide `Apply(notify:)` default → `true` (or add `ApplyAndNotify`).
- [x] Both-themes capture pass over the demo (the restyle lands here — expect diffs everywhere; review them once,
  deliberately). Commit `feat(win32ui): elevation cleanup, contrast floor tests, token hygiene`.

---

## Phase 2 — Mechanical token swaps (site burn-down)

Every site is enumerated with a current `file:line` in review §M (High/Medium/Low tables) + §A. One recipe per token;
sweep, then grep-verify zero stragglers. Deps: Phase 1.

- [x] **Task 2.1 — `FontFamilyMono` swap:** the token + renderer fallback land in Task 1.2; here swap the 6
  "Consolas" literals (CodeDisplay.cs:60/559, CountdownTimer.cs:55/72, Kbd.cs:61/87 — §M H4–H9; C-1, M-1). Grep
  gate: `rg '"Consolas"' src/Darkraise.Win32UI` → 0.
- [x] **Task 2.2 — `SubtleHoverFill` + chip radius:** replace the 4 verbatim ghost-chip fills + `6f` radii
  (Banner.cs:165, Drawer.cs:296, NotificationCard.cs:269, ModalDialog.cs:421 — §M L1–L4/L6) with
  `Tokens.SubtleHoverFill` + `Tokens.RadiusSm`. Also the two stray radius literals: Skeleton.cs:41 `CornerRadius(4)`
  and TabGlyphLayout.cs:155 `4f` → `Tokens.RadiusSm` (§M M21/L7).
- [x] **Task 2.3 — `AccentBorderFor`:** WindowDialog.cs:332/342, ModalDialog.cs:307 (§M M1–M3).
- [x] **Task 2.4 — `OnColorHoverOverlay` / `OnColorPressedOverlay`:** the tab renderers + WindowDialog/Window
  caption overlays, hover AND pressed washes (e.g. WindowDialog.cs:333 `.WithAlpha(26)` hover / :334 `.WithAlpha(46)`
  pressed, WindowChrome.cs:161-175 `CaptionButtonOverlay(t, 0.18f)`; §M token row 6; MS-8).
- [x] **Task 2.5 — `HighlightFill`:** Highlight.cs:90 (Primary@60 literal) + CodeDisplay find-match plumbing
  (Rendering.cs:862 minimap lens; actual match ambers live in `SyntaxTheme.cs:142-143` — swap those to
  `HighlightFill`-derived values; C-2 finishes the rest in Phase 3).
- [x] **Task 2.6 — weights/sizes/gaps:** the §M Medium/Low weight literals (LabelBuilder.cs:25/32 — `Bold()` maps to
  `FontWeightBold`; Badge/Chart/SidebarSection/ThemeSettings/TimePicker/Toggle/ModalDialog/NotificationCard sites);
  Badge/Kbd `Sm` 10f → `FontSizeCaption` (§M L14/L15); frozen 32px rows → `Tokens.Cell`
  (Collapsible.cs:17, TabControl.cs:18, ColorPicker.cs:228, SidebarCollapseButton.cs:22, FileBrowserView.cs:130);
  named gap literals → `Spacing*` (Accordion.cs:16, ColorPicker.cs:262, Alert.cs:20-21, Button.cs:45 IconTextGap →
  `SpacingSm`; begin the "~40 constructor gaps" class — finish under Phase 8's analyzer).
- [x] **Task 2.7 — token snapshots → live resolution:** ColorPicker swatch radius (§M L16/L17) and FileBrowserView
  `Icon.ColorOverride` (§M L18–L20, 07-02 #28) re-resolve on `TokensChanged` (or resolve at paint).
- [x] **Task 2.8 — disabled dim (G3):** `VisualTreeRenderer.cs:60-66` 0.5 → `Tokens.DisabledOpacity`; delete the
  per-control disabled recolor branches — Button.cs:136-142, ToggleSwitch.cs:156-178, NumberInput.cs:137-141,
  PasswordInput.cs:134-139, InputOTP.cs:175 (TI-7), TreeView disabled `Surface2` + DataGrid `Enabled ? … : Surface3`
  (D-1), RatingGroup (DR-19) — with **no border swap** (G3: the dim already reads as `BorderSubtle`); fixes A-23
  (disabled ON switch keeps its accent under the dim). Gate: `rg -n "!Enabled|Enabled \?"
  src/Darkraise.Win32UI/Controls` reviewed to zero recolor-branch hits (hit-blocking guards stay). Visual check both
  themes.
- [x] Phase gate: suite green; grep gates per token; capture pass. One commit per task.

---

## Phase 3 — Selection, marker, and semantic-recipe conformance

Converts every selected/current/open treatment to §2/§3.4 (`SelectionFill` + hover-beneath; solid Primary only for
committed binary values; marker = border/underline/bordered-disc, cross-fade only). Deps: Phase 1. Full recipes in
each finding.

- [x] **Task 3.1 — list/option rows:** ComboBox.cs:387 (S-1: SelectionFill + `Foreground` text + trailing
  right-aligned 16px `Primary` check glyph at `SpacingSm` inset + hover paints neutral step *beneath*),
  ListBox.cs:246 (S-2 — and un-bake the on-color
  assumption from its item-template API), MultiSelect (S-3: checked rows get SelectionFill; S-4: check glyph
  `Primary.Foreground` not raw white — §M H1), TimePicker dropdown rows (DR-25), CascadeSelect columns inherit via
  ComboBox until the Phase 7 rebuild.
- [x] **Task 3.2 — data surfaces:** `DataGrid.Selection.cs:163` + `TreeView.cs:250` lerps → `SelectionFill` with
  hover-beneath (D-1, §M H2/H3); fix TreeView multi-select painting only the primary node (D-2, TreeView.cs:238 —
  paint every `SelectedNodes` member); apply the **G9** decision to the selection column — today it suppresses the
  row fill and hijacks selection-as-checked (D-3), so without G9 the new `SelectionFill` never paints while the
  column is enabled and the keyboard cursor is invisible.
- [x] **Task 3.3 — navigation markers (§2):** SidebarItem active = SelectionFill + 1px `Primary` border +
  `Foreground`-600 label + `Primary` icon (ON-2 — today Surface2 + Primary label); MenuBar open item → SelectionFill
  (ON-1, Menu.cs:58); Pagination current page → SelectionFill (ON-3 + weight fix); TabPosition.Left → delete the 2px
  side-rail, use border+fill nav-row recipe (ON-4); top-tab underline stays 2px `Primary` static, verify cross-fade
  only.
- [x] **Task 3.4 — Steps marker (SF-2):** current = 1px `Primary` bordered disc + `Primary` number; done = solid
  `Primary` disc + check; connectors `Primary`/`Border`; 1px strokes; cross-fade.
- [x] **Task 3.5 — feedback recipes:** NotificationCard — remove the 4px stripe (SF-1); Alert — leading semantic icon
  + subtle fill (base@14%) + neutral title (SF-3); Banner — square docked strip, subtle fill, neutral text (SF-5);
  Avatar default → `Surface3` fill + `Foreground` initials + 1px `Border`, identity variant = hash →
  `ChartColors[i]` subtle recipe (SF-4); Highlight/attention-flash uses `HighlightFill`.
- [x] **Task 3.6 — shell tint recipes:** ModalDialog variant = icon-only tint (MS-5); WindowDialog TintedCaption =
  14% subtle over `SurfaceHeader`, opt-in not auto (MS-9); AccentTitleBar = `Primary`@14% over `SurfaceHeader`,
  inactive drops the tint (MS-11); Window.cs:456 light-caption blend stops using raw white (§M M23).
- [x] **Task 3.7 — input wells:** all text-input/date/search wells fill `SurfaceSunken` (TI-2) — with the Phase 1
  ladder fix this now reads recessed in both themes.
- [x] **Task 3.8 — CodeDisplay chrome + syntax onto tokens (C-2, C-3, C-5 visual half):** define the code.md
  `SyntaxTokens` group as the **fixed per-mode reference table** (8 hues; `Variable = Foreground`;
  `Invalid = Destructive.Base`; accent presets do NOT alter them — code.md gives hexes, not a derivation formula),
  assigned in `RebuildTokens` by theme mode; editor chrome (gutter/current-line/selection@25%/occurrence/guides)
  resolves from existing system tokens per code.md, not new members; swap `SyntaxTheme` to consume it; intelligence
  popups adopt `SurfaceOverlay` + `Border` + Raise 2 + `RadiusLg`; gutter separator visible (07-02 #32,
  `BorderSubtle` → `Border`).
- [x] **Task 3.9 — contrast stragglers from §M:** Divider stroke on overlay parents (#9), ToolBar hairline (#44),
  Chart tooltip fill == chart bg (#21), scrollbar hover-track collision (#8).
- [x] **Task 3.10 — binary + misc accent recipes:** Toggle checked hover/pressed + rest glyph color per actions.md
  (A-19); ToggleSwitch track/thumb/on-hover recipe (A-22); RatingGroup stars fill `Primary`, not Warning amber
  (DR-17); `Box.Accent` resolves the §3.4 Primary-14% treatment instead of neutral `Surface2` (CL-1, 07-10 spec
  backlog); Carousel dots move below the viewport on tokens instead of hardcoded scrim/white overlays (CL-18 — the
  cross-fade half is Task 5.6).
- [x] Phase gate: RecordingDrawingContext tests per converted control asserting the exact fill
  (`Tokens.SelectionFill`) + marker geometry; capture pass both themes; per-task commits.

---

## Phase 4 — Keyboard, focus, and dismissal contract (§10)

Framework seams first, then per-control wiring. Independent of Phases 1–3. Files:
`Core/InputRouter.cs`, `Core/FocusManager.cs`, `Controls/Control.cs`, then controls.

**Task 4.1 — Key bubbling + handled flag + native-EDIT forwarding (MS-2, TI-1 seam)**

- [x] `Control.OnKeyDown` gains a handled contract (return bool or `KeyEventArgs.Handled`); `InputRouter.HandleKeyDown`
  (`:171`) walks `FocusedControl` → ancestors until handled. Failing test: child **Button** focused inside
  ModalDialog, Esc reaches the dialog.
- [x] The native-EDIT bypass: while a TextBox/Textarea is focused, OS keyboard focus sits on the EDIT HWND and the
  Window's WndProc — hence `InputRouter` — never sees the key. Extend `TextBox.EditSubclassProc` (TextBox.cs:31-58;
  Textarea's subclass likewise) to forward unhandled non-editing keys (VK_ESCAPE now; VK_TAB for Task 4.5) into the
  owner window's `InputRouter.HandleKeyDown` bubbling path; popover-hosted EDITs forward to the popup's owner-window
  router. Second failing test: TextBox focused inside ModalDialog, Esc still reaches the dialog.
- [x] Commit `feat(win32ui): bubble unhandled keys up the tree; forward from EDIT hosts`.

**Task 4.2 — Focus scopes / modal trap (MS-1)**

- [x] `InputRouter.PushFocusScope(Control)/PopFocusScope()`; Tab passes the top scope as `root` to
  `FocusManager.GetNextFocusable` (already root-scoped, `InputRouter.cs:164` just always passes `_window`).
  ModalDialog/Drawer/Sheet/WindowDialog-overlay push on open, pop on close; initial focus = first focusable in scope;
  closing restores the pre-open focused control.
- [x] Tests: Tab cycles within an open modal only; Shift+Tab wraps; close restores focus.

**Task 4.3 — Esc dismissal chain (ON-5)**

- [x] Overlays register in an open-overlay stack **scoped by owner window** — `Popover._openPopovers` (Popover.cs:19)
  is today a process-global static, so either filter by owner or replace with per-window stacks (WindowDialog-owned
  windows each route their own Esc chain); add MenuPopup chains. `InputRouter` checks VK_ESCAPE against the stack top
  **before** normal dispatch, and EDIT-hosted overlays receive Esc via the Task 4.1 forwarding (overlays are
  `WS_EX_NOACTIVATE` and never see keys themselves — Popover.cs:1016 Esc branch is dead; delete it); close top,
  swallow, focus returns to trigger. Second Esc closes the next.
- [x] Tests: nested popover→menu chain closes one per Esc; focus lands on the trigger each time.

**Task 4.4 — Activation synthesis (A-2, S-7)**

- [x] Base opt-in, **per key** (`ActivatesOnSpace` / `ActivatesOnEnter`, or one enum): Enter fires `OnClick` on
  key-down; Space arms on key-down, fires on key-up, Esc disarms (shows pressed state while armed). Wire
  Button/Toggle/ToggleSwitch to both (+ VK_LEFT→off / VK_RIGHT→on on the switch), CheckBox to **Space only**
  (selection.md: Enter submits, never toggles), Card-selectable, Collapsible/Accordion headers (CL-12 — focusable
  header rows at their spec heights: Collapsible `Cell`, Accordion `CellLg` — with the §6 states).
- [x] Tests per control: focus + Space/Enter changes state; Esc cancels an armed Space.

**Task 4.5 — Composite navigation**

- [x] RadioGroup roving tab stop: one Tab stop, arrows move+select, wrap (S-6). SegmentedControl: arrows move
  selection (S-8). ButtonGroup: Left/Right move focus between segments (A-2/A-17 keyboard half).
- [x] Menu family (ON-7): shared keyboard-highlight controller on `MenuItemsView`/`MenuPopup` (index, wrap, Home/End,
  type-ahead buffer, Right/Left submenu, Enter activates) driven by forwarded keys from the owner window (the Task
  4.3 routing); `Menu` gets Alt/F10 entry + Left/Right across items + Down-to-open; ContextMenu gets Shift+F10/Menu-key
  invocation at the focused control.
- [x] Sliders + rating (DR-3/DR-14/DR-18): focusable; arrows step (`Shift` = large step), Home/End = min/max;
  RatingGroup arrows move rating. ScrollViewer (CL-22): focusable scroll host — arrows/PageUp/PageDown/Home/End.
- [x] Tab inside EDIT hosts (TI-1): TextBox/Textarea forward Tab to the focus manager unless the control opts into
  literal tabs (`WantsTabKey` already exists for editors); Textarea stops inserting literal tabs by default.
- [x] Phase gate: §10 checklist demo page (a keyboard-walk screen); wheel-scroll hover refresh fixes ride along
  (§M #7/#29/#39: re-hit-test after wheel scroll in ScrollViewer/ListBox/Window); menu hover-clear on miss (§M #14),
  Popover hovered-child clear on close (§M #15).

---

## Phase 5 — Motion conformance (§7)

One engine seam + per-overlay constants. Independent; consumes Task 1.2's duration constants.

- [x] **Task 5.1 — state-tempo seam (M-28, A-3):** `Control.InvalidateBoxStyle` passes a `StateChangeKind`
  (HoverIn/HoverOut/PressIn/PressOut/Toggle) → durations 90/140/0/90/150 through `TransitionEngine.Start`; add the
  §7 beziers (entrance (0.16,1,0.3,1), movement (0.45,0,0.55,1)) and replace the lone Tailwind-approx curve.
- [x] **Task 5.2 — overlay durations (M-29):** Popover 180/110 (was 150/**120**), ModalDialog 240/145 (was 150/120),
  Toast 240/145 with exit ease-in, Drawer 240/145, **Sheet overrides 320/~190** (§7 large surface — `Sheet : Drawer`
  would silently inherit 240 otherwise), HoverCard 180/110, NotificationBanner 180/110 (decision: treated as an
  inserted notification row per §7 Unfold, not toast-kin — M-29 left it either/or), Collapsible/Accordion Unfold
  180/110, `OverlayMotion` default 180 + accelerate-on-exit; MenuPopup gains its missing §7 Pop entrance 180/110
  (ON-8 — it presents instantly today); CodeDisplay intelligence popups (completion, hover, signature, code-action,
  symbol picker, diff peek) gain Pop 150/90 per code.md (C-5 motion half; re-filter re-renders without animation);
  ScrollbarPainter hover fade 120 → 90 in / 140 out (ScrollbarPainter.cs:28 — CL-23's motion slice, without which
  the gate below cannot pass). Grep gate: no `120` in duration positions.
- [x] **Task 5.3 — reduced motion (M-27):** import `SystemParametersInfo(SPI_GETCLIENTAREAANIMATION)`; cache + refresh
  on `WM_SETTINGCHANGE`; when off, all §7 durations resolve 0, applying each control's spec reduced-motion row
  rather than a blanket progress exemption: Spinner/CircularProgressBar keep looping (never freeze mid-arc; optional
  three-dot degrade), indeterminate ProgressBar drops to a 2000ms slow sweep, Skeleton **freezes at 0.8 opacity**
  (status.md), Animate per-preset degradations (media-motion.md).
- [x] **Task 5.4 — time-based state anims (M-31):** ToggleSwitch/CheckBox/RadioButton use elapsed-ms (150ms state
  tempo), not per-tick fractions.
- [x] **Task 5.5 — idle ticks (M-2, M-26):** CountdownTimer unregisters from `FrameScheduler` when paused/elapsed;
  Marquee when off-screen/stopped; add a debug assertion or counter test that idle demo = zero continuous
  registrations (§11 "must stop when idle").
- [x] **Task 5.6 — engine stragglers:** TransitionEngine carries `BackgroundGradient` through tweens (M-30, §M #4/#5
  — also add it to `BoxStyle.Equals/GetHashCode`); Carousel active-dot cross-fades instead of the width+position
  morph (CL-17).
- [x] Phase gate: motion inventory grep (all `TimeSpan.FromMilliseconds`/duration fields on the scale or
  `[ThemeExempt]`-annotated by Phase 8); manual feel pass in the demo. (Gate 2026-07-13: the inventory's 9
  off-scale pre-existing stragglers — Sidebar/DockPane/Swap/Transition/RatingGroup×2/Chart×3, + TabControl
  tempo — ledger'd by name for Phase 8.2 fix-or-exempt per the fable review; manual feel pass = user's,
  outstanding.)

---

## Phase 6 — Layout & render contract (§13)

- [x] **Task 6.1 — unbounded-measure guards (CL-7):** copy the Divider guard
  (`available < int.MaxValue/2 ? available : content-derived fallback`) into: FlowLayout.cs:62/:126,
  UniformGridLayout.cs:77, Grid.cs:121, ScrollViewer.cs:441 (width branch), Resizable.cs:257-259, DockPane.cs:401,
  GridLayout star sizing (:127-134, plus the float→int overflow); add a StackLayout debug assert (child desired <
  int.MaxValue/2). Tests: each control measured at `int.MaxValue` reports finite content size; horizontal-Stack
  regression test.
- [x] **Task 6.2 — per-container Overflow (CL-5):** public `Overflow { Visible (default), Hidden }` on
  Panel/Box/ContainerControl mapping to `BoxStyle.ClipChildren`, clipping to the border-inset padding box;
  `VisualTreeRenderer` emits the container's own shadow/halo (ink) **before** pushing the child clip layer — the
  §13.2 ink-vs-layout split. `Scroll` stays ScrollViewer's job (§13.4). Tests: clipped Panel still shows its own
  shadow; child Card shadow inside a clipping ancestor is removed.
- [x] **Task 6.3 — gap ladders + defaults (CL-3/CL-4):** `ResolveGap` reads `Tokens.Spacing*` (Md/Lg/Xl → 12/16/24);
  Stack default `Density` (12 after Task 1.6's `StackGap = 12`), Inline default `Sm` (8), Grid default 12 + add
  `GridGap.Density`; rebuild layouts on `OnThemeChanged` so density switches re-resolve. Also `Box.ResolveSpacing`
  8/16/24/32 → the §5 ladder 8/12/16/24 (07-10 spec backlog item).
- [x] **Task 6.4 — text overflow (§13.3):** call the wired-but-dormant DirectWrite ellipsis
  (`CreateEllipsisTrimmingSign`/`SetTrimming`) for fixed-width labels (default per §13.3), `Label.Wrap` verified;
  single-line default stays clip.
- [x] **Task 6.5 — universal Min/Max + safe alignment:** `MinWidth/MaxWidth/MinHeight/MaxHeight` on `Control`, clamped
  after resolve with **min winning**; migrate bespoke `Popover.MaxWidth/Height`, `Center.MinHeight`. StackLayout
  Center/End alignment clamps offsets ≥ start (CL-8 safe-alignment fallback).
- [x] **Task 6.6 — hug honesty (no review ID — plan-added §13.1 conformance, the leaf-control sibling of CL-7):**
  `MeasureOverride` returning `available.Width` unconditionally at Stat.cs:197 and SidebarItem.cs:168-176, plus a
  grep sweep for `available.Width` returns across `Controls/**` MeasureOverrides → return content size when measured
  unbounded (§13.1 hug = max-content); fixes the KPI-row overlap gotcha.
- [x] **Task 6.7 — stubs + seams (G7, §M #40/#41):** `[Obsolete]` on `Stack.Wrap`/`Grid.Responsive` (default
  `false`); GridLayout star rounding uses accumulated-edge math (1px seams); StackLayout offers cross extent minus
  child margins. Deferred, recorded in known-limitations: min-content reporting, shrink, measure cache, shared
  breakpoint helper (§13.7).
- [x] Phase gate: suite green + demo capture (layout diffs reviewed deliberately — gap defaults change page rhythm).
  (Gate 2026-07-13: the capture step CAUGHT a live-path stack-overflow regression — Card's 6.3 theme hook ordered
  RequestHostLayout before the base theme-stamp commit, recursing through Transition.EnsureChildTree; fixed f0fcfbe
  with a cycle regression test. Gap-rhythm review accepted; fable "ready to merge — with fixes" → wave 01d5a8d.)

---

## Phase 7 — Structural control rebuilds

Each item is spec'd behavior that does not structurally exist. **Each gets its own
`docs/superpowers/specs/2026-MM-DD-<name>-design.md` + plan** (house pattern); this phase defines scope, order, and
acceptance. Order chosen so shared seams land first. All depend on Phases 1/3/4.

- [x] **7.1 ButtonGroup (A-17, M):** fused segments — shared 1px borders (no doubling), per-corner radius on the
  ends, hover z-bump, arrow-key focus movement (Task 4.5 seam). AC: actions.md ButtonGroup section, demo variants.
- [x] **7.2 Button size ramp (A-7, S/M):** `ButtonSize {Sm 24, Md 32, Lg 40}` on `Cell*` tokens + 64px min text width;
  builder `Size()`; demo row.
- [x] **7.3 NumberInput interaction model (TI-4, M):** typed keyboard (arrows step, Shift-arrows big-step, wheel,
  auto-repeat on chevrons, clamp/commit rules, Invalid state per §6). AC: text-input.md NumberInput section.
- [x] **7.4 TagsInput (TI-3, L):** real chip well — wrap, Backspace chip removal, paste-split on separators, chip
  close targets, overflow, Flat inner TextBox (kills the double border, §M #11). AC: text-input.md TagsInput + catalog
  row.
- [x] **7.5 Masked date/time segments (DR-22/DR-23/DR-24, L):** shared segment-field engine (focusable segments,
  per-segment arrows/typing, `SelectionFill` active segment, no free text) consumed by DateInput + TimePicker;
  DatePicker becomes typing-first with the popover as accelerator (opens on chevron/F4/**Alt+Down** only — plain
  Up/Down increments the active segment per date-time.md, so bare Down must not open); fix the deliberate focus drop
  on close (DR-24). AC: date-time.md anatomy + keyboard tables.
- [x] **7.6 Calendar range mode (DR-33, L):** `SelectionMode {Single, Range}`; range interior = `SelectionFill`, ends
  = solid recipe; keyboard per date-time.md; "Today" navigates without committing (DR-35 — update the test that
  encodes the wrong behavior). Include the year/decade Min/Max + hover-vs-today fixes (§M #26/#27).
- [x] **7.7 CascadeSelect drill-in (S-5, L):** single trigger + one drill-in panel (breadcrumb header, per-level
  lists, any-node selection) replacing the N-ComboBox row. AC: selection.md CascadeSelect section.
- [x] **7.8 AlertDialog real control (MS-3, M):** badge + consequences + Cancel-first focus + verb confirm +
  `Dismissible=false` defaults + optional type-to-confirm. AC: modals.md AlertDialog section.
- [x] **7.9 CodeDisplay find/replace bar (C-4, L):** floating in-editor bar per code.md (find/replace fields, count,
  case/word/regex toggles, F3/Shift+F3/Ctrl+H, Esc layering with Task 4.3). Uses `HighlightFill` matches.
- [x] **7.10 AngleSlider anatomy + vertical Slider (DR-12/DR-13, G6, M):** 12-o'clock zero, sweep fill, recessed ring,
  center readout, origin notch; `Slider.Orientation {Horizontal, Vertical}` sharing the track/thumb painters +
  keyboard from Task 4.5; absorbs 07-02 #12 (Diamond-thumb `ResetTransform` detaches under render transforms,
  Slider.cs:171).
- [x] **7.11 HoverCard grace + Tooltip delays (ON-6, S):** 300ms close grace, enter-card-cancels-close, per
  overlays.md open/close delay table.

---

## Phase 8 — Enforcement, cleanup sweeps, and demo/test completion

- [x] **Task 8.1 — baseline grep test now (T-9 stopgap, S):** frozen-count test over `Controls/**`+`Builder/**` for
  literal patterns (colors, `"Consolas"`-class font strings, duration ints, weight ints, 10f sizes) — count can only
  go down. Land this the same week Phase 2 starts; it prevents regression while the analyzer is built.
- [x] **Task 8.2 — DONE 2026-07-17 (8.2a analyzer@warn 091e646..f9181a8 baseline 401; 8.2b burn-down 400→0 via triage workflow + 2 waves e413ec4..e8947ed; severity ERROR + flip-bites probe verified twice; LiteralBaselineTests retired) — DRUI020 analyzer (T-9, L):** `DiagnosticAnalyzer` in `Darkraise.Win32UI.Generators` scoped to
  `Controls/**` + `Builder/**`: integer-literal colors, string font families, numeric literals in
  radius/padding/gap/weight/size/**duration** positions; `[ThemeExempt("reason")]` attribute in Darkraise.Win32UI
  (legit exceptions: 1px hairline, 0.5 snap, focus geometry, gradient/premultiply math, transparent endpoints).
  Roll out warn → fix/exempt remaining sites (incl. the "~40 constructor gaps" class) → error.
- [x] **Task 8.3 — §6 state-matrix sweeps — COMPLETE 2026-07-15** (all four waves reviewed; suite 6,278/0/1; DRUI020 400):** passes driven by the review's P2 lists —
  hover/press = **one visible step above the control's ACTUAL host surface** per design-system.md §3.1 (Surface1 base /
  Surface2 raised / Surface3 overlay), focus-visible on every focusable, Invalid where spec'd, Busy per catalog rows.
  Split by **axis, not category** (the axes cut across categories; a category split would put the same seam in three
  agents' hands). Cite finding IDs in commits.
  - [x] **Wave 0 (blocking, seams first) — DONE 2026-07-14** (`89fdb90..a134eb4`, 7 commits; fable implementer +
    opus review + 1 fix round; suite 6,112/1/0; DRUI020 unchanged at 401). Landed: the host-surface resolution seam
    (`Control.ProvidedSurface`/`HostSurface`/`HostSurfaceOverride` + `Tokens.HoverStepFor`/`PressStepFor` in
    `Controls/SurfaceStepping.cs`); the sticky `IsFocusVisible` reconcile (**two layers** — `HandleMouseDown`'s guard
    skipped `SetFocus` entirely for an already-focused target, so the `SetFocus` fix alone would have fixed nothing);
    the `BusySpinner` hoist; `HasError` ratified (no interface — 9 sites, 3 bases, zero polymorphic consumers).
    Reference conversions: `Button` + `ToggleSwitch` ONLY. Spec: `docs/superpowers/specs/2026-07-14-host-surface-seam-design.md`.
  - **Wave 1 — run SEQUENTIALLY, not in parallel** (1a → 1b → 1c). Parallel agents editing one shared file lose each
    other's updates, 1a/1b both touch `Button.cs`/`Swap.cs`/`ToggleSwitch.cs`/`Carousel.cs`, and three agents cannot
    share one git index. ~32 findings total makes sequential cheap.
    - [x] **1a — DONE 2026-07-15** (`ace0543..f65e7c1` incl. crash-recovery finisher; opus APPROVED zero blockers) (a)+(b) host-relative hover/press (12 findings) — also: stamp the 6 detached hosts with `HostSurfaceOverride`;
      fold `OnOverlay` into the seam (delete `ThemeSwitcher.cs:37`); add CheckBox's base-host hover case (omitted in
      Wave 0 so it wouldn't pin the hardcode) expecting `Surface2`; remove CheckBox's now-false workaround comment.
    - [x] **1b — DONE 2026-07-15** (`2662222..fa937ac`, 16 commits; opus APPROVED; Chart crosshair minor fixed) (c) focus-visible + keyboard-dead focusables — use the EXISTING central ring pass; includes the
      hand-painted modal close-X (ModalDialog.cs:573/:601) and the `InputRouter.cs:402` ring-less focus-restore Wave 0
      deferred here.
    - [x] **1c — DONE 2026-07-15** (`76b1fef..2f4f684`, 13 commits; opus APPROVED WITH FIXES, both fixed incl. the D-6 ALL-CAPS cross-wave carry-over) (d)+(e) Invalid (`HasError`) + Busy.
    - **NAMED OPEN TICKET → 8.4 rider: D-7 DataGrid keyboard gaps** (review:3364; data.md:85 Ctrl+Up header-row sort model, PageUp/Down, Ctrl+A — fully absent from DataGrid.OnKeyDown, no owner until now; the 1a deferral's "keyboard-sort half" phrasing maps onto D-7's header-sort-access bullet).
  - ★ **OPEN DECISION (user) — settle before Wave 1 sweeps overlay controls:** **11 of 12 palettes author light-mode
    `BorderHover` IDENTICAL to `Surface3`** (controller-verified: Slate sets both to `(203,213,225)`,
    ThemeManager.cs:559/:563), so §171-172's top-of-ladder press **collapses into its hover — no press feedback on
    overlay hosts in light mode**. Pre-existing (Button hardcoded that pair pre-seam), same class as the fixed
    "Border == Surface3 dark" collision. NOT fixed: it moves a palette token. Pinned by
    `SurfaceStepVisibilityTests.Light_TopOfLadderPress_CollidesWithHover_KnownPaletteDefect` (asserts exactly 11,
    Neutral excluded) — fix the palette and that test fails and names the exception to remove.
  - **Contract correction (2026-07-14):** this task's earlier wording said *"hover on overlay hosts = `Surface3`
    everywhere"* — that **inverts the contract**. `Surface3` is *already* hardcoded host-blind at ~41 sites across 28
    files, and that IS the bug (S-23, review:1683: *"The control has no host-surface knowledge, which is the real
    gap."*). Hover is host-RELATIVE: design-system.md:73 — *"a hover fill must be at least one **visible** step above
    **its host surface**. On `SurfaceOverlay` hosts that means `Surface3`"* — Surface3 is the OVERLAY case, not the
    universal answer. Controller-verified blast radius: 98 `Surface3` refs across 39 files (most legitimate — a control
    that genuinely IS an overlay should use it); the host-blind hover/press subset is the ~30-40 to triage.
    Evidence the seam is load-bearing: Phase 3 fixed Toggle to the base-host recipe
    (Surface1/Surface2) while Button still hardcodes the overlay recipe (Surface3/BorderHover, Button.cs:355-360) —
    two controls, two opposite host guesses, both host-blind.
  - **Strike (already landed, do NOT re-fix):** A-13 (Button Busy, a73c630) · DR-15 (7.10, ecc0530) · A-18 · A-19 ·
    ON-19 hover half (pressed half still open) · MS-16 AlertDialog half (base `ModalDialog` + `WindowDialog` still open).
  - **Stale premises (verify before acting):** MS-30 claims *"VisualTreeRenderer has no central ring pass"* — it HAS
    one (VisualTreeRenderer.cs:195 → `PaintFocusRing` :430-468, driven by `BoxStyle.FocusRing`). The real gap is only
    the hand-painted modal close-X (ModalDialog.cs:573/:601). **Do not build a "central ring pass."** D-6 partly stale.
    S-18's *"shared Invalid flag"* sketch is stale naming — the property already exists as `HasError`; following the
    sketch literally would fork the API.
- [x] **Task 8.4 — DONE 2026-07-15 (4e81a52..24c0707, opus APPROVED; D-7 residue = named ticket riding 8.5/8.7) —  — invalidation-hygiene sweep:** bare auto-properties that must `Invalidate`/`RequestHostLayout`
  (§M #10/#22/#23/#30/#31 + agents' P2 lists — Alert.Title, Icon.IconSize, Calendar props, DatePicker.Format,
  AppShell.Show* after Bind).
- [x] **Task 8.5 — DONE 2026-07-16 (all 14 findings: #43=78e2853; 8.5a 78e2853..88cc17a opus APPROVED; 8.5b 120a2cb..347296c opus APPROVED WITH FIXES landed; #17=6efd1bf; #35 already fixed by a4c80f6) — perf/graphics leftovers (§M):** ImageView per-paint bitmap re-upload (#45 — cache the D2D bitmap
  keyed on ImageData), Menu per-call DWriteTextMeasurer (#3), MenuPopup DWM border re-push on theme change (#17),
  Combo/MultiSelect scroll-to-selection every open (#18), TreeView F2 rect with checkboxes (#20), DataGrid selection
  outline rounded clip (#19), Popover reopen re-subscribe (#16), SetClipPath/non-uniform-radius degradations
  (#1/#2 — document as [ThemeExempt]-style known limitation if not fixed), SVG arc-flag parsing (#43), inset-shadow
  clip radius (#6), ThemeSettings swatch hover overdraw (#35), CodeDisplay occurrence-highlight inlay shift (#33) +
  box-selection point mapping through folds/wrap/code-lens (#34).
- [x] **Task 8.6 — DONE 2026-07-16 (8.6a gallery 861a65b; keyboard-walk pre-existed 2e94c53; 8.6b cleanup d8a7164..1438bf0; 8.6c coverage ea7e5cd..c4d3006; consolidated opus review APPROVED zero blockers — which also cleared the HWND guard, GUI harness, and detach-leak fix 5301b1c) — demo completion:** token-gallery page mirroring the mockup's "Theme tokens" section (Tier-1 +
  Tier-2 live specimens, both themes); keyboard-walk page (Phase 4); per-control variant/state rows the agents
  flagged missing (each findings file's "Demo/test gaps" section).
- [x] **Task 8.7 — DONE 2026-07-17 (8.7a all 5 gates PASS incl. AOT publish launching + 208 clean captures; 8.7b 8-item docs pass; 8.7c triage execution incl. stale-theme confirmed closed by 91f72fa; final fix round; roadmap-close opus review APPROVED, completeness judgment: every gate evidenced) — final verification:** full suite green; AOT publish of the demo; both-theme capture set reviewed;
  re-run the review's grep gates; update known-limitations.md (remove what Phases 4–6 fixed); CHANGELOG entry.

---

## Appendix A — What this plan deliberately does NOT change

- **A11y/UIA and IME in custom editors** — documented 1.0 limitations (known-limitations.md §1–§2); out of scope.
- **Fold candidates** (VirtualizedDropdownMenu→DropdownMenu, Sheet→Drawer, NotificationBanner→Toast,
  HoverCard→Tooltip, Swap→Toggle, Marquee removal) — future-major direction per catalog §"Set rationalization";
  1.0 keeps the classes.
- **min-content measurement, flex shrink, DesiredSize/measure cache, shared breakpoint helper** — §13 [gap]s
  recorded in known-limitations (Task 0.1); revisit after 1.0.
- **Mica/backdrop composition** — previously reversed (darkmem: DComp+DWMSBT dead end); not reopened.

## Appendix B — Proposed controls (separate spec+plan each, not in this roadmap)

From the catalog's "Proposed / not yet built": SplitButton, Breadcrumb (public — only the file-dialog-internal
`BreadcrumbBar` exists), CommandPalette, SettingRow, EmptyState, RangeSlider (pairs with 7.10's vertical Slider
work), HotkeyInput, FilterChip. Recommended first three by demand: SettingRow, EmptyState, SplitButton.

## Appendix C — Prior-audit absorption map

| Open backlog | Absorbed by |
|---|---|
| 2026-07-08 token audit: H1–H9 | Tasks 2.1 (H4–H9), 3.1 (H1), 3.2 (H2/H3) |
| M1–M23 | Tasks 2.3 (M1–M3), 2.6 (M4–M16, M22), 2.2 (M21 radius), 2.6 frozen-32 (M17–M20), 3.6 (M23) |
| L1–L21 | Tasks 2.2 (L1–L4, L6–L7), 2.5 (L5, L21), 2.6 (L8–L15), 2.7 (L16–L20), 8.2 (L12 class) |
| Missing tokens (8 + 3 constants) | Tasks 1.1–1.3 (`FontFamilyMono` in Task 1.2) |
| Sign-off T1/T2/T3/T4/T7 | Tasks 3.1–3.2 + 3.6 + 3.10 (T1 sites; the ScrollbarPainter.cs:315-316 hover lerp → Task 8.2 fix-or-exempt), 1.7 (T2/T3 prune), 1.7 contrast tests (T4), 1.6 invariant test (T7) |
| 2026-07-02 lows still open (42) | #36/#37/#38 → Phase 1; #8/#9/#21/#28/#32/#44 → Phase 3; #7/#14/#15/#29/#39 → Phase 4; #4/#5 → Phase 5; #40/#41/#42 → Phase 6; #11/#12/#26/#27 → Phase 7 (#12 → 7.10); #1/#2/#3/#6/#10/#16/#17/#18/#19/#20/#22/#23/#30/#31/#33/#34/#35/#43/#45 → Phase 8 |

## Appendix D — Release operations (outside code scope, tracked here so they aren't lost)

- [ ] Commit the working-tree docs: the `docs/win32ui/*` modifications plus the untracked 2026-07-10 review. The
  plan file sits under the gitignored `docs/superpowers/` (`.gitignore:377`; only 5 historical spec/plan files were
  ever force-added) — `git add -f` it or amend `.gitignore`, and make the same call for the other ~40 ignored
  specs/plans. The branch itself is already pushed (origin at `d6922c4`, 2026-07-10) — keep pushing after each
  phase; the real data-loss exposure today is the uncommitted docs and the ignored plan, not unpushed commits.
- [ ] Merge to `master` + tag once Phases 1–3 land (the visual identity change is the natural release boundary).
- [ ] Manual validation matrix: high-DPI / mixed-DPI monitors, Windows 10 fallback chrome (automated tests run at
  96 DPI only).

## Self-review notes

- Tasks name exact files (with current line anchors from the review) and finding IDs where one exists (Tasks 4.4,
  5.4, and 6.6 carry spec-derived or plan-added work without a review ID); recipes live in the cited spec sections
  rather than being restated, per DRY — the review doc and specs are tracked in-repo, while this plan file itself
  sits under the gitignored `docs/superpowers/` until force-added (Appendix D).
- Type-consistency: token names introduced in Phase 1 (`SelectionFill`, `SubtleHoverFill`, `OnColorHoverOverlay`,
  `HighlightFill`, `AccentBorderFor(ColorSet)`, `FontFamilyMono`, `DisabledOpacity`, `FocusHaloAlpha/Width`,
  `FontSizeCaption…Display`, `FontWeightDisplay`, `MotionMicroMs…`) are the names consumed by Phases 2–8 verbatim.
- Known intentional visual changes: G1 palette restyle, G2 13px body, Phase 6 gap defaults — each lands with its
  updated pinned tests and a deliberate capture review, never silently.

## Plan-review ledger (2026-07-10)

Adversarially re-reviewed the same day by two independent reviewer agents (phases 0–3 + appendices; phases 4–8) plus
a mechanical P0/P1-coverage pass: **28 findings (1 Blocker / 12 Major / 15 Minor), all fixed in place.** Headline
corrections now reflected above: the surface-invariant test is mode-aware (light §3.1 legitimately has
`SurfaceRaised == SurfaceOverlay == #FFFFFF`); G3 resolved as a pure 45% dim with **no** border swap (the renderer
opacity layer wraps the border — a swap would double-dim it to invisibility); `HighlightFill` pinned at 14% (α36)
per code.md/feedback.md, not the legacy α60; `SyntaxTokens` is a fixed per-mode reference table (code.md has no
derivation formula); legacy font aliases mapped explicitly (Lg→Title 16, Xl→Heading 20); gate G9 added for the
DataGrid selection column's fill suppression (D-3); Task 4.1 gained the native-EDIT key-forwarding seam (an EDIT
HWND owns OS focus, so `InputRouter` never sees Esc/Tab — bubbling alone cannot fix TextBox-hosted cases); the Esc
overlay stack is owner-window-scoped (`_openPopovers` is a process-global static today); Task 5.2 gained Sheet
320/~190, the MenuPopup Pop entrance (ON-8), CodeDisplay popup Pop 150/90 (C-5 motion half), and the ScrollbarPainter
120ms fade; reduced motion follows each control's spec row (Skeleton freezes at 0.8 opacity, indeterminate
ProgressBar drops to a 2000ms sweep); Appendix D corrected — the branch is already pushed (origin `d6922c4`), the
real exposure is the uncommitted docs and this gitignored plan; prior-audit items #12/#33/#34 re-absorbed.
