# Win32UI universal token model — design spec (2026-07-10)

## Goal

Bring the design guideline (`docs/win32ui/`) and the browsable mockup into a single, self-consistent state that (1)
covers **every control that is actually implemented** in `src/Darkraise.Win32UI/`, at its real style and
functionality, and (2) upgrades the theme system into a **universal token model**: every rendering aspect of every
control resolves from a token or a documented derivation rule, with no per-control "custom factor" and no hardcoded
literal.

This is the owner's go-ahead for the token work that the [design sign-off review](2026-07-07-design-signoff-review.md)
(findings T1–T7) and the [theme-token discipline audit](2026-07-08-theme-token-discipline-audit.md) (51 violations,
8 missing tokens) scoped but left owner-gated.

## Scope

**In scope — docs + mockup only.**
- `design-system.md`: the token vocabulary (§3), sizing/type (§4–5), the state contract (§6), and governance (§12).
- `design/controls-catalog.md` and the per-category `design/*.md` specs: coverage reconciliation against the real
  implemented control set.
- The browsable mockup (published at the stable artifact URL), republished in place.

**Out of scope — the code phase (separately tracked).** Adding the new tokens to `ThemeTokens.cs` /
`ThemeManager.RebuildTokens`, swapping the 51 hand-rolled sites, the `DRUI020` analyzer, and the T7 surface-invariant
test are the follow-on **code** phase. This spec *defines the contract* that phase implements; it changes no `.cs`
file. Where this spec says a token "is computed in `RebuildTokens`", that describes the contract the code phase will
satisfy — the doc states it as the guarantee.

## Decisions locked (this session)

1. **Token model depth: semantic + state tier.** Promote the recurring hand-rolled treatments to named role/state
   tokens computed once, centrally. Do *not* go to full per-control component tokens (that re-encodes per-control
   values in the token layer); do *not* stop at primitives-plus-prose (that leaves the divergence unenforced).
2. **Deliverable: design guideline + mockup.** Code remediation deferred (above).
3. **Weight 500 is retired.** Canonical weight tokens are **400 / 600 / 700 only**, per §4's GDI/DirectWrite-fallback
   rule. `FontWeightMedium` (=500) is removed from the contract; the code phase swaps its uses to `FontWeightBold`
   (600). No `FontWeightHeavy` is added.

---

## Part 1 — The universal token model (`design-system.md`)

The model is two tiers. **Tier 1** primitives already exist and stay as-is (surfaces / raise ladder §3.1, foreground
§3.2, borders §3.3, accent + semantic `ColorSet`s §3.4, radii §5, spacing §5, elevation §5, type ramp §4, motion
durations §7). **Tier 2** is the new layer: the derived treatments controls currently compute themselves, lifted into
named tokens so a theme/accent/mode/radius switch restyles them centrally.

**What "universal" means precisely — three variation axes plus fixed constants.** Not every token varies the same way,
and the contract must say which axis each rides so a theme author knows what a switch touches:

- **Theme / accent / mode / palette** — every colour token (surfaces, foreground, border, accent + semantic
  `ColorSet`s, and the Tier-2 colour tokens below).
- **Radius axis** — `RadiusSm…Xl`, `RadiusButton`.
- **Density axis** — spacing, control heights (`Cell*`), input/button padding, the type-ramp sizes.
- **Fixed system constants** (identical in every theme, still centrally named — never a per-control literal) — the
  `SelectionFill` 14% factor, the hover=+1-step / press=+2-step rule, `DisabledOpacity` 0.45, the focus halo
  (`FocusHaloAlpha` 0.25 / `FocusHaloWidth` 3px), and the §7 **motion-duration scale** (90 / 150 / 180 / 240 / 320ms).

"Universal" means: every rendering aspect of every control resolves from exactly one of these — a token or a named
rule — and nothing is computed control-by-control.

### 1.1 New Tier-2 tokens (added to the §3/§4/§5 contract)

| Token | Definition | Replaces (hand-rolled today) |
|---|---|---|
| `SelectionFill` | `Primary.Base` composited @ **14% (α=36) straight source-over** the host surface. One canonical factor, both modes. Interactive selected items paint the neutral hover/press surface step *beneath* this constant fill; the accent alpha never deepens. | `DataGrid.Selection.cs:163` (0.28) + `TreeView.cs:250` (0.20) and every other 20–50% lerp — the T1 flagship. |
| `SubtleHoverFill` | `Foreground` @ **~10% (α26)**, paired with `RadiusSm` (a ghost-chip style). | `Banner.cs:165`, `Drawer.cs:296`, `NotificationCard.cs:269`, `ModalDialog.cs:421` (verbatim ×4). |
| `AccentBorder` | `Lerp(Border, variant.Base, 0.5)`, taking the variant `ColorSet`. | `WindowDialog.cs:332/342`, `ModalDialog.cs:307` (×3). |
| `OnColorHoverOverlay` | `Foreground` @ **~19% (α48)** — hover wash on on-color surfaces (caption strip, tab labels). | 3 tab renderers + WindowDialog caption overlays (5+ sites). |
| `HighlightFill` | Translucent `Primary` search-match mark (`Primary.Base` @ spec alpha). Code find-matches align to this. | `Highlight.cs:90` (Primary@60); `CodeDisplay.Rendering.cs:862`. |
| `FontFamilyMono` | Monospace code/tabular face: **Cascadia Mono** (fallback **Consolas**), sibling to `FontFamily`. | `CodeDisplay.cs`, `CountdownTimer.cs`, `Kbd.cs` `"Consolas"` literals. |
| `DisabledOpacity` | **0.45** — the universal disabled dim, named rather than repeated. | The 45% literal repeated across every control's disabled recipe. |
| `FocusHaloAlpha` / `FocusHaloWidth` | **0.25** / **3px** — the §6 focus halo, named. | The focus-ring geometry literals. |

The last two rows (and the `SelectionFill` 14% factor) are **fixed system constants**, not theme-varying — see the
variation-axis note above. They are named so no control writes the literal, not because they change per theme.

### 1.2 Type ramp becomes fully tokenized (§4)

Replace the 4-token `FontSize{Sm,Md,Lg,Xl}` set with the full **7-step §4 ramp**, one token per step, so no control
reaches for a raw size:

`FontSizeCaption` 11 · `FontSizeSmall` 12 · `FontSizeBody` 13 · `FontSizeEmphasis` 14 · `FontSizeTitle` 16 ·
`FontSizeHeading` 20 · `FontSizeDisplay` 28.

No sub-Caption step: Badge/Kbd `Sm` conform to Caption 11 (retire the 10f literals). The four legacy names remain as
**assigned-from** aliases during migration (`FontSizeMd = FontSizeBody`, etc.) so nothing breaks mid-swap, then retire.

### 1.3 Derivation rules documented as universal contract (no new token, but named and fixed)

These are uniform rules every control already should follow; the contract states them so they are a guarantee, not an
implementation detail:

- **Neutral hover/press step (§3.1, §6):** hover = **one visible surface step up** from the host surface
  (`Surface1`→`Surface2`→`Surface3`; on `SurfaceOverlay` hosts hover is `Surface3` — the overlay-hover rule); press =
  **one further step**. This is the single rule for all neutral interactive fills.
- **Accent hover/pressed (§3.4, closes M1):** `hover = base +8% HSL lightness`, `pressed = base −15%`, each clamped
  `[0,1]`. Already the code behaviour; now written in the contract with the values.
- **On-color foreground (§3.4, closes T6):** the auto-foreground rule is stated explicitly — pick the on-color that
  clears a **2:1 floor** with a **0.42 relative-luminance ceiling** on the base (the `ColorHelper` algorithm), rather
  than the vague "luminance-computed".

### 1.4 Hygiene (from the sign-off review T-findings)

- **T2 — dedupe synonyms.** Name one canonical each: `Border` (retire `BorderDefault` as a doc term; if the code alias
  stays it is assigned *from* `Border`) and `Cell`/`CellSm`/`CellLg` (the `ControlHeight*` names are code-only
  synonyms, already noted §5 — keep that note, don't use them in specs).
- **T3 — relabel vestigial elevation tokens.** `ElevationFlat/Low/Medium/High`, `CardElevation*`, `ShadowButton` are
  remnants of removed axes. The doc collapses them under one "reserved" note; the live ramp is the §5 three-level
  Raise scale (Card / popover / dialog).
- **T4/T5 — `ForegroundSubtle` role pinned.** §10 already restricts it to WCAG-exempt roles (placeholders, disabled
  hints, decorative, large illustrative art); confirm essential tertiary text/glyphs use `ForegroundMuted`. No value
  change needed on the doc side.

### 1.5 Governance §12 strengthened

§12 already bans literals. Add: the token set is now **exhaustive of state treatments** (selection, ghost-hover,
accent-border, on-color hover, highlight, disabled, focus) — so a control has nothing left to compute. Name the
enforcement mechanism as the code-phase deliverable: a Roslyn analyzer (`DRUI020` in `Darkraise.Win32UI.Generators`)
scoped to `Controls/**` + `Builder/**`, flagging integer-literal colors, string font-families, numeric literals in
`CornerRadius`/`Padding`/gap/`FontWeight`/`FontSize` positions, and **millisecond literals in animation/transition
duration positions** (they must reference the §7 duration scale), with a `[ThemeExempt("reason")]` escape hatch for the
legitimate exceptions (1px hairline, 0.5 snap, 3px focus, gradient/premultiply math, transparent endpoints).

---

## Part 2 — Coverage reconciliation (catalog + specs)

Make the docs describe **what is built**. Authoritative inventory: every catalog control maps to a real class except
the three noted; six "fold-candidates" are still separate classes; six of seven "proposals" do not exist; ~10 built
controls are undocumented.

### 2.1 Correct the phantom / folded / renamed

- **`SplitButton` — remove from implemented coverage.** No class exists anywhere. Its spec-block and mockup specimen
  describe a control that isn't built. Move it to the **"Proposed / not yet built"** appendix (§2.4).
- **`CodeEditor` collapses into `CodeDisplay`.** There is one class; editing is `CodeDisplay.*.cs` partials. Present a
  single **CodeDisplay** control with a read-only ↔ editor **capability axis**, not two controls.
- **Name alignment (note the class name in each spec):** `MenuBar` → class `Menu`; `Spacer` → class `SpacerControl`;
  "Window chrome" → `WindowChrome` (sealed) + `SystemCaptionButton`, hosted by `Window`. `StatusBar` stays a
  documented **composition pattern** (no class — correct as-is).

### 2.2 Present the six fold-candidates as the real controls they are

`VirtualizedDropdownMenu`, `Sheet`, `NotificationBanner`, `HoverCard`, `Swap`, `Marquee` all ship as separate public
classes today. They stay in implemented coverage. The "should fold / should remove" guidance moves to a clearly
separated **"Set rationalization — forward direction"** note so it never reads as the current state.

### 2.3 Add the ~10 implemented-but-undocumented controls

New spec entries, each with purpose / functionality / variants and a mockup specimen:

| Control | Class / file | Target category |
|---|---|---|
| `AppShell` | `Controls/AppShell.cs` | Navigation |
| `NavigationHost` | `Controls/NavigationHost.cs` | Navigation |
| `DockPane` | `Controls/DockPane.cs` | Containers |
| `AdornedInput` | `Controls/AdornedInput.cs` (+ builder) | Text input |
| `ImageView` | `Controls/ImageView.cs` | Media & motion |
| `ThemeSwitcher` | `Controls/ThemeSwitcher.cs` | Window & shell |
| `ThemeSettings` | `Controls/ThemeSettings.cs` (+ builder) | Window & shell |
| `ThemedDialogs` | `Dialogs/ThemedDialogs.cs` | Modals (public API; note overlap with WindowDialog presets) |
| `NotificationCard` | `Controls/NotificationCard.cs` | Feedback — documented as the **shared render body** of Toast + NotificationBanner, not a separately-marketed control |
| `Window` | `Controls/Window.cs` | Window & shell — the host that "Window chrome" decorates |

Folded into existing categories to keep the **16-category** structure stable (a reversible choice — dedicated "App
structure" / "Theming" categories can be split out later). Only the "N controls" count changes (99 − SplitButton −
CodeEditor + 10 ≈ 107). `Breadcrumb` stays proposed (only an internal `BreadcrumbBar` exists).

### 2.4 Enum / variant drift — rewrite every "Variants & sizes" against the real enum

Each control's variant row is rewritten to the actual public enum members (files named in the inventory). Confirmed
corrections:

- `ButtonVariant` = **Primary, Secondary, Destructive, Ghost, Outline** (catalog's "subtle" is wrong → `Outline`).
- `SegmentedVariant` = **Filled, Outlined, Elevated** (add `Elevated`).
- `PaginationVariant` = **Default, Outlined, Filled** (catalog's "compact" is a size, not a variant; 3rd is `Filled`).
- `TabVariant` = **Elevated (default), Underline, Segmented**, with `TabPosition{Top,Left}` separate. Reconcile the
  doc's "underline / sunken / left-docked" naming: Underline = `Underline`, "sunken" = `Segmented`/`Elevated`,
  "left-docked" = `TabPosition.Left`. Align §2 and the TabControl spec to these names.
- `ChartKind` = **Line, Bar, Area, Scatter, Pie, Donut** (6). Verify during execution whether stacked / horizontal /
  sparkline are separate options (a `Stacked` flag, orientation, size) on `Chart.cs`; document them by their real
  mechanism or drop the "9 kinds" claim.
- Spot-verify the remaining variant enums the inventory named (Badge, Spinner, Swap, Carousel, Box, QrCode, Slider,
  Dialog, Drawer) against each spec row.

### 2.5 "Proposed / not yet built" appendix

One clearly-labelled section listing what the guideline reaches for but has not built: `SplitButton`, `Breadcrumb`,
`CommandPalette`, `SettingRow`, `EmptyState`, `RangeSlider`, `HotkeyInput`, `FilterChip`. Keeps the forward guidance
without polluting implemented coverage.

---

## Part 3 — Mockup update

1. **Recover the current mockup.** The local build folder (`scratchpad/mockups/`) is gone this session; the published
   artifact is the only surviving copy. `WebFetch` the stable artifact URL to recover the assembled HTML/CSS, then
   reconstruct the modular build (`fragments/*.html` + `darkraise.css` + shell parts → `assemble.sh` →
   `index.html` for publish / `preview.html` for local CDP viewing).
2. **Add a "Theme tokens" reference section** — the visual expression of the universal model. A live, browsable
   catalogue: Tier-1 primitives (surface raise-ladder swatches, foreground, border, accent + semantic `ColorSet`s
   incl. hover/pressed/subtle, radii, spacing, the 7-step type ramp, the 3-level elevation) **and** the Tier-2
   state tokens (`SelectionFill`, `SubtleHoverFill`, `AccentBorder`, `OnColorHoverOverlay`, `HighlightFill`, mono
   font, disabled, focus) each rendered as a live specimen, in both themes.
3. **Apply Part-2 coverage:** add the ~10 new control specimens, collapse CodeEditor→CodeDisplay, present the six
   folds as real, move SplitButton + proposals into a "Proposed" group, fix every variant label to the real enum.
4. **Consistency polish** at the existing bar (optical centering, spine-free markers, token-based specimens, both
   themes) — no regressions.
5. **Republish in place** at the stable artifact URL by passing it to the Artifact tool's `url` param.

---

## Success criteria

- Every implemented public control (the 99 minus SplitButton/CodeEditor reconciliations, plus the ~10 additions)
  appears in the catalog, has a spec, and has a mockup specimen with variant labels matching its real enum.
- The `design-system.md` token vocabulary names every Tier-2 state token above and states the three derivation rules;
  §12 is exhaustive-of-state-treatments and names the `DRUI020` enforcement plan.
- No control in the specs is documented against a value it computes itself — every treatment points to a token or a
  named rule.
- The mockup carries a live Theme-tokens section and renders correctly in both themes; republished at the stable URL.
- Zero references to weight 500 in the contract; the type ramp is 7 tokenized steps.

## Explicitly deferred (code phase, not this spec)

Implementing the tokens in `ThemeTokens.cs`/`RebuildTokens`, swapping the 51 hand-rolled sites, the `DRUI020` analyzer,
the T7 surface-invariant test, and the T3 token pruning in code. Tracked by the
[theme-token discipline audit](2026-07-08-theme-token-discipline-audit.md).

**Additional code-vs-doc divergences surfaced during this reconciliation** (add to the code-phase backlog — the docs
follow the design contract, the code does not yet):

- `NotificationCard.cs` still paints a 4px left accent stripe (contradicts §2 spine-removal + the Toast spec).
- `Button.cs` still applies `ShadowButton` (contradicts §1.2 "buttons cast no shadow").
- `Box.Accent` resolves to the neutral `Surface2` step, not `SelectionFill` / Primary-14% (§3.4).
- `Box.ResolveSpacing` uses 8/16/24/32 for Sm–Xl, off the §5 spacing ladder (8/12/16/24); `Md` also equals `Density`.
- `Menu.cs` paints the open menubar item solid `Primary.Base` instead of `SelectionFill`.
- `CodeDisplay` defaults `_fontFamily` to the literal `"Consolas"` rather than resolving `FontFamilyMono`.
- **Vertical Slider / RangeSlider:** the specs document a vertical Slider and a RangeSlider, but `Slider.cs` is
  horizontal-only (`Min`/`Max`/`Step`/`ThumbShape`, no orientation) and RangeSlider has no class. Resolve by adding the
  support or trimming the spec — flagged, not edited, to avoid deleting heavily-documented behaviour on a grep alone.
