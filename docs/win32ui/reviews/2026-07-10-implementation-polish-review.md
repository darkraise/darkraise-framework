# Win32UI implementation polish review — design-guideline conformance (2026-07-10)

A full design-conformance review of `Darkraise.Win32UI` against the working-tree design guidelines
(`docs/win32ui/design-system.md` §1–§13 and the 16 `docs/win32ui/design/*.md` specs, as updated by the 2026-07-08
spine-removal pass and the 2026-07-10 universal-token-model + §13 layout-contract work) and the published mockup.
Companion plan: [`docs/superpowers/plans/2026-07-10-win32ui-polish-roadmap.md`](../../superpowers/plans/2026-07-10-win32ui-polish-roadmap.md).

**Method.** Thirteen parallel review agents: twelve compared spec categories against the actual control/theming/layout
code (every claim verified by reading the cited source; every finding carries `file:line` + a snippet), and one
re-verified the status of every open item from the three prior audits (2026-07-02 render-theme review,
2026-07-07 design sign-off T1–T7, 2026-07-08 theme-token discipline audit). Findings are tagged
`NEW` / `KNOWN(source)` / `FIXED` so re-confirmations of already-tracked items are distinguishable from new discoveries.

**Baseline at review time.** Branch `feat/win32ui-framework`; full test suite green — 4,489 passed / 0 failed (4s);
solution builds with only XML-doc/xUnit-style warnings; design docs in the working tree are intentionally ahead of the
code (docs-first contract, §12: "this document wins").

## Totals

| Section | Scope | P0 | P1 | P2 | P3 |
|---|---|---|---|---|---|
| A. Theming & tokens | ThemeTokens, ThemeManager, palettes, ColorSet, ChartColors, FocusRing, analyzer | 0 | 10 | 4 | 4 |
| B. Actions | Button, ButtonGroup, Toggle, ToggleSwitch, Swap | 1 | 9 | 19 | 2 |
| C. Text input | TextBox, Textarea, InputGroup, NumberInput, PasswordInput, TagsInput, InputOTP, Field, AdornedInput | 0 | 4 | 8 | 13 |
| D. Date/time + range | DateInput, TimePicker, DatePicker, Calendar, Slider, AngleSlider, RatingGroup, ColorPicker | 0 | 12 | 17 | 21 |
| E. Selection | CheckBox, RadioButton, RadioGroup, ComboBox, MultiSelect, ListBox, SegmentedControl, CascadeSelect | 3 | 5 | 12 | 10 |
| F. Status + feedback | Badge, Avatar, Kbd, Stat, Spinner, Skeleton, Progress, Steps, Alert, Banner, Toast, NotificationCard, Highlight, Marquee | 0 | 5 | 22 | 13 |
| G. Overlays + navigation | Tooltip, HoverCard, Popover, menus, Sidebar, MenuBar, TabControl, ToolBar, AppBar, Pagination, AppShell | 0 | 7 | 13 | 16 |
| H. Modals + window shell | ModalDialog, AlertDialog, Drawer, Sheet, WindowDialog, file dialogs, Window chrome, TrayIcon, ThemeSettings | 0 | 7 | 21 | 9 |
| I. Containers + layout | Card, Accordion, Collapsible, Carousel, Panel, ScrollViewer, DockPane, Box, layout managers | 0 | 9 | 20 | 7 |
| J. Data | DataGrid, TreeView, Chart | 0 | 3 | 12 | 17 |
| K. Code | CodeDisplay (visual/chrome/color plumbing) | 0 | 5 | 17 | 7 |
| L. Media & motion + motion audit | Icon, QrCode, SignaturePad, CountdownTimer, Animate, Transition, ImageView, framework-wide §7 audit | 0 | 4 | 13 | 13 |
| **Total** | | **4** | **80** | **178** | **132** |

394 findings (counts include re-confirmed `KNOWN` items). Prior-audit status (section M): 2026-07-02 lows — 42 of 45
still OPEN (3 fixed); 2026-07-07 T1–T7 — 5 OPEN, T6 fixed, T5 obsolete; 2026-07-08 token audit — all 53 verified
violation sites OPEN and all 8 tokens still missing (plus the 3 constants the 07-10 spec added later: DisabledOpacity,
FocusHaloAlpha, FocusHaloWidth). Recent commits fixed exactly one prior finding (SegmentedControl measure heuristic)
and otherwise only shifted line numbers.

## The ten cross-cutting themes

1. **The token layer is the bottleneck.** All 8+3 Tier-2 tokens are missing (T-1); the type ramp is the legacy
   4-token set with drifted values — default `Md` is 14px vs the contract's Body 13 (T-2); weight 500 is defined and
   consumed at ~21 sites with three `>= 600` conditional traps (T-3); nothing enforces the literal ban (T-9 — no
   DRUI020, no baseline test). Roughly a third of all category findings are unactionable until these tokens exist.
2. **The shipped palette is not the documented palette.** The code still carries the web-template zinc values, not the
   §3.1–§3.4 Raise palette (T-10); the surface-role derivation inverts the raise ladder — dark `SurfaceSunken` renders
   *lighter* than the page, and light Base/Raised/Overlay/Header collapse to white (T-6); the default accent is Blue,
   making `Primary.Base == Info.Base` in light mode (T-4); chart slots land on semantic hues (T-5, D-4). Two theme
   tests actively pin the drifted values.
3. **Selection treatments predate the SelectionFill contract everywhere.** Solid-`Primary` selected rows
   (ComboBox S-1, ListBox S-2, TimePicker DR-25, MenuBar open item ON-1, Pagination ON-3), divergent pre-blended lerps
   (DataGrid 0.28 / TreeView 0.20, D-1), no fill at all (MultiSelect S-3), and a still-painted 2px accent side-rail on
   left tabs (ON-4) — the §2/§3.4 marker recipe is wrong on every nav surface (ON-2, SF-2).
4. **Keyboard operability is systemically missing, and the root causes are framework-level.** Keys never bubble up the
   tree (MS-2), the base `Control` synthesizes no Space/Enter activation (A-2, S-7), there is no focus trap (MS-1), no
   Esc dismissal chain (ON-5 — Popover's Esc branch is dead code), Tab dies inside hosted EDIT controls (TI-1), and a
   dozen controls are simply not focusable (S-6, S-8, DR-3/14/18, CL-12, CL-22, ON-7).
5. **Motion runs on one symmetric 150ms fade.** The engine ignores the §7 asymmetric hover 90/140 and press 0/90
   contract (M-28, A-3), overlay durations sit off-scale with 120ms closes the spec explicitly bans (M-29), reduced
   motion is entirely unimplemented (M-27), and idle animations pin the frame scheduler at 120fps (M-2, Marquee M-26).
6. **The §13 layout contract's flagged gaps are confirmed, plus one live bug class.** All-or-nothing clip (CL-5),
   inert `Stack.Wrap`/`Grid.Responsive` stubs (CL-6), and — beyond the known list — fill-type Measure implementations
   that return `available` verbatim and blank pages under unbounded measure (CL-7: Grid, ScrollViewer width,
   Resizable, DockPane, GridLayout Star). The spacing rhythm itself is off-ladder (CL-3: gaps 4/8/16/24/32,
   `StackGap` 8 vs spec 12).
7. **Several controls are structurally below their spec**, not just mis-token'd: date/time inputs are free-text
   wrappers with no masked segments (DR-22/23), Calendar has no range mode (DR-33), CascadeSelect implements the
   spec's named anti-pattern (S-5), TagsInput and NumberInput are stubs relative to their catalog rows (TI-3, TI-4),
   ButtonGroup has none of its fused-group recipe (A-17), AlertDialog is a preset not a control (MS-3), and the code
   editor's find/replace bar does not exist (C-4).
8. **CodeDisplay lives outside the theme system.** Hardcoded VS Code palettes for syntax and editor chrome (C-2, C-3),
   "Consolas" literals (C-1), and intelligence popups that skip the overlay elevation/motion contract (C-5).
9. **Real bugs surfaced alongside conformance drift**: TreeView multi-select paints only the primary node (D-2),
   TimePicker deliberately drops focus on close (DR-24), HoverCard closes before its content is reachable (ON-6),
   disabled ON switches lose their accent (A-23), CountdownTimer repaints the window at 120fps while paused (M-2).
10. **Docs need four corrections of their own** (code-vs-doc conflicts where the doc is internally inconsistent):
    the §3.4 on-color table contradicts its own stated algorithm (T-13), modals.md vs window-shell.md disagree on the
    blocked-owner scrim (MS-4), §3.6 has no rule for press-above-`Surface3` (T-15), and the §13 [gap]s are not yet
    mirrored in known-limitations.md.

## How to read the appendix

Sections A–L are the twelve category reports verbatim (finding IDs `T-*`, `A-*`, `TI-*`, `DR-*`, `S-*`, `SF-*`,
`ON-*`, `MS-*`, `CL-*`, `D-*`, `C-*`, `M-*`); section M is the prior-audit status verification with current
`file:line` for every open item. Each finding: severity `[P0..P3]`, effort `[S/M/L]`, tag `[NEW|KNOWN(source)|FIXED]`,
evidence, required behavior, and a fix sketch. The companion roadmap groups all of this into phased, executable work.

---

## Section A — Theming/tokens — findings

### Coverage note

**Code inspected (all paths under `D:\Repositories\Personal\darkraise-framework\`):**
`src/Darkraise.Win32UI/Theming/` — ThemeTokens.cs, ThemeManager.cs, ColorSet.cs, AccentColor.cs, AccentPalette.cs,
ChartColors.cs, ColorHelper.cs, FontSize.cs, DensityMetrics.cs, RadiusTokens.cs, ElevationRamps.cs, SurfaceTokens.cs,
SurfaceStyleRecipe.cs, SurfaceStyles.cs, Presets.cs, PresetDefinition.cs, ThemePreset.cs (full reads);
`src/Darkraise.Win32UI/Graphics/FocusRing.cs`; `src/Darkraise.Win32UI/Controls/Control.cs` (token resolvers).
Spot-verified consuming sites: MultiSelect.cs, Window.cs, TreeView.cs, DataGrid.Selection.cs, Highlight.cs,
CodeDisplay.cs, CountdownTimer.cs, Kbd.cs, Badge.cs, Button.cs, Chart.cs, MenuRendering.cs, Builder/LabelBuilder.cs.
`src/Darkraise.Win32UI.Generators/` enumerated (DruiGenerator.cs, DramlEmitSchema.cs, IsExternalInit.cs — no analyzer).
Tests: `tests/Darkraise.Tests/Win32UI/ThemeTokenTests.cs` + theme test inventory.

**Docs (working-tree versions):** `docs/win32ui/design-system.md` (§1–§6, §12),
`docs/win32ui/reviews/2026-07-10-universal-token-model-design.md` (Part 1 = Tier-2 contract),
`docs/win32ui/reviews/2026-07-08-theme-token-discipline-audit.md`.

**Compliance confirmed (no finding needed):** ColorSet is the contract's 4-member record
(`src/Darkraise.Win32UI/Theming/ColorSet.cs:5`); hover = base +8% HSL lightness and pressed = base −15%, both clamped
[0,1] (`AccentColor.cs:45-46` → `ColorHelper.ShiftLightness`, clamp at `ColorHelper.cs:63`); on-color foreground is the
2:1-floor / 0.42-luminance-ceiling algorithm (`ColorHelper.cs:79`, `:94`). Every `ThemeManager.Set*` mutator calls
`RebuildTokens()` then fires `TokensChanged` — no stale-path Set method found. Spacing scale 4/8/12/16/24,
`Cell` 32, `CellLg` 40, `ContainerPadding` 16 all match §5. `FontWeightBold` = 600 matches §4 bold.

---

### Findings

#### T-1. All eight Tier-2 tokens missing from ThemeTokens/RebuildTokens [P1] [M] [KNOWN(2026-07-10 spec §1.1 — deferred code phase; verified still unimplemented)]

**File:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:5-156` (full property list),
`src/Darkraise.Win32UI/Theming/ThemeManager.cs:260-382` (`RebuildTokens`). **Spec:** design-system.md §3.4, §3.6;
07-10 spec §1.1.

Per-token status (grep across `src/` for each name):

| Token | In ThemeTokens.cs | Computed in RebuildTokens | Notes |
|---|---|---|---|
| `SelectionFill` | missing | missing | name exists only as a *private control method* `DataGrid.Selection.cs:163` |
| `SubtleHoverFill` | missing | missing | no occurrence anywhere in `src/` |
| `AccentBorder` | missing | missing | no occurrence |
| `OnColorHoverOverlay` | missing | missing | no occurrence |
| `HighlightFill` | missing | missing | name exists only as unrelated menu helper `MenuRendering.cs:32` (see T-15) |
| `FontFamilyMono` | missing (only `FontFamily`, ThemeTokens.cs:143) | missing | `"Consolas"` literals persist (T-18) |
| `DisabledOpacity` | missing | missing | mechanism also divergent — see T-8 |
| `FocusHaloAlpha` / `FocusHaloWidth` | missing | missing | de-facto values live as literals in `FocusRing.cs` — see T-7 |

**Current** (the flagship hand-rolled sites, all still live):

```csharp
// DataGrid.Selection.cs:163
private Color SelectionFill() => Enabled ? Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.28f) : Tokens.Surface3;
// TreeView.cs:250
: IsFocused ? Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.20f)
```

Both are the **pre-blended `lerp(surface, accent, k)` form §3.4 explicitly bans** ("never a pre-blended
`lerp(surface, accent, 0.14)` constant"), at two different factors (0.28 vs 0.20).

**Required:** the 07-10 §1.1 table — `SelectionFill` = `Primary.Base` @ 14% (α=36) straight source-over;
`SubtleHoverFill` = `Foreground` @ α26; `AccentBorder` = `Lerp(Border, variant.Base, 0.5)`;
`OnColorHoverOverlay` = `Foreground` @ α48; `HighlightFill` = translucent `Primary`; `FontFamilyMono` =
Cascadia Mono / Consolas fallback; `DisabledOpacity` 0.45; `FocusHaloAlpha` 0.25 / `FocusHaloWidth` 3px — all
computed once in `RebuildTokens`.

**Fix sketch:** add 5 `Color` properties + `string FontFamilyMono` + 3 `float` constants to `ThemeTokens`; in
`RebuildTokens` (after `primary` is built, ThemeManager.cs:267) set `SelectionFill = primary.Base.WithAlpha(36)`,
`SubtleHoverFill = surface.Foreground.WithAlpha(26)`, `OnColorHoverOverlay = surface.Foreground.WithAlpha(48)`,
`HighlightFill = primary.Base.WithAlpha(<spec alpha; Highlight.cs:90 uses 60 today>)`. `AccentBorder` takes a variant
`ColorSet`, so expose either five precomputed per-variant colors or a `Color AccentBorderFor(ColorSet)` instance
helper on `ThemeTokens`. `FontFamilyMono = "Cascadia Mono"` (fallback chain needs a renderer-side decision — text APIs
currently take a single family string). Site swaps are tracked by the 07-08 audit checklist.

#### T-2. Type ramp still the legacy 4-token set; none of the 7 §4 ramp tokens exist [P1] [M] [KNOWN(07-10 spec §1.2)]

**File:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:144-147`, `src/Darkraise.Win32UI/Theming/FontSize.cs:3-9`,
`src/Darkraise.Win32UI/Theming/DensityMetrics.cs:70-73`, `src/Darkraise.Win32UI/Theming/ThemeManager.cs:366-369`,
`src/Darkraise.Win32UI/Controls/Control.cs:948-955`. **Spec:** §4; 07-10 spec §1.2.

**Current:**

```csharp
// ThemeTokens.cs:144-147
public float FontSizeSm { get; init; }   // 12  (DensityMetrics.cs:70)
public float FontSizeMd { get; init; }   // 14  (:71)
public float FontSizeLg { get; init; }   // 18  (:72)
public float FontSizeXl { get; init; }   // 24  (:73)
```

Grep for `FontSizeCaption|FontSizeSmall|FontSizeBody|FontSizeEmphasis|FontSizeTitle|FontSizeHeading|FontSizeDisplay`
across `src/`: **0 matches.** The public sizing surface is the 4-member `FontSize` enum (FontSize.cs:3-9) resolved in
`Control.ResolveFontSize` (Control.cs:948-955). Value drift on top of the shape gap: the default step (`Md`) is
**14px**, but §4 Body — "default for all controls and content" — is **13px**; 18 and 24 sit on no §4 step at all
(ramp is 11/12/13/14/16/20/28).

**Required:** 7 size tokens `FontSizeCaption` 11 … `FontSizeDisplay` 28, density-scaled (§3.6 density axis), legacy
four kept as assigned-from aliases during migration, then retired.

**Fix sketch:** add the 7 properties to `ThemeTokens` + `DensityMetrics` (base values 11/12/13/14/16/20/28,
scaled by the existing `F()` rounding in `DensityMetrics.Scale`); extend the `FontSize` enum (or introduce a new
`TypeStep` enum) + `ResolveFontSize`; alias `FontSizeMd = FontSizeBody` etc. Note the alias is not value-preserving:
Md today is 14, Body is 13 — every default-size control will visibly shrink 1px, which is the intended §4 outcome but
must be an acknowledged visual change, not a silent one.

#### T-3. FontWeightMedium (500) still defined, assigned, and consumed at ~21 sites; retired by contract [P1] [M] [KNOWN(07-10 spec, decision 3)]

**File:** defined `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:149`; assigned
`src/Darkraise.Win32UI/Theming/ThemeManager.cs:371` (`FontWeightMedium = 500`). **Spec:** §4 ("Never use 500");
07-10 spec locked decision 3 (weights 400/600/700 only; swap uses to `FontWeightBold` 600).

**Current** — consumers (grep `FontWeightMedium` in `src/Darkraise.Win32UI/`): Controls/AppBar.cs:129,
Calendar.cs:271, 306, 592, 663, Button.cs:98, 259, CircularProgressBar.cs:225, ColorPicker.cs:189, InputOTP.cs:191,
Pagination.cs:295, MultiSelect.cs:228, 249, SegmentedControl.cs:316, 345, WindowTitleBar.cs:238, TreeView.cs:462,
Tabs/Rendering/TabGlyphLayout.cs:190, 235.

**Migration trap:** three sites branch on the value —

```csharp
// Button.cs:98 (same shape at AppBar.cs:129, WindowTitleBar.cs:238)
var fontStyle = Tokens.FontWeightMedium >= 600 ? 1 : 0;
```

Today this evaluates to 0 (regular). Bumping the token value to 600 (instead of deleting it) silently flips these
three to bold; the swap must replace the conditional, not the constant.

**Adjacent gap:** the contract keeps weight **700 for the Display step only**, but no token carries 700 —
`FontWeightBold` is 600 (ThemeManager.cs:372) and 700 exists only as literals: Builder/LabelBuilder.cs:25
(`Control.FontWeight = 700` in `Bold()`), Controls/CountdownTimer.cs:72, Kbd.cs:87, ModalDialog.cs:490,
Toggle.cs:206. Per the audit these all become 600, leaving Display-700 with no named home; the code phase needs an
owner decision (e.g. a Display-scoped weight paired with `FontSizeDisplay`).

**Fix sketch:** delete `FontWeightMedium` from `ThemeTokens` + `RebuildTokens`; mechanical swap of the ~21 sites to
`FontWeightBold`; rewrite the three `>= 600` conditionals to intent (`FontWeightBold >= 600` or a bool); decide the
Display-700 representation.

#### T-4. Default accent is Blue — Primary literally equals Info in light mode (accent/semantic leakage) [P1] [S] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/ThemeManager.cs:44` (`accent = AccentPreset.Blue` in `Initialize`),
`src/Darkraise.Win32UI/Theming/AccentColor.cs:36-38`, `src/Darkraise.Win32UI/Theming/ThemeManager.cs:277`.
**Spec:** §1 value 3 ("One accent … The default accent (teal) is deliberately far in hue from all four"); §3.4
(default preset Raise Teal `#14B8A6`).

**Current:**

```csharp
// AccentColor.cs:36-38
if (preset == AccentPreset.Default)
    preset = AccentPreset.Blue;
return AccentPalette.Shade(preset, 500);
// ThemeManager.cs:277
var info = AccentColor.BuildColorSet(AccentPalette.Shade(AccentPreset.Blue, Theme == AppTheme.Dark ? 400 : 500));
```

At the default accent in **light mode, `Primary.Base` and `Info.Base` are the identical `Shade(Blue, 500)` value**;
in dark mode they are the same hue two shades apart (500 vs 400). A default-styled primary CTA is indistinguishable
from Info semantics — exactly the leakage §1 bans. The doc's default, Raise Teal, already exists in the palette:
`AccentPalette.cs:128` `_teal[5]` = HSL(173, 0.80, 0.40) ≈ `#14B8A6`.

**Required:** default accent = Teal (`#14B8A6`), far in hue from red/amber/green/blue.

**Fix sketch:** `AccentColor.GetBaseColor`: map `AccentPreset.Default` → `AccentPreset.Teal`; change the
`Initialize`/`ThemeState` defaults from Blue to Default/Teal. Light-mode shade selection (500 vs the doc's 600) is
part of T-9.

#### T-5. ChartColors: ring-stepping derivation — slots provably equal semantic hues (banned) [P1] [M] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/ChartColors.cs:14-51`. **Spec:** §3.5.

**Current:**

```csharp
// ChartColors.cs:40-48
int step = _ring.Length / 5; // 3 for the 17-entry ring
int shade = mode == AppTheme.Dark ? 400 : 500;
...
result[i] = AccentPalette.Shade(_ring[idx], shade);
```

With the default Blue accent in dark mode the ring walk (index 10 → 13 → 16 → 2 → 5) yields **Blue-400, Purple-400,
Rose-400, Amber-400, Green-400**. `Blue-400` is byte-identical to `Info.Base` and `Amber-400` to `Warning.Base`
(both built from the same `AccentPalette.Shade` calls at ThemeManager.cs:276-277) — §3.5: "**No chart slot may equal
a semantic hue value**." The §3.5 stored palette (teal `#14B8A6` tracking Primary, indigo `#5B6EF0`, violet
`#8B7CF6`, gold `#D2A828`, rose `#F06292`) exists nowhere in code. Additionally slot 0 only *approximately* tracks
Primary: in dark mode it is accent-**400** while `Primary.Base` is accent-**500** (AccentColor.cs:38), so
`ChartColors[0] != Primary.Base` in dark — §3.5 says slot 0 *equals* Primary.

**Required:** slot 0 := the live `Primary.Base`; slots 1–4 := the four fixed §3.5 hexes (offset from, never equal
to, the semantic hues), same in both modes pending the doc's §10 contrast re-verification.

**Fix sketch:** replace the ring walk: `result[0] = primaryBase` (pass it in from `RebuildTokens`); slots 1–4 from a
stored `Color[4]` constant table; delete the shade-400/500 branch. Add the distinctness test (see Demo/test gaps).

#### T-6. Surface role derivation inverts/collapses the §3.1 raise ladder [P1] [L] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/SurfaceStyles.cs:26-41`,
`src/Darkraise.Win32UI/Theming/SurfaceTokens.cs:10-18` (raw scale has only Background + Surface1/2/3).
**Spec:** §3.1 (each role a distinct value; `SurfaceSunken` is *recessed below* base).

**Current:**

```csharp
// SurfaceStyles.cs:26-34
SurfaceBase   = (s, _) => s.Background,
SurfaceRaised = (s, m) => m == AppTheme.Dark ? s.Surface1 : s.Background,
SurfaceOverlay= (s, m) => m == AppTheme.Dark ? s.Surface2 : s.Background,
SurfaceSunken = (s, _) => s.Surface1,
SurfaceSidebar= (s, _) => s.Surface1,
SurfaceHeader = (s, m) => m == AppTheme.Dark ? s.Surface1 : s.Background,
```

Consequences at the default (Neutral) palette:

- **Dark inversion:** `SurfaceSunken` = Surface1 `#27272A`, *lighter* than base `#18181B`. §3.1 defines sunken as a
  recessed well *below* base (`#0E0F11` < `#141518`). Tab strips, scroll tracks, and search wells render raised, not
  recessed.
- **Dark collapse:** Raised == Sunken == Sidebar == Header (all Surface1) — four roles, one value.
- **Light collapse:** Base == Raised == Overlay == Header == `#FFFFFF`; the doc separates base `#F7F8FA` from
  raised/overlay `#FFFFFF` and header `#FAFBFC`, so cards/menus have zero tonal separation from the page in light
  mode (border/shadow only).
- `BorderSubtle` is a surface reuse (`SurfaceStyles.cs:40`: dark→Surface1, light→Surface2), not the doc's dedicated
  `#23252B`/`#E6E9EE`.

**Required:** six distinguishable role values per §3.1, with sunken/sidebar below base in dark.

**Fix sketch:** extend `SurfaceTokens` (or the recipe) with authored per-role values — at minimum a below-base step
for sunken/sidebar in dark and an off-white base in light — for all 12 palettes × 2 modes, or adopt a documented
derivation (e.g. sunken = base darkened k%). Large because every palette (7 hand-authored + 5 HSL-scale builders at
ThemeManager.cs:659-691) needs the new steps.

#### T-7. Focus halo: 50% alpha literal vs contract 0.25, plus uncontracted ring variants [P1] [S] [NEW]

**File:** `src/Darkraise.Win32UI/Graphics/FocusRing.cs:9-29`. **Spec:** §3.6 system constants
(`FocusHaloAlpha` **0.25**, `FocusHaloWidth` **3px**); §6 focus-visible recipe (1px `BorderFocus` outline + 3px
accent halo at 25% alpha outside the bounds).

**Current:**

```csharp
// FocusRing.cs:11
public static FocusRing Default(ThemeTokens tokens) => new(tokens.Primary.Base.WithAlpha(128), 3f, 2f);
// FocusRing.cs:29
public static FocusRing Inset(ThemeTokens tokens) => new(tokens.Primary.Base.WithAlpha(200), 2f, -1f);
```

`Default` paints the halo at α128 = **50%**, double the contracted 0.25 (α≈64); width 3 matches. The values are
literals in a Graphics-layer type, not theme tokens, so §3.6's "still named so no control writes the literal" is
unmet. Two further recipes exist that §6 does not define: `Inset` (2px @ ~78% alpha, drawn inside — used by Button
and tab/toggle-like controls) and `Input` (1px solid, fires on *any* focus per its own doc comment, while §6 scopes
rings to keyboard focus; for text inputs an argument exists that this is §6's plain `BorderFocus` outline).
`Default` also omits the paired 1px `BorderFocus` outline.

**Required:** halo reads `FocusHaloAlpha`/`FocusHaloWidth` tokens (0.25 / 3px); ring recipes limited to the §6
contract or the §6 contract extended to name the Input/Inset variants.

**Fix sketch:** add the two constants to `ThemeTokens` (T-1); `FocusRing.Default` becomes
`new(tokens.Primary.Base.WithAlpha((byte)(255 * tokens.FocusHaloAlpha)), tokens.FocusHaloWidth, 2f)`; reconcile
`Inset`/`Input` with the doc (spec change or consolidation) — flagged for owner rather than silently deleted.

#### T-8. DisabledOpacity missing — and the code's disabled mechanism is a color swap, not a 45% dim [P1] [M] [KNOWN(token) + NEW(mechanism nuance)]

**File:** token absent from `src/Darkraise.Win32UI/Theming/ThemeTokens.cs` (grep `DisabledOpacity|0\.45f` — the only
0.45f hits are unrelated: AccentPalette.cs:98 HSL data, InputOTP.cs:200 glyph geometry, ScrollbarPainter.cs:316 hover
lerp, Window.cs:1409 gradient stop). **Spec:** §3.6 (`DisabledOpacity` 0.45 fixed constant); §6 Disabled row
("content and fills at 45% opacity; borders drop to `BorderSubtle`").

**Current** (representative recipe):

```csharp
// Button.cs:136-142
if (!Enabled)
{
    return Variant switch
    {
        ButtonVariant.Primary or ButtonVariant.Destructive => (Tokens.Surface2, Tokens.ForegroundSubtle, null),
        _ => (Tokens.Surface1, Tokens.ForegroundSubtle, (Color?)Tokens.Border),
    };
}
```

Controls express disabled by swapping to `Surface1/2` + `ForegroundSubtle` + `Border` — no opacity anywhere. Note the
07-10 spec's premise ("the 45% literal repeated across every control's disabled recipe") is **not what the code
does**; there is no 45% literal to swap. Implementing the contract is a *mechanism migration* (opacity dim of the
enabled recipe), not a token substitution, and it touches every control's disabled branch — or the contract's §6
Disabled row gets re-grounded on the swap recipe. Owner decision required; the token itself should land either way.

**Fix sketch:** add `float DisabledOpacity { get; init; } = 0.45f` (constant, set in `RebuildTokens`); phase 2:
either a shared "disabled = enabled recipe × DisabledOpacity + BorderSubtle" helper controls call, or a doc change
legitimizing the color-swap recipe as the named rule.

#### T-9. DRUI020 analyzer and [ThemeExempt] do not exist [P1] [L] [KNOWN(§12 / 07-10 spec §1.5 — expected absent; confirmed)]

**File:** `src/Darkraise.Win32UI.Generators/` contains only `DruiGenerator.cs`, `DramlEmitSchema.cs`,
`IsExternalInit.cs` (+ obj artifacts). Grep `DRUI020|ThemeExempt` across `src/`: **0 matches**. **Spec:** §12
("enforced at compile time by the `DRUI020` analyzer … with a `[ThemeExempt("reason")]` escape hatch").

**Current:** §12 speaks of the analyzer in the present tense; nothing enforces the literal ban. The 07-08 audit's
interim "grep-baseline" test ("land today") was also never landed — no such test exists in `tests/` (checked).

**Required:** per the 07-10 spec this is a deferred code-phase deliverable; the gap is expected but is the only
thing standing between the 51-violation baseline and regression.

**Fix sketch:** new `DiagnosticAnalyzer` in Darkraise.Win32UI.Generators scoped to `Controls/**` + `Builder/**`
(integer-literal colors, string font families, numeric literals in radius/padding/gap/weight/size/duration
positions), `[ThemeExempt]` attribute in Darkraise.Win32UI. Interim: the audit's frozen-count grep test is an S-effort
stopgap that could land immediately.

#### T-10. §3.1–§3.4 reference palette drift: code ships the web-template Tailwind values, not the doc's Raise palette [P2] [L] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/ThemeManager.cs:391-402` (dark Neutral), `:486-497` (light Neutral),
`:274-277` (semantic shades), `src/Darkraise.Win32UI/Theming/AccentColor.cs:38`,
`src/Darkraise.Win32UI/Theming/RadiusTokens.cs:23`, `src/Darkraise.Win32UI/Theming/DensityMetrics.cs:62-73`.
**Spec:** §3.1/§3.2/§3.3/§3.4/§5 reference values.

Spot-check at the default preset (doc value → code value):

| Token (dark) | §3 doc | Code (Neutral) |
|---|---|---|
| SurfaceBase | `#141518` | `#18181B` (24,24,27) |
| Surface1 | `#1F2126` | `#27272A` (39,39,42) |
| Surface2 | `#26282E` | `#343438` (52,52,56) |
| Surface3 | `#2D3037` | `#3F3F46` (63,63,70) |
| Foreground | `#E8EAED` | `#FAFAFA` (250,250,250) |
| ForegroundMuted | `#A5ABB5` | `#A1A1AA` |
| ForegroundSubtle | `#6B7280` | `#71717A` |
| Border | `#2E3138` | `#37373C` |
| BorderHover | `#3D4149` | `#4B4B52` |

Light mode similarly (`SurfaceBase` doc `#F7F8FA` vs code `#FFFFFF`, etc.). Every §3.1–§3.3 hex drifts; the
role-named values additionally collapse per T-6.

Semantics (§3.4): code builds Destructive from **Red-600 dark / Red-500 light** (ThemeManager.cs:274) — the only
semantic that goes *darker* in dark mode; Success/Warning/Info are 400-dark/500-light (:275-277). Doc bases:
Destructive `#F0564A`/`#DC2626`, Warning `#F5A623`/`#B45309`, Success `#3FB950`/`#15803D`, Info `#4C9AFF`/`#2563EB`
— none match. Primary light base: code always shade 500 (AccentColor.cs:38 — `#14B8A6` for teal) vs doc `#0D9488`
(teal-600 for light).

Metrics (§5): Rounded radii code **6/8/10/14, Button 8** (RadiusTokens.cs:23) vs doc **4/6/8/12, Button = RadiusMd
6**; `CellSm` **28** (DensityMetrics.cs:63) vs doc **24**; `StackGap` **8** (:68) vs doc **12**. (Cell/CellLg/
Spacing/ContainerPadding match.)

**Required:** the doc is the baseline ("If a control and this document disagree, this document wins") — code adopts
the Raise reference palette + §5 metrics, or the doc is amended to bless the shipped values.

**Fix sketch:** L-effort re-palette: new default `SurfaceTokens` sets + semantic base table + radius/cell/gap
constants, then §10 contrast re-verification (doc: "any palette or accent edit must be re-verified"). Tests pinning
old values must move with it (see Demo/test gaps).

#### T-11. Chart colors leak into UI chrome; Chart itself bypasses the token [P2] [S] [NEW]

**File:** `src/Darkraise.Win32UI/Controls/Window.cs:1407-1409`; `src/Darkraise.Win32UI/Controls/Chart.cs:564, 612,
1042`. **Spec:** §3.5 ("Never use chart colors for UI states").

**Current:**

```csharp
// Window.cs:1407-1408 (gradient background canvas)
if (Tokens.ChartColors.Length >= 3)
    midTint = BlendColors(Tokens.ChartColors[2], bg, 0.10f);
```

A decorative window-background tint is derived from `ChartColors[2]` — a UI (non-data) use of a chart slot.
Meanwhile the Chart control never reads `Tokens.ChartColors`; it calls `ChartColors.Get(ThemeManager.Accent,
ThemeManager.Theme)` directly at paint (Chart.cs:564/612/1042). Same values today, but it bypasses the token — a
preset `PostProcess` (PresetDefinition.cs:30) that overrides `ThemeTokens.ChartColors` would affect the window
gradient and not the charts.

**Required:** UI chrome derives from surface/accent tokens; charts read the published token.

**Fix sketch:** Window gradient midTint → blend from `Tokens.Primary.Base` (or a surface step); Chart.cs →
`Tokens.ChartColors` (one line ×3).

#### T-12. Vestigial elevation tokens: Elevation* entirely dead, CardElevation Low/High dead, ShadowButton contradicts §1.2 [P2] [S] [KNOWN(sign-off T3; ShadowButton also 07-10 appendix)]

**File:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:129-140` (definitions),
`src/Darkraise.Win32UI/Theming/ThemeManager.cs:356-363` (population),
`src/Darkraise.Win32UI/Theming/ElevationRamps.cs` (values). **Spec:** §5 three-level Raise ramp; §1.2 (only floating
surfaces + cards shadow); 07-10 spec §1.4 T3.

Consumption (grep `ElevationFlat|ElevationLow|ElevationMedium|ElevationHigh|CardElevation|ShadowButton` in `src/`):

- `ElevationFlat/Low/Medium/High` — **zero consumers** outside definition/assignment. Dead. (Overlays get DWM window
  shadows, not these tokens.)
- `CardElevationLow`/`CardElevationHigh` — zero consumers. Dead. `CardElevationMedium` — 3 consumers: Card.cs:72,
  Chart.cs:1186, NotificationCard.cs:152.
- `ShadowButton` — consumed at Button.cs:84 (`Shadows = Tokens.ShadowButton`). The 07-10 appendix flags this:
  "Button.cs still applies ShadowButton (contradicts §1.2 'buttons cast no shadow')."

The live values also do not match §5's Raise 1/2/3 (e.g. doc dark Raise 1 = `0 1px 2px rgba(0,0,0,.28)` vs code
`_darkCardLow` = 0 1 2 0 @ α102 ≈ .40, ElevationRamps.cs:67).

**Required:** one 3-level ramp (Raise 1 cards / Raise 2 popovers / Raise 3 dialogs) per §5; no button shadow.

**Fix sketch:** collapse to `Raise1/Raise2/Raise3` (or repurpose CardElevation naming), delete the 6 dead members +
`ShadowButton` + `ElevationRamps.GetButtonShadow`, align shadow constants to the §5 table, drop Button.cs:84.

#### T-13. On-color foreground: algorithm conforms, but the §3.4 reference table contradicts its own rule [P2] [S] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/ColorHelper.cs:79-98`. **Spec:** §3.4 prose vs §3.4 table; 07-10 spec §1.3.

**Current:** the code is exactly the contracted rule — white candidate accepted when contrast ≥ 2:1 AND background
luminance < 0.42 (`ColorHelper.cs:94`), else max-contrast pick; candidates are near-black `(10,10,10)` / near-white
`(250,250,250)` (`:90-91`). However, for the doc's own dark Primary base `#14B8A6` (teal-500, relative luminance
≈ 0.372 < 0.42, white ratio ≈ 2.4:1 ≥ 2.0) the algorithm returns **near-white**, while the §3.4 table specifies
`#06211D` (hue-tinted near-black) as the dark-mode on-color. The doc's table and the doc's stated algorithm disagree;
code follows the algorithm. Secondary nit: table says `#FFFFFF`, algorithm emits `#FAFAFA`.

**Required:** one source of truth — either the table's hexes are illustrative-only (then fix the table to what the
rule produces), or the rule needs a hue-tinted-on-color extension (a design change).

**Fix sketch:** doc-side correction preferred (no code change); if hue-tinted on-colors are wanted, that is a new
derivation rule and must be added to §3.4 first per §12.

#### T-14. BorderDefault duplicate token is fully dead [P3] [S] [KNOWN(sign-off T2)]

**File:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:55` (definition),
`src/Darkraise.Win32UI/Theming/ThemeManager.cs:312` (assigned = `borderDefault`, same value as `Border` at :310).
**Spec:** 07-10 spec §1.4 T2 (canonical `Border`; a code alias, if kept, is assigned *from* `Border`).

**Current:** grep `Tokens.BorderDefault` across `src/`: **0 consumers.** Pure dead weight.

**Fix sketch:** delete the property (and the `SurfaceStyleRecipe.BorderDefault` *function* can be renamed to match
canon later — it is the live source of `Border` and is fine functionally).

#### T-15. Token ladder cannot express "press = one further step" on overlay hosts (no step above Surface3) [P3] [M] [NEW]

**File:** `src/Darkraise.Win32UI/Theming/SurfaceTokens.cs:11-13` (scale tops out at Surface3);
`src/Darkraise.Win32UI/Controls/Button.cs:177-179`. **Spec:** §3.6 ("hover = one visible surface step up …
press = one further step"; overlay-hover rule pins hover to Surface3 on `SurfaceOverlay` hosts).

**Current:** when hover is already `Surface3` (mandatory on overlay hosts), no fourth step exists, so controls
improvise — Ghost Button presses with a *border* token as a fill:

```csharp
// Button.cs:177-179
ButtonVariant.Ghost => (
    IsPressed ? Tokens.BorderHover
    : IsHovered ? Tokens.Surface3
```

**Required:** the §3.6 press rule must be satisfiable from the ladder on every host.

**Fix sketch:** either add a `Surface4` step to `SurfaceTokens`/palettes, or amend §3.6 with a named top-of-ladder
press rule (e.g. "at Surface3, press = BorderHover-as-fill") so the improvisation becomes the contract.

#### T-16. Name collision: MenuRendering.HighlightFill vs the planned HighlightFill token [P3] [S] [NEW]

**File:** `src/Darkraise.Win32UI/Controls/MenuRendering.cs:32` (`internal static Color HighlightFill(MenuItem item,
ThemeTokens tokens)`) — the menu-row hover/open fill. **Spec:** §3.6 `HighlightFill` = translucent Primary
*search-match* mark (a different concept).

**Current:** two unrelated meanings will share one name the moment the token lands, and the code phase's mechanical
"swap to Tokens.HighlightFill" grep would hit the wrong sites.

**Fix sketch:** rename the menu helper (e.g. `MenuRowFill`) before or with the token introduction.

#### T-17. Minor token-layer API footguns [P3] [S] [NEW]

**File/Current:**
- `src/Darkraise.Win32UI/Theming/Presets.cs:11` — `public static PresetDefinition For(ThemePreset preset) =>
  DefaultDef;` ignores its parameter. Harmless while `ThemePreset` has one member (ThemePreset.cs:8-12), silently
  wrong the day a second preset lands.
- `src/Darkraise.Win32UI/Theming/ThemeManager.cs:91` — `Apply(state, bool notify = false)`: the default swallows
  `TokensChanged`; a runtime caller applying persisted state gets a rebuilt token set and a stale UI unless it knows
  to pass `notify: true`. (`Initialize` at :42-68 never raises `TokensChanged` — by design, first build precedes
  subscriptions.)
- `src/Darkraise.Win32UI/Theming/ThemeManager.cs:7` — `Current { get; private set; } = null!;` — any token read
  before `Initialize` is an NRE with no guidance.

**Fix sketch:** `Presets.For` switch with explicit `_ => DefaultDef`; consider `notify: true` default (or an
explicit `ApplyAndNotify`); a `Current` getter that throws "call Initialize first".

#### T-18. 07-08 audit headline items re-verified — all still current, none fixed [P1] [—] [KNOWN(07-08 audit)]

Verified by reading each site this session (branch `feat/win32ui-framework`):

- `src/Darkraise.Win32UI/Controls/MultiSelect.cs:562` — check glyph still raw
  `Color.FromArgb(255, 255, 255, 255)` over `tokens.Primary.Base` (the audit's #1 "real break").
- `src/Darkraise.Win32UI/Controls/Window.cs:455-456` — light caption branch still blends toward
  `new Color(255, 255, 255)` while the dark branch uses `Tokens.Surface1`.
- `src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs:163` (0.28f) + `Controls/TreeView.cs:250` (0.20f) —
  divergent selection lerps unchanged (see T-1).
- `"Consolas"` ×6 unchanged: `Controls/CodeDisplay.cs:60, 559`, `Controls/CountdownTimer.cs:55, 72`,
  `Controls/Kbd.cs:61, 87`.
- `Controls/Highlight.cs:90` — Primary @ α60 literal unchanged.
- Sub-Caption 10f literals unchanged: `Controls/Badge.cs:382, 552`, `Controls/Kbd.cs:112`.

The audit's "51 violations / 8 missing tokens" headline remains an accurate description of the working tree.

---

### Demo/test gaps

- **Tests pin the drifted values:** `tests/Darkraise.Tests/Win32UI/ThemeTokenTests.cs:14-15` asserts
  `RadiusMd == 8` and `FontSizeMd == 14f` — adopting the §4/§5 contract values (6 and 13) breaks these; they must
  move with the change, and today they actively enshrine the drift (T-2, T-10).
- **No surface-invariant test** (the sign-off's deferred "T7 test"): nothing asserts the §3.1 ladder ordering
  (e.g. dark `SurfaceSunken < SurfaceBase < SurfaceRaised < SurfaceOverlay`) — would have caught T-6.
- **No chart/semantic distinctness test:** nothing asserts `ChartColors[i] != {Destructive,Warning,Success,Info}
  .Base` — would have caught T-5.
- **No token-discipline baseline test:** the 07-08 audit's "land today" grep-count stopgap was never added
  (searched `tests/` — absent), and the DRUI020 analyzer doesn't exist (T-9); nothing stops new literal violations.
- **No on-color table test:** `GetContrastForeground` has no test against the §3.4 reference table — would have
  surfaced the doc/algorithm conflict (T-13).
- **Demo:** no token-gallery page exists (nor can one — the Tier-2 tokens are unimplemented); when tokens land, the
  Win32UIDemo needs a specimen page mirroring the mockup's planned "Theme tokens" section.

---

## Section B — Actions — findings

Category: Button, ButtonGroup, Toggle, ToggleSwitch, Swap (+ SplitButton absence check).
Specs: `docs/win32ui/design/actions.md` (working tree), `docs/win32ui/design-system.md` §2–§7/§10/§13, `docs/win32ui/design/controls-catalog.md` Actions rows.

### Coverage note

- Implementation read in full: `src/Darkraise.Win32UI/Controls/Button.cs`, `ButtonVariant.cs`, `ButtonGroup.cs`, `Toggle.cs`, `ToggleSwitch.cs`, `Swap.cs`; builders `Builder/ButtonBuilder.cs`, `Builder/ToggleSwitchBuilder.cs`, `Builder/View.cs` (ButtonGroup/Toggle/Swap factories). Supporting: `Controls/Control.cs`, `Core/InputRouter.cs`, `Core/HitTestEngine.cs`, `Graphics/FocusRing.cs`, `Graphics/VisualTreeRenderer.cs`, `Graphics/TransitionEngine.cs`, `Theming/ThemeTokens.cs`, `Theming/ThemeManager.cs`, `Theming/DensityMetrics.cs`, `Theming/ElevationRamps.cs`, `Theming/AccentColor.cs`. Demo: `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`. Tests: `BasicControlsTests.cs` (Button section), `ToggleTests.cs`, `ToggleSwitchTests.cs`, `SwapTests.cs`.
- **SplitButton: confirmed absent.** Repo-wide grep for `class SplitButton` / `SplitButton(` / `SplitButton :` finds no class; the only hits are the catalog's "Proposed / not yet built" row (`controls-catalog.md:220`) and prose. Consistent with the appendix. ✔
- **ToggleButton: no such class in Win32UI.** `ToggleButton` matches only WpfEx XAML styles and ThemeDemo views. In Win32UI the role is filled by `Toggle` (Toggle.cs) per the catalog; audited as such.
- Verified FIXED from prior audits (not re-reported): Button ghost/secondary hover uses Surface3 not Surface2 (Button.cs:179/189/196 — 2026-07-02 fix); focus-ring invalidation on IsFocused/IsFocusVisible (Control.cs:238/301); `Button.Text` setter now calls `RequestHostLayout()` (Button.cs:29-30); Swap `Filled` rest fill is Surface3 not Surface2 (Swap.cs:202). §3.4 ColorSet derivation matches spec (hover +8 % L, pressed −15 % L — AccentColor.cs:45-46). ✔
- ToggleSwitch geometry matches spec exactly: 44×24 track, 18px thumb, 3px inset, 20px travel (ToggleSwitch.cs:19-22); row height `Cell` 32 (ToggleSwitch.cs:197). ✔ Swap variant enum Default/Outlined/Filled and ButtonVariant Primary/Secondary/Destructive/Ghost/Outline both match spec. ✔

### Findings

#### A-1. Button still carries ShadowButton drop shadow [P1] [S] [KNOWN(actions.md D2D note; task brief)]
- Control/File: Button — `src/Darkraise.Win32UI/Controls/Button.cs:84`
- Spec §: actions.md intro ("all action controls sit flat … **no shadows**"), D2D notes ("remove any `ShadowButton` usage"), design-system §1.2.
- Current: `Shadows = Tokens.ShadowButton,` with comment at 74-75: "Buttons carry a subtle fixed drop shadow (Tokens.ShadowButton)". The token is live: `ThemeManager.cs:363` `ShadowButton = ElevationRamps.GetButtonShadow(Theme)`; `ElevationRamps.cs:85-86` `_lightButton = [new(0, 1, 2, 0, new Color(0,0,0,20))]` / `_darkButton = […, new Color(0,0,0,128))]`. NOT fixed.
- Required: buttons flat — no shadow ever; only fill + hairline define the button.
- Fix sketch: drop `Shadows` from `Button.ComputeBoxStyle`; then retire `ShadowButton`/`GetButtonShadow` (grep shows Button is the consumer) or leave the token dead pending design-system change.

#### A-2. No keyboard activation: Button, Toggle, ToggleSwitch cannot be operated with Space/Enter [P0] [M] [NEW]
- Control/File: Button — `Button.cs` (no `OnKeyDown` override anywhere in file); Toggle — `Toggle.cs` (same); ToggleSwitch — `ToggleSwitch.cs` (same). Base offers no synthesis: `Control.cs:685-689` (`HandleKeyDown` → `OnKeyDown` only), `InputRouter.cs:148-172` (handles only Tab; line 171 `FocusedControl?.OnKeyDown(keyCode)`).
- Spec §: §10 ("Enter/Space activate"), actions.md Button keyboard ("Space activates on key-up, Enter on key-down; Esc while pressed cancels"), Toggle ("Space and Enter toggle"), ToggleSwitch ("Space and Enter toggle. Left arrow sets off, Right arrow sets on"), ButtonGroup ("Left/Right arrows … move focus between segments").
- Current: all three are `Focusable = true` (Button.cs:12, Toggle.cs:18, ToggleSwitch.cs:15) so Tab reaches them and paints a focus ring, but pressing Space/Enter does nothing. Only Swap implements it: `Swap.cs:315-320` (`keyCode is 0x0D or 0x20 → OnClick()`). Also missing everywhere: Esc-cancels-held-press, the Space-on-key-up nuance, ToggleSwitch Left/Right absolute set, ButtonGroup arrow focus movement.
- Required: full §10 contract — a focusable control that shows a focus ring must be keyboard-operable.
- Fix sketch: add key activation in `Control` for a `ActivatesOnSpaceEnter`-style opt-in (or per control): key-down Enter → `OnClick`; Space arms on key-down, fires `OnClick` on key-up, Esc disarms; ToggleSwitch adds VK_LEFT→`IsOn=false` / VK_RIGHT→`IsOn=true`; ButtonGroup handles VK_LEFT/VK_RIGHT focus movement over its child Buttons.

#### A-3. Hover/press motion is a flat 150ms — spec is 90ms in / 140ms out hover, instant press / 90ms release [P1] [M] [NEW]
- Control/File: all box-model action controls — `Control.cs:464-469` ("starts a 150ms animated transition"), `Graphics/TransitionEngine.cs:23` `Start(BoxStyle from, BoxStyle to, float durationMs = 150f)`; every call site passes no duration.
- Spec §: §6/§7 ("Hover … 90ms fade in, 140ms fade out"; "Pressed … applied instantly (0ms in, 90ms out)"), actions.md Button Motion.
- Current: `InvalidateBoxStyle()` animates hover-in, hover-out, press-in and press-out all at 150ms. Press feedback is therefore ~150ms late (spec: 0ms), and hover in/out are symmetric.
- Required: hover 90/140; press 0/90; only the Toggle checked-fill crossfade legitimately sits at 150ms (which the flat value currently gets right by accident).
- Fix sketch: extend `InvalidateBoxStyle` with a duration (or a `StateChangeKind` mapping to §7 tempi); pass 0 on mouse-down, 90 on mouse-up, 90/140 for hover enter/leave, 150 for checked-state fills.

#### A-4. Focus-visible recipe matches neither the 1px ring + 3px 25 % halo of §6, and Button's ring is drawn INSIDE [P1] [M] [NEW]
- Control/File: `Graphics/FocusRing.cs:11` `Default(...) => new(tokens.Primary.Base.WithAlpha(128), 3f, 2f)`; `FocusRing.cs:29` `Inset(...) => new(tokens.Primary.Base.WithAlpha(200), 2f, -1f)`. Button uses Inset (`Button.cs:85`); Toggle/ToggleSwitch/Swap use Default (`Toggle.cs:93`, `ToggleSwitch.cs:141`, `Swap.cs:213`).
- Spec §: §6 ("1px `BorderFocus` outline plus a 3px accent halo at 25% alpha outside the control bounds"), §3.6 named constants `FocusHaloAlpha` 0.25 / `FocusHaloWidth` 3px, actions.md Button anatomy ("drawn outside the box so geometry never changes").
- Current: no 1px `BorderFocus` outline component at all; halo alpha is hand-rolled 128/255 ≈ 50 % (Default) and 200/255 ≈ 78 % (Inset), not 25 %; Button's ring is shrunk inside the footprint (negative offset), the opposite of the spec's outside-halo. `FocusHaloAlpha`/`FocusHaloWidth` do not exist in `ThemeTokens`.
- Required: one focus treatment for all actions: 1px `BorderFocus` + 3px halo @ 25 % outside bounds, keyboard-only (keyboard-only gating is already correct via `IsFocusVisible`).
- Fix sketch: add the two §3.6 constants to `ThemeTokens`; make `FocusRing` a two-part (ring + halo) treatment consuming them; delete the `Inset` variant from Button.

#### A-5. Disabled recipe: hand-rolled 0.5 dim (spec 0.45), token recolor on top, borders never drop to BorderSubtle [P2] [M] [NEW]
- Control/File: renderer — `Graphics/VisualTreeRenderer.cs:62-63` `if (!node.Enabled) effectiveOpacity *= 0.5f;`; Button — `Button.cs:136-142` disabled returns `(Surface2, ForegroundSubtle, null)` for Primary/Destructive and `(Surface1, ForegroundSubtle, Tokens.Border)` otherwise; ToggleSwitch — `ToggleSwitch.cs:156-157/169-170/178` recolors track/thumb/label.
- Spec §: §3.6 (`DisabledOpacity` **0.45**, a named system constant), §6 ("Content and fills at 45% opacity; borders drop to `BorderSubtle`"), actions.md Button Disabled row.
- Current: (a) the dim factor is a literal 0.5, not a named 0.45 token; (b) Button additionally swaps a disabled Primary/Destructive to gray `Surface2` — the variant identity the spec wants preserved at 45 % is erased, and the two mechanisms compound (gray fill × 0.5 opacity); (c) the disabled Secondary border stays `Tokens.Border`, never `BorderSubtle` (Button.cs:141); Toggle keeps `Tokens.Border` too (Toggle.cs:90).
- Required: keep each variant's rest recipe, apply `DisabledOpacity` 0.45 once, drop borders to `BorderSubtle`.
- Fix sketch: add `DisabledOpacity` to `ThemeTokens`; use it in VisualTreeRenderer; delete Button's `!Enabled` recolor branch except the border→`BorderSubtle` swap; same for ToggleSwitch (see A-23 for the on-state accent).

#### A-6. Disabled controls still show hover feedback and a hand cursor [P2] [S] [NEW]
- Control/File: router — `Core/InputRouter.cs:37-71` (`HandleMouseMove` sets `IsHovered`/`OnMouseEnter` with no `Enabled` check; only `HandleMouseDown` gates at :81); cursor — `Window.cs:825-828` resolves `HoveredControl?.Cursor` with no `Enabled` check; Toggle — `Toggle.cs:89` `IsHovered ? Tokens.Surface2` and Swap — `Swap.cs:200-204` hover washes have no `Enabled` guard.
- Spec §: §6 Disabled ("no hover/press response; cursor stays default"), actions.md Button Disabled ("no hover/press; default cursor").
- Current: a disabled Toggle/Swap paints its hover wash (dimmed 50 %) as the pointer passes; every disabled action control still shows `CursorType.Hand` (set unconditionally in constructors: Button.cs:11, Toggle.cs:19, ToggleSwitch.cs:14, Swap.cs:49). Button/ToggleSwitch happen to suppress the fill via their own `Enabled` checks, but the cursor leak applies to all.
- Required: disabled = inert: no hover state, arrow cursor.
- Fix sketch: in `InputRouter.HandleMouseMove` treat `!target.Enabled` as non-hoverable (or have `Window` fall back to arrow when `HoveredControl?.Enabled == false`); add `Enabled` guards to Toggle/Swap `ComputeBoxStyle`.

#### A-7. Button has no size ramp (sm/md/lg) and no 64px minimum text width [P1] [M] [NEW]
- Control/File: Button — `Button.cs:247-264` (`MeasureOverride` uses only `Tokens.ControlHeight` and `Tokens.ButtonPaddingX`); `Builder/ButtonBuilder.cs` (no `Size(...)` API); tokens `ButtonPaddingXSm/XLg` exist (`ThemeTokens.cs:99-101`) but nothing consumes them.
- Spec §: actions.md Button "Variants & sizes" (sm `CellSm` 24 / pad 8 / 12px-600 label; md `Cell` 32 / pad 12 / 13px-600; lg `CellLg` 40 / pad 16 / 14px-600), anatomy ("minimum text-button width 2 × `Cell` (64px)"); catalog Button row "sm/md/lg".
- Current: one size only (32px, pad 12, one font size); the only escape is a raw explicit `Width`/`Height`. No min-width clamp — `new Button { Text = "Go" }` measures ~44px wide.
- Required: a size axis (enum) driving height/padding/label step per the table, plus `w = max(w, 2 * Tokens.Cell)` for text buttons.
- Fix sketch: `ButtonSize { Sm, Md, Lg }` property + builder method mapping to `CellSm/Cell/CellLg`, `ButtonPaddingXSm/X/XLg`, and the §4 label steps; clamp min width.

#### A-8. Label typography: weight 500 token (banned), label renders regular; type ramp not the §4 7-step [P1] [M] [KNOWN(2026-07-08 audit — ramp/weight decisions) + NEW consequence]
- Control/File: `Theming/ThemeManager.cs:370-372` `FontWeightNormal = 400, FontWeightMedium = 500, FontWeightBold = 600`; `Theming/DensityMetrics.cs:70-73` `FontSizeSm = 12f, FontSizeMd = 14f, FontSizeLg = 18f, FontSizeXl = 24f`; Button — `Button.cs:97-98` `fontSize = Tokens.FontSizeMd; fontStyle = Tokens.FontWeightMedium >= 600 ? 1 : 0` and `Button.cs:259` measures with `FontWeightMedium`.
- Spec §: §4 ("Weights: 400 regular, 600 semibold, 700 bold (display only). **Never use 500**"; 7 steps 11/12/13/14/16/20/28; Body 13 default), actions.md size table (label 12/13/14 at weight 600).
- Current: `FontWeightMedium` is literally 500 — a banned weight — and because 500 < 600 the threshold resolves `fontStyle = 0`, so **every Button label draws regular-weight at 14px** where the spec wants 13px/600. The 4-token size set (12/14/18/24) cannot express Body 13 or Emphasis 14 vs Title 16; the 2026-07-08 audit already decided the ramp must be extended to the 7 steps and semibold = 600.
- Required: button md label = Body 13 / 600; sizes per A-7 table; no 500 anywhere.
- Fix sketch: land the audit's ramp extension (`FontSizeBody` 13 etc.), retire/repoint `FontWeightMedium` → 600, and have Button draw+measure semibold consistently.

#### A-9. Metric token drift: CellSm = 28 (spec 24), ButtonPaddingXLg = 20 (spec 16) [P2] [S] [NEW]
- Control/File: `Theming/DensityMetrics.cs:63` `CellSm = 28,`; `DensityMetrics.cs:57` `ButtonPaddingXLg = 20,`.
- Spec §: §5 metrics table (`CellSm` **24**), actions.md size table (lg horizontal padding `SpacingLg` **16**).
- Current: every consumer of `CellSm`/`ControlHeightSm` (Toggle default height, future Button sm) lands at 28, off the 4px grid story the spec tells (24/32/40); the lg button padding token pre-dates the spec and disagrees.
- Required: CellSm 24; lg pad 16.
- Fix sketch: change the two literals in `DensityMetrics.Comfortable`; visually sweep CellSm consumers (toolbar rows) afterward.

#### A-10. Secondary variant recipe drift (rest fill, hover step, pressed fill, border never lifts) [P2] [S] [NEW]
- Control/File: Button — `Button.cs:194-200`:
  `IsPressed ? Tokens.BorderHover : IsHovered ? Tokens.Surface3 : Tokens.Surface1`, fg `Foreground`, border always `Tokens.Border`.
- Spec §: actions.md Button States row Secondary: Rest `SurfaceRaised` + `Border`; Hover `Surface2` + `BorderHover`; Pressed `Surface3` + `BorderHover`.
- Current: rest fill `Surface1` (a state-step token) instead of the role surface `SurfaceRaised`; hover jumps two steps to `Surface3`; pressed uses **`BorderHover` as a background fill** (a border token as fill — token-role misuse, and one step beyond the spec's `Surface3`); the border never changes to `BorderHover` on hover/press. Note: the Surface3 hover was the deliberate 2026-07-02 overlay-visibility fix; the 2026-07-08 spec supersedes it with host-relative stepping (the §3.1/§3.6 "one visible step up from the host" rule), which no Button code implements.
- Required: per the table; host-awareness per §3.1 for the step choice.
- Fix sketch: rest `SurfaceRaised`/`Border`; hover `Surface2`+`BorderHover` (stepping off the host surface once a host-step helper exists); pressed `Surface3`+`BorderHover`.

#### A-11. Ghost variant: rest label muted (spec Foreground), host-agnostic hover, BorderHover-as-fill pressed [P2] [S] [partly KNOWN(2026-07-02 fix sweep chose Surface3)]
- Control/File: Button — `Button.cs:177-183`: bg `IsPressed ? Tokens.BorderHover : IsHovered ? Tokens.Surface3 : Transparent`; fg `IsHovered ? Foreground : ForegroundMuted`.
- Spec §: actions.md variants table — Ghost rest: "`Foreground` label (`ForegroundMuted` glyph when icon-only)"; hover `Surface1` on base hosts / `Surface3` only on overlay hosts (§3.1); pressed `Surface2` (`Surface3`+1 on overlay).
- Current: a ghost **text** button rests at `ForegroundMuted` — the spec reserves muted for icon-only ghosts; hover fill is always `Surface3` regardless of host; pressed is `BorderHover` used as a fill (same misuse as A-10).
- Required: rest label `Foreground` (muted only when icon-only); hover/pressed = host-relative surface steps.
- Fix sketch: split fg by `Icon.HasValue && Text==""`; adopt the host-step rule when available; pressed `Surface2`.

#### A-12. Outline border is hand-rolled Primary alpha, not the §3.6 AccentBorder idiom [P2] [S] [KNOWN(2026-07-08 audit — AccentBorder token missing)]
- Control/File: Button — `Button.cs:187-193`: border `IsHovered ? Tokens.Primary.Base.WithAlpha(230) : Tokens.Primary.Base.WithAlpha(153)`.
- Spec §: actions.md Outline row ("a 1px `Primary`-tinted border (the §3.6 `AccentBorder` idiom)"); §3.6 `AccentBorder = lerp(Border, variant.Base, 0.5)`; §12 no hand-rolled factors.
- Current: 60 %/90 % alpha-over composites, duplicating the same idea the audit already found duplicated in WindowDialog/ModalDialog (`Lerp(Border, accent, 0.5)`), with a third formula here. Hover/pressed fills (`Surface3` wash, `BorderHover` pressed fill) actually match the spec's Outline row. Alpha-over-vs-lerp also composites differently on every host surface.
- Required: rest border = `AccentBorder(Primary)` token; hover saturation toward `Primary.Base` expressed as a token step, not a second alpha literal.
- Fix sketch: add `AccentBorder` to `ThemeTokens` (per audit) and consume it here; hover → `lerp(Border, Primary.Base, ~0.9)` or full `Primary.Base` per design call.

#### A-13. Button Busy/loading state missing entirely [P2] [M] [NEW]
- Control/File: Button — `Button.cs` (no `IsBusy`/spinner/width-lock anywhere; grep for Busy/Spinner in file: none).
- Spec §: §6 Busy row ("Control keeps its footprint; content swaps to a Spinner; input ignored, focus preserved"), actions.md Button Busy ("width locks to the pre-loading measurement, content swaps to a centered 16px `Spinner` tinted the label color; clicks/Enter/Space ignored"); catalog Button row lists it as an ability.
- Current: no busy state; a caller can only `Enabled = false`, which is the wrong recipe (dim + gray).
- Required: `IsBusy` that locks measured width, swaps content to a label-tinted `Spinner` (control exists), swallows activation, keeps focus.
- Fix sketch: cache last measured size on entering busy; render `Spinner` in `OnPaintContent`; gate `OnClick`/key activation on `!IsBusy`.

#### A-14. Single-line labels are geometrically centered, not optical cap-height centered [P2] [M] [NEW]
- Control/File: Button — `Button.cs:129` `textY = contentArea.Y + MathF.Floor((contentArea.Height - th) / 2f)`; Toggle — `Toggle.cs:131-143` `vAlign: 1`; ToggleSwitch label — `ToggleSwitch.cs:179-191` `vAlign: 1`.
- Spec §: §4 "Optical vertical centering (load-bearing)" and §13.6 — line-box centering leaves single-line text ~1–2px high on 24–32px rows and filled selected states.
- Current: all three center the font line box. Existing memory note (`reference_win32ui_optical_centering`) documents the accepted mitigation (~0.12em top nudge) used elsewhere; none of the action controls apply it.
- Required: center the cap-height-to-baseline block for single-line action labels (buttons, toggles, switch labels).
- Fix sketch: shared helper (baseline/cap metrics from DWrite, or the 0.12em nudge) applied at these three draw sites; exclude icon-only.

#### A-15. Size/appearance properties don't invalidate: Button.Variant/Icon/IconPosition/IconSize, Toggle.Text/Icon/IconSize, ToggleSwitch.Label [P2] [S] [KNOWN(2026-07-02 review §Button.cs:27 named Toggle text; rest NEW)]
- Control/File: Button — `Button.cs:34` `public ButtonVariant Variant { get; set; }` (auto), `Button.cs:48/51/54` `Icon`/`IconPosition`/`IconSize` (auto; Icon changes measured width per `Button.cs:260-262`); Toggle — `Toggle.cs:22/25/28` `Text`/`Icon`/`IconSize` (auto; Text drives `MeasureOverride` at :206); ToggleSwitch — `ToggleSwitch.cs:76` `Label` (auto; drives width at :201-202).
- Spec §: §13.8 (size-affecting change ⇒ `RequestHostLayout`; appearance ⇒ `Invalidate`); the 2026-07-02 review flagged exactly this for Button.Text/Toggle ("Toggle/Kbd don't even repaint the new text"); Button.Text was fixed, the rest were not.
- Current: runtime changes to these render stale (wrong colors until next hover for `Variant`; clipped/mis-arranged labels for the size-affecting ones).
- Required: guarded setters — `Variant` → `InvalidateBoxStyle(animate:false)`; icon/text/label props → `Invalidate() + RequestHostLayout()`.
- Fix sketch: mirror the `Button.Text` setter pattern (Button.cs:20-32).

#### A-16. Button mixes two text-measurement APIs [P3] [S] [NEW]
- Control/File: Button — `Button.cs:259` layout width via `Renderer.MeasureText(Text, Tokens.FontSizeMd, Tokens.FontWeightMedium)` (ThemeRenderer, weight-threshold), vs `Button.cs:107` paint cache via `ctx.MeasureText(..., fontStyle, ...)` (IDrawingContext, style-flag).
- Spec §: actions.md D2D notes ("one measurement API only — weight-600 text must be measured with the same style flag it is drawn with, §11").
- Current: both currently resolve regular (500 < 600 → style 0), so widths agree today; the moment A-8 makes labels 600, the two APIs can disagree (known clipped-tail failure mode per `feedback_win32ui_text_measure_weight`).
- Required: one API for measure and draw.
- Fix sketch: measure in `MeasureOverride` through the same DWrite path used at paint (or cache the ctx measurement into layout via the existing `_textSize`).

#### A-17. ButtonGroup implements none of its spec: doubled borders, uniform radii, no z-bump, no arrow keys [P1] [L] [NEW]
- Control/File: ButtonGroup — `src/Darkraise.Win32UI/Controls/ButtonGroup.cs:20-27` — the whole control is:
  `public class ButtonGroup : Panel { … Padding = new Padding(0); Layout = new StackLayout(Orientation.Horizontal, spacing: 0) { Align = StackAlign.Stretch }; }`
  with a remark (lines 12-19) accepting uniform corner radii "as a Phase 1 limitation".
- Spec §: actions.md ButtonGroup anatomy (adjacent borders collapse to a single 1px divider "never 2px of doubled border"; first segment rounds left corners only, last right only, inner corners 0) and D2D notes ("a uniform-radius shortcut is **not acceptable** for this control"); states (focused segment z-order bump so the halo isn't clipped); keyboard (Left/Right move focus between segments).
- Current: two bordered Secondary/Outline segments butt to a 2px seam; every segment keeps 4 rounded corners (the group reads as separate pills touching, not one silhouette); no focus z-bump; no arrow-key movement; nothing enforces same-size/same-variant.
- Required: per-corner radii on outer segments + inner 0, single shared hairline (1px overlap or suppressed leading borders), focused-segment paint-on-top (the `PaintOnTop` flag at `Control.cs:259` exists and could be used), Left/Right focus movement.
- Fix sketch: ButtonGroup arranges children with −1px overlap and assigns each Button a per-corner `CornerRadius` (BoxStyle already carries `CornerRadius`; needs per-corner values at the Button level) by position; set `PaintOnTop` on the focused child; handle arrows by focusing sibling segments.

#### A-18. Toggle unchecked rest paints a 1px border; spec is borderless [P2] [S] [NEW]
- Control/File: Toggle — `Toggle.cs:90-91` `BorderColor = IsOn ? null : Tokens.Border, BorderWidth = IsOn ? 0f : 1f`.
- Spec §: actions.md Toggle states — Rest unchecked: "transparent fill, **no border**".
- Current: every unchecked Toggle looks like a Secondary button, killing the flat-until-hover toolbar look and the unchecked↔checked luminance story.
- Required: no rest border; unchecked is bare.
- Fix sketch: drop the border from `ComputeBoxStyle` (keep the focus ring path).

#### A-19. Toggle state matrix gaps: no checked hover/pressed, no unchecked pressed, wrong rest glyph color [P1] [S] [NEW]
- Control/File: Toggle — `Toggle.cs:89` `Background = IsOn ? Tokens.Primary.Base : (IsHovered ? Tokens.Surface2 : Color.Transparent)`; `Toggle.cs:106` `fg = IsOn ? Tokens.Primary.Foreground : Tokens.Foreground` (never `IsPressed`, never `Primary.Hover/Pressed`, no hover rise).
- Spec §: actions.md Toggle states table — checked hover `Primary.Hover`, checked pressed `Primary.Pressed`, unchecked hover `Surface1` (base hosts) with glyph rising `ForegroundMuted→Foreground`, unchecked pressed `Surface2`; §6 ("a control that skips a state is a bug").
- Current: a checked Toggle gives zero hover/press feedback (static `Primary.Base`); unchecked has no pressed step; unchecked hover uses `Surface2` — the exact value the overlay-hover rule calls invisible on overlay hosts (and one step above spec's `Surface1` on base hosts); icon-only rest glyph is `Foreground`, spec says `ForegroundMuted` rising to `Foreground` on hover.
- Required: full table incl. `IsPressed` and `Primary.Hover/Pressed`.
- Fix sketch: extend `ComputeBoxStyle` with `IsPressed`/`IsHovered` on both branches; make the glyph color hover-aware and muted at rest for icon-only.

#### A-20. Toggle label type + literal metrics: 12px measured-700/drawn-bold label, 6px icon gap, bare 24/8/12 paddings [P2] [S] [KNOWN(2026-07-08 audit lists Toggle.cs:206 weight literal) + NEW]
- Control/File: Toggle — `Toggle.cs:134-135` draws `Tokens.FontSizeSm` (12) with `fontStyle: 1`; `Toggle.cs:206` measures with `fontWeight: 700`; `Toggle.cs:127-128` icon at `contentArea.X + 8`, text gap `+ 6`; `Toggle.cs:207` `(int)tw + 24` / `8 + IconSize + 6 + tw + 12`.
- Spec §: actions.md Toggle anatomy ("Body 13px / 600 label with `SpacingSm` (8) icon-text gap", horizontal padding `SpacingMd` 12); §4 (no 700 outside Display); §12 token discipline.
- Current: label a step small and a weight heavy; icon-text gap 6px ≠ `SpacingSm` 8; padding literals asymmetric (8 lead / 12 trail with icon) and untokened.
- Required: Body 13/600, `SpacingSm` gap, `SpacingMd` pads via tokens.
- Fix sketch: swap to ramp tokens once A-8 lands; replace literals with `Tokens.SpacingSm/Md`.

#### A-21. Toggle default height is ControlHeightSm (28) — spec default is md Cell 32, with sm=24 optional [P2] [S] [NEW]
- Control/File: Toggle — `Toggle.cs:188` `int h = HasExplicitHeight ? Height : Tokens.ControlHeightSm;` (also :195-196, :204).
- Spec §: actions.md Toggle "Sizes: **sm** `CellSm` (24) for toolbar rows, **md** `Cell` (32) default. No lg".
- Current: single hard-wired sm-ish default which, combined with A-9 (`CellSm` = 28), matches neither spec size; no size property.
- Required: md 32 default, sm 24 opt-in.
- Fix sketch: `ToggleSize { Sm, Md }` defaulting Md → `Tokens.Cell`; sm → `CellSm` (fixed to 24 per A-9).

#### A-22. ToggleSwitch visual recipe drift: off track Surface2/borderless, thumb Foreground, no on-hover, no pressed [P1] [M] [NEW]
- Control/File: ToggleSwitch — `ToggleSwitch.cs:154` `trackColor = _isOn ? Tokens.Primary.Base : (_overSwitch ? Tokens.Surface3 : Tokens.Surface2)`; `ToggleSwitch.cs:168` `thumbColor = _isOn ? Tokens.Primary.Foreground : Tokens.Foreground`; no `IsPressed` use anywhere; no border ever drawn.
- Spec §: actions.md ToggleSwitch states — off rest: track `SurfaceSunken` + **1px `Border`**, thumb `ForegroundMuted`; off hover: `Surface1` + `BorderHover`; off pressed `Surface2`; on hover `Primary.Hover`; on pressed `Primary.Pressed`.
- Current: off track is `Surface2` with no hairline (on `SurfaceRaised` cards the off track nearly vanishes — the 1px border is what defines the pill edge per §1.2); off thumb over-bright at `Foreground`; hover jumps to `Surface3`; the on state has no hover or pressed feedback at all.
- Required: per the table; the on-state accent fill needs its hover/pressed ramp.
- Fix sketch: rewrite the color selection to the 2×4 recipe incl. `IsPressed`; add the off-state 1px pixel-snapped border (spec D2D note).

#### A-23. Disabled ON switch loses its accent — state becomes unreadable [P1] [S] [NEW]
- Control/File: ToggleSwitch — `ToggleSwitch.cs:156-157` `if (!Enabled) trackColor = Tokens.Surface2;` (also thumb → `ForegroundSubtle` at :169-170), overriding the `_isOn` accent.
- Spec §: actions.md ToggleSwitch Disabled ("an 'on' disabled switch **keeps its accent** so state stays legible"); same rule stated for Toggle ("a checked disabled toggle keeps its accent fill"); §6.
- Current: disabled on and disabled off render nearly identically (gray track, gray thumb, thumb position the only cue — and the renderer dims it all a further 50 % per A-5). The demo's "Sync (read-only)" row (ButtonsDemos.cs:607) exhibits it: an enabled=false, on=true switch shows a gray track.
- Required: keep `Primary.Base` when `_isOn`, dim via `DisabledOpacity` only.
- Fix sketch: delete the trackColor override for the on case; rely on the renderer opacity.

#### A-24. Thumb motion is frame-rate-dependent exponential, not 150ms ease-in-out; track color snaps instead of crossfading [P2] [S] [NEW]
- Control/File: ToggleSwitch — `ToggleSwitch.cs:28` `AnimSpeed = 0.15`; `ToggleSwitch.cs:244-256` `_thumbPosition += (target - _thumbPosition) * AnimSpeed;` per tick; `ToggleSwitch.cs:258` `void IFrameTickable.OnFrameTick(float deltaMs) => TickAnimation();` — **`deltaMs` ignored**; HWND path ticks an 8ms `SetTimer` (:221) while the visual-node path ticks per frame, so the same control animates at different speeds depending on hosting (~220ms on the timer path, ~2× that at 60fps frame ticks). Track color at :154 is binary.
- Spec §: actions.md ToggleSwitch motion ("thumb translates its 20px travel over **150ms ease-in-out**; the track color crossfades over the same 150ms"), §7 duration scale (no exponential tails), §11 (continuous effects must stop when idle — the settle logic itself is correct).
- Current: duration off-scale, easing exponential-decay, physics tied to tick rate — a real defect independent of the spec. First-layout snap is correctly implemented (:59-74).
- Required: time-based 150ms ease-in-out for thumb + synchronized track color lerp.
- Fix sketch: accumulate `deltaMs / 150f` into a 0→1 clock, apply the §7 ease-in-out curve, lerp track color with the same t.

#### A-25. Switch label is not clickable (spec: track + label are the target); measure/paint gap disagree [P2] [S] [NEW]
- Control/File: ToggleSwitch — `ToggleSwitch.cs:82` `InSwitchArea(x) => x >= 0 && x < TrackWidth;` gates click (:84-88) and hover (:98-108) to the 44px track column; gap: paint uses `Tokens.SpacingSm` (:177) but `MeasureOverride` uses literal `8` (:202).
- Spec §: actions.md ToggleSwitch anatomy ("Hit target: **track + label are clickable**; stretch space beyond the label's text is not") and Do/Don't ("Do make the label clickable").
- Current: clicking the label does nothing (the restriction was added to stop full-row stretch toggles, but it overshot — the label itself should toggle). The 8-vs-`SpacingSm` split breaks label width under Compact/Spacious density (SpacingSm scales, the literal doesn't).
- Required: interactive width = track + gap + measured label width; use the token in both places.
- Fix sketch: extend `InSwitchArea` to `TrackWidth + SpacingSm + labelWidth` (cache label width from measure); replace the literal.

#### A-26. Switch focus ring wraps the whole control (label included), square-cornered — spec: around the track pill only [P2] [S] [NEW]
- Control/File: ToggleSwitch — `ToggleSwitch.cs:140-141` `ComputeBoxStyle() => new BoxStyle { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };` (no `Radius` on the box, ring hugs the full control rect).
- Spec §: actions.md ToggleSwitch anatomy/states ("Focus ring — §6 ring + halo drawn around the **track only**, following the pill radius; never around the label").
- Current: a labeled switch draws the ring around track+label as a sharp rectangle.
- Required: pill-radius ring around the 44×24 track rect.
- Fix sketch: skip the BoxStyle ring; draw the ring/halo in `OnPaintForeground` around the track rect at radius `TrackHeight/2` (ties into A-4's ring recipe).

#### A-27. Swap default transition is 200ms — off the §7 scale (spec 150ms) [P2] [S] [NEW]
- Control/File: Swap — `Swap.cs:78` `public System.TimeSpan Duration { get; set; } = System.TimeSpan.FromMilliseconds(200);`.
- Spec §: actions.md Swap motion ("Face transition runs **150ms** (§7 state)"), §7 (90/150/180/240/320 only), §12 (no literal durations).
- Current: 200ms literal default; also when hosted in a Toggle the checked-fill crossfade is 150ms (A-3's flat transition), so fill and face land 50ms apart — spec: "one gesture, one beat".
- Required: 150ms default (a named motion token when the §7 scale gets tokenized).
- Fix sketch: change the default; consider removing the public setter's off-scale freedom or documenting the scale.

#### A-28. Swap has no pressed step, host-agnostic hover, and the glyph never rises to Foreground [P2] [S] [NEW]
- Control/File: Swap — `Swap.cs:200-204`: `Filled => IsHovered ? BorderHover : Surface3; _ => IsHovered ? Surface3 : null` — no `IsPressed` branch; faces are caller-supplied and never recolored on hover.
- Spec §: actions.md Swap states — Hover: "Default/Outlined: one visible surface step up (`Surface1` on base, `Surface3` on overlay hosts, §3.1) … glyph rises to `Foreground`"; Pressed: "one further surface step, instant".
- Current: pressing gives no feedback; hover is always `Surface3` (deliberate 2026-07-02-era title-bar choice per the comment at :197-199 — superseded by the host-step rule); hover glyph-rise unimplemented (needs a recolor hook on hosted faces or documented as caller responsibility). Filled hover→`BorderHover` matches spec ✔.
- Required: pressed = one further step (instant per §6); host-relative hover.
- Fix sketch: add `IsPressed` branch (`Filled: Surface3+1`≈`BorderHover` stays, others `Surface2`→per host); glyph rise via an opt-in tint on `Icon` faces or spec-note the limitation.

#### A-29. Swap has no Cell-square container floor — auto-sized Swaps fall below the 24px minimum target [P2] [S] [NEW]
- Control/File: Swap — `Swap.cs:168-184` `MeasureOverride` returns max(face sizes) (+2 for Outlined); a 16px icon face yields an ~16–18px control.
- Spec §: actions.md Swap anatomy ("Container — square, `Cell` (32) default (`CellSm` 24 in toolbars)"), §5 ("Minimum interactive hit target: 24×24px"); catalog Swap row ("md (Cell 32), sm (CellSm 24)").
- Current: the demo works around it by hand-setting `Width = 40, Height = 40` on every Swap (ButtonsDemos.cs:632-633 etc.) — the control itself provides no floor and no size axis.
- Required: hug-to-face but floored at the size token, square by default (compare Toggle's hosted-content floor at Toggle.cs:195-196, which does exactly this).
- Fix sketch: `w = Math.Max(w, Tokens.Cell); h = Math.Max(h, Tokens.Cell)` behind a `SwapSize {Sm, Md}`.

#### A-30. Swap animation details off spec: Scale floor 0.4 (spec 0.9), Rotate direction mirrored, symmetric easing, rectangular Flip clip [P3] [S] [NEW]
- Control/File: Swap — `Swap.cs:44` `MinScale = 0.4f` (spec: outgoing to 0.9 / incoming from 0.9); `Swap.cs:248` incoming rotates from `−45°` when turning on (spec: outgoing −45°, incoming from +45° — mirrored); `Swap.cs:307` smoothstep both ways (spec: entrance ease-out / exit ease-in); `Swap.cs:286` `SetClip(area…)` is a rect (spec D2D note: clip to the **rounded** container during Flip).
- Spec §: actions.md Swap motion + D2D notes.
- Current: the 0.4 scale reads as a large zoom rather than the spec's subtle settle; the rest are cosmetic deltas. World-space pivot via `TransformPoint` is correctly implemented (:293-299) ✔, as are the first-frame snap (:161-165) and scheduler deregistration (:146-149) ✔.
- Required/Fix sketch: `MinScale` 0.9; swap rotate signs; asymmetric easing per side; rounded clip via `Tokens.RadiusButton`.

#### A-31. Demo teaches spec-banned patterns: mixed-variant / vertical ButtonGroups, Primary-as-current-page pager, Toggle group as exclusive selection, tooltip-less icon-only buttons [P2] [S] [NEW]
- Control/File: `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs:343-358` "Mixed variants" group (Primary+Secondary+Outline fused); `:360-386` "Vertical" ButtonGroup (spec defines the control as horizontal); `:388-407` pager with `new Button { Text = "1", Variant = ButtonVariant.Primary }` marking the current page (spec §3.4: current Pagination page = `SelectionFill`, and ButtonGroup Do/Don't: "Don't fake selection in a ButtonGroup"); `:463-480` Left/Center/Right/Justify as independent Toggles (Toggle spec: one-of-N is `SegmentedControl`); `:240-254` icon-only Buttons with no tooltip (spec: required; a `Tooltip` control exists — `Controls/Tooltip.cs`); `:615` demo label uses `FontWeight = 500` (banned §4).
- Spec §: actions.md ButtonGroup/Toggle Do/Don't, §2/§3.4, §4, §8.
- Current: sections demonstrate exactly what the specs forbid, so the demo will fight the spec during the conformance sweep. Voice check otherwise passes: sentence case throughout, no ALL-CAPS, no "OK/Submit" labels ("Save as", "Delete project?" ✔); minor: "Prev" abbreviation in the pager.
- Required: demo sections model the sanctioned compositions.
- Fix sketch: mixed-variants → one-variant group; vertical section → delete or reframe as plain Stack; pager → Pagination/SelectionFill story; alignment → SegmentedControl cross-link; add tooltips to icon-only buttons; 500 → 600.

### Demo/test gaps

Demo (`ButtonsDemos.cs`) — present: all five Button variants, disabled row (all variants), explicit/full width, icon+label incl. trailing, icon-only, in-context card; Toggle states/disabled/toolbar/Swap-content; ToggleSwitch states/disabled/labels/settings card; Swap variants/text faces/all four animations. Missing:
- Button: no sm/md/lg sizes (A-7 — no API), no Busy/loading (A-13 — no API), no min-width/64px case, no focus-visible walkthrough.
- ButtonGroup: no disabled-segment case, no sm/lg group, no icon-only segments ("Copy/Cut/Paste" per spec copy guidance); the sections it does have are the A-31 anti-patterns.
- Toggle: no icon-only Toggle (the primary spec use case, B/I/U as 16px glyphs) and no tooltips anywhere; "States" section labels the states ("Off"/"On") rather than a property name (spec: label names the property).
- ToggleSwitch: no async-apply/revert pattern illustration (spec's Busy row).
- Swap: no CellSm/toolbar-size example; every Swap needs manual 40×40 (A-29).

Tests —
- Button: 6 structural tests in `BasicControlsTests.cs:87-135` (default variant, variants exist, measure height, icon-only square/explicit-height, icon+text padding). No state-color, disabled, keyboard, or busy tests.
- **ButtonGroup: zero tests.**
- Toggle (`ToggleTests.cs`, 6): all hosted-content/Swap-drive focused; nothing on checked fill recipe, hover/pressed, disabled-keeps-accent.
- ToggleSwitch (`ToggleSwitchTests.cs`, 3): track color on click, thumb-moves-without-scheduler, click-outside-area; no keyboard (would fail — A-2), no disabled-on-keeps-accent (would fail — A-23), no label-click (would fail — A-25).
- Swap (`SwapTests.cs`, 20): good coverage — variants/chrome, hover recipes, all four animations incl. center-pivot and flip-squish, keyboard Space/Enter, measure. Missing: pressed step (A-28), duration default (A-27).

---

## Section C — Text input — findings

### Coverage note

Reviewed controls: TextBox, Textarea (+TextareaResize), InputGroup, NumberInput (+NumberInputStepper), PasswordInput (+PasswordVisibilityToggle), TagsInput, InputOTP, Field, AdornedInput; builders TextBoxBuilder / AdornedInputBuilder / InputGroupBuilder and the View factory entries; supporting framework surfaces read for verification: `Graphics/FocusRing.cs`, `Graphics/VisualTreeRenderer.cs` (ComputeContentArea), `Core/InputRouter.cs`, `Core/MessageLoop.cs`, `Theming/ThemeTokens.cs`, `Theming/DensityMetrics.cs`, `Theming/ThemeManager.cs`, `Theming/SurfaceStyles.cs`. Specs: working-tree `docs/win32ui/design-system.md` (§3, §3.6, §4, §5, §6, §7, §10, §13.3), `docs/win32ui/design/text-input.md`, `docs/win32ui/design/controls-catalog.md` rows 24–32. Prior audits cross-checked: `reviews/2026-07-02-render-theme-review.md`, `reviews/2026-07-08-theme-token-discipline-audit.md`, `reviews/2026-07-10-universal-token-model-design.md`. HotkeyInput is spec-only ("proposed — not yet implemented") and was skipped. All analysis is static (code reading); nothing was executed, so runtime-behavior findings (TI-1) cite the message-routing code paths as evidence.

Two previously-reported defects are now fixed and verified in code:
- **FIXED(2026-07-02 render-theme-review §TextBox.cs:494)** — single-line horizontal scroll now keeps the caret visible: `_scrollX` follow/clamp logic at `src/Darkraise.Win32UI/Controls/TextBox.cs:520-537`, with hit-testing adding the offset back (`TextBox.cs:932`).
- **FIXED(2026-07-02 render-theme-review §TextBox.cs:188)** — `HasError` is now a backed property that calls `InvalidateBoxStyle(animate: false)` (`TextBox.cs:196-208`).
- **FIXED(memory: textarea CRLF)** — CRLF handling is complete: `Text` setter feeds CRLF to the multiline EDIT (`TextBox.cs:114-125`), creation passes `ToCrlf` (`TextBox.cs:299`), and `SyncTextFromEdit` strips back to bare LF (`TextBox.cs:419`).
- The recent `AdornedInput` builder work (9a562b7) is coherent: `TextBoxBuilder.Adorn()` caches the wrapper (`Builder/TextBoxBuilder.cs:63-65`) so `Prefix` then `Suffix` on one builder share one `AdornedInput`; `LeadingIcon` produces the spec's 16px `ForegroundMuted` glyph (`Builder/AdornedInputBuilder.cs:35`). Residual footgun (not a defect per se): after upgrading, the original `TextBoxBuilder` still implicitly converts to the raw (now wrapped, Flat) TextBox if a caller stored it.
- `InputGroup.OnPaintContent` honors the content-box contract explicitly ("`area` is already the border-inset content box … must NOT subtract the border again", `InputGroup.cs:166-167`) — Textarea does not (TI-11).

### Findings

#### TI-1. Tab key is dead inside every text input (focus trap; Textarea inserts literal tabs) [P1] [M] [NEW]
- Control/File: TextBox + all composites — `src/Darkraise.Win32UI/Controls/TextBox.cs:692-698`, `TextBox.cs:31-80`; `src/Darkraise.Win32UI/Core/InputRouter.cs:148-168`; `src/Darkraise.Win32UI/Core/MessageLoop.cs` (no Tab pre-translation, no `IsDialogMessage`)
- Spec §: design-system §10 ("Full keyboard operability: Tab order follows visual order"); text-input Textarea keyboard ("`Tab` moves focus out (no literal tab insertion at 1.0)"); InputGroup keyboard ("Tab order: input → footer controls → out")
- Current: on focus the framework hands real Win32 focus to the offscreen EDIT — `OnGotFocus … NativeMethods.SetFocus(_editHandle)` (`TextBox.cs:696-697`) — so all WM_KEYDOWN goes to the EDIT's wndproc. The subclass proc intercepts only wheel, Enter, and Esc (`TextBox.cs:33-75`); everything else runs the native EDIT proc. The framework's Tab navigation lives in `InputRouter.HandleKeyDown` (`InputRouter.cs:152` `if (keyCode == 0x09)`), which only runs for keys delivered to the *Window's* wndproc — never reached while an EDIT holds native focus. Net effect: Tab cannot move focus out of any TextBox-family control, and in a multiline EDIT (Textarea) Tab inserts a literal tab character (native ES_MULTILINE behavior absent a dialog manager).
- Required: Tab/Shift+Tab must exit the field to the next/previous focusable; Textarea must not insert tab characters.
- Fix sketch: extend `EditSubclassProc` to intercept `WM_KEYDOWN`/`WM_CHAR` for VK_TAB (0x09) and forward to `owner.OwnerWindow.InputRouter.HandleKeyDown(0x09)` (mirroring the existing Enter/Esc pattern), swallowing the char so the multiline EDIT never sees `\t`. Add a regression test on the subclass decision table like `EnterSubmits_truth_table`.

#### TI-2. Input wells fill the page background, not `SurfaceSunken` [P1] [S] [NEW]
- Control/File: all six bordered shells — `TextBox.cs:447`, `AdornedInput.cs:142`, `NumberInput.cs:144`, `PasswordInput.cs:141`, `InputGroup.cs:124`, `InputOTP.cs:177` (all `Background = Tokens.Background`)
- Spec §: text-input intro ("Every control in this category fills with `SurfaceSunken`"); design-system §3.1 (`SurfaceSunken` = recessed wells)
- Current: `Background = Tokens.Background,` in every `ComputeBoxStyle`. `Tokens.Background` is the window/page background (`ThemeManager.cs:295 Background = surface.Background`), so an input's fill is pixel-identical to the page — the "recede into the surface" identity of the category does not exist. The `SurfaceSunken` token exists (`ThemeTokens.cs:40`) and is used by no control in this category. Aggravating: the default surface style maps it wrongly — `SurfaceSunken = (s, _) => s.Surface1` (`Theming/SurfaceStyles.cs:29`), i.e. a *hover step above* base rather than a recessed value below it, so the token itself also needs correcting to the §3.1 value (`#0E0F11` dark / `#EEF0F3` light).
- Required: well fill = `SurfaceSunken` on all six shells; fix the `SurfaceStyles` mapping to a genuinely sunken value.
- Fix sketch: swap `Tokens.Background` → `Tokens.SurfaceSunken` in the six `ComputeBoxStyle`s (and TextBox's offscreen-EDIT `WM_CTLCOLOREDIT` at `TextBox.cs:373` for consistency); retune `SurfaceStyles.SurfaceSunken`.

#### TI-3. TagsInput is a stub — nearly the whole spec/catalog behavior set is missing [P1] [L] [KNOWN(2026-07-02-render-theme-review:460, double border) + NEW (rest)]
- Control/File: `src/Darkraise.Win32UI/Controls/TagsInput.cs` (63 lines total)
- Spec §: text-input TagsInput (anatomy, states, keyboard, content); catalog row 30
- Current:
  - Inner `TextBox` is **not Flat** (`TagsInput.cs:22 _input = new TextBox { Width = 100, … }`) inside a bordered Panel (`ShowBorder = true; CornerRadius = 6` lines 17-18) → double-bordered input-in-input — KNOWN(2026-07-02:460), still present.
  - Chips are non-interactive `Badge`s (`TagsInput.cs:38-43`) — no `X` remove affordance, no removal at all (no `RemoveTag`, no click, no keyboard). Spec chip recipe (CellSm, `RadiusSm`, `Surface2`, Small 12px, 16px `X`) unmet.
  - Enter commit missing — the code admits it: `// Commit on comma. Enter is a no-op for now` (`TagsInput.cs:53-54`). The class XML doc *claims* "Pressing Backspace at an empty input removes the previous tag" (`TagsInput.cs:11`) but no Backspace handling exists anywhere — doc lies.
  - Paste "a, b, c" does not split (commit only fires when the text *ends* with a comma, `TagsInput.cs:55`).
  - No wrap-and-grow: horizontal `StackLayout` (`TagsInput.cs:20`) — Stack never wraps in this framework (design-system §13.5: wrapping is FlowLayout/WrapPanel only), so chips overflow the box.
  - No box states: no hover/focus-within/invalid/disabled recipes, no `HasError`, no duplicate `BorderHover` pulse (dupes are silently dropped, `TagsInput.cs:35`), no invalid-chip rendering, no chip Pop motion, no single-row variant.
  - Catalog row 30 describes all of the above as existing abilities — catalog does not match code.
- Required: rebuild per spec — flat ghost input in a FlowLayout well, chip control with remove glyph and keyboard selection, Enter/comma/paste commit, state recipes.
- Fix sketch: dedicated chip child control + FlowLayout; route Backspace/Left/Right/Delete through a subclassed inner Flat TextBox (needs TI-1's key-forwarding seam); `PerformLayout` on row growth. Until then, fix the XML doc and the catalog row.

#### TI-4. NumberInput lacks most of its documented interaction model [P1] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/NumberInput.cs` (all); catalog row 28
- Spec §: text-input NumberInput (states, keyboard, variants); catalog row 28 claims each of these exists
- Current, all missing with no code path:
  - Keyboard stepping — no key handling at all (arrows go to the native EDIT which ignores them). Spec: `Up`/`Down` = Step, `PageUp`/`PageDown` = 10×, `Ctrl+Up`/`Ctrl+Down` = max/min.
  - Focus-gated mouse-wheel stepping — absent (wheel is forwarded to the window scroller by the EDIT subclass).
  - Press-and-hold auto-repeat (~400ms then 150ms) — absent; single click per step (`NumberInputStepper.OnMouseDown`, `NumberInput.cs:278-293`).
  - Stepper pressed state (`Surface3`, 0ms) — absent; only hover `Surface2` (`NumberInput.cs:222-225`).
  - Clamp-on-commit + `Esc` restore — absent; free text silently parses to `0` (`Value` getter `NumberInput.cs:49`), no blur commit, `Cancelled` is forwarded but restores nothing.
  - Invalid state — `NumberInput` has no `HasError` property at all; a committed out-of-range/non-numeric value can never show the `Destructive` border.
  - `Plain` variant (stepper hidden) — no API.
- Required: implement the catalog row or cut it back to what exists.
- Fix sketch: subscribe `_input.FocusGained/FocusLost` for pre-edit snapshot + commit-clamp; intercept Up/Down/Prior/Next in the EDIT subclass seam (same seam as TI-1); FrameScheduler-driven auto-repeat with stop-on-leave (spec D2D note); add `ShowStepper` and `HasError`.

#### TI-5. Text selection painted as solid `Primary` with recolored substring redraw, not `SelectionFill` 14% [P2] [M] [NEW (control-level); token absence KNOWN(2026-07-10-universal-token-model-design:66)]
- Control/File: `TextBox.cs:560-586` (`ctx.FillRoundedRect(drawX + beforeW, textY, selectedW, lineH, 2f, Tokens.Primary.Base);` then re-`DrawText` of the selected run in `Tokens.Primary.Foreground`); `Textarea.cs:399-441` (`PaintLineSelection`, same recipe at `Textarea.cs:425`)
- Spec §: text-input intro ("inline text selection uses `SelectionFill` (`Primary.Base` at 14% alpha, straight source-over the well, text stays `Foreground`)"); TextBox D2D notes ("selection fill is drawn as run rectangles *behind* the text in one pass — never redraw recolored substrings on top"); design-system §3.4/§3.6
- Current: opaque `Primary.Base` fill painted OVER the already-drawn text, then the selected substring re-drawn on top in on-color — exactly the double-draw pattern the spec bans (and the codebase's own ghosting lesson). Also a literal `2f` corner radius on the selection rect.
- Required: 14% `SelectionFill` rectangle behind the run, text drawn once in `Foreground`, square (or token) corners.
- Fix sketch: draw selection rect first (`Primary.Base.WithAlpha(36)` until the `SelectionFill` token lands), then the single full-string `DrawText`; delete the substring redraw in both files.

#### TI-6. Focus treatment: 1px any-focus ring instead of the keyboard-only 3px/25% halo [P2] [M] [NEW (inputs); halo constants KNOWN(2026-07-10-universal-token-model-design:73)]
- Control/File: `Graphics/FocusRing.cs:20` (`public static FocusRing Input(ThemeTokens tokens) => new(tokens.Primary.Base, 1f, 0f);`); consumed on plain focus at `TextBox.cs:441-444`, `AdornedInput.cs:146`, `NumberInput.cs:148`, `PasswordInput.cs:146`, `InputGroup.cs:119-121`
- Spec §: text-input intro rule (1) ("the 1px `BorderFocus` border appears on *any* focus … while the 3px accent halo remains keyboard-only per §6"); design-system §6 Focus-visible ("keyboard focus only: 1px `BorderFocus` outline plus a 3px accent halo at 25% alpha outside the control bounds; mouse/pointer focus shows no ring")
- Current: border→Primary on any focus is correct, but every shell *also* draws a 1px `FocusRing.Input` on any focus (mouse included) and never draws the 3px 25% halo for keyboard focus. The framework already tracks the distinction — `Control.IsFocusVisible` is set by `InputRouter.cs:192/209` — and no control in this category reads it. InputOTP substitutes a thicker 1.5px active border (`InputOTP.cs:176`) with no halo at all.
- Required: any-focus = `BorderFocus` border only; `IsFocusVisible` adds the 3px halo at 25% alpha outside bounds (destructive-tinted while invalid); wrapper shells key the halo off the inner field's focus-visible state.
- Fix sketch: `FocusRing = IsFocusVisible ? new FocusRing(halo per §6) : null` (needs a focus-visible relay from inner Flat fields to wrappers — extend the `FocusGained` seam to carry `IsFocusVisible`).

#### TI-7. Disabled state: no 45% dim, border does not drop to `BorderSubtle`, hover still responds [P2] [M] [KNOWN(2026-07-02-render-theme-review:511) + NEW (hover-on-disabled, wrappers)]
- Control/File: `TextBox.cs:426-453` (`ComputeBoxStyle` never reads `Enabled`; content paint never dims); `NumberInput.cs:137-141` and `PasswordInput.cs:134-139` (`!Enabled ? Tokens.Border` — not `BorderSubtle`); `InputGroup` (no Enabled handling at all — nothing propagates to input/footer, unlike NumberInput/PasswordInput `ArrangeOverride`); `Core/InputRouter.cs:60-61` (hover set with no `Enabled` gate) vs `InputRouter.cs:81` (clicks correctly blocked)
- Spec §: design-system §6 Disabled ("Content and fills at 45% opacity; borders drop to `BorderSubtle`; no hover/press response"); per-control Disabled rows; §3.6 `DisabledOpacity` 0.45
- Current: a disabled TextBox renders pixel-identical to enabled (KNOWN, still true) and still lights `BorderHover` on hover because `InputRouter.HandleMouseMove` sets `IsHovered` regardless of `Enabled` and the box styles don't gate on it. NumberInput/PasswordInput dim only glyph colors (`ForegroundSubtle`, `NumberInput.cs:251`, `PasswordInput.cs:197`); no 45% recipe anywhere (repo grep: no 0.45 disabled constant outside DataGrid). InputOTP is closest (border→`BorderSubtle`, `InputOTP.cs:175`) but dims content by color swap, not opacity.
- Required: uniform §6 recipe: 45% content/fill opacity, `BorderSubtle` border, hover inert.
- Fix sketch: gate `IsHovered` application on `Enabled` in each `ComputeBoxStyle` (or gate hover in `InputRouter`); apply a layer-opacity dim (`DisabledOpacity` token when it lands per the 2026-07-10 design); propagate `Enabled` in `InputGroup` like the other wrappers.

#### TI-8. PasswordInput: focus border beats error, accent ring while invalid, and five spec behaviors missing [P2] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/PasswordInput.cs`
- Spec §: text-input PasswordInput (anatomy, states, keyboard); design-system §6 Invalid
- Current:
  - Border priority inverted: `_fieldFocused ? Tokens.Primary.Base : HasError ? Tokens.Destructive.Base` (`PasswordInput.cs:134-139`) — while typing in an invalid field the error border disappears. TextBox/AdornedInput/InputGroup order error first; PasswordInput alone inverts.
  - Ring while invalid stays accent: `FocusRing.Input(Tokens)` unconditionally (`PasswordInput.cs:146`) — spec: focus halo turns destructive while invalid (TextBox does this, `TextBox.cs:444`).
  - Reveal toggle always visible even when empty (spec: "Always visible when the box has text; hidden when empty") — no text gate anywhere in `PasswordVisibilityToggle`.
  - No auto-remask on focus loss (spec: "Reveal auto-resets to masked on focus loss") — `OnFieldFocusChanged` (`PasswordInput.cs:117-121`) only repaints.
  - Toggle is not a tab stop and has no Space/Enter activation (spec: "The reveal toggle IS a tab stop"); it is a plain click-only `Control` (`PasswordInput.cs:163-231`).
  - Caps-lock notice and strength meter absent (catalog row 29 lists both).
  - Disabled: toggle stays visible dimmed (`PasswordInput.cs:197`); spec: "the reveal toggle disappears entirely".
  - Toggle hover is a glyph recolor only; spec: `Surface2` circle, pressed `Surface3`.
- Required: reorder border priority (error > focus for the border color; focus ring goes destructive), gate/hide the toggle, auto-remask, make it focusable, add the caps-lock glyph; strength meter can trail.
- Fix sketch: mirror `TextBox.ComputeBoxStyle`'s priority; `_toggle.Visible = _input.Text.Length > 0`; remask in `FocusLost` when neither part has focus; `Focusable = true` + Space/Enter in `OnKeyDown`.

#### TI-9. InputOTP: hard-coded geometry, wrong type recipe (banned weight 500, no mono), and missing paste/grouping/invalid/busy [P2] [L] [NEW (control); mono/weight tokens KNOWN(2026-07-10-universal-token-model-design:71,83)]
- Control/File: `src/Darkraise.Win32UI/Controls/InputOTP.cs`
- Spec §: text-input InputOTP (anatomy, states, keyboard, variants); design-system §4 (no weight 500; mono via token), §5
- Current:
  - `private const int SlotW = 44; private const int SlotH = 52; private const int Gap = 8;` (`InputOTP.cs:17-19`) — spec: slot 40 (`CellLg`) × 48 (`CellLg + SpacingSm`), gap `SpacingSm`. Literals, off-spec values, and immune to the density axis.
  - Digits: `Tokens.FontSizeLg` (= 18, `DensityMetrics.cs:72`; spec Heading 20) at `Tokens.FontWeightMedium` (= **500**, `ThemeManager.cs:371` — §4 bans 500 outright; spec says 600) in the default UI face (`InputOTP.cs:190-191`; spec: Cascadia Mono — no `FontFamilyMono` token exists yet, KNOWN).
  - Active slot: 1.5px `Primary.Base` border (`InputOTP.cs:173-177`) instead of 1px `BorderFocus` + keyboard-only halo (see TI-6); no 90ms cross-fade on advance; no digit Pop.
  - Hover: spec "all slot borders → `BorderHover` together" — no hover handling at all.
  - `Ctrl+V` paste distribution — absent (`OnChar` filters control chars, `InputOTP.cs:100`; no WM_PASTE/clipboard path). Catalog row 31 claims it.
  - Grouped (3+3 with dash) and Masked variants — absent. Catalog row 31 claims both.
  - Invalid (all-slots `Destructive`, clear + refocus) and Busy (spinner + "Verifying…") — absent; no `HasError`.
  - Full-code state: spec — last slot shows a full-cell `Primary` 14% tint instead of a caret; code keeps the plain border/glyph. `Ctrl+A` select-all tint also absent.
  - Positives worth keeping: single focusable control ✓, auto-advance via append ✓, derived-frontier `ActiveIndex = Min(len, length-1)` ✓ (`InputOTP.cs:81`), Left/Right correctly ignored ✓, `Completed` on fill ✓.
- Required: tokenize geometry off `CellLg`/`SpacingSm`; Heading 20/600 mono digits; paste distribution; `HasError` + busy; grouping/masked or catalog cut-back.
- Fix sketch: derive slot metrics in `MeasureOverride` from `Tokens`; add `OnKeyDown` Ctrl+V → `Clipboard.GetText()` → `SetValue(Sanitize(...))` (Sanitize already strips whitespace; add dash stripping); add `Groups`/`Masked` props.

#### TI-10. Field: wrong label recipe, non-destructive required star, no error icon, error arrival shifts layout [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Field.cs`
- Spec §: text-input Field (anatomy, states, D2D notes); design-system §4, §10 (never color alone)
- Current:
  - Label drawn at `Tokens.FontSizeSm` (12) with `fontStyle: 1` (bold style flag) (`Field.cs:123-135`) — spec: Emphasis 14px / weight 600. Wrong size token, and style-flag bold both fakes the weight ramp and invites the §11 measurement-mixing trap.
  - Required marker: `var labelText = Required ? Label + " *" : Label;` (`Field.cs:121`) drawn in one `Foreground` pass — spec: the `*` is `Destructive` (glyph + color so meaning is not color-alone).
  - Error strip is text-only (`Field.cs:138-156`) — spec requires the 16px `circle-alert` glyph beside `Destructive` text; the spec's own accessibility row calls a color-only error a violation.
  - Reserved strip only exists while `Hint`/`Error` is non-empty (`UpdateReservedStrips`, `Field.cs:104-110`): a field with no hint gains 20px of bottom padding the moment an error is set → the form below shifts, which the spec explicitly bans ("Error replaces hint in the same reserved strip — validation never moves the layout below it").
  - Label click does not focus the input (no mouse handling; spec: label-as-target).
  - Disabled reflection absent (label/hint don't dim with the control); "(optional)" suffix variant absent; hint→error 90ms cross-fade absent (instant swap).
  - Strip metrics are literals: `LabelStrip = 22`, `FooterStrip = 20`, draw heights 18/16, `+ 2` offset (`Field.cs:77-80,132,142,152`) — spec derives strips from the type scale.
- Required: Emphasis 14/600 label; two-pass star in `Destructive`; error icon; reserve the footer strip whenever a hint *or the possibility of error* exists (make reservation sticky or opt-in `HasFooter`); label-click focus.
- Fix sketch: measure label then draw ` *` as a second `Destructive` run; `IconPainter.Stroke(circle-alert)` before error text; keep bottom padding once any footer content has ever been declared; `OnMouseDown` in the label strip → focus `Input` (Field paints strips in the padding area, so hit-test y < contentArea top).

#### TI-11. Text inset: hand-rolled `SpacingSm + 1` ignores both the spec (SpacingMd 12) and the existing `InputPaddingX` token; retained-mode paint/hit-test off-by-one [P2] [M] [NEW]
- Control/File: `TextBox.cs:153` (`internal int InnerTextPadding => Tokens.SpacingSm + 1;`), `TextBox.cs:285,667` (EDIT geometry uses plain `Tokens.SpacingSm`), `Textarea.cs:208` (`PadX => Tokens.SpacingSm + 1`), `Textarea.cs:228-236` (`TextRegion` adds `Border + PadX` to `area`); `Graphics/VisualTreeRenderer.cs:72-73,477-488` (`OnPaintContent` receives the **border+padding-inset** content box); `Theming/DensityMetrics.cs:59` (`InputPaddingX = 10` — defined, never used by these controls)
- Spec §: text-input TextBox anatomy ("Text inset `SpacingMd` (12px) left and right", drops to `SpacingSm` only at CellSm); design-system §3.6 ("no control hand-rolls the factor"), §12 (DRUI020: numeric literals in padding positions)
- Current: three different horizontal insets coexist — painted text 9px (`SpacingSm + 1`), native EDIT sizing 8px (`SpacingSm`), theme token 10px (`InputPaddingX`, unused) — and the spec wants 12px (`SpacingMd`). The recent commits (a517100, e74f443, 5c8dc95) did align paint / hit-test / affix-inset on `InnerTextPadding` internally, but on the wrong value and with a `+1` magic constant.
  Additionally, in retained (visual-tree) mode `OnPaintContent` already receives a border-inset box (`ComputeContentArea` at `VisualTreeRenderer.cs:477`), so:
  - TextBox paints text at `contentArea.X + 9` = 10px from the control edge but `CharIndexFromPoint(x) = GetCharIndexFromX(x - InnerTextPadding + _scrollX)` (`TextBox.cs:932`) assumes 9px → click-to-caret is 1px off.
  - Textarea re-adds `Border` on top of the inset box (`TextRegion` x = `area.X + Border + PadX` → 11px painted) while its hit-test builds `TextRegion` from `(0,0,Width,Height)` (→ 10px) (`Textarea.cs:543-544`) — the historical double-shift is now an *inconsistent* double-shift: paint and hit-test disagree by 1px on both axes. (The comment on `TextBox.OnPaint` claiming "TextBox is always in HWND mode" at `TextBox.cs:608-611` is stale; retained mode is the normal path.)
- Required: one inset, token-driven (`SpacingMd`, or route through `InputPaddingX` and set it to 12), consumed identically by paint, hit-test, EDIT geometry, and affix inset; Textarea's `TextRegion` must not add `Border` to an already-inset area.
- Fix sketch: `InnerTextPadding => Tokens.InputPaddingX` (+ set token to 12); give paint and hit-test one shared origin helper that accounts for the border in both modes; drop `Border` from `TextRegion` and pass the same rect to both callers.

#### TI-12. TextBox clear button: no hover/focus gate, no hover circle, Esc chain and busy spinner missing [P2] [M] [NEW]
- Control/File: `TextBox.cs:156` (`ClearButtonVisible => ShowClearButton && !IsReadOnly && _text.Length > 0;`), `TextBox.cs:598-604` (glyph recolor only), `TextBox.cs:53-57` (Esc → `Cancelled` only)
- Spec §: text-input TextBox anatomy ("shown only when the box has text AND is hovered or focused"; "its own hover paints a `Surface2` circle"), states (clear-button pressed `Surface3`, busy suffix `Spinner`), keyboard ("`Esc` first clears an in-progress selection, then (if clearable) clears the text"); catalog row 24 claims the gate and the busy spinner
- Current: the `×` renders whenever text exists — even on an unhovered, unfocused field; hover is a `ForegroundMuted → Foreground` recolor with no `Surface2` circle and no pressed `Surface3`; Esc only fires the `Cancelled` event when a handler is attached (`TextBox.cs:53`) — it never clears the selection nor the text; there is no busy/spinner suffix mode at all. (Correct per spec: not a tab stop ✓, 24px-ish forgiving hit strip ✓ `TextBox.cs:828-834`.)
- Required: visibility `text && (hovered || focused)`; `Surface2`/`Surface3` circle states with 90ms fades; Esc → collapse selection, else clear when clearable, else `Cancelled`; a `Busy` property that swaps the suffix to a 16px Spinner and hides the clear button.
- Fix sketch: extend `ClearButtonVisible` with `(IsHovered || _editHasFocus)`; draw an ellipse behind the glyph on `_clearHovered`; handle Esc in `EditSubclassProc` before the `Cancelled` branch (EM_GETSEL → EM_SETSEL collapse, then `OnClearClicked`).

#### TI-13. Focus border colors bypass the `BorderFocus` token [P3] [S] [NEW]
- Control/File: `TextBox.cs:434`, `AdornedInput.cs:137`, `NumberInput.cs:139`, `PasswordInput.cs:136`, `InputGroup.cs:116`, `InputOTP.cs:173` (all `Tokens.Primary.Base`); also `FocusRing.Input` (`FocusRing.cs:20`)
- Spec §: design-system §3.3 (`BorderFocus` = focused outline token), §12 (tokens only)
- Current: every focused border is `Tokens.Primary.Base` directly; `Tokens.BorderFocus` exists (`ThemeTokens.cs:57`) and is unused here. Same value today, but a preset/theme that redefines `BorderFocus` would miss every text input.
- Required: `Tokens.BorderFocus` for the focused border (and the halo per TI-6).
- Fix sketch: mechanical substitution in the six `ComputeBoxStyle`s.

#### TI-14. Caret is 1.5px, spec says 1px `Foreground` bar [P3] [S] [NEW]
- Control/File: `TextBox.cs:512` (`const float caretW = 1.5f;`), `TextBox.cs:594`; `Textarea.cs:467` (`ctx.FillRectangle(cx, cy, 1.5f, lineH, …)`); `InputOTP.cs:202` (`ctx.DrawLine(…, 1.5f)` + literal `SlotH * 0.45f` height)
- Spec §: text-input TextBox anatomy ("Caret: 1px `Foreground` bar"); D2D notes ("Pixel-snap the 1px border and the caret")
- Current: 1.5px caret everywhere; a 1.5px un-snapped bar anti-aliases into a soft 2px stroke.
- Required: 1px pixel-snapped `Foreground` caret; OTP caret centered per spec.
- Fix sketch: width 1f + `MathF.Round` on x (the codebase already documents the technique at `NumberInput.cs:228-230`).

#### TI-15. Placeholder disappears on focus [P3] [S] [NEW]
- Control/File: `TextBox.cs:470` (`if (string.IsNullOrEmpty(_text) && !_editHasFocus && …)`), `Textarea.cs:316` (`!IsFocused`)
- Spec §: text-input TextBox states — Rest lists the placeholder; Focus row changes border/caret only (nothing hides the placeholder); web-parity intent throughout the spec
- Current: focusing an empty field blanks the placeholder, losing the format example exactly when the user is about to type.
- Required: placeholder remains while the value is empty, regardless of focus.
- Fix sketch: drop the focus condition from both paint guards (caret already paints over it fine).

#### TI-16. Textarea counter: no Warning threshold, Caption size off, grip/counter corner collision [P3] [S] [NEW]
- Control/File: `Textarea.cs:486-506` (`color = MaxLength > 0 && Text.Length >= MaxLength ? Tokens.Destructive.Base : Tokens.ForegroundSubtle;`), `Textarea.cs:210` (`CounterStripHeight => (int)Tokens.FontSizeSm + 8`), `Textarea.cs:244` + `Textarea.cs:508-519` (grip in the same bottom-right corner the counter right-aligns into)
- Spec §: text-input Textarea (counter thresholds "`ForegroundSubtle` normally, `Warning` base at ≥90% of `MaxLength`, `Destructive` at the limit"; Caption 11px; "mutually exclusive with the counter corner — when both are on, the counter shifts left by `SpacingLg`")
- Current: two-state color (no `Warning` at 90%); `FontSizeSm` = 12 vs Caption 11 (Caption token doesn't exist yet — KNOWN(2026-07-10) ramp work); literal `+ 8` strip padding; enabling `Resize=Vertical` + `ShowCounter` overlaps grip and counter glyphs. Reserved counter strip itself ✓ (`CounterStripHeight` participates in measure/TextRegion).
- Required: three-threshold color with 90ms fades; counter shifts left `SpacingLg` when the grip is on.
- Fix sketch: `len >= max ? Destructive : len >= 0.9*max ? Warning : ForegroundSubtle`; subtract `Tokens.SpacingLg` from the counter width when `EffectiveResizeEnabled`.

#### TI-17. Hairline tokens and geometry: stepper/footer dividers use `Border` not `BorderSubtle`; InputGroup divider is inset and un-snapped [P3] [S] [NEW]
- Control/File: `NumberInput.cs:230-231` (`ctx.FillRectangle(… Tokens.Border)` ×2 — column + half dividers), `InputGroup.cs:170` (`ctx.DrawLine(area.X + Pad, y, area.Right - Pad, y, Tokens.Border, 1f);`)
- Spec §: text-input NumberInput anatomy ("separated … by a 1px `BorderSubtle` hairline … with a 1px `BorderSubtle` hairline between them"); InputGroup anatomy ("Footer divider: 1px `BorderSubtle` hairline, full inner width"); D2D notes ("the divider hairline is pixel-snapped")
- Current: both use the heavier `Tokens.Border`; InputGroup's divider is inset by `SpacingSm` per side (spec: full inner width) and drawn with `DrawLine` centered on an integer y — the exact anti-aliasing smear the NumberInput code comments warn about (`NumberInput.cs:228-230`); NumberInput's own dividers are correctly snapped `FillRectangle`s.
- Required: `BorderSubtle`, full width, snapped 1px fill.
- Fix sketch: swap token; replace `DrawLine` with a `FillRectangle(area.X, MathF.Round(y), area.Width, 1f, …)`.

#### TI-18. NumberInput stepper geometry: 28px column (spec `CellSm` 24), 12px chevrons (spec 16px), `ForegroundSubtle` at-bound dim (spec 45% opacity) [P3] [S] [NEW]
- Control/File: `NumberInput.cs:15` (`private const int StepperWidth = 28; // web … w-7`), `NumberInput.cs:233` (`const float icon = 12f;`), `NumberInput.cs:249-253` (`!active ? Tokens.ForegroundSubtle`)
- Spec §: text-input NumberInput anatomy ("Stepper column: docked right, `CellSm` (24px) wide"; "Chevrons: 16px Lucide"), states ("At bound: the unusable chevron renders at 45% opacity")
- Current: web-era literals; at-bound dim is a color swap to a token reserved for placeholders/decoration rather than the §3.6 `DisabledOpacity` treatment. Hover recipe itself is correct (`Surface2` fill + `Foreground` chevron, `NumberInput.cs:222-225,252`).
- Required: `Tokens.CellSm` width, 16px glyphs, 45% opacity dim on the exhausted half only (never both — code already keeps the other half live ✓ `RefreshStepperBounds`).
- Fix sketch: token substitution; opacity via glyph color `.WithAlpha(115)` until `DisabledOpacity` exists.

#### TI-19. Magic default sizes in `MeasureOverride` and shells [P3] [S] [NEW]
- Control/File: `TextBox.cs:947` (`Math.Min(200, available.Width)`), `Textarea.cs:257` (`Math.Min(360, …)`), `InputGroup.cs:135` (`Math.Min(420, …)`), `PasswordInput.cs:15,191` (`ToggleWidth = 36`), `InputOTP.cs:17-19` (see TI-9), `TagsInput.cs:19,22` (`Padding(6)`, ghost `Width = 100`)
- Spec §: design-system §12 (no literal sizes; DRUI020 flags numeric literals in size positions), §5
- Current: un-tokened default widths and paddings across the category. Height defaults are correct (`Tokens.ControlHeight` = `Cell` ✓ `TextBox.cs:946`).
- Required: token- or content-derived defaults (or `[ThemeExempt]` with a stated reason where a default width is genuinely arbitrary).
- Fix sketch: batch cleanup alongside the DRUI020 sweep.

#### TI-20. AdornedInput: tab order is prefix → suffix → field; interactive-affix focus doesn't drive focus-within [P3] [M] [NEW]
- Control/File: `AdornedInput.cs:92-115` (`SetAffix` re-adds `_input` last, so child order = prefix, suffix, input), `AdornedInput.cs:127-131` (focus-within tracks only `_input`)
- Spec §: text-input AdornedInput keyboard ("interactive affixes are their own tab stops in visual order (prefix → field → suffix)"), states ("Focus-within: … whenever the inner field holds focus"); InputGroup's analogous rule includes footer controls
- Current: the dock-order workaround (Fill child must be last) puts a focusable suffix *before* the field in tree order, so Tab visits suffix → field, reversing visual order; and focusing a suffix control (e.g. a clear Button) drops the shell's focus-within border because only `_input.FocusGained/FocusLost` are wired. Same class of gap in `InputGroup` (`InputGroup.cs:30-31` — footer focus doesn't hold `_focusWithin`).
- Required: traversal prefix → field → suffix; shell border stays `BorderFocus` while any inner part has focus.
- Fix sketch: either a `TabIndex` seam in `FocusManager.GetNextFocusable` or explicit next/prev overrides on the wrapper; subscribe descendant focus events (a generic focus-within notification on `InputRouter.SetFocus` would serve InputGroup too).

#### TI-21. Motion recipes absent across the category [P3] [M] [NEW]
- Control/File: `NumberInputStepper` (hover/press paint instantly, `NumberInput.cs:222-235`); `InputOTP` (no digit Pop, no 90ms border cross-fade on advance); `InputGroup` footer swap (instant detach/attach, `InputGroup.cs:58-73`; spec: 150ms cross-fade); `Field` hint↔error (instant, spec 90ms); clear-button/spinner fades (absent)
- Spec §: text-input Motion sections per control; design-system §7
- Current: box-border transitions ride `InvalidateBoxStyle` (animated ✓ for hover borders), but the listed sub-element states apply instantly with plain `Invalidate()`.
- Required: §7 micro fades for sub-element states; instant is correct only for auto-grow, value changes, mask swap, and text-driven geometry (which the code gets right ✓).
- Fix sketch: route sub-element state colors through the `TransitionEngine` the box style already uses.

#### TI-22. Textarea `SubmitOnEnter` enables the banned Enter-submits mapping; demo ships it as the composer default [P3] [S] [NEW]
- Control/File: `TextBox.cs:26-29,131-136` (`EnterSubmits`: multiline + `SubmitOnEnter` → Enter submits, Shift+Enter newline); demo `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs:649,673` (`composer.Input.SubmitOnEnter = true`)
- Spec §: text-input Textarea keyboard ("`Enter` inserts a newline; **`Ctrl+Enter` submits** — the inverse mapping breaks prose entry and is banned"); Do/Don't ("Don't make plain `Enter` submit a multi-line control"); InputGroup keyboard (`Ctrl+Enter` submits)
- Current: the default is compliant (Ctrl+Enter), but the API offers the banned inversion and the flagship chat-composer demo turns it on.
- Required: either remove `SubmitOnEnter` from the multiline path, or amend the spec if chat-composer Enter-to-send is an intended sanctioned exception — spec and code must agree.
- Fix sketch: raise to design decision; at minimum change the demo to the spec mapping.

#### TI-23. PasswordInput copy semantics: ES_PASSWORD blocks Copy even while revealed; context menu offers a Copy that no-ops [P3] [S] [NEW]
- Control/File: `TextBox.cs:265-276` (`BuildEditStyle` bakes `ES_PASSWORD` at creation), `TextBox.cs:177-192` (`IsPassword` setter only repaints — style never changes), `TextBox.cs:875-899` (context menu enables Copy when a selection exists)
- Spec §: text-input PasswordInput keyboard ("Copy (`Ctrl+C`) is disabled while masked; cut is always disabled. Paste is always allowed")
- Current: masked-copy blocked ✓, cut blocked ✓, paste allowed ✓ — but because the native style is fixed at creation, Copy stays blocked after Reveal (spec implies revealed text is copyable), and the right-click menu shows an enabled "Copy" that silently does nothing on a password field.
- Required: consistent copy affordance: menu item disabled while masked; decide (spec-side) whether revealed text is copyable and align.
- Fix sketch: gate the menu item on `!IsPassword`; if revealed copy is wanted, toggle ES_PASSWORD via `EM_SETPASSWORDCHAR(0)` on reveal.

#### TI-24. `MaxLength` set after handle creation is inert [P3] [S] [NEW]
- Control/File: `TextBox.cs:128` (`public int MaxLength { get; set; }`), applied only in `CreateEditControlWithParent` (`TextBox.cs:328-329 if (MaxLength > 0) … EM_SETLIMITTEXT`)
- Spec §: text-input TextBox content ("`MaxLength` silently stops input at the limit") — implies it works whenever set
- Current: assigning `MaxLength` after the EDIT exists (e.g. from a view-model binding after first layout) never reaches the native control.
- Required: property setter forwards `EM_SETLIMITTEXT` when a handle exists.
- Fix sketch: convert to a backed property mirroring the `Text` setter pattern.

#### TI-25. Variant/catalog drift: TextBox "search" preset and size ramp don't exist; AdornedInput affix hit-clip fine [P3] [S] [NEW]
- Control/File: `TextBox.cs` (no Search preset — the demo composes it by hand via `LeadingIcon`; no CellSm/CellLg API, only raw `Height`, and the CellSm text-inset drop to `SpacingSm` has no code path); catalog row 24 ("default, flat, search; CellSm 24 / Cell 32 / CellLg 40")
- Spec §: text-input TextBox variants & sizes; catalog rows must match code (task rule 11)
- Current: variants in code = Default / `Flat` / `InlineHost` (InlineHost — a visible native EDIT for grid editing — is real and useful but appears in neither spec nor catalog); "search" and the three-step size ramp are catalog fiction. NumberInput's catalog "plain" variant likewise absent (TI-4), PasswordInput's "with strength meter" absent (TI-8), InputOTP's "grouped 3+3 / masked" absent (TI-9), TagsInput's "single-row" absent (TI-3).
- Required: either implement the presets/sizes or correct the catalog; document `InlineHost` (or mark it internal).
- Fix sketch: cheap wins — `TextBoxBuilder.Search()` (LeadingIcon(Search) + clearable + "Search…" placeholder) and a `Size(CellSm|Cell|CellLg)` builder that sets height + inset.

### Demo/test gaps

**Demos** (`samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs` — good breadth: states/widths/heights/constraints/clear/affixes/in-context for most controls):
- InputGroup demo violates its own spec's footer rules: 32px (`Cell`) ghost buttons and `Height = 44`/`40` literal footers (`TextInputDemos.cs:687-696,726,784`) where the spec mandates `CellSm` (24px) footer controls; and it showcases the banned `SubmitOnEnter = true` mapping (TI-22).
- No focus-visible/keyboard walkthrough section anywhere in the category (halo behavior is unverifiable by eye today — TI-6).
- Missing-feature demos are consistently absent rather than stubbed: no busy/spinner state (any control), no NumberInput invalid or Plain, no PasswordInput reveal-state/caps-lock/strength, no OTP grouped/masked/invalid/busy, no TagsInput removal (feature absent), no Field optional-marker or error-icon example, no size-ramp (CellSm/CellLg) section.
- The TextBox "Disabled" tile (`TextInputDemos.cs:76-84`) currently renders pixel-identical to enabled because of TI-7 — the demo can't catch what the control doesn't paint.

**Tests** (`tests/Darkraise.Tests/Win32UI/`):
- No `TagsInputTests` and no `FieldTests` at all — the two least-conformant controls are also the two untested ones.
- `NumberInputTests` has exactly two facts (FP-noise rounding, min/max clamp) — nothing pins stepper enable/disable at bounds, and nothing will pin keyboard/wheel/auto-repeat/commit-clamp once TI-4 lands.
- `TextBoxSeamTests` covers Enter truth table + clear-button visibility/click; no seam test for Esc behavior, `MaxLength` late-set (TI-24), or the paint/hit-test inset agreement (TI-11 would have been caught by a "CharIndexFromPoint inverse of caret x" property test).
- `TextareaTests` covers rows/auto-grow/counter-format/resize geometry well; no CRLF round-trip test (`Text = "a\nb"` → getter returns bare LF) even though the conversion is load-bearing, and no counter-threshold-color test (would catch the missing Warning tier, TI-16).
- `InputOtpTests`, `PasswordInputTests`, `AdornedInputTests`, `InputGroupTests` exist; none assert token usage (fills/borders), which is where most of this category's drift lives — consider a shared box-style assertion helper (`ComputeBoxStyle` is testable without HWNDs, as `InputGroupTests.SetFocusWithinForTest` shows).

---

## Section D — Date/time + range — findings

Scope: DateInput, TimePicker, DatePicker, Calendar (docs/win32ui/design/date-time.md); Slider, RangeSlider (proposed), AngleSlider, RatingGroup, ColorPicker (docs/win32ui/design/range-pickers.md); foundations from docs/win32ui/design-system.md (working-tree versions). Code: src/Darkraise.Win32UI/Controls + Builder. Prior audits cross-checked: reviews/2026-07-02-render-theme-review.md, reviews/2026-07-08-theme-token-discipline-audit.md.

### Coverage note

Read in full: Slider.cs, SliderThumbShape.cs, AngleSlider.cs, RatingGroup.cs, DateInput.cs, TimePicker.cs, DatePicker.cs, DateTimeFormat.cs, Calendar.cs, ColorPicker.cs, ColorPickerParts.cs, ColorMath.cs, SliderBuilder.cs; spot-read: ListBox.cs (TimePicker dropdown columns), InputRouter.cs/HitTestEngine.cs (disabled-input semantics), ThemeManager.cs/DensityMetrics.cs (font tokens), View.cs, RangeDemos.cs, DateTimeDemos.cs, and the five test files (CalendarTests, TimePickerTests, DatePickerTests, RatingGroupTests, ColorPickerTests).

**Verified conforming (no finding):**
- Calendar selected day = solid `Primary.Base` + `Primary.Foreground` numeral (Calendar.cs:367-369, 400-401) — matches the §3.4 solid binary recipe exactly.
- Culture support (task item 7): Calendar day headers and month names derive from `Culture`/`CurrentCulture` (`DeriveDayHeaders`, `AbbreviatedMonthNames`, `ToString("MMMM yyyy", EffectiveCulture)` — Calendar.cs:33-37, 120-124, 282); DatePicker formats via `_culture ?? CultureInfo.CurrentCulture` (DatePicker.cs:123) and forwards Culture to its Calendar (DatePicker.cs:50-51, 238). Covered by tests `Culture_LocalizesDayHeaders/_LocalizesMonthTitle/_YearView_UsesCultureMonthAbbreviations`. **FIXED** relative to the pre-2026-07-02 hardcoded English. Residual gaps: DR-27 (FirstDayOfWeek), DR-19 (pattern order).
- ColorPicker is HSV-authoritative and preserves hue through black/grey (ColorPicker.cs:315-323 `if (hsv.S > 0 && hsv.V > 0) _h = hsv.H;`) — spec-conformant; hex accepts 3/4/6/8 digits, optional `#`, any case (ColorMath.cs:21-49); SV square arrows 1%/Shift 10% and hue strip 1°/10° keyboard nudges implemented (ColorPickerParts.cs:176-197, 429-446); Enter commits / Esc reverts via `Submitted`/`Cancelled` (ColorPicker.cs:250-251).
- **FIXED(2026-07-02 review):** TimePicker dropdown hover invisibility — ListBox hover now paints `Surface3` with an explicit overlay-rule comment (ListBox.cs:255-257). AngleSlider missing mouse capture — now captures via `InputRouter.Capture` (AngleSlider.cs:86-89). ColorPicker white preset borderless-on-white — `ComputeBoxStyle` now always paints a 1px outline with a dark-mode `BorderHover` fallback (ColorPickerParts.cs:270-283); the old `BorderWidth = 0` branch is gone (see DR-36 for the now-dead property).
- RatingGroup readonly keeps full contrast and arrow cursor (RatingGroup.cs:76-84) per "readonly is display, not disabled".

Severity legend: P0 none found (nothing crashes or corrupts); P1 = breaks a load-bearing design-system rule or leaves a specced control materially unusable per spec; P2 = visible divergence from the category spec; P3 = polish/token-discipline/detail.

### Findings

#### DR-1. Slider has no vertical orientation [P1] [M] [KNOWN(flagged 2026-07-10, unedited)]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs (whole file)
Spec §: range-pickers.md "Slider — Variants & sizes" + "Anatomy" + "Do/Don't"; controls-catalog.md Range & pickers row
Current: The control is horizontal-only. There is no `Orientation` member; hit mapping is X-only (`UpdateValueFromX`, Slider.cs:251-263), painting computes only `trackY = oy + (h - TrackHeight) / 2f` (Slider.cs:55) and fills left-to-right. `SliderBuilder` (Builder/SliderBuilder.cs) exposes Value/Range/Step/ThumbShape/Bind — no orientation.
Required: The spec passages that demand a vertical variant, quoted for the build-vs-trim decision:
- range-pickers.md:43-44 — "**Vertical** — mixer/equalizer stacks and tight side panels; identical anatomy rotated 90°, fill grows upward."
- range-pickers.md:38-39 — "Vertical sliders place it [the value tooltip] `SpacingSm` to the right." / "Minimum lengths: 120px horizontal, 96px vertical. The slider stretches along its axis; the cross axis is fixed."
- range-pickers.md:33 — ticks sit "(right of the rail when vertical)".
- range-pickers.md:98 — "**Do** use the vertical variant for level meters and mixers. **Don't** rotate labels with it; labels stay horizontal."
- controls-catalog.md:60 — variants column: "default horizontal, vertical, with ticks, small; Cell/CellLg/CellSm rows".
- range-pickers.md:8 (family grammar) — "Values always grow left-to-right, bottom-to-top, or clockwise."
Fix sketch: either add `Orientation` (axis-swap the track/fill/thumb math, fill anchored at the bottom, cross-axis fixed at `Cell`) or strike the vertical variant from range-pickers.md + catalog. The spec text is unhedged (unlike RangeSlider it carries no "proposed" marker), so as written the code is non-conformant.

#### DR-2. RangeSlider does not exist (spec-acknowledged) [P2] [L] [KNOWN(spec itself + 2026-07-10 flag)]
Control/File: RangeSlider — no file; `rg -il RangeSlider src/Darkraise.Win32UI/` returns nothing
Spec §: range-pickers.md "RangeSlider" (lines 110-203); controls-catalog.md:225
Current: No class, no builder, no demo, no tests.
Required: The spec is explicit about the status — range-pickers.md:112: "_Status: proposed — spec-complete, not yet implemented. Shares the Slider track/thumb machinery._" catalog:225 files it under proposed controls with the rationale: "The set ships only the single-value Slider; price, date-window, and min/max numeric filters (a data-manager staple) and audio trim have no control, and two NumberInputs lose the shared-scale, direct-manipulation feel a band needs."
Fix sketch: this is a documented product gap, not a divergence — the docs and code agree. Decision input: building it depends on DR-1 (it needs the same orientation/tooltip/tick machinery); if Slider is trimmed to horizontal-only, trim RangeSlider's vertical variant clause (range-pickers.md:145) in the same pass. No code defect to fix today.

#### DR-3. Slider has zero keyboard support [P1] [M] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:193-249
Spec §: range-pickers.md "Slider — Keyboard & accessibility" (84-91); design-system §10
Current: `Focusable = true` (Slider.cs:12) and a focus ring is painted, but there is no `OnKeyDown` override anywhere in the class — arrows, Shift+arrow, PageUp/PageDown, Home/End do nothing. Esc during a drag does not cancel/restore the pre-drag value (no pre-drag value is stored).
Required: "Left/Down = −Step, Right/Up = +Step; Shift+arrow = 10×Step; PageUp/PageDown = 10×Step; Home = Min, End = Max. Every key commits immediately" and "Esc during a drag cancels and restores the pre-drag value."
Fix sketch: add `OnKeyDown` mapping VK codes to `Value` steps (Slider is already commit-on-set via the Value setter); store `_preDragValue` on mouse-down and restore on VK_ESCAPE while captured.

#### DR-4. Slider rail uses Surface2, not the SurfaceSunken recessed well [P2] [S] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:62
Spec §: range-pickers.md "Anatomy — Rail" (26-28), states table (57); design-system §3.1 (`SurfaceSunken` = "Recessed wells: … scroll tracks")
Current: `ctx.FillRoundedRect(trackLeft, trackY, trackWidth, TrackHeight, trackRadius, Tokens.Surface2);` — Surface2 is a hover-step token, not the recessed-well token, and the category grammar ("the track is a recessed well (`SurfaceSunken`)", range-pickers.md:4-5) is the family's defining trait.
Required: rail fill `SurfaceSunken` in every state (including disabled, where "rail stays `SurfaceSunken`").
Fix sketch: one-token swap at Slider.cs:62; same swap applies to AngleSlider's ring (DR-13).

#### DR-5. Slider disabled recipe wrong — accent fill stays full-strength [P2] [S] [KNOWN(2026-07-02 review, "Disabled Slider dims only the thumb")]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:65-81, 88-94
Spec §: range-pickers.md states (62): "Disabled | Fill, thumb, and ticks at 45% opacity; thumb stroke drops to `BorderSubtle`; rail stays `SurfaceSunken`"; design-system §3.6 `DisabledOpacity` 0.45
Current: the accent fill is painted unconditionally with `Tokens.Primary.Base` (Slider.cs:71-80 — no `Enabled` check), so a disabled slider's filled portion keeps full saturation; the thumb hand-rolls a swap to `Surface2`/`Border` (Slider.cs:90-94) instead of dimming.
Required: fill + thumb + ticks at the named `DisabledOpacity` (0.45), stroke `BorderSubtle`, rail unchanged.
Fix sketch: gate the fill/thumb colors (or an opacity layer) on `Enabled`; use the central constant, not per-control literals.

#### DR-6. Slider ticks (marks, labels, snap row growth) unimplemented [P2] [M] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs (absent); Builder/SliderBuilder.cs (absent)
Spec §: range-pickers.md "Anatomy — Ticks" (33-35), variants (45), Do/Don't (96)
Current: no tick properties, no tick painting, no `CellLg` row growth. (Value snapping to `Step` during drags does exist — Slider.cs:261.)
Required: optional 1×4px `Border` marks below the rail at tick intervals, optional Caption 11px `ForegroundSubtle` labels under major ticks, row grows to `CellLg` when shown, drag snaps to ticks.
Fix sketch: `ShowTicks`/`TickInterval` (+ optional labels) painted in `OnPaintContent`; adjust `MeasureOverride` to `CellLg` when on.

#### DR-7. Slider value tooltip while dragging missing [P2] [M] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs (absent)
Spec §: range-pickers.md "Anatomy — Value tooltip" (36-38), Motion (71), Do/Don't (97)
Current: no tooltip of any kind during drags or after keyboard changes.
Required: a `SurfaceOverlay` + 1px `Border` + `RadiusMd` + Raise 2 tooltip floating `SpacingSm` above the thumb while dragging (and 800ms after a keyboard change), value formatted with a `ValueFormat`, dismissed on capture loss (not just mouse-up).
Fix sketch: reuse the framework Tooltip surface as a follow-the-thumb overlay; add a `ValueFormat` func property (also needed by ticks' labels).

#### DR-8. Diamond thumb detaches from the track under ancestor transforms [P2] [S] [KNOWN(2026-07-02 review :461)]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:154-178
Spec §: design-system §11 (transform pivots via world-space `TransformPoint`; D2D post-multiplies)
Current: still present — the Diamond case does `ctx.ResetTransform(); ctx.Rotate(45f); ctx.Translate(absCx, absCy);` after manually summing `c.X/c.Y` up the parent chain (Slider.cs:158-173). `ResetTransform` discards any ancestor render transform (Viewbox scale, Transition/Animate effect space, snapshots), so the diamond draws at its resting position while the rest of the slider animates.
Required: rotate about the thumb's world-space center derived from the CURRENT transform (`TransformPoint`), never `ResetTransform` + manual walks.
Fix sketch: `var world = ctx.TransformPoint(cx, cy);` then translate/rotate/translate-back around `world` composed onto the existing transform (pattern already used by IconPainter's rotation).

#### DR-9. Slider thumb stroke uses Surface3 instead of Border [P3] [S] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:98, 103, 108
Spec §: range-pickers.md anatomy (30-31): "a 16px circle, fill `Primary.Base`, **1px `Border` stroke** to cut it out from the fill behind it… the handle fill stays `Primary.Base` with the 1px `Border` cut-out in every shape" (51-52); states: disabled stroke `BorderSubtle`
Current: `thumbBorder = Tokens.Surface3` in rest/hover/pressed; `Tokens.Border` only when disabled — inverted relative to spec.
Required: stroke `Border` normally, `BorderSubtle` when disabled.
Fix sketch: swap the two tokens in the state ladder at Slider.cs:88-109.

#### DR-10. Slider focus halo rings the whole row, not the thumb [P3] [S] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:44-45
Spec §: range-pickers.md states (60): "1px `BorderFocus` outline plus the 3px 25%-alpha accent halo drawn around the **thumb circle only**, not the whole row."
Current: `ComputeBoxStyle` returns `FocusRing.Default(Tokens)` — the box-model ring around the entire control bounds.
Required: focus treatment drawn around the thumb circle.
Fix sketch: drop the BoxStyle ring; paint a stroked circle + halo at the thumb center in `OnPaintContent` when `IsFocusVisible`.

#### DR-11. Slider missing Small ladder, Invalid state, and animated jumps; metric literals [P3] [M] [NEW]
Control/File: Slider — src/Darkraise.Win32UI/Controls/Slider.cs:16-21, 193-205, 265-270
Spec §: range-pickers.md variants (46-47: "Small (`CellSm` row, 12px thumb, 3px rail)"), states (63: Invalid = `Destructive.Base` fill/thumb + message), Motion (68-72: track-click jump animates 150ms ease-in-out; programmatic `Value` changes tween 150ms), anatomy (39: minimum length 120px)
Current: fixed consts `TrackHeight = 4`, `ThumbDiameter = 16` (Slider.cs:17-18); height always `Tokens.ControlHeight` (265-270); no `IsInvalid`; mouse-down jumps instantly (`UpdateValueFromX` at Slider.cs:202) and programmatic sets repaint with no tween; no minimum-length enforcement.
Required: per spec above. (The 4px/16px values themselves match spec; the gap is the missing Sm variant + no token/density routing.)
Fix sketch: size ladder keyed off a `Size` enum; `IsInvalid` recoloring; route the track-click jump through `TransitionEngine` (drag keeps live tracking).

#### DR-12. AngleSlider zero is at 3 o'clock (math convention), spec demands 12 o'clock [P1] [S] [NEW]
Control/File: AngleSlider — src/Darkraise.Win32UI/Controls/AngleSlider.cs:60-62, 113-119
Spec §: range-pickers.md "AngleSlider — Anatomy" (215-216): "0° is at 12 o'clock and positive angles run clockwise (screen convention; matches rotation handles in design tools)"; Do/Don't (275): "**Don't** mix math convention (0° at 3 o'clock) into some dials."
Current: thumb position `tx = cx + cos(rad)*r; ty = cy + sin(rad)*r` and input `Atan2(y - cy, x - cx)` — 0° renders at 3 o'clock, 90° at 6 o'clock.
Required: 0° at 12 o'clock, clockwise positive.
Fix sketch: offset by −90° in both directions (`rad = (ValueDegrees - 90) * PI/180`; `ValueDegrees = atan2(...) * 180/PI + 90`, normalized).

#### DR-13. AngleSlider anatomy largely unimplemented (sweep fill, recessed ring, readout, origin notch) [P1] [M] [NEW]
Control/File: AngleSlider — src/Darkraise.Win32UI/Controls/AngleSlider.cs:49-67
Spec §: range-pickers.md anatomy (211-226), content (259-261)
Current: paints only (a) a ring in `Tokens.Border` at 2px (`ctx.DrawEllipse(..., Tokens.Border, 2f)` — AngleSlider.cs:57), (b) a 12px plain thumb (:63), (c) a 4px `ForegroundMuted` center dot (:66). Missing: the `Primary.Base` sweep arc from 0° to the value (the control's entire value display), the ring in `SurfaceSunken` at 4px, the centered "135°" Body readout, and the 1×4px origin notch at 12 o'clock. The center dot is not in the spec at all.
Required: ring track = 4px `SurfaceSunken` circular stroke; sweep = `Primary.Base` 4px arc with rounded caps; 12px `Primary.Base` thumb with 1px `Border` stroke; Body 13px `Foreground` "N°" readout centered (hidden at compact size); origin notch in `Border`.
Fix sketch: arc path geometry rebuilt only on angle change (spec D2D note 279-281); drop the center dot; add `ShowReadout`/compact sizing.

#### DR-14. AngleSlider has no keyboard support [P1] [S] [NEW]
Control/File: AngleSlider — src/Darkraise.Win32UI/Controls/AngleSlider.cs (no OnKeyDown)
Spec §: range-pickers.md keyboard (263-265): "Right/Up = +Step (default 1°), Left/Down = −Step; Shift+arrow = 15°; Home = 0°. Values wrap across 0/360."
Current: `Focusable = true` (:18) but no key handling whatsoever.
Required: per spec; single tab stop (already one control).
Fix sketch: `OnKeyDown` adjusting `ValueDegrees` (the setter already normalizes/wraps and raises `ValueChanged`).

#### DR-15. AngleSlider implements no interaction-state recipes [P2] [M] [NEW]
Control/File: AngleSlider — src/Darkraise.Win32UI/Controls/AngleSlider.cs:47, 63
Spec §: range-pickers.md states table (237-244); design-system §6 ("A control that skips a state is a bug.")
Current: `ComputeBoxStyle() => BoxStyle.Default` — no focus ring despite being focusable; thumb is always `Primary.Base` (no `Primary.Hover`/`Pressed`); no disabled dimming of sweep/thumb/readout (mouse handlers check `Enabled` but painting ignores it); no 1px `Border` thumb stroke; no pressed readout weight change.
Required: hover `Primary.Hover` (90/140ms), pressed `Primary.Pressed` instant, circular focus ring "just outside the ring track — not the bounding square", disabled 45% with notch to `BorderSubtle`.
Fix sketch: state ladder in paint like Slider's; circular focus = stroked ellipse at 25% alpha per D2D note (283).

#### DR-16. AngleSlider missing Step snapping, Alt bypass, compact variant, shorter-arc tween [P3] [M] [NEW]
Control/File: AngleSlider — src/Darkraise.Win32UI/Controls/AngleSlider.cs
Spec §: range-pickers.md variants (229-234), motion (249-253)
Current: no `Step` property (drag is continuous 1:1); no Alt-to-bypass; no compact 48px variant/readout hiding; programmatic value changes repaint instantly rather than animating along the shorter arc over 150ms. Note `AngleTween.cs` already exists in Controls/ (used for icon chevrons) and implements exactly the shorter-arc easing needed.
Required: per spec.
Fix sketch: add `Step` (snap in `UpdateAngle` + keyboard), reuse `AngleTween` for programmatic moves.

#### DR-17. RatingGroup stars are Warning amber — semantic-hue leakage [P1] [S] [NEW]
Control/File: RatingGroup — src/Darkraise.Win32UI/Controls/RatingGroup.cs:175
Spec §: range-pickers.md anatomy (300-302): "Filled glyph — solid fill in `Primary.Base`. Rating is *the user's current choice*… **the semantic amber is reserved for warnings and never decorates stars**"; Do/Don't (357): "**Don't** use `Warning` amber — semantic hues never decorate."; design-system §1.3 ("One accent, four meanings, no leakage")
Current: `var active = Tokens.Warning.Base;` — every filled/preview glyph is amber.
Required: `Primary.Base` committed, `Primary.Hover` for the hover preview, `Primary.Pressed` on press.
Fix sketch: token swap + a preview-vs-committed color split in `OnPaintContent` (the `_hoverValue` state already distinguishes them).

#### DR-18. RatingGroup is not focusable and has no keyboard support [P1] [M] [NEW]
Control/File: RatingGroup — src/Darkraise.Win32UI/Controls/RatingGroup.cs:21-25 (ctor), no OnKeyDown
Spec §: range-pickers.md keyboard (346-349): "Single Tab stop. Right/Up = +step, Left/Down = −step (step = 0.5 with `AllowHalf`, else 1); Home = 1…, End = `Max`; Delete/Backspace = 0"; focus-visible ring around the glyph row (323)
Current: constructor never sets `Focusable` (Control default is false — Controls/Control.cs:53), so the control cannot take keyboard focus at all; no key handling; no focus ring (`ComputeBoxStyle() => BoxStyle.Default`, :171).
Required: per spec; readonly instances stay out of the tab order (readonly currently satisfies this trivially — but so does the interactive one, which is the bug).
Fix sketch: `Focusable = !IsReadOnly`, `OnKeyDown` stepping `Value`, `FocusRing` in box style with `RadiusSm`.

#### DR-19. Disabled RatingGroup still animates the hover preview [P2] [S] [NEW]
Control/File: RatingGroup — src/Darkraise.Win32UI/Controls/RatingGroup.cs:233-246; Core/InputRouter.cs:37-62
Spec §: range-pickers.md states (325): "Disabled | Fills and outlines at 45% opacity; **no hover preview**; cursor default."; design-system §6
Current: `OnMouseMove` gates only on `IsReadOnly`, not `Enabled`. `InputRouter.HandleMouseMove` delivers hover/move to disabled controls (only mouse-DOWN checks `!target.Enabled` — InputRouter.cs:79-82), so a disabled RatingGroup live-previews fills as the pointer sweeps. There is also no 45% dim anywhere in paint, so disabled and rest render identically.
Required: disabled = 45% opacity, inert to hover, default cursor.
Fix sketch: early-return in `OnMouseMove`/`OnMouseLeave` when `!Enabled`; apply `DisabledOpacity` to both fill and outline colors; set cursor per state.

#### DR-20. RatingGroup motion diverges: 1.22 hover scale, wrong durations, no cascade [P3] [S] [NEW]
Control/File: RatingGroup — src/Darkraise.Win32UI/Controls/RatingGroup.cs:17-19, 128-143
Spec §: range-pickers.md motion (331-336): fills wipe "150ms ease-out per glyph, slightly cascaded"; hover glyph scales "1.0 → 1.08 … 90ms micro; returns over 140ms"
Current: `FillTweenMs = 180f; ScaleTweenMs = 130f; HoverScale = 1.22f`; `Approach` is a linear constant-rate approach (no ease-out), the same duration both directions, and all glyphs animate simultaneously (no cascade).
Required: 1.08 scale, 90ms in/140ms out, 150ms eased wipe with a slight per-glyph stagger.
Fix sketch: adjust constants; add per-index start delay; asymmetric in/out steps.

#### DR-21. RatingGroup empty-glyph token, stroke width, and invalid state [P3] [S] [NEW]
Control/File: RatingGroup — src/Darkraise.Win32UI/Controls/RatingGroup.cs:176, 189
Spec §: range-pickers.md anatomy (298-300): "Empty glyph — stroke-drawn outline, **2px stroke scaled per §8**, in `ForegroundSubtle`"; states (326): invalid = outlines `Destructive.Base` + 12px message "Select a rating"
Current: outline color `Tokens.ForegroundMuted` (a step stronger than spec) and stroke `1.8f` fixed regardless of `IconSize` (§8 says 2px at 16px scaled proportionally → 2.5 at 20px); no invalid state.
Required: per spec (note: if `ForegroundMuted` was a deliberate contrast choice it should be upstreamed into the spec instead — the spec explicitly calls `ForegroundSubtle` "the empty-state minimum", so either side may be the one to move).
Fix sketch: token swap + `IconSize / 16f * 2f` stroke; add `IsInvalid`.

#### DR-22. DateInput/TimePicker field architecture: masked segments do not exist [P1] [L] [NEW]
Control/File: DateInput — src/Darkraise.Win32UI/Controls/DateInput.cs:9-22 (entire control); TimePicker — src/Darkraise.Win32UI/Controls/TimePicker.cs:15-38
Spec §: date-time.md intro (3-11) "every picker in this category is a real text field whose **masked segments** can be edited directly"; DateInput anatomy/states/motion/keyboard (27-96); TimePicker "Field states are identical to DateInput" (129-130), keyboard (158-163); design-system §3.4 ("the active date/time segment" is in the `SelectionFill` covered list); catalog rows 38-39
Current: `DateInput` is a 14-line `TextBox` subclass — a free-text box with `Placeholder = "yyyy-MM-dd"` and a `DateOnly.TryParse` helper. `TimePicker` is likewise a free-text `TextBox` with `TimeOnly.TryParse`. Nothing implements: per-part segments in culture order; the active-segment `SelectionFill` (`Primary` 14% source-over) highlight on a `RadiusSm` region; the 90ms segment-highlight cross-fade ("nothing slides between segments" — date-time.md:58-59, task item 3); Left/Right segment movement; Up/Down increment with clamp/wrap; auto-advance; Home/End; Backspace/Delete segment semantics; tabular figures; `MinDate`/`MaxDate` on the input.
Task items 2 & 3 verdict: the mandated SelectionFill segment treatment and its cross-fade are **not implementable in the current code** because segments themselves don't exist — there is no hand-lerped or solid-Primary counterfeit either; the whole layer is absent. (No "nothing slides" violation: nothing moves at all.)
Required: a segmented masked-field engine shared by DateInput/TimePicker/DatePicker per spec.
Fix sketch: one internal `SegmentedDateTimeField` (segments from the culture pattern; per-segment hit/keys/paint; `SelectionFill` behind the active segment cross-faded via `TransitionEngine`), consumed by all three controls. This is the biggest build item in the category.

#### DR-23. DatePicker is popover-first, not typing-first — the grid is the only input path [P1] [L] [NEW]
Control/File: DatePicker — src/Darkraise.Win32UI/Controls/DatePicker.cs:79-85 (OnClick opens), 104-154 (paints read-only text), no text editing
Spec §: date-time.md intro (4-5): "the popover grid acting **only as an accelerator** for people who prefer the mouse"; DatePicker anatomy (192-194: text area and trigger are distinct hit zones), Do/Don't (244-246): "**Don't** open the popover on field focus; open only via trigger, Alt+Down, or F4", "**Do** let typing and picking coexist"; §10 (task item 6)
Current: the whole control is one click target — `OnClick()` → `EnsurePopover()` + open (via Popover's default trigger wiring); there is no editable text at all (paint renders `SelectedDate.ToString(Format)` or a placeholder); there is no separate trigger-icon hit zone (the calendar glyph at :110-115 is paint-only). Enter/Space also open (:204-211) rather than Alt+Down/F4.
Esc/click-away focus (task item 6): Esc closes via the field's own `OnKeyDown` (:213-216) and focus trivially stays on the DatePicker because focus never enters the popover — dismissal-focus is OK today, but only as a side effect of the grid never being focusable.
Required: DateInput-grade masked field + right-aligned 16px `IconKind.Calendar` trigger strip as the only pointer path to the popover; Alt+Down/F4 opens and moves focus into the grid; typing live-updates the displayed month; popover = focus trap.
Fix sketch: rebase DatePicker on the DR-22 segmented field; convert the painted glyph into a real hit zone (same pattern TimePicker already uses for its clock icon, TimePicker.cs:60-70).

#### DR-24. TimePicker deliberately drops focus when the dropdown closes [P1] [S] [NEW]
Control/File: TimePicker — src/Darkraise.Win32UI/Controls/TimePicker.cs:155-165
Spec §: date-time.md TimePicker keyboard (162): "Closing the dropdown **always restores focus to the field** (focus is never lost, §10)"; design-system §10: "closing an overlay returns focus to its trigger"
Current: the `Closed` handler explicitly blurs: `if (router?.FocusedControl == this) router.SetFocus(null);` with a comment explaining the dismissing click is swallowed by popup capture so the router never clears focus — the workaround inverts the spec instead of restoring focus.
Required: focus returns to the field on every close path (Esc, click-away, selection commit).
Fix sketch: replace `SetFocus(null)` with `SetFocus(this)` (and pull OS focus back to the host window); the underlying capture-swallow issue belongs in Popover, not per-consumer.

#### DR-25. TimePicker dropdown selected rows are solid Primary, spec says SelectionFill 14% [P1] [S] [NEW]
Control/File: TimePicker (via ListBox) — src/Darkraise.Win32UI/Controls/ListBox.cs:239-246 (`Tokens.Primary.Base` row fill), 281 (`Primary.Foreground` text); consumed at TimePicker.cs:115-138
Spec §: date-time.md TimePicker states (139): "Column row selected | `SelectionFill` (`Primary` at 14% alpha, source-over) + `Foreground` numeral"; design-system §3.4 (selected option rows are in the SelectionFill list; solid Primary is reserved for committed binary values) — task item 2
Current: the hour/minute columns are stock `ListBox`es whose selected row paints a **solid** `Primary.Base` chip with on-color text — the exact "solid instead of subtle" divergence §3.4 forbids for option rows. (ListBox's own category spec agrees: catalog:52 "selected rows take Primary 14% fill".) Note the `SelectionFill` token itself does not exist in `ThemeTokens` yet — nothing in src matches `SelectionFill` except DataGrid's private lerp helper (DataGrid.Selection.cs:163), which the 2026-07-08 audit already flags for centralization.
Required: `SelectionFill` (Primary @14% source-over) + `Foreground` numeral in the columns.
Fix sketch: fix belongs in ListBox (benefits ComboBox/TimePicker together): add the `Tokens.SelectionFill` token per §3.6 and paint it for selected rows; keep the neutral hover step beneath per §3.4.

#### DR-26. TimePicker column header labels: off-spec anatomy at banned weight 500 [P2] [S] [KNOWN(2026-07-08 audit :110, weight literal)]
Control/File: TimePicker — src/Darkraise.Win32UI/Controls/TimePicker.cs:176-197 (LabeledColumn), :190 (`FontWeight = 500`)
Spec §: date-time.md TimePicker anatomy (116-119: columns are lists separated by a 1px `BorderSubtle` hairline — no header labels), content (154): "Column rows show zero-padded two-digit values only — no unit suffixes inside the columns"; design-system §4: "Never use 500"
Current: each column gets a right-aligned "Hour"/"Min" caption at literal weight 500. The 07-08 audit listed :190 as a weight literal to tokenize; under the rewritten §4 the 500 value itself is banned regardless of tokenization (see DR-40).
Required: remove the headers (spec anatomy) — which also removes the weight problem — or, if headers are kept as a deliberate extension, spec-change first (§12) and use 400/600.
Fix sketch: delete `LabeledColumn`, add the inter-column hairline.

#### DR-27. Field-level keyboard for open/commit and typing-follows-grid missing [P2] [M] [NEW]
Control/File: TimePicker — src/Darkraise.Win32UI/Controls/TimePicker.cs (no OnKeyDown); DatePicker — src/Darkraise.Win32UI/Controls/DatePicker.cs:198-218
Spec §: date-time.md TimePicker keyboard (159-162): "Alt+Down or F4 opens the dropdown; while open, Up/Down move within the focused column, Left/Right (or Tab) switch columns, Enter commits the highlighted pair and closes, Esc closes without committing"; DatePicker keyboard (235-239): Alt+Down/F4 open and move focus into the grid; typing updates the grid live
Current: TimePicker has no key handling at all (open is mouse-only). DatePicker opens on Enter/Space instead of Alt+Down/F4 and never moves focus into the grid; the popover is not a focus trap; typing cannot update anything (DR-23).
Required: per spec.
Fix sketch: field `OnKeyDown` (VK_F4 / Alt+VK_DOWN); while open, forward navigation keys to the columns/grid; Enter/Esc commit/cancel semantics.

#### DR-28. TimePicker dropdown metrics: 6.4 visible rows, no hairline, non-token paddings, edge-scroll not center [P3] [S] [NEW]
Control/File: TimePicker — src/Darkraise.Win32UI/Controls/TimePicker.cs:18 (IconZone 28), 131-138 (gap 8, no hairline), 145 (ContentPadding 8), 168-174 (Width 56, Height 204); ListBox.cs:151 (`ScrollToSelected() => EnsureVisible(...)`)
Spec §: date-time.md anatomy (114-119): interior padding `SpacingXs`; column height "shows 7 rows"; "A 1px `BorderSubtle` hairline separates columns"; states (139): "the selected row auto-scrolls to the **vertical center** on open"; trigger strip = icon + `SpacingSm` each side (= 32, code 28)
Current: height 204 ≈ 6.4 rows of 32; columns separated by an 8px gap; popover padding literal 8 (spec 4); `ScrollToSelected` only ensures visibility (selected row can sit at the bottom edge on open); trigger zone literal 28. Column width 56 happens to equal spec's `Cell + SpacingXl`.
Required/Fix sketch: 7×`Cell` column height; hairline divider; `SpacingXs` padding; a `ScrollToCenter` on the ListBox; token-derived trigger strip.

#### DR-29. DatePicker Format/Placeholder setters never repaint [P3] [S] [KNOWN(2026-07-02 review :485), still open]
Control/File: DatePicker — src/Darkraise.Win32UI/Controls/DatePicker.cs:37-38
Spec §: framework rule (feedback_win32ui_state_invalidation): state props must invalidate from the setter
Current: `public string Format { get; set; } = "yyyy-MM-dd"; public string Placeholder { get; set; } = "Select date";` — plain auto-properties. Runtime changes keep rendering the old text until some other invalidation. (`DisplayFormat`'s setter does invalidate, :62-72.)
Fix sketch: backing fields + `Invalidate()`.

#### DR-30. Placeholders and format presets are culture-fixed [P3] [S] [NEW]
Control/File: DateInput.cs:13 (`Placeholder = "yyyy-MM-dd"`); DatePicker.cs:37-38 (`Format = "yyyy-MM-dd"`, `Placeholder = "Select date"`); DateTimeFormat.cs:41-54 (`ShortDate => "MM/dd/yyyy"` etc.); TimePicker.cs:30 (`"HH:mm"`)
Spec §: date-time.md intro (10-11): "Segment order and separators always follow the active culture (dd/mm/yyyy is the reference example, **not a hardcoded order**), and the placeholder is always the format pattern itself"; DateInput content (65): placeholder = culture pattern lowercase; DatePicker content (228): placeholder = pattern, never prose
Current: month/day NAMES localize (see Coverage note), but pattern ORDER does not: the `DateTimeFormat` presets bake US ordering (`MM/dd/yyyy`), DateInput advertises ISO to every culture and parses with `DateOnly.TryParse(Text)` under CurrentCulture while writing back ISO (`value?.ToString("yyyy-MM-dd")` — a fr-FR user typing 03/04/2026 gets it parsed d/M but re-rendered ISO); DatePicker's placeholder is the prose "Select date".
Required: pattern (and placeholder) from `Culture.DateTimeFormat.ShortDatePattern`; prose placeholders removed.
Fix sketch: falls out of DR-22's culture-derived segment engine; short-term, derive defaults from the culture instead of literals.

#### DR-31. Missing spec variants: DatePicker range mode, AllowClear, size ladders, seconds/AM-PM, invalid, busy skeleton [P3] [L] [NEW]
Control/File: DatePicker.cs, TimePicker.cs, DateInput.cs (absent features)
Spec §: date-time.md DatePicker variants (203-207: single + range with en-dash, Calendar range mode; 197-199: AllowClear hover X), states (216-218: invalid; busy skeleton grid); TimePicker anatomy (110: `ss` and AM/PM segments per format); DateInput variants (37-40: Sm/Lg)
Current: none of these exist. All three fields render at one size (`Tokens.ControlHeight`); no invalid recipe on DatePicker (DateInput/TimePicker inherit TextBox's `HasError` border, which the demo exercises — DateTimeDemos.cs:109 — but neither shows the 12px message + icon pattern from §6); TimePicker renders 24-hour `HH:mm` only.
Fix sketch: staged behind DR-22/DR-33; range DatePicker additionally depends on Calendar range mode.

#### DR-32. DatePicker field fill is Surface1, spec says host-surface fill with hairline only [P3] [S] [NEW]
Control/File: DatePicker — src/Darkraise.Win32UI/Controls/DatePicker.cs:96
Spec §: date-time.md DateInput anatomy (24-26, applies "verbatim" to DatePicker per 210): "fill `SurfaceBase` (or `SurfaceRaised` when placed on a raised card — **the field is always one hairline, never a fill contrast**)"
Current: `Background = Tokens.Surface1` — a contrast step above the page surface.
Fix sketch: `SurfaceBase` (or transparent to inherit the host), keep the 1px border ladder (`Border`/`BorderHover`/`BorderFocus`, which is already right at :89-93).

#### DR-33. Calendar has no range selection mode [P1] [L] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:26, 51-62 (single `SelectedDate` only)
Spec §: date-time.md Calendar variants (291): "Selection modes: single (default), range, none"; states (303-305): "Range endpoints | Solid `Primary` fill + on-color numeral, `RadiusMd` on the outer corners only. / Range interior | `SelectionFill` (`Primary` 14%) band + `Foreground` numerals; the band runs edge-to-edge through the gutters as **one strip per row**… / Range preview…"; D2D notes (353-355); catalog:41 — task item 2
Current: single selection only; no `SelectionMode`, no `RangeStart/End`, no band painting, no preview, and no `none` display-only mode. Consequently the mandated SelectionFill range-interior treatment is entirely absent (nothing counterfeit either).
Required: per spec, including one rounded-rect band per row-run (never per-cell 14% fills, which seam).
Fix sketch: `SelectionMode` enum + pending-endpoint state machine (Enter/Esc semantics per spec 335-336); one path-fill per row-run with radius clamped to run height/2; requires the `SelectionFill` token (DR-25).

#### DR-34. Today marker is a Primary outline box, not the specced dot + 600 numeral — and vanishes when selected [P2] [S] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:367-390, 405-417
Spec §: date-time.md Calendar anatomy (280-282): "today's numeral at weight 600 plus a `SpacingXs`-diameter `Primary` dot centered `SpacingXs` below the numeral… When today is selected, the dot switches to the on-color foreground"; keyboard (339-341): "the today marker pairs the dot with the 600-weight numeral so 'today' is never color-alone"
Current: today = `ctx.DrawRoundedRect(..., tokens.Primary.Base, 1f)` outline (:389); numeral stays `FontWeightNormal` (:413); the `isSelected` branch (:367) paints only the solid fill, so a selected today shows no today indication at all (spec keeps the dot in on-color).
Required: 600-weight numeral + Primary dot; on-color dot when selected; drop the outline (an accent outline is also adjacent to the §2 "no invented markers" rule).
Fix sketch: replace the outline branch with dot painting inside the day face; add the weight switch.

#### DR-35. "Today" footer button selects today; spec says it must only jump [P2] [S] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:782-791; test encoding the wrong behavior: tests/Darkraise.Tests/Win32UI/CalendarTests.cs:69 `TodayButton_ClickOnButtonRect_SelectsToday`
Spec §: date-time.md Calendar anatomy (282-283): "'Today' text button… — jumps display and focus to today **without selecting it**."
Current: the click handler sets `SelectedDate = today` (:789) in addition to navigating. In a DatePicker this would commit a value the user only meant to navigate to.
Required: navigate + focus only.
Fix sketch: drop the `SelectedDate` assignment; update the test (rename to `...NavigatesWithoutSelecting`).

#### DR-36. Calendar hover fill is host-blind — invisible inside DatePicker's popover in dark mode [P2] [S] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:385 (also 236-238, 261, 481, 535, 579 header/footer/tile hover plates)
Spec §: date-time.md Calendar states (299): "Day hover | `Surface2` fill… when standalone; **`Surface3` when hosted on `SurfaceOverlay`** (overlay-hover rule)"; design-system §3.1 ("Surface2 is nearly identical to the overlay surface in dark and reads as no feedback at all")
Current: every hover plate is unconditionally `tokens.Surface2`. Standalone (on `SurfaceRaised`) that's fine; hosted in the DatePicker popover (`SurfaceOverlay`) dark-mode hover is invisible — the same defect class fixed in ListBox (ListBox.cs:255-257) and flagged twice in the 2026-07-02 review.
Required: `Surface3` when hosted on an overlay surface.
Fix sketch: a `Hosted`/surface-aware flag (DatePicker sets it when embedding; also drives DR-41's flat container) or resolve the step from the effective host surface.

#### DR-37. Calendar keyboard model: selection-follows-arrows, missing keys, Esc hijacked for zoom [P2] [M] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:867-923
Spec §: date-time.md Calendar keyboard (331-338): arrows move a **focused cell** (focus ≠ selection); "Enter/Space select the focused day"; Home/End = week first/last; PageUp/PageDown ±1 month; **Shift**+PageUp/PageDown ±1 year; **Ctrl+Up** zooms out; focus-visible = per-day-face ring (301); focus never lost when paging (338)
Current: (a) arrows move `SelectedDate` directly and each press fires `SelectedDateChanged` — selection follows arrows, there is no focused-cell concept and no per-cell focus ring (the whole control gets one BoxStyle ring, :147-155); (b) Home/End, Shift+PageUp/Down, Space, Ctrl+Up all missing; (c) **Esc** is bound to zoom-out (:873-878) — inside any future focus-trapped popover Esc must dismiss the overlay (§10), so this binding conflicts by construction; (d) Enter merely re-fires `SelectedDateChanged` with the unchanged value (:880-883), a spurious re-notify that would, e.g., re-close a host popover.
Required: roving grid focus + Enter/Space commit; the full key set; Ctrl+Up for zoom-out.
Fix sketch: `_focusedDate` state painted with the §6 ring; move commit to Enter/Space; remap zoom-out.

#### DR-38. Year/Decade views ignore MinDate/MaxDate [P2] [S] [KNOWN(2026-07-02 review :481), still open]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:450-558 (no range checks in either paint), 842-863 (clicks don't validate)
Spec §: date-time.md Calendar states (306): disabled day recipe; Do/Don't (346): "**Do** disable, never hide, out-of-range days" (months/years wholly out of range are the same case one zoom up)
Current: unchanged since the 07-02 review — out-of-range month/year tiles render fully enabled and are clickable into months where every day is disabled.
Fix sketch: compute per-tile `inRange` (month/year intersects [MinDate, MaxDate]), dim 45%, skip clicks; also disable the header chevrons at the bounds (spec 307).

#### DR-39. Year/Decade hover swallows the current-period outline [P3] [S] [KNOWN(2026-07-02 review :480), still open]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:478-483 (Year), 532-537 (Decade)
Spec §: date-time.md Calendar states (299-301) — hover changes fill only; the today/current marker must not disappear (Month view keeps it: :371-383)
Current: `else if (isHovered) fill Surface2; else if (isCurrentMonth) outline` — the else-chain drops the outline while hovered.
Fix sketch: paint hover fill and current outline independently (as the Month branch already does).

#### DR-40. Weight-500 usages and the FontWeightMedium=500 token violate §4 [P2] [S] [NEW (overlaps KNOWN(2026-07-08) which tokenizes rather than bans)]
Control/File: token: Theming/ThemeManager.cs:371 (`FontWeightMedium = 500`). Category usages: Calendar.cs:271 (header title), :306 (weekday labels), :592 (footer "Today"); TimePicker.cs:190 (literal 500 — KNOWN per 07-08 audit :110); ColorPicker.cs:189 (label)
Spec §: design-system §4: "Weights: 400 regular, 600 semibold, 700 bold (display only). **Never use 500** (renders inconsistently in GDI/DirectWrite fallback)"; date-time.md: Calendar title = Emphasis 14/600, weekday row = Small 12/**400**
Current: the 2026-07-08 audit's remediation maps weight literals to a `FontWeightMedium`(500) token — that plan predates/conflicts with the rewritten §4, which bans the value 500 outright. Per design-system.md:5-6 the design system wins.
Required: title/labels at 600 where the spec says Emphasis, 400 where it says Small/Body; retire `FontWeightMedium` or repoint it at 600 framework-wide (one decision, many call sites).
Fix sketch: per-site: Calendar title → `FontWeightBold`-equivalent 600, weekday labels → 400, footer → 400, ColorPicker label → 600 (it is a field label), TimePicker headers → removed by DR-26.

#### DR-41. Calendar container/typography/metrics detail divergences [P3] [M] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:12-22 (consts), 147-156, 340/413/494 (FontSizeSm numerals), 363-369 (RadiusSm faces), 567-574 (footer hairline `tokens.Border`)
Spec §: date-time.md Calendar anatomy (269-287); design-system §3.3, §5
Current, itemized: (a) container `RadiusMd` — spec `RadiusLg`; (b) no hosted (flat) dressing — inside DatePicker's popover the calendar keeps its own `SurfaceRaised` fill + 1px border → box-in-box double border on the overlay (spec 269-271: "flat (no border, no fill…) when hosted"), and DatePicker sets `ContentPadding = 0` (DatePicker.cs:246) where spec wants `SpacingMd` popover padding; (c) day numerals `FontSizeSm` 12px — spec Body 13 with tabular figures; (d) day faces `RadiusSm` — spec `RadiusMd`; (e) footer hairline `Border` — spec `BorderSubtle`; (f) chevron icons rest at `Foreground` — spec icon-button rest `ForegroundMuted` (307); (g) all metrics are hardcoded consts (`CellSize 36`, `DefaultWidth 276`, `HeaderHeight 36`, `NavButtonSize 24`, `TodayButtonWidth 58`…). 36 equals today's `Cell + SpacingXs` by coincidence, but none of it follows the density axis (§3.6) — a density switch leaves the calendar frozen; (h) disabled-day numeral hand-rolls `ForegroundSubtle.A / 2` (:394-399) instead of `DisabledOpacity` 0.45 over the normal numeral (306).
Fix sketch: mechanical token swaps + derive grid pitch from `Tokens.Cell + SpacingXs`; add the hosted flag from DR-36.

#### DR-42. Calendar motion is entirely absent (page slide, zoom pop, selection fade) [P3] [M] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs (all view/selection changes are instant `Invalidate`)
Spec §: date-time.md Calendar motion (312-318): month paging slides the grid one width with fade at 150ms (the one sanctioned slide — it is content motion, not a marker); zoom = Pop 180ms scale/fade; selection fill = 90ms micro fade; today-dot static
Current: no animation anywhere. Task item 3 verdict: nothing improperly slides (no marker travel), but the specced motion is missing wholesale.
Fix sketch: pre-rendered grid pair translated under a clip for paging; `TransitionEngine` scale/fade for zoom; per-cell fill fade.

#### DR-43. Disabled Calendar renders and hovers like an enabled one [P3] [S] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:705-757 (OnMouseMove has no Enabled gate), OnPaintContent (no dim)
Spec §: design-system §6 Disabled row (45% content, no hover, default cursor)
Current: `Enabled = false` (exercised by the demo, DateTimeDemos.cs:493) changes nothing visually; hover plates still light up because `InputRouter` delivers moves to disabled controls (see DR-19) and the paint path never dims. Only clicks are blocked (router-level).
Fix sketch: early-return hover handling when `!Enabled`; 45% dim pass.

#### DR-44. Calendar FirstDayOfWeek is not culture-derived [P3] [S] [NEW]
Control/File: Calendar — src/Darkraise.Win32UI/Controls/Calendar.cs:82, 112-125
Spec §: date-time.md intro (10-11) culture-follows rule; anatomy (275-276) weekday labels culture-derived
Current: `FirstDayOfWeek { get; set; } = DayOfWeek.Sunday;` and the `Culture` setter refreshes names but never the start day — a fr-FR calendar still starts on Sunday unless the app also sets the property.
Fix sketch: default from `EffectiveCulture.DateTimeFormat.FirstDayOfWeek` when unset; refresh in the Culture setter.

#### DR-45. ColorPicker hex field: leading '#', UI font, and silent invalid handling [P2] [S] [NEW]
Control/File: ColorPicker — src/Darkraise.Win32UI/Controls/ColorPicker.cs:249 (Placeholder "#000000"), :370/:394 (`ToHex(...).ToUpperInvariant()` → "#RRGGBB"), :380-389 (CommitHexInput silently reverts)
Spec §: range-pickers.md ColorPicker anatomy (387-389): "value displayed uppercase **without the hash**: '3B82F6'; a `ForegroundSubtle` '#' prefix glyph sits inside the field's left padding", "**Cascadia Mono**"; states (424): "an uncommittable string ('12ZZ') gets the `Destructive` 1px border + 12px message 'Enter a hex color like 3B82F6'; **Esc or blur** reverts"
Current: text carries the hash; the TextBox uses the default UI face (no `FontFamilyMono`); an invalid commit instantly reverts with no destructive state or message — the user's typo is wiped without feedback. (Acceptance-side is conformant: 3/6 digits, optional #, any case — ColorMath.cs:21-49.)
Required: hash-free uppercase text + prefix glyph, mono face by token, invalid state on bad commit with revert deferred to Esc/blur.
Fix sketch: strip `#` in the push (`ToHex(_value)[1..].ToUpper…`), accept both on parse (already does); set the mono font token; set `HasError` + message instead of instant revert.

#### DR-46. ColorPicker disabled dim is 0.6, not the DisabledOpacity 0.45 constant [P3] [S] [NEW]
Control/File: ColorPicker — src/Darkraise.Win32UI/Controls/ColorPicker.cs:147
Spec §: range-pickers.md ColorPicker states (423): "Disabled | Whole control at 45% opacity, borders `BorderSubtle`"; design-system §3.6 (`DisabledOpacity` 0.45 — "never a per-control literal")
Current: `Opacity = _disabled ? 0.6f : 1f;` (doc comment cites the web template's 60%); borders unchanged.
Fix sketch: use the named constant; drop borders to `BorderSubtle` while disabled.

#### DR-47. ColorPicker metrics vs spec: swatch/trigger/panel/SV-square dimensions and preset ring geometry [P3] [S] [NEW]
Control/File: ColorPicker.cs:225 (swatch 32/`RadiusMd`), :235-242 (trigger Button Outline 32×32), :262-264 (panel 264, gap 12), ColorPickerParts.cs:27 (SquareHeight 160), :74/:85 (`RadiusMd`, no 1px border on the square), :119 (cursor d=14), :123 (black ring alpha 100/255 ≈ 39%), :279-280 (active ring drawn as the control border, inside bounds)
Spec §: range-pickers.md anatomy (385-403): swatch 24×24 `RadiusSm`; chevron trigger `CellSm` square; popover panel 240 wide (content 216), `SpacingMd` padding; SV square 216×140, `RadiusSm`, **1px `Border`**; SV cursor "12px ring, 2px white stroke with a 1px black **60%** outer hairline"; hue thumb 16px; preset "2px `Primary` ring **offset 1px outside its bounds**"
Current: every one of those numbers differs (all trace to the web-template port, comments cite w-72/10rem). Individually cosmetic; together the popover renders ~10% larger than spec with softer corners.
Fix sketch: mechanical re-metric; move the active-preset ring to an outside-offset stroke so the swatch face never shrinks.

#### DR-48. ColorPicker per-paint gradient rebuilds; dead BorderlessWhenInactive; no preset tooltips or grid keys [P3] [S] [NEW (contains FIXED(2026-07-02 :295))]
Control/File: ColorPickerParts.cs:90-114 (two `new LinearGradient` per SV paint), :360-377 (7-stop hue array per paint), :244 (`BorderlessWhenInactive` never read in ComputeBoxStyle — dead), ColorPicker.cs:289 (still sets it); no Tooltip on presets; ColorSwatchButton has no key activation and the preset grid no arrow navigation
Spec §: range-pickers.md D2D notes (464-467): rebuild the hue-dependent brush "only when hue changes… never rebuild both brushes per paint"; hue strip "one cached 6-stop… build once, reuse forever"; content (441): presets get name tooltips; keyboard (447-448): "Presets: arrows navigate the grid; Enter/Space commits and closes"
Current: as listed. The white-preset-invisible defect from 2026-07-02 is FIXED (border always painted, ColorPickerParts.cs:270-283), leaving `BorderlessWhenInactive` inert — remove it or re-wire it.
Fix sketch: cache brushes keyed by hue/size; delete the dead property; add `Tooltip` text from a name table; grid arrow-nav + Enter/Space commit.

#### DR-49. ColorPicker token snapshots don't live-switch (radius/height/gap literals) [P3] [S] [KNOWN(2026-07-08 audit :71, :110-113, :122, :126)]
Control/File: ColorPicker.cs:225/:287 (`Radius = Tokens.RadiusMd/Sm` baked into an `int` at build), :228 (row `Height = 32` literal vs `Cell`), :262 (StackLayout gap 12 vs `SpacingMd`), :64 (ctor gap 6)
Spec §: design-system §12 (no literals; DRUI020 scope); 07-08 audit "Live-theme responsiveness"
Current: unchanged since the audit — the one-shot `EnsureBuilt` bakes token values, so runtime Radius-axis/density switches leave the picker stale.
Fix sketch: per the audit — resolve tokens live in `ComputeBoxStyle` (the sibling `ColorSpectrum` already does), route heights/gaps through tokens.

#### DR-50. Hue strip cursor type and focus-halo shape nits [P3] [S] [NEW]
Control/File: ColorPickerParts.cs:328 (`Cursor = CursorType.SizeWE`), :350/:76 (rect `FocusRing.Default` on strip and square)
Spec §: range-pickers.md states (419): SV and hue thumbs "show the **hand** cursor"; focus-visible = standard ring on "the SV square (whole square), hue strip (whole strip)" — the rect ring itself is fine; the hue strip's ring hugs the full control box including the empty 1px slack above/below the 12px pill (cosmetic)
Current: SizeWE cursor on the hue strip diverges from the hand-cursor rule; SV square uses Hand ✓.
Fix sketch: `CursorType.Hand`.

### Demo/test gaps

Demos (samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs, DateTimeDemos.cs) are broad on what EXISTS — Slider (values/steps/all 5 thumb shapes/disabled/form pairing), AngleSlider (bound, sizes), RatingGroup (values/scales/readonly/AllowHalf), ColorPicker (built variants), DateInput (placeholder/value/error), TimePicker (values/MinuteStep/disabled), DatePicker (formats/placeholder), Calendar (modes/selected/disabled) — so the gaps mirror the findings:

- No demo can exist for: vertical slider, ticks, value tooltip (DR-1/6/7), Calendar range selection (DR-33), DatePicker range/AllowClear (DR-31), segmented-field behaviors (DR-22). When these land, each needs a demo section per §12(5).
- No Culture demo section (Calendar/DatePicker culture is test-covered but not showcased).
- Disabled RatingGroup is not demoed (only readonly) — would have surfaced DR-19 visually.

Tests (tests/Darkraise.Tests/Win32UI/):
- **No SliderTests.cs, no AngleSliderTests.cs, no DateInputTests.cs at all** — zero coverage for three of the eight controls (AngleTweenTests covers the tween helper, not the control).
- CalendarTests: good hit-test/culture/paint coverage, but `TodayButton_ClickOnButtonRect_SelectsToday` (CalendarTests.cs:69) asserts the DR-35 spec violation; no keyboard tests (would have caught DR-37), no Min/Max-in-Year/Decade tests (DR-38).
- TimePickerTests: value/step math only — nothing on dropdown state, selection recipe, focus restore (DR-24), or keyboard (DR-27).
- DatePickerTests: render/culture/event only — nothing on open-trigger policy (DR-23) or keyboard.
- RatingGroupTests: solid on geometry/halves/readonly/animation; nothing on color tokens (DR-17 would need a paint-color assertion), keyboard (DR-18), or disabled hover (DR-19).
- ColorPickerTests: strong on ColorMath + HSV authority (`DragSpectrum/DragHue` seams); nothing on hex-invalid UX (DR-45) or disabled opacity (DR-46).

---

## Section E — Selection — findings

Category: CheckBox, RadioButton, RadioGroup, ComboBox, MultiSelect, ListBox, SegmentedControl, CascadeSelect.
Specs read: docs/win32ui/design/selection.md (working tree), design-system.md §2/§3/§4/§5/§6/§7/§10/§13, controls-catalog.md rows 47–54.
Code read in full: src/Darkraise.Win32UI/Controls/{CheckBox,RadioButton,RadioGroup,ComboBox,MultiSelect,ListBox,SegmentedControl,SegmentedVariant,CascadeSelect}.cs, plus Builder/{CheckBox,RadioButton,ComboBox,MultiSelect,ListBox,SegmentedControl}Builder.cs, View.cs, FocusRing.cs, OverlayMotion.cs, Popover.cs (motion/panel), VisualTreeRenderer.cs (disabled), ThemeRenderer.cs (text), ThemeManager.cs (token values), InputRouter.cs/Control.cs (keyboard/enabled pipeline).

### Coverage note

- **No `SelectionFill` token exists** (`ThemeTokens.cs` has no such member) — the §3.4/§3.6 primitive is unimplemented, so every finding below that requires it also depends on the token landing first (KNOWN: 2026-07-07 signoff T1; 2026-07-10 universal-token-model design). Findings below are the per-control paint-site inventory for the conversion.
- Framework facts that shape several findings: `FontWeightMedium = 500` (ThemeManager.cs:371) and `ThemeRenderer.DrawText` maps `style = fontWeight >= 600 ? 1 : 0` (ThemeRenderer.cs:52) — so weight 500 silently renders as 400. `FontSizeMd = 14f` (DensityMetrics.cs:71) while the spec Body step is 13. `VisualTreeRenderer` dims disabled subtrees by a literal `0.5f` (VisualTreeRenderer.cs:62-63) vs the named `DisabledOpacity` 0.45. `FocusRing.Default = Primary @ alpha 128 (50%), 3px` (FocusRing.cs:11) vs the §6 halo spec of 25%.
- Spec self-inconsistency worth resolving in selection.md: SegmentedControl **Anatomy** says track = `SurfaceSunken`, inner inset `SpacingXs`, hover (States table) = `Surface1`; the **Variants** paragraph says Filled = `Surface1` track with `Surface3` hover. Code matches the Variants paragraph. One of the two spec passages must be corrected before code is judged on it.
- Base `Control` has **no Space/Enter→click synthesis** and `Control.OnKeyDown` is an empty virtual (Control.cs:815, InputRouter.cs:148-172) — every keyboard behavior is per-control, which is why three controls below have none.
- CascadeSelect is 56 lines and implements a different component than its spec (see S-5); most of its spec rows are therefore untestable against code.

### Findings

#### S-1. ComboBox dropdown selected row is solid Primary, no check glyph, no hover-beneath [P0] [M] [KNOWN(2026-07-07 T1 class; instance inventory NEW)]
- Control/File: ComboBox — src/Darkraise.Win32UI/Controls/ComboBox.cs:383-407
- Spec §: selection.md intro rule 3 + ComboBox States "Selected (row) | `SelectionFill` (`Primary` 14%) + `Foreground` text + 16px `Primary` check. Hovered rows `Surface3`"; design-system §3.4.
- Current:
  ```csharp
  if (isSelected)
      ctx.FillRectangle(contentArea.X, itemY, w - reserve, itemHeight, tokens.Primary.Base);   // :387
  else if (isHighlighted)
      ctx.FillRectangle(..., tokens.Surface3);                                                  // :391
  var textColor = isSelected ? tokens.Primary.Foreground : tokens.Foreground;                   // :393
  ```
  Three violations in one site: (a) solid `Primary.Base` fill + on-color text instead of `SelectionFill` + `Foreground`; (b) no 16px `Primary` check glyph, so selection is encoded by fill alone; (c) `else if` means a highlighted (hovered/keyboard-active) selected row shows **no** feedback — spec requires the neutral `Surface3` step painted *beneath* the constant 14% fill.
- Required: row fill = `Tokens.SelectionFill` source-over (paint `Surface3` under it when highlighted), text stays `Foreground`, right-aligned 16px `Primary` check (`SpacingSm` inset).
- Fix sketch: after the token lands — `if (isHighlighted) fill Surface3; if (isSelected) { fill SelectionFill; IconPainter.Stroke(Check, right-aligned, Tokens.Primary.Base); }` and drop the `Primary.Foreground` text branch.

#### S-2. ListBox selected rows are solid Primary; item-template API bakes in the on-color assumption [P0] [M] [KNOWN(2026-07-07 T1 class; instance inventory NEW)]
- Control/File: ListBox — src/Darkraise.Win32UI/Controls/ListBox.cs:239-247, 281; ListBoxItemContext — ListBox.cs:29
- Spec §: selection.md ListBox States "Selected | `SelectionFill` (`Primary` 14%) + `Foreground` text… Selected + hover: `SelectionFill` painted over the hover step"; §3.4.
- Current:
  ```csharp
  if (isSelected)
      ctx.FillRoundedRect(..., fillRadius, Tokens.Primary.Base);            // :246
  var textColor = isSelected ? Tokens.Primary.Foreground : Tokens.Foreground; // :281
  ```
  and `isHovered = i == _hoveredIndex && !isSelected` (:237) — selected rows get no hover step at all. The public template hook also assumes on-color: `ListBoxItemContext.DrawIcon` uses `IsSelected ? Tokens.Primary.Foreground : Tokens.Foreground` (:29), so every consumer template (demo, TimePicker) inherits the solid-row idiom and must be migrated with the control.
- Required: `SelectionFill` + `Foreground` text; hover step beneath the constant fill; template context should expose the resolved row foreground (which becomes `Foreground` in both states) rather than an on-color branch.
- Fix sketch: same as S-1 plus a `ListBoxItemContext.RowForeground` (or just always `Foreground`) so templates stop branching; sweep template consumers.

#### S-3. MultiSelect checked rows have no row fill at all [P0] [S] [NEW]
- Control/File: MultiSelect.MultiSelectList — src/Darkraise.Win32UI/Controls/MultiSelect.cs:544-566
- Spec §: selection.md MultiSelect States "Row states | … checked rows also take `SelectionFill` (`Primary` 14%)".
- Current: the loop paints `Surface3` for `isHighlighted` (:550-553) and then only the checkbox indicator for `isSelected` (:559-566). A checked row is visually identical to an unchecked one except for the 18px box — the inverse defect of S-1/S-2 (missing the constant fill instead of overdoing it).
- Required: checked rows take `SelectionFill` under the whole row, with `Surface3` beneath it when highlighted; indicator stays as the redundant non-color cue.
- Fix sketch: `if (isHighlighted) fill Surface3; if (isSelected) fill SelectionFill;` before the indicator paint.

#### S-4. MultiSelect check glyph is hardcoded white [P1] [S] [KNOWN(2026-07-08 audit :37/:103)]
- Control/File: MultiSelect.MultiSelectList — src/Darkraise.Win32UI/Controls/MultiSelect.cs:562-565
- Spec §: selection.md intro rule 1 / CheckBox Anatomy (`Primary.Foreground` on-color glyph); design-system §3.4 on-color rule.
- Current:
  ```csharp
  ctx.FillRoundedRect(checkX, checkY, checkSize, checkSize, checkRadius, tokens.Primary.Base);
  var white = Color.FromArgb(255, 255, 255, 255);
  ctx.DrawLine(checkX + 4 * scale, ..., white, 2f);
  ```
  On bright accent presets (Amber/Yellow/Lime) where `Primary.Foreground` resolves near-black, the white check drops to ~2:1 contrast and vanishes. Same defect class was already fixed in CheckGlyphPainter/DataGrid per the 2026-07-02 review; this site was called out in the 2026-07-08 audit and is still unfixed.
- Required: `tokens.Primary.Foreground`.
- Fix sketch: one-line swap; better, reuse the shared `CheckGlyphPainter` (see S-19).

#### S-5. CascadeSelect implements the spec's explicit anti-pattern (N side-by-side ComboBoxes) [P1] [L] [NEW]
- Control/File: CascadeSelect — src/Darkraise.Win32UI/Controls/CascadeSelect.cs:11-56
- Spec §: selection.md CascadeSelect, entire section — "one trigger with a drill-in dropdown… NOT for independent dimensions (each level meaningful on its own) — separate ComboBoxes side by side"; catalog row 54.
- Current: `public class CascadeSelect : Panel` hosting a horizontal `StackLayout` of N `ComboBox`es repopulated via `SetLevels` callbacks (:16, :30, :53). There is no path-rendering trigger, no single overlay with level slide (150ms), no back header, no branch/leaf rows with chevron-right, no deep-open on reopen, no Right/Left drill/back keyboard, no leaf-only vs any-node variants, no Esc-restores-pre-open-value. The control *is* the layout the spec forbids for hierarchical data.
- Required: full redesign per spec: ComboBox-identical trigger showing the middle-truncated " / " path; one overlay (shared panel recipe) showing one level at a time with drill/back motion; leaf commit semantics; deep-open on reopen; keyboard map (Right/Enter drill, Left/Backspace back, Esc cancel-restore).
- Fix sketch: rebuild on the ComboBox popover skeleton (trigger + Popover + owned list view with a level stack); keep `SetLevels`-style lazy child callbacks as the data source (they map cleanly to lazy branch loading + skeleton rows). Note: its option rows will inherit S-1's SelectionFill recipe. The 2026-07-02 RemoveRange crash in this file is FIXED (guard at :38-39).

#### S-6. RadioGroup has no keyboard model — not one tab stop, no roving arrows, no selection-follows-focus [P1] [M] [NEW]
- Control/File: RadioGroup — src/Darkraise.Win32UI/Controls/RadioGroup.cs:11-42; RadioButton — RadioButton.cs (no OnKeyDown; `Focusable = true` per atom, :12)
- Spec §: selection.md RadioGroup Keyboard ("one tab stop with roving focus: Tab enters on the selected option; Arrow Down/Right moves to the next enabled option and selects it; Home/End; Space; wrapping on"); design-system §10.
- Current: RadioGroup is a 42-line Panel that only wires `Click` handlers (`btn.Click += …`, :31-38). Every RadioButton is its own tab stop (`Focusable = true`), no control in the family overrides `OnKeyDown`, and the base synthesizes nothing — arrows and Space do nothing anywhere in the group. A keyboard user cannot change a radio selection at all.
- Required: the full spec map above, plus skipping disabled options.
- Fix sketch: make RadioGroup focusable and its children non-focusable (roving via group), handle Up/Down/Left/Right (+wrap, +skip disabled), Home/End, Space; keep `SelectedValue` in sync. Also missing from the composite (fold into the same work item): group label slot, validation slot + Invalid recipe (destructive stroke on unselected indicators + one message), horizontal and described layouts, and the 6px stack gap literal (:16) vs `SpacingSm` 8 (plain) / `SpacingMd` (described).

#### S-7. CheckBox: Space does not toggle (no keyboard activation) [P1] [S] [NEW]
- Control/File: CheckBox — src/Darkraise.Win32UI/Controls/CheckBox.cs (no OnKeyDown override); Control.cs:815 (`OnKeyDown` empty), InputRouter.cs:148-172 (no synthesis)
- Spec §: selection.md CheckBox Keyboard ("Tab reaches the checkbox; Space toggles (three-state instances cycle…). Enter does not toggle"); §10.
- Current: the control is focusable and shows a focus ring, but no key reaches `OnClick` — Space is dead. (Enter-does-not-toggle is satisfied vacuously.)
- Required: Space → same path as `OnClick()`; Enter ignored.
- Fix sketch: `OnKeyDown(0x20) => OnClick()` in CheckBox (and the RadioButton atom for parity when used standalone, though group-level S-6 is the primary owner).

#### S-8. SegmentedControl: no keyboard support [P1] [M] [NEW]
- Control/File: SegmentedControl — src/Darkraise.Win32UI/Controls/SegmentedControl.cs (Focusable = true, :17; no OnKeyDown; OnClick depends on `_hoveredIndex`, :353-357)
- Spec §: selection.md SegmentedControl Keyboard ("One tab stop. Left/Right (Up/Down vertical) move selection immediately, wrapping; Home/End jump to first/last enabled"); §10.
- Current: focus ring renders, but arrows/Home/End do nothing; `OnClick` selects `_hoveredIndex`, which is -1 without a mouse — the control is mouse-only.
- Required: arrows move selection immediately with wrap (orientation-aware), Home/End, disabled segments skipped once per-segment disable exists (S-13).
- Fix sketch: `OnKeyDown` switch mutating `SelectedIndex` with wrap; keep selection-follows-focus semantics (no separate focus index).

#### S-9. CheckBox binary recipe deviations: rest/hover fills, accent pressed stroke, 18px indicator [P2] [M] [NEW (supersedes 2026-07-02 hover fix)]
- Control/File: CheckBox — src/Darkraise.Win32UI/Controls/CheckBox.cs:36, 153-157
- Spec §: selection.md CheckBox Anatomy ("16×16px square") + States (Rest: "fill transparent, 1px `Border`"; Hover: "stroke `BorderHover`"; Pressed: "stroke `BorderHover` + fill `Surface1`").
- Current:
  ```csharp
  public int IndicatorSize => _indicatorSize > 0 ? _indicatorSize : Tokens.SpacingLg + 2; // 18   :36
  var uncheckedFill = IsPressed || IsHovered ? Tokens.Surface3 : Tokens.Surface1;               // :153
  var border = IsPressed ? Tokens.BorderFocus : IsHovered ? Tokens.BorderHover : Tokens.Border; // :155-157
  ```
  (a) Indicator is 18px derived from a *spacing* token (+2 literal) — spec is a one-size 16px on the §8 icon grid; (b) rest fill is `Surface1`, spec transparent; (c) hover/pressed fill jumps to `Surface3`, spec keeps fill transparent on hover and `Surface1` on press only; (d) pressed stroke is `BorderFocus` — an accent leak; §6 reserves the accent border for focus/open, pressed is `BorderHover`. Note tests/Darkraise.Tests/Win32UI/CheckBoxHoverTests.cs (`Unchecked_RestFill_IsSurface1`, `Unchecked_HoverFill_IsSurface3`) lock the superseded recipe in and must be updated with the fix. The Surface3 hover was the correct 2026-07-02 fix for fill-vs-host collisions; the new spec resolves the same problem with a stroke-led hover instead.
- Required: 16px indicator; transparent rest/hover fill with `Border`→`BorderHover` stroke; pressed `Surface1` fill + `BorderHover`; checked hover/press stay `Primary.Hover`/`Primary.Pressed` (already correct, :169-172).
- Fix sketch: change the default size expression, split fill from stroke state mapping, update the two tests.

#### S-10. RadioButton: same recipe deviations as S-9 [P2] [S] [NEW]
- Control/File: RadioButton — src/Darkraise.Win32UI/Controls/RadioButton.cs:34, 133-138
- Spec §: selection.md RadioButton Anatomy/States (16px circle; rest transparent + `Border`; hover stroke `BorderHover`; pressed `Surface1` + `BorderHover`).
- Current: `IndicatorSize = Tokens.SpacingLg + 2` (18px, :34); `unselFill = IsPressed || IsHovered ? Tokens.Surface3 : Tokens.Surface1` (:133); `border = IsPressed ? Tokens.BorderFocus : …` (:135-137). Selected disc + `Primary.Foreground` dot at `IndicatorSize / 3` (6px, :48, :155) is correct.
- Required/Fix: as S-9, on the circle. (The 2026-07-02 "hover Surface2 invisible" and "disabled selected loses dot" findings in this file are FIXED — :133 uses Surface3, :121-126 draws the disabled dot.)

#### S-11. Disabled recipe: gray-swap + global dim double-dims, and the global constant is 0.5 not 0.45 [P2] [M] [NEW]
- Control/File: CheckBox.cs:140-148; RadioButton.cs:117-127; VisualTreeRenderer — src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:62-63
- Spec §: selection.md CheckBox/RadioButton Disabled ("Whole row at 45% opacity; stroke drops to `BorderSubtle`"); design-system §3.6 (`DisabledOpacity` 0.45 is a named system constant), §6.
- Current: disabled indicators are hand-repainted as a gray recipe — `FillRoundedRectWithBorder(..., Tokens.Surface2, Tokens.Border)` with a `ForegroundSubtle` glyph (CheckBox :142-147; RadioButton :119-126) — losing the solid `Primary` fill; then the renderer *also* multiplies the whole subtree by `0.5f`:
  ```csharp
  if (!node.Enabled)
      effectiveOpacity *= 0.5f;   // VisualTreeRenderer.cs:62-63
  ```
  Result: a disabled-checked box is a triple-muted gray ghost instead of "the normal checked look at 45%". The 0.5 literal also contradicts the named 0.45 constant. (The 2026-07-02 "disabled checked draws an empty box" defect is FIXED — the glyph now draws — but the recipe is nonconforming.)
- Required: disabled = normal paint with stroke swapped to `BorderSubtle`, dimmed once at `DisabledOpacity` 0.45.
- Fix sketch: delete the per-control gray branches (keep only `Border`→`BorderSubtle`), add `DisabledOpacity` to ThemeTokens, use it in VisualTreeRenderer. Also applies to ComboBox/MultiSelect (their disabled state today is *only* the global dim; spec additionally wants `BorderSubtle` — ComboBox.cs:59-74 and MultiSelect.cs:121-136 have no Enabled branch) and to SegmentedControl/ListBox borders.

#### S-12. SegmentedControl selection change has no 90ms cross-fade [P2] [M] [NEW]
- Control/File: SegmentedControl — src/Darkraise.Win32UI/Controls/SegmentedControl.cs:39-50, 109-160
- Spec §: selection.md SegmentedControl Motion ("Selection change is a 90ms micro-fade (§2): the old segment's chip clears and the new segment's chip paints in — nothing slides… Labels cross-fade… over the same 90ms"); design-system §2/§7.
- Current: `SelectedIndex` setter is `Invalidate()` only (:44-49); the chip is painted per index with no transition state. **"Nothing slides" is satisfied** — there is no travelling pill and no position tween anywhere in the paint path (verified :109-160, :252-275) — but the required cross-fade is absent entirely (instant swap, which spec reserves for reduced motion).
- Required: 90ms opacity cross-fade of old/new chip fills and label colors; instant under reduced motion.
- Fix sketch: keep `_prevSelectedIndex` + a 0→1 tween (FrameScheduler, deregister on settle, per the control's D2D notes); lerp chip alpha and label colors by t.

#### S-13. SegmentedControl label weight: banned 500 that silently renders as 400 (spec wants 600) [P2] [S] [NEW]
- Control/File: SegmentedControl — src/Darkraise.Win32UI/Controls/SegmentedControl.cs:316, 345; ThemeManager.cs:371; ThemeRenderer.cs:52; also MultiSelect overflow chip — MultiSelect.cs:228, 249
- Spec §: design-system §4 ("Never use 500"); selection.md Segmented Anatomy ("label Small 12/600 for `CellSm`, Body 13/600 otherwise").
- Current: `isSelected ? Tokens.FontWeightMedium : Tokens.FontWeightNormal` (:345) with `FontWeightMedium = 500`, and the renderer maps `style = fontWeight >= 600 ? 1 : 0` — so the selected label draws at regular weight. Two consequences: the banned 500 is in the API path, and the spec's weight signal (all segment labels 600) is absent, leaving unselected-vs-selected distinguished by color/fill alone in the Outlined variant.
- Required: all segment labels 600 (`FontWeightBold` today maps to 600); on-color/muted per variant as already painted.
- Fix sketch: use the 600 token for every segment label; consider removing/renaming `FontWeightMedium` framework-wide (600 token is confusingly named `FontWeightBold`).

#### S-14. ComboBox/MultiSelect trigger paints its own Surface1 fill [P2] [S] [NEW]
- Control/File: ComboBox — src/Darkraise.Win32UI/Controls/ComboBox.cs:68; MultiSelect — MultiSelect.cs:130
- Spec §: selection.md intro rule 2 + ComboBox Anatomy/States ("no fill of its own (the host surface shows through), 1px `Border`", Rest = "host-surface fill").
- Current: `Background = Tokens.Surface1` in both `ComputeBoxStyle`s. Besides the spec break, the field family is internally inconsistent — TextBox uses `Tokens.Background` (TextBox.cs:447). On a `Surface1` host the trigger disappears into it; on `SurfaceBase` it reads as a filled chip rather than an outline field.
- Required: `Background = null` (host shows through); border ladder `Border`→`BorderHover`→`BorderFocus` (already correct, including open-keeps-BorderFocus, :62-65).
- Fix sketch: one-line each; verify demo pages that relied on the fill for contrast.

#### S-15. Dropdown reopen keeps stale scroll — selection can be off-screen [P2] [S] [KNOWN(2026-07-02 low, open)]
- Control/File: ComboBox.ComboBoxList — src/Darkraise.Win32UI/Controls/ComboBox.cs:279, 369-373; MultiSelect.MultiSelectList — MultiSelect.cs:449, 531-537
- Spec §: selection.md ComboBox Do ("preselect the current value's row and scroll it into view on open"); MultiSelect Do (selected-first on reopen).
- Current: `_scrolledToSelection` is set on the first paint of the list's lifetime and never reset; the Popover (and list) are created once per control (`EnsurePopover`, ComboBox.cs:215-242), so every reopen shows the previous scroll offset. 2026-07-02 review logged this at "Controls/ComboBox.cs:369" as a low; still present.
- Required: on every open, scroll the selected (Combo) / first-checked (Multi) row into view.
- Fix sketch: reset `_scrolledToSelection = false` in `Popover.Opened` (or call `EnsureVisible` from `SyncListState`).

#### S-16. ComboBox keyboard gaps: Alt+Down/F4 don't open; no Home/End; no type-ahead [P2] [M] [NEW]
- Control/File: ComboBox — src/Darkraise.Win32UI/Controls/ComboBox.cs:159-200
- Spec §: selection.md ComboBox Keyboard ("Closed: Alt+Down, F4, Enter, or Space opens; … type-ahead jumps by prefix. Open: … Home/End jump, … Tab commits and moves on").
- Current: the switch handles VK_DOWN/VK_UP (closed = change value directly ✓, open = move highlight ✓ clamped no-wrap ✓), VK_RETURN (open/commit ✓), VK_ESCAPE (close ✓ — value restore is trivially satisfied since the value only commits on Enter/click), VK_SPACE (open ✓). Missing: Alt+Down and F4 open keys, Home/End while open, prefix type-ahead (closed and open), and Tab-commits (Tab currently just moves focus; the popover light-dismisses without committing the highlight).
- Required/Fix sketch: add the three open keys, Home/End on the list, a small type-ahead buffer (shared with ListBox S-24), and commit-on-Tab while open.

#### S-17. MultiSelect keyboard gaps: no chip focus/removal, Up/Down don't open [P2] [M] [NEW]
- Control/File: MultiSelect — src/Darkraise.Win32UI/Controls/MultiSelect.cs:350-379
- Spec §: selection.md MultiSelect Keyboard ("Left/Right move a focus ring across chips, Delete or Backspace removes the focused chip, Backspace with no chip focused removes the last chip"; open keys as ComboBox).
- Current: Enter/Space open or toggle-without-closing ✓ (`ToggleHighlighted`, :364-372 — and the popover correctly **stays open across toggles**, the spec's cardinal rule), Esc closes ✓. Missing: any chip focus model (Left/Right/Delete/Backspace — chips are mouse-only via `_removeHitAreas`), Alt+Down/F4, Home/End, type-ahead. Removing a chip also has no focus-neighbor rule (§10).
- Required/Fix sketch: chip focus index + halo on the focused chip, Delete/Backspace removal with neighbor focus, shared open-key handling with ComboBox.

#### S-18. Category-wide missing states: Invalid and Busy nowhere implemented [P2] [L] [NEW]
- Control/File: CheckBox.cs, RadioGroup.cs, ComboBox.cs, MultiSelect.cs, ListBox.cs (no `Invalid`/`IsBusy` members anywhere in the category)
- Spec §: §6 state matrix ("A control that skips a state is a bug") + per-control States tables: CheckBox Invalid/Busy (spinner-in-footprint), RadioGroup Invalid (destructive strokes + one message), ComboBox Invalid (destructive border + message) and Busy (chevron→16px `Spinner`, 3 skeleton rows if open), MultiSelect ditto, ListBox Invalid (container border + message) and Busy (skeleton rows).
- Current: none of these exist in any of the six implementations; there are no properties to trigger them and no paint branches.
- Required: per-control recipes above; SegmentedControl is exempt from Invalid/Busy by spec (always has a value) but still needs Disabled polish (S-11).
- Fix sketch: shared `Invalid` flag on the field-family box style (destructive border + destructive halo), message rendering delegated to the future `Field` wrapper per text-input.md; Busy = chevron/spinner swap + static skeleton rows.

#### S-19. MultiSelect chip anatomy diverges: size, fill, border, hover model, growth [P2] [M] [NEW]
- Control/File: MultiSelect — src/Darkraise.Win32UI/Controls/MultiSelect.cs:187-294
- Spec §: selection.md MultiSelect Anatomy (chip = `CellSm` 24px, `RadiusSm`, `Surface2` fill, 1px `BorderSubtle`, Small 12 label, 16px X with `Surface3` circular hover fill; trigger grows to 2 wrapped rows then "+n"; `SpacingXs` gaps) + States ("Chip hover | X glyph gains a `Surface3` circular fill (16px) and goes `Foreground`. Chip body is not a button").
- Current: `tagH = 22f` literal (:188), fill `Surface3` with **no border** (:259-260), whole-chip hover via a hand-rolled pre-blended lerp `Color.Lerp(Tokens.Surface3, Tokens.Foreground, 0.10f)` (:259 — this is §3.6 `SubtleHoverFill` hand-rolled, and applied to the body which spec says is not a button), X is two raw 7px lines at 1.5f stroke (:283-287) with no circular hover fill, pads/gaps are literals 6/2/4 (:190-192), and the trigger never grows — it is fixed `Cell` height (MeasureOverride :385) with single-line overflow "+n" (functional ✓, :210-254) instead of the 2-row wrap. No chip add/remove motion (spec 150ms add / 90ms fade remove). No tooltip listing hidden values on the overflow chip.
- Required: spec metrics/tokens; hover feedback moves to the X glyph (`SubtleHoverFill`/`Surface3` circle); wrap-then-collapse growth with `RequestHostLayout` on height change (the control's own D2D note).
- Fix sketch: re-cut `OnPaintContent` chip pass against tokens; add `_chipFocusIndex` from S-17 while in there.

#### S-20. MultiSelect dropdown indicator is a hand-rolled 18px box, not the CheckBox recipe; no select-all row; no searchable variant [P2] [M] [NEW]
- Control/File: MultiSelect.MultiSelectList — src/Darkraise.Win32UI/Controls/MultiSelect.cs:528, 559-581
- Spec §: selection.md MultiSelect Anatomy ("each row = 16px CheckBox indicator (full CheckBox state recipe)… Optional pinned 'Select all' row using indeterminate"; "Searchable variant adds the ComboBox search well", mandatory above ~15 options — same gap applies to ComboBox's searchable variant, ComboBox.cs has none).
- Current: `checkSize = tokens.SpacingLg + 2` (18px, :528); unchecked = `Surface1` fill + `BorderHover` outline (:569-580 — the BorderHover choice was the 2026-07-02 low fix for overlay visibility and predates the new stroke recipe); checked = instant fill, no 150ms mark draw-in; `SelectAll()`/`ClearSelection()` exist as API (:72-87) but no pinned row UI, no indeterminate aggregate; no search well on either dropdown; no selected-first sort on reopen.
- Required: reuse the CheckBox indicator painter at 16px with its state matrix; pinned select-all row separated by `BorderSubtle` hairline; searchable variant (shared search-well component with ComboBox).
- Fix sketch: extract CheckBox's `DrawIndicator` into the shared glyph painter (CheckGlyphPainter already exists for DataGrid/TreeView — consolidate all three).

#### S-21. Overlay open motion: 150ms/120ms center-zoom vs Pop 180ms/~110ms from anchor edge [P3] [S] [NEW]
- Control/File: Popover (governs ComboBox/MultiSelect dropdowns) — src/Darkraise.Win32UI/Controls/Popover.cs:55 (`EnterScale => 0.95f`), :58 (`OpenDurationMs => 150f`), :61 (`CloseDurationMs => 120f`), :627-651 (pivot = center: `px = w / 2f, py = h / 2f`)
- Spec §: design-system §7 Pop ("fade 0→1 + scale 0.98→1 from the anchor edge", 180ms open, exits ~60% — and explicitly "no container closes at 120ms"); selection.md ComboBox Motion ("Pop, 180ms ease-out from the trigger's facing edge… close ≈ 110ms").
- Current: dropdowns zoom about the panel center at 0.95 scale over 150ms and close in 120ms — the exact close value the design system calls out as banned. Chevron rotation (AngleTween, exponential ~50ms settle, ComboBox.cs:24/:244-254) is not synced to the spec'd 150ms either.
- Required: 180/110ms, scale 0.98, pivot on the anchor edge (via the existing `EnterMotionParams` placement switch — extend it to move the pivot, not just the slide offset).
- Fix sketch: token-ize durations (§3.6 axis), change `EnterScale`, compute pivot from `_resolvedPlacement`.

#### S-22. Option-row geometry: full-bleed square fills, zero panel padding [P3] [S] [NEW]
- Control/File: ComboBox — src/Darkraise.Win32UI/Controls/ComboBox.cs:227 (`ContentPadding = 0`), :387/:391 (`FillRectangle` full width); MultiSelect — MultiSelect.cs:410, :553
- Spec §: selection.md ComboBox Anatomy ("Overlay… Vertical padding `SpacingXs` so row hover fills don't touch the panel border"; "Option row… `RadiusSm` hover/selection fill inset `SpacingXs` from panel edges").
- Current: rows are square, edge-to-edge rectangles touching the panel border on all four sides. (ListBox already does the rounded-inset fill, :239-258, though with 2f literals — see S-26.)
- Required: `RadiusSm` rounded fills inset `SpacingXs`, panel vertical padding `SpacingXs`.
- Fix sketch: mirror ListBox's fill geometry with tokens; set `ContentPadding = Tokens.SpacingXs` vertically.

#### S-23. ListBox hover is a blanket Surface3, spec wants host-relative steps [P3] [S] [NEW (conflicts with FIXED 2026-07-02 rationale)]
- Control/File: ListBox — src/Darkraise.Win32UI/Controls/ListBox.cs:248-258
- Spec §: selection.md ListBox States ("Hover | Row fill one visible step above the host: `Surface1` on `SurfaceBase`, `Surface2` on `SurfaceRaised`"); §3.1 (Surface3 is the *overlay-host* step).
- Current: `Tokens.Surface3` unconditionally, with the comment justifying it for borderless lists inside popovers (the 2026-07-02 fix). For the primary use — a bordered list as page content on `SurfaceBase` — hover now jumps three steps. The control has no host-surface knowledge, which is the real gap.
- Required: one visible step above the actual host (`Surface1`/`Surface2`/`Surface3` per host).
- Fix sketch: a `HostSurface`/`OnOverlay` hint (set by Popover when it hosts a ListBox) or the ambient surface-level tracking the token-model doc proposes; default `Surface1`, overlay hosts opt into `Surface3`.

#### S-24. ListBox multi-select semantics and keyboard: click-toggles instead of Ctrl/Shift model; no Ctrl+A/Home/End/Page/type-ahead; no checkbox-rows variant; no focus-row outline [P3] [M] [NEW]
- Control/File: ListBox — src/Darkraise.Win32UI/Controls/ListBox.cs:419-433 (click toggle), :455-500 (keys), :195-206 (no active-row outline)
- Spec §: selection.md ListBox Variants ("multi (Ctrl/Shift ranges)", "multi with checkboxes… toggling never clears other rows") + Keyboard ("Shift+Up/Down and Shift+Click extend a range; Ctrl+Click toggles one; Ctrl+A selects all; Home/End, PageUp/PageDown; type-ahead") + States (Focus-visible: "the active row inside shows a 1px `BorderFocus` rounded outline").
- Current: in `Multiple` mode a plain click toggles membership (:421-424) — the checkbox-variant behavior without the checkboxes; no modifier handling, no range anchor, no Ctrl+A, no Home/End/PageUp/PageDown, no type-ahead; arrows in multi move `_selectedIndex` (focus) without toggling ✓ and Space toggles ✓ (:488-497). No visual for the focused row (multi-mode focus is invisible). No checkbox-rows variant (only the generic `ItemTemplate` escape hatch). Also `ItemActivated` requires double-click/Enter ✓, `ActivateOnClick` opt-in ✓.
- Required: Windows-convention multi model + `BorderFocus` row outline + a first-class checkbox-rows mode; keep plain-click-toggles as the checkbox-variant behavior only.
- Fix sketch: modifier-aware click/arrow handling with a range anchor; reuse the shared check indicator (S-20); paint a 1px `BorderFocus` rounded outline on `_selectedIndex` when `IsFocusVisible`.

#### S-25. State-change animations are frame-rate dependent and don't follow the 150ms/90ms tempo [P3] [S] [NEW]
- Control/File: CheckBox — src/Darkraise.Win32UI/Controls/CheckBox.cs:25 (`CheckAnimSpeed = 0.25`), :372-384 (`OnFrameTick(float deltaMs) => TickAnimation()` — deltaMs ignored); RadioButton — RadioButton.cs:23, :289-301 (same pattern)
- Spec §: selection.md CheckBox Motion ("State pattern, 150ms… on uncheck both reverse in 90ms (exit ≈ 60%)"); RadioButton Motion (150ms select / 90ms deselect); §7.
- Current: `_checkT += (target - _checkT) * 0.25` per tick — the rate depends on tick frequency (FrameScheduler at monitor Hz vs the 8ms WM_TIMER fallback, :354), so a 120Hz display animates ~2× faster than 60Hz; entrance and exit run at the same speed (no 60% exit law); mark draw-in ✓ (tip-to-tail line reveal, :186-205) and indeterminate bar reveal ✓ exist and are the right shapes.
- Required: duration-based easing (150ms in / 90ms out) using `deltaMs`.
- Fix sketch: replace the per-tick multiplier with `t += deltaMs / duration` + ease-out curve; same for ToggleSwitch which this "mirrors".

#### S-26. Token discipline: type ramp and literals across the category [P3] [M] [KNOWN(2026-07-08 audit, ramp) + NEW instances]
- Control/File & instances:
  - Body text renders at 14px everywhere (`Tokens.FontSizeMd = 14`, DensityMetrics.cs:71) vs the §4 Body 13 step; no `FontSizeBody`/`FontSizeEmphasis`-named tokens exist — KNOWN framework-wide.
  - `IndicatorSize = Tokens.SpacingLg + 2` (CheckBox.cs:36, RadioButton.cs:34, MultiSelect.cs:528) — a spacing token repurposed as a size, off the 16px icon grid.
  - `MeasureOverride` hardcodes `Math.Min(200, available.Width)` (ComboBox.cs:205, MultiSelect.cs:386, ListBox.cs:560) and ListBox defaults to 6 visible rows (:556).
  - Row paddings `Tokens.SpacingSm + 2` (ComboBox.cs:365, MultiSelect.cs:526, ListBox.cs:214); ListBox stride/pad/inset literals `+2/+4/2f/2f` (:165-166, :225-227) where spec says `SpacingXs`.
  - SegmentedControl: icon size `fontSize + 2` (:303, :323 — spec 16px), icon gap `4` (:304), elevated chip inset `2f` (:260), separator insets `2/4` (:286-288); stale doc comment "Sm (28px), Md (36px), Lg (44px)" (:34) vs actual 24/32/40.
  - ComboBox/MultiSelect chevron `iconSize = 16f` literal (ComboBox.cs:83, MultiSelect.cs:147) — right value, unnamed.
- Spec §: design-system §12 rule 1 (no literal colors/sizes/durations; DRUI020 scope `Controls/**`), §4, §5.
- Required/Fix sketch: sweep alongside the SelectionFill conversion; introduce the ramp-named font tokens and a 16px `IconSize` token; these are exactly the sites the DRUI020 analyzer will flag.

#### S-27. Optical vertical centering not applied to any category label [P3] [M] [NEW]
- Control/File: every `Renderer.DrawText(..., vAlign: 1)` site in the category (CheckBox.cs:119-131, RadioButton.cs:97-109, ComboBox.cs:103-131/:395-407, MultiSelect.cs:170-275/:585-597, ListBox.cs:282-294, SegmentedControl.cs:307-348); ThemeRenderer.cs:36-54 delegates straight to the context's line-box centering
- Spec §: design-system §4 / §13.6 ("Single-line text inside a fixed-height control must be centered on its cap-height/baseline block… obvious on compact rows and filled selected states").
- Current: geometric line-box centering everywhere; the memory-noted padding-nudge fix was applied to other controls, not these. Most visible on `Cell` option rows and the segmented chip (a filled selected state — the spec's named worst case).
- Required: cap-height centering for single-line control labels.
- Fix sketch: implement once in the DrawText vertical-centering path (cap-height metric from DWrite font metrics), not per control.

#### S-28. ListBox container: paints page background, RadiusMd, BorderFocus on any focus [P3] [S] [NEW]
- Control/File: ListBox — src/Darkraise.Win32UI/Controls/ListBox.cs:195-206
- Spec §: selection.md ListBox Anatomy ("1px `Border`, `RadiusLg`, no fill of its own (host surface shows through)") + States (BorderFocus is the focus-visible treatment).
- Current: `Background = ShowBorder ? Tokens.Background : null` (:200) — punches a page-background hole into raised hosts; `Radius = RadiusMd` (:203) vs `RadiusLg`; `IsFocused ? Tokens.BorderFocus : Tokens.Border` (:197) applies the accent border on mouse focus too (halo itself is correctly `IsFocusVisible`-gated, :204).
- Required: no own fill, `RadiusLg`, accent border on focus-visible only (the always-on-focus accent border is the *text-input* recipe, not the list recipe).
- Fix sketch: three one-liners; re-check TimePicker's borderless columns after the change.

#### S-29. ListBox wheel-scroll leaves hover glued to the old row [P3] [S] [KNOWN(2026-07-02 low, open)]
- Control/File: ListBox — src/Darkraise.Win32UI/Controls/ListBox.cs:185-191 (frame tick doesn't recompute hover), :350-355 (hover only in OnMouseMove)
- Spec §: §6 hover integrity (stale hover is feedback on the wrong row).
- Current: scrolling under a stationary cursor keeps `_hoveredIndex` on the departed row. Logged 2026-07-02 (ListBox.cs:185); still present. Same latent issue in ComboBoxList/MultiSelectList (`OnFrameTick` invalidates but never rehit-tests, ComboBox.cs:346-352).
- Fix sketch: recompute the hover index from the last known cursor position in the frame tick while `_scroller.IsAnimating`.

#### S-30. Voice: ellipsis in selection placeholders [P3] [S] [NEW]
- Control/File: MultiSelect — src/Darkraise.Win32UI/Controls/MultiSelect.cs:36 (`Placeholder { get; set; } = "Select…"`); demo — samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs:290 etc. ("Select a fruit…", "Pick a month…"); CascadeSelect.cs:30 ("Select…")
- Spec §: design-system §9 (ellipsis only for opens-a-dialog and in-progress labels); selection.md ComboBox Content ("Placeholder names the decision: 'Select a region', sentence case, no ellipsis").
- Required/Fix: drop the ellipsis from the default and demo strings.

### Fixed items verified (for the record)

- **SegmentedControl min-content measurement (commit a352b74)** — FIXED and present: `MeasuredItemWidth`/`MaxItemWidth` use real `Renderer.MeasureText` with `SpacingMd * 2` padding (SegmentedControl.cs:414-433), `MeasureOverride` reports `MaxItemWidth * count` unclamped (:435-456); covered by tests (`Measure_CoversContent_NotClampedToAvailable`, `Measure_WidthIsWidestSegmentTimesCount`, SegmentedControlTests.cs:140/153). ThemeSettings' segmented editor option (79f3a96) consumes it correctly via `new SegmentedControl { Variant = _segmentedVariant, SizeVariant = FontSize.Sm }` (ThemeSettings.cs:321) inside labeled rows.
- **CascadeSelect RemoveRange crash** (2026-07-02 high) — FIXED: `if (path.Count > capturedLevel)` guard, CascadeSelect.cs:38-39.
- **Disabled checked/selected glyph vanish** (CheckBox/RadioButton, 2026-07-02) — FIXED (glyph now drawn, CheckBox.cs:143-147, RadioButton.cs:121-126), though the recipe itself is nonconforming (S-11).
- **Surface2→Surface3 overlay-hover conversions** (2026-07-02) — FIXED in ComboBoxList (:389-391), MultiSelectList (:551-553), ListBox (:255-257), CheckBox (:151-153), RadioButton (:131-133), each with the rationale comment. The §3.1 rule holds on the overlay surfaces; note S-9/S-10/S-23 where the new specs supersede the blanket fill choice.
- **MultiSelect unchecked outline Border→BorderHover on overlay** (2026-07-02 low) — FIXED at MultiSelect.cs:576-578 (superseded in turn by S-20's shared-recipe requirement).

### Demo/test gaps

- **Demo (samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs)**: good state coverage for CheckBox (indeterminate, disabled, disabled-checked, three-state :57-82) and Segmented (all three variants, sizes, vertical, icons). Missing: described (two-line) checkbox/radio rows, invalid/busy anywhere (blocked on S-18), MultiSelect select-all and overflow-tooltip scenarios, searchable combo (blocked on S-20), ListBox multi-with-checkboxes and empty-state, disabled single segment, and the CascadeSelect page demos the anti-pattern (blocked on S-5). Placeholders use banned ellipsis (S-30).
- **Tests (tests/Darkraise.Tests/Win32UI/)**: SegmentedControlTests cover variants + measurement well; CheckBox has hover/three-state/transition suites; ListBox has activate/corner-clip/scrollbar/wheel-routing; MultiSelectTagHoverTests cover chip hover; DropdownScrollbarTests cover both list scrollbars. Gaps: **no keyboard tests at all** for ComboBox/MultiSelect/RadioGroup/SegmentedControl/ListBox (the features largely don't exist — S-6/7/8/16/17/24); no reopen-scroll test (S-15); no selected-row paint contract tests (will be needed for the SelectionFill conversion — none can exist until the token does); CheckBoxHoverTests.cs:24-50 **asserts the superseded Surface1-rest/Surface3-hover recipe** and must flip with S-9; no CascadeSelect tests.

---

## Section F — Status + feedback — findings

### Coverage note

Reviewed (working-tree, 2026-07-10): `docs/win32ui/design-system.md` (§1–§7, §10–§13), `docs/win32ui/design/status.md`, `docs/win32ui/design/feedback.md`, `docs/win32ui/design/controls-catalog.md` (category rows + fold-candidates table), prior audits `docs/win32ui/reviews/2026-07-02-render-theme-review.md` and `2026-07-08-theme-token-discipline-audit.md`.

Code reviewed line-by-line: `src/Darkraise.Win32UI/Controls/{Badge,Avatar,Kbd,Stat,Spinner,SpinnerArc,Skeleton,ProgressBar,CircularProgressBar,Steps,NotificationBell,Alert,Banner,NotificationBanner,Toast,Highlight,Marquee,NotificationCard,NotificationVisuals,NotificationLayout}.cs`, plus `Builder/View.cs` factories, `Theming/ThemeTokens.cs`/`ThemeManager.cs`/`DensityMetrics.cs`, `Graphics/FrameScheduler.cs`, `Graphics/Direct2D/Direct2DDrawingContext.cs` (clip path), `SemanticVariant.cs`. Demos: `samples/Darkraise.Win32UIDemo/Demos/{StatusDemos,FeedbackDemos,ContainerDemos}.cs`. Tests: `tests/Darkraise.Tests/Win32UI/*`.

**Cross-cutting dependency:** many Required states below name tokens that do not exist yet (`FontFamilyMono`, the 7-step type ramp, `SubtleBackground`/`SubtleForeground`, `SubtleHoverFill`, `HighlightFill`, `SelectionFill`, `DisabledOpacity`, duration tokens). That token work is SF-28; per-control findings assume it lands first (tracked in the 2026-07-08 audit and 2026-07-10 universal-token-model design).

**Spec-vs-spec conflicts found while auditing** (need a docs decision, listed in SF-24/SF-30/SF-40): (1) `feedback.md` fully specs `Marquee` as sanctioned motion while `controls-catalog.md`'s fold table says "(remove)"; (2) `feedback.md`'s `NotificationBanner` spec describes an inbox ROW while the shipped class (and the catalog fold table) is a screen-scoped toast; (3) Toast spec says card fill `SurfaceOverlay` + Raise 3 while the NotificationCard spec (the shared body) says `SurfaceRaised` + `CardElevationMedium`; (4) catalog says Spinner 900 ms/rev, status.md says 1000 ms.

**Verified FIXED from 2026-07-02 review:** Badge overlay 2px separating ring (`Badge.cs:349-367`, via `GetInheritedBackground()`); Badge Secondary `Surface3` pill (`Badge.cs:509`); Skeleton `Surface3` fill (`Skeleton.cs:39`); ProgressBar track off `Surface2` (`ProgressBar.cs:61`, but see SF-19); Steps/Stat/Avatar/Highlight/NotificationBell property invalidation (all setters now invalidate); NotificationBanner theme propagation (`NotificationBanner.cs:391-409` RefreshThemeTree + DWM re-push); Toast `_active` registry cleanup (`Toast.cs:297-305, 324-329`); Toast narrow-window width clamp (`Toast.cs:226`).

Severity: P0 none found. P1 = ships wrong pixels against a load-bearing rule everywhere used. P2 = recipe/behavior/perf/a11y contract breaks. P3 = polish, literals, missing optional features, doc alignment.

### Findings

#### SF-1. NotificationCard still paints the banned 4px left accent stripe [P1] [S] [KNOWN(feedback.md §NotificationCard set-rationalization; 2026-07-02/07-08 context)]
- Control/File: NotificationCard (shared body of Toast + NotificationBanner) — `src/Darkraise.Win32UI/Controls/NotificationCard.cs:18` (`StripeWidth = 4`), `:196-208` (paint).
- Spec §: design-system §2 ("accent stripes/spines are BANNED framework-wide"); feedback.md Toast anatomy ("**No left accent stripe**"); feedback.md NotificationCard "Set rationalization" (stripe is retiring in favor of icon + `VariantBorder`).
- Current: `ctx.FillRoundedRectSides(x, area.Y, StripeWidth, h, 2, accent, roundLeft: true, roundRight: false);` inside a rounded clip; `ContentLeft = 44; // stripe + icon + gap` (`:19`).
- Required: no stripe; semantics carried by the 18px variant icon and the opt-in `VariantBorder`.
- Fix sketch: delete the stripe block and `StripeWidth`; recompute `ContentLeft` (icon inset + icon + gap); update `NotificationTests.Accent_stripe_is_clipped_to_the_cards_rounded_corners` (tests/Darkraise.Tests/Win32UI/NotificationTests.cs:201) to assert stripe absence; drop the stripe wording from the class doc-comment and the catalog's NotificationCard row.

#### SF-2. Steps violates the §2 current-item marker recipe (solid current disc, no done check, 2px strokes) [P1] [M] [NEW]
- Control/File: Steps — `src/Darkraise.Win32UI/Controls/Steps.cs:64-92`.
- Spec §: design-system §2 (current = 1px `Primary` bordered disc + `Primary` number; done = solid `Primary` disc + check; connectors 1px `Primary`/`Border`); status.md Steps anatomy/states.
- Current: `var bg = isCompleted || isActive ? Tokens.Primary.Base : Tokens.SurfaceRaised;` (`:66`) — the CURRENT step is a solid `Primary` disc; border width `isActive ? 2f : 1f` (`:68`); numbers are never replaced by a check glyph (no check-drawing code exists); connector is a 2px bar: `ctx.FillRectangle(cx + circleSize, lineY - 1, gap, 2, lineColor);` (`:91`).
- Required: current = `SurfaceRaised` fill + 1px `Primary` border + `Primary.Base` number (12/600); done = solid `Primary.Base` disc + 12px check in `Primary.Foreground` (number removed); todo = transparent + 1px `Border` + `ForegroundMuted` number; connectors 1px hairlines with `SpacingSm` gap off each disc edge; no stroke anywhere thicker than 1px.
- Fix sketch: branch the disc recipe three ways (todo/current/done), draw the check via two lines (reuse `CircularProgressBar.DrawCheck` geometry), thin the connector to a pixel-snapped 1px line inset 8px from disc edges, drop the 2f active border.

#### SF-3. Alert has no leading icon and no subtle fill — semantic variants are color-only (tinted title) [P1] [M] [NEW]
- Control/File: Alert — `src/Darkraise.Win32UI/Controls/Alert.cs:49-89, 120`.
- Spec §: feedback.md Alert anatomy/variants ("the hue lives in the icon, the border, and the subtle fill — the title and body always stay neutral"; icon mandatory on Info/Success/Warning/Destructive); design-system §3.4 subtle recipe, §10 (never color alone).
- Current: `private (Color Background, Color Border) VariantColors() => (Tokens.Surface1, _variant.Colors(Tokens)?.Base ?? Tokens.Border);` (`:120`) — every variant fills `Surface1` (no 14% tint); no icon is drawn anywhere; the title is tinted with the variant base: `var titleColor = _variant == SemanticVariant.Default ? Tokens.Foreground : border;` (`:54`).
- Required: fill = variant `SubtleBackground` (base @14% over host), border = variant `Base`, fixed 16px variant glyph (`Info`/check-circle/triangle-alert/circle-x) in the variant's subtle foreground, title always `Foreground` 600, body `ForegroundMuted`. Optional dismiss button and action row per spec (see SF-33 for the feature list).
- Fix sketch: add an icon column (16px glyph, `SpacingMd` gap, top-aligned with title); switch `VariantColors` to the shared subtle recipe (base @ α36 source-over) once SF-28 lands; neutralize the title color; also replace the `Padding(16,12)` and StackLayout gap `4` literals with `SpacingLg/Md/Xs` (KNOWN 2026-07-08 audit: Alert.cs:20/21).

#### SF-4. Avatar defaults to a solid Primary disc — explicitly banned by the spec [P1] [S] [NEW]
- Control/File: Avatar — `src/Darkraise.Win32UI/Controls/Avatar.cs:79, 95`.
- Spec §: status.md Avatar variants ("Solid accent discs are banned: `Primary` means interactive (§1.3) and an avatar is not"; "Don't use `Primary` as an avatar fill"); design-system §1.3.
- Current: `Background = CustomBackground ?? Tokens.Primary.Base` (`:79`); initials in `Tokens.Primary.Foreground` (`:95`). Every default avatar is an accent-solid disc that reads as clickable.
- Required: **Neutral** default = `Surface3` fill + `Foreground` initials + 1px `Border`; **Identity** = deterministic hash of an identity key into the five `ChartColors` with the subtle recipe (14% fill + chart-color initials).
- Fix sketch: change the default `ComputeBoxStyle` to the neutral recipe; add an `IdentityKey` (or reuse Initials) → `ChartColors[hash % 5]` subtle fill path; keep `CustomBackground` as the escape hatch. Feature gaps (dot, stack, icon fallback) tracked in SF-34.

#### SF-5. Banner is a rounded, hand-lerped inline row — spec is a square docked strip with subtle fill and neutral text [P1] [L] [NEW]
- Control/File: Banner — `src/Darkraise.Win32UI/Controls/Banner.cs:99-125, 127-157, 236-249`.
- Spec §: feedback.md Banner anatomy/variants/motion; design-system §3.4 (`SelectionFill`/subtle fills are "never a pre-blended lerp"), §10.
- Current:
  - Shape: `Radius = new CornerRadius(Tokens.RadiusMd)` + full 1px border (`:105-107`) — spec: radius 0, no top/side borders, single 1px bottom hairline in variant `Base`.
  - Fill: `var bg = Color.Lerp(Tokens.Surface1, c, dark ? 0.18f : 0.10f);` (`:122`) — a hand-rolled pre-blended lerp at 18%/10%, exactly the pattern §3.4 bans; spec: variant `SubtleBackground` (base @14% composited).
  - Text: `var text = Color.Lerp(c, dark ? white : black, …)` (`:123`) tints the MESSAGE with the variant hue — spec: message stays neutral `Foreground`; only the icon is variant-colored.
  - Layout: content left-aligned (`hAlign: 0`, `:152`) — spec: icon+message+action centered as a group.
  - Icon: optional with no per-variant default (`:47-57`) — spec: semantic variants carry a mandatory fixed glyph (§10).
  - No Solid emphasis, no one-banner queueing, no Slide motion (dismiss is `Visible = false`, `:206`).
  - Min height literal `40` (`:242`) instead of `CellLg`; padding `(16, 10)` vs `SpacingLg`/`SpacingSm`.
- Required: docked square strip per spec (subtle + solid emphases, bottom hairline, centered content, neutral text, mandatory variant icon, Slide 240ms in / ~150ms out with layout-height sync, one banner at a time).
- Fix sketch: this is a rewrite of the paint/box-style layer plus an enter/leave height animation driven through the host layout pass; keep `Action`/`Dismissible` API. The dismiss button should also become keyboard-reachable (spec: action then dismiss are tab stops) — today it is hand-painted and unreachable (`:160-209`).

#### SF-6. Kbd hardcodes "Consolas" instead of resolving a mono token [P2] [S] [KNOWN(2026-07-08 audit)]
- Control/File: Kbd — `src/Darkraise.Win32UI/Controls/Kbd.cs:61` (draw), `:87` (measure).
- Spec §: design-system §4 ("every control resolves the mono face by token — none hardcodes `\"Consolas\"`"); status.md Kbd anatomy (Cascadia Mono).
- Current: `ctx.DrawText(Text, "Consolas", …)` / `Renderer.MeasureText(Text, "Consolas", …)`.
- Required: `Tokens.FontFamilyMono` (= "Cascadia Mono" with Consolas fallback) — token does not exist yet (SF-28).
- Fix sketch: add `FontFamilyMono` to `ThemeTokens` and substitute at both call sites (same fix family as CodeDisplay.cs:60/559, CountdownTimer.cs:55/72).

#### SF-7. Badge/Kbd Sm sizes use sub-Caption 10f (and Kbd Md is 11 where spec says 12) [P2] [S] [KNOWN(2026-07-08 audit)]
- Control/File: Badge — `src/Darkraise.Win32UI/Controls/Badge.cs:552` (`BadgeSize.Sm => 10f`); Kbd — `Kbd.cs:112-114` (`Sm => 10f, Md => 11f, Lg => 13f`); Avatar shares the disease (`Avatar.cs:133` `Sm => 10f`).
- Spec §: design-system §4 ("there is no sub-Caption step (Badge/Kbd `Sm` conform to Caption 11)"); status.md Badge ("`Caption` 11px weight 600 (Sm)"), Kbd ("`Caption` 11px (Sm) / `Small` 12px (Md)").
- Current: literal 10f for both Sm faces; Kbd Md at 11 (spec 12). Kbd's `Lg` size (13f) has no spec counterpart at all — the spec defines only Sm/Md.
- Required: Badge Sm = Caption 11/600; Kbd Sm = Caption 11/400, Md = Small 12/400; retire (or spec) `KbdSize.Lg`. Badge Sm fixed height should land at 16px (today text+0 pad ≈ 13px; spec Sm 16 / Md 20).
- Fix sketch: swap to `FontSizeCaption`/`FontSizeSmall` ramp tokens (SF-28) and derive the fixed heights from the type step per spec.

#### SF-8. Kbd cap recipe wrong: Surface3 + BorderHover + inset shadow + bold, vs SurfaceRaised + Border + BorderSubtle hairline + 400 [P2] [S] [NEW]
- Control/File: Kbd — `src/Darkraise.Win32UI/Controls/Kbd.cs:29-50` (box), `:63` (draw `fontStyle: 1`), `:87` (measure `fontWeight: 700`).
- Spec §: status.md Kbd anatomy ("`SurfaceRaised` fill, 1px `Border` outline. A second 1px hairline in `BorderSubtle` runs along the inside bottom edge — the key's depth comes from this hairline, never a shadow"; text weight 400); D2D notes ("drawn inside the border, not as an inset shadow").
- Current: fill `Tokens.Surface3`, border `Tokens.BorderHover` (a hover token at rest), depth via an inset `BoxShadow` (`new BoxShadow(… Color: new Color(0,0,0,26), Inset: true)`), text drawn bold. (The Surface3/BorderHover combo was the 2026-07-02 visibility fix; the 07-08 spec then chose a different recipe.)
- Required: `SurfaceRaised` fill, 1px `Border`, a pixel-snapped 1px `BorderSubtle` line along the inside bottom edge, mono text at weight 400, min-width = cap height (square single glyphs), single-letter uppercase transform, cap heights 18 (Sm) / 20 (Md).
- Fix sketch: replace the inset shadow with a `DrawLine` in `OnPaintContent`; drop the bold flag and the `fontWeight: 700` measure (also resolves the mixed measure/draw weight); add `Math.Max(w, h)` min-width and `ToUpperInvariant()` for 1-char text.

#### SF-9. Stale-repaint auto-properties remain across the category [P2] [S] [KNOWN(2026-07-02, still open) + NEW items]
- Control/File + evidence:
  - Kbd — `Kbd.cs:26-27` `public string Text { get; set; } = ""; public KbdSize Size { get; set; }` — flagged 2026-07-02 ("invalidate nothing at all"), still bare; Text drives measured width.
  - Alert — `Alert.cs:34-35` `Title`/`Description` bare — flagged 2026-07-02 (low), still open; Description drives wrapped measured height.
  - Banner — `Banner.cs:44` `public string Text { get; set; } = "";` — NEW, same class.
  - ProgressBar — `ProgressBar.cs:34-35` `Min`/`Max` bare (repaint + fraction stale); CircularProgressBar — `CircularProgressBar.cs:73-74, 88-95` `Min`/`Max`/`Shape`/`Variant`/`Size`/`Thickness`/`ShowLabel`/`Label` all bare; `Size` is size-affecting (needs `RequestHostLayout`).
  - Spinner — `Spinner.cs:37-39` `Size`/`Variant`/`Duration` bare (`Size` is size-affecting); Marquee — `Marquee.cs:19-20` (masked at runtime by the per-frame invalidate, but stale if paused).
- Spec §: framework invalidation rule (design-system §13.8; memory `feedback_win32ui_state_invalidation`).
- Required: appearance props call `Invalidate()`; size-affecting props also `RequestHostLayout()`.
- Fix sketch: mechanical setter conversion, mirroring the already-fixed Steps/Stat/Avatar/Highlight setters.

#### SF-10. Highlight match fill hand-rolls Primary@60 instead of `HighlightFill` [P2] [S] [KNOWN(2026-07-08 audit)]
- Control/File: Highlight — `src/Darkraise.Win32UI/Controls/Highlight.cs:84-91`.
- Spec §: design-system §3.6 (`HighlightFill` = translucent `Primary` search-match mark, one token shared with the code editor).
- Current: `new Color(Tokens.Primary.Base.R, …, 60)` (α60 ≈ 24%).
- Required: single named token so accent/mode switches restyle it centrally (CodeDisplay.Rendering.cs:862 uses Foreground@32 for the same job — the audit says: decide and unify).
- Fix sketch: add `HighlightFill` to `ThemeTokens`, consume here and in the code editor.

#### SF-11. "Highlight" name collision: the spec'd attention-flash control does not exist; the shipped Highlight is the text-match accent [P2] [L] [NEW]
- Control/File: Highlight — `src/Darkraise.Win32UI/Controls/Highlight.cs` (whole file is a text-run match renderer).
- Spec §: feedback.md Highlight (a one-shot overlay flash: SubtleBackground tint + 1px ring over a target's expanded bounds, 150/600/600ms self-terminating timeline, hit-test transparent, FrameScheduler one-shot); controls-catalog.md guidance ("the attention-flash **Highlight** stays a distinct control, while the query-match text accent … becomes a Label capability — they were two different things wearing one name").
- Current: `Highlight` renders `Text` with the first `Query` match tinted (`:50-97`); nothing in the codebase implements the flash overlay, its timeline, or its variants.
- Required: (a) build the flash-overlay Highlight per feedback.md (self-deregistering timeline, expanded-rect invalidation only); (b) migrate the query-match rendering into `Label` as a capability per the catalog; sequencing/naming needs a maintainer decision since both want the same class name.
- Fix sketch: new foreground-layer overlay control registered on the target's render host; keep the current class temporarily as `Label` match-emphasis plumbing.

#### SF-12. Inline Badge uses pill radius and double the spec padding [P2] [S] [NEW]
- Control/File: Badge — `src/Darkraise.Win32UI/Controls/Badge.cs:288` (`Radius = new CornerRadius(9999)`), `:558-565` (`PaddingFor`: Sm (8,0) / Md (10,2) / Lg (12,4) per side).
- Spec §: status.md Badge anatomy ("Container: rounded rect, `RadiusSm` … horizontal padding `SpacingXs` (Sm) / 6px (Md)"); pill radius is reserved for OVERLAY count badges only ("Overlay count badges use pill radius (clamped) so a single digit reads as a circle").
- Current: every inline badge is a full capsule with 16/20/24px total horizontal padding (spec: 8/12).
- Required: inline = `RadiusSm` (4), horizontal padding 4 (Sm) / 6 (Md) per side; overlay keeps the capsule (already correct at `:363`).
- Fix sketch: branch `ComputeBoxStyle` radius on `Child is null`; shrink `PaddingFor`. Visual diff is large (all demos/tables) — flag in the changelog.

#### SF-13. Toast behavior contract gaps: no hover pause, no 3-toast cap/queue, wrong dwell, no keyboard path [P2] [M] [NEW]
- Control/File: Toast — `src/Darkraise.Win32UI/Controls/Toast.cs:25, 187` (4s dwell), `:46` (`IsHitTestVisible = false`), `:205-220` (unbounded stack), no hover/key handlers anywhere in the file.
- Spec §: feedback.md Toast states/motion/keyboard ("Hover … **all** toast timers pause"; dwell 5s / 8s with action / Destructive+progress persist; "maximum 3 visible per corner; further toasts queue FIFO"; F6/Tab/Esc cycle; border steps `BorderHover` on hover).
- Current: dwell is a flat 4s for every variant; hovering a toast does nothing (the wrapper is hit-test invisible; the card has no hover hook into the timer); `_active` stacks without limit; there is no F6/Esc handling and no action-button slot; newest toast lands FARTHEST from the corner (`PositionToasts` accumulates offsets in insertion order, `:213-216`) where the spec wants newest closest.
- Required: per spec above.
- Fix sketch: surface `IsHovered` from `_card` (it is hit-testable) to pause `_elapsedMs`; make dwell default 5s, 8s when an action child is present, `Timeout.Infinite` for Destructive; cap visible-per-corner at 3 with a pending queue in `ShowCore`; iterate `_active` newest-first per corner for offsets.

#### SF-14. Toast keeps a continuous frame tick alive for the whole dwell — full-window repaint at 60fps per toast [P2] [S] [NEW]
- Control/File: Toast — `src/Darkraise.Win32UI/Controls/Toast.cs:286-291` (dwell accumulates inside `OnFrameTick` while registered); FrameScheduler — `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:91-92` (`if (…_continuousControls.Count > 0) _owner.InvalidateVisual();` — any continuous registration invalidates the whole window every frame).
- Spec §: feedback.md Toast D2D notes ("Unregister the continuous frame tick as soon as the enter animation settles and re-register only for exit — the dwell countdown alone must not keep a per-frame tick alive"); design-system §11 (continuous effects stop when idle).
- Current: a 4-second toast forces ~240 full-window repaints after its 220ms entrance has settled; N toasts extend the window.
- Required: unregister at `_animProgress >= 1`, drive the dwell with a coarse timer (HWND timer or MessageLoop-delayed callback), re-register for the exit slide.
- Fix sketch: replace the dwell branch in `OnFrameTick` with `StopAnim()` + `SetTimer`-style one-shot; `BeginLeave` already re-registers.

#### SF-15. Continuous tickables never deregister when hidden: Spinner, Skeleton, Marquee, indeterminate bars burn frames invisibly [P2] [M] [NEW]
- Control/File: Spinner — `Spinner.cs:86-98` (register in ArrangeOverride, unregister only in OnDisposing); Skeleton — `Skeleton.cs:55-78` (same, plus `InvalidateBoxStyle` EVERY frame at `:60`); Marquee — `Marquee.cs:67-88` (same, plus `Invalidate()` every frame at `:70`, even when `Text` is empty); ProgressBar — `ProgressBar.cs:112-127` (indeterminate stays registered while hidden); CircularProgressBar — `CircularProgressBar.cs:335-342`.
- Spec §: status.md Spinner D2D notes ("must deregister when unparented or hidden"), Skeleton ("deregister when hidden"), feedback.md Marquee ("the tick **stops** when the control is hidden, its window is minimized, or the stream has no items"); design-system §11 budget. FrameScheduler.Tick invalidates the whole window per frame while ANY continuous control is registered (`FrameScheduler.cs:91-92`), so one skeleton behind a collapsed panel pins a 60fps full-window repaint loop.
- Current: only disposal unregisters (plus the scheduler's defensive drop when `OwnerWindow` goes null, `FrameScheduler.cs:81-84`). `Visible = false`, a hidden tab, or a minimized window changes nothing. Additional edge: after the defensive drop (detached-without-dispose), `_scheduler` stays non-null so the control NEVER re-registers when re-attached (`Spinner.cs:86` guard `_scheduler is null`) — it freezes.
- Required: register/unregister on effective visibility; empty-content marquee must not tick; re-registration after re-attach.
- Fix sketch: shared helper (e.g. `ContinuousTickRegistration` struct) hooked to `Visible` changes and `OnFrameTick`-time `IsEffectivelyVisible` checks; null `_scheduler` when the defensive drop fires (or re-check registration each Arrange).

#### SF-16. SpinnerArc bakes a track ring into Spinner (spec: none) and gives CircularProgressBar an accent-alpha track (spec: Surface3) [P2] [S] [NEW]
- Control/File: SpinnerArc — `src/Darkraise.Win32UI/Controls/SpinnerArc.cs:14, 22-26` (`TrackAlpha = 48`; "Faint full-circle base track"); consumed by `Spinner.cs:57` and `CircularProgressBar.cs:167`.
- Spec §: status.md Spinner anatomy ("A single stroked arc … **No track ring**, no fill, no text"); CircularProgressBar variants ("**Indeterminate**: track ring stays" — i.e. the `Surface3` track, not `color@48`).
- Current: both consumers get a `color.WithAlpha(48)` full circle.
- Required: Spinner draws the arc only; CircularProgressBar's indeterminate mode draws its normal `Surface3` track (see SF-19) under the rotating arc.
- Fix sketch: add a `drawTrack: bool`/track-color parameter to `SpinnerArc.Draw`; Spinner passes none, CPB passes its track color.

#### SF-17. ProgressBar determinate value changes snap — the §7 240ms width animation is missing [P2] [S] [NEW]
- Control/File: ProgressBar — `src/Darkraise.Win32UI/Controls/ProgressBar.cs:24-32` (`Value` setter: clamp + `Invalidate()` only), `:83-89` (paint uses raw fraction).
- Spec §: design-system §7 ("determinate bars animate width changes over 240ms"); status.md ProgressBar motion ("never snap").
- Current: fill width jumps to the new fraction on the next paint. (CircularProgressBar already implements the tween pattern — `CircularProgressBar.cs:50-71, 302-315` — at the wrong 350ms, see SF-37.)
- Required: 240ms ease-out width tween; corrections faster than 90ms may snap backward.
- Fix sketch: port the CPB `_drawnFraction`/`_animatingValue` mechanism (including the `_initialized` no-animate-on-first-arrange guard).

#### SF-18. ProgressBar track is `Surface3`; the spec's track is the recessed `SurfaceSunken` well [P2] [S] [NEW — supersedes the 2026-07-02 fix]
- Control/File: ProgressBar — `src/Darkraise.Win32UI/Controls/ProgressBar.cs:61` `ctx.FillRoundedRect(ox, oy, w, h, radius, Tokens.Surface3);`.
- Spec §: status.md ProgressBar anatomy ("fill `SurfaceSunken` — the track is a recessed well like a scroll track (§3.1), so no border").
- Current: `Surface3` (the 2026-07-02 fix moved it off invisible `Surface2`; the 2026-07-08 spec then chose `SurfaceSunken`). Also radius is `Tokens.RadiusSm` (`:58`) rather than pill `h/2` — coincidentally equal at the default 8px height but wrong for any other height.
- Required: `SurfaceSunken` track, pill radius clamped to `h/2`, fill minimum visible width = track height.
- Fix sketch: token swap + `radius = h / 2f` + `fillW = Math.Max(fillW, h)` when fraction > 0.

#### SF-19. CircularProgressBar track is `Surface2` — invisible inside popovers/menus in dark mode [P2] [S] [NEW]
- Control/File: CircularProgressBar — `src/Darkraise.Win32UI/Controls/CircularProgressBar.cs:173` `DrawArc(ctx, x, y, dia, t, StartAngle, TotalSweep, Tokens.Surface2);`.
- Spec §: status.md CircularProgressBar anatomy ("**Track ring**: … `Surface3` (a ring floats on the card, so it needs the visible step, not the sunken well)"); design-system §3.1 overlay-hover/visibility rule. Same defect class as the 07-02 Badge/Skeleton/ProgressBar `Surface2` fixes, but this site was missed.
- Current: on `SurfaceOverlay` hosts (dark `Surface2` == overlay surface) the ring's remaining track disappears; a 10% ring reads as a floating arc-fragment.
- Required: `Surface3`.
- Fix sketch: one-token swap; also feeds SF-16's indeterminate track.

#### SF-20. CircularProgressBar center label uses banned weight 500 and off-spec sizes; Sm draws a label the spec forbids [P2] [S] [NEW]
- Control/File: CircularProgressBar — `src/Darkraise.Win32UI/Controls/CircularProgressBar.cs:225` (`Tokens.FontWeightMedium` = 500, set in `ThemeManager.cs:371`), `:132-138` (Sm 12 / Md 14 / Lg 18), `:191-209` (label drawn at every size).
- Spec §: design-system §4 ("Never use 500 — renders inconsistently in GDI/DirectWrite fallback"); status.md CircularProgressBar anatomy ("Md: `Small` 12px 600; Lg: `Title` 16px 600 … **Sm has no center label**; its value sits beside the ring").
- Current: weight 500 everywhere; Md label at 14 (spec 12), Lg at 18 (spec 16); Sm (32px ring) squeezes a 12px label inside; completion check is the variant color (`:202` passes `color`) where spec says the check glyph is `Success` (status.md variants) and cross-fades 150ms (it snaps).
- Required: per spec above.
- Fix sketch: weight 600, size per ramp, suppress the center label at Sm (side value is the host's job or a small trailing label), color the check `Tokens.Success.Base`.

#### SF-21. NotificationBell implements only hover of the §6 matrix, on a circular 36px target instead of the 32px `RadiusMd` square [P2] [M] [NEW]
- Control/File: NotificationBell — `src/Darkraise.Win32UI/Controls/NotificationBell.cs:35-36` (`Radius 9999`, `Background = IsHovered ? Tokens.Surface2 : transparent`), `:69-70` (36×36), no mouse-down/up, focus, or key handling in the file.
- Spec §: status.md NotificationBell ("32×32px (`Cell`) square hit target, `RadiusMd` — the bell is not special enough for a circle"; full §6 matrix: pressed `Surface3` instant, focus-visible ring + halo, open holds `Surface3`, disabled 45%); design-system §6, §10 (Enter/Space open, Esc returns focus), §8 (icon-only buttons require a tooltip).
- Current: hover fill only; `Focusable = true` but no focus-visible paint, no pressed fill, no Enter/Space activation, no open-state hold, no tooltip, no Click event surface of its own.
- Required: per spec; it is the category's only interactive control and must carry the full matrix.
- Fix sketch: adopt the standard icon-button recipe (pressed via `IsPressed` in `ComputeBoxStyle`, focus ring via the shared focus-visible painter, `OnKeyDown` Enter/Space → `OnClick`), 32×32 + `RadiusMd`, and a `Tooltip` defaulting to "Notifications (N unread)".

#### SF-22. NotificationBell badge: 9px sub-Caption text, no 2px host ring, no dot mode, no ping [P2] [M] [NEW]
- Control/File: NotificationBell — `src/Darkraise.Win32UI/Controls/NotificationBell.cs:45-66`.
- Spec §: status.md NotificationBell anatomy ("solid `Destructive` pill, 16px tall, min-width 16px … `Caption` 11px 600 on-color text … with a 2px ring in the host surface"; dot mode 8px + ring; badge paint-only); motion (one-shot ping ripple 320ms per arrival, count cross-fade 90ms); design-system §4 (no sub-Caption sizes).
- Current: `ctx.DrawText(txt, Tokens.FontFamily, 9f, …)` (`:56`) — 9px literal, the smallest text in the framework; pill is 14px tall / 18px wide for 2+ digits (`:49-52`); painted directly on the bell with NO separating ring (the 2026-07-02 ring fix landed in `Badge.cs` overlay mode only — this hand-rolled badge never got it); no dot mode; no ping ripple; no appear/disappear motion.
- Required: per spec above.
- Fix sketch: either compose the real overlay `Badge` (which already draws the ring via `GetInheritedBackground`, `Badge.cs:349-367`) or copy its ring + Caption-11 geometry; add `ShowDot` and the one-shot ripple as a finite FrameScheduler registration that self-deregisters.

#### SF-23. NotificationBanner: the shipped class is a screen-scoped toast; the spec under that name is an inbox row that does not exist [P2] [L] [NEW]
- Control/File: NotificationBanner — `src/Darkraise.Win32UI/Controls/NotificationBanner.cs` (WS_POPUP top-level toast popup, `:179-184`); no inbox-row control exists anywhere in `Controls/`.
- Spec §: feedback.md NotificationBanner (an inbox ROW: unread dot gutter, avatar, title/preview, meta-slot cross-fade, Up/Down/Enter/Delete keyboard model, Unfold arrivals); controls-catalog.md fold table (`NotificationBanner → Toast (screen-scoped)`: "the 'Banner' name is also misleading since it is not an inline page bar at all").
- Current: the class shares `NotificationCard` with Toast and differs only in scope — exactly what the catalog says should become a Toast position/scope flag; meanwhile the notification-inbox row (what a `NotificationBell` popover lists) has no control, so the spec'd surface is unimplemented.
- Required: docs+code decision: (a) fold screen scope into `Toast` (or rename the class, e.g. `ScreenToast`), and (b) implement the inbox `NotificationBanner` row per feedback.md (or rename that spec, e.g. `NotificationItem`). Until then the name resolves to the wrong spec.
- Fix sketch: start with the rename/fold (mechanical, catalog-endorsed); the inbox row is a new control (row states, meta cross-fade, unread weight/dot).

#### SF-24. Marquee misses the entire behavioral contract: no hover pause, no hidden/empty stop, no strip recipe, muted text, RTL, edge fades [P2] [M] [NEW]
- Control/File: Marquee — `src/Darkraise.Win32UI/Controls/Marquee.cs` (89 lines total).
- Spec §: feedback.md Marquee (this reviewer's task item 7: the spec DOES sanction Marquee — "the *only* sanctioned continuous motion in the system besides progress indicators" — but under hard conditions; the controls-catalog fold table simultaneously says "(remove)" — a spec-vs-spec conflict to resolve, see SF-40).
- Current vs required:
  - Strip: no `SurfaceSunken` fill, no 1px `BorderSubtle`, no `RadiusMd` — `ComputeBoxStyle` is bare `ClipChildren = true` (`:25`).
  - Text: `Tokens.Foreground` at `FontSizeMd` (`:50-52`) — spec: Body `ForegroundMuted` ("a ticker must never compete with `Foreground` content").
  - Hover: nothing — spec: decelerate to stop over 150ms, resume on leave.
  - Stop conditions: ticks + `Invalidate()` every frame forever, even when `Text` is empty (`:29` returns from paint but `:67-71` keeps invalidating) or the control is hidden/minimized (SF-15).
  - Direction/RTL: hardcoded right-to-left drift; no direction property, no RTL mirror (task item 7).
  - No edge fades, no pinned label zone, no `MarqueeSpeedSlow/Fast` tokens (literal `40f` at `:20`; spec 30/60), wrap gap literal `32f` (`:42`; spec `2 × SpacingXl` = 48), no per-frame invalidation scoped to the scroll-zone rect (spec D2D: "invalidate only the scroll zone's rect each tick").
- Fix sketch: if the catalog's removal wins, delete and be done; if feedback.md wins, this is a substantial rework — strip chrome, hover ramp, visibility gating, `ScrollRect`-scoped invalidation, direction property.

#### SF-25. Stat delta has no trend arrow — sentiment is color(+sign)-only [P2] [S] [NEW]
- Control/File: Stat — `src/Darkraise.Win32UI/Controls/Stat.cs:154-170`.
- Spec §: status.md Stat ("The trend arrow is mandatory whenever the delta is colored — color-only deltas violate §10"; "Direction and sentiment are independent properties; never infer color from arrow direction").
- Current: `var c = TrendIsPositive ? Tokens.Success.Base : Tokens.Destructive.Base;` colors the text; no arrow glyph exists; there is also no way to express direction independently of sentiment (a "costs up 12%" red up-arrow is unrepresentable).
- Required: 12px Lucide trend arrow beside the delta, `TrendDirection` (up/down) separate from sentiment; neutral variant (`ForegroundMuted`, no arrow).
- Fix sketch: add `TrendDirection` enum + arrow paint via `IconPainter.Stroke` at 12px; keep `TrendIsPositive` as sentiment.

#### SF-26. Ghost close chips hand-roll the `SubtleHoverFill` recipe with literals (Banner, NotificationCard) [P2] [S] [KNOWN(2026-07-08 audit)]
- Control/File: Banner — `src/Darkraise.Win32UI/Controls/Banner.cs:163-166`; NotificationCard — `NotificationCard.cs:266-270`. Both: `ctx.FillRoundedRect(…, 6f, new Color(fg.R, fg.G, fg.B, 26));`.
- Spec §: design-system §3.6 (`SubtleHoverFill` = `Foreground` @ 10% (α≈26) "paired with `RadiusSm`" — a named token, not a per-control literal); the audit lists 4 verbatim copies (also Drawer.cs:296, ModalDialog.cs:421).
- Current: the α26 value is right; the token does not exist, and the chip radius is a `6f` literal (RadiusMd's value) instead of `RadiusSm`.
- Required: one `SubtleHoverFill` token + `RadiusSm`; ideally one shared GhostChip paint helper for all four sites.
- Fix sketch: token in `ThemeTokens` (SF-28), then mechanical substitution.

#### SF-27. Token-model gaps block this category's spec compliance (type ramp, mono family, subtle recipe, derived state tokens) [P2] [L] [KNOWN(2026-07-08 audit; 2026-07-10 universal-token-model design)]
- Control/File: `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:143-150` — the only text tokens are `FontFamily`, `FontSizeSm/Md/Lg/Xl` (12/14/18/24 per `DensityMetrics.cs:70-73`) and `FontWeightNormal/Medium/Bold` (400/**500**/600 per `ThemeManager.cs:370-372`).
- Spec §: design-system §4 (seven-step ramp Caption 11 → Display 28; weights 400/600/700; **never 500**), §3.4 (subtle recipe members), §3.6 (`SelectionFill`, `SubtleHoverFill`, `HighlightFill`, `DisabledOpacity`, `AccentBorder`, `OnColorHoverOverlay`).
- Current consequences in this scope: Body-13 is unrepresentable (Alert/NotificationCard titles ride `FontSizeMd`=14, Highlight/Marquee body rides 14); Display-28 unrepresentable (Stat value is `FontSizeXl`=24, `Stat.cs:142`); `FontWeightMedium` exists as a live token holding the banned 500 and is consumed (SF-20); no `FontFamilyMono` (SF-6); no `ColorSet.SubtleBackground/SubtleForeground` (`SemanticVariant.cs` exposes only `Base`-derived colors), so Alert/Banner/Toast icons use `Base` where the spec's light-theme treatment wants the darkened subtle foreground.
- Required: land the ramp + derived tokens, remap `FontWeightMedium` consumers to 600, delete-or-repurpose the 500 token.
- Fix sketch: this is the 2026-07-10 universal-token-model work; per-control swaps in SF-3/5/7/10/20/26 hang off it.

#### SF-28. Toast/NotificationBanner "Default"/no-variant messages always paint an icon, and the omitted-variant default is Info [P3] [S] [NEW]
- Control/File: NotificationVisuals — `src/Darkraise.Win32UI/Controls/NotificationVisuals.cs:19-20` (`Accent → Sparkles`, `_ → (Primary, Bell)`); Toast — `Toast.cs:80, 103, 150` (message overloads default `variant = SemanticVariant.Info`); NotificationBanner — `NotificationBanner.cs:87, 108`.
- Spec §: feedback.md Toast variants ("Default uses a caller-supplied icon or none"); NotificationCard anatomy (icon is the variant's glyph; Default has none fixed).
- Current: a plain "changes saved" toast either gets a blue Info icon (the parameter default) or, with `SemanticVariant.Default`, a Primary-colored bell — decoration the spec doesn't sanction; there is no icon-less path in `NotificationCard.OnPaintContent` (`NotificationCard.cs:210-212` always draws).
- Required: `Default` = optional caller icon or none (content column shifts left when absent); message-only overloads default to `Default`.
- Fix sketch: nullable icon in `NotificationVisuals.Resolve` for Default; make `ContentLeft` dynamic.

#### SF-29. Toast card surface/shadow don't match the Toast spec (SurfaceRaised + CardElevationMedium vs SurfaceOverlay + Raise 3) [P3] [S] [NEW — needs the spec-side conflict resolved first]
- Control/File: NotificationCard — `src/Darkraise.Win32UI/Controls/NotificationCard.cs:142` (`Background = Tokens.SurfaceRaised`), `:152` (`Shadows = Tokens.CardElevationMedium`).
- Spec §: feedback.md Toast anatomy ("Fill `SurfaceOverlay`, 1px `Border`, `RadiusLg`, **Raise 3** shadow (toasts are the highest-floating transient surface)") vs feedback.md NotificationCard anatomy which documents the current `SurfaceRaised` + `CardElevationMedium`. The two sections of the same spec disagree; the card is the shared body so it can only satisfy one.
- Required: pick one in docs (Raise 3 + `SurfaceOverlay` matches the elevation table's "Dialogs, drawers, toasts" row) and align the card.
- Fix sketch: token swap in `ComputeBoxStyle` once decided.

#### SF-30. NotificationCard title: measure/draw text-API mixing + assorted literals [P3] [S] [NEW]
- Control/File: NotificationCard — `src/Darkraise.Win32UI/Controls/NotificationCard.cs:169` (measure: `Renderer.MeasureText(_title, Tokens.FontSizeMd, 600, …)` — weight-threshold API) vs `:222-227` (paint: `ctx.MeasureText(_title, Tokens.FontFamily, Tokens.FontSizeMd, 1, …)` + `ctx.DrawText(…, 1, …)` — style-flag API).
- Spec §: design-system §11 budget ("use one measurement API per control — bold measured with the style flag differs from weight-threshold measurement and clips tails"); §5 spacing tokens.
- Current: wrapped-title height measured by one API, drawn by the other — the known tail-clip/last-line-clip class; plus literals: title→message gap `3` (`:173, :237`, spec `SpacingXs` 4), close-chip radius `6f` (SF-26), icon 18px (`:24`) vs the Toast spec's 16px, icon stroke `2f` un-scaled at 18px (`:292`, §8 wants proportional).
- Required: one text API for measure+draw; token the gaps.
- Fix sketch: use `ctx.MeasureText` inside `MeasureOverride` is impossible (no ctx) — so use `Renderer.MeasureText` for BOTH (paint via `Renderer.DrawText` like the message path at `:242-255`).

#### SF-31. Skeleton: fixed Surface3, deeper pulse than spec, no phase lock, radius literal, no shape axis [P3] [M] [KNOWN(2026-07-08: radius) + NEW rest]
- Control/File: Skeleton — `src/Darkraise.Win32UI/Controls/Skeleton.cs:36` (pulse `0.75 ± 0.25` → floor 0.5), `:39` (`Surface2`→`Surface3` was the 07-02 fix; spec default is host-aware), `:41` (`CornerRadius(4)` literal — KNOWN 07-08 → `RadiusSm`), `:29` (per-instance `_progress`, no shared clock), `:52` (default height 16).
- Spec §: status.md Skeleton (fill `Surface2` on raised hosts stepping to `Surface3` on overlay hosts; pulse 1.0→**0.6**→1.0 over 2000ms with "all skeletons in a view phase-locked (same clock)"; Line 12px default; Line/Rect/Circle axis; reduced-motion freeze at 0.8).
- Current: constant `Surface3` (safe but one step hotter than spec on raised hosts); pulse dips to 0.5; skeletons created at different times pulse out of phase ("out-of-phase pulsing reads as flicker"); no shape enum (Circle achievable only via the universal `CornerRadius` override); line default 16 vs 12.
- Required/Fix sketch: derive phase from a global clock (`Environment.TickCount64 % Duration`) instead of accumulating per instance — this also removes the need for per-instance state; amplitude 0.8±0.2; host-aware fill can wait for a surface-role helper; add a lightweight `SkeletonShape` (sets default radius/size); allowed looping is fine here (explicit progress exemption, §7).

#### SF-32. Steps geometry + feature set: 28px discs, flush 2px connectors, single hardcoded horizontal layout [P3] [M] [NEW]
- Control/File: Steps — `src/Darkraise.Win32UI/Controls/Steps.cs:54` (`circleSize = 28`), `:56-58` (overhang literals 30/60), `:63` (`- 12` vertical fudge), `:76` (todo numbers drawn bold — spec 400), `:100` (done labels `ForegroundMuted` — spec `Foreground` 400), `:113` (fixed 60px measured height).
- Spec §: status.md Steps (disc 24 `CellSm` / Large 32 `Cell`; connector gap `SpacingSm` off each disc edge, min 24px; label Body 13, description Caption 11; vertical variant; error step recipe; interactive-back clickable done steps with hover/pressed/focus; 90ms advance cross-fade; reduced motion instant).
- Current: one horizontal size (28px — matches neither ladder step), no vertical/Large/descriptions/error/clickable/motion; labels at `FontSizeSm` 12 (Body-13 blocked by SF-27).
- Required/Fix sketch: after SF-2's recipe fix, size discs from `CellSm`, add connector insets, then grow the variant axes as demanded (vertical first — the catalog row promises it).

#### SF-33. Alert/Banner/Toast optional affordances missing: dismiss/action row (Alert), Solid emphasis + queue (Banner), action button + progress toast (Toast) [P3] [M] [NEW]
- Control/File: Alert — no dismiss button or action row (`Alert.cs` has neither; spec anatomy lists both, and busy-icon swap); Banner — no Solid emphasis, no severity queue (`Banner.cs`); Toast — no action slot, no progress-toast morph (`Toast.cs`).
- Spec §: feedback.md Alert anatomy/states; Banner variants ("Semantic set × two emphases"); Toast anatomy/variants ("progress toast … morphs in place").
- Current: callers can compose some of this via `Banner.Action`/rich `Content`, but the spec'd built-ins (ghost/outline `CellSm` action row, top-right dismiss, Solid banner recipe, toast outline action with the 8s dwell tie-in) don't exist.
- Fix sketch: incremental API additions after the P1 recipe corrections; Toast's action slot should ride `NotificationCard.Content` composition or a first-class `Action` property that SF-13's dwell logic can see.

#### SF-34. Avatar feature set: no status dot, no group stack, no icon fallback, no border, Lg is 48 not 40, initials not clamped [P3] [L] [NEW]
- Control/File: Avatar — `src/Darkraise.Win32UI/Controls/Avatar.cs:121-128` (`Lg => 48`; spec `CellLg` 40), `:130-137` (fonts 10/12/18 vs spec Caption 11 / Small 12 / Emphasis 14), `:87-91` (initials drawn uncapped — spec max 2 chars), whole-file (no dot, no stack, no `User`-glyph fallback, no 1px border on neutral fills, no busy circle-skeleton).
- Spec §: status.md Avatar anatomy/variants/states.
- Current: initials-only disc.
- Fix sketch: staged: (1) SF-4 recipe + Lg 40 + `Initials[..2]` clamp + neutral border; (2) status dot (6/8/10 + 2px host ring — reuse `GetInheritedBackground` like Badge); (3) `AvatarGroup` stack with right→left painting and "+N" terminator.

#### SF-35. ProgressBar missing spec surface: no size ramp, no Success/Destructive variants, no label row, no failure recipe [P3] [M] [NEW]
- Control/File: ProgressBar — `src/Darkraise.Win32UI/Controls/ProgressBar.cs:18` (`DefaultHeight = 8` — the spec's Lg; Md default should be 6), whole-file (no `Variant`, no label/value row, no invalid state).
- Spec §: status.md ProgressBar variants/states/anatomy (Sm 4 / Md 6 / Lg 8; Accent/Success/Destructive; label row with `Small` 12 left label + 600 right value; failure = Destructive fill frozen + message).
- Current: accent-only bare track.
- Fix sketch: add `SemanticVariant`-style fill selection (reuse `Variant.Colors(Tokens)` like CPB), a `Size` enum mapping 4/6/8, and an optional built-in label row (the spec makes the row part of the control so the `SpacingXs` gap is consistent).

#### SF-36. Badge overlay details: dot diameter varies by size (spec fixes 8px), overlay counts not forced to Sm, no 99+/zero-hide count semantics, no motion [P3] [M] [NEW]
- Control/File: Badge — `src/Darkraise.Win32UI/Controls/Badge.cs:376-384` (dot 8/10/12 by `Size`, default Md → 10px), `:387-398` (overlay pill uses current `Size` metrics; spec: "Overlay count badges use Sm geometry"), no count property (Text is free-form, so "99+" capping and count-0 hiding are caller burdens the spec assigns to the control), no 90ms count cross-fade / 150ms Pop.
- Spec §: status.md Badge anatomy/variants/motion/content ("an 8px dot"; "Counts cap at 99+"; "count 0 hides the badge entirely — never render 0").
- Fix sketch: fix the dot to 8px in overlay mode; force Sm metrics for overlay pills; optional `Count` int property implementing cap/hide; motion after the statics are right.

#### SF-37. Motion durations are un-tokened literals off the §7 grid across the category [P3] [S] [NEW]
- Control/File + values: Toast — `Toast.cs:21-22` open 220 / close 180 (spec 240 / ~150, the 60% law); NotificationBanner — `NotificationBanner.cs:25` 220 both ways; CircularProgressBar — `CircularProgressBar.cs:48` tween 350 (spec 240); Banner — no motion at all (`Visible = false`, SF-5); Steps/Badge/Stat — no 90/150ms cross-fades (SF-2/36; Stat value swap should cross-fade 150ms, `Stat.cs` has none); Highlight flash timeline — n/a (control missing, SF-11).
- Spec §: design-system §7 (90/150/180/240/320 + 60% exit law); §12 ("no literal … durations in control code").
- Fix sketch: duration tokens (or a `MotionDurations` static) + per-control retune; cheap once SF-28-era token plumbing exists.

#### SF-38. Indeterminate ProgressBar corner flash: `SetClipPath` still degrades to an axis-aligned bounding box [P3] [M] [KNOWN(2026-07-02, still open)]
- Control/File: Direct2DDrawingContext — `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:638-651` ("fall back to the geometry's axis-aligned bounding box"); consumer `ProgressBar.cs:73-76` clips the sweeping segment with a rounded path.
- Spec §: status.md ProgressBar D2D notes ("Fill is clipped to the track's rounded path so partial fills keep round left caps"); 2026-07-02 review low-finding (accent squares flash outside the rounded corners while the segment crosses either end).
- Current: the bbox fallback means the rounded clip is a no-op — the flash persists.
- Fix sketch: plumb the `ID2D1PathGeometry` pointer into `PushLayer` (the comment says exactly this); until then the 100%-fill ellipse trick CPB uses is not available to the linear bar, but clamping the segment rect to the track bounds minus radius would mask most of it.

#### SF-39. Reduced-motion and disabled-ancestor pause are absent category-wide [P3] [M] [NEW]
- Control/File: no control in scope consults an OS animation setting or an ancestor-disabled state: Spinner/Skeleton/Marquee/ProgressBar/CPB tick regardless; Toast/NotificationBanner always animate.
- Spec §: design-system §7 ("when the OS 'Show animations' setting is off, durations drop to 0 … except progress indicators"); status.md Spinner/Skeleton/ProgressBar disabled rows ("a disabled ancestor pauses the animation and applies 45% opacity"); feedback.md Marquee reduced-motion static mode.
- Current: no `SystemParametersInfo(SPI_GETCLIENTAREAANIMATION)` (or equivalent) query exists in the framework; no `DisabledOpacity` token (SF-27).
- Fix sketch: one framework `Motion.ReducedMotion` flag read at startup + WM_SETTINGCHANGE; controls branch on it; disabled-pause rides the (missing) inherited-disabled mechanism — framework-level work, flagging here because progress indicators are the spec's named carve-out.

#### SF-40. Doc-side inconsistencies to resolve for this category [P3] [S] [NEW]
- Files: `docs/win32ui/design/controls-catalog.md` vs `docs/win32ui/design/{feedback,status}.md`.
- Items: (1) catalog fold table line 212 removes Marquee; feedback.md ships a full sanctioned spec — pick one (SF-24 blocks on it). (2) Catalog row 87 (NotificationBanner = inbox row, matching feedback.md) contradicts catalog row 88 + fold-table line 209 (NotificationBanner = screen-scoped toast) — same doc, both directions (SF-23). (3) Catalog Spinner row says "one revolution per 900ms"; status.md says 1000ms; code is 1000ms (`Spinner.cs:39`) — fix the catalog. (4) Catalog NotificationCard row still describes the left accent stripe as anatomy without the retirement caveat feedback.md carries (SF-1). (5) Toast-vs-NotificationCard fill/shadow contradiction (SF-29).

### Demo/test gaps

- **Tests missing entirely** for: Kbd, Avatar, Skeleton, Steps, Alert, NotificationBell (no test files; only `BorderTests.cs` incidentally constructs one). Existing coverage: Badge, Banner, Highlight, Marquee, ProgressBar, CircularProgressBar, Spinner, Stat, and a thorough `NotificationTests.cs` (Toast/NotificationBanner/NotificationCard — including a test asserting the accent stripe, which SF-1 will flip).
- **Demo placement:** Steps is demoed only in `ContainerDemos.cs`; it belongs on the Status page (`StatusDemos.cs` has zero Steps usage). Everything else in scope is demoed (`StatusDemos.cs`: Badge incl. overlay/dot/hues, Kbd, Spinner, Skeleton, Stat, Avatar, NotificationBell, ProgressBar, CircularProgressBar incl. Gauge/indeterminate/labels; `FeedbackDemos.cs`: Alert, Banner, Toast incl. positions/durations/rich content, NotificationBanner, Highlight, Marquee).
- **Demo content nits:** demos can't show spec behaviors that don't exist (toast hover-pause, stack cap, Steps done-check, Alert icons), so re-verify demo pages after the P1 fixes; the FeedbackDemos "duration" section shows 4s defaults that SF-13 will change.

---

## Section G — Overlays + navigation — findings

### Coverage note

Reviewed against working-tree docs (design-system.md §2/§3/§5–§8/§10, design/overlays.md, design/navigation.md,
controls-catalog.md rows). Code read in full: `Tooltip.cs`, `HoverCard.cs`, `Popover.cs`, `PopoverPositioner.cs`,
`DropdownMenu.cs`, `MenuItemsView.cs`, `MenuRendering.cs`, `MenuItem.cs`, `MenuPopup.cs`, `ContextMenu.cs`,
`VirtualizedDropdownMenu.cs`, `Menu.cs`, `Sidebar.cs`, `SidebarItem.cs`, `SidebarSection.cs`,
`SidebarCollapseButton.cs`, `Tabs/TabControl.cs` + all three strip renderers + `TabStripLayout.cs` +
`TabKeyboardController.cs`, `ToolBar.cs`, `AppBar.cs`, `Pagination.cs`, `AppShell.cs`, `NavigationHost.cs`,
`Graphics/OverlayMotion.cs`, `Graphics/FocusRing.cs`, plus token sources (`ThemeManager.cs`, `DensityMetrics.cs`)
and `DataGrid.ContextMenu.cs`. All paths below are under `src/Darkraise.Win32UI/` unless noted.

Conformant highlights (verified, no finding): menu row highlight is the `Surface3` inset pill on both render paths
(`MenuRendering.cs:151-161` — the §3.1 overlay-hover rule holds); `Popover.Open` implements
dismiss-others-except-ancestor-chain and hover overlays never dismiss (`Popover.cs:381-403`,
`Tooltip.cs:54`); flip-then-clamp placement per category rule (`PopoverPositioner.cs:29-43`);
`Popover.FocusChild(hit)` on WM_LBUTTONDOWN so hosted inputs can type — the known fix is present
(`Popover.cs:949-953`); outside-dismiss click is swallowed by mouse capture; Sidebar's collapsed-width
icon-static invariant (`Sidebar.cs:32-36`); NavigationHost matches its spec (cache + detach on swap, dispose on
conductor eviction and host dispose, `NavigationHost.cs:72-84,122-137`); ElevatedTabStripRenderer and
SegmentedTabStripRenderer match their catalog recipes; TabControl keyboard (arrows/Home/End/Ctrl+Tab/Ctrl+W/
Ctrl+1-9, manual vs automatic activation) is largely per spec.

FIXED (previously reported, now resolved):
- KNOWN(2026-07-02 "TabControl.cs:131 invalidation") — Position/Variant/Sizing/Min/Max/FixedTabWidth/OverflowMode
  setters now call `InvalidateStripLayout()` (`Tabs/TabControl.cs:138-215,260-270`). **FIXED**
- KNOWN(2026-07-02 "Pagination.cs:62 invalidation") — Variant/SizeVariant/ShowFirstLast setters now invalidate /
  rebuild / `RequestHostLayout` (`Pagination.cs:65-102`). **FIXED**

Framework-wide context for several findings: `ThemeTokens` still has **no `SelectionFill`, `OnColorHoverOverlay`,
`SubtleHoverFill`, or 7-step type-ramp tokens** (grep: `SelectionFill` appears only in `DataGrid.cs`/
`DataGrid.Selection.cs` as a local treatment) — KNOWN(2026-07-08 token audit "missing tokens"). The per-control
wrong recipes below are still individually actionable once the tokens land.

### Findings

#### ON-1. MenuBar paints the open item solid Primary.Base instead of SelectionFill [P1] [S] [KNOWN(task prompt); confirmed]
- Control/File: Menu — `Controls/Menu.cs:58,62`
- Spec §: navigation.md MenuBar (Open item = `SelectionFill` + `Foreground` text; "Never a solid accent block");
  design-system §3.4 (open MenuBar item is a `SelectionFill` case).
- Current:
  ```csharp
  var fillColor = i == _openIndex ? Tokens.Primary.Base : Tokens.Surface3;   // :58
  var textColor = i == _openIndex ? Tokens.Primary.Foreground : Tokens.Foreground; // :62
  ```
  The open top-level item is a solid accent block with on-color text. NOT FIXED.
- Required: open item = `Primary.Base` @14% composited source-over `SurfaceHeader`, label stays `Foreground`.
- Fix sketch: once `Tokens.SelectionFill` exists, `fillColor = i == _openIndex ? Tokens.SelectionFill : …` and
  drop the on-color text branch. Interim: composite `Primary.Base.WithAlpha(36)` over the bar fill.

#### ON-2. SidebarItem active row: neutral Surface2 fill instead of SelectionFill; label turns Primary instead of Foreground-600 [P1] [S] [NEW]
- Control/File: SidebarItem — `Controls/SidebarItem.cs:154,161-162` (fill/border), `:78-80` (label/icon).
- Spec §: design-system §2 (nav rows = `SelectionFill` + 1px `Primary` border + `Foreground`-600 label + `Primary`
  icon); navigation.md Sidebar Selected row.
- Current:
  ```csharp
  var bg = IsActive || IsHovered ? Tokens.Surface2 : Color.Transparent;    // :154 — active fill is NEUTRAL
  _label.TextColor = value ? ThemeColor.Primary : ThemeColor.Default;      // :79 — label goes accent-colored
  ```
  1px `Primary` border (:161-162), `Primary` icon (:78) and weight 600 (:80) are correct; no accent rail was
  re-added (verified — border rides the box pipeline, no side bar). But the fill is `Surface2` (identical to the
  hover fill, so active and hovered rows are indistinguishable except for the border) and the label is accent
  text, which §2 reserves for the icon only.
- Required: active fill = `SelectionFill` (Primary @14% over `SurfaceSidebar`); label `Foreground` at 600; hover on
  a selected row paints the neutral `Surface1` step *beneath* the constant accent fill.
- Fix sketch: in `ComputeBoxStyle`, layer `Surface1` (hover step) then `SelectionFill` for `IsActive`; revert
  `_label.TextColor` to `ThemeColor.Default` when active.

#### ON-3. Pagination Default variant: current page is a solid Primary block; weight uses banned 500 [P1] [S] [NEW]
- Control/File: Pagination — `Controls/Pagination.cs:244-250,289-296`
- Spec §: navigation.md Pagination (Default current page = `Primary` 14% `SelectionFill` + label `Foreground`
  weight 600, "not a solid accent block"; Filled variant alone is solid); design-system §4 ("Never use 500").
- Current:
  ```csharp
  if (isCurrentPage) { … else ctx.FillRoundedRect(x, y, size, size, radius, Tokens.Primary.Base); }  // :249
  textColor = isOutlined ? Tokens.Primary.Base : Tokens.Primary.Foreground;                          // :291
  var weight = isCurrentPage ? Tokens.FontWeightMedium : Tokens.FontWeightNormal;                    // :295 (=500, ThemeManager.cs:371)
  ```
  Default and Filled share the solid-Primary branch. Filled is thereby correct; Default is not. Weight 500
  violates the §4 weight rule (400/600/700 only) and the 600 requirement.
- Required: Default = `SelectionFill` + `Foreground` 600; Outlined = 1px `Primary` border + `Primary` 600 text
  (code is close — extra `Surface2` fill at :247 should be transparent); Filled stays solid.
- Fix sketch: branch on variant for the current-page fill; use `Tokens.FontWeightBold` (600).

#### ON-4. TabPosition.Left active marker is a 2px accent side-rail — the §2-banned idiom [P1] [M] [NEW]
- Control/File: UnderlineTabStripRenderer — `Controls/Tabs/Rendering/UnderlineTabStripRenderer.cs:142`
- Spec §: design-system §2 ("no accent bars or rails"; left-docked tab rows use the nav-row recipe);
  controls-catalog TabControl row ("for a left-placed strip a 1px Primary border plus SelectionFill").
- Current:
  ```csharp
  if (isActive)
      ctx.FillRectangle(b.X + b.Width - 2, b.Y, 2, b.Height, accent);  // vertical accent bar on the row edge
  ```
- Required: `Left`-position rows carry `SelectionFill` + 1px `Primary` border + `Foreground`-600 label (the
  Sidebar row recipe), not an edge bar.
- Fix sketch: in `PaintLeft`, replace the edge fill with a rounded row fill (`SelectionFill`) + 1px `Primary`
  border; keep the underline only in `PaintTop`.

#### ON-5. Esc does not dismiss overlays: MenuPopup has no key handling and Popover's Esc branch is dead code [P1] [M] [NEW]
- Control/File: MenuPopup — `Controls/MenuPopup.cs:194-241` (no `WM_KEYDOWN` case); Popover —
  `Controls/Popover.cs:1016-1021`.
- Spec §: design-system §10 ("Esc dismisses the nearest overlay"); overlays.md category rule ("dismissed by Esc,
  which always returns focus to the trigger").
- Current: both popup windows are `WS_EX_NOACTIVATE` and never take keyboard focus (`Popover.cs:183-184`,
  `MenuPopup.cs:54-55`); `SetCapture` routes mouse only. `Popover.HandleMessage`'s `case WM_KEYDOWN: if
  ((int)wParam == 0x1B) Close();` can never fire because the HWND never receives keyboard input. No forwarding
  exists in `Window.cs`/`InputRouter.cs` (grep: zero `VK_ESCAPE`/popover hooks). Esc only works where a host
  control implements it itself (e.g. `ComboBox.cs:187-190`). Generic DropdownMenu, Popover, Tooltip, ContextMenu,
  and MenuBar dropdowns cannot be dismissed from the keyboard at all.
- Required: Esc closes the nearest (topmost) open overlay only; a second Esc closes the next; closing returns focus
  to the trigger.
- Fix sketch: route `WM_KEYDOWN` from the focused owner window: `Window`/`InputRouter` checks
  `Popover._openPopovers` (topmost first) and `MenuPopup` chains before normal key dispatch; close top-of-stack on
  VK_ESCAPE and swallow.

#### ON-6. HoverCard closes the instant the pointer leaves the trigger — no 300ms grace, card content unreachable [P1] [M] [NEW]
- Control/File: HoverCard — `Controls/HoverCard.cs:11` inherits Tooltip; Tooltip — `Controls/Tooltip.cs:106`
  (`OnTargetExited() => CancelHover()` → immediate `IsOpen = false`).
- Spec §: overlays.md HoverCard States ("leaving the trigger starts a 300ms close grace; entering the card within
  it cancels the close, so the `SpacingSm` gap is crossable"); Do/Don't ("**Don't** close the instant the pointer
  leaves the trigger").
- Current: leave → `CancelHover()` closes at once. The pointer can never travel into the card, so the
  "preview with actions" variant (footer buttons) is unusable, and any interactive child is dead.
- Required: 300ms close-grace timer on trigger-leave; pointer entering the card cancels it; leaving both closes.
- Fix sketch: on trigger exit start a grace tick (reuse the `HoverTickShim`); track pointer-over-popup (the popup
  HWND already receives `WM_MOUSEMOVE` when hovered since `CapturesMouseOnOpen=false` windows still get their own
  messages) to cancel; close when neither is hovered for 300ms.

#### ON-7. Menus are keyboard-inoperable: no arrows/Home/End/type-ahead/Enter anywhere in the menu family [P1] [L] [NEW]
- Control/File: MenuItemsView — `Controls/MenuItemsView.cs` (mouse-only; `_highlighted` set solely in
  `OnMouseMove:133-139`); MenuPopup — `Controls/MenuPopup.cs` (no key cases); Menu —
  `Controls/Menu.cs` (Focusable=true at :12 but no `OnKeyDown` override; no Alt/F10 entry, no Left/Right,
  no Down-to-open); ContextMenu — `Controls/ContextMenu.cs` (no Shift+F10/Menu-key invocation path; no
  keyboard-anchored `Show`).
- Spec §: overlays.md DropdownMenu/ContextMenu Keyboard (full key map: open on Enter/Space/Down, Up/Down wrap,
  Home/End, type-ahead, Right/Left submenus, Enter activates, Tab closes); navigation.md MenuBar Keyboard
  (Alt/F10 entry, Left/Right across items, Esc staged exit); design-system §10 (full keyboard operability).
- Current: none of it exists on any of the four surfaces. (TabControl and Pagination do have keyboard support;
  Sidebar/ToolBar composite navigation is a separate, lesser gap — see ON-17/ON-21.)
- Required: per the spec key maps.
- Fix sketch: give `MenuItemsView`/`MenuPopup` a shared keyboard-highlight controller (index + wrap + type-ahead
  buffer) driven by forwarded keys from the owner window (same routing work as ON-5); `Menu` implements Alt/F10
  focus mode with Left/Right + Down.

#### ON-8. Pop pattern wrong on every axis: 150/120ms at scale 0.95 about the CENTER; MenuPopup has no entrance at all [P2] [M] [NEW]
- Control/File: Popover — `Controls/Popover.cs:54-61` (`EnterScale => 0.95f`, `OpenDurationMs => 150f`,
  `CloseDurationMs => 120f`), `:631-652` (`EnterMotionParams` pivot is always `w/2,h/2`; slide only when
  `EnterSlideDistance > 0`); HoverCard — `Controls/HoverCard.cs:28-32` (slide 10px, 200ms open / 150ms close);
  MenuPopup — `Controls/MenuPopup.cs:59-119` (`Show` presents instantly; no animation timer at all).
- Spec §: design-system §7 (Pop = fade + scale **0.98→1 from the anchor edge**, **180ms** open, exit ~60% ≈
  **110ms**); overlays.md per-control Motion (Tooltip exit on pointer-leave = 110ms **fade, no scale**; exit on
  click/Esc = instant; HoverCard = Pop + **8px** slide at 180/110; ContextMenu/MenuBar dropdown = Pop 180/110,
  MenuBar hop-between-items instant — the hop is the only instant case).
- Current: all Popover-family overlays run 150/120 center-zoom at 0.95; Tooltip exits with zoom and never
  instantly on click (`CancelHover → Close()` plays the 120ms leave, `Tooltip.cs:110-121`); HoverCard runs
  200/150 with a 10px slide; MenuPopup (ContextMenu + MenuBar dropdowns + TabControl overflow menu) pops with no
  motion — so DropdownMenu and ContextMenu, which must be "visually indistinguishable", differ in motion.
- Required: 180ms/110ms, scale 0.98, scale origin at the anchor edge, per-control exit exceptions above.
- Fix sketch: change the three virtuals' defaults; compute the pivot from `_resolvedPlacement` (anchor-side edge
  midpoint) instead of center in `EnterMotionParams`; give MenuPopup the same WM_TIMER-driven progress Popover
  has (or host its rows in a Popover); make Tooltip override `CloseDurationMs`/`EnterScale` for its exits.

#### ON-9. Arrow is specified but unimplemented — positioner constants are dead code [P2] [L] [NEW]
- Control/File: PopoverPositioner — `Controls/PopoverPositioner.cs:9-11` (ArrowWidth 16 / ArrowHeight 8 /
  MinArrowPadding 8, and `CalculateArrowOffset`), every caller passes `showArrow: false`
  (`Popover.cs:414-421,1180-1187`, `MenuPopup.cs:83`).
- Spec §: overlays.md category recipe (12×6 arrow, `SurfaceOverlay` fill, 1px `Border` on exposed edges, never
  closer than `RadiusLg` to a corner); Popover ("arrow on by default for center placements, auto-suppressed for
  Start/End"); Tooltip ("on by default when anchored to the trigger edge" — i.e. Sidebar rail tips).
- Current: no overlay can render an arrow; edge-anchored tooltips and center-placed popovers silently miss their
  spec default. Constants also disagree with spec (16×8 vs 12×6).
- Required: per spec; menus never use it (code already correct there).
- Fix sketch: render arrow+frame as one path in the popup paint (the D2D note in the spec); size the popup window
  to include the arrow; wire `showArrow` from a `Popover.ShowArrow` default derived from placement.

#### ON-10. Trigger shows no state while its overlay is open [P2] [M] [NEW]
- Control/File: Popover — `Controls/Popover.cs:361-492` (`Open()` never touches `_target` visual state);
  DropdownMenu inherits.
- Spec §: overlays.md Popover/DropdownMenu States ("Trigger while open: renders its *pressed* recipe for the whole
  open duration"); design-system §3.4 ("a trigger while its own popover/dropdown is open uses neutral `Surface3`,
  not `SelectionFill`").
- Current: nothing holds the trigger's pressed/open look; a button whose menu is open reads idle ("the panel seems
  unowned"). Only `Menu` (bar) implements an open-item state — incorrectly (ON-1).
- Required: hold the trigger's pressed recipe (neutral `Surface3` step / `Primary.Pressed` for solid buttons) from
  open to close.
- Fix sketch: `Open()` sets `_target.IsPressed = true` (or a new `IsHeldOpen` flag Button/Toggle honor in
  `ComputeBoxStyle`) and `LogicalClose()` clears it.

#### ON-11. No focus contract on open/close: focus never moves into a popover, Tab doesn't cycle, close doesn't restore [P2] [M] [NEW]
- Control/File: Popover — `Controls/Popover.cs:517-549` (`LogicalClose` → `FocusChild(null)` only; no
  first-focusable on open, no Tab handling in `HandleMessage`).
- Spec §: overlays.md Popover Keyboard ("On open, focus moves to the first focusable control…; Tab cycles within
  the popover (soft wrap)"); design-system §10 ("closing an overlay returns focus to its trigger").
- Current: focus moves inside a popup only via mouse clicks (`FocusChild(hit)` on WM_LBUTTONDOWN — correct and
  present); there is no keyboard path in, no cycle, and no explicit restore to the trigger on close (harmless
  today only because the popup never takes activation; once a hosted TextBox grabs the native EDIT focus, close
  leaves focus wherever the OS drops it).
- Required: per spec.
- Fix sketch: on open, walk `Content` for the first `Focusable` and `FocusChild` it; handle forwarded Tab
  (ON-5 routing) with wrap; on close, `OwnerWindow.SetFocus(_target)`.

#### ON-12. DropdownMenu and ContextMenu render paths have diverged: padding, radius, shadow, scroll cap, submenus [P2] [M] [NEW]
- Control/File: MenuItemsView vs MenuPopup.
  - Vertical breathing: `MenuItemsView.cs:23` `VerticalPad = 4` (spec `SpacingXs` ✓) vs `MenuPopup.cs:259`
    `startY: 1` — ContextMenu/MenuBar rows kiss the panel's rounded corner (spec: `SpacingXs` top/bottom).
  - Radius: MenuPopup paints its own chrome at `RadiusMd` (`MenuPopup.cs:189`) under a DWM-rounded window
    (`:87-88`); DropdownMenu's Popover window relies on DWM rounding alone. Spec says `RadiusLg` for both, and
    neither honors the Radius theme axis (DWM rounding is fixed).
  - Shadow: MenuPopup uses `CS_DROPSHADOW` (`MenuPopup.cs:57`) — the classic flat menu shadow — while Popover
    windows get the DWM rounded-corner shadow. Two different shadows inside one "pixel-identical" family
    (Raise 2 is approximated by neither; DWM-shadow-for-overlays is the accepted mechanism per prior decision,
    but it should at least be ONE mechanism).
  - Scroll cap: MenuItemsView caps at `MaxVisibleItems` 10 and scrolls (`MenuItemsView.cs:35,51`); MenuPopup
    sizes to ALL items (`MenuPopup.cs:174` `2 + MenuRendering.ItemsHeight(_items)`) — a long ContextMenu grows
    past the work area with no scrolling (spec: 10-row cap for both).
  - Submenus: MenuPopup opens children (`MenuPopup.cs:354-355,370-393`); MenuItemsView renders the chevron but
    ignores `HasChildren` rows entirely (`MenuItemsView.cs:198` requires `!item.HasChildren` to act; no
    open-submenu path) — **a DropdownMenu item with Children is a dead row**.
- Spec §: overlays.md ContextMenu ("Identical to DropdownMenu's panel and rows"; D2D note "one renderer, one
  look"); DropdownMenu Anatomy/Variants (panel padding, `RadiusLg`, 10-row cap, submenu item).
- Required: one panel recipe, one cap, submenus on both.
- Fix sketch: give MenuPopup `VerticalPad` + the MenuItemsView cap/scroll (or rebase both popups on one panel
  host); implement submenu-open in MenuItemsView (nested Popover with `RightStart`).

#### ON-13. Submenu behavior: no 150ms hover delay, no safe-triangle, no SpacingXs overlap [P2] [M] [NEW]
- Control/File: MenuPopup — `Controls/MenuPopup.cs:339-356` (`UpdateHighlight` opens/closes sub-popups
  immediately on hover change), `:379-392` (anchor `Right..Right`, offset 0 → no overlap).
- Spec §: overlays.md DropdownMenu Keyboard/pointer ("hovering a submenu item opens its submenu after 150ms; a
  diagonal pointer path toward an open submenu must not flicker highlights across intervening rows
  (safe-triangle)"); Anatomy ("opens `RightStart` with a `SpacingXs` horizontal overlap").
- Current: instant open/close per row crossed — the classic diagonal-flicker defect; submenu sits flush, not
  overlapped.
- Fix sketch: arm a 150ms open timer per highlight; keep the parent highlight while the pointer is inside the
  triangle (last point → submenu top/bottom corners); anchor with `Left = popupRect.Right - SpacingXs`.

#### ON-14. VirtualizedDropdownMenu implements none of its spec — it is an empty subclass [P2] [L] [NEW]
- Control/File: `Controls/VirtualizedDropdownMenu.cs:10` — `public class VirtualizedDropdownMenu : DropdownMenu { }`
- Spec §: overlays.md VirtualizedDropdownMenu (pinned `SurfaceSunken` search well + hairline, filter-as-typed,
  match count, highlight reset per keystroke, two-stage Esc, empty state "No matches for '…'", async busy row,
  focus lands in the well).
- Current: virtualization itself is intact and shared — `MenuItemsView` caps at 10 rows and paints only rows
  intersecting the clip window (`MenuItemsView.cs:56-90`, `MenuRendering.cs:128-137`), so the class does render
  identically to DropdownMenu (trivially — same code). Everything else in the spec is absent. Note the docs also
  disagree with themselves: controls-catalog's duplicates section (:207) calls the type a fold-candidate
  ("adds literally nothing") while overlays.md specs a full search-well control — resolve the doc tension before
  building.
- Fix sketch: either build the search well per overlays.md, or fold the type per the catalog and strike the
  overlays.md section; today's state satisfies neither document.

#### ON-15. Tooltip conformance: padding, max-width/wrap, warm state, keyboard-focus open, hit-test transparency [P2] [M] [NEW]
- Control/File: Tooltip — `Controls/Tooltip.cs:26` (`ContentPadding = 6`), `:59-69` (`AttachTrigger` hooks
  MouseEntered/Exited/Click only), Popover text path — `Popover.cs:196-215,678-691`.
- Spec §: overlays.md Tooltip (padding `SpacingSm` h / `SpacingXs` v; max width 320 with wrap; warm state — moving
  to an adjacent tooltipped sibling within 300ms opens with no dwell; opens on keyboard focus-visible; "must be
  hit-test transparent so it never steals the pointer"; `RadiusMd`).
- Current: uniform 6px padding literal (text path additionally pads `SpacingMd` at `Popover.cs:200`); measurement
  is single-line unbounded with no 320 cap (`Popover.cs:683-688`); no warm state (500ms dwell always); no
  focus-visible open; the popup window is not `WS_EX_TRANSPARENT` and handles mouse messages
  (`Popover.cs:811-1026`), so a tip that opens under the pointer intercepts input; window rounding is the DWM
  default, not `RadiusMd`. Dwell 500ms ✓, one-tip-at-a-time ✓ (popovers close each other), disabled-trigger tips
  N/A (Click/hover events don't fire on disabled controls — worth a follow-up in the Button review).
- Fix sketch: asymmetric token padding; cap measure width at 320 and use the wrapping DrawText path; add
  last-close timestamp for warm state; hook trigger GotFocus(visible); add `WS_EX_TRANSPARENT` to Tooltip's
  `GetWindowExStyle`.

#### ON-16. ToolBar: 2px item gap violates the 4px minimum target separation; no overflow; icon-only buttons have no tooltip path [P2] [M] [NEW]
- Control/File: ToolBar — `Controls/ToolBar.cs:16` (`Spacing = 2`), `:71-83` (`AddIconButton` has no tooltip
  parameter, nothing warns), whole file (no overflow button/menu; no composite keyboard).
- Spec §: navigation.md ToolBar Anatomy ("item gap is `SpacingXs` (4) — the mandated minimum separation");
  design-system §5 ("≥4px between adjacent targets") and §8 ("Icon-only buttons require a tooltip"); ToolBar
  Anatomy (overflow button "always the last item when overflow is possible"; Do/Don't "Don't let the strip clip
  items silently"); Keyboard (one composite tab stop, arrows move, Home/End, wrap).
- Current: 2px gaps between 24px-min targets; items that don't fit are silently clipped (ToolBarLayout has no
  overflow concept); `AddIconButton(IconKind, Action?)` encourages exactly the pattern §8 bans — the framework
  neither enforces nor even offers a tooltip here (a `Tooltip` must be hand-built); keyboard focus goes per-child,
  not composite. Also: items are `Button`/`Toggle` at default `Cell` (32) height in a 40px strip vs spec `CellSm`
  (24) items; hairline `BorderSubtle` invisible in dark — KNOWN(2026-07-02 ToolBar.cs:147), still present at
  `:147-149`.
- Fix sketch: `Spacing = Tokens.SpacingXs`; add `tooltip` parameter to `AddButton`/`AddIconButton`/`AddToggle`
  (auto-wire a `Tooltip` with `AnchorToCursor=false`); add an overflow controller (reuse TabControl's
  chevron+MenuPopup pattern); size helper-created buttons `CellSm`.

#### ON-17. TabControl strip metrics and motion: 32px strip, no inter-tab gap, full-width underline, instant marker, no close animation, 150ms content fade [P2] [M] [NEW; strip-height token part KNOWN(2026-07-08)]
- Control/File: `Controls/Tabs/TabControl.cs:18` (`TopStripHeight = 32` — KNOWN token-audit item, spec now also
  says the Top strip is 40 = `Cell` + `SpacingXs`×2), `:19` (`LeftStripWidth = 160` fixed, spec "clamped to the
  longest tab"), `TabStripLayout.cs:149-181+` (all layout modes place tabs edge-to-edge — no `SpacingXs` (4) gap),
  `UnderlineTabStripRenderer.cs:77` (underline spans full tab width, spec inset `SpacingXs` each side),
  no marker cross-fade anywhere (selection swap just repaints — spec 90ms micro-fade; nothing slides ✓),
  no close width-collapse animation (`OnItemRemoved` `Tabs/TabControl.cs:361-405` relayouts instantly — spec
  150ms collapse), `:278` (`ContentAnimationDuration` 150ms vs spec 90ms crossfade) and `:277,547`
  (`TabContentAnimation.Slide` option + slide direction — spec: "no sliding pages in 1.0").
- Spec §: navigation.md TabControl Anatomy/Motion; design-system §2/§7.
- Fix sketch: strip = `Tokens.Cell + 2*SpacingXs`; add gap to TabStripLayout; inset the underline; add a 90ms
  opacity tween on the active marker; 150ms width-collapse on close; default content fade 90ms and drop/deprecate
  Slide.

#### ON-18. Underline variant colors the active label/icon Primary instead of Foreground-600; hover one step too high [P2] [S] [NEW]
- Control/File: `Controls/Tabs/Rendering/UnderlineTabStripRenderer.cs:55,120`
  (`isActive ? rc.Tokens.Primary.Base : …` for text and icon), `:47,110` (hover `Surface2`; spec `Surface1` on the
  page surface).
- Spec §: design-system §2 (top tabs: 2px underline "with a `Foreground`-600 label — no fill");
  navigation.md TabControl States (hover on Underline = `Surface1`).
- Current: active tab reads as accent text + accent underline (double accent); Elevated/Segmented are correct per
  their catalog rows (Segmented's `Primary` 600 label is specified for that variant).
- Fix sketch: active text/icon = `Foreground`/600 in the Underline renderer only; hover fill `Surface1`.

#### ON-19. Sidebar chrome details: ALL-CAPS section labels (banned), Surface2 hover (spec Surface1), no pressed state, 16px icons (spec 20), Border hairlines (spec BorderSubtle) [P2] [M] [NEW; weight literal KNOWN(2026-07-08)]
- Control/File: SidebarSection — `Controls/SidebarSection.cs:29,57` (`label!.ToUpperInvariant()` — §4: "ALL-CAPS is
  banned except `Kbd`"; also `FontSize.Sm`/`ThemeColor.Muted` vs spec Caption-11/`ForegroundSubtle`; `FontWeight =
  600` literal is the KNOWN token-audit item at :31); SidebarItem — `SidebarItem.cs:154` (hover = `Surface2`, spec
  `Surface1`; no pressed step at all), `:37` (`IconSize = 16`, spec 20px in rails); Sidebar — `Sidebar.cs:403,410`
  (right-edge and footer dividers use `Tokens.Border`, spec `BorderSubtle`); collapse transition
  `Sidebar.cs:217` (250ms vs spec 240ms; label fade runs across the whole tween vs spec first/last 90ms — minor);
  collapsed mode keeps a blank label row instead of the spec's centered `BorderSubtle` divider
  (`SidebarSection.cs:108-110`); collapsed rail tooltips open at 0ms (`SidebarItem.cs:133-137`) vs spec 300ms
  delay; SidebarCollapseButton is 32×32 with chevrons glyphs (`SidebarCollapseButton.cs:22-26`) vs spec `CellSm`
  (24) + panel-left-close/open glyphs (size part KNOWN(2026-07-08)). No badge support (spec: count/dot badges) and
  no per-item disabled/busy states.
- Spec §: design-system §4; navigation.md Sidebar Anatomy/States/Motion.
- Fix sketch: stop upper-casing (render text as given); hover `Surface1` / pressed `Surface2`; 20px icons (the
  collapsed-width invariant comment `Sidebar.cs:32-36` must be re-derived); `BorderSubtle` hairlines; badge slot.

#### ON-20. AppBar title renders at body size, effectively weight 400 [P2] [S] [NEW]
- Control/File: AppBar — `Controls/AppBar.cs:129,133-145`
- Spec §: navigation.md AppBar Anatomy (title = Title 16px/600; subtitle Caption 11 `ForegroundMuted`).
- Current:
  ```csharp
  int titleStyle = Tokens.FontWeightMedium >= 600 ? 1 : 0;  // FontWeightMedium = 500 (ThemeManager.cs:371) → 0
  ctx.DrawText(_title, Tokens.FontFamily, Tokens.FontSizeMd, titleStyle, …)  // FontSizeMd = 14
  ```
  Title paints 14px regular; subtitle at `FontSizeSm` 12 (spec 11). Horizontal inset/gap are `SpacingMd`
  (`:199-200`) vs spec `SpacingLg` padding. No 56px with-subtitle height (stays 48, lines squeezed to 18+16); no
  progress-sweep facility (optional). Slot layout/centering logic itself conforms.
- Fix sketch: draw the title bold at the Title step once the 7-step ramp tokens exist (interim `FontSizeLg`
  clamp); `SpacingLg` insets.

#### ON-21. Destructive/disabled menu-row recipes diverge from spec [P3] [S] [NEW]
- Control/File: MenuRendering — `Controls/MenuRendering.cs:32-37` (highlight = `Color.Lerp(Surface3, accent,
  0.14f)` — the accent is composited over the *hover step*, spec says `Destructive` @14% over the host surface
  **instead of** `Surface3`), `:29` (disabled rows = `ForegroundSubtle` recolor, spec = 45% opacity on
  label/icon/shortcut via `DisabledOpacity`), `:204-213` (submenu chevron in the row foreground color at 14px,
  spec `ForegroundMuted` 16px).
- Spec §: overlays.md DropdownMenu Variants (destructive) + States (disabled); design-system §3.6.
- Fix sketch: destructive hover = accent@14% over `SurfaceOverlay`; disabled via opacity, not token swap.

#### ON-22. Menu-family metrics: min width 160 vs 180, no 320 max/ellipsis, always-reserved icon slot, hardcoded consts [P3] [S] [NEW]
- Control/File: MenuRendering — `Controls/MenuRendering.cs:16-21` (`IconAreaWidth 28`, `ShortcutPadding 24`,
  `ItemPaddingH 8`, `SeparatorHeight 9`, `MinItemWidth 160`, all literals), `ContentWidth` has no 320px cap and no
  ellipsis truncation (`:52-79`); the 16px leading slot is reserved even when no sibling has an icon (spec reserves
  it only then); popup min width ignores "or the trigger width, whichever is greater". DropdownMenu default
  placement is `Bottom` (inherited, `Popover.cs:128`) vs spec `BottomStart`, and gap is `Offset = 8` vs spec menus
  `SpacingXs` (4). Separator geometry (BorderSubtle, 8px inset, 9px row) conforms.
- Spec §: overlays.md DropdownMenu Anatomy; design-system §12 (token discipline / DRUI020 scope).
- Fix sketch: swap consts to `Tokens.Spacing*`; `MinItemWidth = 180` + trigger-width floor + 320 cap with
  DirectWrite trimming; `DropdownMenu` ctor sets `Placement = BottomStart; Offset = Tokens.SpacingXs`.

#### ON-23. MenuBar bar-level details: hover Surface3 (spec Surface2), no disabled handling, no leading inset, no overflow "…" [P3] [S] [NEW]
- Control/File: Menu — `Controls/Menu.cs:58` (hover fill `Surface3`; spec Hover `Surface2` / Pressed `Surface3`,
  no pressed tracking exists), `:45` (items start at x=0; spec `SpacingSm` inset from the window edge),
  `:111-125,127-144` (`OnMouseDown`/`OpenDropdown` never check `MenuItem.IsEnabled`, and the bar paint has no
  disabled dim — a disabled top-level item is fully interactive), no overflow collapse into a trailing "…" item
  (spec: never wrap, collapse instead). Hover-follow while open is correctly implemented (`:96-97`).
- Spec §: navigation.md MenuBar Anatomy/States/Variants.
- Fix sketch: two-step hover/press fills; leading `SpacingSm`; gate on `IsEnabled` + 45% paint; measure-and-fold
  trailing items into an auto "…" item.

#### ON-24. Menu naming: class `Menu` vs catalog "MenuBar" — docs alias it; no rename prescribed [P3] [S] [NEW]
- Control/File: `Controls/Menu.cs:8`; builder `Builder/View.cs` exposes `View.Menu(params MenuItem[])`.
- Spec §: controls-catalog row "**MenuBar** (class `Menu`)"; navigation.md "implemented by the `Menu` class".
- Current: both docs deliberately catalogue the concept as MenuBar while naming the class `Menu` — no rename is
  prescribed. Action: none required. Optional hygiene: add a `MenuBar` alias (or `View.MenuBar(...)` builder) and
  steer new code toward it, since `Menu` also collides conceptually with DropdownMenu/ContextMenu/MenuItem.

#### ON-25. ContextMenu spec/code placement naming mismatch; no selection re-targeting or selected-hold on hosts [P3] [S] [NEW]
- Control/File: ContextMenu — `Controls/ContextMenu.cs:21-22` → `MenuPopup.Show(x, y)` uses `BottomStart` of the
  cursor point (`MenuPopup.cs:59-70`), which grows down-right — matching the spec's *described* Windows
  convention, but the spec *names* the placement `BottomEnd` (overlays.md ContextMenu Anatomy), which per the enum
  (`PopoverPositioner.cs:72`) would grow down-LEFT. The spec text is internally inconsistent; code behavior is the
  correct convention. Also: DataGrid host (`Controls/DataGrid.ContextMenu.cs:41-50`) shows the menu without
  re-targeting selection to the clicked row and without holding the row's selected recipe while open
  (spec Mixed-target rule + States).
- Fix sketch: doc fix ("`BottomStart`"); DataGrid/TreeView select-then-show; keep row `SelectionFill` while the
  menu is open.

#### ON-26. Focus-visible ring recipe is not the §6 recipe [P3] [M] [NEW]
- Control/File: FocusRing — `Graphics/FocusRing.cs:11` (`Default` = 3px `Primary` @ alpha 128 (50%), offset 2);
  tab renderers draw a 2px rect *inside* the tab (`UnderlineTabStripRenderer.cs:82`); Pagination uses
  `FocusRing.Default` around the whole control (`Pagination.cs:204`) rather than the focused cell.
- Spec §: design-system §6 (focus-visible = 1px `BorderFocus` outline + 3px halo at **25%** alpha **outside** the
  control; §3.6 `FocusHaloAlpha` 0.25 / `FocusHaloWidth` 3 as named constants).
- Current: 50% alpha, no 1px outline component, drawn inside bounds on tabs; per-cell focus missing in Pagination
  (arrows move the page, not the focused cell — spec wants focus to move across cells with Enter/Space
  activating).
- Fix sketch: centralize the §6 recipe in `FocusRing` (outline + halo, 0.25), pad popup/strip paints so the
  outside halo isn't clipped.

#### ON-27. Pagination polish set [P3] [S] [NEW]
- Control/File: `Controls/Pagination.cs`
  - `:213` `RadiusSm` cells — spec `RadiusMd`.
  - `:293` rest page-label `Foreground` — spec `ForegroundMuted`, lifting to `Foreground` on hover.
  - `:251-265` hover drops the prev/next `Border` outline entirely — spec `BorderHover` + fill step; disabled ends
    lose the border too (spec `BorderSubtle` at 45%).
  - `:296` numerals drawn with the UI face, no tabular figures (spec: tabular numerals so widths don't wobble);
    fixed square cells mitigate but 4+ digit pages will clip.
  - `RebuildCells` renders prev/next + "1" at `TotalPages == 1` — spec: hide the control entirely at ≤1 page.
  - No tooltips on the icon-only prev/next/first/last cells ("Previous page" etc. — §8).
  - Filled-variant hover `Surface3` on a `Surface1` track (`:256`) is two steps, spec one (minor).
- Fix sketch: mechanical, one pass over `OnPaintContent` + a `Visible`/measure guard for ≤1 page.

#### ON-28. Popover container details: content padding SpacingMd (spec Lg), no MaxHeight scrolling, clamp without SpacingSm margin, no trigger-width variant [P3] [S] [NEW]
- Control/File: Popover — `Controls/Popover.cs:656` (`GetContentPadding` default `SpacingMd`; spec Popover content
  padding `SpacingLg`), `:658-676` (content taller than `MaxHeight` is squeezed by the clamped arrange, not
  scrolled — spec: content scrolls inside, frame never does), `PopoverPositioner.cs:117-128` (clamps flush to the
  work-area edge; spec `SpacingSm` margin), no trigger-width sizing variant (spec Popover "Trigger-width" and
  DropdownMenu min = trigger width).
- Spec §: overlays.md category rule + Popover Anatomy/Variants.
- Fix sketch: default pad `SpacingLg` (menus already override to 0); wrap over-tall content in the framework
  ScrollViewer at measure time; clamp with an 8px inset; add `MatchTriggerWidth` flag.

#### ON-29. Popover known defects still present: stale hover on reopen; reopen-during-leave skips scroll resubscribe [P3] [S] [KNOWN(2026-07-02)]
- Control/File: Popover — `Controls/Popover.cs:517-549` (`LogicalClose` clears `_pressedChild` and `_focusedChild`
  but never `_hoveredChild` — retained content reopens with the old `Surface3` highlight); `:368-379` (reopening
  while `_leaving` reuses the window but does not call `SubscribeToAncestorScroll()` (unsubscribed in
  `LogicalClose:534`) nor reposition — the reopened popup no longer tracks or dismisses on ancestor scroll).
- Spec §: §6 state hygiene / 2026-07-02 review items (Popover.cs:504 and :363).
- Fix sketch: clear `_hoveredChild` in `LogicalClose`; in the reopen-fast-path call `SubscribeToAncestorScroll()` +
  `RepositionPopup()`.

#### ON-30. MenuPopup DWM border never re-pushed on theme change; Menu re-measures text with a throwaway COM measurer per mouse-move [P3] [S] [KNOWN(2026-07-02)]
- Control/File: MenuPopup — `Controls/MenuPopup.cs:87-90` (border color set once in `Show`; no `OnThemeChanged`;
  `Menu.OnThemeChanged` (`Menu.cs:273-278`) invalidates the open popup's interior but the DWM outline stays the old
  theme's); Menu — `Menu.cs:234` (`GetItemWidth` constructs `new DWriteTextMeasurer()` per call — per item per
  WM_MOUSEMOVE — leaking IDWriteTextFormat COM objects; was Menu.cs:223 in the 2026-07-02 review).
- Fix sketch: re-push `DWMWA_BORDER_COLOR` from a MenuPopup theme hook; use the shared cached measurer instance.

#### ON-31. On-color hover washes are hand-rolled `Foreground.WithAlpha(48)` in all three tab renderers [P3] [S] [KNOWN(2026-07-08 token audit — OnColorHoverOverlay)]
- Control/File: `UnderlineTabStripRenderer.cs:69,134`, `ElevatedTabStripRenderer.cs:196`,
  `SegmentedTabStripRenderer.cs:72` — close-button hover chip = `rc.Tokens.Foreground.WithAlpha(48)`.
- Spec §: design-system §3.6 (`OnColorHoverOverlay` = `Foreground` @19%, a named token; no control hand-rolls the
  factor).
- Fix sketch: add the token in `ThemeManager.RebuildTokens`, swap the three sites (plus the WindowDialog caption
  sites owned by another category).

#### ON-32. Segmented Fill sizing wraps tabs to multiple rows — spec bans a second row [P3] [S] [NEW]
- Control/File: TabStripLayout — `Controls/Tabs/Rendering/TabStripLayout.cs:317-361` (`LayoutSegmentedMultiRow`
  wraps into `rowCount` rows when segments don't fit).
- Spec §: navigation.md TabControl Do/Don't ("**Don't** wrap tabs to a second row" — overflow instead).
- Fix sketch: route Segmented overflow through the same scroll/menu overflow controller as the other variants.

#### ON-33. Keyboard gaps outside menus: Sidebar and ToolBar are not composite stops; TabControl misses Delete-close and the 150ms activation settle [P3] [M] [NEW]
- Control/File: Sidebar — items are individually `Focusable` (`SidebarItem.cs:26`); no Up/Down/Home/End/Enter
  handling or Ctrl+B binding anywhere in `Sidebar.cs`. ToolBar — plain container, no arrow traversal
  (`ToolBar.cs`). TabControl — `TabKeyboardController.cs:85-92` closes on Ctrl+W only (spec also Delete);
  automatic activation is immediate (`:47-51`), spec wants a 150ms settle so arrowing across tabs doesn't load
  every page.
- Spec §: navigation.md Sidebar/ToolBar/TabControl Keyboard; design-system §10.
- Fix sketch: composite-stop pattern (one focusable host, roving index) shared by Sidebar/ToolBar; add VK_DELETE;
  debounce automatic activation 150ms.

#### ON-34. Token-discipline sweep for this category (literals that must become tokens) [P3] [M] [NEW; ramp gap KNOWN(2026-07-08)]
- Control/File (representative, all in category scope):
  - `Popover.cs:129` `Offset = 8`; `Tooltip.cs:26` `ContentPadding = 6`; `HoverCard.cs:18` `ContentPadding = 12`.
  - `Menu.cs:20` `ItemPaddingH = 12`; `MenuRendering.cs:16-21` (six metric consts); `MenuItemsView.cs:23`
    `VerticalPad = 4`.
  - `Tabs/TabControl.cs:18-19` `32`/`160`; renderer header paddings `12/6`, `16/6`, `10/6`;
    `TabGlyphLayout.cs:155` radius literal (KNOWN 2026-07-08).
  - `ToolBar.cs:16-17` `2`/`6`; `:160` `+ 8`.
  - `Sidebar.cs:30,36,76-79,97,113` `256/62/48/8/2/4`; `SidebarItem.cs:27-28` `Padding(12,6)`, gap `10`;
    `SidebarCollapseButton.cs:22-23` `32` (KNOWN 2026-07-08).
  - `AppBar.cs:15` `48`; `:149-150` `titleH 18 / subH 16`.
  - Durations: `Popover.cs:58-61` 150/120; `HoverCard.cs:31-32` 200/150; `Sidebar.cs:217` 250;
    `TabControl.cs:278` 150 — §7 durations are supposed to be named motion constants.
  - Type ramp: `DensityMetrics.cs:70-73` FontSize ramp is 12/14/18/24 — §4 requires 11/12/13/14/16/20/28 as seven
    tokens (Body = 13, code's `FontSizeMd` = 14; menu rows, menubar and pagination therefore all render 14px
    "body"). KNOWN(2026-07-08) as the ramp-extension work item.
- Spec §: design-system §12 / DRUI020 scope; §3.6 axis model; §4.
- Fix sketch: mechanical swap once the density/type tokens exist; these are the sites in this category the DRUI020
  analyzer will flag.

#### ON-35. AppShell region properties are silent no-ops after Bind [P3] [S] [KNOWN(2026-07-02 AppShell.cs:27); TopBar is a new instance of the same pattern]
- Control/File: AppShell — `Controls/AppShell.cs:27-33` (`ShowSidebar`, `RightPanel`, `BottomPanel`, and the newer
  `TopBar` are bare auto-properties consumed only by `BuildLayout()` inside `Bind()` at `:53`); setting any of
  them post-Bind changes nothing on screen.
- Spec §: navigation.md AppShell Variants ("ShowSidebar toggles the rail") implies runtime toggling.
- Fix sketch: setters rebuild the dock layout (detach/re-add regions) when already bound. Otherwise AppShell
  conforms to its new spec (conductor sync, Category sections, lazy screen creation, `Navigated`).

#### ON-36. navigation.md ToolBar checked-toggle row contradicts design-system §3.4 (doc defect; code follows §3.4) [P3] [S] [NEW]
- Control/File: docs — `docs/win32ui/design/navigation.md` ToolBar States table ("Checked (toggles) | `Primary`
  14% `SelectionFill` + `Primary` glyph") vs `docs/win32ui/design-system.md` §3.4 ("committed single values —
  … the icon `Toggle` at toolbar sizes … use the *solid binary recipe* (solid `Primary` + on-color glyph)") and
  the controls-catalog Toggle row (solid Primary). Code: `Controls/Toggle.cs:89,106` = solid `Primary.Base` +
  `Primary.Foreground` — the §3.4 recipe.
- Required: per design-system precedence ("this document wins"), fix navigation.md's ToolBar row to the solid
  recipe; no code change.

### Demo/test gaps

- **No Pagination tests at all** — grep of `tests/Darkraise.Tests` for "Pagination" returns nothing; every other
  control in this category has a test file (`AppBarTests`, `SidebarTests`, `MenuTests`, `TooltipTests`,
  `HoverCardTests`, `DropdownMenuTests`, `ContextMenuPositionTests`, `NavigationHostTests`, `AppShell*Tests`,
  eleven Tab* files, `ToolBarTests`, `PopoverFocusTests`, `DropdownScrollbarTests`).
- No tests for behaviors that don't exist yet (naturally): Esc dismissal, menu keyboard nav, HoverCard grace,
  arrows, ToolBar overflow — each fix above should land with tests.
- Demo coverage is broad: `Demos/OverlayDemos.cs` covers Tooltip/HoverCard/Popover/DropdownMenu/ContextMenu/
  VirtualizedDropdownMenu and the Menubar (`:939-986` — note the menubar is demoed under the *Overlays* category,
  not Navigation, despite navigation.md owning MenuBar since 2026-07-08); `Demos/NavigationDemos.cs` covers
  Sidebar/TabControl/ToolBar/AppBar/Pagination; AppShell is demoed via the MVVM demo (`Demos/MvvmDemos.cs`).
  No demo shows a DropdownMenu with submenus (which would expose ON-12's dead rows), and no demo exercises
  `TabPosition.Left` with the Underline variant (which would expose ON-4's rail).

---

## Section H — Modals + window shell — findings

### Coverage note

Reviewed against the working-tree specs (2026-07-08..10): `docs/win32ui/design-system.md` (§3.6, §4–§7, §9–§11, §13), `docs/win32ui/design/modals.md`, `docs/win32ui/design/window-shell.md`, `docs/win32ui/design/controls-catalog.md` (Modals & dialogs + Window & shell rows, fold notes). Implementation read in full: `ModalDialog.cs` (+`AlertDialog`), `Drawer.cs` (+`Sheet`), `WindowDialog.cs`, `Window.cs`, `WindowChrome.cs`, `WindowTitleBar.cs`, `SystemCaptionButton.cs`, `TrayIcon.cs`, `ThemeSwitcher.cs`, `ThemeSettings.cs`, `Dialogs/{ThemedDialogs,DialogModalHost,MessageDialog,InputDialog,FileBrowserDialog,FileDialogs,FileBrowserView,FileBrowserLogic,NavItem,DialogService}.cs`; spot-checked `InputRouter`, `FocusManager`, `MessageLoop`, `DwmSafe`, `Popover` (DPI paths), `Direct2DDrawingContext.FillRoundedRectBackdropBlur`, `ListBox` selection paint, `OverlayMotion`, demos (`ModalDemos`, `WindowDialogDemos`, `FileDialogDemos`, `TrayIconDemos`, `ThemeDemos`), test inventory under `tests/Darkraise.Tests/Win32UI/`.

**Verified correct (no finding):**
- WindowDialog modality: owner disabled via `EnableWindow` (WindowDialog.cs:484–488), re-enabled + reactivated before destroy (:493–503, :599), stackable (owner may be another dialog), `ParticipatesInShutdown=false` so WM_DESTROY never posts WM_QUIT (Window.cs:877–878, WindowDialog.cs:603–609). `ShutdownMode` OnLastWindowClose/OnMainWindowClose logic (Window.cs:46–62) matches spec.
- Tree disposal on close (2026-07-02 fix): `WM_DESTROY → DisposeContentTree()` (Window.cs:870–880, :637–647) covers `WindowDialog`, `ModalHostWindow`, and file-dialog hosts — all are `Window` subclasses; `WindowDisposalTests.cs` exists. WM_CLOSE also unsubscribes `ApplyWindowTheme` (Window.cs:860–868) — the 2026-07-02 leak findings (Window.cs:732, MessageDialog.cs:186) are FIXED.
- Async completion marshals to the UI thread: `Win32UISynchronizationContext` installed (MessageLoop.cs:48) + `BeginInvoke` (:134); the prior "resumes off-UI-thread" gotcha is FIXED. FileBrowser thumbnail decode marshals via `MessageLoop.BeginInvoke` with generation guard (FileBrowserView.cs:477–492).
- `WindowDialog` Auto honors explicit content size (WindowDialog.cs:385–390, capped at `LargeContentMax` 1200) — FIXED/present per spec ("sized to explicit content").
- NCCALCSIZE pattern intact (Window.cs:942–962, DPI-aware metrics, maximized top-inset restore); DwmSafe guards Win-11-only attributes ≥ `DWMWA_WINDOW_CORNER_PREFERENCE` (DwmSafe.cs:12–20); `DWMWA_USE_IMMERSIVE_DARK_MODE` (id 20, Win10-safe) is deliberately unguarded — correct scoping. Per-monitor-V2 paths use `DpiUtil` in Popover anchoring (Popover.cs:409–424, :728–734) and `GetDpiForWindow`/`GetSystemMetricsForDpi` in chrome.
- ModalDialog close restores focus to trigger with steal-guard (ModalDialog.cs:91–103) — the earlier focus-restore fix is FIXED and still correct; Drawer has the same mechanism (Drawer.cs:70–82).
- Drawer/Sheet slide: scrim fades separately, panel slides opaque and does NOT fade (Drawer.cs:187–202, comment documents the deliberate contrast with Dialog) — the earlier fix holds.
- 2026-07-02 items re-verified FIXED: WindowTitleBar.cs:160 (WindowActive now calls `InvalidateBoxStyle`, WindowTitleBar.cs:184), WindowChrome.cs:138 inactive-accent contrast (luminance-derived `InactiveAccentForeground`, WindowChrome.cs:154–159), ThemeSwitcher popover/settings leak (ThemeSwitcher.cs:104–112), `TitleVisible` bare property (WindowTitleBar.cs:77–88), `Window.Title` after Show (Window.cs:165–176).

### Findings

#### MS-1. No modal focus trap — Tab escapes the open ModalDialog/Drawer/Sheet into the scrimmed page [P1] [M] [NEW]
Control/File: `ModalDialog`, `Drawer`, `Sheet` — src/Darkraise.Win32UI/Core/InputRouter.cs:164, src/Darkraise.Win32UI/Core/FocusManager.cs:13
Spec §: modals.md intro ("Focus is trapped inside the open modal"), ModalDialog keyboard ("Tab/Shift+Tab cycle within the dialog only (focus trap)"), design-system §10.
Current: Tab always walks the whole window tree:
```csharp
var next = FocusManager.GetNextFocusable(_window, FocusedControl, reverse);  // root = _window, never the modal
```
`GetNextFocusable(Control root, …)` supports scoping by root, but InputRouter always passes `_window`. Controls behind the scrim remain focusable and receive key events (only mouse is blocked by the overlay's hit-test).
Required: While a modal overlay is open, Tab/Shift+Tab cycle only within the modal subtree.
Fix sketch: Add a focus-scope stack on `Window`/`InputRouter` (`PushFocusScope(Control)`); ModalDialog/Drawer set it on `IsOpen=true`, clear on close; `HandleKeyDown` passes the top scope as `root` to `GetNextFocusable`.

#### MS-2. Esc-to-dismiss dies once focus moves into modal content (keys never bubble) [P1] [M] [NEW]
Control/File: `ModalDialog`, `Drawer`, `Sheet` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:513–518, Drawer.cs:393–398, Core/InputRouter.cs:171, Controls/Control.cs:815
Spec §: modals.md dismissal hierarchy ("Esc, then scrim click, then the close X"), §10 ("Esc dismisses the nearest overlay").
Current: Esc is handled only in the modal's own `OnKeyDown`; `InputRouter.HandleKeyDown` delivers keys solely to `FocusedControl` (`FocusedControl?.OnKeyDown(keyCode)`) and `Control.OnKeyDown` base is empty — no bubbling. The modal takes focus on open (`SetFocus(this)`), but the moment the user clicks/Tabs into a body TextBox or footer Button, Esc goes to that child and dismissal is dead. The overlay file dialog (`FileDialogs.ShowOverlay`) hits this immediately: focusing the search box makes Esc inert.
Required: Esc must dismiss the nearest open overlay regardless of which descendant has focus.
Fix sketch: Bubble unhandled keys up the parent chain in `InputRouter.HandleKeyDown` (handled-flag on `OnKeyDown`), or route Esc through the same focus-scope stack as MS-1 before per-control delivery.

#### MS-3. AlertDialog is a one-line variant preset, not the spec'd control [P1] [L] [NEW]
Control/File: `AlertDialog` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:568–574
Spec §: modals.md AlertDialog (whole section); catalog row.
Current: the entire class:
```csharp
public class AlertDialog : ModalDialog { public AlertDialog() { Variant = SemanticVariant.Destructive; } }
```
Missing vs spec: fixed Small 360px (inherits content-sized 280–560); **no close X** (inherits `ShowCloseButton=true`); **scrim click must NOT dismiss / `Dismissible` defaults off** (inherits `true` — scrim click cancels a destructive confirm); 40×40 icon badge (Destructive @14% circle + 20px glyph); initial focus on Cancel; Warning variant + type-to-confirm; busy state; destructive focus-halo on the confirm button. The demo hand-assembles body and footer every time (ModalDemos.cs:910–932) — evidence the recipe lives nowhere.
Required: AlertDialog per its spec section (small, no X, non-dismissible scrim, badge, Cancel-first focus, verb button pattern, optional type-to-confirm).
Fix sketch: Give AlertDialog its own anatomy (badge + consequences text + Cancel/verb footer builders), set `Dismissible=false`/`ShowCloseButton=false` defaults but keep Esc→cancel, and add `ConfirmText`/`Busy`/`TypeToConfirm` API.

#### MS-4. Spec contradiction: blocked-owner scrim — modals.md says "no scrim", window-shell.md and the code say ~40% black dim [P1] [S] [NEW]
Control/File: `Window`/`WindowDialog` — src/Darkraise.Win32UI/Controls/Window.cs:88–90, :655–661, :719–720
Spec §: modals.md WindowDialog States ("Owner window … visually untouched — no scrim on the owner") vs window-shell.md Window Variants/States ("disables and dims its owner with a ~40% black scrim", "Blocked … dimmed by the ~40% scrim") and the catalog Window row.
Current: code implements the scrim:
```csharp
private static readonly Color DisabledDimScrim = new(0, 0, 0, 100);   // ~40% black
… if (_disabledDimmed) ctx.FillRectangle(0, 0, area.Width, area.Height, DisabledDimScrim);
```
driven by WM_ENABLE. `WindowDisabledDimTests.cs` pins the behavior.
Required: One spec. Either modals.md drops the "visually untouched" row or window-shell.md/code drop the dim — they cannot both stand.
Fix sketch: Doc fix (recommend keeping the dim — it is shipped and tested); also name the scrim color as a token/named rule (a raw `(0,0,0,100)` literal is a §12 violation) and note it in modals.md's WindowDialog States row.

#### MS-5. ModalDialog semantic variant tints border AND title — spec says icon-only tint, border/title stay neutral [P1] [S] [NEW]
Control/File: `ModalDialog` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:302–309
Spec §: modals.md ModalDialog Variants ("expressed **solely** as the 20px leading title icon … The panel border and title text stay neutral: a tinted border would dilute the accent-means-interactive rule"); AlertDialog Do/Don't ("Don't tint the title or border red").
Current:
```csharp
private Color CardBorderColor => Variant.Colors(Tokens)?.Base is { } accent ? Color.Lerp(Tokens.Border, accent, 0.5f) : Tokens.Border;
private Color TitleColor => Variant == SemanticVariant.Default ? Tokens.Foreground : AccentColor;
```
Every semantic dialog gets a tinted frame and tinted title (demo copy even documents it: ModalDemos.cs:774 "Uses the active accent colour for the border and title"). Icon tint (`TitleIcon` + `TitleColor`) is the only part the spec wants.
Required: Border = `Tokens.Border` always; title = `Foreground`; variant colors only the leading icon.
Fix sketch: Drop `CardBorderColor` lerp and the `TitleColor` switch; tint only the `TitleIcon` stroke. (The lerp itself is also the KNOWN `AccentBorder` Tier-2 site — see MS-8 — but under this spec the call site should be deleted, not tokenized.)

#### MS-6. Scrim recipe: hand-rolled black `(0,0,0,110)` instead of `SurfaceBase` @ 60% [P2] [S] [NEW]
Control/File: `ModalDialog`, `Drawer` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:328, Drawer.cs:256
Spec §: modals.md intro ("shared **scrim** is a full-window fill of `SurfaceBase` at 60% alpha over an 8px Gaussian-blurred snapshot"); design-system §12 (no literal colors).
Current: `var scrim = new Color(0, 0, 0, 110);` (43% black) in both. In the light theme the spec's scrim is a light veil (`#F7F8FA` @60%); the shipped one is a dark veil — visibly off-recipe, and a literal that no theme switch can restyle.
Required: `SurfaceBase.WithAlpha(153)` (60%), sourced from a token/named rule.
Fix sketch: Add the scrim recipe to ThemeTokens (or a named derived rule beside §3.6) and consume it in both overlays + the MS-4 owner dim.

#### MS-7. Modal motion durations off spec: 150/120 (dialog), 250/200 (drawer), Sheet inherits drawer timing [P2] [S] [NEW]
Control/File: `ModalDialog`, `Drawer`, `Sheet` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:75–78, Drawer.cs:55–58, Drawer.cs:406–413
Spec §: design-system §7 (240ms expressive dialogs/drawers, 320ms sheet, exits ≈60%); modals.md Motion rows (dialog 240/150; drawer 240/150; sheet 320/~190).
Current:
```csharp
// ModalDialog: OpenDuration 150ms, CloseDuration 120ms   (spec 240/150)
// Drawer:      OpenDuration 250ms, CloseDuration 200ms   (spec 240/150 — exit is 80%, not 60%)
// Sheet: inherits 250/200                                 (spec 320/~190)
```
Also ModalDialog scales 0.95→1 (ModalDialog.cs:245) vs spec 0.96→1 — nit. Durations are also raw literals (§12: durations must be tokens/named constants).
Required: 240ms in / 150ms out for dialog+drawer; 320/190 for Sheet; named motion constants.
Fix sketch: Motion constants on ThemeTokens (or a `Motion` static: `Micro90/State150/Open180/Expressive240/Large320` + 60% exit rule); `Sheet` ctor overrides its durations.

#### MS-8. KNOWN Tier-2 token sites confirmed: AccentBorder / SubtleHoverFill / OnColorHoverOverlay all still hand-rolled; tokens absent from ThemeTokens [P2] [M] [KNOWN(2026-07-08 token audit; 2026-07-10 universal-token-model)]
Control/File:
- `AccentBorder` lerp: WindowDialog.cs:332 + :342 (`Color.Lerp(t.Border, a.Base, 0.5f)`), ModalDialog.cs:307 — confirmed at the predicted lines.
- `SubtleHoverFill` ghost chip: ModalDialog.cs:419–421 and Drawer.cs:294–296 — identical `new Color(fg.R, fg.G, fg.B, 26)` + radius 6 literal.
- `OnColorHoverOverlay`: WindowDialog.cs:333–334 (`a.Foreground.WithAlpha(26)` hover / `.WithAlpha(46)` pressed) and WindowChrome.cs:161–175 (`CaptionButtonOverlay(t, 0.10f)` hover / `0.18f` pressed).
Spec §: design-system §3.6 (`AccentBorder = lerp(Border, variant.Base, 0.5)`; `SubtleHoverFill = Foreground @10%`; `OnColorHoverOverlay = Foreground @19% (α≈48)`).
Current: none of the five §3.6 derived tokens (`SelectionFill`, `SubtleHoverFill`, `AccentBorder`, `OnColorHoverOverlay`, `HighlightFill`) nor the system constants (`DisabledOpacity`, focus-halo) exist in `Theming/ThemeTokens.cs` (grep: only `WindowBorderColor` present). Note the hover alphas don't even agree with the token definition: chrome hover is 10% where `OnColorHoverOverlay` specifies 19%; pressed 18% has no token at all.
Required: Add the §3.6 tokens to ThemeTokens, consume at all sites; decide pressed-overlay derivation (e.g. hover token + one step) in the design system.
Fix sketch: Per the 2026-07-10 universal-token-model design doc — this is its exact scope; these call sites are its first consumers.

#### MS-9. WindowDialog TintedCaption: solid semantic caption (spec: 14% subtle) and auto-enabled for every semantic variant (spec: reserved) [P1] [S] [NEW]
Control/File: `WindowDialog` — src/Darkraise.Win32UI/Controls/WindowDialog.cs:135, :329–335
Spec §: modals.md WindowDialog Variants ("`TintedCaption` additionally fills the title bar with the semantic **subtle recipe (14% alpha)** — **reserve TintedCaption for errors that must be unmissable**"); Do/Don't ("Don't tint every informational dialog's caption").
Current:
```csharp
set { _variant = value; TintedCaption = value != SemanticVariant.Default; … }   // :135 — auto-on for ALL variants
…
chrome.CaptionBackground = a.Base;            // :331 — SOLID semantic fill, not 14% over SurfaceHeader
chrome.CaptionForeground = a.Foreground;
```
Every `ShowMessageAsync(…, SemanticVariant.Success/Info/…)` ships a fully solid tinted caption — both the recipe and the reservation rule are broken.
Required: `TintedCaption` defaults off (explicit opt-in); when on, caption fill = variant base @14% over `SurfaceHeader`, text stays `Foreground`.
Fix sketch: Remove the auto-set in the `Variant` setter; change `ApplyVariant` to composite `a.Base.WithAlpha(36)` over the resolved caption fill; keep the solid path only if a spec change sanctions it.

#### MS-10. WindowDialog semantic variant tints the window border (spec: neutral `Border` outline; glyph-only tint) [P2] [S] [NEW]
Control/File: `WindowDialog` — src/Darkraise.Win32UI/Controls/WindowDialog.cs:342
Spec §: modals.md WindowDialog Anatomy ("1px `Border` window outline"); Variants ("Semantic variant — tints the **body glyph**…").
Current: `chrome.BorderColor = accent is { } a2 ? Color.Lerp(t.Border, a2.Base, 0.5f) : null;` — even without TintedCaption, any semantic dialog gets an accent-tinted window border.
Required: window border stays `WindowBorderColor`/`Border`; variant colors the body glyph only.
Fix sketch: Drop the else-branch tint; keep the body-icon `ColorOverride` (:357–358) which is correct.

#### MS-11. AccentTitleBar axis: solid `Primary` caption (spec: Primary @14% over SurfaceHeader); inactive keeps half the accent (spec: tint removed) [P1] [S] [NEW]
Control/File: `WindowChrome` — src/Darkraise.Win32UI/Controls/WindowChrome.cs:123–130; Window.cs:444–457
Spec §: window-shell.md Window chrome Variants ("active caption fill becomes `Primary` at **14% alpha over `SurfaceHeader`** (the standard subtle recipe)"); States ("Inactive … **accent tint (if any) is removed**"); Do/Don't ("Don't hard-code a solid `Primary` caption — it destroys the destructive-hover signal on close").
Current:
```csharp
return CaptionBackground ?? (t.AccentTitleBar ? t.Primary.Base : t.Surface2);                   // active: SOLID accent
return CaptionInactiveBackground ?? CaptionBackground ?? (t.AccentTitleBar ? Color.Lerp(t.Primary.Base, t.Surface1, 0.5f) : t.Surface1);  // inactive: 50% accent kept
```
The native-caption path likewise pushes near-solid accent to DWM when the axis is on (Window.cs:449). A solid accent caption is precisely what the spec's Don't forbids (close-hover Destructive reads against it poorly).
Required: axis on → `Primary` @14% composited over `SurfaceHeader` (active); inactive drops the tint entirely.
Fix sketch: Reuse the subtle recipe (base @ α36 over `SurfaceHeader`); inactive path returns the plain inactive neutral. Update `WindowThemeAxisTests` accordingly.

#### MS-12. Caption strip state ladder diverges wholesale: Surface2/Surface1 fills, no bottom hairline, full-strength glyphs [P2] [M] [NEW]
Control/File: `WindowChrome`/`WindowTitleBar` — src/Darkraise.Win32UI/Controls/WindowChrome.cs:119–148, WindowTitleBar.cs:207–218
Spec §: window-shell.md Window chrome Anatomy/States: strip on `SurfaceHeader` + 1px `BorderSubtle` bottom hairline; Active title `Foreground`, glyphs `ForegroundMuted`; Inactive fill `SurfaceBase`, title+glyphs `ForegroundSubtle`; hover(min/max) `Surface2`, pressed `Surface3`.
Current: active caption = `Surface2`, inactive = `Surface1` (WindowChrome.cs:126–129 — the comment explains SurfaceHeader "collapses to SurfaceBase in some theme/state combinations", a deliberate divergence the spec has since overtaken); title bar paints **no bottom hairline** (`BorderWidth = 0f`, WindowTitleBar.cs:214, and nothing in `OnPaintContent`); glyph rest color is full `Foreground` (WindowChrome.cs:144) not `ForegroundMuted`; inactive glyphs are `ForegroundMuted` (:147) not `ForegroundSubtle`; because the caption is already Surface2, min/max hover had to become an alpha overlay instead of the spec's `Surface2` step (see MS-8). Close hover/pressed = `Destructive.Base` / hand-rolled `Darken(…, 0.18f)` (:177–188) — hover matches spec; pressed should be `Destructive.Pressed` (ColorSet member, 15% darken) instead of a private 18% darken.
Required: strip per spec ladder (SurfaceHeader / BorderSubtle hairline / muted glyphs / SurfaceBase+Subtle inactive), or a design-system amendment recording the Surface2 rationale.
Fix sketch: If SurfaceHeader vs SurfaceBase separation is the real blocker, fix the *palette* (make SurfaceHeader distinct in all four combos) rather than the chrome; add the hairline to `WindowTitleBar.ComputeBoxStyle`/paint; swap glyph tokens; use `Destructive.Pressed`.

#### MS-13. Chrome motion missing: activation crossfade, caption-button hover/press fades all instant [P2] [S] [NEW]
Control/File: `Window`/`WindowTitleBar`/`SystemCaptionButton` — src/Darkraise.Win32UI/Controls/Window.cs:1224–1236, WindowTitleBar.cs:184, SystemCaptionButton.cs:49, :62
Spec §: window-shell.md Window chrome Motion ("activation/deactivation crossfades caption fill and foregrounds over 90ms"; "caption-button hover fades 90ms in / 140ms out"; pressed "instant in, 90ms out"); D2D notes ("Activation crossfades run through the `TransitionEngine`").
Current: `NcHovered`/`NcPressed` setters call `InvalidateBoxStyle(animate: false)`; `WindowActive` likewise — every chrome state change snaps.
Required: 90/140 hover fade, 0/90 press fade, 90ms activation crossfade, idle when settled.
Fix sketch: Drop `animate: false` for hover (the box-style engine already animates at the state tempo) and route activation through `InvalidateBoxStyle()`; verify no per-frame work at idle.

#### MS-14. Backdrop blur re-snapshots and re-blurs every paint; Drawer animates the blur radius [P2] [M] [NEW]
Control/File: `ModalDialog`/`Drawer`/D2D — src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:968–1048, Drawer.cs:258
Spec §: modals.md shared scrim ("blur … **captured once at open**, opacity-ramped with progress, **never re-blurred per frame**"); design-system §11 (Gaussian budgeted for the modal snapshot; "animate opacity, not blur radius").
Current: `FillRoundedRectBackdropBlur` copies the render target into a fresh bitmap pyramid on **every call** (`CopyFromRenderTarget`, box-blur pyramid rebuilt per paint). ModalDialog calls it each animation frame (backdrop painted under node opacity), and Drawer passes an animated radius: `ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, …, BackdropBlur * Eased, scrim)` — the radius itself ramps 0→8 per frame. Also the implementation is a 3×3 box-blur composite, not the spec's 8px Gaussian (visually softer spec intent; fallback-to-flat-tint on COM failure is good).
Required: snapshot once at open (clip suspension already handled), reuse the blurred bitmap for the whole open/close, ramp only scrim/panel opacity.
Fix sketch: Cache the blurred snapshot on the overlay (invalidate on window resize/theme change); Drawer keeps radius constant and fades the composite's opacity with `Eased`.

#### MS-15. ModalDialog panel geometry/chrome off spec: no size presets, wrong clamps, RadiusLg, always-on hairlines, 50% centering [P2] [M] [NEW]
Control/File: `ModalDialog` — src/Darkraise.Win32UI/Controls/ModalDialog.cs:43–49, :360, :395–408, :467–506, :508–509
Spec §: modals.md ModalDialog Anatomy/Variants (Small 360 / Medium 480 default / Large 640 / Auto clamped 360–80% host width; max height 80% host; `RadiusXl`; panel center at 45% host height; footer hairline `BorderSubtle` **only while the body scrolls**; close X `CellSm` 24 hit / 16px glyph; header `SpacingLg` inset, Title 16px).
Current: content-sized only, clamped `[280, 560]` × max 600px (`MinCardW/MaxCardW/MaxCardH`); `Tokens.RadiusLg` (:360) not RadiusXl; geometric 50% centering (:503–504); header hairline always drawn and footer hairline drawn whenever a footer exists, both in `Tokens.Border` (:399–408) — spec has no header hairline and a conditional `BorderSubtle` footer hairline; close X 28px hit / 13px glyph (:30–31); title drawn at `FontSizeLg` = **18px** (:383, DensityMetrics.cs:72) vs Title 16px — see MS-27. Also measure/draw weight mixing: `MeasureText(Title, FontSizeLg, 700)` (:490) vs `DrawText(fontStyle: 1)` (§11 one-measurement-API rule; the 700 literal is KNOWN(2026-07-08:110)).
Required: `DialogSize` presets shared with WindowDialog, spec clamps (360 min, 80% host max both axes), RadiusXl, 45% vertical bias, conditional BorderSubtle footer hairline, CellSm close hit with 16px glyph.
Fix sketch: Add `Size` property reusing the `DialogSize` enum; recompute `CardRect` from host fraction; move hairline logic behind a body-scrollable check (ScrollViewer content taller than viewport).

#### MS-16. ModalDialog busy state missing (spinner-in-footer, input suspension) [P2] [M] [NEW]
Control/File: `ModalDialog` — src/Darkraise.Win32UI/Controls/ModalDialog.cs (absent)
Spec §: modals.md ModalDialog States ("busy: Footer primary button swaps its label for a 16px `Spinner` … all dialog input is ignored; Esc/scrim dismissal suspended; focus preserved"); WindowDialog busy row likewise (default button spinner + close disabled 45%) — also absent (WindowDialog.cs).
Current: no `Busy` API on either dialog; `Button` has its own busy state a caller could set, but Esc/scrim suspension and close-disable don't exist.
Required: `Busy` property gating `Dismissible` paths and delegating the spinner to the primary footer button.
Fix sketch: `Busy` flag checked in `OnKeyDown`/`OnMouseDown`/`_bar.ShowClose` paths; document that footer buttons use Button.Busy.

#### MS-17. Initial focus: ModalDialog focuses itself; WindowDialog/MessageDialog focus nothing (spec: first body control / safest button) [P2] [S] [NEW]
Control/File: src/Darkraise.Win32UI/Controls/ModalDialog.cs:141 (`OwnerWindow?.SetFocus(this)`), WindowDialog.cs (no initial focus in `ShowCore`), Dialogs/MessageDialog.cs (no `OnShown` focus)
Spec §: modals.md ModalDialog keyboard ("Initial focus: first focusable control in the body, else the default footer button"); WindowDialog keyboard ("initial focus on the safest button (Cancel where present, else the default)"); AlertDialog ("Initial focus lands on **Cancel**").
Current: in-tree modal keeps focus on the container node (works for Esc, but Tab order starts from nowhere and Enter has no default); WindowDialog relies on window-level Enter interception instead of real button focus; InputDialog is the only one that focuses its field (`OnShown = () => input.Focus()` — correct).
Required: per-spec initial focus targets.
Fix sketch: On open, `FocusManager.GetNextFocusable(bodyRoot, null)` else the default/Cancel footer button; WindowDialog focuses Cancel (or default) after `Show()`.

#### MS-18. Esc/Enter intercepted at window level bypasses in-dialog overlays and focused controls (Esc hierarchy) [P2] [M] [NEW]
Control/File: `WindowDialog` — src/Darkraise.Win32UI/Controls/WindowDialog.cs:578–591; `DialogModalHost` — src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs:46–58
Spec §: design-system §10 ("Esc dismisses the **nearest** overlay"); modals.md WindowDialog keyboard.
Current: `WindowDialog.HandleMessage` consumes WM_KEYDOWN Esc/Enter before InputRouter routing; `DialogModalHost.Run` intercepts Esc/Enter in the nested pump *before dispatch* ("so they work even while a native EDIT child holds focus"). Consequence: with a ComboBox dropdown or date-picker popover open inside the dialog (e.g. the file browser's type filter), Esc closes the **whole dialog** instead of the dropdown; Esc also can't clear a TextBox selection first.
Required: Esc walks the overlay hierarchy — open in-dialog overlay first, then the dialog.
Fix sketch: Before closing, ask an "open overlay" registry (Popover/dropdown host) to consume Esc; only close the dialog if nothing consumed it.

#### MS-19. WindowDialog Enter default works only for button presets; verb-named custom footers (the house style) get none [P3] [S] [NEW]
Control/File: `WindowDialog` — src/Darkraise.Win32UI/Controls/WindowDialog.cs:292–299
Spec §: modals.md WindowDialog ("Enter activates the default (visually primary) button"; custom verb footers are "the house style").
Current: `DefaultResult` derives only from `Buttons` presets; with `Footer` set (or `Buttons = null`), Enter falls through and nothing activates. Esc still works (`CancelResult` default branch → `Cancel`).
Required: a way to mark the default action for custom footers.
Fix sketch: `DefaultAction`/`DefaultButton` property (ModalHostWindow already has exactly this — reuse the pattern).

#### MS-20. WindowDialog.Close() on a non-dismissible dialog with `DialogResult.None` silently no-ops but kills theme refresh [P3] [S] [NEW]
Control/File: `WindowDialog`/`Window` — src/Darkraise.Win32UI/Controls/Window.cs:570–575, WindowDialog.cs:593–596
Spec §: — (defect).
Current: `Window.Close()` unsubscribes `ThemeManager.TokensChanged -= ApplyWindowTheme` *before* posting WM_CLOSE; `WindowDialog`'s WM_CLOSE handler then blocks the close (`!Dismissible && Result == None → return`). Result: `dialog.Close()` (parameterless) on a non-dismissible dialog leaves it open but no longer DWM-retinting on theme changes (the chrome hook `OnDialogTokensChanged` survives, `ApplyWindowTheme` does not).
Required: Close() should either always close programmatically (the guard is meant for user X/Alt+F4) or not unsubscribe until the close is accepted.
Fix sketch: Treat programmatic `Close(result)` as authoritative (skip the Dismissible guard when invoked via the API), or move the unsubscribe into the WM_CLOSE accepted path.

#### MS-21. ThemedDialogs/MessageDialog duplicates WindowDialog's message recipe with drifted values; captions differ [P2] [M] [NEW — overlap itself KNOWN(catalog note)]
Control/File: src/Darkraise.Win32UI/Dialogs/MessageDialog.cs:15–18, :128–146, :203–230; Controls/WindowDialog.cs:56–60, :310–319
Spec §: modals.md ThemedDialogs ("**Its message methods overlap `WindowDialog`'s message presets**: both raise a themed, button-preset message box"); WindowDialog Anatomy (24px glyph; standard `WindowTitleBar`, close only; Medium 480 default).
Current: two parallel implementations of the same message box, drifting on every axis:
- width: MessageDialog fixed **420** (no `DialogSize` support) vs WindowDialog Medium **480**; spec sizes 360/480/640.
- body glyph: MessageDialog **32px** (`IconSize = 32`), WindowDialog **28px** (`IconSize = 28`), spec **24px**.
- semantics: MessageDialog paints Information/Question in **`ThemeColor.Primary`** (accent teal) — `MessageIcon.Question → HelpCircle/Primary` (:130–136) — while WindowDialog uses the `Info` ColorSet blue; spec semantic glyphs use the semantic hue, not the accent.
- chrome: `ModalHostWindow` keeps the **native caption** (no `WindowTitleBar`), so ThemedDialogs boxes look different from WindowDialog boxes; the native caption also picks up the `DwmCaptionAccentRatio = 0.30` accent blend (WindowChrome.cs:111, Window.cs:453–457) — a 30–35% accent-tinted caption on every synchronous dialog, which violates the chrome accent-containment rule (window-shell.md intro: accent in chrome only via border axis, accent-titlebar axis, focus rings).
Required: one message-box recipe; the sync facade should present the same visual as `WindowDialog.ShowMessageAsync`.
Fix sketch: Rebase `MessageDialog` body/footer construction onto WindowDialog's builders (or extract one shared composer); default `DwmCaptionAccentRatio` to 0 so the native caption stays neutral unless the accent-titlebar axis is on; align glyph size at the spec'd 24px in both.

#### MS-22. File dialogs: colored type glyphs and accent folders violate the monochrome rule; selected rows are solid Primary, not `SelectionFill` [P2] [M] [NEW]
Control/File: `FileBrowserView` — src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:610–633, :453–467; `NavItem` — Dialogs/NavItem.cs:44–54, :80; `ListBox` — Controls/ListBox.cs:236–246, :281
Spec §: modals.md File dialogs Do/Don't ("**Do** keep type glyphs monochrome `ForegroundMuted` (folders included) … **Don't** rainbow-tint file types"); States (file row selected = `SelectionFill` (`Primary` @14%) + `Foreground` text; nav item active = 1px `Primary` border + `Primary` 14% fill, hover `Surface1` on `SurfaceSidebar`).
Current: rows tint icons per category (`FileIconMap.ColorFor(cat, t)`) and paint folders/drives in `t.Primary.Base` (:615–626); the preview pane does the same (:458–467). Selected rows render `t.Primary.Foreground` text over ListBox's solid `Tokens.Primary.Base` row fill (ListBox.cs:246) — the solid-binary recipe where §3.4 requires the 14% `SelectionFill` for list rows. `NavItem` hover/selected fill is `Surface2` for both states with no `SelectionFill` (NavItem.cs:47) and its icon is **always** `Primary.Base` even at rest (:80).
Required: monochrome `ForegroundMuted` type glyphs; row selection = SelectionFill + Foreground; nav active = SelectionFill + 1px Primary border, hover = `Surface1`.
Fix sketch: Depends on the `SelectionFill` token (MS-8) and a ListBox selection-recipe change (flag for the ListBox reviewer — cross-category); locally, drop `FileIconMap.ColorFor` to `ForegroundMuted` and fix NavItem's box style.

#### MS-23. Save mode: no overwrite confirmation AlertDialog [P2] [M] [NEW]
Control/File: `FileBrowserView`/`FileBrowserLogic` — src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:815–834, FileBrowserLogic.cs:322–327
Spec §: modals.md File dialogs Variants ("picking an existing file … confirming raises an overwrite `AlertDialog` ('Replace report.pdf?' / button 'Replace file')"); Do/Don't ("**Do** confirm overwrites with an `AlertDialog`").
Current: `Confirm()` → `ResolveResult` returns the save path with no `File.Exists` check and fires `Confirmed` immediately — existing files are silently overwritable.
Required: existence check + AlertDialog gate before confirming in Save mode.
Fix sketch: In `Confirm()` (Save branch), if `File.Exists(path)` show the (MS-3 fixed) AlertDialog "Replace {name}?" / "Replace file"; needs a host-agnostic way to raise it in both WindowDialog and overlay presentations.

#### MS-24. File-dialog toolbar/anatomy gaps: no back/forward, no sortable column headers, plain 160px search, New-folder in the footer and enabled in Open mode [P2] [L] [NEW]
Control/File: `FileBrowserView` — src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:288–334 (toolbar), :130–140 (list), :312–317 (search), :554–562 (+:744 enable) (New folder)
Spec §: modals.md File dialogs Anatomy ("back / forward / up icon buttons"; column headers "Small (12px/600) with sort chevrons"; search well "200px, `SurfaceSunken` fill, `RadiusMd`", placeholder "Search this folder"; "Plus a 'New folder' icon button in save/folder modes" in the toolbar).
Current: only an Up button; no navigation history. The list is a plain `ListBox` with a custom row template — no header row, no sorting (fixed name-ascending, dirs first). Search is a default-variant `TextBox`, 160px, placeholder "Search". "New folder" is a labeled outline button in the bottom action row and is present (enabled) in Open mode too. Also minor: nav rail 170px vs 200px (:19), filter combo 150px vs 200px (:499), no "File name" label on the footer input (placeholder only), no middle-truncation of long names (hard clip, :666), preview auto-hide threshold 640 vs 720 (:811), no 150ms directory cross-fade / 180ms preview unfold (instant), no busy skeleton rows (synchronous enumeration on the UI thread), no multi-select in Open mode, no F2 rename / Backspace-up / Ctrl+F / prefix-jump wiring at the view level, hidden/filtered files omitted instead of shown at 45% (`MatchesFilter` excludes, :704).
Required: per spec anatomy; at minimum back/forward, sortable headers, and the mode-gated toolbar New-folder are user-visible functional gaps.
Fix sketch: staged — (1) history stack + back/forward buttons; (2) header strip with sort state over the existing template; (3) search well styling + copy; (4) move New-folder into the toolbar, `_mode != Open` gate; the motion/skeleton items ride on framework primitives already present (Transition, Skeleton).

#### MS-25. New-folder invalid names fail silently; footer name input has no invalid state [P3] [S] [NEW]
Control/File: `FileBrowserView` — src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs:215–233; spec §: modals.md file-dialog States ("Name input invalid: `Destructive` border + 12px message … primary disabled while invalid").
Current: `if (!FileBrowserLogic.IsValidFolderName(name)) return;` — editor stays open with zero feedback; the footer `_nameBox` never validates at all (invalid chars accepted until the OS throws).
Required: destructive border + message ("A file name can't contain \\ / : * ? \" < > |."), primary disabled while invalid.
Fix sketch: reuse TextBox invalid state + a 12px message label under the bar; validate on text change.

#### MS-26. ThemeSwitcher: no keyboard activation, no tooltip, no focus ring, open state doesn't hold the fill [P2] [S] [NEW]
Control/File: `ThemeSwitcher` — src/Darkraise.Win32UI/Controls/ThemeSwitcher.cs:17–48, :80–90 (absences)
Spec §: window-shell.md ThemeSwitcher States/Keyboard ("Pressed / open: Holds the `Surface3` fill while the popover shows"; "Enter/Space opens the popover"; "carries a tooltip naming the result ('Appearance')"; §6 focus-visible ring; disabled 45%).
Current: `Focusable = true` but no `OnKeyDown` — keyboard users cannot open it (popover opens via Popover's trigger-click hook only); no `Tooltip`; `ComputeBoxStyle` keys only on `IsHovered` — fill drops while the popover is open once the pointer leaves; no focus-visible ring or disabled handling. Hover `Surface3` + alpha-0 rest are correct per spec.
Fix sketch: `OnKeyDown` Space/Enter → toggle popover; hold `Surface3` while `_popover.IsOpen`; add tooltip text; paint §6 ring when `IsFocusVisible`.

#### MS-27. Framework type ramp (12/14/18 + weight-500 token) cannot express the spec's 7-step ramp — dialog titles render 18px vs Title 16 [P2] [L] [NEW — token-model umbrella KNOWN(2026-07-10)]
Control/File: Theming/DensityMetrics.cs:70–72 (`FontSizeSm 12 / FontSizeMd 14 / FontSizeLg 18`), ThemeManager.cs:371 (`FontWeightMedium = 500`); consumers ModalDialog.cs:383 (title 18px), WindowTitleBar.cs:237 (title 14px vs spec Body 13), FileBrowserView row text 14px.
Spec §: design-system §4 (Caption 11 / Small 12 / **Body 13** / Emphasis 14 / **Title 16** / Heading 20 / Display 28; "**Never use 500**").
Current: only three size tokens exist, none matching Body 13 or Title 16, so every dialog/drawer title paints at 18px and body text at 14px; `FontWeightMedium = 500` institutionalizes the banned weight (consumed by ThemeSettings labels — see MS-28 — and checked by WindowTitleBar).
Required: the seven `FontSize*` tokens; retire 500.
Fix sketch: part of the universal-token-model work — add the ramp to DensityMetrics/ThemeTokens with the code-level synonyms, migrate consumers.

#### MS-28. ThemeSettings nits: weight-500 labels, "Accent Color" title case [P3] [S] [NEW]
Control/File: `ThemeSettings` — src/Darkraise.Win32UI/Controls/ThemeSettings.cs:275, :286, :383 (`FontWeight = 500`), :534 (`"Accent Color"`)
Spec §: design-system §4 (no 500; Small labels 12/400 — window-shell.md ThemeSettings anatomy says muted Small label), §9 sentence case ("Accent color").
Current: labels set `FontWeight = 500`; the row label reads "Accent Color".
Otherwise ThemeSettings conforms well: `TokensChanged` resync + `_syncing` echo suppression (:81–101), unsubscribe on dispose (:103–107), Sm/Md/Lg = 280/340/420 (:188–194), `VisibleAxes`/`HideAxis`/`ShowAxis`, per-axis `AxisEditor`, Window group divider+heading, border-intensity 1–4 slider, AccentTitleBar toggle, panel radius tracks the Radius axis (:98). The **380px restack** is the hand-rolled `IsCompact` threshold (:48, :59–61, `OnResize` :180–186) — the designated §13.7 responsive-helper consumer once a shared width-breakpoint helper exists ([gap] acknowledged in the spec).
Fix sketch: weight 400 (or 600 where Emphasis is meant); rename the label.

#### MS-29. ThemeAccentSwatch: hover wash still fully over-drawn (2026-07-02 finding not fixed); keyboard-dead despite Focusable [P2] [S] [KNOWN(2026-07-02 render-theme review :490) + NEW keyboard part]
Control/File: `ThemeAccentSwatch` — src/Darkraise.Win32UI/Controls/ThemeSettings.cs:615–619, :596, :625–640
Spec §: window-shell.md ThemeSettings D2D notes ("hover = a lightness-shifted fill, active = a 2px `Foreground` ring"); design-system §6 (focus-visible), §10 (full keyboard operability).
Current:
```csharp
if (IsHovered && !IsActive)
    ctx.FillEllipse(cx - r, cy - r, r * 2, r * 2, ColorHelper.ShiftLightness(color, 0.10f));
float inset = IsActive ? 3f : 0f;
ctx.FillEllipse(cx - r + inset, cy - r + inset, (r - inset) * 2, (r - inset) * 2, color);  // inset=0 → repaints the same bounds
```
The hovered, non-active branch paints the lightened fill and then immediately over-draws it with the plain base color at identical bounds — hover feedback is still invisible (only the hand cursor changes). Additionally the swatch is `Focusable = true` but has no key handling (no base Space/Enter→`OnClick` mapping exists) and paints no focus-visible ring, so the accent grid is unusable and untraceable by keyboard.
Fix sketch: shrink the base fill (or skip it) when hovered; add `OnKeyDown` Space/Enter → `OnClick()`; §6 ring when `IsFocusVisible`. The active 2px `Foreground` ring (:622) is correct.

#### MS-30. Focus-visible rings absent across the category's interactive chrome [P2] [M] [NEW]
Control/File: `ModalDialog`/`Drawer` close X (painted, not focusable — ModalDialog.cs:392–430, Drawer.cs:282–305), `NavItem` (NavItem.cs — none), `ThemeSwitcher`, `ThemeAccentSwatch` (above)
Spec §: modals.md close-X focus-visible row ("1px `BorderFocus` + 3px accent halo … outside the `CellSm` hit rect"); §6/§10.
Current: the close buttons are hand-painted regions inside the modal's own paint — they are not controls, cannot be tabbed to, and have no focus-visible recipe; `VisualTreeRenderer` has no central ring pass (grep: none), so any control that doesn't paint its own ring has none. Within this category no control paints one.
Required: close X reachable via Tab inside the trap with the spec'd ring; nav items/swatches/switcher likewise.
Fix sketch: promote close X to a real focusable child (fixes hover-fade too, which is currently an instant repaint vs 90/140ms), or teach the modal to draw the ring when a virtual focus index sits on the X.

#### MS-31. Drawer anatomy: no rounded exposed corners, border on the docked edge, no Raise 3 shadow, no header/footer, no resize handle or width persistence [P2] [L] [NEW]
Control/File: `Drawer` — src/Darkraise.Win32UI/Controls/Drawer.cs:277–279, :41–43 (absences elsewhere)
Spec §: modals.md Drawer Anatomy/States/D2D ("`RadiusXl` on the two exposed corners only; the docked edge stays square and borderless"; "1px `Border` on the inner (exposed) edge, Raise 3 shadow cast toward the page"; header with Title + close X; optional pinned footer with `BorderSubtle` hairline; 5px resize handle, 280px–60% drag, hover 2px `BorderHover`, drag 2px `Primary`, width persisted; busy = skeleton rows).
Current:
```csharp
ctx.FillRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.SurfaceRaised);
ctx.DrawRectangle(sheet.X, sheet.Y, sheet.Width, sheet.Height, Tokens.Border, 1f);   // 4-sided border, square corners
```
No mixed-corner path, no shadow, no `Title`/header (only the floating close X), no footer slot, no resize handle, no persistence, no busy state. `Extent` is settable but fixed per instance.
Fix sketch: mixed-corner path geometry (two rounded, two square — per D2D note), inner-edge-only border, Raise 3 shadow layer, `Title`/`Footer` properties mirroring ModalDialog, a 5px hit-zone resize band with live tracking.

#### MS-32. Sheet: no grab handle, no drag-resize/drag-to-dismiss, no top-corner rounding, wrong tempo [P2] [L] [NEW]
Control/File: `Sheet` — src/Darkraise.Win32UI/Controls/Drawer.cs:406–413
Spec §: modals.md Sheet Anatomy/Motion ("Grab handle — a 36×4px pill … always shown"; drag between 240px and 90%; drag-to-dismiss below 60% or with downward velocity, 150ms spring-back; enter 320ms / exit ~190ms; `RadiusXl` top corners; Raise 3 upward shadow); catalog fold note (bottom Drawer IS a Sheet — but the spec still requires the handle/drag on the bottom-docked form).
Current: `class Sheet : Drawer { Side = Bottom; Extent = 480; }` — inherits every Drawer gap (MS-31) plus: no handle, no drag machinery, drawer tempo 250/200 instead of 320/190. Standard 480 default matches; Compact/Tall exist only as manual `Extent` values.
Fix sketch: implement handle + drag on `Drawer` gated to bottom-dock (aligns with the catalog's fold direction), override durations in `Sheet`.

#### MS-33. TrayIcon: spec'd default behaviors not built in — left-click restore, double-click default item, keyboard version negotiation, DPI regeneration [P3] [M] [NEW]
Control/File: `TrayIcon` — src/Darkraise.Win32UI/Controls/TrayIcon.cs:235–256, :160–171
Spec §: window-shell.md TrayIcon States ("Left-click restores or focuses the main window; double-click runs the menu's **default item**"), Anatomy (menu "First (default) item in Emphasis weight (600); it is what double-click triggers"), D2D notes ("regenerated on DPI change"), Keyboard (shell keyboard access).
Current: correct core — message-only window (`HWND_MESSAGE`, :32–40), UI-thread callbacks, `TaskbarCreated` re-add (:258–263), tooltip via `NIF_TIP` (128 cap), balloons via `NIF_INFO` (+ themed Banner alternative), `ContextMenu.Show` on right-click. Gaps: `LeftClick`/`DoubleClick` are bare events — no default restore/focus of `Window.MainWindow`, no menu default-item concept (ContextMenu has no bold-default AP I) so double-click can't "run the default item"; no `NIM_SETVERSION`/`NOTIFYICON_VERSION_4` negotiation, so keyboard select (NIN_KEYSELECT) and WM_CONTEXTMENU behavior rely on legacy synthesis; icon rasterized once at `SM_CXSMICON` with no re-rasterize on DPI change (manual `Refresh()` only); no dot-badge composition helper.
Fix sketch: default handlers when events unsubscribed (`MainWindow?.Activate()`); `ContextMenu.DefaultItem` + emphasis paint; send `NIM_SETVERSION(4)` after add; listen for `WM_DPICHANGED`-equivalent (e.g. `WM_SETTINGCHANGE`/display change) to re-rasterize.

#### MS-34. WindowChrome variants: no Tool preset and no achievable Borderless host [P3] [M] [NEW]
Control/File: `WindowChrome`/`Window` — src/Darkraise.Win32UI/Controls/WindowChrome.cs (no presets), Window.cs:339–354
Spec §: window-shell.md Window chrome Variants (Standard / Accent / **Tool window** 32px no-max / **Borderless host** — painted 1px `Border`, `RadiusXl`, Raise 3, expressive enter).
Current: the knobs exist (`TitleBarHeight`, `CornerRadius`, `BorderThickness`, `Shadow`) but there are no named presets, and `Window.GetWindowStyle()` hardcodes `WS_CAPTION | WS_SYSMENU` with no override seam, so a frameless borderless host cannot be built on `Window` today (overlay windows use separate `NativeWindow` classes).
Fix sketch: `WindowChrome.Tool()` / `Borderless()` factory presets; make the style computation virtual or chrome-driven.

#### MS-35. WindowTitleBar content-slot contract unimplemented: 80px drag minimum, window-centered search, inactive foreground drop, middle-truncation [P3] [M] [NEW]
Control/File: `WindowTitleBar` — src/Darkraise.Win32UI/Controls/WindowTitleBar.cs:282–336, :220–247
Spec §: window-shell.md WindowTitleBar Anatomy/States/Content ("Layout must preserve a contiguous grab area of at least 2 × `CellLg` (80px) … content collapses before the drag region does"; "a search field is centered **in the window** (not in the leftover gap)"; inactive drops all slot foregrounds one level; title middle-truncates, "• " unsaved marker).
Current: the content slot simply fills the leftover gap (`contentW = rightEdge - contentX`, :332) with no drag-region floor and no centering mode; window-inactive changes only the caption title/buttons — hosted slot content keeps its colors (only accent captions get `AccentContentForeground` consultation, :204–205); title hard-clips (no ellipsis/middle truncation, :234–246); title gap uses `SpacingMd` where spec says `SpacingSm` after the icon (:229–232). Hit-test-through for non-interactive children (`IsInteractiveInChrome`, Window.cs:1034–1055) is a good match for the spec's drag rule as far as it goes.
Fix sketch: slot alignment enum (Start/CenterWindow/End) + min-drag reservation in `ArrangeChildren`; propagate `WindowActive` to slot content via a foreground-level modifier; DirectWrite trimming for the title (the §13.3 [gap] trimming sign is wired but uncalled — this is a consumer).

#### MS-36. Voice (§9) violations in demos: bare "OK" confirms and destructive OK/Cancel presets [P3] [S] [NEW]
Control/File: samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs:788, WindowDialogDemos.cs:81, :91, :94
Spec §: design-system §9 ("dialogs' confirm button restates the verb … never 'OK'"); modals.md AlertDialog copy; WindowDialog Do/Don't (presets are the fallback).
Current: `BuildVariantDialog` gives every semantic ModalDialog — including "Delete this item?" (Destructive) — a confirm button labeled `"OK"` (:788). WindowDialogDemos raises "Delete item?" via `DialogButtons.OKCancel` (:81 — a destructive confirm on an OK preset, exactly the anti-pattern), plus a dialog titled literally `"OK"` (:91) and a bare "Confirm" title (:94). Counter-examples in the same file are correct ("Delete workspace?"/"Delete workspace", "Save changes"). ThemedDialogs' preset defaults ("Information", "Confirm", OK/YesNo) match its spec section, which explicitly tells real apps to pass verb-named copy — no code change needed there.
Fix sketch: demo copy pass — verb-named confirms; destructive examples route through the AlertDialog demo.

#### MS-37. KNOWN token-discipline sites in this category (confirm/carry-over) [P3] [S] [KNOWN(2026-07-08 audit)]
Control/File & status:
- Window.cs:456 — light accent-caption blend toward raw `new Color(255, 255, 255)` — still present (KNOWN :40).
- FileBrowserView.cs:158/274/449 — `Icon.ColorOverride = Tokens.X` snapshots (stale after live theme switch) — still present (KNOWN :74; also 2026-07-02:482).
- FileBrowserView.cs:130 — `ItemHeight = 32` literal → `Cell` — still present (KNOWN :124).
- ModalDialog.cs:490 — raw weight `700` in measure — still present (KNOWN :110).
- ThemeSettings.cs:219/232/268 (now ~:229/:245/:251 after drift) — axis literals — still present (KNOWN :110).
Additionally NEW literals of the same class spotted: WindowDialog.cs:333–334 alpha literals 26/46; WindowChrome.cs:162/165 (0.10f/0.18f) and :182 `Darken(…, 0.18f)`; Drawer/ModalDialog radius literal `6f` on the ghost chip; ModalDialog Pad/HeaderH/FooterH ladder (20/56/60) not on the spacing scale (spec header/footer inset `SpacingLg` 16).
Fix sketch: subsumed by the §3.6 token work (MS-8) + DRUI020 analyzer rollout (design-system §12 says it enforces at compile time — it evidently does not run yet on these files; flag to the analyzer owner).

### Demo/test gaps

**Demos** (samples/Darkraise.Win32UIDemo/Demos):
- `ModalDemos` covers ModalDialog variants/sizes-by-content, AlertDialog (hand-built recipe), Drawer all four sides, Sheet (508–652); `WindowDialogDemos` covers presets/variants/stacking; `FileDialogDemos`, `TrayIconDemos`, `ThemeDemos` (ThemeSwitcher + ThemeSettings embed) exist.
- Missing: **StatusBar pattern demo** — no composition example anywhere in the demo app (grep: zero hits), despite being a catalogued pattern; no Tool-window / borderless chrome demo; no `TintedCaption`-reserved example (the auto-tint in MS-9 means the demos can't show a semantic dialog with a neutral caption at all); no Drawer-resize or Sheet-drag demo (features absent, MS-31/32); no WindowTitleBar search/tab-strip slot variants demo.
- Voice fixes per MS-36.

**Tests** (tests/Darkraise.Tests/Win32UI):
- Present and relevant: `WindowDialogTests`, `DialogLayoutTests`, `DrawerAnimationTests`, `WindowDisposalTests`, `WindowLifetimeTests` (ShutdownMode), `WindowDisabledDimTests`, `WindowChromeResolverTests`, `WindowThemeAxisTests`, `TitleBarContentTests`, `FileBrowserLogicTests`, `FileBrowserViewTests`, `ThemeSettings*` (visibility/tests), `ThemeToken/Propagation/Manager/State/Persistence/Bootstrap`.
- Gaps: no ModalDialog animation-duration/scale tests pinning the §7 values (seams `SetAnimProgressForTests` exist); no focus-trap or Esc-hierarchy tests (features missing — add with MS-1/2); no SystemCaptionButton state-recipe tests beyond chrome resolvers; no TrayIcon tests (shell-bound — at least the pure `InfoFlag`/`BannerVariant` mapping and TaskbarCreated re-add flag could be seamed); no ThemeSwitcher keyboard/tooltip tests; no file-dialog overwrite-confirmation test (add with MS-23); no test that `Sheet` uses the 320ms tempo (currently it wouldn't pass — MS-7).

---

## Section I — Containers + layout — findings

### Coverage note

Reviewed (working-tree specs, 2026-07-10): design-system.md §3/§5/§6/§7/§13 (all 8 subsections), design/containers.md, design/layout.md, controls-catalog.md rows. Code read in full: `Controls/Card.cs`, `Collapsible.cs`, `Accordion.cs`, `Carousel.cs`, `Resizable.cs` + `ResizableHandle.cs`, `Divider.cs`, `Panel.cs`, `Border.cs`, `Label.cs`, `SpacerControl.cs`, `DockPane.cs` + `DockPaneResizeGrip.cs` + `DockPaneTrigger.cs`, `ScrollViewer.cs` (key sections) + `Scrolling/ScrollbarPainter.cs` + `Scrolling/SmoothScroller.cs`, `LayoutPrimitives/{Box,Stack,Inline,Center,Grid,GridPanel,DockPanel,WrapPanel,UniformGrid}.cs`, `Layout/{StackLayout,DockLayout,GridLayout,FlowLayout,UniformGridLayout}.cs`, plus `Theming/{ThemeTokens,DensityMetrics,ElevationRamps,FontSize,ThemeColor}.cs` and `Builder/View.cs` factories. Prior reviews greped for overlaps: 2026-07-02-render-theme-review.md, 2026-07-08-theme-token-discipline-audit.md, 2026-07-10-universal-token-model-design.md.

**Contract-[gap] spot-confirmations (2026-07-10, current file:line):**
- **Panel clip is one all-or-nothing bool** — `Panel.ComputeBoxStyle` sets `ClipChildren = ClipsContent` (Panel.cs:148) where `protected virtual bool ClipsContent => false` (Panel.cs:158). No `Overflow{Visible,Hidden,Scroll}` property, no ink-vs-layout split, and because the knob is `protected virtual`, app code cannot opt a Panel instance into clipping at all. See CL-5.
- **No shrink / inert stubs** — `StackLayout.Arrange` places every child at its measured size with `free = Max(mainTotal - desiredMain, 0)` (StackLayout.cs:117), i.e. never compresses; `Stack.Wrap` is `public bool Wrap { get; set; }` with zero readers (Stack.cs:80, doc-commented as a no-op); `Grid.Responsive` is `public bool Responsive { get; set; } = true;` with zero readers (Grid.cs:78). See CL-6.
- **No universal Min/Max** — `rg MinWidth|MaxWidth|MinHeight|MaxHeight Controls/Control.cs` → zero hits; hug measure passes `int.MaxValue` (max-content) only (e.g. StackLayout.cs:43, Panel.cs:193).
- **DirectWrite ellipsis trimming wired but never called** — `SetTrimming` (Graphics/Direct2D/DWriteInterfaces.cs:163) and `CreateEllipsisTrimmingSign` (DWriteInterfaces.cs:575) exist only as COM vtable declarations; `rg "\.SetTrimming\(|\.CreateEllipsisTrimmingSign\("` across src → zero call sites. See CL-29.
- **No DesiredSize cache** — `StackLayout.Arrange` re-measures every child a second time inside arrange (StackLayout.cs:107 `measured[i] = child.MeasureOverride(avail)`), as do Grid.PerformLayout (Grid.cs:162), DockLayout.Arrange (DockLayout.cs:105), FlowLayout.Arrange (FlowLayout.cs:77); no cache/dirty-flag anywhere.

**FIXED since prior reviews (verified):**
- Divider unbounded-measure blank-page hazard (2026-07-02) — now falls back to 24px under `available >= int.MaxValue/2` (Divider.cs:41-42).
- Box.Spacing repaint-only (2026-07-02) — setter now calls `RequestHostLayout()` (Box.cs:114).
- Panel.BackgroundColor/Surface/ShowBorder bare auto-properties (2026-07-02) — all three now `InvalidateBoxStyle()` (Panel.cs:52, 70, 89).
- Panel theme-swap crossfade (2026-07-02, Panel.cs:126) — Panel no longer overrides `OnThemeChanged`.
- Stack/Grid/DockPanel/WrapPanel/UniformGrid/GridPanel `RebuildLayout` not propagating (2026-07-02) — all now `RequestHostLayout() + Invalidate()` (Stack.cs:86-91, Grid.cs:59-73, DockPanel.cs:26-27, WrapPanel.cs:58-63, UniformGrid.cs:77-81, GridPanel.cs:45-49).
- StackLayout/FlowLayout discarding the Arrange bounds origin (2026-07-02) — both now offset by `bounds.X/bounds.Y` (StackLayout.cs:78-81, FlowLayout.cs:88-89).
- DockPane.Extent bare auto-property / grip order-dependence (2026-07-02) — setter now runs `UpdateGrip() + RequestHostLayout()` (DockPane.cs:133-145).

---

### Findings

#### CL-1. Box.Accent resolves to neutral Surface2, not the §3.4 Primary-14% treatment [P1] [S] [KNOWN(2026-07-10 universal-token review)]
Control/File: Box — src/Darkraise.Win32UI/Controls/LayoutPrimitives/Box.cs:130
Spec §: layout.md Box variants table (`Accent` = "`Primary` at 14% alpha (§3.4 subtle)"); design-system §3.4.
Current:
```csharp
BoxSurfaceVariant.Accent => SurfaceLevel.Surface2,
```
An "accent callout" renders as a neutral gray step — indistinguishable from a hover fill, and it never tracks the accent preset. The spec's companion rule ("`Accent` defaults to a `Primary` at 25% alpha hairline") is also absent — no accent-specific border logic exists.
Required: fill = `Primary.Base` composited at 14% alpha over the host surface (source-over, not a pre-blended lerp), default hairline `Primary` @ 25% alpha.
Fix sketch: Accent can't ride `SurfaceLevel`; special-case it in a Box `ComputeBoxStyle` override (translucent `Tokens.Primary.Base.WithAlpha(36)` background + `WithAlpha(64)` border when `Bordered`/default), re-resolved in `OnThemeChanged`.

#### CL-2. Box.ResolveSpacing ladder is 8/16/24/32 — off the §5 scale, Md == Density [P2] [S] [KNOWN(2026-07-10 universal-token review)]
Control/File: Box — src/Darkraise.Win32UI/Controls/LayoutPrimitives/Box.cs:163-173
Spec §: §5 (ladder 4/8/12/16/24); layout.md Box anatomy (`Sm` 8 · `Md` 12 · `Lg` 16 · `Xl` 24 · `Density` = ContainerPadding 16).
Current:
```csharp
BoxPadding.Sm => 8,
BoxPadding.Md => 16,
BoxPadding.Lg => 24,
BoxPadding.Xl => 32,
BoxPadding.Density => Tokens.ContainerPadding,
```
`Md` (16) duplicates `Density` (ContainerPadding 16), `Xl` (32) is off the scale entirely, and the literals ignore the existing `Tokens.SpacingSm/Md/Lg/Xl` tokens (DensityMetrics.cs:47-51 — which hold the correct 8/12/16/24 and scale with density).
Required: map presets to `Tokens.SpacingSm/Md/Lg/Xl`; only `Density` → `ContainerPadding`. Re-resolve all (not just Density) on theme change since spacing tokens scale with the density axis (Box.cs:193 currently re-resolves Density only).
Fix sketch: `ResolveSpacing` → token reads; extend the `OnThemeChanged` guard to every preset except `None`.

#### CL-3. Stack/Inline/Grid gap ladders are 4/8/16/24/32 with wrong defaults — the page-rhythm scale is systematically one step too wide [P1] [S] [NEW]
Control/File: Stack — src/Darkraise.Win32UI/Controls/LayoutPrimitives/Stack.cs:93-105 and :29; Inline — Inline.cs:11-19; Grid — Grid.cs:42, 179-189.
Spec §: layout.md rhythm ladder + Stack anatomy ("`Md` `SpacingMd` (12) … `Density` = `StackGap` (12) — **the default**"), Inline anatomy ("**default `Sm` (`SpacingSm`, 8)**"), Grid anatomy ("**default `Md` (`SpacingMd`, 12)**"); catalog Grid row lists a `Density` gap value.
Current:
```csharp
// Stack.cs:97-101 (Grid.cs:183-187 identical)
StackGap.Md => 16,
StackGap.Lg => 24,
StackGap.Xl => 32,
```
plus `private StackGap _gap = StackGap.Md;` (Stack.cs:29 → 16px default, spec: Density/12), Inline inherits that 16px default (spec: Sm/8), Grid `_gap = GridGap.Md` → 16 (spec: 12), and `GridGap` has no `Density` member (Grid.cs:31-39) though the catalog lists one. `Tokens.SpacingMd/Lg/Xl` (12/16/24) exist and are ignored.
Required: Md/Lg/Xl → 12/16/24 via tokens; Stack default `Density`; Inline default `Sm`; Grid default 12; add `GridGap.Density`.
Fix sketch: point `ResolveGap` at `Tokens.Spacing*`; change the three defaults; because gaps resolve at `BuildLayout()` time, also rebuild layouts on `OnThemeChanged` so density changes re-resolve (today `ResolveGap` is only read when Gap/Align/Justify change).

#### CL-4. The StackGap token itself is 8, spec says 12 [P2] [S] [NEW]
Control/File: theming — src/Darkraise.Win32UI/Theming/DensityMetrics.cs:68
Spec §: §5 "default stack gap (`StackGap`) 12"; layout.md "`SpacingMd` (12, = `StackGap`)".
Current:
```csharp
StackGap = 8,
```
Every `StackGap.Density` consumer (and Card's construction-time layout gap) gets 8 where the spec's default group gap is 12. Combined with CL-3 the intended default (12) is unreachable: explicit Md gives 16, Density gives 8.
Required: `StackGap = 12` (= SpacingMd), or define StackGap as an alias of SpacingMd.
Fix sketch: one-line DensityMetrics change + visual sweep of Density-gap consumers.

#### CL-5. Overflow contract: clip is a single all-or-nothing `protected virtual` bool — no per-container Overflow, no ink-vs-layout split [P1] [L] [KNOWN(design-system §13.2 [gap] — confirmed at current lines)]
Control/File: Panel — src/Darkraise.Win32UI/Controls/Panel.cs:148, 158
Spec §: §13.2 (Overflow property `Visible`/`Hidden`/`Scroll`, container's own ink escapes its own clip); §13.4.
Current:
```csharp
ClipChildren = ClipsContent,          // Panel.cs:148
protected virtual bool ClipsContent => false;   // Panel.cs:158
```
Consequences verified: (a) app code can't enable clipping on a Panel/Box instance (protected virtual — subclass-only); (b) containers default to no-clip so child Card shadows survive, meaning layout overflow silently bleeds (§13.2 "content is never left to bleed past a boundary silently" is unmet); (c) a container that does clip (Border, Carousel) clips everything including what would be its own ink.
Required: public per-container `Overflow` (Visible default / Hidden / Scroll delegating to ScrollViewer), clip to the padding box inset by the border, container's own shadow/halo drawn outside the clip.
Fix sketch: add `Overflow` on Panel mapping to `BoxStyle.ClipChildren`; renderer already clips to the inset padding box per §13.2 note; ink split needs `VisualTreeRenderer` to emit the container's shadow before pushing its child clip layer.

#### CL-6. No shrink anywhere; `Stack.Wrap` and `Grid.Responsive` are accepted-but-inert stubs [P1] [M] [KNOWN(design-system §13.5/§13.7 [gap] — confirmed)]
Control/File: StackLayout — src/Darkraise.Win32UI/Layout/StackLayout.cs:117 (`int free = Max(mainTotal - desiredMain, 0)` — overflow just runs past the edge); Stack — LayoutPrimitives/Stack.cs:80 (`public bool Wrap { get; set; }`, zero readers, XML-doc says "takes effect only when StackLayout grows wrap support"); Grid — LayoutPrimitives/Grid.cs:78 (`public bool Responsive { get; set; } = true;`, zero readers).
Spec §: §13.5 [gap] table row + "clipping is required regardless"; §13.7 (`Grid.Responsive` inert).
Current: matches the documented gap exactly — no manager compresses children; DockLayout lets the remainder go negative (DockLayout.cs:131 `remaining.Width - desired.Width` unclamped → overlap), Grid `Star` collapses to 0 (GridLayout.cs:127 `if (totalStarWeight > 0 && remaining > 0)`), FlowLayout wraps (the one that does).
Required: per the contract, honest `min-content`/`max-content` reporting + Min/Max clamps as the enabling fix; until then §13.2 clipping (CL-5) is the backstop — which is also missing, so overflow today paints over siblings.
Fix sketch: keep as known-limitations entries; note `Responsive` defaulting to `true` actively misleads (a reader assumes adaptive columns are on). Suggest defaulting it to `false` until implemented.

#### CL-7. Fill-type controls return `available` verbatim from Measure — unbounded measure overflows into negative layout (blank/garbled page) [P1] [M] [KNOWN(2026-07-02: FlowLayout.cs:62, UniformGridLayout) + NEW extension to Grid, ScrollViewer width, Resizable, DockPane, GridLayout Star]
Control/File + evidence:
- FlowLayout — Layout/FlowLayout.cs:62 `return new Size(available.Width, totalHeight);` (vertical branch same at :126 `available.Height`) — KNOWN, unfixed.
- UniformGridLayout — Layout/UniformGridLayout.cs:77 `return new Size(available.Width, totalH);` — KNOWN, unfixed.
- Grid — Controls/LayoutPrimitives/Grid.cs:121 `HasExplicitWidth ? Width : Math.Max(contentW, 0) + ep.Horizontal` where `contentW = available.Width - ep.Horizontal` — NEW.
- ScrollViewer — Controls/ScrollViewer.cs:441 `var w = HasExplicitWidth ? Width : available.Width;` — the HEIGHT branch has an unbounded guard (:444 `available.Height < int.MaxValue / 2 ? …`), the width branch has none — NEW.
- Resizable — Controls/Resizable.cs:257-259 returns `available` on both axes with no unbounded guard — NEW.
- DockPane — Controls/DockPane.cs:401 returns `available.Height`/`available.Width` on the cross axis — NEW.
- GridLayout with Star tracks — Layout/GridLayout.cs:127-134: star sizes = share of `available`; measured under `int.MaxValue` the float sum truncates via `(int)colWidths.Sum()` (GridLayout.cs:39) — float→int overflow is unspecified (typically `int.MinValue`) — NEW.
Spec §: §13.1 ("a control measured at unbounded size reports its content size", unbounded is a first-class state).
Current: any of these inside a horizontal Stack/Inline (or a WrapPanel/UniformGrid inside a horizontal ScrollViewer) reports ~`int.MaxValue`; StackLayout's `totalMain +=` accumulation wraps negative and every following sibling is flung offscreen — the same failure class the old Divider bug produced, and the same class Divider now guards against.
Required: each fill-type Measure clamps like Divider/ScrollViewer-height do: `available < int.MaxValue/2 ? available : <content-derived fallback>`.
Fix sketch: copy the Divider guard (Divider.cs:41-42) into the six sites; for Grid/Flow/UniformGrid the fallback is the content extent already being computed; add a StackLayout debug assert that a child's desired size is < int.MaxValue/2 to catch future offenders.

#### CL-8. Safe-alignment fallback absent — Center/End alignment of an oversized child clips its leading edge [P2] [S] [KNOWN(§13.6 [gap] — confirmed absent)]
Control/File: StackLayout — src/Darkraise.Win32UI/Layout/StackLayout.cs:162-171
Spec §: §13.6 "Safe alignment … fall back to `Start` so only the trailing edge is lost".
Current:
```csharp
StackAlign.Center => crossStart + … + (crossExtent - childCrossSize) / 2,
StackAlign.End    => crossStart + … + (crossExtent - childCrossSize),
```
When `childCrossSize > crossExtent` both offsets go negative — the child is placed before the container start and its leading edge is unreachable. Main-axis `Justify` is correct (free space clamped ≥ 0 at :117 collapses it to Start).
Required: clamp the cross offset to ≥ `crossStart + margin` (Start) when the child is larger than the extent.
Fix sketch: `childCrossOffset = Math.Max(childCrossOffset, crossStart + leadMargin);` — one clamp for Center/End.

#### CL-9. Card has no interactive/selectable capability and none of the spec anatomy (header/footer/media) [P2] [L] [NEW]
Control/File: Card — src/Darkraise.Win32UI/Controls/Card.cs (whole file, 124 lines)
Spec §: containers.md Card — variants (static/interactive/selectable/media/semantic-border), states table (hover-raise = border→BorderHover + shadow-opacity Raise1→Raise2; pressed Surface2; focus ring; Selected = `SelectionFill` + 1px Primary border; disabled; busy), anatomy (header Title 16/600 + description + trailing action; footer with full-bleed hairline; media slot clipped to top corners), min width 200px.
Current: Card is `Panel` + Raised surface + border + RadiusLg + shadow + StackLayout (Card.cs:13-21). Semantic `BorderVariant` exists (:31). There is no `IsInteractive`/`IsSelectable`, no pointer/focus/keyboard handling, no hover-raise, no `SelectionFill` recipe, no header/footer/media API, no min-width enforcement, no busy/disabled handling.
Required: per spec — at minimum the interactive/selectable state matrix (Enter/Space activation, focus ring) and the SelectionFill selected recipe; header/footer/media slots per anatomy.
Fix sketch: staged — (1) `Selectable`/`Interactive` flags + §6 states on the existing box (border/shadow-opacity animation only); (2) header/footer composition helpers on `CardBuilder`; (3) media slot = top-corner path clip.

#### CL-10. Card shadow is CardElevationMedium (0 3 8 + 0 1 3), not Raise 1 (0 1 2) [P2] [S] [KNOWN(2026-07-10 review T3 — vestigial elevation tokens)]
Control/File: Card — src/Darkraise.Win32UI/Controls/Card.cs:72; Theming/ElevationRamps.cs:43-47 (light), :68-72 (dark)
Spec §: §5 elevation ramp (Raise 1 = `0 1px 2px rgba(0,0,0,.28)` dark / `rgba(16,24,40,.06)` light — cards); containers.md "only Card casts a shadow (Raise 1)".
Current:
```csharp
return baseStyle with { Radius = new CornerRadius(Tokens.RadiusLg), Shadows = Tokens.CardElevationMedium };
```
where dark `_darkCardMedium = [0 3 8 -2 @120α, 0 1 3 -1 @90α]`. The existing `CardElevationLow` (`0 1 2 0` @102α dark / @18α light, ElevationRamps.cs:39/67) is byte-close to Raise 1 but unused by Card.
Required: Card rest shadow = Raise 1 values; the Raise1→Raise2 opacity ramp reserved for interactive hover (CL-9).
Fix sketch: point Card at `CardElevationLow` (or rename ramps to `Raise1/2/3` per the T3 relabel and map Card→Raise1).

#### CL-11. Card density metrics frozen at construction — Padding/gap don't track the density axis [P3] [S] [NEW]
Control/File: Card — src/Darkraise.Win32UI/Controls/Card.cs:19-20, 75-81
Spec §: §3.6 density axis ("spacing, control heights, input/button padding" ride density); §5.
Current:
```csharp
Padding = new Padding(Tokens.ContainerPadding);
Layout = new StackLayout(Orientation.Vertical, Tokens.StackGap);
```
read once in the ctor; `OnThemeChanged` (:75) re-resolves only the border variant. `ContainerPadding`/`StackGap` scale with density (DensityMetrics.cs:112/114), so a density switch leaves every existing Card at stale padding/gap. Box handles the same problem correctly for its `Density` preset (Box.cs:193-194).
Required: re-resolve padding + layout gap in `OnThemeChanged` (unless caller-overridden).
Fix sketch: mirror Box's OnThemeChanged pattern; rebuild the StackLayout with the new gap.

#### CL-12. Collapsible/Accordion headers implement no §6 states and no keyboard — not focusable at all [P1] [M] [NEW]
Control/File: Collapsible — src/Darkraise.Win32UI/Controls/Collapsible.cs:209-223 (only `OnMouseMove` cursor + `OnMouseDown` toggle; no `Focusable`, no `OnKeyDown`, no hover fill); Accordion — Accordion.cs (no keyboard code).
Spec §: containers.md Collapsible states (hover = one visible surface step + chevron→Foreground 90/140ms; pressed one further step; focus-visible ring on the header row; disabled 45%) and keyboard ("Header is a single tab stop. Enter/Space toggles"); Accordion keyboard (headers are tab stops, Up/Down wrapping, Home/End); §6 ("a control that skips a state is a bug"); §10.
Current: header rows give zero visual feedback on hover/press (hand cursor only, Collapsible.cs:212), cannot receive focus, and cannot be toggled from the keyboard. Disabled state is likewise absent.
Required: full header state matrix + keyboard per spec.
Fix sketch: make the header strip a focusable region (or promote it to an internal header child control), paint hover/press fills in `OnPaintContent` behind the title, add `OnKeyDown` Enter/Space; Accordion adds arrow-key traversal over its panes' headers.

#### CL-13. Unfold durations wrong: 200ms both directions, ease-out on close [P2] [S] [NEW]
Control/File: Collapsible — src/Darkraise.Win32UI/Controls/Collapsible.cs:18, 228-229, 255-259
Spec §: §7 Unfold — container disclosures open 180ms ease-out, close ~110ms (60% exit, "no container closes at 120ms"); exits accelerate (ease-in).
Current:
```csharp
private const float AnimDurationMs = 200f;
…
_openFraction = _animStart + (_animTarget - _animStart) * CubicEaseOut(t);
```
One constant drives both directions and the close runs the entrance easing (decelerating exit). The chevron sync itself is correct (`rotationDeg: _openFraction * 90f`, :205), as is the clip-only-while-animating rule (:169) and scheduler unregistration at settle (:238).
Required: open 180ms ease-out / close ~110ms ease-in; durations from a named motion constant, not a control literal.
Fix sketch: two durations selected by `_animTarget`, ease-in curve for the close; lift 180/110 into shared motion constants (Toast/Alert/tree-expand need the same pair).

#### CL-14. Collapsible header metrics off token: const 32 header, literal chevron inset, no Compact, Title setter inert, closed pane measures width 0 [P3] [S] [KNOWN(2026-07-08 audit: Collapsible.cs:17 frozen 32→Cell) + NEW remainder]
Control/File: Collapsible — src/Darkraise.Win32UI/Controls/Collapsible.cs:17 (`private const int HeaderHeight = 32;`), :28 (`public string Title { get; set; } = "";` — no Invalidate), :185-196 (label drawn at `contentArea.X` with no `SpacingSm` leading pad; chevron right inset literal `4` vs spec `SpacingSm` 8; label width literal `- 20`), :140-162 (MeasureOverride returns `contentW` = content width only — a closed pane measures width 0 and the Title never contributes to measure).
Spec §: containers.md Collapsible anatomy (header `Cell` 32 — must track density; label leading pad SpacingSm; chevron trailing SpacingSm; Compact `CellSm` 24 variant); §13.1 (hug = content size — the header/title is content too).
Current: works at default density only; runtime `Title` change doesn't repaint; in a hug-width context (horizontal stack, Align.Start) a closed Collapsible collapses to 0×32 and the header disappears.
Required: `Tokens.Cell` header height, token paddings, title measured into MeasureOverride width, Title setter invalidates (+ relayout), Compact variant.
Fix sketch: swap constants for tokens; include `Renderer.MeasureText(Title …)` + chevron + paddings in the measured width floor.

#### CL-15. Accordion: 4px pane gaps with no hairline separators, no Contained/Plain presentation, headers 32 not CellLg 40 [P2] [M] [NEW — supersedes KNOWN(2026-07-08 audit: Accordion.cs:16 gap literal 4→Xs); the new spec wants gap 0, not Xs]
Control/File: Accordion — src/Darkraise.Win32UI/Controls/Accordion.cs:13-17, 37-44
Spec §: containers.md Accordion anatomy ("Panes are flush — pane gap 0; separation is a 1px `BorderSubtle` hairline between panes"), variants (Contained = 1px Border box + RadiusLg default; Plain = hairlines incl. above first/below last; Compact = Cell 32 headers), pane header `CellLg` 40 + `SpacingMd` horizontal padding, empty-group state.
Current:
```csharp
Layout = new StackLayout(Orientation.Vertical, 4);
```
Panes are gapped Collapsibles (32px headers) with no hairlines, no outer border/radius, no variants, no disabled group, no empty state. What ships is closest to the spec's Compact accordion minus separators.
Required: gap 0 + painted `BorderSubtle` hairlines; `Contained` (default) border+RadiusLg with first/last hover fills clipped to the corners; default header CellLg.
Fix sketch: paint hairlines in `OnPaintContent` between child bounds (pixel-snapped); add `Contained` bool driving box style; parameterize Collapsible header height.

#### CL-16. Accordion.SingleExpansion wiring is order-dependent and bypassable [P3] [S] [NEW]
Control/File: Accordion — src/Darkraise.Win32UI/Controls/Accordion.cs:23, 45-51
Spec §: containers.md Accordion (Exclusive default behavior).
Current:
```csharp
public bool SingleExpansion { get; set; } = true;
…
if (SingleExpansion)
    pane.OpenChanged += _ => CoordinateSingleExpansion(pane);
```
The subscription is decided at `AddPane` time: setting `SingleExpansion = false` after panes are added still closes siblings; setting it `true` after `Add`-ing raw Collapsibles (or panes added while it was false) never coordinates.
Required: exclusive behavior follows the current property value for all panes.
Fix sketch: always subscribe; check `SingleExpansion` inside `CoordinateSingleExpansion`.

#### CL-17. Carousel active dot is a width+position morph — the banned travelling pill [P1] [M] [NEW]
Control/File: Carousel — src/Darkraise.Win32UI/Controls/Carousel.cs:409-419 (`DotActivity` — "the outgoing dot shrinks exactly as the incoming one grows"), 432-449 (`ComputeDotRects` — every dot's width and x tween per frame), 554 (`Color.Lerp(restColor, Tokens.Primary.Base, a)` rides the same activity).
Spec §: containers.md Carousel Motion ("The active-dot pill cross-fades in place — the old dot's pill clears and the target dot's pill paints in over 90ms (§2), never travelling between dots"); §2 ("nothing slides between siblings"); task brief confirms the cross-fade rule is the normative one.
Current: during a transition the outgoing pill animates 20→8px while the incoming animates 8→20px and every dot to the right shifts x — geometry travels between siblings for the full 350ms slide duration.
Required: fixed dot geometry per state (active pill at its slot, inactive circles); on change, old pill clears / new pill paints in over a 90ms cross-fade (opacity/color only, no size/position tween).
Fix sketch: give each slot a fixed rect (active slot = pill width); animate only per-dot fill alpha over 90ms. NOTE: containers.md's own D2D note still says "The pill morph is a width+position tween" — a stale sentence contradicting its Motion section and §2; flag for the doc fix (see CL-24).

#### CL-18. Carousel dots are overlaid on the media with hardcoded scrim/white literals — spec places them below the viewport [P1] [M] [NEW]
Control/File: Carousel — src/Darkraise.Win32UI/Controls/Carousel.cs:428 (`y = contentArea.Height - DotSize - DotBottomMargin` — inside the viewport), :545 (`ctx.FillRoundedRect(…, new Color(0, 0, 0, 70))` scrim), :548-549 (`inactive = new Color(255,255,255,150); hovered = new Color(255,255,255,220);`).
Spec §: containers.md Carousel anatomy ("Dots: centered `SpacingMd` (12) below the viewport (**outside it — never over media**)"), Do/Don't ("Don't overlay dots on media (contrast is unownable)"), states (inactive = 6px `ForegroundSubtle`; hover `ForegroundMuted`; active 16×6 `Primary.Base`); §12 token discipline.
Current: dots painted over the slide with a black scrim pill to stay legible — exactly the pattern the spec bans; geometry is 8px dots / 20×8 pill / 6px gap (spec 6px / 16×6 / 8px); colors are literals that ignore theme and the `ForegroundSubtle/Muted` roles.
Required: dot row laid out below the clipped viewport (the control grows by dot-row height), token colors, no scrim.
Fix sketch: reserve `DotSize + SpacingMd` below the viewport in MeasureOverride/PerformLayout (slides fill `Height - dotRow`), drop the scrim + literals for tokens.

#### CL-19. Carousel arrows off-recipe: 28px scrim circles, no border, no pressed/focus/disabled recipe, hardcoded colors [P2] [M] [NEW]
Control/File: Carousel — src/Darkraise.Win32UI/Controls/Carousel.cs:372-373 (`ArrowSize = 28; ArrowInset = 8;`), 560-570 (`PaintArrow`: `bg = new Color(0,0,0,120/70)`, `fg = new Color(255,255,255,230/90)`, `FillEllipse` with no border).
Spec §: containers.md Carousel anatomy/states — arrows are `Cell` (32) circular buttons, `SurfaceOverlay` fill + 1px `Border` + 16px `Foreground` glyph, `SpacingMd` (12) from the edge; hover → `Surface3`; pressed glyph → `Primary.Base`; focus ring; disabled = 45% opacity button.
Current: 28px, inset 8, translucent black plates with white glyphs in both themes; hover darkens the plate; no pressed state, no focus-visible, disabled keeps the plate and dims only the glyph to white@90.
Required: token recipe above (solid overlay chrome, not ghost scrim).
Fix sketch: size from `Tokens.Cell`, inset `Tokens.SpacingMd`, fill `Tokens.SurfaceOverlay` + `Tokens.Border` ring + `Tokens.Foreground` glyph; add pressed/disabled paths; focus once CL-20 gives the control a focus story.

#### CL-20. Carousel has no keyboard support [P2] [S] [NEW]
Control/File: Carousel — src/Darkraise.Win32UI/Controls/Carousel.cs (no `Focusable`, no `OnKeyDown` anywhere in the file).
Spec §: containers.md Carousel keyboard ("one tab stop (the viewport); Left/Right navigate slides, Home/End jump to first/last"; focus ring per §6); §10 full keyboard operability.
Current: mouse-only.
Required: `Focusable = true`, Left/Right → `Prev()/Next()`, Home/End → `GoTo(0)/GoTo(count-1)`, viewport focus ring.
Fix sketch: standard `OnKeyDown` VK switch; reuse the §6 focus ring box-style path.

#### CL-21. Carousel slide duration 350ms (and one easing for slide+fade) vs §7's 240ms slide / 180ms fade [P3] [S] [NEW]
Control/File: Carousel — src/Darkraise.Win32UI/Controls/Carousel.cs:68 (`TransitionDuration … FromMilliseconds(350)`), 332-336 (one smoothstep `Eased` for both modes).
Spec §: containers.md Carousel motion (slide 240ms ease-in-out; fade 180ms); §7 ladder (no 350 step).
Current: default 350ms for both transition kinds.
Required: default 240ms for `Slide`, 180ms for `Fade` (per-mode), values from named motion constants.
Fix sketch: resolve the default duration from `Transition` when the caller hasn't set one.

#### CL-22. ScrollViewer is not focusable and has no keyboard scrolling [P1] [M] [NEW]
Control/File: ScrollViewer — src/Darkraise.Win32UI/Controls/ScrollViewer.cs (`rg OnKeyDown|Focusable` → zero hits; only Shift+wheel exists, :143).
Spec §: §13.4 + containers.md ScrollViewer keyboard ("With viewport focus: Up/Down arrow = one line (`Cell` 32), PageUp/PageDown = viewport minus one line, Home/End = extents, Shift+wheel = horizontal"; "The ScrollViewer itself takes keyboard focus as one stop"); §10.
Current: wheel/drag/stepper only. Keyboard users cannot scroll any plain scroll region (DataGrid/ListBox/CodeDisplay have their own keys; a content page does not). Also `LineScrollAmount = 48` (:81) vs the spec's one-line = `Cell` 32.
Required: focusable viewport + the key map above; line height from `Tokens.Cell`.
Fix sketch: `Focusable = true`, `OnKeyDown` driving `_vScroller/_hScroller` via the existing `ScrollByPixels`; §6 focus ring on the viewport.

#### CL-23. ScrollbarPainter recipe drift: thumb is a ForegroundMuted↔Primary lerp (not Primary @ 35/60/80/solid), track chrome Surface2+Border (not SurfaceSunken+BorderSubtle), 14px strip (not 12), 8px stepper glyphs (not 12), no press-hold repeat, 120ms symmetric fade [P2] [M] [NEW]
Control/File: ScrollbarPainter — src/Darkraise.Win32UI/Controls/Scrolling/ScrollbarPainter.cs:
```csharp
:20  public const int StripWidth = 14;                       // spec: SpacingMd 12 band
:27  private const float ArrowSize = 8f;                      // spec: 12px chevrons
:28  private const float HoverFadeMs = 120f;                  // spec: 90ms in / 140ms out
:199 var panel = tokens.Surface2;                             // spec: SurfaceSunken
:202 var hairline = tokens.Border…                            // spec: BorderSubtle
:315 var idle = Color.Lerp(tokens.ForegroundMuted, tokens.Primary.Base, 0.30f);
:316 var active = Color.Lerp(tokens.ForegroundMuted, tokens.Primary.Base, 0.45f);
:319 byte alpha = IsDragging ? 255 : (byte)(150 + (220-150) * p);
```
Spec §: containers.md ScrollViewer anatomy/states — rest thumb `Primary.Base` @ 35% α; gutter hover 60%; thumb hover 80%; drag solid `Primary.Base`; expanded track `SurfaceSunken` + 1px `BorderSubtle`; steppers 12px `ForegroundMuted` glyphs; "Stepper pressed holds repeat-scroll"; chrome fade 90ms in / 140ms out.
Current: correct geometry (4→8px thumb thickening in place, 20px min, EdgeInset 2, stepper visibility rule `btn*2 + MinThumb + 8` ✓, thumb never hides while overflowing ✓) but the color model is a neutral-accent blend that never reaches solid Primary on drag (alpha 255 of a 45% blend), there is no distinct thumb-hover (80%) state, stepper clicks step once with no hold-repeat (`BeginDrag` returns a single `ButtonStep`, :114-119), and the strip/track/hairline/arrow constants differ from spec. The corner square for Both-mode expanded bars is also unpainted (ScrollViewer.cs:285-287 paints the two bars independently; spec: "corner … fills SurfaceSunken … never a hole").
Required: the spec recipe per state; 12px gutter (`SpacingMd`); repeat-scroll timer on stepper hold; 90/140 fade pair; corner square.
Fix sketch: replace `ThumbColor` with `Primary.Base.WithAlpha({89,153,204,255})` per state (add a thumb-hover hit state), read strip width from tokens, add a WM_TIMER-style repeat in the ScrollViewer stepper path, paint the corner in `PaintScrollbars` after both tracks.

#### CL-24. Spec-internal contradictions found while auditing (doc fixes, not code) [P2] [S] [NEW]
File: docs/win32ui/design/containers.md vs docs/win32ui/design-system.md.
1) **Gutter**: §13.4 "reserves the gutter so content lays out beside (not under) the bar" vs containers.md ScrollViewer "overlay-style — content runs underneath; no layout width is reserved" + Do/Don't "Don't reserve 12px of layout". Code implements §13.4: `ReserveScrollbarSpace = true` default with a second measure pass at `viewW - StripWidth` (ScrollViewer.cs:47, 506-529, 589-593); overlay is the opt-out. One of the two docs must yield (design-system wins by its own precedence rule).
2) **Panel clipping default**: containers.md Panel D2D notes "Panels default to clipping children" vs §13.2 "containers default to no-clip" and code `ClipsContent => false` (Panel.cs:158).
3) **Collapsible close duration**: containers.md "close 120ms ease-in (60% rule)" (also Accordion) vs §7 "close at ~110ms … no container closes at 120ms".
4) **Carousel pill**: containers.md D2D note "The pill morph is a width+position tween" vs its own Motion section + §2 cross-fade-in-place (see CL-17).
Required: align containers.md to design-system.md on all four.

#### CL-25. Divider: strokes `Border` not `BorderSubtle`, no block margins, no labeled/strong variants, inert Orientation setter, arranged-size read-back [P2] [M] [KNOWN(2026-07-02: Divider.cs:20 Border invisible on Surface2/overlay hosts) + NEW spec items; unbounded hazard FIXED]
Control/File: Divider — src/Darkraise.Win32UI/Controls/Divider.cs; ThemeRenderer — Graphics/ThemeRenderer.cs:128-129
Spec §: containers.md Divider (line = 1px `BorderSubtle`; horizontal `SpacingMd` 12 block margin; vertical `SpacingSm` 8 inline margin + bounded-height fallback; Labeled / Labeled-with-icon / Strong (= `Border`) variants).
Current:
```csharp
// ThemeRenderer.cs:129
ctx.DrawLine(x1, y1, x2, y2, Tokens.Border);
// Divider.cs:13
public Orientation Orientation { get; set; } = Orientation.Horizontal;   // no Invalidate/RequestHostLayout
// Divider.cs:44-45
? new Size(HasExplicitWidth ? Width : stretchW, Height > 0 ? Height : 1)
: new Size(Width > 0 ? Width : 1, HasExplicitHeight ? Height : stretchH);
```
Every divider renders at the Strong weight (and the 2026-07-02 dark-mode invisibility on Surface2/overlay hosts stands — a spec-compliant `BorderSubtle` would be even less visible there, so the host-aware fix matters); dividers measure 1px with zero margin, so consumers hand-space them; no label/icon/strong API; runtime Orientation change neither repaints nor relayouts; the cross-axis measure reads back the ARRANGED `Height`/`Width` (not `HasExplicit*`), so a once-stretched divider's size sticks. The vertical unbounded fallback (24px, :41-42) is FIXED and matches the spec's "fall back to a small finite length".
Required: `BorderSubtle` default + `Strong` step; margins per spec baked into MeasureOverride; labeled variants; setter invalidation; `HasExplicitHeight`-based cross measure.
Fix sketch: add `Strength`/`Label`/`Icon`/`LabelAlignment`; measure = line + margins (+ label); property setters call `RequestHostLayout()`.

#### CL-26. Spacer is hit-testable and accepts any pixel size (builder default 0) [P2] [S] [NEW]
Control/File: SpacerControl — src/Darkraise.Win32UI/Controls/SpacerControl.cs:10-20; Builder — src/Darkraise.Win32UI/Builder/View.cs:483
Spec §: layout.md Spacer ("It must be `IsHitTestVisible = false` so it can never swallow a click aimed at the gap"; "Allowed sizes are the token steps only"; "A size-0 Spacer is meaningless and must not appear").
Current:
```csharp
public SpacerControl(int size = 0) { _size = size; UsesBoxModel = true; }   // IsHitTestVisible stays true (Control.cs:251 default)
public static Control Spacer(int size = 0) => new SpacerControl(size);
```
Hit-test resolves to the DEEPEST hit-visible control (framework rule), so a Spacer between two buttons swallows the gap click that should fall through to the row. Size is a free int with a meaningless 0 default.
Required: `IsHitTestVisible = false` in the ctor; token-step size surface (enum or `Tokens.Spacing*` overload); no 0 default.
Fix sketch: one ctor line + a `View.Spacer(SpacingStep)` overload; keep the int ctor for compat but drop the default.

#### CL-27. Border default padding is 0 — spec default is SpacingMd (12) [P2] [S] [NEW]
Control/File: Border — src/Darkraise.Win32UI/Controls/Border.cs:20-23 (ctor sets nothing; `Padding` stays default 0)
Spec §: layout.md Border anatomy ("**Padding** — **default `SpacingMd` (12)**: a frame touching its content reads as an error. `Padding.None` is the explicit opt-out").
Current: a bare `new Border { Child = … }` renders the frame touching the content. Frame (1px `Tokens.Border`), radius (`RadiusLg`), and content clip are all correct (Border.cs:61-71).
Required: default `Padding = new Padding(Tokens.SpacingMd)`, re-resolved on theme change, with explicit zero for media clips.
Fix sketch: set in ctor + refresh in `OnThemeChanged` unless caller-overridden (track a `_paddingSet` flag).

#### CL-28. Label/type ramp: the §4 seven-step ramp does not exist — 4 font sizes (12/14/18/24), free-form FontWeight, magic-int HAlign [P2] [L] [NEW]
Control/File: Label — src/Darkraise.Win32UI/Controls/Label.cs:16-17 (`FontSize _fontSizeKind = FontSize.Md; int _fontWeight = 400;`), :81 (`public int HAlign` — raw int 0/1/2); FontSize enum — Theming/FontSize.cs:3-9 (`Sm, Md, Lg, Xl`); token values — Theming/DensityMetrics.cs:70-73 (`FontSizeSm 12, Md 14, Lg 18, Xl 24`).
Spec §: §4 (seven steps, each a size token — Caption 11 · Small 12 · **Body 13 default** · Emphasis 14 · Title 16 · Heading 20 · Display 28 — step fixes size AND weight; weight 500 banned); layout.md Label ("Free-form weight overrides are banned … a step change is the only way to get bold"; HAlign leading/center/trailing).
Current: the ramp cannot be expressed — 13 (Body), 16 (Title), 20 (Heading), 28 (Display) have no tokens; default body text renders at 14, not 13; `FontWeight` accepts any int including the banned 500; nothing couples weight to step. This is framework-wide (every control resolves `FontSizeSm/Md/Lg/Xl`), so it is the single biggest §4 divergence in the category.
Required: seven `FontSize*` step tokens + a Label step API that fixes size+weight pairs; typed HAlign enum.
Fix sketch: staged — add the seven tokens beside the legacy four, add `Label.Step` (Caption…Display) mapping to (token, weight), deprecate raw `FontWeight`; migrate controls per the token-model plan.

#### CL-29. Ellipsis truncation never happens — labels hard-clip; DirectWrite trimming declared but uncalled [P2] [M] [KNOWN(§13.3 [gap] — confirmed)]
Control/File: Label — src/Darkraise.Win32UI/Controls/Label.cs:119-131 (`ctx.DrawText(… contentArea.Width …)` — hard clip), :153 (`Math.Min((int)Math.Ceiling(tw) + 2, available.Width)` — measure caps to available, guaranteeing overflow clips); Direct2D — Graphics/Direct2D/DWriteInterfaces.cs:163 (`SetTrimming`), :575 (`CreateEllipsisTrimmingSign`) — declarations only, zero call sites in src.
Spec §: §13.3 (fixed-width labels default to ellipsis; truncated labels trim with `…`, never a hard cut); layout.md Label ("Non-wrapping labels that overflow truncate with an ellipsis (…) at the trailing edge — never a hard mid-glyph clip"); Card spec relies on it ("truncate with ellipsis at container width").
Current: every overflowing single-line Label (card titles, list metadata) cuts mid-glyph.
Required: wire `CreateEllipsisTrimmingSign` + `SetTrimming(DWRITE_TRIMMING{granularity=Character})` onto the text format used for non-wrapping bounded draws.
Fix sketch: extend `IDrawingContext.DrawText`/DWrite layout creation with a `trim` flag; Label passes it when `!Wrap && measured > box`.

#### CL-30. Box: filled variants aren't auto-bordered, no RadiusLg default when filled, children never clip to the rounded edge [P2] [M] [NEW]
Control/File: Box — src/Darkraise.Win32UI/Controls/LayoutPrimitives/Box.cs:119-135 (Variant setter touches only `Surface`), :50 (`_rounded = BoxRounded.None` regardless of variant); Panel.cs:148/158 (ClipChildren always false for Panel/Box).
Spec §: layout.md Box ("Rule of the hairline: **any Box with a fill is bordered** — `Muted` and `Card` variants default `Bordered` on with `Border`"; `Rounded` "`Lg` … default for filled boxes"; anatomy: "content clips to the rounded inner edge when a fill or border is present"; D2D: "Clip children to the rounded inner edge only when a radius > 0").
Current: `new Box { Variant = Muted }` renders an edgeless, square, non-clipping fill; square-cornered children poke past any radius the caller does set.
Required: setting a filled variant defaults `Bordered = true` + `Rounded = Lg` (unless caller already chose); enable child clip when radius > 0 and a fill/border is present.
Fix sketch: variant setter applies the two defaults via tracked "caller-set" flags; override `ClipsContent => CornerRadius > 0 && (fill|border)` on Box (interacts with CL-5's shadow caveat — Box never hosts shadows per its own spec, so clipping is safe).

#### CL-31. Center.MinHeight is still a dead property (and defaults None; catalog says Full) [P2] [S] [KNOWN(2026-07-02: Center.cs:68) — NOT fixed]
Control/File: Center — src/Darkraise.Win32UI/Controls/LayoutPrimitives/Center.cs:34 (`_minHeight = CenterMinHeight.None`), :65-76 (setter invalidates + relayouts but **nothing reads `_minHeight`**; no MeasureOverride in the class).
Spec §: layout.md Center anatomy ("`Full`/`Screen` — the Center expands to its parent's full bounds. Default for empty states: `Full`"); catalog ("MinHeight controls the vertical claim … default Full").
Current: Center inherits Panel's hug measure, so inside a Stack/ScrollViewer the child renders hugging the top — "center on parent" silently does nothing; the setter's `RequestHostLayout()` makes it look wired while remaining inert.
Required: `Full`/`Screen` return the offered height (with the CL-7 unbounded guard: fall back to content height under `int.MaxValue`); default per catalog.
Fix sketch: `MeasureOverride` → `_minHeight == None ? base : new Size(base.W, available.Height < int.MaxValue/2 ? available.Height : base.H)`.

#### CL-32. UniformGrid default spacing is 0×0 — spec default is 8×8 [P3] [S] [NEW]
Control/File: UniformGridLayout — src/Darkraise.Win32UI/Layout/UniformGridLayout.cs:20-21 (`public int HSpacing { get; set; }` / `VSpacing` — default 0, doc-comment "WPF's UniformGrid has none; defaults to 0"); UniformGrid control exposes them unchanged (LayoutPrimitives/UniformGrid.cs:53-75).
Spec §: layout.md UniformGrid anatomy ("Spacing is a per-axis pair on the token ladder, **default `SpacingSm` (8) × `SpacingSm` (8)**"). WrapPanel, for contrast, correctly defaults 8×8 (WrapPanel.cs:13-14).
Required: default both to `SpacingSm`.
Fix sketch: initialize in the `UniformGrid` control (leave the raw layout WPF-compatible).

#### CL-33. Resizable handle: hover uses the pressed recipe with a banned band fill; keyboard is a fixed 5% with no Shift/Home/End/reset; DockPane grip/trigger share the gaps [P2] [M] [NEW]
Control/File: ResizableHandle — src/Darkraise.Win32UI/Controls/ResizableHandle.cs:15 (`NudgeStep = 5f`), :108-113:
```csharp
bool active = IsPressed || _hover || IsFocusVisible;
if (active)
    ctx.FillRectangle(…, Tokens.Surface3);          // spec: "No band fill (a filled 8px bar reads as a scrollbar)"
var lineColor = active ? Tokens.Primary.Base : Tokens.Border;
```
DockPaneResizeGrip — DockPaneResizeGrip.cs:59-60 (`active = IsPressed || IsHovered || IsFocusVisible; dot = active ? Tokens.Primary.Base : …`); DockPaneTrigger — DockPaneTrigger.cs:17+42-46 (Focusable but no `OnKeyDown` — keyboard cannot toggle the pane).
Spec §: containers.md Resizable states (Hover: hairline → `BorderHover`, grip → `Foreground`, **no band fill**; Pressed/dragging only → `Primary.Base`; focus-visible = §6 ring + `BorderHover` hairline; at-limit holds accent — this part works) and keyboard ("Arrow keys … nudge 1% per press; Shift+arrow 10%; Home/End snap to min/max; Enter or double-click resets … over 150ms"); DockPane spec (grip recipe "hover → `BorderHover`, drag → `Primary.Base`"; collapsed tab hover/press per §6 + tab-stop activation).
Current: hover instantly shows the full accent treatment (accent must mean actively-dragging), the Surface3 band fill is the exact anti-pattern the spec calls out, keyboard is 5%/press with nothing else, no reset gesture, no disabled recipe (grip hidden / hairline `BorderSubtle`); the DockPane trigger can be focused but not operated by keyboard; hover/press fades (90/140ms) are absent — states snap.
Required: split hover (BorderHover/Foreground, no fill) from drag (Primary); 1%/10% nudges + Home/End + reset (150ms ease); Enter/Space on DockPaneTrigger.
Fix sketch: state-split in `OnPaintContent`; extend `OnKeyDown` (Shift via `GetKeyState`); `Resizable.ResetSplit(handleIndex)` animating via FrameScheduler; trigger `OnKeyDown` → toggle.

#### CL-34. GridPanel Star tracks: float truncation, remainders not sent to the trailing track, non-integer arrange accumulation [P3] [S] [NEW]
Control/File: GridLayout — src/Darkraise.Win32UI/Layout/GridLayout.cs:129-133 (`sizes[i] = remaining * (def.Value / totalStarWeight);` — float, no remainder policy), :64-69 (`float x = area.X + colWidths.Take(col).Sum(); … child.ArrangeOverride(new Rectangle((int)x, (int)y, (int)w, (int)h));` — truncation per child).
Spec §: layout.md GridPanel D2D notes ("Arrange at integer coordinates only … distribute `Star` track rounding remainders deterministically to the trailing track so column edges stay crisp").
Current: two equal Star columns in a 101px grid yield 50.5/50.5; children arrange at x=0 w=50 and x=50 w=50 (1px lost, edge between them float-dependent); hairlines drawn by hosted panes can land on half-pixel accumulated offsets and gray out.
Required: integerize track sizes once (floor each, add the remainder to the last Star track), accumulate positions in ints.
Fix sketch: post-pass in `CalculateSizes` rounding to int[] with trailing-track remainder.

#### CL-35. Reduced motion is not honored by any container animation [P2] [M] [NEW]
Control/File: Collapsible.cs (tween always runs when `CanAnimate()`, :125), Carousel.cs (:156-161), DockPane.cs (:240), ScrollbarPainter.cs (HoverFadeMs fade), SmoothScroller.cs (glide) — none consults the OS "Show animations" setting; `rg -i "reducedmotion|SPI_GETCLIENTAREAANIMATION" src/Darkraise.Win32UI` → no framework facility exists.
Spec §: §7 ("when the OS 'Show animations' setting is off, durations drop to 0 … except progress indicators"); each container spec repeats it (Collapsible "Reduced motion: snap, chevron included"; Carousel "instant slide swap"; DockPane "Reduced motion / zero duration: snap").
Current: all motion always plays.
Required: a shared `Motion.Reduced` flag (SystemParametersInfo `SPI_GETCLIENTAREAANIMATION`, refreshed on `WM_SETTINGCHANGE`) that zeroes these durations.
Fix sketch: one static in Theming/Graphics consulted where durations are read; containers already handle the zero-duration snap path (DockPane explicitly, Collapsible via `CanAnimate` fallback).

#### CL-36. §12's DRUI020 token-discipline analyzer is described as shipping but does not exist [P3] [S] [NEW]
Control/File: docs/win32ui/design-system.md §12 ("This is enforced at compile time by the `DRUI020` analyzer (in `Darkraise.Win32UI.Generators` …)"); `rg DRUI020 src/Darkraise.Win32UI.Generators/` → zero matches; no `[ThemeExempt]` attribute exists anywhere.
Current: the literal colors/durations/spacings catalogued above (Carousel dot/arrow literals, Collapsible 200ms/32px, Stack 16/24/32, ScrollbarPainter 14/120ms, Resizable 5%) all compile silently — consistent with the analyzer being aspirational.
Required: either build DRUI020 or phrase §12 as the intended mechanism ("will be enforced").
Fix sketch: doc wording now; analyzer as its own work item (it would have caught most of CL-2/3/13/14/18/19/21/23).

---

### Demo/test gaps

- **Tests present and healthy for scope**: BorderTests, BoxTests, CardBoxVariantTests, CarouselTests, CollapsibleTests, DockLayoutTests, DockPaneTests, FlowLayoutTests, GridLayoutTests, ResizableTests, ScrollViewerOverflowTests, ScrollViewerScrollbarTests, ScrollbarPainterTests, SmoothScrollerTests, StackLayoutTests, RetainedLayoutTests (tests/Darkraise.Tests/Win32UI/).
- **No test files at all**: UniformGrid/UniformGridLayout (`rg -l UniformGrid tests/…/Win32UI` → zero), Divider, SpacerControl, Label, Center, Grid (equal-column), GridPanel wrapper, WrapPanel wrapper, Inline, Panel (only indirectly via BoxModelRendererTests). The CL-7 overflow class and CL-8 alignment clamp are exactly the behaviors a UniformGrid/Grid/Center test file would pin.
- **Accordion** is only exercised inside CollapsibleTests.cs — no test for exclusive-mode coordination, the CL-16 order-dependence, or concurrent open/close reflow.
- **Demos**: containers and layout are well covered — ContainerDemos.cs (82 hits for scope controls), LayoutPrimitiveDemos.cs, PanelLayoutDemos.cs, BorderDemos.cs (samples/Darkraise.Win32UIDemo/Demos/). Not demoed: DockPane peek/resize appears only via PanelLayoutDemos (13 hits shared with Resizable/Divider) — no dedicated DockPane demo page showing CollapsedExtent + grip + bottom edge together; no Divider labeled/strong variants demo (they don't exist in code — CL-25); no reduced-motion or keyboard walkthrough anywhere (nothing to demo until CL-12/20/22/33 land).

---

## Section J — Data — findings

Category: DataGrid (all partials), TreeView (all partials), Chart (+ Charting/, ChartColors). Specs: docs/win32ui/design/data.md, design-system.md §3.4/3.5/3.6/4/5/6/7/10/13.6, controls-catalog rows 158–160. All paths relative to D:\Repositories\Personal\darkraise-framework.

### Coverage note

- Read in full: `src/Darkraise.Win32UI/Controls/DataGrid.cs`, `DataGrid.Selection.cs`, `DataGrid.SelectionColumn.cs`, `DataGrid.Editing.cs`, `DataGrid.CellHost.cs`, `DataGrid.HeaderHost.cs`, `DataGrid.ContextMenu.cs`, `DataGridColumn.cs`, `TreeView.cs`, `TreeView.Selection.cs`, `TreeView.DragDrop.cs`, `TreeView.Editing.cs`, `TreeView.Checkbox.cs`, `TreeView.Binding.cs`, `TreeView.Hosting.cs` (prune path), `Chart.cs`, `Charting/CartesianChartRenderer.cs`, `Charting/PieChartRenderer.cs`, `Charting/ChartLayoutEngine.cs`, `Theming/ChartColors.cs`, `Graphics/CheckGlyphPainter.cs`, `Builder/DataGridBuilder.cs`, relevant slices of `TextBox.cs`, `Theming/DensityMetrics.cs`, `Theming/ThemeManager.cs`.
- Verified intact (no finding): virtualization — DataGrid paints only viewport rows including custom-painted and hosted-control cells (`DataGrid.cs:405-408`), TreeView paints the flattened visible window (`TreeView.cs:221-233`) and prunes hosted controls (`TreeView.Hosting.cs:185-200`); shared `SmoothScroller` used by both (`DataGrid.cs:25`, `TreeView.cs:68`); DataGrid content corner clip (rounded `SetClipRoundedRect`, `DataGrid.cs:199-201`, tests `DataGridCornerClipTests`) — the 2026-06-14 fix holds for the content pass; descending sort icon exists and animates (`DataGrid.cs:553-578`, tests `DataGridSortIconTests`); ChartKind enum = {Line, Bar, Area, Scatter, Pie, Donut} with `Stacked`/`Horizontal` as bar-modifier booleans and no sparkline (`Chart.cs:19-27,128-151`) — matches catalog; TreeView leaf rows reserve the chevron slot (`TreeView.cs:277` unconditional); select-all header is tri-state (`DataGrid.SelectionColumn.cs:188-198`); combo/date editors anchor to the exact cell rect via `Popover.AnchorRect` (`DataGrid.Editing.cs:729,787`); pie sweeps from 12 o'clock (`PieChartRenderer.cs:14`); bar/stacked scales clamp to zero (`Chart.cs:702`); legend hidden at <2 series, always shown for pie (`Chart.cs:641`).
- FIXED items from prior audits: DataGrid checkbox checkmark now `Tokens.Primary.Foreground` (`DataGrid.Editing.cs:141`) [FIXED, was 2026-07-02 render review]; `CheckGlyphPainter` no longer discards check state when disabled and uses `Primary.Foreground` for the mark (`Graphics/CheckGlyphPainter.cs:30-38,52`) [FIXED, 2026-07-02]; TreeView hover-action chips now paint on selected rows (`TreeView.cs:295` passes `i == _hoveredIndex`, chip wash adapts via `isSelected`, `TreeView.cs:505`) [FIXED, 2026-07-02].
- Column resize: interactive column resizing exists in neither data.md nor the code (columns are fixed `Width`/`Flex` only, `DataGrid.cs:643-682`) — the "resize hit targets ≥24px" check is N/A; if resize is wanted it is a spec-first addition.
- `NodeExpanding` programmatic-expand gotcha: data.md describes lazy loading only behaviorally ("load lazily with the in-slot spinner"); it does NOT require `NodeExpanding` to fire on programmatic `IsExpanded` writes. Current behavior (fires only in `ToggleExpand`, `TreeView.cs:828-829`) is spec-silent — no finding, gotcha stands.
- Selection-column recent commits (d6922c4..): SelectionUnit pinned to Row at enable time (`DataGrid.SelectionColumn.cs:31-32`), glyph reflects selection, space toggles when the marker column is focused, select-all works. Model-level mismatch with the spec is D-3.

### Findings

#### D-1. Selected rows use pre-blended lerp, not the SelectionFill primitive (grid + tree) [P1] [M] [KNOWN(2026-07-08 token audit)]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs:163`; TreeView — `src/Darkraise.Win32UI/Controls/TreeView.cs:250-252`
Spec §: design-system §3.4/§3.6 (SelectionFill = `Primary.Base` @14% α=36, straight source-over, never a pre-blended lerp; hover/press paint the neutral step BENEATH the constant fill), data.md DataGrid/TreeView state tables.
Current:
- `private Color SelectionFill() => Enabled ? Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.28f) : Tokens.Surface3;` (DataGrid.Selection.cs:163)
- `IsFocused ? Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.20f) : Tokens.Surface3` (TreeView.cs:250-251)
Two different hand-rolled factors (0.28 vs 0.20), both pre-blended from `Surface3` (spec explicitly bans `lerp(surface, accent, …)` — accent presets and light/dark switches miss it). TreeView additionally drops the accent entirely when unfocused (recedes to flat `Surface3`) and when disabled (`Surface2`) — spec keeps SelectionFill constant regardless of focus.
Also part of this contract: hover on a selected row must deepen the neutral step beneath the fill; both controls instead suppress hover on selected rows entirely — `bool isHovered = i == _hoveredRow && !showRowSel;` (DataGrid.cs:417), `bool isHovered = i == _hoveredIndex && !isSelected;` (TreeView.cs:239).
Additionally the grid strokes a 1px `Tokens.Primary.Base` outline around every selected unit (DataGrid.Editing.cs:217,247-252) and rounds fills with `SelectionRadius = 4f` (DataGrid.Selection.cs:160) — data.md's selected-row recipe is fill + `Foreground` text only (an outline is spec'd solely for the focus-visible current row); "no data control invents its own current-item marker" (data.md intro).
Required: a theme-computed `Tokens.SelectionFill` (`Primary.Base` α=36 source-over) consumed by both; hover = host neutral step painted beneath it; fill constant across focus/enabled (disabled dims via the 45% content rule); outlines reserved for the focus-visible current row (`BorderFocus`).
Fix sketch: add `SelectionFill` to `ThemeTokens` computed in `ThemeManager.RebuildTokens`; in `DrawRows`/tree paint, when selected: first paint the hover/press neutral step if hovered, then fill the translucent SelectionFill over it; delete the two local formulas; restrict `DrawSelectionOutlines` to the focused unit.

#### D-2. TreeView multi-select paints only the primary node — other members show no selection [P1] [S] [NEW]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.cs:238`
Spec §: data.md TreeView states — "Selected | Pill = SelectionFill … multi-select paints every member"; variant "Multi-select tree".
Current: `bool isSelected = node == _selectedNode;` — the row fill and the `TreeViewItemContext.IsSelected` flag test only the primary. `TreeView.Selection.cs` maintains `_selected` (all members, `TreeNode.IsSelected` is set) but the paint path never reads it, so Ctrl/Shift ranges are invisible except the last-clicked row (drag still works because `BeginDrag` reads `_selected`, TreeView.DragDrop.cs:78).
Required: every member of `_selected` paints the selection pill; the primary/current node additionally gets the focus outline.
Fix sketch: `bool isSelected = node.IsSelected;` (or `_selected.Contains(node)`); keep `OnPaintForeground`'s outline on `_selectedNode`.

#### D-3. Selection column hijacks row selection as "checked" and suppresses SelectionFill — inverse of the spec model [P2] [L] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.SelectionColumn.cs:12-17,67`; `DataGrid.Editing.cs:192-193`
Spec §: data.md — "Do use the checkbox column for multi-row actions. Don't hijack row selection to mean 'checked'"; states "Row selected | SelectionFill full-row fill"; catalog row 158 — "tri-state checkbox column for multi-row selection … SelectionFill row selection … distinct from checkbox state". §6/§10 — current item must stay visible to keyboard users.
Current: the days-old feature couples them: the checkbox column "reflects and toggles row selection" (doc comment, SelectionColumn.cs:15-16) and `EffectiveShowSelectionHighlight => ShowSelectionHighlight && !_showSelectionColumn` (line 67) suppresses the row fill so "the checkbox is the sole indicator". With it enabled, `OnPaintForeground` returns early (`DataGrid.Editing.cs:192-193`), so the focused/current row has NO indicator at all — arrow keys and Space operate on an invisible cursor.
Also: column width `44` literal (SelectionColumn.cs:10) vs spec "fixed 32px (`Cell`) width"; the Row/Multiple pin happens only in the `ShowSelectionColumn` setter (lines 31-32) — a later `grid.SelectionUnit = Cell` silently breaks the checkbox column (`IsRowSelected` requires Row, DataGrid.Selection.cs:173).
Required: checkbox set distinct from row selection (checked set for bulk actions; SelectionFill continues to mark selected/current rows); 32px (`Tokens.Cell`) width; current-row focus outline never suppressed; pin enforced (reject/redirect unit changes while the marker column exists).
Fix sketch: back the column with its own checked set + events (or bind to a row-item bool), stop forcing `SelectionMode`/`SelectionUnit`, drop `EffectiveShowSelectionHighlight`; guard the `SelectionUnit` setter. Note this is an API-behavior change to code shipped days ago — decide direction (fix code vs amend spec) explicitly; the spec text is newer (2026-07-10 working tree) and explicit.

#### D-4. Chart palette still the old accent-ring scheme — §3.5 five-slot palette not implemented [P1] [M] [NEW; contains KNOWN(2026-07-02) Default-anchor bug]
Control/File: Chart — `src/Darkraise.Win32UI/Theming/ChartColors.cs:14-51`
Spec §: design-system §3.5 — `ChartColors[0..4]` = teal (slot 0 tracks Primary), indigo `#5B6EF0`, violet `#8B7CF6`, gold `#D2A828`, rose `#F06292`; "**No chart slot may equal a semantic hue value**" (blue/amber were replaced for exactly this); two hexes PROVISIONAL pending §10 contrast re-verify. data.md — "colors from ChartColors[0..4] in order".
Current: `Get(accent, mode)` walks a 17-entry accent ring from the active accent in steps of 3, shade 400/500. With the default Teal accent the five series resolve Teal, Blue, Purple, Rose, Amber — Blue and Amber are literally `Info`'s and `Warning`'s families (ThemeManager maps Info=blue 400/500, Warning=amber 400/500), violating the "no slot equals a semantic hue" rule the new spec was written to fix. Bonus KNOWN(2026-07-02): `AccentPreset.Default` → `IndexOf` = -1 → ring anchors at Red while the accent itself resolves Blue (line 37-39).
Required: slot 0 = live `Primary.Base`; slots 1–4 = the four fixed §3.5 hexes (single source in the theme, not per-call ring math); flag the two provisional hexes for the §10 contrast pass before sign-off.
Fix sketch: replace `ChartColors.Get` body with `[Tokens.Primary.Base, #5B6EF0, #8B7CF6, #D2A828, #F06292]` (theme-computed so accent switches restyle slot 0); delete the ring.

#### D-5. Chart is completely keyboard-inaccessible [P2] [L] [NEW]
Control/File: Chart — `src/Darkraise.Win32UI/Controls/Chart.cs:10-17` (constructor: no `Focusable = true`), no `OnKeyDown` anywhere in the file
Spec §: data.md Chart keyboard — Tab focuses the chart; Left/Right move the keyboard crosshair; Home/End; Ctrl+Left/Right cycle legend items, Space toggles; Esc hides tooltip; focus-visible §6 ring; keyboard crosshair renders like hover. §10 full keyboard operability.
Current: the control is not focusable and handles no keys; every hover affordance (crosshair, tooltip, slice pop, legend toggle) is mouse-only.
Required: focusable chart, §6 focus ring (ComputeBoxStyle `FocusRing`), keyboard crosshair state feeding the same `HoveredCategory`/tooltip path, legend cursor + Space toggle, Esc clears.
Fix sketch: `Focusable = true`; add a `_keyboardCategory`/`_keyboardLegend` pair in `OnKeyDown`, reuse `PaintHoverBand`/`PaintCrosshair`/tooltip by unifying "active category" = mouse-hover ?? keyboard.

#### D-6. DataGrid header: hover/pressed/sorted states missing; label ALL-CAPS (banned); wrong fill token [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:243,280-290,296`
Spec §: data.md header states table (rest `SurfaceHeader` + `ForegroundMuted`; hover → `Surface1` fill + `Foreground` label + ghost chevron `ForegroundSubtle`; pressed `Surface2`; sorted label+chevron `Foreground`); §4 "All UI copy is sentence case … ALL-CAPS is banned except Kbd"; content: "Headers are sentence case".
Current:
- Fill: `ctx.FillRoundedRectTopBottom(…, Tokens.Surface2, …)` (line 243) — always `Surface2`, never `SurfaceHeader`, no hover/pressed fill anywhere (`_headerHoverCol` only feeds custom painters/hosted controls).
- Label: `col.Header.ToUpperInvariant()` (line 280) forces ALL-CAPS, and stays `Tokens.ForegroundMuted` (281) in every state including sorted.
- Sort glyph color: `Tokens.ForegroundMuted` (296) even when sorted (spec: `Foreground`); no ghost chevron on hover.
Required: `SurfaceHeader` rest fill; hover `Surface1` + `Foreground` label + `ForegroundSubtle` ghost chevron; pressed `Surface2` instant; sorted label/chevron `Foreground`; sentence-case labels rendered verbatim.
Fix sketch: delete `.ToUpperInvariant()`; branch fill/label color on `_headerHoverCol`/pressed/`SortDirection` in `DrawHeader`.

#### D-7. DataGrid keyboard gaps: PageUp/Down, Ctrl+A, header sort access, Home/End semantics [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:1231-1292` (`OnKeyDown` switch)
Spec §: data.md keyboard — "PageUp/PageDown jump a viewport; Home/End go to first/last row; … Ctrl+A selects all; … Ctrl+Up moves focus into the header row where Left/Right pick a column and Enter/Space cycle sort"; §10.
Current: the switch handles F2/Enter, Space, arrows, Home/End, Tab only. No `0x21`/`0x22` (PageUp/Down), no Ctrl+A, no Ctrl+Up header mode — sorting is mouse-only (OnMouseDown header branch, lines 980-1057), a §10 operability violation. Home/End move to first/last COLUMN of the current row (Ctrl+Home/End for rows, lines 1267-1287) — spec says Home/End = first/last row. Space toggles the selection column only when `_focusCol` IS that column (1240-1241) — spec: "Space toggles the checkbox column on the current row" regardless of focused column. Enter commits an edit but does not move down, Tab-commit does not move right (Enter/Esc handled inside the editor; `TabToNextEditable` runs only outside editing, 1289-1291; grid `OnKeyDown` returns early while `_editing`, 1212-1213). Also "Tab focuses the grid as one stop" vs `WantsTabKey => … || _focusRow >= 0` (DataGrid.Editing.cs:451) which swallows Tab for cell traversal whenever a cell is focused.
Required: viewport paging, Ctrl+A (Multiple mode), keyboard sort (Ctrl+Up header mode or equivalent), row-based Home/End, Space-anywhere checkbox toggle, Enter-commit-moves-down / Tab-commit-moves-right.
Fix sketch: extend the switch; page = `DataAreaHeight / RowHeight` rows; add a header-focus mode flag; post-commit `MoveFocus(1,0)` / `TabToNextEditable` from the editor's Submitted path.

#### D-8. Inline editors don't follow the editor recipe (CellSm height, inset, BorderFocus, SurfaceRaised) [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:384,407`; TreeView rename — `src/Darkraise.Win32UI/Controls/TreeView.Editing.cs:40,60`; host visuals `src/Darkraise.Win32UI/Controls/TextBox.cs:273-275` (`WS_BORDER`), `TextBox.cs:368-380` (`WM_CTLCOLOREDIT` bg = `Tokens.Background`), `TextBox.cs:973` (`DarkMode_CFD`)
Spec §: data.md — grid editor "open in-cell at `CellSm` (24px) height, filling the cell minus `SpacingXs` inset, 1px `BorderFocus` outline, `SurfaceRaised` fill"; tree rename "at `CellSm` (24px) height…, `SurfaceRaised` fill, 1px `BorderFocus`, text preselected"; §5 grid inline editors = CellSm.
Current: both editors arrange a native EDIT over the FULL cell/row rect — `_editTextBox.ArrangeOverride(new Rectangle(ox + rect.X, oy + rect.Y, rect.Width, rect.Height))` (Editing.cs:407, rect = 36px row) and `RenameRect` (row-height rect, TreeView.Editing.cs:91). Chrome is the system `WS_BORDER` frame (themed by `DarkMode_CFD`, not `BorderFocus`) and background `Tokens.Background` (not `SurfaceRaised`). Rename text is NOT preselected (EM_SETSEL only fires on triple-click/context-menu, TextBox.cs:770,908), and the base-name-not-extension rule is absent.
Note: `Tokens.CellSm` itself is 28, not the spec's 24 (`Theming/DensityMetrics.cs:63`) — token-level divergence shared with the whole framework.
Required: editor rect = cell minus `SpacingXs` inset at `CellSm`; 1px `BorderFocus` + `SurfaceRaised` (paint a framework box under/around the EDIT, or use the D2D-rendered TextBox mode); preselect (base name for tree renames).
Fix sketch: shrink/center the arrange rect; draw the focus box in the grid's own paint under the editor; `EM_SETSEL(0, baseNameLen)` after focus.

#### D-9. Number editor: invalid input silently discarded; NumberStep/Min/Max are dead API [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:531-545`; `src/Darkraise.Win32UI/Controls/DataGridColumn.cs:76-82`
Spec §: data.md — editor kinds: "number (with stepper hidden — arrow keys step)"; states: "Invalid (editor) | Editor border → `Destructive`, 12px destructive message with icon floated below the cell; commit blocked until fixed or cancelled"; §6 Invalid.
Current: `if (!double.TryParse(text, …)) { CloseEditor(); return true; }` — unparseable input closes the editor and silently drops what the user typed (also empty → close, 534-537); no Destructive border, no message, no blocked commit. `NumberStep`, `NumberMin`, `NumberMax` are declared with doc comments promising stepping and bounds ("Increment applied by the Number editor's +/- steppers (and Up/Down keys)", "enforced by the Number editor's steppers") but nothing consumes them — `rg NumberStep|NumberMin|NumberMax src/` hits only the declarations; `CommitEdit` never clamps.
Required: invalid → editor stays open with `Destructive` border + 12px message (Pop 180ms per data.md motion); Up/Down step by `NumberStep`, commit clamped to min/max.
Fix sketch: keep `_editing` and set a `HasError` state on veto/parse-fail (TextBox already has `HasError`, TextBox.cs:198); wire Up/Down in the editor to step; clamp in `CommitEdit`.

#### D-10. Numeric/checkbox columns don't get §13.6 content-type defaults; numbers not in mono [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGridColumn.cs:22` (default `Left`), `223-253` (`Number<T>` sets no alignment), `200-216` (`Checkbox<T>` sets no alignment); `DataGrid.cs:486-498` (cells always UI font); `Graphics/ThemeRenderer.cs:53` (always `Tokens.FontFamily`)
Spec §: §13.6 — "align by content type — text leading, numbers **trailing in mono** so digit columns line up, checkbox/badge/avatar centered (`DataGridColumnAlignment`)"; data.md — "numbers right (Cascadia Mono)"; §4 `FontFamilyMono` token; data.md Do — "right-align every numeric column in mono".
Current: `DataGridColumnAlignment` exists (Left/Center/Right, DataGridColumn.cs:382-387) and per-column alignment works, but the typed factories leave everything `Left`: `Number<T>` and `Date<T>` default to leading, `Checkbox<T>` glyph lands at left padding (`CheckboxGlyphX` default branch, DataGrid.Editing.cs:107-113). No mono rendering exists anywhere in the grid — `Renderer.DrawText` hardcodes `Tokens.FontFamily`, and there is no `FontFamilyMono` token yet (KNOWN(2026-07-08) that the token is missing; NEW that data.md now requires grids to consume it).
Required: `Number<T>` → `Alignment = Right` + mono face; `Checkbox<T>` → `Center`; a mono path in the cell text renderer (`Tokens.FontFamilyMono`, tabular figures).
Fix sketch: set defaults in the factories (consumers can override); add `FontFamilyMono` token + an `IsMono`/font-family parameter on the grid's text draw for numeric columns.

#### D-11. Grid sorts every column lexicographically — numeric/date columns sort wrong [P2] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:615-625`
Spec §: data.md purpose ("sortable … rows"); correctness bug rather than a token issue.
Current: `ApplySort` compares `ValueGetter` strings: `string.Compare(va, vb, StringComparison.OrdinalIgnoreCase)` — a `Number<T>` column formatted "9.00"/"10.00" sorts 10 before 9; `Date<T>` columns sort by the display format ("d"), not chronology. (`Checkbox<T>` works only because its sort key is "0"/"1", DataGridColumn.cs:209.)
Required: typed comparison — use `GetEditValue` (double/DateTime/bool) when present, falling back to the display string.
Fix sketch: in `ApplySort`, prefer `column.GetEditValue` and `Comparer<object>`-style typed compare (`double`, `DateTime`, `IComparable`), else current string path.

#### D-12. Empty and Busy states missing in all three controls [P2] [M] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:392-393` (`if (_itemsSource is null || Count == 0) return;`); TreeView — `TreeView.cs:205-206` (`if (_flatNodes.Count == 0) return;`); Chart — `Chart.cs:915-916` (`if (visible.Count == 0) return;`)
Spec §: data.md DataGrid "Empty state: centered … 20px icon `ForegroundMuted`, one Body line, optional action" + Busy "header stays; body swaps to skeleton rows (per-column bars at `Surface2`, pulse)"; TreeView content "Empty state inside the frame: 'No items yet' + the creating action"; Chart states "Busy | Skeleton: gridlines plus `Surface2` pulse blocks…; Empty | Gridlines at 45% + centered 'No data yet' … Caption hint"; §6 Busy; §9 empty-state voice.
Current: all three paint nothing at all with no data (blank framed rectangle); none has a Busy/skeleton mode.
Required: per-control empty composition (icon + invitation line + optional action; never "No data found."); busy skeletons preserving footprint (grid keeps header; chart keeps gridlines; tree lazy-spinner already exists for nodes).
Fix sketch: an `EmptyContent`/`IsBusy` pair per control (or the catalog's proposed shared `EmptyState` composition) painted in the body zone.

#### D-13. Chart legend: left-aligned, no hover/pressed/dim states, hidden swatch not hollow, 12px swatch [P2] [M] [NEW]
Control/File: Chart — `src/Darkraise.Win32UI/Controls/Charting/ChartLayoutEngine.cs:8,44-58`; `Chart.cs:1038-1075` (PaintLegend), `Chart.cs:834-857` (`_hoveredLegend` tracked, never painted)
Spec §: data.md legend — "horizontal row above the plot, **right-aligned**; items = **8px swatch** (`RadiusSm`, clamped) + SpacingXs + Small label `ForegroundMuted`"; states — "Hover (legend) | Label → `Foreground`; **other series dim to 30%** while hovering"; "Pressed (legend) | `Surface3` on its RadiusSm bounds"; "Series hidden | `ForegroundSubtle` label + **hollow swatch (1px series-color outline)**".
Current: legend rows start at `content.X` (left-aligned, ChartLayoutEngine.cs:44-56); `SwatchSize = 12` (line 8) with radius literal `3f` (Chart.cs:1058); `PaintLegend` ignores `_hoveredLegend` — no label brightening, no series dimming, no pressed fill; hidden entries fill the swatch solid `ForegroundSubtle` (Chart.cs:1050-1051) instead of a hollow series-color outline. (Extra beyond spec, benign: a keep-one-visible rule, Chart.cs:893-897.)
Required: right-align the legend band; 8px swatch at `RadiusSm`; hover label → `Foreground` + non-hovered series at 30% opacity in the plot; pressed `Surface3`; hidden = hollow swatch.
Fix sketch: right-pack rows in `ChartLayoutEngine.Compute`; thread `_hoveredLegend` into `PaintLegend` and into `ResolveVisible` (opacity multiplier); `DrawRoundedRect` for hidden swatches.

#### D-14. TreeView drag-drop visuals: no ghost/source-dim, full-width insertion line without the nesting ring, no Esc cancel [P2] [M] [NEW]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.DragDrop.cs:193-223` (DrawDropIndicator), `74-80` (BeginDrag), `HandleKey` (TreeView.cs:870-961, no VK_ESCAPE)
Spec §: data.md — "Drop insertion line: 2px `Primary` line **spanning from the target depth's indent** to the right edge, with a **6px `Primary` ring at its left end** marking the nesting level. Drop-into-folder highlights the folder row with the **selection fill**"; Don't — "**Don't** draw a full-width line at depth 0 for a nested drop"; states Drag — "ghost at 90% opacity with Raise 2 shadow …; source row dims to 45%"; keyboard — "Esc cancels an active drag"; §6 Drag row.
Current: `ctx.DrawLine(contentArea.X, lineY, contentArea.X + w, lineY, color, 2f)` (219-220) — always full width from x=0 regardless of target depth, no ring (the explicit banned rendering); drop-into draws a 2px `Primary` rounded OUTLINE (215) instead of the selection fill; there is no drag ghost and no source dim (BeginDrag only captures input); Esc during a drag does nothing (only mouse-up ends it, `FinishDragOnUp`).
Required: line starts at the target depth's indent + 6px ring; into-folder = SelectionFill row; pointer-following ghost at 90% + Raise 2, source at 45%; Esc → `EndDragState()` + repaint.
Fix sketch: compute `lineX0 = contentArea.X + targetDepth * IndentSize`; ring = 6px `Primary` circle; paint ghost in `OnPaintForeground` at `_mouseX/_mouseY`; handle `0x1B` in `HandleKey` while `_dragging`.

#### D-15. Chart hover recipe off-spec: crosshair points missing at rest, wrong band/crosshair tokens, whole-control invalidate [P2] [M] [NEW]
Control/File: Chart — `src/Darkraise.Win32UI/Controls/Charting/CartesianChartRenderer.cs:59-60` (`if (f.ShowPoints)` gate), `72-88` (band `ForegroundMuted.WithAlpha(28)`), `92-108` (crosshair `ForegroundMuted`), `119-135` (gridlines `Border.WithAlpha(90)`); `Chart.cs:855` (`Invalidate()` on hover move)
Spec §: data.md — "Crosshair: a 1px `Border` vertical hairline…; **each intersected series shows a 5px-radius point** in its series color with a 2px ring in the host surface color"; hover (bars) "full-height **`Surface1`** band"; axes "horizontal gridlines … 1px `BorderSubtle`"; D2D notes "Invalidate only the plot rect on crosshair moves".
Current: with `ShowPoints` false (the spec's rest state — "points hidden at rest"), hovering shows crosshair + tooltip but NO intersected-series points, because `PaintPointMarkers` only runs when the global flag is on (markers do grow 6→8 when hovered, 551-556, but only under that flag). The category band is a `ForegroundMuted`@28 wash (not `Surface1`), applied to line/area kinds too; crosshair is `ForegroundMuted` (worked around because gridlines wrongly use `Border`@90 instead of `BorderSubtle` — fixing the gridline token frees `Border` for the crosshair, see comment at 90-91). Hover moves invalidate the entire control.
Required: hover paints per-series points at the crosshair category regardless of `ShowPoints`; band `Surface1`, bars only; gridlines `BorderSubtle`, crosshair `Border`; plot-rect-only invalidation; tooltip/crosshair 90ms in / 140ms out fades (currently instant).
Fix sketch: call `PaintPointMarkers` for the hovered category unconditionally; swap the three tokens; `Invalidate(plotRect)` overload or dirty-rect; small alpha tween for tooltip.

#### D-16. Sort indicator diverges from the new spec (14px rotating ArrowUp vs 12px chevron cross-fade) [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:43` (`SortIconSize = 14f`), `297-306` (`IconKind.ArrowUp`, `rotationDeg: _sortAngle.Current`), `31-35` (design comment), `276` (reserve), `294` (right-edge placement)
Spec §: data.md header anatomy — "Sort chevron: **12px** Lucide `ChevronUp`/`ChevronDown`, `SpacingXs` **after the label**"; motion — "Sort chevron: **cross-fades and flips direction over 150ms** (state)".
Current: a 14px `ArrowUp` spun 0→180° by an exponential `AngleTween` (no fixed duration; `1 - 0.6^(dt/16)` per frame, Graphics AngleTween.cs:40) plus an opacity fade, pinned to the header cell's right edge rather than following the label. Functionally complete (asc/desc/none, single column — the 2026-06-14 descending-icon fix holds) but visually and motion-wise the 2026-07-08 spec changed underneath it.
Required: ChevronUp ↔ ChevronDown cross-fade at the 150ms state tempo, 12px, placed `SpacingXs` after the label text.
Fix sketch: measure the label, place glyph after it; replace the angle tween with a 150ms two-glyph cross-fade.

#### D-17. DataGrid row surfaces: hover/stripe tokens swapped, stripes on by default, no row hairlines, internal lines use Border [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:433` (hover `Surface2`), `435` (stripe `Surface1`), `502` (cell separators `Tokens.Border`), `311,316` (header separators/bottom `Tokens.Border`); `DataGrid.Selection.cs:36` (`AlternativeMode = true` default)
Spec §: data.md — hover "one visible step above host: `Surface1` on `SurfaceBase` hosts" (90ms in/140ms out); "Striped: alternate rows fill `Surface2`; use only when hairline separators are turned off"; anatomy "Row separators: 1px `BorderSubtle` hairlines (toggleable)"; intro rule (1) "every line inside the frame is a `BorderSubtle` hairline"; header "Bottom edge: 1px `BorderSubtle` … promoting to `Border` once rows scroll beneath".
Current: hover = `Surface2`, stripes = `Surface1` (exactly swapped); striping is the DEFAULT while the spec default is hairline separators (which don't exist at all — only vertical column lines are drawn, in full `Border`); the header bottom edge is always `Border` (never `BorderSubtle`, no scroll promotion); hover paints instantly (no 90/140ms fade). No pressed row step either (spec: "Row pressed | next surface step, instant").
Required: hover `Surface1`/pressed `Surface2` (with fades), stripes `Surface2` opt-in, horizontal `BorderSubtle` row hairlines toggleable, `BorderSubtle` verticals, header hairline promotion on scroll.
Fix sketch: token swaps in `DrawRows`; add `ShowRowSeparators`; pick header edge color from `_scroller.Offset > 0`.

#### D-18. Row/header metrics hardcoded at 36px — off the Cell ramp and the density axis [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:98-99` (`RowHeight = 36; HeaderHeight = 36;`), `42` (`CellPaddingH = 8`)
Spec §: data.md — rows "height `Cell` (32px) default", variants Compact `CellSm`/Comfortable `CellLg`, "header … same height as the body row size"; cell padding "`SpacingMd` horizontal"; §3.6 density axis — heights must ride `Cell*` tokens (compare TreeView, which already uses `Tokens.ControlHeight`, TreeView.cs:118).
Current: 36 is on no ramp step (24/32/40) and is a frozen literal — density switches don't move it; cell padding is 8 (`SpacingSm`-equivalent literal) vs spec `SpacingMd` 12. `MeasureOverride` also bakes `Math.min(400, …)` width and the wheel step `* 3 * 20` (DataGrid.cs:162) ignores `RowHeight`.
Required: default `RowHeight = Tokens.ControlHeight` (explicit override allowed), header follows; padding `Tokens.SpacingMd`; wheel step in rows.
Fix sketch: make `RowHeight`/`HeaderHeight` nullable-backed properties resolving to `Tokens.ControlHeight` live (so theme/density changes track), pad via token.

#### D-19. Type ramp mismatches: body 14 vs 13, axis ticks 12 vs Caption 11, donut total 24 vs Display 28 [P3] [M] [KNOWN(2026-07-08 token audit, partial)]
Control/File: system — `src/Darkraise.Win32UI/Theming/DensityMetrics.cs:70-73` (`FontSizeSm=12, FontSizeMd=14, FontSizeLg=18, FontSizeXl=24`); consumers `DataGrid.cs:494` (cells `FontSizeMd`), `TreeView.cs:419` (labels `FontSizeMd`), `CartesianChartRenderer.cs:174,191` (ticks `FontSizeSm`), `Chart.cs:996,1025` (donut total `FontSizeXl`, weight arg `1`)
Spec §: §4 seven-step ramp — Caption 11 / Small 12 / Body 13 / Emphasis 14 / Title 16 / Heading 20 / Display 28 (each a token); data.md — axis ticks "Caption (11px)", grid cells "Body (13px)", donut center "Display (28px, 700)".
Current: the 4-token `FontSize*` set cannot express Caption or Display; Body-level text in grid/tree renders at 14 (Emphasis size), axis ticks at 12 (Small), the donut total at 24 with an ad-hoc weight flag. The 2026-07-08 audit already recommends extending the token set to the 7-step ramp — this finding records the data-category consequences.
Required: 7 `FontSize*` tokens matching §4; data controls consume Caption/Body/Display accordingly.
Fix sketch: extend `DensityMetrics`/`ThemeTokens`, then mechanical swaps at the cited sites.

#### D-20. TreeView token/metric drift: guides, icon color, hover step, indent, chevron/spinner sizes, banned weight 500 [P3] [S] [NEW]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.cs:264` (guides `Tokens.Border`/`BorderHover`), `397` (icon `Tokens.Foreground`), `255` (hover `Surface2`), `114` (`IndentSize = 20`), `534` (chevron `iconSize = 14f`), `539-549` (spinner 14px), `447-465` (badge `FontSizeSm` + `FontWeightMedium`=500, count text `ForegroundMuted`), `252-255` (full-width pill, no 4px inset)
Spec §: data.md TreeView anatomy — indent guides "1px `BorderSubtle`"; rest state "`ForegroundMuted` icon and chevron"; hover "one visible step above host (`Surface1` on base)"; indent "depth × `SpacingLg` 16px"; chevron "16px Lucide ChevronRight"; spinner "12px"; counts "Caption in `ForegroundSubtle`"; rows "inset pill: `SpacingXs` (4px) in from both container edges"; §4 — "Never use 500".
Current: guides use `Border` with a non-spec "active branch" `BorderHover` highlight; node icons default to full `Foreground`; hover fills `Surface2` on a `SurfaceBase` host; indent 20px literal; chevron 14px; spinner 14px; trailing badge text weight is `FontWeightMedium` (500 — §4 bans it; ThemeManager.cs:371 still defines it); count decorations are Small/`ForegroundMuted` vs Caption/`ForegroundSubtle`; the interactive fill spans the full row width instead of the 4px-inset pill.
Required: per-spec tokens/metrics as listed (pill inset via `SpacingXs`; `RadiusSm` corners are already right, TreeView.cs:321).
Fix sketch: mechanical token swaps; `IndentSize` default from `Tokens.SpacingLg`.

#### D-21. TreeView expand motion: no Unfold, duration-less chevron tween, bare-OwnerWindow freeze [P3] [M] [NEW; freeze part KNOWN(2026-07-02)]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.cs:823-845` (ToggleExpand → instant `RebuildFlatList`), `837` (`OwnerWindow?.FrameScheduler` — no `FindOwnerWindow()` fallback), `Graphics/AngleTween.cs:38-43` (exponential, no fixed duration)
Spec §: data.md motion — "Expand/collapse uses Unfold: children's height eases over 150ms with content clipped, chevron rotates 0→90° **in sync**"; §7 Unfold row tempo 150ms; reduced-motion.
Current: children appear/disappear instantly (flat list rebuild) while only the chevron eases, and that ease is an asymptotic exponential rather than the 150ms state tempo — so chevron and (nonexistent) unfold can't be in sync. Line 837 still registers via bare `OwnerWindow` (KNOWN 2026-07-02: chevron freezes at its pre-toggle angle when `OwnerWindow` is unset — every other registration site uses the `?? FindOwnerWindow()` fallback, e.g. TreeView.cs:171,301).
Required: 150ms clipped height ease for the expanding branch with the chevron fraction-synced; `(OwnerWindow ?? FindOwnerWindow())` at 837; durations drop to 0 under reduced motion.
Fix sketch: animate a per-toggle height fraction over the newly inserted rows' extent (clip to it) and drive the chevron from the same fraction.

#### D-22. TreeView keyboard gaps: Ctrl+arrows/Ctrl+Space, type-ahead, Delete focus-move [P3] [M] [NEW]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.cs:870-961` (`HandleKey`)
Spec §: data.md TreeView keyboard — "Ctrl+arrows move focus without selecting; Ctrl+Space toggles selection"; "typing letters jumps to the next matching label"; "Deleting the current node moves focus to the next sibling (or parent when last)".
Current: Up/Down ignore Ctrl (always select via `MoveCursor`); Space is checkbox-only (945-948); no WM_CHAR type-ahead; Delete is only surfaced through the generic `KeyPressed` event — no built-in focus handoff. Present and correct: Ctrl+A (Extended mode), Shift ranges, Left/Right expand/collapse semantics, Home/End, F2, Enter. Note the current≠selected distinction (focus-without-select) has no state to hang on — the cursor IS `_selectedNode` (OnPaintForeground:333-336), so Ctrl+arrow support implies a separate `_currentNode`.
Required: separate keyboard cursor from selection; Ctrl+Space toggle; letter type-ahead over `_flatNodes`; Delete focus rule.
Fix sketch: add `_currentIndex` distinct from selection; handle `WM_CHAR`; keep `KeyPressed` for host shortcuts.

#### D-23. Rename: editor overlaps the checkbox column; veto silently discards; no invalid message [P3] [S] [KNOWN(2026-07-02, offset part); NEW (veto/invalid)]
Control/File: TreeView — `src/Darkraise.Win32UI/Controls/TreeView.Editing.cs:83` (`contentX = border + level*IndentSize + ArrowAreaSize + 4` — no `ShowCheckBoxes` offset; paint adds `CheckBoxSize + CheckBoxGap`, TreeView.cs:277-281), `118-122` (`if (args.Cancel) { CloseRenameEditor(); return; }`)
Spec §: data.md — rename editor covers "the label zone"; states "Invalid (rename) | Editor border `Destructive` + 12px destructive message below ('Name can't contain /')"; content "Rename errors state the rule".
Current: with `ShowCheckBoxes` on, the editor opens ~22px left of the label, over the checkbox (KNOWN 2026-07-02, unchanged). A `NodeRenaming` veto CLOSES the editor and discards the typed name — the spec's invalid state (stay open, destructive border + message) doesn't exist.
Required: RenameRect adds the checkbox column when shown; veto keeps the editor open in the invalid state with the host-provided message.
Fix sketch: mirror the paint-path offset in `RenameRect`; add `TreeNodeRenameEventArgs.ErrorMessage` and an invalid paint path.

#### D-24. Chart frame/inset off the shared data-control rule; motion durations off §7 [P3] [S] [NEW]
Control/File: Chart — `src/Darkraise.Win32UI/Controls/Chart.cs:555-556` (`Background = Tokens.Surface1`, no border), `16` (`Padding = new Padding(12)`), `310-311` (`EnterDurationMs = 600f; UpdateDurationMs = 300f`), `319` (`HoverDurationMs = 140f`); legend-toggle path `Chart.cs:879-900` (no re-scale tween); `PieChartRenderer.cs:64-65` (pop-out `6f`)
Spec §: data.md intro rule (1) — "the outer frame is always a 1px `Border` container at `RadiusLg` with content clipped to it"; anatomy — plot "inset `SpacingLg` (16px)"; motion — "Entrance build (**240ms**, ease-out, once per data assignment)"; "Scale changes after a legend toggle re-interpolate axes and series over 240ms"; slice hover offset "4px (`SpacingXs`)", growth "150ms"; reduced motion.
Current: no 1px `Border` frame and no content clip (fill `Surface1` — also a role misuse: Surface1 is a state step, resting surfaces should be role tokens); inset 12 vs 16; entrance 600ms, update 300ms, hovers 140ms; legend toggles snap (no 240ms re-interpolation); slice pops 6px; donut hole 0.60 vs spec 62%; no reduced-motion handling. (Also grid/tree row hover fades are instant vs the 90/140ms contract — same §7 family.)
Required: bordered `RadiusLg` frame + clip; `SpacingLg` inset; 240/240/150ms; 4px pop; 0.62 default hole.
Fix sketch: constants → tokens/spec values; add the border to `ComputeBoxStyle`; reuse the update tween for legend toggles.

#### D-25. Chart series/tooltip rendering details off-spec (area gradient, stacked gaps, mono values, tooltip tokens) [P3] [M] [NEW; tooltip surface KNOWN(2026-07-02)]
Control/File: Chart — `src/Darkraise.Win32UI/Controls/Charting/CartesianChartRenderer.cs:463` (`color.WithAlpha(40)` flat fill), `323-347` (stacked segments: no 1px host-color gap); `Chart.cs:1188` (tooltip `Tokens.SurfaceRaised`), `1209-1237` (values in `Tokens.FontFamily`, paddings 6/8/10/12/16/20 literals, swatch radius `2f`)
Spec §: data.md — areas "vertical gradient fill from the series color at **14% alpha to transparent** at the baseline"; bars "stacked segments … **1px gap between segments in the host surface color**"; tooltip "`SurfaceOverlay` body, 1px `Border`, `RadiusMd`, Raise 2 shadow, `SpacingSm` padding … value right-aligned in **Cascadia Mono**".
Current: area fill is a flat ~16% alpha (no gradient); stacked segments butt together with no host-color gap (only the outermost is rounded — that part conforms); the tooltip still fills `SurfaceRaised`, which equals the chart's own `Surface1` background in dark mode (KNOWN 2026-07-02 — tooltip surface invisible; spec now names `SurfaceOverlay`); values render in the UI font (no mono token exists, see D-10) with literal paddings. Border 1px + `RadiusMd` + right-aligned values already conform.
Required: linear-gradient area fill (14%→transparent); 1px separator between stacked segments; tooltip `SurfaceOverlay` + `SpacingSm` padding + mono values.
Fix sketch: `ctx` gradient fill for the area polygon; inset each stacked segment by 1px at the shared edge; token swaps.

#### D-26. Selection/focus outline pass still clips square — accent pixels cross the rounded corners [P3] [S] [KNOWN(2026-07-02)]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:202-205`
Spec §: data.md D2D notes — "Clip all content to the frame's `RadiusLg` rounded rect".
Current: `ctx.SetClip(contentArea.X, contentArea.Y + HeaderHeight, …)` — the foreground outline pass uses a square clip while the content pass deliberately uses `SetClipRoundedRect` (DataGrid.cs:200-201); with the last row selected at the bottom, the 1px outline cuts across the rounded corner. Unchanged since the 2026-07-02 review.
Required: rounded clip matching the content pass.
Fix sketch: reuse `SetClipRoundedRect(contentArea…, innerRadius)` intersected with the below-header rect.

#### D-27. Grid frame at RadiusMd (spec RadiusLg); border swaps to focus color on mouse focus [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:172-181`; TreeView — `TreeView.cs:184-198` (same pattern)
Spec §: data.md — "Frame: 1px `Border`, `RadiusLg`"; §6 — focus ring is keyboard-only ("Mouse/pointer focus shows no ring").
Current: both frames use `Radius = new CornerRadius(Tokens.RadiusMd)`; `BorderColor = IsFocused ? Tokens.BorderFocus : Tokens.Border` recolors the whole frame on ANY focus including mouse clicks (the `FocusRing` itself is correctly gated on `IsFocusVisible`).
Required: `RadiusLg` frames; border stays `Border` (focus expressed only by the §6 ring).
Fix sketch: token swap; drop the `IsFocused` border ternary.

#### D-28. Disabled state = token swap, not the 45% opacity recipe [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:485` (`!Enabled ? Tokens.ForegroundSubtle : Tokens.Foreground`); TreeView — `TreeView.cs:410` (same), `249` (disabled selected → `Tokens.Surface2`); Chart — no disabled handling at all (`Chart.cs`)
Spec §: §6 Disabled — "Content and fills at 45% opacity (`DisabledOpacity`); borders drop to `BorderSubtle`"; data.md grid "content at 45% opacity, frame drops to `BorderSubtle`"; chart "Whole chart at 45% opacity, no hover/tooltip".
Current: grid/tree swap text to `ForegroundSubtle` (a placeholder token, §10 warns it's sub-3:1 on light surfaces) and keep full-strength borders/fills; Chart ignores `Enabled` entirely (hover/tooltip stay live).
Required: 45% layer opacity on content, `BorderSubtle` frame, hover suppressed (grid/tree already gate hover on `Enabled`); chart gates interaction.
Fix sketch: apply `Tokens.DisabledOpacity`-style layer alpha in the paint root of each control.

#### D-29. Bound-bool checkbox cells duplicate the glyph painter with a divergent hover recipe [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs:115-145` vs `Graphics/CheckGlyphPainter.cs:41-47`
Spec §: data.md checkbox recipe (one binary-control recipe); DRY (CLAUDE.md).
Current: `DrawCheckboxGlyph` re-implements the glyph: unchecked-hovered = `SurfaceBase` fill + `BorderHover`, while the selection column's `CheckGlyphPainter` uses `Surface3` + `BorderHover` — on the same hovered row the two checkbox kinds render differently; checked-hovered also differs (painter brightens to `Primary.Hover`, the editor version doesn't).
Required: one shared painter (the editor column can pass its hover flavor if genuinely needed — otherwise unify on the painter's recipe).
Fix sketch: replace `DrawCheckboxGlyph`'s body with `CheckGlyphPainter.Paint(...)`.

#### D-30. Hosted cell controls are retained forever once realized [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.CellHost.cs:12,39-64` (cache keyed per (column, row item), only cleared on `ItemsSource` set/dispose)
Spec §: data.md D2D notes — "never realize hosted cell controls outside it [the viewport]"; catalog "virtualized rendering that … realizes only viewport rows".
Current: realization is correctly viewport-driven (created during paint/hover of visible rows), but instances are never released as rows scroll away — a long scroll over a large source accumulates one live control per row touched (`_cellControls` grows monotonically; `DataGridColumn.CellControl` doc already warns "suits bounded row counts"). TreeView, by contrast, prunes dead hosted controls (`TreeView.Hosting.cs:185-200`).
Required: bounded retention (LRU or release-on-exit-viewport), or explicit spec/doc acceptance for bounded sources.
Fix sketch: track last-painted frame per control and dispose entries not seen for N frames / not in the visible index range.

#### D-31. Grid footer (range summary + Pagination) absent [P3] [M] [NEW]
Control/File: DataGrid — no footer anywhere in `src/Darkraise.Win32UI/Controls/DataGrid*.cs`
Spec §: data.md anatomy — "Footer: `CellLg` (40px) bar on `SurfaceHeader`, hairline above; left range summary ('Showing 1–25 of 312'); right the `Pagination` control (current page = SelectionFill recipe)".
Current: not implemented; consumers must compose a bar under the grid manually (demo doesn't either).
Required: opt-in footer per anatomy (or an explicit spec note that it's a composition, not a grid feature).
Fix sketch: `ShowFooter` + `PageSize`/`TotalCount` painting the bar inside the frame, hosting the existing Pagination control.

#### D-32. Wheel/double-click constants hardcoded and inconsistent across the two row controls [P3] [S] [NEW]
Control/File: DataGrid — `src/Darkraise.Win32UI/Controls/DataGrid.cs:162` (`delta / WHEEL_DELTA * 3 * 20`), `DataGrid.Editing.cs:22` (`DoubleClickMs = 400`); TreeView — `TreeView.cs:82-83` (`3 * 20`), `147` (`DoubleClickMs = 500`)
Spec §: §3.6 "no control writes the literal"; platform convention (GetDoubleClickTime).
Current: both scroll 60px per detent regardless of row height (1.67 rows at 36px, 1.875 at 32px); double-click thresholds differ between grid (400ms) and tree (500ms) and ignore the user's system double-click time.
Required: wheel step derived from row height (e.g. 3 rows); `NativeMethods.GetDoubleClickTime()` for both.
Fix sketch: `scrollAmount = detents * 3 * RowHeight`; shared constant source.

### Demo/test gaps

Demo (`samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`) is broad — all six ChartKinds plus Stacked/Horizontal/mixed/donut-total (lines 2392-2591), grid selection modes/units, selection column (333, 1473), editors, custom/hosted cells and headers, tree multi-select/drag-drop/checkbox/lazy. Gaps:
- No empty-source grid/tree/chart section and no busy/skeleton section (the states don't exist — see D-12); add demos with the fix.
- No row-density section (Compact `CellSm` / Comfortable `CellLg` variants, data.md); every grid uses the 36px default.
- No striped-vs-separators toggle (separators don't exist, D-17).
- Chart demos can't show keyboard/legend-hover behavior (missing features, D-5/D-13).

Tests (`tests/Darkraise.Tests/Win32UI/`) — 26 DataGrid + 10 TreeView + 7 Chart files, good breadth (sort icon, corner clip, selection column, alignment, all editor kinds, tree rename/drag/lazy, chart scales/pie/interaction). Missing once fixes land:
- SelectionFill token consumption (assert painted fill = Primary@14% source-over, hover step beneath) for grid + tree.
- TreeView multi-select paint regression test (every `_selected` member fills — would have caught D-2).
- Numeric/date sort order (D-11); NumberStep/Min/Max behavior (currently only construction is asserted, `DataGridNumberEditTests.cs:138-140`).
- Grid PageUp/PageDown/Ctrl+A/keyboard-sort; chart keyboard crosshair; §3.5 palette values incl. semantic-hue exclusion.
- Insertion-line depth/ring geometry for tree drag-drop.

---

## Section K — Code (CodeDisplay) — findings

### Coverage note

Reviewed working-tree specs (authoritative over HEAD): `docs/win32ui/design-system.md` §3.6/§4/§5/§6/§7/§10/§13, `docs/win32ui/design/code.md`, the CodeDisplay row in `docs/win32ui/design/controls-catalog.md` (line 166). Code read: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs` + partials (`Rendering`, `Completion`, `Diagnostics`, `Folding`, `InlayHints`, `Input`, `MultiCaret`, `Outline`, `Rename`, `CodeActions`, `Search`, `Selection`), `Controls/CodeHighlighting/SyntaxTheme.cs`, `Builder/CodeDisplayBuilder.cs`, `Builder/View.cs`, `Theming/ThemeTokens.cs`, `Theming/ThemeManager.cs`, `Graphics/VisualTreeRenderer.cs`, `Graphics/Direct2D/DWriteTextMeasurer.cs`, demos (`samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`, `CodeEditorDemos.cs`), and the Win32UI test suite (`tests/Darkraise.Tests/Win32UI/CodeDisplay*.cs`, 25+ files). Prior audits grepped: `docs/win32ui/reviews/2026-07-02-render-theme-review.md`, `2026-07-08-theme-token-discipline-audit.md`. Intelligence feature logic (completion/refactoring behavior) NOT re-reviewed per scope — only its visual chrome.

Conformance positives, verified:
- **Scrollbars: unified `ScrollbarPainter` IS used** (`CodeDisplay.Rendering.cs:883-904`, strip width from `ScrollbarPainter.StripWidth`, `CodeDisplay.cs:48`). Smooth scrolling via shared `SmoothScroller` + `FrameScheduler`, unregistering at rest (`CodeDisplay.cs:827-834`) per §11.
- **Line metrics: gutter and code rows share one fixed `_lineHeight`** — gutter numbers, tokens, selection, caret all place at `row * _lineHeight` with line-box vAlign-center (`Rendering.cs:77, 147, 178-190`), satisfying the §4 code-row exemption from cap-height centering structurally.
- **No weight-mixing between text APIs**: measure and draw both decode the packed weight identically (`DWriteTextMeasurer.cs:119` and `Direct2DDrawingContext.cs:385`, both `(fontStyle >> 16) & 0x3FF`); `FontStyleBits` (`CodeDisplay.cs:599`) feeds both. The italic problem is C-7, not a measure/draw split.
- Esc layering exists in-control and is innermost-first: rename box → symbol picker → completion → code-action menu → snippet session → signature help → multi-caret collapse → clear search (`CodeDisplay.Input.cs:490, 497, 527, 548, 571, 710, 713, 716`).
- No weight-500 usage anywhere in the control (palette never bolds; weight default 400).

### Findings

#### C-1. Mono face hardcodes "Consolas"; no `FontFamilyMono` token exists [P1] [S] [KNOWN(2026-07-08 theme-token-discipline-audit)]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:60, 553-566`; `src/Darkraise.Win32UI/Theming/ThemeTokens.cs:143`
- Spec §: design-system §4 ("Cascadia Mono, fallback Consolas ... every control resolves the mono face by token — none hardcodes `"Consolas"`")
- Current: `private string _fontFamily = "Consolas";` (line 60) and the setter's null-fallback `value = string.IsNullOrWhiteSpace(value) ? "Consolas" : value;` (line 559). `ThemeTokens` has only `public string FontFamily { get; init; } = "Segoe UI";` — no `FontFamilyMono` member exists at all. Every DrawText in every partial passes `_fontFamily`.
- Required: default and fallback resolve `Tokens.FontFamilyMono` (= "Cascadia Mono" with "Consolas" fallback); property stays as an override knob.
- Fix sketch: add `FontFamilyMono` to `ThemeTokens` (audit already scopes this framework-wide with `CountdownTimer`/`Kbd`); make `_fontFamily` nullable-with-token-default (`_fontFamily ?? Tokens.FontFamilyMono`) so theme changes retarget live instances; mark `_metricsDirty` on `TokensChanged`.

#### C-2. Syntax palette is hardcoded VS Code Dark+/Light+, not the spec's themed eight-hue `SyntaxTokens` group [P1] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs:112-202`
- Spec §: code.md "Syntax token palette" (new `SyntaxTokens` group "themed like every other token in §3"; eight hues hard cap; fixed kind→hue mapping; `Invalid` → `Destructive` base; `Variable` = `Foreground`)
- Current mechanism (task item 2 answer): `CodeDisplay.Palette => _customTheme ?? SyntaxTheme.ForTheme(ThemeManager.Theme)` (`CodeDisplay.cs:634`) selects one of two `static readonly` instances by light/dark only (`SyntaxTheme.cs:112`). All values are RGB literals living outside the theme system. It does adapt to light/dark, and accent presets correctly do not alter token colors — but only by accident of being hardcoded; palette presets (Zinc/Ocean/Sepia surfaces) and custom themes can never restyle it, and none of it is a token.
- Divergences from the spec table: Keyword is blue `(86,156,214)` vs violet `#C792EA`; Comment is green `(106,153,85)` vs quiet gray `#8B949E`; String orange `(206,145,120)` vs yellow-green `#9ECE6A`; Number green `(181,206,168)` vs sand `#E5C07B`; Type teal `(78,201,176)` vs cyan `#4DD0E1`; Function pale-yellow `(220,220,170)` vs blue `#82AAFF`; Variable `(156,220,254)` vs `= Foreground`; Operator = Default vs `#B8C0CC`. Hue-cap violations: `ControlKeyword` gets its own purple `(197,134,192)` (spec: = Keyword), `StringEscape` its own sand (spec: = Number), `Preprocessor` its own gray (spec: = Keyword), `Regex` its own red (spec: = Number), `Invalid` `(244,71,71)` (spec: `Destructive` base) — well past eight hues before counting bracket colors (C-24).
- Required: one `SyntaxTokens` group in the theme (dark/light reference values from the table), kind mapping collapsed per spec, resolved via `Tokens`, stable across accents, ≥4.5:1 verified on `SurfaceSunken`/`SurfaceBase`.
- Fix sketch: add `SyntaxTokens` to `ThemeTokens` built in `ThemeManager` alongside the other groups; make the built-in `SyntaxTheme` a thin view over it (keep `SyntaxTheme` as the custom-override escape hatch); collapse `Resolve()` per the spec mapping.

#### C-3. Editor chrome colors (gutter, selection, current line, guides, whitespace, occurrences) baked into `SyntaxTheme`, not theme tokens [P1] [M] [NEW; current-line invisibility portion KNOWN(2026-07-02 render-theme-review, SyntaxTheme.cs:141)]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs:138-148 (dark), 183-193 (light)`; consumers `CodeDisplay.Rendering.cs:66, 183, 366, 393-400, 421, 611`
- Spec §: code.md "Non-token editor colors reuse system tokens: gutter numbers `ForegroundSubtle` (active line `Foreground`), selection `Primary` at 25% alpha, current line `Surface1`, indent guides `BorderSubtle`, whitespace glyphs `ForegroundSubtle` at 50% ... Occurrence highlights: `Surface3`"
- Current: every chrome color is an RGB literal: `Gutter = new(133,133,133)`, `GutterActive = new(198,198,198)`, `Selection = new(38,79,120)` (opaque VS Code blue — stays blue under every accent preset, breaking the system-wide "Primary marks current" rule), `CurrentLine = new(52,52,56)`, `Whitespace = new(88,88,92)`, `IndentGuide = new(64,64,64)`, `OccurrenceHighlight = new(64,71,82)`. Note `CurrentLine` (52,52,56) is byte-identical to default-Zinc dark `Surface2` (`ThemeManager.cs:395`) — the 2026-07-02 invisibility finding was patched by hardcoding one palette's Surface2, so any other dark palette (Ocean `Surface2 = (30,38,50)`, `ThemeManager.cs:407`) gets a foreign gray band.
- Required: gutter `Tokens.ForegroundSubtle`/`Tokens.Foreground`, selection `Tokens.Primary.Base` @ 25% (translucent, accent-reactive), current line `Tokens.Surface1`, guides `Tokens.BorderSubtle`, whitespace `ForegroundSubtle` @ 50%, occurrences `Tokens.Surface3`.
- Fix sketch: move these off `SyntaxTheme` onto `Tokens` reads at the paint sites (they are system tokens, not syntax colors); selection alpha ≤ 25% keeps 4.5:1 per code.md accessibility clause.

#### C-4. Find/replace bar does not exist in the framework [P1] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs:686-694` (Ctrl+F/Ctrl+H/Ctrl+G only raise `FindRequested`/`ReplaceRequested`/`GoToLineRequested`); `CodeDisplay.cs:625-632`; demo workaround `samples/Darkraise.Win32UIDemo/Demos/CodeEditorDemos.cs:229-273`
- Spec §: code.md Anatomy "Find/replace bar: floats `SpacingSm` from the top-right inside the editor. `SurfaceOverlay`, 1px `Border`, `RadiusMd`, Raise 2 shadow ... match counter Small `ForegroundMuted` ("3 of 14"), three 24px toggle buttons (checked = `Primary` 14% fill + `Primary` icon), prev/next/close"; Motion "the find bar Slides from the top edge 180ms in / ~110ms out"; Keyboard "Esc closes and returns focus to the text"; Content "'No results' in `ForegroundMuted` (the input never turns destructive)"
- Current: the control owns search STATE (`CodeDisplay.Search.cs`: `Find`, `FindNext`, F3, match list) but no bar UI. Every host must hand-assemble one; the demo builds a static row of `TextBox` + three `CheckBox`es ABOVE the editor — not floating, not `SurfaceOverlay`, no Raise 2, no slide motion, and its Esc/focus-return contract is host-defined. Esc inside the editor only clears the query (`Input.cs:716`).
- Required: a built-in floating find/replace bar per the spec recipe, so the spec'd look/motion/keyboard contract ships with the control.
- Fix sketch: internal overlay component painted in `OnPaintForeground` (or a hosted child), Slide 180/110ms, wired to the existing search state; keep the events for hosts that replace it.

#### C-5. Intelligence popups: `Surface3` + `BorderHover` + `RadiusSm`, no Raise 2 shadow, no Pop motion [P1] [M] [NEW]
- Control/File: completion `CodeDisplay.Completion.cs:224`; hover tooltip `:451`; signature `:705`; code-action menu `CodeDisplay.CodeActions.cs:263`; symbol picker `CodeDisplay.Outline.cs:250`; diff peek `CodeDisplay.Diagnostics.cs:446`; rename box `CodeDisplay.Rename.cs:237` (`Surface2` + `Primary` 1.5px border)
- Spec §: code.md Anatomy (completion: "`SurfaceOverlay`, 1px `Border`, `RadiusLg`, Raise 2"; signature: "`SurfaceOverlay`, `Border`, `RadiusMd`, Raise 2"); design-system §5 elevation ("Popovers, menus, tooltips — Raise 2"), §7 Pop pattern; code.md Motion ("completion Pops (fade + 0.98→1 scale from the caret) 150ms in / 90ms out; signature help and diagnostic tooltips Pop 150ms")
- Current (representative): `ctx.FillRoundedRectWithBorder(px, py, boxW, boxH, Tokens.RadiusSm, Tokens.Surface3, Tokens.BorderHover, 1f);` (`Completion.cs:224`). No shadow anywhere, no enter/exit animation anywhere, `RadiusSm` (4) instead of `RadiusLg`/`RadiusMd`, `BorderHover` misused as a rest border, `Surface3` instead of `SurfaceOverlay`. Known related theme hazard: in dark Zinc-family palettes `Border` == `Surface3`, so these popup outlines vanish entirely (2026-07-02 review, ThemeManager.cs:688). Also note the popups are clamped INSIDE the control rect (`ClampPopup`), so in a small embedded editor the completion list is confined to (and can cover most of) the editor box.
- Required: `SurfaceOverlay` fill, 1px `Border`, `RadiusLg` (completion/picker) / `RadiusMd` (signature/tooltip/peek), Raise 2 shadow, Pop 150/90ms; re-filter re-renders without animation.
- Fix sketch: one shared popup-chrome helper (fill+border+shadow+radius) used by all six painters; drive a 150ms fade/scale via the existing `TransitionEngine`/frame tick on open.

#### C-6. Find-match highlight colors are hand-rolled ambers, not `HighlightFill`; current match lacks its `Primary` outline; minimap lens hand-rolls `Foreground@32` [P2] [S] [KNOWN(2026-07-08 theme-token-discipline-audit — HighlightFill row cites Rendering.cs:862); palette-amber portion NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:491` with `SyntaxTheme.cs:142-143, 187-188`; minimap lens `Rendering.cs:861-862`
- Spec §: design-system §3.6 (`HighlightFill` = "translucent `Primary` search-match mark — `Highlight`, code editor find-matches"); code.md ("Matches: `Primary` 14% fill; current match `Primary` 25% fill + 1px `Primary` outline"; minimap "viewport lens `Surface3` at 50%")
- Current: `ctx.FillRectangle(mx, my, mw, _lineHeight, i == _currentMatch ? palette.MatchCurrent : palette.MatchHighlight);` where `MatchHighlight = new(95,79,38)` and `MatchCurrent = new(156,122,48)` — opaque hardcoded ambers, accent-blind, no outline on the current match. Precision on the audit's ~862 pointer: line 862 is actually the MINIMAP viewport lens `new Color(fg.R, fg.G, fg.B, 32)` (Foreground @ 32α; spec wants `Surface3` @ 50%); the find-match fill itself is the palette pair at :491. Both need the same cure.
- Required: matches = `HighlightFill` (Primary @ 14%); current = Primary @ 25% + 1px `Primary` `DrawRectangle`; minimap lens = `Surface3` @ 50%.
- Fix sketch: add `HighlightFill` to `ThemeTokens` (audit item), replace `MatchHighlight`/`MatchCurrent` reads; scrollbar find ticks (C-11) tick in `Primary`.

#### C-7. Comments and code lens render italic; spec bans italic outright [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:323`; `CodeDisplay.InlayHints.cs:215`
- Spec §: code.md palette table ("`Syntax.Comment` ... regular weight, never italic (§11 measurement-mixing)"); D2D notes ("Use a single text-measurement API (mono, weight 400 — the palette never bolds)")
- Current: `int style = FontStyleBits(t.Kind is TokenKind.Comment or TokenKind.DocComment ? 2 : 0); // italic comments + weight` — comments draw italic while `_charWidth` metrics were measured with style 0 (`CodeDisplay.cs:740`), so italic overhang can clip at cell/clip-rect boundaries. Code lens rows also pass style `2` (italic) at `InlayHints.cs:215`.
- Required: style 0 everywhere; hierarchy from hue only.
- Fix sketch: drop the ternary at both sites.

#### C-8. Line height is 1.3×, not the spec's 1.5× (13px → 17px rows instead of 20px) [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:742`
- Spec §: code.md intro ("Body size 13px with a **1.5× line height** (code needs more air than prose; 13px → 20px rows)"); catalog row ("13px mono rows")
- Current: `_lineHeight = Math.Max((int)Math.Ceiling(h), (int)Math.Ceiling(_fontSize * 1.3f));` — 13 × 1.3 = 16.9 → 17px rows (the DWrite natural height of Consolas/Cascadia at 13px is ~16px, so the 1.3 floor wins).
- Required: 1.5× floor → 20px rows at 13px, synced to gutter (it is — both use `_lineHeight`).
- Fix sketch: change the multiplier to 1.5f; re-baseline any pixel-math tests.

#### C-9. Caret is `palette.Default` (text color), not the 2px `Primary` bar; rename-box caret is `Tokens.Foreground` [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:375`; `CodeDisplay.Rename.cs:244`
- Spec §: code.md Anatomy ("the caret is a 2px `Primary` bar blinking at the OS rate only while focused"); intro ("`Primary` marks *current* (caret, selection, current find match, selected completion row)")
- Current: `ctx.FillRectangle(cx, cy, CaretWidth, _lineHeight, palette.Default);` — width 2 is right, color is the default token text color. Blink rate is a fixed 530ms constant (`CodeDisplay.cs:162`), not the OS `GetCaretBlinkTime()`.
- Required: `Tokens.Primary.Base` caret; OS blink rate.
- Fix sketch: swap the color; read `GetCaretBlinkTime()` into `CaretBlinkMs` at focus time.

#### C-10. Selection stays full-color when focus is lost (spec: drop to `Surface3`) [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:87-99, 366`
- Spec §: code.md Anatomy ("on focus loss selections drop to `Surface3` (neutral, still visible)"); States row Selected ("On focus loss (editor) → `Surface3`")
- Current: `PaintSelection`/`PaintSelectionRange` are called for every row with no `IsFocused` branch; fill is always `palette.Selection`.
- Required: focused → Primary @ 25%; unfocused → `Tokens.Surface3`.
- Fix sketch: pick the fill once in `OnPaintContent` (`IsFocused ? selectionFill : Tokens.Surface3`) and pass it down.

#### C-11. Diagnostics: hardcoded severity colors, hint squiggles instead of dotted underline, and no scrollbar overview ticks at all [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Diagnostics.cs:77-87` (severity from `palette.Diagnostic*`, RGB literals at `SyntaxTheme.cs:150-153, 195-198`), `:146-159` (`DrawSquiggle` for every severity incl. Hint); gutter dot `Rendering.cs:157-162` (8px); overview ticks: absent (no paint site references matches/diagnostics in `PaintVScrollbar`, `Rendering.cs:894-898`)
- Spec §: code.md Anatomy ("squiggle ... `Destructive` (error), `Warning`, `Info`; hints use a 1px dotted `ForegroundSubtle` underline. Marker strip: 6px rounded dot in the matching semantic color ... Overview marks on the scrollbar strip: 2px ticks in the same colors; find matches tick in `Primary`"); catalog row ("diagnostics as squiggles plus gutter dots and scrollbar overview ticks")
- Current: severities resolve to `new(241,76,76)`-style literals, not `Tokens.Destructive/Warning/Info` (accent/palette-blind); Hint gets the same 2px squiggle in gray; gutter dot is up to 8px (`Math.Min(_lineHeight - 6, 8)`); the scrollbar strip carries no diagnostic or find ticks.
- Required: semantic tokens for severity, dotted `ForegroundSubtle` hint underline, 6px dot, 2px overview ticks (+ `Primary` find ticks) on the v-scrollbar lane.
- Fix sketch: severity switch → `Tokens.*.Base` (+ `ForegroundSubtle` hint); a tick pass after `PaintVScrollbar` mapping line→track y; dotted underline via short dashes.

#### C-12. Squiggles are re-tessellated `DrawLine` segments every frame [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Diagnostics.cs:146-159`
- Spec §: code.md D2D notes ("Squiggles are per-width cached path geometries translated per span, never rebuilt per frame")
- Current: `DrawSquiggle` loops `ctx.DrawLine(...)` per half-period per span per paint.
- Required: cached path geometry per pixel-width, translated per span.
- Fix sketch: build/cache an `ID2D1PathGeometry` zig-zag keyed by width bucket via the existing `D2DPathBuilder`.

#### C-13. Read-only viewer paints the caret and current-line band when focused [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:56-67 (current line), 121-132 (caret)` — neither gate checks `ReadOnly`
- Spec §: code.md Anatomy (caret & current line listed under "**Editing additions (when `ReadOnly` is false)**"); States Rest ("read-only ... an editor's caret is hidden until focused"), Disabled ("read-only, which keeps full color, selection, and copy but shows no caret")
- Current: `if (IsFocused && _caretBlinkOn)` draws the caret and `HighlightCurrentLine && IsFocused && ...` draws the band regardless of `ReadOnly` (both default on, `Focusable = true` always) — a focused docs snippet shows a blinking caret.
- Required: caret and current-line band only when `!ReadOnly`; focused read-only blocks scroll with arrows (already works via caret-follow) but show no caret.
- Fix sketch: add `!ReadOnly` to both gates; keep selection painting (spec allows read-only selection).

#### C-14. No focus-visible treatment (§6) on the block, copy button, or fold markers [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:640-649` (`ComputeBoxStyle` — border always `Tokens.Border`, no focus branch); no `BorderFocus` reference in any CodeDisplay partial (framework convention exists: Calendar/CheckBox/ComboBox/DataGrid/... use `BorderFocus`)
- Spec §: code.md States Focus-visible ("Tabbable when scrollable or editable: 1px `BorderFocus` + 3px accent halo at 25% alpha (embedded); a full-bleed editor's caret + current-line band are the focus signal, no ring. Copy button and fold markers get the ring individually"); design-system §6
- Current: keyboard-focusing the control changes nothing visually except (in an editor) the caret; the copy button and fold markers are mouse-only (not in the tab order at all — spec: "Tab reaches the block (when scrollable), then the copy button").
- Required: keyboard-focus ring on the bordered/embedded configuration; individually focusable + ringed copy button and fold markers; borderless full-bleed editor exempt.
- Fix sketch: focus branch in `ComputeBoxStyle` (`BorderFocus` + halo, keyboard-focus only); internal 2-stop tab sequence (block → copy).

#### C-15. Copy button: 28px, always visible, `Surface2` rest fill, no tooltip, instant/hover-bound confirmation [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:906-927` (`CopyBtnSize = 28` at `CodeDisplay.cs:49`); reset at `Input.cs:360-365`
- Spec §: code.md Anatomy ("Copy button: `CellSm` (24px) ghost icon button, 16px copy icon, `ForegroundMuted`; ... hidden until the block is hovered or focused"); States Hover ("Reveals the floating copy button ... 90ms fade in / 140ms out"; copy hover: "`Surface2` fill, icon → `Foreground`"; Pressed: "`Surface3`, instant in / 90ms out"); Motion ("icon cross-fades to a check in `Success` over 150ms, holds 2s, reverts over 150ms"); Content ("tooltip: 'Copy code'; after copying: 'Copied'"); design-system §8 ("Icon-only buttons require a tooltip")
- Current: 28px box always painted (`if (ShowCopyButton) PaintCopyButton`, `Rendering.cs:804`), rest fill `Surface2` + 1px border (ghost = transparent per spec), hover `Surface3` (one ladder step high), no pressed state, no tooltip, confirmation swaps to check instantly and reverts only on mouse-leave (`_copied = false` in `OnMouseLeave`) instead of 150ms cross-fade + 2s hold + 150ms revert. Icon size 16 and hover icon→`Foreground` are correct.
- Required: 24px ghost button, hover-revealed with 90/140ms fade, hover `Surface2`/pressed `Surface3`, tooltip pair, timed confirmation.
- Fix sketch: shrink + drop rest fill; reveal alpha from block-hover/focus; a 2s `System.Threading.Timer` (posted to `MessageLoop`) to revert `_copied`; wire the shared `Tooltip`.

#### C-16. Header strip / language chip / title do not exist [P2] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Builder/CodeDisplayBuilder.cs:23-226` (no Title/Header/Chip API), `Builder/View.cs:450-460` (`View.Code(code, language)`), no header paint site in any partial
- Spec §: code.md Anatomy ("Header strip (optional, auto-shown when a language chip or title is set): `Cell` (32px) tall, `SurfaceHeader` fill, 1px `BorderSubtle` bottom hairline ... language chip 20px, `RadiusSm`, 1px `BorderSubtle`, Small (12px) `ForegroundMuted`. Right: copy button"); Do/Don't ("**Do** show the language chip on every multi-line snippet")
- Current: nothing — the read-only Default variant (the "docs-page standard": header + gutter + fold column) cannot be built.
- Required: optional header per recipe; copy button relocates into it when present.
- Fix sketch: `Title(string)` / `ShowLanguageChip()` builder + header band painted above `_textTop` (pattern already exists for breadcrumbs, `Outline.cs:328`).

#### C-17. Completion popup metrics/content off-spec: 17px rows, max 8, min width ~94px, letter-badges, no filter-match coloring, `Palette.Selection` selected row [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Completion.cs:195-252, 256-274`
- Spec §: code.md Anatomy ("Rows `CellSm` (24px): 16px kind icon (`ForegroundMuted`), mono 13px label (`Foreground`, filter-matched characters colored `Primary` — never bolded), right-aligned Small `ForegroundSubtle` detail. Width 260–480px, max 9 rows then scroll. Selected row: `Primary` 14% fill + `Foreground`"); catalog row promises "filter-match highlighting"
- Current: `maxVisible = 8` (:195), `itemH = _lineHeight` ≈17px (:197), `boxW = Math.Clamp(..., (int)(_charWidth * 12), 460)` ≈94–460px (:212); kind glyph is a one-LETTER text badge colored from the syntax palette (:232-233, :256-274) not a 16px `ForegroundMuted` icon; the label draws in one flat color — no `Primary` filter-match characters (:234); selected row fills `Palette.Selection` (hardcoded blue) (:231) instead of `SelectionFill` (Primary 14%); detail is `ForegroundMuted` mono 13 (:243) vs Small `ForegroundSubtle`.
- Required: per spec recipe above.
- Fix sketch: `itemH = Tokens.ControlHeightSm`; 9 rows; width clamp 260–480; `IconPainter` kind glyphs; per-char `Primary` runs for the matched prefix (prefix-match makes this a single leading run — no substring overdraw); selected row = SelectionFill.

#### C-18. Signature help: active parameter via double-draw overdraw in `Palette.Keyword`, no `Primary` pill, no overload pager [P2] [M] [KNOWN(2026-07-02 render-theme-review, Completion.cs:712 — double-draw); pill/pager portions NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Completion.cs:690-726`
- Spec §: code.md Anatomy ("Active parameter: `Primary` text on `Primary` 14% `RadiusSm` pill. Overload pager left: '1 of 3' Caption `ForegroundSubtle` with up/down chevrons"); D2D notes ("never draw the full line then overlay recolored substrings (offset ghosting)")
- Current: draws the whole label `ForegroundMuted` (:706) then re-draws the active-param substring at a computed x in `Palette.Keyword` (:712-724) — the documented ghosting anti-pattern; no pill, no pager; mono 13 vs spec mono 12.
- Required: three runs (before/active/after) drawn once each; active run `Primary` on a `SelectionFill` `RadiusSm` pill; pager when >1 signature.
- Fix sketch: split the label at the param span; pill behind the middle run; "i of n" Caption + chevrons at left.

#### C-19. Fold affordances: always-on 14px chevrons in `palette.Gutter`, bare "⋯" collapse marker, no fold animation, no keyboard toggle [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:163-177`; `CodeDisplay.Folding.cs:479-487`
- Spec §: code.md Anatomy ("Fold column: 16px wide; 12px chevron glyphs (`ForegroundSubtle`) on foldable lines, shown only while the gutter is hovered — collapsed markers stay visible"; "A collapsed fold renders an inline `…` pill: `Surface2` fill, `RadiusSm`, `ForegroundMuted`, `SpacingXs` horizontal padding"); Motion ("Fold/unfold: Unfold pattern — height eases 150ms with content clipped, chevron rotates in sync"); Keyboard ("Enter/Space on a fold marker toggles it")
- Current: chevrons paint for every foldable line whether or not the gutter is hovered (`Rendering.cs:163`), 14px (`const int chev = 14`), colored `palette.Gutter` literal; the collapsed marker is `ctx.DrawText("⋯", _fontFamily, _fontSize, 0, palette.Gutter, ...)` (`Folding.cs:486`) — no pill fill/radius/padding, low-contrast gray for meant-to-be-seen content (contrast rule: content glyphs use `ForegroundMuted`+); fold/unfold snaps (row map rebuild only); no keyboard fold toggle exists (mouse-only, `Input.cs` has no such key).
- Required: hover-revealed 12px `ForegroundSubtle` chevrons (collapsed ones persistent), `Surface2`/`RadiusSm`/`ForegroundMuted` pill, 150ms Unfold ease, Enter/Space toggle for a keyboard-reachable marker.
- Fix sketch: gutter-hover flag gates chevron alpha (90ms fade); `FillRoundedRect` behind the ellipsis; height animation is L-effort — acceptable to stage it, but the pill/color/hover parts are S.

#### C-20. Sticky-scroll band is `Surface2` + `BorderSubtle` hairlines — vanishes against the well in light mode [P2] [S] [KNOWN(2026-07-02 render-theme-review, Folding.cs:453)]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Folding.cs:453, 474-475`
- Spec §: code.md Anatomy ("Sticky scroll: up to 5 pinned scope headers at the top, editor surface + 1px `BorderSubtle` bottom hairline")
- Current: `ctx.FillRectangle(contentArea.X, y, bandW, _lineHeight, Tokens.Surface2);` — prior review measured `Surface2` ≈ `SurfaceSunken` in light mode and the `BorderSubtle` separator invisible in both modes. Spec wants the band on the editor surface itself (`SurfaceSunken`) with only the bottom hairline distinguishing it — which also needs a visible hairline token pairing.
- Required: band = editor surface (`SurfaceSunken`), 1px `BorderSubtle` bottom hairline that actually contrasts (token-level fix; same family as the Border==Surface3 palette collisions).
- Fix sketch: fill with `Tokens.SurfaceSunken`; hairline `Tokens.Border` until the BorderSubtle token values are re-tuned.

#### C-21. Ctrl+M "tab moves focus" escape hatch missing; Tab always consumed while editable [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:636` (`WantsTabKey => !ReadOnly && IsFocused`); `CodeDisplay.Input.cs:727-732` (Tab → indent, unconditional); no 0x4D handler
- Spec §: code.md Keyboard ("Tab is consumed for indentation; Ctrl+M toggles 'tab moves focus' so keyboard users can escape, and the editor announces the mode change via its status row"); design-system §10 full keyboard operability
- Current: a keyboard user focused in an editable CodeDisplay cannot leave with the keyboard (no Ctrl+M, no F6-style escape); there is also no status row to announce a mode change.
- Required: Ctrl+M toggle flipping `WantsTabKey`; some visible mode indication.
- Fix sketch: `_tabMovesFocus` flag; `case 0x4D when ctrl:`; expose state via `StateChanged` so hosts/status bars can show it.

#### C-22. Inlay-hint pills: `Surface3` + `ForegroundMuted` + 13px + 3f radius (spec: `Surface1` + `ForegroundSubtle` + Caption 11 + `RadiusSm`) [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.InlayHints.cs:120-121`
- Spec §: code.md Anatomy ("Inlay hints: inline pill ... mono Caption (11px), `ForegroundSubtle` on `Surface1`, `RadiusSm`, `SpacingXs` horizontal padding")
- Current: `ctx.FillRoundedRect(..., 3f, Tokens.Surface3); ctx.DrawText(h.Text, _fontFamily, _fontSize, 0, Tokens.ForegroundMuted, ...)` — full code size, one surface too high, literal 3f radius. (Width math derives from `_charWidth` at 13px, so a size change also touches `InlayWidth`.)
- Required: per spec recipe (noting spec's own tension: `ForegroundSubtle` "yet ≥ 4.5:1" — §10 says Subtle doesn't clear 4.5:1; flag upstream).
- Fix sketch: `Tokens.Surface1`, `Tokens.ForegroundSubtle`, 11px (with its own char-width for `InlayWidth`), `Tokens.RadiusSm`.

#### C-23. Code lens: italic mono 13px, `Primary` at rest for any commanded lens (not hover), mixed with C-7 [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.InlayHints.cs:209-216`
- Spec §: code.md Anatomy ("Code lens: one 20px row above the symbol — UI font Caption (11px), `ForegroundMuted` links separated by `SpacingSm` gaps; hover turns a link `Primary`")
- Current: `var color = lenses[i].Command is not null ? Tokens.Primary.Base : Tokens.ForegroundMuted; ... ctx.DrawText(text, _fontFamily, _fontSize, 2, color, ...)` — mono (not UI font), 13px (not Caption 11), italic style 2, and every clickable lens is permanently accent-colored instead of on hover.
- Required: UI font Caption 11, `ForegroundMuted` rest, `Primary` on hover only, no italic.
- Fix sketch: track hovered lens index in `OnMouseMove` (hit math already exists in `InvokeCodeLensAt`); use `Tokens.FontFamily`.

#### C-24. Bracket visuals: 1px outline instead of `Primary` 14% pair fill; depth-colorization adds 3 extra hues via glyph overdraw [P3] [M] [double-draw KNOWN(2026-07-02 render-theme-review, Rendering.cs:273); treatment NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:637-650 (outline `palette.BracketMatch`), 238-289 (overdraw in `BracketColors` gold/orchid/blue, `SyntaxTheme.cs:149/194`)`
- Spec §: code.md ("bracket-match `Primary` at 14% fill behind the pair"); palette ("Eight hues, hard cap"); D2D notes (no substring overdraw)
- Current: caret-adjacent match draws a 1px gray outline; bracket-pair colorization (default ON, `CodeDisplay.cs:71`) re-draws each bracket glyph over the already-painted token glyph in a 3-color cycle — the documented ghosting pattern plus three off-palette hues.
- Required: match = SelectionFill-style fill behind both cells; colorization either drops to spec palette hues or (simplest) defaults off pending a spec'd recipe; painted as the token run's own color, never overdraw.
- Fix sketch: replace outline with two `FillRectangle` SelectionFill cells; feed depth color INTO `PaintLine`'s per-token color override instead of a second draw.

#### C-25. Minimap: single-color bars, not cached; lens color hand-rolled [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:830-863`
- Spec §: code.md Anatomy ("Minimap (optional): 64px right strip; token-colored 2px blocks at 60% alpha; viewport lens `Surface3` at 50%"); D2D notes ("Render the minimap to a cached bitmap invalidated on edit/scroll-range change, not per frame")
- Current: every bar is `Tokens.ForegroundMuted` (:839); lens is `Foreground` @ 32α (:861-862); the whole strip re-rasterizes per paint. Width 64 matches spec (`CodeDisplay.cs:77`).
- Required: token-colored 60% bars, `Surface3` 50% lens, cached bitmap.
- Fix sketch: reuse `_lineTokens` colors per bar segment; cache via a render-target bitmap keyed on `_docGeneration` + scroll-range.

#### C-26. Read-only block radius is `RadiusMd`; spec says `RadiusLg` [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CodeDisplay.cs:647`
- Spec §: code.md Anatomy ("`RadiusLg` corners for a read-only or embedded block — a full-bleed editor filling a pane drops the border and radius"); Variants ("Editor — Embedded ... bordered, `RadiusMd`")
- Current: `Radius = new CornerRadius(Tokens.RadiusMd)` unconditionally. (`ShowBorder=false` handles full-bleed border removal but radius stays.)
- Required: read-only → `RadiusLg`; embedded editor → `RadiusMd`; full-bleed → 0.
- Fix sketch: branch on `ReadOnly`/`ShowBorder` in `ComputeBoxStyle`.

#### C-27. Empty state and busy skeleton missing [P3] [S] [NEW]
- Control/File: no paint site (grep "Nothing to show"/skeleton: none in CodeDisplay partials)
- Spec §: code.md Content ("Empty state (no code set): centered `ForegroundMuted` line 'Nothing to show yet'"); States Busy ("Skeleton: `Surface2` bars, `RadiusSm`, 12px tall, staggered widths (90/70/85/40/60%), one per line row")
- Current: empty document renders a bare well with gutter "1"; no busy affordance exists.
- Required: per spec.
- Fix sketch: early-out in `OnPaintContent` when `LineCount==1 && line empty`; `Busy` flag painting static staggered bars.

#### C-28. Sundry token-discipline literals in editor furniture [P3] [S] [NEW; gutter-separator invisibility KNOWN(2026-07-02 render-theme-review, Rendering.cs:195)]
- Control/File / Current:
  - `Rendering.cs:195` — gutter/text separator `Tokens.BorderSubtle`: prior review measured it invisible in both modes; the new spec has NO separator line at all (gutter uses "`SpacingSm` gap to the fold column") — delete rather than re-color.
  - `Rendering.cs:155` — bookmark bar `Tokens.Primary.Base`: bookmarks are not "current"; Primary is reserved for current-marking (code.md intro). Suggest `Info.Base` or `ForegroundMuted`.
  - `SyntaxTheme.cs:147/192` — `Ruler` literal grays; `154-156/199-201` — `Diff*` literals (diff bars should ride `Success`/`Info`/`Destructive` semantics).
  - `CodeActions.cs:236` — lightbulb hover `Tokens.Warning.Base` (semantic token, but amber-on-hover for a neutral affordance is off-contract; hover should step surface/foreground, not semantics).
  - `Outline.cs:328-353` — breadcrumbs bar `Surface2` + mono 13 for UI labels (UI font per §4).
  - `InlayHints.cs:120` — radius literal `3f` (→ `RadiusSm`), `Completion.cs` popup paddings 2/4/6/8 literals (→ Spacing tokens).
  - `VisualTreeRenderer.cs:62-63` — disabled dim is `0.5f`, spec `DisabledOpacity` = 0.45 (framework-wide, affects the editor's Disabled state; border also doesn't drop to `BorderSubtle`).
- Spec §: design-system §3.6 ("no control writes the literal"), §12 governance
- Fix sketch: mechanical token swaps; delete the separator.

#### C-29. Known rendering/measure bugs still present (re-verified at current line numbers) [P2] [M] [KNOWN(2026-07-02 render-theme-review)]
- `CodeDisplay.MultiCaret.cs:449-455` — `VisualPositionFromPoint` still maps y with raw `(y - _textTop + _scrollY) / _lineHeight`, ignoring folds/wrap/lens rows; Shift+Alt box-drag below a collapsed fold lands carets on the wrong lines. STILL PRESENT.
- `CodeDisplay.Rendering.cs:490` (and same defect at `:610` for occurrences) — match/occurrence highlight width `(vEnd - vStart) * _charWidth` omits the inlay-shift delta that selection painting adds (`:363`); highlights under-cover spans containing a hint chip. STILL PRESENT.
- `DWriteTextMeasurer` measures with the system font collection while `Direct2DDrawingContext` draws with `FontRegistry.CollectionFor` — private fonts (e.g. a registered Cascadia Mono file, relevant once C-1 lands) measure as fallback but draw real, corrupting `_charWidth` column math. STILL PRESENT (framework-level).
- FIXED since that review: completion-popup mispositioning under folding/wrap (old `Completion.cs:217`) — the popup now anchors via `LineYCol`/`ColX`, which map through `LineColToRow` (`CodeDisplay.Folding.cs:337-363`). Mark FIXED.
- NEW small bug found this pass: `OnLostFocus` (`CodeDisplay.Input.cs:382-392`) dismisses completion/hover/signature/symbol-picker but NOT the code-action menu (`_codeActionMenuActive`) or an active rename box — both keep painting on an unfocused editor and eat the next keystrokes when refocused.

### Demo/test gaps

- **Demo find bar contradicts the spec's anatomy**: `CodeEditorDemos.cs:229-273` assembles a static external row (TextBox + three CheckBoxes + icon buttons) above the editor — once C-4 lands, the demo should showcase the built-in floating bar instead. No demo of: header strip/language chip (feature missing), disabled or invalid embedded editor, empty state, busy skeleton, Compact (12px) read-only variant, focus-visible ring.
- **Tests are behavior-rich but conformance-blind**: 25+ files (`tests/Darkraise.Tests/Win32UI/CodeDisplay*.cs`) cover editing/folding/completion logic, but none pins a chrome color to a token (caret=Primary, selection accent-reactive, popup surface=SurfaceOverlay), none asserts the 1.5× line height, none covers focus-loss selection color or read-only caret suppression. A small "theme conformance" fixture asserting paint-time colors against `ThemeManager.Tokens` under two palettes would lock C-2..C-6 in.
- The catalog row promises "filter-match highlighting" in completion and "scrollbar overview ticks" — neither is implemented (C-17, C-11): catalog and code must reconverge one way or the other.

---

## Section L — Media/motion + motion audit — findings

### Coverage note

Part A reviewed all seven category controls against `docs/win32ui/design/media-motion.md` (working tree) and design-system §7/§8/§11: `Icon.cs`, `QrCode.cs`, `SignaturePad.cs`, `CountdownTimer.cs`, `Animate.cs`, `Transition.cs`, `ImageView.cs`, plus `IconBuilder.cs`, `AnimateBuilder.cs`, `IconPainter.cs` (spot), `ImageDecoder.cs` (spot), and the Graphics engine trio `FrameScheduler.cs`, `TransitionEngine.cs`, `VisualTreeRenderer.cs`, `OverlayMotion.cs`. Part B swept `src/Darkraise.Win32UI/Controls/**` + `Graphics/**` for ms literals in animation positions, reduced-motion plumbing, and marker-slide motion. `Marquee.cs` was pulled into scope because it is a media-category ambient loop the catalog marks for removal.

Verified FIXED since the 2026-07-02 render/theme review (no findings filed): ImageView checkerboard now uses `Tokens.Surface1`/`Surface3` (ImageView.cs:227-228); ImageView one-explicit-axis measure no longer collapses to 0 (ImageView.cs:247-256); QrCode Inverted palette now `Tokens.Background` on `Tokens.Foreground` (QrCode.cs:224-239) — max-contrast pair, the light-mode invisibility is gone. Slider diamond-thumb detachment under Transition/Animate effect space (2026-07-02:461) is range-pickers scope; cross-referenced only.

Out of scope, noted in passing: CarouselTransition (containers), TabControl content slide + SegmentedControl (selection/navigation), overlay controls' own §7 pattern fixes (overlays) — durations inventoried here for the DRUI020 swap regardless of owner.

All paths below are relative to `D:\Repositories\Personal\darkraise-framework\`.

---

### Findings

#### M-1. CountdownTimer hardcodes "Consolas"; no `FontFamilyMono` token exists [P2] [S] [KNOWN(2026-07-08-theme-token-discipline-audit.md:52,105)]
- Control/File: `src/Darkraise.Win32UI/Controls/CountdownTimer.cs:55` and `:72`
- Spec §: media-motion CountdownTimer anatomy ("Cascadia Mono (fallback Consolas)"), design-system §12 (no string font families in control code)
- Current: `ctx.DrawText(text, "Consolas", Tokens.FontSizeXl, …)` (line 55) and `Renderer.MeasureText("00:00:00", "Consolas", …)` (line 72). NOT fixed. `ThemeTokens.cs` has `FontFamily` (line 143, "Segoe UI") but no `FontFamilyMono` — the token itself is still missing.
- Required: `Tokens.FontFamilyMono` = "Cascadia Mono" with Consolas fallback; consume it here (and in `CodeDisplay.cs:60/559`, `Kbd.cs:61/87` per the token audit).
- Fix sketch: add `public string FontFamilyMono { get; init; } = "Cascadia Mono";` to ThemeTokens (font-fallback handling in DWrite factory), replace both literals.

#### M-2. CountdownTimer stays registered with FrameScheduler while paused/elapsed — window repaints at 120fps forever [P1] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CountdownTimer.cs:101-109` (registers once in `ArrangeOverride`, no unregister until dispose), `:79-99` (`OnFrameTick` early-returns when `!IsRunning` but stays registered); `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:91-92` (`if (… _continuousControls.Count > 0) _owner.InvalidateVisual();`), `:113-121` (`StopIfIdle` only when the sets are empty)
- Spec §: media-motion CountdownTimer D2D notes ("Register with FrameScheduler as continuous only while IsRunning; unregister on pause, elapsed, and dispose"), design-system §11 (continuous per-frame effects must stop when idle)
- Current: once arranged, a CountdownTimer keeps the 8ms timer + `timeBeginPeriod(1)` alive and forces a full-window `InvalidateVisual()` every tick even when paused, elapsed, or never started (`IsRunning` defaults false). Two always-running instances in the demo page make this the steady state of the media page.
- Required: registered only while `IsRunning`; scheduler idles on pause/elapsed.
- Fix sketch: register in `Start()` (and in `ArrangeOverride` only if `IsRunning`), unregister in `Pause()`, on elapsed (where `IsRunning = false` is set, line 90), and in `OnDisposing`. Same pattern ToggleSwitch already uses (`ToggleSwitch.cs:207-242`).

#### M-3. CountdownTimer mixes bold-style-flag drawing with weight-threshold measuring [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CountdownTimer.cs:57` (`fontStyle: 1` on DrawText) vs `:72` (`MeasureText(…, fontWeight: 700)`)
- Spec §: design-system §11 budgeted ("use one measurement API per control — bold measured with the style flag differs from weight-threshold measurement and clips tails"); media-motion CountdownTimer D2D notes repeat it verbatim; spec digits weight is 600, not bold-flag 700
- Current: draw and measure use different weight parameterizations — the exact clipping class documented in §11 — and both use bold/700 where the spec says weight 600.
- Required: same API and same weight (600) for measure and draw.
- Fix sketch: draw and measure via the weight-parameterized API with `fontWeight: 600`; keep the `00:00:00` reservation (already correct at line 72).

#### M-4. CountdownTimer implements none of the spec's variants/states (Ring, caption, Warning/Elapsed/Paused colors, 240ms reset refill) [P2] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/CountdownTimer.cs` (whole control is 117 lines: digits + tick only)
- Spec §: media-motion CountdownTimer variants table (Digits Sm/Md, Ring Sm/Md), states table (Paused 45%, Warning ≤20%/≤10s recolor over 150ms + caption change, Elapsed `Destructive` + "Time's up"), motion ("On Reset the arc refills over 240ms")
- Current: single digits rendering at `Tokens.FontSizeXl` (not the spec's Display 28/Title 16 steps), color always `Tokens.Foreground` (line 58), no ring, no caption, no threshold recolors, `Reset()` (lines 39-42) just reassigns `Remaining`.
- Required: the variant/state surface above; Ring Sm must keep 12px digits `Foreground` (contrast rule).
- Fix sketch: add `CountdownVariant` (DigitsSm/DigitsMd/RingSm/RingMd) + `Caption`; compute threshold state in `OnFrameTick`; arc = stroked arc path, 3px round caps, `Primary.Base` over `Surface3` track; drive the reset refill through a 240ms tween. Sequence after M-2 so pause/elapsed lifecycle is right first.

#### M-5. Icon defaults to 24px and never derives stroke from size (§8: 16/20 sizes, stroke = size ÷ 8, clamp 2px at 32+) [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Icon.cs:16` (`_iconSize = 24f`), `:18` (`_strokeThickness = 2f` fixed), `:102` (`scale = _iconSize / 24f` — geometry scales, stroke doesn't)
- Spec §: design-system §8 (16px in controls, 20px nav, stroke 2px at 16px scaled proportionally); media-motion Icon stroke table (16→2, 20→2.5, 32+→clamp 2)
- Current: default size 24 is not a sanctioned size at all; a 20px icon strokes at 2px (spec 2.5), a 48px illustration also strokes 2px (coincidentally correct only because the default never scales). Callers get spec-conformant output only by manually setting both `IconSize` and `StrokeThickness`.
- Required: default 16; stroke auto = `IconSize / 8f` clamped to 2f for `IconSize >= 32`, with the explicit `StrokeThickness` setter as override.
- Fix sketch: change the field defaults, make `_strokeThickness` nullable (`float? _strokeOverride`), resolve effective stroke in `OnPaintContent`. Audit demo/dialog call sites that relied on the 24px default.

#### M-6. Icon.IconSize setter still doesn't RequestHostLayout [P2] [S] [KNOWN(2026-07-02-render-theme-review.md:474)]
- Control/File: `src/Darkraise.Win32UI/Controls/Icon.cs:37-48` — setter does `InvalidateCachedPath(); Invalidate();` only, while `MeasureOverride` (line 156-160) returns `_iconSize`
- Spec §: framework invariant (size-affecting props need `RequestHostLayout`, cf. design-system §13)
- Current: unchanged since the 2026-07-02 review — runtime size changes repaint into the stale arranged slot.
- Required / Fix sketch: add `RequestHostLayout()` in the `IconSize` setter (compare `QrCode.Size`, QrCode.cs:82-92, which does this correctly).

#### M-7. Icon `ThemeColor.Default` resolves to the global `Foreground`, not the host's effective text color [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Control.cs:936-946` (`_ => Tokens.Foreground`), `src/Darkraise.Win32UI/Controls/Icon.cs:89` (`ResolveIconColor()` = override → caption adoption → `ResolveColor(Color)`)
- Spec §: media-motion Icon variants ("default inherits the effective text color of its context (`ThemeColor.Default`)"), §8 ("icon color follows the text color next to it")
- Current: the only contextual inheritance implemented is the WindowTitleBar caption adoption (Icon.cs:134-142). An Icon inside a hovered menu row, a primary button, or any host with non-default foreground stays `Tokens.Foreground` (disabled dimming works, but only because the renderer dims the whole subtree, VisualTreeRenderer.cs:61-66). In practice most hosts paint glyphs themselves via `IconPainter`, which masks this; standalone `Icon` children do not follow.
- Required: `Default` = nearest ancestor's effective foreground.
- Fix sketch: an `EffectiveForeground` virtual on Control (walk parents, cached, invalidated on theme/state change), consumed by `ResolveIconColor` before falling back to `Tokens.Foreground`.

#### M-8. Icon glyph origin not pixel-snapped — 2px strokes can blur [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Icon.cs:100-101` — `float x = contentArea.X + (contentArea.Width - _iconSize) / 2f;` lands on .5 whenever the slack is odd; `ctx.Translate(x, y)` at :116
- Spec §: media-motion Icon D2D notes ("Pixel-snap the glyph's translated origin at 1× scale so 2px strokes don't land on half-pixels and blur")
- Fix sketch: `MathF.Round(x)` / `MathF.Round(y)` before the translate (at 1× DPI scale).

#### M-9. QrCode Accent palette has no ~4:1 contrast gate — light accent presets produce unscannable codes [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:224-231` — `QrPalette.Accent => Tokens.Primary.Base` unconditionally; patch stays white (`:233-239`)
- Spec §: media-motion QrCode variants ("Accent … permitted only when the accent preset is dark enough to hold ~4:1 against the patch — light presets must fall back to Classic"), keyboard/accessibility ("modules must hold ≥ 4:1 … custom Foreground colors must be checked before use")
- Current: a light accent (e.g. yellow-ish preset) renders low-contrast modules on the white patch; custom `Foreground` is likewise unchecked.
- Fix sketch: compute WCAG contrast (`ColorHelper` luminance already exists in Theming) between effective fg and `BgColor`; below 4:1 fall back to the Classic near-black. Same check for user-set `Foreground` (fallback or debug assert).

#### M-10. QrCode scan patch has no rounding and no light-surface outline [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:288` (`ComputeBoxStyle() => BoxStyle.Default`), `:292` (patch drawn as a square `FillRectangle` over the content area)
- Spec §: media-motion QrCode anatomy ("always-light rounded rectangle (`RadiusLg` 8, clamped)… on light surfaces add a 1px `BorderSubtle` outline so the patch edge doesn't vanish")
- Fix sketch: move the patch fill into `ComputeBoxStyle` (`Background = BgColor, Radius = RadiusLg`, conditional `BorderSubtle` when the theme is light), keep `OnPaintContent` for modules only; clamp radius per §5 before D2D.

#### M-11. QuietZone unclamped — spec floor is 4, max 8; the demo ships 1 and 10 [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:94-104` (setter accepts any int); `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs:209` (`QuietZone = 1`), `:225` (`QuietZone = 10`)
- Spec §: media-motion QrCode anatomy ("This is a scannability floor: never below 4; offer up to 8")
- Fix sketch: `Math.Clamp(value, 4, 8)` in the setter; rework the demo row to 4/6/8.

#### M-12. QrCode empty and invalid states render nothing (spec: placeholder icon + caption; message on encode failure) [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:290-296` — empty text or `_encodeFailed` → background fill, `return;`
- Spec §: media-motion QrCode states table (Empty: centered 32px `QrCode` icon in light-palette `ForegroundSubtle` + "Nothing to encode yet"; Invalid: `TriangleAlert` in `Destructive` + "Content is too long to encode"; never a partial matrix)
- Current: never renders a partial matrix (good), but the placeholder/message layer is absent — an empty code is an unlabeled white square.
- Fix sketch: paint the icon via `IconPainter`/`IconData` path + Small/12 caption inside `OnPaintContent` for the two states.

#### M-13. QrCode Text change swaps instantly — spec requires a 150ms cross-fade [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:46-58` — `Text` setter nulls `_matrix` and `Invalidate()`s
- Spec §: media-motion QrCode motion ("On Text change the new matrix cross-fades in over 150ms (state duration)… Reduced motion: swap instantly")
- Fix sketch: keep the previous matrix, tween a 0→1 opacity for the new one via a short `IFrameTickable` registration (unregister at settle, §11); gate on the reduced-motion flag once M-27 lands.

#### M-14. QrCode center content: ratio clamp 0.3 exceeds spec 0.25; backing radius/pad are proportional, not tokens; no ECC gate [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:196-207` (`Clamp(value, 0.05f, 0.3f)`), `:345-350` (`pad = side * 0.12f`, radius `pw * 0.15f`), no ECC check anywhere for Dots modules or center
- Spec §: media-motion QrCode variants ("`CenterRatio` ≤ 0.25… backing (`RadiusSm` 4) padded `SpacingXs` (4)… REQUIRES error correction H at ratio > 0.2, Q at ≤ 0.2"; Dots "require error correction Q or better")
- Fix sketch: clamp to 0.25; use `Tokens.RadiusSm`/`Tokens.SpacingXs`; auto-promote `ErrorCorrection` (or debug-assert) when Center is set or ModuleShape is Dots.

#### M-15. QrCode issues one fill call per module instead of batched path geometry [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/QrCode.cs:311-330` — per-module `FillEllipse`/`FillRoundedRect`/`FillRectangle` in a nested loop
- Spec §: media-motion QrCode D2D notes ("Batch module fills into one path geometry per color… (a v10 code is ~3000 modules)… build once per matrix and cache; rebuild only on text/style change")
- Fix sketch: build an `IPathBuilder` per (matrix, shape) on encode, cache like Icon's path cache, fill once per paint.

#### M-16. SignaturePad is missing the baseline, placeholder, variants, keyboard, and §6 states [P2] [L] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/SignaturePad.cs` — `ComputeBoxStyle` (:96-103) is static (`Tokens.Border`, no hover/focus/invalid handling); no baseline/placeholder drawing in `OnPaintContent` (:105-122); no `OnKeyDown` at all; no Read-only/Compact modes; no minimum-size enforcement (spec min 280×120)
- Spec §: media-motion SignaturePad anatomy (dashed baseline at 72% height + "×" glyph, "Sign here" placeholder), variants (Default/Compact/Read-only), states (Hover `BorderHover` 90/140, focus-visible halo, Invalid destructive border + message), keyboard (Ctrl+Z undo, Delete/Backspace clear)
- Current: the ink capture core (clamping, capture, single-dot render, undo/clear, PNG export excluding guides) is solid and spec-clean; everything around it is absent. Export parity holds trivially since there is no baseline to exclude yet.
- Fix sketch: baseline + placeholder in `OnPaintContent` (light-palette literals are the sanctioned exception here — mark `[ThemeExempt]` when DRUI020 lands); `IsHovered`/`IsFocused` branches in `ComputeBoxStyle`; `OnKeyDown` for Ctrl+Z/Delete; `ReadOnly` bool + `Compact` preset. The action row (Undo/Clear ghost buttons) belongs to a builder/demo recipe, not the control.

#### M-17. SignaturePad.Clear() is instant — spec: fade strokes out over 150ms, then fire Changed [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/SignaturePad.cs:76-84`
- Spec §: media-motion SignaturePad motion ("'Clear' fades all strokes out over 150ms (state duration) so the wipe reads as caused, then fires Changed; reduced motion clears instantly")
- Fix sketch: 150ms ink-opacity tween via temporary FrameScheduler registration; clear + `Changed` at settle; snap under reduced motion (M-27).

#### M-18. Animate: one 1000ms default for every preset — Pulse must cycle at 2000ms; Duration is an open knob the spec forbids [P2] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Animate.cs:26-27` (`Type` + `Duration = TimeSpan.FromSeconds(1)` independent); `src/Darkraise.Win32UI/Builder/AnimateBuilder.cs:12-16` (free `Duration(…)` passthrough); demo overrides at `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs:1069` (Spin 1.2s), `:1082` (Pulse 1.5s)
- Spec §: media-motion Animate variants table (Spin 1000 / Pulse 2000 / Ping 1000 / Bounce 1000; "Duration is fixed per preset; do not slow presets down for drama")
- Current: Pulse runs at half its sanctioned cycle by default, and the public setter + builder + demo all normalize per-call tuning.
- Fix sketch: derive cycle from `Type` (switch), demote `Duration` to internal/remove from the builder (or keep with a debug warning); fix the demo cells to preset defaults.

#### M-19. Animate deactivation snaps mid-cycle; disabled child does not force the wrapper inactive [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Animate.cs:30-44` (`IsActive = false` → `StopAnimation()` + `Invalidate()`; `ApplyAnimationTransform` (:83-88) early-returns, so the transform jumps to identity); no `Enabled` check anywhere
- Spec §: media-motion Animate states ("Inactive: Transform resets to identity over one 90ms fade (no mid-air freeze)"; "Disabled child … the wrapper must be set inactive too")
- Current: a Bounce stopped at peak teleports −6px to rest in one frame; a disabled child keeps spinning.
- Fix sketch: on deactivate, run one 90ms progress-to-identity tween before unregistering; check `Child.Enabled` (and own `Enabled`) in `StartAnimation`/`ArrangeOverride`.

#### M-20. Animate preset shapes off-spec: Ping echo is a scaled child copy (spec: stroked circle), Ping easing linear (spec ease-out), Pulse floor 50% (spec 55%) [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Animate.cs:136-143` (Ping = scale sandwich on the re-rendered child), `:148` (`NeedsDualRender`), `:158-170` (`Pulse => 0.75f + 0.25f * cos` → dips to 0.50; `Ping => 0.75f * (1f - _progress)` — linear)
- Spec §: media-motion Animate variants ("Ping: A scaling, fading echo ring…"), D2D notes ("Ping's echo is drawn as a stroked circle whose opacity animates (never blur radius)"), motion ("Pulse Opacity 100% → 55% → 100%… Ping ease-out")
- Current: dual-render base-then-echo structure is right (VisualTreeRenderer.cs:87-97 renders the static base first); the echo body and curves diverge from spec.
- Fix sketch: replace Ping's dual child render with a stroked-ellipse overlay in `OnPaintForeground` (radius `(1+p)·childR`, opacity `EaseOut(1-p)·0.75`); Pulse floor 0.55; keep Spin linear.

#### M-21. Transition Scale world-pivot child-drift defect — FIXED in the shared renderer path [P1→closed] [—] [FIXED(project 2026-06 dialog-anim-drift work)]
- Control/File: `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:105-121` — the effect is applied once (`effect.ApplyEffectTransform(ctx, w, h)` at :119, `childEffectSpace = true` at :120), then every child offset is mapped through the live transform in `RenderNode` (:34-44: `TransformPoint(0,0)` vs `TransformPoint(node.X, node.Y)`, translate by the delta) so the subtree stays rigid under the zoom. `Transition.cs:117-127` + `:164-179` pivot the scale on the child's center taken to world space via `ctx.TransformPoint` (same in `Animate.cs:96-120`, `OverlayMotion.cs:47-55`).
- Verification: this is the renderer-level composition fix (equivalent to composing the zoom after the child translate about a world pivot); Slide's box clip is applied in node space before the transform (:108-111) and only while animating (`Transition.cs:150`).
- Residual (P3, NEW): the effect's own `ctx.Translate(dx, dy)` offsets for Fly/Slide (Transition.cs:133, :144) and Bounce (Animate.cs:133) post-multiply in world space and are NOT scaled by ancestor transforms — under a `Viewbox` (or any scaled ancestor) Fly distance is visually halved at 2× and Slide's travel no longer covers the scaled child extent, so the clip reveal under-travels. Fix sketch: map the offset vector through the transform's linear part (`TransformPoint(dx,dy) − TransformPoint(0,0)`) before translating.

#### M-22. Transition timing model contradicts §7: 300ms symmetric ease-in-out, no 60% exit, no ease-out entrance; Scale from 0.85; Distance default 24; child stays interactive during leave [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Transition.cs:35` (`Duration = 300ms`, one value both directions), `:181-186` (smoothstep with the comment "symmetric ease-in-out so enter and leave feel identical" — the spec says the opposite), `:190-213` (`OnFrameTick` steps the same duration both ways), `:121` (`0.85f + 0.15f * e` — spec scale start 0.96), `:38` (`Distance = 24f` — spec default `SpacingLg` 16), `:205-212` (child hidden only at leave settle — spec: input stops at leave start)
- Spec §: design-system §7 (ease-out entrances cubic-bezier(0.16,1,0.3,1), exits accelerate at ~60%); media-motion Transition states/motion (enter 180 ease-out / leave ~110 ease-in; 240/145 card-scale; stagger 30ms cap 150; focus moved out before hiding)
- Fix sketch: `EnterDuration`/derived `LeaveDuration = 0.6×`; asymmetric easing (ease-out on enter, ease-in on leave); scale start 0.96; Distance 16 clamped 8–24; set `Child.IsHitTestVisible = false` at leave start; stagger + focus hand-off are follow-on features.

#### M-23. ImageView: `PixelPerfect` is inert and contain-fit is not floored to whole device pixels [P3] [S] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/ImageView.cs:36` ("currently informational"), `:200-208` (float `dw/dh/dx/dy` straight into `DrawImageData`)
- Spec §: media-motion ImageView D2D notes ("Contain-fit math floors to whole device pixels so the image edge stays crisp; `PixelPerfect` signals nearest-neighbour intent")
- Fix sketch: floor `dw/dh` and round `dx/dy`; plumb an interpolation-mode flag through `DrawImageData` (D2D `D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR`).
- Note (conformance positives): decode path is GDI+ premultiplied BGRA (`ImageDecoder.cs:7,15` — `PixelFormat32bppPARGB = 0xE200B`, explicitly "safe to call off the UI thread"); `LoadFile` documents UI-thread mutation and the async decode+marshal pattern lives in the file-dialog host as designed; zoom clamp [0.1,16], pan-only-above-fit, recenter-at-fit, alpha-only, and buffer release on dispose (:144-150) all match spec. "No motion of its own" is honored.

#### M-24. ImageView re-uploads the full bitmap to the GPU every paint [P2] [M] [KNOWN(2026-07-02-render-theme-review.md:501)]
- Control/File: `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:1158-1180` — `DrawImageData` creates a new D2D bitmap per call (created/released inside the method); `ImageView.OnPaintContent` calls it per frame while panning/zooming
- Spec §: media-motion ImageView D2D notes ("cache the decoded buffer on the control (it does) and never decode per frame") — decode is cached but the GPU upload is not, which is the actual cost
- Fix sketch: cache the `ID2D1Bitmap` keyed on (buffer identity, w, h) on the drawing context or control, invalidate on `SetImage`/`ClearImage`/render-target recreate.

#### M-25. FrameScheduler leak class: `Detach` re-parenting leaves a stale continuous registration the orphan sweep cannot catch [P2] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Graphics/FrameScheduler.cs:78-88` — the sweep drops a control only when `control.OwnerWindow is null`; `src/Darkraise.Win32UI/Controls/ContainerControl.cs:69-75` — `Detach` (used for re-parenting, e.g. Popover) clears `OwnerWindow` without disposing; `CountdownTimer.cs:104` / `Marquee.cs:76` guard re-registration with `_scheduler is null`
- Analysis: `Remove` is safe (`DisposeTree`, ContainerControl.cs:89-100, nulls `OwnerWindow` then disposes → `OnDisposing` unregisters; the sweep also self-heals within one tick while `OwnerWindow` is null). The hole is detach-then-reattach to a different window: `OwnerWindow` becomes the NEW window (non-null), so the OLD window's scheduler keeps the control in `_continuousControls` forever — it ticks the control and full-window-invalidates the old window every 8ms — while the control never registers with the new window's scheduler because its captured `_scheduler` field is still non-null. If the old window closes, `ForceStop` clears it and the control silently stops animating in its new home. A second, softer footgun: the whole pattern relies on every control capturing the scheduler at registration (Animate.cs:241 comment documents why); any new control that resolves via `OwnerWindow` in `OnDisposing` breaks silently because `DisposeTree` nulls `OwnerWindow` before `Dispose`.
- Spec §: design-system §11 (continuous effects must stop when idle) — a stale registration is a permanent non-idle state.
- Fix sketch (pick one, first is cheapest): (a) in `Tick`, drop when `control.OwnerWindow != _owner` instead of only null-checking — handles detach, re-parent, and dispose uniformly; (b) have `Control.OwnerWindow`'s setter migrate/unregister continuous registrations; (c) unregister explicitly in `Detach`. Add a `FrameSchedulerTests` case for the re-parent path (the existing test only covers null-owner, FrameSchedulerTests.cs:39).

#### M-26. Marquee: unconditional ambient loop, no stop API — catalog already marks it "(remove)" [P2] [S] [KNOWN(controls-catalog.md:212)]
- Control/File: `src/Darkraise.Win32UI/Controls/Marquee.cs:67-88` — `RegisterContinuous` in `ArrangeOverride`, `OnFrameTick` scrolls + `Invalidate()` every frame forever; no pause/visibility gate
- Spec §: design-system §1.4 / §11 out-of-bounds ("ambient looping decoration"); controls-catalog.md:212: "Marquee | (remove) | A looping horizontal scroll conflicts with the motion rule… Use a Banner or Toast."
- Current: any arranged Marquee pins the 8ms timer and full-window repaints for the window's remaining lifetime — the single worst §11 offender besides M-2.
- Fix sketch: delete the control (and `MarqueeTests.cs`) per the catalog decision; if retention is forced short-term, at minimum stop ticking when not visible/on screen.

#### M-27. Reduced motion is entirely unimplemented — no OS animation-preference read exists anywhere [P1] [M] [NEW]
- Control/File: framework-wide. `rg SPI_GETCLIENTAREAANIMATION|ClientAreaAnimation|ReducedMotion|ShowAnimations` over `src/` → zero hits; `rg SystemParametersInfo` over `src/Darkraise.Win32UI/` → zero hits (the P/Invoke is not even imported)
- Spec §: design-system §7 ("when the OS 'Show animations' setting is off, durations drop to 0 (state changes apply instantly) except progress indicators"); media-motion preamble ("All controls here honour reduced motion by snapping to end states") and per-control reduced-motion clauses (QrCode, SignaturePad, Animate per-preset degradations, Transition snap)
- Current: confirmed absent, as expected. Every duration in the framework ignores the preference; Animate's per-preset degradations (Spin continues, Pulse→static 70%, Ping→static dot, Bounce stops) have no substrate to hang from.
- Fix sketch: add `SystemParametersInfo(SPI_GETCLIENTAREAANIMATION)` to `NativeMethods.User32`; cache in a static `MotionSettings.AnimationsEnabled`, refresh on `WM_SETTINGCHANGE` in `Window`; consume at the chokepoints — `TransitionEngine.Start` (duration→0), `OverlayMotion`/Popover/ModalDialog/Drawer/Toast progress steps (snap), `Transition.Show` (snap path already exists for the no-scheduler case, Transition.cs:56-67 — reuse it), `Animate` preset degradations, `Collapsible`/`Sidebar`/`DockPane` (snap); exempt `Spinner`, `ProgressBar` sweep, `CircularProgressBar` spin, `Skeleton` (progress family).

#### M-28. All box-style state fades run 150ms symmetric with one Tailwind curve — hover must be 90in/140out, press 0in/90out, and §7's entrance/movement beziers are not implemented [P1] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/Control.cs:488` — `Transition.Start(previous, target)` is the single call site and passes no duration; `src/Darkraise.Win32UI/Graphics/TransitionEngine.cs:23` (`durationMs = 150f` default), `:44-52` (`CubicEaseOut` = `1-(1-t)^3`, self-described as "cubic-bezier(0.4, 0, 0.2, 1) approximation" — a curve §7 does not contain)
- Spec §: design-system §7 (90ms micro / 150 state; hover 90 in / 140 out; press 0ms in, 90ms release; entrance bezier (0.16,1,0.3,1), movement (0.45,0,0.55,1))
- Current: every hover enter on every box-model control is ~60ms too slow, every press fill fades in over 150ms instead of applying instantly (a pressed button visibly lags), and hover-out has no distinct 140ms tempo. This is the highest-leverage §7 fix in the codebase because it routes through one seam.
- Fix sketch: `InvalidateBoxStyle` classifies the state edge (which flag changed: hover-in/out, press-in/out, other) and passes 90/140/0/90/150 accordingly — requires the state setters to hint the cause (e.g. an enum argument from `IsHovered`/`IsPressed` setters); replace `CubicEaseOut` with the two §7 beziers (entrance for in-fades, ease-in-out for movement). This is also the natural home for the M-27 duration→0 clamp and the DRUI020 duration-token constants (`MotionTokens.Micro/State/Open/Expressive/Large/Close`).

#### M-29. Overlay enter/leave durations: every overlay is off the §7 scale, exits ignore the 60% law, and two controls close at the explicitly banned 120ms [P1] [M→L] [NEW — spec pre-acknowledges: design-system.md:286-287 "no container closes at 120ms"]
- Control/File / evidence:
  - `Popover.cs:58/61` — open 150 / close **120** (§7: 180 / ~110); progress stepped linearly then `OverlayMotion.EaseOut` both directions (`:598`), so exits decelerate instead of accelerating
  - `ModalDialog.cs:75/78` — open 150 / close **120** (§7 dialog: 240 / ~145)
  - `Toast.cs:21-22` — open 220 / close 180, `EaseOut` both ways (`:41`) (§7 toast: 240 / ~145, exit ease-in)
  - `Drawer.cs:55/58` — 250 / 200 (§7 drawer: 240 / ~145)
  - `HoverCard.cs:30/32` — 200 / 150 (§7 pop: 180 / ~110)
  - `OverlayMotion.cs:16` — shared default 150 (§7 pop: 180); `OverlayMotion.EaseOut` (:19-24) is the same non-§7 cubic as M-28
  - `NotificationBanner.cs:25` — 220 both directions (§7: 180/110 as a container disclosure, or 240/145 as toast-kin)
  - `Collapsible.cs:18` — 200 open AND close (§7 Unfold: 180 open / ~110 close)
- Spec §: design-system §7 (duration table, 60% exit law, "This one close value is used everywhere; no container closes at 120ms"), overlay pattern assignments (Pop/Slide)
- Ownership: per-control fixes belong to overlays/containers reviewers; recorded here as the motion-audit inventory that defines the DRUI020 duration-token swap surface. The mechanical change is small (constants + an ease-in for `_leaving`); the shared curve fix lands in `OverlayMotion` once.

#### M-30. TransitionEngine drops `BackgroundGradient` during every animated state change [P2] [S] [KNOWN(2026-07-02-render-theme-review.md:447)]
- Control/File: `src/Darkraise.Win32UI/Graphics/TransitionEngine.cs:54-68` — `Interpolate` constructs the tween BoxStyle without copying `BackgroundGradient` (`BoxStyle.cs:18`); still true in the working tree
- Symptom: gradient-backed controls blink their gradient off for the full length of every hover/press/focus tween.
- Fix sketch: carry `BackgroundGradient = to.BackgroundGradient` (step-change like `Radius`/`Shadows`), or lerp gradient stops if ever needed.

#### M-31. Frame-rate-dependent state animations: ToggleSwitch/CheckBox/RadioButton step a fixed fraction per tick, not per elapsed time [P3] [M] [NEW]
- Control/File: `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs:28` (`AnimSpeed = 0.15` per tick; `:247` `_thumbPosition += (target-_thumbPosition) * AnimSpeed`; `:258` `OnFrameTick(float deltaMs)` ignores `deltaMs`), `CheckBox.cs:25/375` (0.25), `RadioButton.cs:22/292` (0.25)
- Spec §: design-system §7 — check marks and the switch thumb are the 150ms state pattern; a per-tick exponential has no duration and runs 2× faster on the 8ms scheduler than on the 16ms HWND timer fallback
- Current: contrast with `AngleTween.cs:40` and `DataGrid.cs:548`, which correctly time-correct the same idea (`1 - 0.6^(dt/16)`).
- Fix sketch: convert to a 150ms progress tween (or at minimum time-correct: `1 - (1-speed)^(dt/16)`), which also makes the duration expressible as the §7 state token for DRUI020.

---

### Off-scale duration inventory

Legal scale (§7): **90** micro (hover-in, marker cross-fade) · **140** hover-out · **150** state · **180** open · **240** expressive · **320** large surface · exits ≈60% of entrance (**110** for 180, **~145** for 240, **~190** for 320) · press 0 in / 90 release. Sanctioned loops (progress family) are duration-exempt: Spinner 1000, ProgressBar sweep 1333, CircularProgressBar spin 1000, Skeleton pulse 2000, Animate presets per media-motion (Spin/Ping/Bounce 1000, Pulse 2000). Delays (tooltip 500 / hovercard 700 / CodeDisplay hover 400) and dismissal timeouts (Toast/Banner 4000) are not §7 durations. FrameIntervalMs 8 is frame rate, exempt.

| File:line | Value (ms) | Position | Nearest legal |
|---|---|---|---|
| Controls/Transition.cs:35 | 300 (both directions) | enter/leave default | 180 enter / 110 leave (240/145 card-scale) |
| Graphics/TransitionEngine.cs:23 | 150 (all state fades) | hover/press/state via Control.cs:488 | hover 90 in / 140 out; press 0 in / 90 out; 150 only for state changes |
| Graphics/OverlayMotion.cs:16 | 150 | shared overlay default | 180 |
| Controls/Popover.cs:58 | 150 | popover open | 180 |
| Controls/Popover.cs:61 | **120** | popover close | 110 (120 explicitly banned, design-system.md:287) |
| Controls/ModalDialog.cs:75 | 150 | dialog open | 240 |
| Controls/ModalDialog.cs:78 | **120** | dialog close | 145 |
| Controls/Toast.cs:21 | 220 | toast open | 240 |
| Controls/Toast.cs:22 | 180 | toast close | 145 |
| Controls/Drawer.cs:55 | 250 | drawer open | 240 |
| Controls/Drawer.cs:58 | 200 | drawer close | 145 |
| Controls/HoverCard.cs:30 | 200 | hover-card open | 180 |
| Controls/HoverCard.cs:32 | 150 | hover-card close | 110 |
| Controls/Collapsible.cs:18 | 200 (both) | unfold open/close | 180 open / 110 close |
| Controls/NotificationBanner.cs:25 | 220 (both) | banner enter/leave | 240 / 145 (or 180/110 as disclosure) |
| Controls/Sidebar.cs:217 | 250 | rail expand/collapse (movement) | 240 |
| Controls/DockPane.cs:220 | 200 | pane open/close | 180 (or 240) |
| Controls/Swap.cs:78 | 200 | glyph cross-fade | 150 |
| Controls/Carousel.cs:68 | 350 | slide transition (containers scope) | 320 |
| Controls/Chart.cs:310 | 600 | chart enter | 240 (progress pattern) |
| Controls/Chart.cs:311 | 300 | chart update | 240 |
| Controls/Chart.cs:319 | 140 | chart hover (both directions) | 90 in / 140 out (out already legal) |
| Controls/CircularProgressBar.cs:48 | 350 | determinate value tween | 240 (§7 progress) |
| Controls/RatingGroup.cs:18 | 130 | star scale pop | 150 |
| Controls/Scrolling/ScrollbarPainter.cs:28 | **120** | scrollbar hover fade (both) | 90 in / 140 out |
| Controls/Animate.cs:27 | 1000 (all presets) | Pulse cycle | 2000 for Pulse (others already legal) |
| Controls/CodeDisplay.cs:162 | 530 | caret blink | read `GetCaretBlinkTime()` (OS setting, not §7) |
| Controls/ToggleSwitch.cs:28 | 0.15/tick | thumb travel (duration-less) | 150 state tween |
| Controls/CheckBox.cs:25 | 0.25/tick | check draw (duration-less) | 150 state tween |
| Controls/RadioButton.cs:22 | 0.25/tick | dot scale (duration-less) | 150 state tween |
| Controls/TabControl.cs:278 | 150 | content swap | on-scale ✓ (but §7 defines no tab-content pattern — navigation scope to ratify) |
| Controls/RatingGroup.cs:17 | 180 | fill tween | on-scale ✓ |

Marker cross-fade audit (task item 10): **pass** — no control lerps a selection marker's position. SegmentedControl has no animation code at all (`rg anim|lerp|tween` → 0 hits); TabControl animates content, not the marker; ToggleSwitch thumb travel is the sanctioned switch exception (its mechanism is M-31); DataGrid's animated sort glyph is rotation/opacity on state change, not marker travel; Carousel dots are static.

---

### Demo/test gaps

Demos (`samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs`):
- **No ImageView page at all** — entries are QrCode, SignaturePad, CountdownTimer, Icon, Animate, Transition (lines 13-49). ImageView ships with tests but zero demo coverage. Marquee likewise has no demo (fine, given removal).
- Demo showcases spec violations as recipes: `QuietZone = 1` and `= 10` (:209, :225 — spec band is 4–8); Icon sizes 24 and 64 in the "Sizes" section (:708-719 — sanctioned set is 16/20/32/48); Animate cells override preset durations (Spin 1.2s :1069, Pulse 1.5s :1082 — spec fixes durations per preset).
- The CountdownTimer page starts two timers (:584-602) that, per M-2, pin the window at 120fps full-window repaints even after navigating away; no Pause/Reset/Warning/Elapsed demonstration exists.
- No reduced-motion demonstration anywhere (feature absent, M-27).

Tests (`tests/Darkraise.Tests/Win32UI/`):
- **No tests for CountdownTimer, Animate, or Transition** (the control) — `TabContentTransitionTests` covers TabControl, `TransitionEngineTests` covers the BoxStyle engine, `OverlayMotionTests` the overlay math. The M-21 drift fix and M-22 timing model have no pinning tests.
- `FrameSchedulerTests.cs` covers tick + drop-on-null-OwnerWindow (:26, :39) but not the M-25 re-parent case (stale registration with a non-null foreign OwnerWindow) nor idle-stop after pause.
- Good existing coverage: `QrCodeTests`/`QrEncoderTests`/`QrKnownAnswers`, `SignaturePadTests`, `ImageViewTests`, `ImageDecoderTests`, `IconColorOverrideTests`, `MarqueeTests` (delete with M-26).
- Nothing pins §7 durations anywhere — the off-scale inventory above is the candidate assertion list for DRUI020 analyzer tests once duration tokens exist.

---

## Section M — Prior-audit status verification

Verified 2026-07-10 against the current working tree of `feat/win32ui-framework` (D:\Repositories\Personal\darkraise-framework). Every cited site was re-located by pattern (not line number). All paths below are relative to `src/Darkraise.Win32UI/` unless stated. "OBSOLETE" = the spec changed (2026-07-08 consistency pass / 2026-07-10 universal-token-model spec) such that the item no longer applies.

### 2026-07-02 render-theme review — open lows

The report lists 59 lows and records 14 as fixed same-day (Swap, ProgressBar, Skeleton, MultiSelect outline, Badge secondary pill, Panel theme snap, Window title/DWM/leak ×3, TitleVisible, CodeDisplay popup border, ImageView measure collapse, Center.MinHeight, backdrop-blur DPI). The remaining 45 open lows are verified below.

| # | Item (short) | File:line (current) | Status | Evidence (one line) |
|---|---|---|---|---|
| 1 | SetClipPath degrades to bounding box | Graphics/Direct2D/Direct2DDrawingContext.cs:651 | OPEN | :648-653 comment + `geom.GetBounds` → `PushAxisAlignedClip` fallback unchanged |
| 2 | Non-uniform CornerRadius degraded (square clip, TopLeft-only gradients) | Graphics/Direct2D/Direct2DDrawingContext.cs:616-622 | OPEN | asymmetric branch falls back to `SetClip` square; gradient fills use `radius.TopLeft` (:206/:254/:1012+) |
| 3 | Menu.GetItemWidth new DWriteTextMeasurer per call | Controls/Menu.cs:232-237 | OPEN | `var measurer = new Graphics.Direct2D.DWriteTextMeasurer();` per invocation |
| 4 | TransitionEngine.Interpolate drops BackgroundGradient | Graphics/TransitionEngine.cs:54-68 | OPEN | Interpolate copies 9 fields, no BackgroundGradient; term absent from file |
| 5 | BoxStyle.Equals/GetHashCode omit BackgroundGradient | Graphics/BoxStyle.cs:79-105 | OPEN | Equals compares 8 members + Shadows; BackgroundGradient (declared :18) absent |
| 6 | Inset shadow clipped to raw Radius despite per-edge square corners | Graphics/VisualTreeRenderer.cs:348-352 | OPEN | clip keyed on `style.Radius.HasRounding`, not the effective (per-edge-collapsed) radius |
| 7 | ScrollViewer wheel scroll never re-evaluates hover | Controls/ScrollViewer.cs:139+ | OPEN | HandleMouseWheel smooth-scrolls only; no synthetic hover/hit-test refresh anywhere in file |
| 8 | Scrollbar hover track: Border hairline on Surface2 fill collisions | Controls/Scrolling/ScrollbarPainter.cs:199-202 | OPEN | `var panel = tokens.Surface2;` + `tokens.Border.WithAlpha(...)` hairline unchanged |
| 9 | Divider strokes Tokens.Border (invisible on overlay parents) | Controls/Divider.cs:20 → Graphics/ThemeRenderer.cs:128-129 | OPEN | `DrawDivider` = `ctx.DrawLine(..., Tokens.Border)` |
| 10 | AppShell.ShowSidebar/RightPanel/BottomPanel silent no-op after Bind | Controls/AppShell.cs:27-29 | OPEN | bare auto-properties; consumed only in BuildLayout (:144/:163) |
| 11 | TagsInput double-bordered inner TextBox | Controls/TagsInput.cs:22 | OPEN | `new TextBox { Width = 100, Placeholder = ... }` — no Flat mode set |
| 12 | Diamond slider thumb ResetTransform detaches under render transforms | Controls/Slider.cs:171 | OPEN | `ctx.ResetTransform()` still in the Diamond case (:154/:171) |
| 13 | SegmentedControl char-count width heuristic clips CJK | Controls/SegmentedControl.cs:304/:422 | FIXED | now `Renderer.MeasureText(_items[i], fontSize).Width`; no `Length *` heuristic remains |
| 14 | Moving cursor off open menu leaves row highlight stuck | Controls/MenuPopup.cs:295-307 | OPEN | RouteMove updates highlight only when a popup is hit; no clear on miss |
| 15 | Popover.LogicalClose never clears hovered child | Controls/Popover.cs:517-549 | OPEN | clears `_pressedChild` + FocusChild(null); `_hoveredChild` untouched |
| 16 | Reopen during leave animation skips SubscribeToAncestorScroll | Controls/Popover.cs:368-379 | OPEN | reopen branch returns early; SubscribeToAncestorScroll only in full-open path (:489) |
| 17 | MenuPopup DWM border set once, never re-pushed on theme change | Controls/MenuPopup.cs:88-90 | OPEN | DWMWA_BORDER_COLOR set at creation; no TokensChanged/OnThemeChanged in file |
| 18 | Combo/MultiSelect list scrolls to selection only on first paint ever | Controls/ComboBox.cs:369-372 | OPEN | `_scrolledToSelection` one-shot flag unchanged |
| 19 | DataGrid selection outlines clipped square vs rounded content clip | Controls/DataGrid.Editing.cs:203 | OPEN | `ctx.SetClip(...)` (square) before DrawSelectionOutlines, same line |
| 20 | TreeView F2 RenameRect ignores checkbox column | Controls/TreeView.Editing.cs:83 | OPEN | `contentX = border + level*IndentSize + ArrowAreaSize + 4` — no checkbox term |
| 21 | Chart tooltip fills SurfaceRaised (== chart bg in dark) | Controls/Chart.cs:1188 | OPEN | `ctx.FillRoundedRect(..., Tokens.SurfaceRaised)` (moved from ~1061) |
| 22 | Alert.Title/Description bare auto-properties | Controls/Alert.cs:34-35 | OPEN | `public string Title { get; set; }` / `Description` — no Invalidate/relayout |
| 23 | Icon.IconSize setter repaints but never relayouts | Controls/Icon.cs:37-48 | OPEN | setter = InvalidateCachedPath + Invalidate; no RequestHostLayout |
| 24 | ImageView checkerboard hardcodes dark grays | Controls/ImageView.cs:227-228 | FIXED | now `Tokens.Surface1` / `Tokens.Surface3` (duplicate of the fixed medium) |
| 25 | Dialog dismissed via caption X leaks TokensChanged subscription | Dialogs/MessageDialog.cs (host) | FIXED | Window.cs:860-880 unsubscribes on WM_CLOSE and WM_DESTROY; ModalHostWindow : Window (MessageDialog.cs:203) |
| 26 | Year/Decade hover replaces the today outline | Controls/Calendar.cs:478-483, 532-537 | OPEN | `else if (isHovered) fill` precedes `else if (isCurrentMonth/Year) outline` |
| 27 | Year/Decade views ignore MinDate/MaxDate | Controls/Calendar.cs:450-558 | OPEN | PaintYearView/PaintDecadeView have no range check/dimming (month view does at :361) |
| 28 | FileBrowserView bakes tokens into Icon.ColorOverride | Dialogs/FileBrowserView.cs:158/274/449 | OPEN | `ColorOverride = Tokens.Primary.Base / ForegroundSubtle / ForegroundMuted` all present |
| 29 | ListBox wheel scroll keeps stale hover | Controls/ListBox.cs:172-183 | OPEN | HandleScroll scrolls + Invalidate; `_hoveredIndex` only recomputed on mouse move (:357) |
| 30 | Calendar MinDate/MaxDate/FirstDayOfWeek/ShowOutOfMonthDays never Invalidate | Controls/Calendar.cs:80-83 | OPEN | all bare auto-properties |
| 31 | DatePicker.Format/Placeholder setters never Invalidate | Controls/DatePicker.cs:37-38 | OPEN | bare auto-properties |
| 32 | CodeDisplay gutter separator BorderSubtle (invisible both modes) | Controls/CodeDisplay.Rendering.cs:195 | OPEN | `ctx.FillRectangle(..., Tokens.BorderSubtle)` same line |
| 33 | Search/occurrence highlight width ignores inlay shift | Controls/CodeDisplay.Rendering.cs:610 | OPEN | PaintOccurrences `mw = (vEnd-vStart)*_charWidth` — no InlayShift delta (selection at :363 has it) |
| 34 | Box-selection point mapping ignores folds/wrap/code-lens | Controls/CodeDisplay.MultiCaret.cs:449-455 | OPEN | VisualPositionFromPoint = raw `(y - _textTop + _scrollY) / _lineHeight` |
| 35 | Accent swatch hover wash fully overdrawn by base fill | Controls/ThemeSettings.cs:615-619 | OPEN | hover ellipse painted, then opaque base ellipse at identical bounds (inset 0 when not active) |
| 36 | Light non-Neutral palettes: BorderSubtle == BorderDefault | Theming/ThemeManager.cs:666/671 | OPEN | BuildLightFromHslScale: Surface2 = At(2) and Border = At(2) (recipe: light BorderSubtle = Surface2) |
| 37 | Dark HSL palettes: Border == Surface3 | Theming/ThemeManager.cs:684/688 | OPEN | BuildDarkFromHslScale: Surface3 = At(7) and Border = At(7) |
| 38 | ChartColors anchors AccentPreset.Default at Red; accent resolves Blue | Theming/ChartColors.cs:37-39 | OPEN | `IndexOf` miss → `startIndex = 0` (ring[0] = Red) unchanged |
| 39 | Window retained-mode wheel never re-evaluates hover | Controls/Window.cs:1414-1431 | OPEN | HandleRetainedMouseWheel routes scroll only; no hover/hit-test refresh |
| 40 | GridLayout truncates star position/width independently (1px seams) | Layout/GridLayout.cs:64-69 | OPEN | float prefix/span sums cast to int separately in ArrangeOverride call |
| 41 | StackLayout measure offers full cross extent, arrange subtracts margins | Layout/StackLayout.cs:41-44 | OPEN | childAvailable subtracts padding only, not child margins |
| 42 | FlowLayout/UniformGridLayout return available.Width verbatim | Layout/FlowLayout.cs:62 | OPEN | `return new Size(available.Width, totalHeight);` — int.MaxValue under unbounded width |
| 43 | SVG arc flags parsed with general float scanner | Graphics/SvgPathParser.cs:234-235 | OPEN | `largeArcFlag = tokenizer.ReadFloat(), sweepFlag = tokenizer.ReadFloat()` |
| 44 | ToolBar trailing hairline BorderSubtle (invisible in dark) | Controls/ToolBar.cs:147 | OPEN | `BorderColor = Tokens.BorderSubtle` same line |
| 45 | ImageView re-uploads full bitmap every paint | Controls/ImageView.cs:221 → Direct2DDrawingContext.cs:1158-1183 | OPEN | DrawImageData creates a new D2D bitmap per call; no caching |

Subtotal: 42 OPEN, 3 FIXED, 0 OBSOLETE, 0 UNCLEAR.

### 2026-07-07 sign-off T1–T7

| # | Item (short) | File:line (current) | Status | Evidence (one line) |
|---|---|---|---|---|
| T1 | No SelectionFill token; per-control lerp factors drift | Theming/* (token absent); DataGrid.Selection.cs:163 (0.28), TreeView.cs:250 (0.20), ScrollbarPainter.cs:315-316 (0.30/0.45), WindowChrome.cs:129/156 (0.50), Carousel.cs:554 | OPEN | zero `SelectionFill` matches in Theming/; every cited hand-rolled Lerp still present; 2026-07-10 spec defers the token to the code phase |
| T2 | Synonym tokens Border≡BorderDefault, Cell*≡ControlHeight* | Theming/ThemeTokens.cs:49-55, 153-155 | OPEN | both synonyms still declared; residual risk is low (ThemeManager.cs:310/312 and :349-351/:375 assign both from one source; doc canon fixed 2026-07-08; 2026-07-10 §1.4 permits an assigned-from code alias) |
| T3 | Vestigial elevation tokens (ElevationFlat/…​, CardElevation*, ShadowButton) | Theming/ThemeTokens.cs:124-140 | OPEN | all ramps still declared per-field; pruning explicitly deferred by 2026-07-10 spec |
| T4 | Contrast computed but never asserted; GetContrastRatio private | Theming/ColorHelper.cs:100; ThemeManager.RebuildTokens | OPEN | `private static double GetContrastRatio` unchanged; no Debug.Assert in RebuildTokens; ThemeManagerTests has no foreground/surface floor theory (only accent-direction checks :270-300) |
| T5 | ForegroundSubtle values contradict contract contrast claim | Theming/ThemeManager.cs:494 etc. (values unchanged, light Neutral 163,163,163) | OBSOLETE | resolved via the finding's own option 2: design-system.md now restricts ForegroundSubtle to WCAG-exempt roles and documents it as deliberately low-contrast (:83/:87/:318-320); 2026-07-10 §1.4: "No value change needed" — code and contract no longer disagree |
| T6 | Auto-foreground algorithm a hidden spec | docs/win32ui/design-system.md:107 | FIXED | contract now states the 2:1 contrast floor + 0.42 relative-luminance ceiling rule explicitly |
| T7 | Hand-authored palettes have no invariant guard | tests/Darkraise.Tests/Win32UI/ | OPEN | no monotonic-elevation/border-ordering test exists (only tokenizer "invariant" tests); 2026-07-10 spec defers "the T7 surface-invariant test" |

Subtotal: 5 OPEN, 1 FIXED, 1 OBSOLETE, 0 UNCLEAR.

### 2026-07-08 token-discipline audit — 51 sites + 8 missing tokens

The 2026-07-10 universal-token-model spec is docs-only and explicitly defers the code remediation ("swapping the 51 hand-rolled sites"), so open results below are expected; recent commits only moved a few line numbers.

#### High (9 sites)

| # | Item (short) | File:line (current) | Status | Evidence (one line) |
|---|---|---|---|---|
| H1 | Raw white check glyph over Primary fill | Controls/MultiSelect.cs:562 | OPEN | `var white = Color.FromArgb(255, 255, 255, 255);` exact line |
| H2 | Selection fill hand-rolled 0.28 | Controls/DataGrid.Selection.cs:163 | OPEN | `Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.28f)` exact line |
| H3 | Selection fill hand-rolled 0.20 | Controls/TreeView.cs:250 | OPEN | `Color.Lerp(Tokens.Surface3, Tokens.Primary.Base, 0.20f)` exact line |
| H4 | "Consolas" literal (default font field) | Controls/CodeDisplay.cs:60 | OPEN | `private string _fontFamily = "Consolas";` |
| H5 | "Consolas" literal (setter fallback) | Controls/CodeDisplay.cs:559 | OPEN | `value = ... ? "Consolas" : value;` |
| H6 | "Consolas" literal | Controls/CountdownTimer.cs:55 | OPEN | literal present |
| H7 | "Consolas" literal (measure) | Controls/CountdownTimer.cs:72 | OPEN | `MeasureText("00:00:00", "Consolas", ..., fontWeight: 700)` |
| H8 | "Consolas" literal | Controls/Kbd.cs:61 | OPEN | literal present |
| H9 | "Consolas" literal (measure) | Controls/Kbd.cs:87 | OPEN | `MeasureText(Text, "Consolas", fontSize, fontWeight: 700)` |

#### Medium

| # | Item (short) | File:line (current) | Status | Evidence (one line) |
|---|---|---|---|---|
| M1 | Accent border Lerp(Border, accent, 0.5) | Controls/WindowDialog.cs:332 | OPEN | `Color.Lerp(t.Border, a.Base, 0.5f)` |
| M2 | Accent border | Controls/WindowDialog.cs:342 | OPEN | same expression, null-guarded variant |
| M3 | Accent border | Controls/ModalDialog.cs:307 | OPEN | `Color.Lerp(Tokens.Border, accent, 0.5f)` |
| M4 | FontWeight = 700 literal | Builder/LabelBuilder.cs:25 | OPEN | `Control.FontWeight = 700;` (2026-07-10 retires weight 500 → target for all is FontWeightBold 600; violation unchanged) |
| M5 | FontWeight = 500 literal | Builder/LabelBuilder.cs:32 | OPEN | `Control.FontWeight = 500;` |
| M6 | fontWeight 600 literal (was :316) | Controls/Badge.cs:308 | OPEN | `MeasureText(ctx, Text, fontSize, fontWeight: 600)` (moved) |
| M7 | fontWeight 600 literal (was :367) | Controls/Badge.cs:391 (also :448) | OPEN | same pattern (moved) |
| M8 | fontWeight 600 literal | Controls/Chart.cs:1133 | OPEN | exact line |
| M9 | FontWeight = 600 literal | Controls/SidebarSection.cs:31 | OPEN | exact line |
| M10 | FontWeight = 500 literal (was :219) | Controls/ThemeSettings.cs:273 | OPEN | moved by the ThemeSettings-rows commit; literal unchanged |
| M11 | FontWeight = 500 literal (was :232) | Controls/ThemeSettings.cs:286 | OPEN | moved; literal unchanged |
| M12 | FontWeight = 500 literal (was :268) | Controls/ThemeSettings.cs:382 | OPEN | moved; literal unchanged |
| M13 | FontWeight = 500 literal | Controls/TimePicker.cs:190 | OPEN | exact line |
| M14 | fontWeight 700 literal | Controls/Toggle.cs:206 | OPEN | exact line |
| M15 | 700 literal in title measure | Controls/ModalDialog.cs:490 | OPEN | `MeasureText(Title, Tokens.FontSizeLg, 700)` |
| M16 | 600 literal in title measure | Controls/NotificationCard.cs:169 | OPEN | `MeasureText(_title, Tokens.FontSizeMd, 600, ...)` |
| M17 | Header height frozen 32 | Controls/Collapsible.cs:17 | OPEN | `private const int HeaderHeight = 32;` |
| M18 | Tab strip height frozen 32 | Controls/Tabs/TabControl.cs:18 | OPEN | `private const int TopStripHeight = 32;` (renamed const, same literal) |
| M19 | Control row height frozen 32 | Controls/ColorPicker.cs:228 | OPEN | `new Panel { Layout = dock, Height = 32 }` |
| M20 | 32×32 frozen | Controls/SidebarCollapseButton.cs:22-23 (also :52) | OPEN | `Width = 32; Height = 32;` + measure fallback 32 |
| M21 | CornerRadius(4) literal | Controls/Skeleton.cs:41 | OPEN | `Radius = new CornerRadius(4)` |
| M22 | Padding(16,12) literal | Controls/Alert.cs:20 | OPEN | `Padding = new Padding(16, 12);` |
| M23 | Accent caption blends to raw white (light branch) | Controls/Window.cs:456 | OPEN | `BlendColors(accent, new Color(255, 255, 255), ratio)` exact line |

#### Low

| # | Item (short) | File:line (current) | Status | Evidence (one line) |
|---|---|---|---|---|
| L1 | Ghost close-chip fill Foreground@26 | Controls/Banner.cs:165 | OPEN | `new Color(fg.R, fg.G, fg.B, 26)` |
| L2 | Ghost close-chip fill | Controls/Drawer.cs:296 | OPEN | verbatim duplicate |
| L3 | Ghost close-chip fill | Controls/NotificationCard.cs:269 | OPEN | verbatim duplicate |
| L4 | Ghost close-chip fill | Controls/ModalDialog.cs:421 | OPEN | verbatim duplicate |
| L5 | Match highlight Primary@60 | Controls/Highlight.cs:90 | OPEN | `new Color(Primary.Base.R/G/B, 60)` |
| L6 | Radius 6f literals on the 4 close-chips | Banner.cs:165 / Drawer.cs:296 / NotificationCard.cs:269 / ModalDialog.cs:421 | OPEN | `FillRoundedRect(..., 6f, ...)` at all four sites |
| L7 | Radius 4f literal in close glyph | Controls/Tabs/Rendering/TabGlyphLayout.cs:155 | OPEN | `FillRoundedRect(..., 4f, fill)` (file now under Tabs/Rendering/) |
| L8 | Gap literal 4 | Controls/Accordion.cs:16 | OPEN | `new StackLayout(Orientation.Vertical, 4)` |
| L9 | Gap literal 12 | Controls/ColorPicker.cs:262 | OPEN | `new StackLayout(Orientation.Vertical, 12)` |
| L10 | Gap literal 4 | Controls/Alert.cs:21 | OPEN | `new StackLayout(Orientation.Vertical, 4)` |
| L11 | IconTextGap = 8 | Controls/Button.cs:45 | OPEN | `private const int IconTextGap = 8;` |
| L12 | "~40 similar constructor gaps" (class-level) | Controls/** (various) | OPEN | class of violations; the four named representatives above all verified present, no gap-token sweep has landed |
| L13 | ItemHeight 32 | Dialogs/FileBrowserView.cs:130 | OPEN | `new ListBox { ItemHeight = 32, ... }` |
| L14 | Badge Sm font 10f (was :462) | Controls/Badge.cs:382/:552 | OPEN | `BadgeSize.Sm => 10f` (moved) |
| L15 | Kbd Sm font 10f (was :109) | Controls/Kbd.cs:112 | OPEN | `KbdSize.Sm => 10f` (moved) |
| L16 | Swatch Radius snapshot, no live refresh | Controls/ColorPicker.cs:225 | OPEN | `new ColorSwatchButton { Diameter = 32, Radius = Tokens.RadiusMd }`; no TokensChanged/ComputeBoxStyle in file |
| L17 | Swatch Radius snapshot | Controls/ColorPicker.cs:287 | OPEN | `Radius = Tokens.RadiusSm` one-shot; same file, no live path |
| L18 | Icon.ColorOverride token snapshot | Dialogs/FileBrowserView.cs:158 | OPEN | `ColorOverride = Tokens.Primary.Base` |
| L19 | Icon.ColorOverride token snapshot | Dialogs/FileBrowserView.cs:274 | OPEN | `ColorOverride = Tokens.ForegroundSubtle` |
| L20 | Icon.ColorOverride token snapshot | Dialogs/FileBrowserView.cs:449 | OPEN | `_previewIcon.ColorOverride = Tokens.ForegroundMuted` (:470 per-file-type color is the sanctioned exception) |
| L21 | Code find-match Foreground@32 (HighlightFill decision site) | Controls/CodeDisplay.Rendering.cs:862 | OPEN | `new Color(fg.R, fg.G, fg.B, 32)` exact line |

#### Missing tokens (8) — presence in Theming/ThemeTokens.cs

| # | Token / decision | Status in ThemeTokens.cs | Evidence (one line) |
|---|---|---|---|
| 1 | SelectionFill | MISSING | zero matches in Theming/; consumers still hand-roll (H2/H3) |
| 2 | FontFamilyMono | MISSING | zero matches; 6 "Consolas" literals remain (H4-H9) |
| 3 | HighlightFill | MISSING | zero matches; Highlight.cs:90 + CodeDisplay.Rendering.cs:862 still literal |
| 4 | SubtleHoverFill | MISSING | zero matches; 4 verbatim ghost-chip fills remain (L1-L4) |
| 5 | AccentBorder | MISSING | zero matches; 3 Lerp(Border, accent, 0.5) sites remain (M1-M3) |
| 6 | OnColorHoverOverlay | MISSING | zero matches; tab-renderer/WindowDialog caption overlays still local (e.g. WindowDialog.cs:333 `a.Foreground.WithAlpha(26)`) |
| 7 | Bold-weight decision (700 → FontWeightBold 600; retire FontWeightMedium per 2026-07-10) | NOT APPLIED (tokens exist) | FontWeightNormal/Medium/Bold exist = 400/500/600 (ThemeTokens.cs:148-150, ThemeManager.cs:370-372); literal sites unswapped; FontWeightMedium not retired |
| 8 | FontSize 7-step ramp (FontSizeCaption…Display; no sub-Caption step) | MISSING | ThemeTokens.cs:144-147 still only FontSizeSm/Md/Lg/Xl; 10f literals remain (L14/L15) |

Note: the 2026-07-10 spec additionally defines DisabledOpacity / FocusHaloAlpha / FocusHaloWidth as Tier-2 tokens; those postdate the audit's list of 8 and are likewise absent from ThemeTokens.cs (same zero-match grep).

Subtotal: 53 of 53 verified audit sites OPEN (9 high + 23 medium + 21 low rows above; the checklist's named sites, incl. the class-level "~40 gaps" row); 8 of 8 tokens MISSING / decision not applied.

### Totals

| Source | OPEN | FIXED | OBSOLETE | UNCLEAR |
|---|---|---|---|---|
| 2026-07-02 render-theme review (45 open lows) | 42 | 3 (SegmentedControl.cs:396 measure, ImageView.cs:227 checkerboard, MessageDialog.cs:186 leak) | 0 | 0 |
| 2026-07-07 sign-off T1–T7 | 5 (T1, T2, T3, T4, T7) | 1 (T6) | 1 (T5 — contract re-ratified ForegroundSubtle as WCAG-exempt; values intentionally kept) | 0 |
| 2026-07-08 token audit — 51 violation sites | 53/53 verified rows OPEN (line numbers drifted in Badge, Kbd, ThemeSettings, TabGlyphLayout; patterns confirmed) | 0 | 0 | 0 |
| 2026-07-08 token audit — 8 missing tokens | 8 missing / not applied | 0 | 0 | 0 |

Cross-cutting: the 2026-07-10 universal-token-model spec is docs-only and explicitly defers all code remediation (tokens, 51 swaps, DRUI020 analyzer, T7 test), which matches the observed state — the recent 2026-07-08..10 commits (AdornedInput, SegmentedControl min-width, ThemeSettings rows, DataGrid selection column) fixed exactly one prior finding (the SegmentedControl measure heuristic) and otherwise only shifted line numbers.

---
