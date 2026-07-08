# Win32UI design sign-off review — 2026-07-07

Comprehensive pre-sign-off audit of the Win32UI **design guidelines** (`design-system.md`, the 16 category
specs, `controls-catalog.md`, and the developer guides) and the **design-system mockup** (the browsable
artifact assembled from `docs/ux`-style fragments).

## Method

- **Mechanical checks:** control-coverage cross-check (catalog names vs spec `##` headers), token/link
  integrity, count reconciliation, encoding/corruption scan.
- **Six parallel doc auditors** (one per: design-system contract, catalog integrity, token/metric
  consistency, and three spec-quality batches + guides), each required to cite `file:line` evidence.
- **Personal verification** of every major finding by reading the cited source, plus a WCAG contrast
  computation for the accessibility claim.
- **Visual passes** on the mockup: the recent 97-block "in-context" sweep and specimen-regression pass
  (both themes) plus a foundation/catalog confirmation for this review.

## Verdict

**Not ready to sign off yet.** The core is strong — the design language is coherent, dark-first, D2D-bounded,
and the specs are unusually thorough — but there are **8 major items** (real contradictions in the contract,
cross-spec metric conflicts, and doc/mockup sync gaps) plus two self-introduced fixes in the just-added
controls, and a batch of minors. None require rework; almost all are localized edits. Resolve the majors +
self-introduced items, batch the minors, and the design is sign-off-ready.

## What is already solid

- Control coverage is complete: every built control has a spec (GridPanel is the one exception — see m8).
- The `98 controls` count reconciles (107 catalog rows − 9 proposals = 98 in the main tables).
- No encoding corruption; all relative doc links resolve.
- Token vocabulary, radius/spacing/elevation scales, and `Cell/CellSm/CellLg` metrics are used consistently
  in shipping controls — no invented surface/color/border tokens, no wrong control-height values.
- Guides (`getting-started`, `extending-controls`, both READMEs) reference real APIs/tokens — auditor
  confirmed `AppShellViewModel`, `View.ThemeSettings`, `DramlView.*`, the worked Chip example tokens, and the
  "22 built-in draml elements" count all check out.
- Mockup foundation and catalog sections render clean in both themes; the recent alignment fixes hold.

## Major findings (resolve before sign-off)

| # | Where | Issue | Recommended fix | Status |
|---|-------|-------|-----------------|--------|
| M1 | design-system.md §3.4 (l.95, table l.97–103) | ColorSet declares `hover`/`pressed` members and §6 mandates `Primary.Hover`/`Primary.Pressed`, but the color tables give **no hover/pressed values or derivation rule** (only subtle has a formula). §12(1) says "use only tokens from this document" — yet these mandated tokens are undefined here. | Add hover/pressed hex columns (dark+light) for each ColorSet, or state a derivation rule (e.g. fixed lighten/darken deltas). | verified |
| M2 | design-system.md §10 (l.237–238); token §3.2 (l.77) | §10 claims "the token palette satisfies" ≥4.5:1 text / ≥3:1 glyph, but `ForegroundSubtle` computes to **3.78:1 dark** and **2.90:1 light** on `SurfaceBase` — below the text floor, and below even the 3:1 glyph floor in light. §3.2 assigns it to "tertiary metadata" (text) and "empty-state glyphs" — non-exempt uses. | Either raise the token to meet the floors, or restrict it to WCAG-exempt roles (placeholder/disabled) and reword the §10 blanket claim. | verified (computed) |
| M3 | data.md:40 | DataGrid footer current-page = **solid `Primary` fill + on-color text** (the binary-control recipe), contradicting data.md rule 4 / §3.4 selection recipe (`Primary` 14% + `Foreground`) and the Pagination control. | Use the §3.4 selection recipe (14% fill + `Foreground` 600) for the current page. | verified |
| M4 | media-motion.md (Icon size table + Variants, ~l.41/46) | Icon spec puts **toolbar buttons and tab strips at 20px**, but §8 and navigation.md classify toolbar/tabs/pagination as compact strips using **16px**. | Correct the Icon spec: toolbar buttons and tab strips are 16px (Navigation-20 is rails + page headers only). | verified |
| M5 | layout.md:512–513, :525 | DockPanel app-shell example cites the sidebar as **240px expanded / 48px collapsed / 150ms "per the Sidebar spec"**, but Sidebar is **256px / derived collapsed width / 240ms**. | Update to 256px / derived / 240ms, or drop the hard numbers and defer entirely to the Sidebar spec. | verified |
| M6 | modals.md:14 (title) vs containers.md:22, overlays.md:146/203/204, window-shell.md:19 | The primary in-tree modal is titled **`Dialog`** in its own spec but cross-referenced as **`ModalDialog`** everywhere else — an incomplete rename that breaks cross-references. | Standardize on one name across the modals.md title, the catalog, and all cross-refs. | verified |
| M7a | controls-catalog.md:86, :200 | **Highlight → Label** merge conflates two different controls: the Feedback `Highlight` is an attention-flash overlay that renders no text, but the merge annotation + Consolidate row describe a text query-match highlighter. The fold would lose Highlight's behavior despite "no behaviour is lost." | Keep the attention-flash Highlight standalone, or split the two concepts (flash overlay vs text match-highlight). | verified |
| M7b | controls-catalog.md:98, :212 | **MenuBar** proposal duplicates the existing **Menu**, which is already "the horizontal menubar... in the window chrome (File Edit View Help)." The proposal's premise ("Menu is an overlay flyout") is false. | Drop MenuBar, or rename Menu → MenuBar (and reclassify Menu out of Overlays — see m20). | verified |
| M7c | controls-catalog.md:15, :215 | **SplitButton** proposal overlaps ButtonGroup's existing first-class "split button (primary action + primary chevron opening a DropdownMenu)" variant, so "the set does not yet name it" is false. | Drop SplitButton, or extract the variant from ButtonGroup into the new control. | verified |
| M8 | mockup `fragments/controls-catalog.html`:48, :179–184 | Mockup catalog is out of sync with the doc: the summary chip reads **"6 proposed additions"** (should be 9) and the three new proposals (RangeSlider, HotkeyInput, FilterChip) are **absent** from the mockup's Propose list. | Bump the chip to 9 and add the three proposal rows (mirroring the doc). | verified |

## Self-introduced (the three just-added controls — I will fix these on your go-ahead)

| # | Where | Issue | Fix |
|---|-------|-------|-----|
| S1 | selection.md FilterChip + mockup | `RadiusFull` is **not a token** (should be the Pill radius axis, 9999); **28px height is off-ladder** (Badge 20 / CellSm 24 / Cell 32); selected-state **check is 14px** (category rule is 16px) and **optional** (color-only signalling risk); **busy spinner 12px** (category uses 16px); Choice variant has no exclusive-selection keyboard model; "reuses TagsInput chip shape" but metrics differ. | Snap to **CellSm 24px** + Pill radius (matches the TagsInput chip idiom + Badge pill); 16px mandatory check; 16px spinner; add Choice keyboard model (or defer to SegmentedControl); reword to "adapts." Update the mockup FilterChip to match. |
| S2 | text-input.md HotkeyInput | States table omits a **Pressed** row (the whole well is click-to-arm) with no N/A justification. | Add a Pressed row (mouse-down feedback) or an explicit "N/A — arming is on release" note. |

## Minor findings (polish; not sign-off-blocking)

| # | Where | Issue |
|---|-------|-------|
| m1 | design-system.md §6 l.186 vs §7 l.203 | §6 "140ms hover fade-out" contradicts §7 "exits run ~60% of the entrance" (≈54ms) and 140ms is in no duration bucket. Specs follow §6; the mockup's motion table follows §7. Reconcile (carve out state-fill exits in §7, or set ≈54ms). |
| m2 | containers.md:127/191, modals.md:399 vs §7 l.209 / data.md:150 | Unfold "open" runs 180ms in Collapsible/Accordion/file-dialog but §7 states 150ms (and TreeView uses 150ms). Reconcile. |
| m3 | actions.md:41 vs selection.md:26 (+ §3.2/§3.4 aliases) | On-color member named `Primary.OnColor` in some specs, `Primary.Foreground` in others. Also `Border`/`BorderDefault`, `Cell`/`ControlHeight` aliases unmarked. Pick one canonical name each. |
| m4 | design-system.md §3.5 l.113 | `ChartColors[1]`=`#4C9AFF` and `[3]`=`#F5A623` equal the `Info`/`Warning` bases — semantic hues reused decoratively, contradicting §1 and §3.5's own rule. Offset the chart blue/amber a few degrees. |
| m5 | design-system.md §12(2) l.266 vs §6 | "implement the full §6 state matrix" can't be met by non-interactive controls (Divider, Label, Spinner); §6 itself scopes to interactive. Reword to "applicable states." |
| m6 | design-system.md §2 l.41; §7 l.201 | §2 "standard easing" is undefined (should name `ease-in-out`); §7 "tooltips-out" is a typo for "tooltips". |
| m7 | nav/status/feedback/overlays/text-input specs | States rendered as bullet lists, while data/code/media/layout/modals/window-shell/containers + the extending-guide DoD use tables. Standardize on tables (per the DoD). The three new specs already use tables. |
| m8 | layout.md:290; design/README.md:27 | GridPanel is documented inside `## Grid` rather than its own `## GridPanel` heading (every other control has one) and is missing from the design/README control list. Promote for parity. |
| m9 | feedback.md:208 vs :245 | Toast message cap stated as "max 3 lines" (Anatomy) and "≤ 2 lines" (Content). Reconcile. |
| m10 | modals.md:5 vs :280 (WindowDialog) | "Every modal surface sits at Raise 3 / RadiusXl" isn't carved out for WindowDialog (real OS window using native DWM shadow/corners). Add the exception. |
| m11 | modals.md:188 (Drawer); window-shell.md chrome | Missing reduced-motion notes where siblings (Sheet, Dialog) have them. Add. |
| m12 | status.md:500 (NotificationBell) | Count badge "14px tall" vs Badge Sm overlay geometry (16px). Align or justify. |
| m13 | navigation.md:138 vs :39/:63 | Left-docked TabControl spine on the right edge vs Sidebar spine on the left edge — two left-rail controls, opposite edges. State the convention once at category level. |
| m14 | media-motion.md:314 (CountdownTimer) | Warning/Elapsed state rows recolor digits unconditionally, but the a11y section carves out Ring-Sm (12px digits stay `Foreground`, arc carries the hue). Add the caveat to the table. |
| m15 | code.md:70 (CodeDisplay) | State table has no Invalid row / no "N/A — read-only" note (siblings Icon, QrCode mark N/A). Add. |
| m16 | controls-catalog.md:168 (Animate) | "the framework's only doorway to repeating motion" is overstated — Spinner, indeterminate progress, and Marquee also loop. Qualify. |
| m17 | controls-catalog.md:214 (EmptyState) | Evidence "no control encodes the pattern" overstated — Center already documents the empty-state composition. Reframe as "bundles Center's composition into a semantic control." |
| m18 | controls-catalog.md:201 | Swap→Toggle rationale says "Toggle already hosts a Swap for its pill," but Toggle has a solid fill, not a pill (ToggleSwitch has the pill). Fix copy. |
| m19 | range-pickers.md:37 vs overlays.md:25 | Slider value bubble calls itself "a standard tooltip surface" but uses `RadiusSm`, while Tooltip uses `RadiusMd`. Match or drop the claim. |
| m20 | controls-catalog.md:98, :128 | Category placement: Menu (persistent chrome) sits under Overlays; Steps (a progress indicator hosting no content) sits under Containers. Consider Navigation/Window-shell and Status respectively. |

## Recommended resolution order

1. **Contract gaps first (M1, M2):** define the accent hover/pressed tokens; fix the ForegroundSubtle
   contrast claim (bump the token or restrict its role). These are the load-bearing guideline defects.
2. **Cross-spec conflicts (M3–M6):** DataGrid current-page recipe, Icon toolbar/tab sizes, DockPanel sidebar
   numbers, Dialog↔ModalDialog naming — each a few lines.
3. **Rationalization decisions (M7a–c):** these are judgment calls (keep Highlight standalone? drop MenuBar or
   rename Menu? drop SplitButton or refactor ButtonGroup?) — decide, then update doc + mockup together.
4. **Sync + self-introduced (M8, S1, S2):** mockup catalog count/rows; FilterChip metrics; HotkeyInput state.
5. **Minors (m1–m20):** batch as a consistency pass; the States-as-table standardization (m7) is the largest.

## Theming system design review

Requested as a separate pass over the **theming implementation** (`src/Darkraise.Win32UI/Theming/`, 28
files) against the design contract. Scope: the token model, the accent/surface derivation, mode/preset
switching, and how the guideline recipes map onto real code. Findings cite `file:line`.

### What is well designed

- **Clean axis model with persistence.** `ThemeManager` holds the live `ThemeTokens` plus a small set of
  persistable axes, captured/restored through `ThemeState` with source-generated JSON
  (`ThemeStateJsonContext`) and re-applied in one `Apply`. A single `RebuildTokens` + one `TokensChanged`
  event drives propagation — no scattered mutation.
- **Accents derive, so a palette needs only a base color.** `ColorSet(Base, Hover, Pressed, Foreground)` with
  `AccentColor.BuildColorSet` computing hover (+8% HSL lightness), pressed (−15%), and an auto-foreground.
  This is the right factoring and matches the (now-corrected) §3.4 contract.
- **A genuinely thoughtful on-color heuristic.** `ColorHelper.GetContrastForeground` picks white while it
  clears a 2:1 floor *unless* the background is luminous enough that white reads washed out (a 0.42 ceiling),
  else the max-contrast candidate — well past a naïve ratio maximization, and well commented.
- **Role-named surfaces over a raw elevation scale.** `SurfaceBase/Raised/Overlay/Sunken/Sidebar/Header`
  derived by `ThemeManager` from a per-palette `Surface1/2/3` scale keeps component code semantic.

### Theming findings

| # | Where | Issue | Recommended fix |
|---|-------|-------|-----------------|
| T1 | ThemeTokens.cs (no `SelectionFill`); DataGrid.Selection.cs:163, TreeView.cs:250, ScrollbarPainter.cs:315–316, WindowChrome.cs:129/156, Carousel.cs:554 | **The framework's most repeated accent treatment has no token.** §3.4 documents a "Primary 14%" selection/current-item recipe, but nothing stores it. Each control hand-rolls `Color.Lerp(surface, Primary.Base, k)` with a *different* `k` — DataGrid **0.28**, TreeView **0.20**, scrollbar **0.30/0.45**, WindowChrome **0.50** — and the documented 14% appears in **no** control. The "selected" cue is a different tint in every surface, and retuning it means editing ~10 sites. | Add a derived `SelectionFill` (+ a hover step) computed once in `RebuildTokens`, or a `Tokens.Subtle(ColorSet, level)` helper; migrate the Lerp sites. This is the code side of **M1/M3** and the highest-value theming fix. |
| T2 | ThemeTokens.cs:53–55, :110–113/:152–155 | **Documented synonym tokens double the palette surface.** `Border` ≡ `BorderDefault` (same value; the comment admits it) and `Cell/CellSm/CellLg` ≡ `ControlHeight/…Sm/…Lg`. Two names for one value invites drift and doubles what a theme author reasons about. | Keep one canonical name each; if an alias stays for readability, assign it *from* the canonical so they cannot diverge, and note it in the contract. (Doc side = **m3**.) |
| T3 | ThemeTokens.cs:129–140 | **Vestigial elevation tokens for removed axes.** `ElevationFlat/Low/Medium/High`, `CardElevationLow/Medium/High` ("reserved for a future explicit per-card level"), and `ShadowButton` (ButtonElevation axis) remain after those axes were folded away; several are unused. Reads as if the axes are still live. | Prune the unused ramps, or collapse them under one clearly-labelled "reserved" comment rather than per-field promises. |
| T4 | ColorHelper.cs:100 (`GetContrastRatio` is `private`); ThemeManager.RebuildTokens | **WCAG contrast is computed but never asserted.** The palette has full luminance + ratio math, yet nothing checks that `Foreground/ForegroundMuted/ForegroundSubtle` clear their intended floors on each surface — exactly why **M2** shipped unnoticed. | Make `GetContrastRatio` public and add a DEBUG assertion in `RebuildTokens` (or an xUnit theory over every palette × mode) checking each foreground/surface pair against its documented floor. |
| T5 | ThemeManager.cs:399/494 etc. (per-palette `ForegroundSubtle`) | **`ForegroundSubtle` values contradict the contract's contrast claim (code side of M2).** Hand-authored across 12 palettes × 2 modes; several land below the stated floors (e.g. light Neutral `#A3A3A3` on the light base). | Bump the low values to the floor, **or** ratify the doc M2 fix (restrict `ForegroundSubtle` to WCAG-exempt roles) and leave values. Either way code and contract must agree — today they don't. |
| T6 | ColorHelper.cs:88–98 vs design-system.md §3.4 | **The auto-foreground algorithm is a hidden spec.** The 2:1-floor + 0.42-luminance-ceiling rule decides every on-accent label color, but §3.4 only says "luminance-computed." | Have the contract state the actual rule so on-color behavior is a documented guarantee, not an implementation detail that can silently change. |
| T7 | ThemeManager.cs:391–566 (hand-authored `SurfaceTokens`) | **12 palettes × 2 modes are fully hand-tuned with no invariant guard.** Nothing checks the elevation scale is monotonic (`Surface1<Surface2<Surface3` in the mode's direction) or that borders sit between surface and foreground. A transposed digit ships silently. | Add a small invariant test (monotonic elevation + foreground/border ordering) alongside the T4 contrast test. |

### Theming verdict

The architecture does not need rework — the axis/persistence model, `ColorSet` derivation, and surface roles are
sound. **T1 is the one finding that rises to the level of the majors**: the selection recipe is load-bearing,
visibly inconsistent today, and its absence as a token is what let the doc (14%) and code (20–50%) drift apart.
T4/T5 close the M2 loop. T2/T3/T6/T7 are hygiene that would make the system safe to hand to external theme authors.

## Resolution log (2026-07-07, this session)

Applied after your go-ahead on the three rationalization decisions:

- **Done in docs:** M3 (DataGrid current-page → §3.4 recipe), M4 (Icon toolbar/tab sizes → 16px), M5 (DockPanel
  sidebar 256/derived/240ms), M6 (`Dialog` → `ModalDialog` across specs, catalog, and implementation-notes),
  M7a (Highlight kept standalone; Label gains a match-highlight capability), M7b (`Menu` spec → `MenuBar`),
  M7c (SplitButton extracted into its own actions.md spec; ButtonGroup slimmed), S1 (FilterChip: `Cell` 32 +
  pill radius, 16px check, 16px spinner, Choice keyboard model), S2 (HotkeyInput Pressed row). M1/M2 doc fixes
  (§3.4 derivation rule, §10 contrast wording) were applied earlier in the session.
- **Pending:** M8 (mockup catalog count/rows), minors m1–m2/m4/m7–m20, and the **theming code** items (T1–T5,
  T7) — the last touch source and palette values, so they need your call before implementation.

## Consistency pass + spine removal (2026-07-08)

After a nine-axis consistency sweep (keystone selection-fill + token naming, motion, states-format, color
semantics, structural parity, metric nits, size ladder, copy/terminology, open-ended net) with adversarial
verification, and the owner decisions **drop the accent spine entirely** and **keep `SelectionFill` at 14%**:

- **The accent spine is removed framework-wide** (§2 "The signature: the accent spine" → "The current-item
  marker"). The current-item marker is now: **1px `Primary` border + 14% `SelectionFill`** on nav rows, a **static
  2px `Primary` underline** on top tabs, and a **1px `Primary` bordered disc** on the current Step. Verified: **zero
  "spine" references** remain across `design-system.md` + all 16 specs.
- **`SelectionFill` is a named §3.4 primitive:** `Primary.Base` at 14% (α=36) composited **source-over** the host
  (never a pre-blended `lerp`); hover/press deepen the **neutral** step beneath the constant fill. FilterChip's 20%
  outlier pulled to 14%.
- **"Nothing slides" is now absolute:** the sliding-marker motion was removed from SegmentedControl, DateInput,
  InputOTP, the Carousel active-dot pill, MenuBar hover-follow, and window-title-bar tabs — all cross-fade in place.
  (Legitimate content/overlay translates — Drawer, Sheet, Toast, Banner, Carousel *content*, Calendar month-page,
  Popover enter — are untouched.)
- **32 verified consistency edits applied** across 19 files (token canon: `Border` not `BorderDefault`,
  `ColorSet.Foreground` not `.OnColor`, `BorderStrong` → on-color hairline `Primary.Foreground` @25%, `Cell*` not
  `ControlHeight*`; motion 60% law + 110ms container close; States-as-table for nav/overlays/feedback/status/text;
  Do/Don't bold-lead; empty-state functional glyphs → `ForegroundMuted`; chart slots recolored off Info/Warning to
  indigo `#5B6EF0` / gold `#D2A828`, both contrast-checked and marked provisional).
- **Structural relocations:** **Steps** moved Containers → **Status** (spec re-homed and spine-cleaned; it had been
  deleted from containers.md without a landing spot — recovered and restored), **MenuBar** moved Overlays →
  **Navigation** (spec physically moved; catalog + README already aligned). GridPanel promoted to its own heading.
- **Still pending:** the **mockup** must be brought in line (spine → border/underline markers, `SelectionFill`,
  chart colors, MenuBar/Steps placement, M8 proposal sync) then rebuilt and republished; the **theming code** items
  (T1–T5, T7) remain owner-gated for a later code phase.
