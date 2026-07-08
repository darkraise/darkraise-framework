# Win32UI theme-token discipline audit — 2026-07-08

Does every control render **only** through theme tokens, so that switching accent / palette / light-dark / radius
restyles the whole UI with zero per-control edits? This audits the actual control code (`src/Darkraise.Win32UI/`,
293 control files + Graphics/Dialogs) against design-system.md **§12** ("no literal colors, sizes, or durations in
control code").

## Method

Six parallel dimension auditors (hardcoded colors · ad-hoc color derivation · fonts · sizes/radii/spacing · live-theme
responsiveness · painters that ignore tokens), each grep-first then read, every claimed violation **adversarially
verified** against the legitimate-exception list (1px hairlines, 0.5px snap, focus geometry, gradient/premultiply math,
transparent endpoints, shadow black). Verification removed 5 false positives and corrected several proposed tokens.

## Scorecard

**51 confirmed violations** across 5 of 6 dimensions (painters-that-ignore-tokens came back **clean** — no
non-themed painter exists). By severity: **9 high · 18 medium · 24 low**.

| Dimension | Confirmed | Notes |
|---|---|---|
| hardcoded-colors | 7 (H1, L6) | 1 real break; 4 are one duplicated ghost-hover fill; 2 missing-token |
| adhoc-derivation | 4 (H2, M2) | the flagship selection-fill drift + accent-border duplication |
| hardcoded-fonts | 19 (H6, M10, L3) | 6 highs are all one gap: no mono font token |
| hardcoded-sizes | 16 (M6, L10) | control heights frozen at 32 (won't follow density) + gap/radius literals |
| theme-responsiveness | 5 (L5) | latent staleness after a *runtime* switch, not first-paint bugs |
| non-themed-painters | 0 | — |

**Verdict:** the framework is **substantially token-clean**. The overwhelming majority of surfaces, text, borders,
radii, and spacing already resolve through `Tokens.X`; every high-severity item is a themable value slipping through,
not a systemic bypass. The 9 highs collapse into **two curable gaps** (missing mono-font token; missing selection-fill
token) plus **one true theming break** and **one palette-parity break**. A single token-addition-plus-swap pass, then
an analyzer to prevent regression, closes it.

## The two real breaks (fix first)

- **`MultiSelect.cs:562`** — the check glyph is drawn as raw `Color.FromArgb(255,255,255,255)` *over* a
  `Tokens.Primary.Base` fill. On a pale/light accent (where `Primary.Foreground` is dark) the checkmark **vanishes**.
  → `Tokens.Primary.Foreground`. (The only finding that visibly breaks at first paint.)
- **`Window.cs:456`** — the accent-caption light branch blends toward raw `new Color(255,255,255)` while the dark
  branch (455) correctly blends toward `Tokens.Surface1`. A custom palette with an off-white Surface1 won't track.
  → `Tokens.Surface1`.

## Missing tokens to add (8)

The high-value structural fix: turn recurring hand-rolled treatments into tokens computed **once** in
`ThemeManager.RebuildTokens` (so they stay live on every theme change).

| Token | Definition | Unifies |
|---|---|---|
| **`SelectionFill`** (flagship) | `Primary`-tinted selected/current surface, one canonical factor (≈`Lerp(Surface3, Primary.Base, 0.24)` — between today's 0.20 and 0.28) | `DataGrid.Selection.cs:163` (0.28) + `TreeView.cs:250` (0.20). *Not* ScrollbarPainter (verified distinct — a hover ramp off `ForegroundMuted`). |
| **`FontFamilyMono`** | monospace code face, sibling to `FontFamily`="Segoe UI" | `CodeDisplay.cs:60/559`, `CountdownTimer.cs:55/72`, `Kbd.cs:61/87` — all hardcode `"Consolas"` |
| **`HighlightFill`** | translucent `Primary` search-match mark (`Primary.Base` @ spec alpha) | `Highlight.cs:90` (Primary@60); `CodeDisplay.Rendering.cs:862` uses Foreground@32 (decide: align or a Foreground variant) |
| **`SubtleHoverFill`** (ghost-chip) | `Foreground` @ ~10% (α26) for ghost/close-button hover, best paired with `RadiusSm` as a GhostChip style | `Banner.cs:165`, `Drawer.cs:296`, `NotificationCard.cs:269`, `ModalDialog.cs:421` (verbatim ×4) |
| **`AccentBorder`** helper | accent blended 50% toward `Border` (`Lerp(Border, accent.Base, 0.5)`), takes the variant ColorSet | `WindowDialog.cs:332/342`, `ModalDialog.cs:307` (×3) |
| **`OnColorHoverOverlay`** | on-caption / on-tab hover wash (`Foreground` @ ~α48) | 3 tab renderers + WindowDialog caption overlays (5+ sites) |

**Two are design-scale decisions, not new tokens (my recommendation):**
- **Bold weight = 600, not 700.** §4 fixes bold at 600 (Emphasis/Title/Heading); 700 is exclusive to the Display
  step. So `LabelBuilder.Bold()` (700) and every measure-side 700 → `Tokens.FontWeightBold` (600). Do **not** add a
  general `FontWeightHeavy`.
- **No sub-Caption `FontSizeXs`.** Badge/Kbd Sm hardcode 10f; §4's smallest step is Caption 11, and both specs say
  "Caption 11px (Sm)". Conform the code to Caption. Separately, the `FontSize*` token set (4 tokens) should be
  **extended to mirror the 7-step §4 type ramp** so every step is a token — that is the real gap 10f exposes.

## Live-theme responsiveness (5, latent)

These use tokens but **snapshot** them at build and never refresh, so they render stale after a *runtime* Accent/
Palette/Mode/Radius switch (not visible at first paint):

- **`ColorPicker.cs:225/287`** — `ColorSwatchButton.Radius` is a plain `int` baked into `CornerRadius` in a one-shot
  `EnsureBuilt`; no `TokensChanged` handler. Fix: resolve `RadiusMd`/`RadiusSm` **live** in `ComputeBoxStyle` (as the
  sibling `ColorSpectrum` already does), carrying the Md-vs-Sm kind.
- **`FileBrowserView.cs:158/274/449`** — `Icon.ColorOverride = Tokens.X` snapshots the token and wins over the live
  path. Fix: set `Color = ThemeColor.Primary/Subtle/Muted` and drop `ColorOverride` (keep it only for the arbitrary
  per-file-type color at :458).
- **General pattern:** any control with a `_built` one-shot guard that pushes token values into plain `int`/`Color`
  properties, with no `TokensChanged` re-push, goes stale. Prefer live token resolution at paint/layout time.

## Enforcement (so it stays true)

**Primary — a Roslyn analyzer** (new diagnostic in `Darkraise.Win32UI.Generators`, e.g. `DRUI020`) scoped to
`Controls/**` + `Builder/**`, flagging (a) `new Color(...)` / `Color.FromArgb(...)` from integer literals and
named/hex colors; (b) string literals in a font-family position; (c) numeric literals to `CornerRadius(...)`,
`Padding(...)`, StackLayout gap, `FontWeight`/`FontSize` args. Escape hatch: a `[ThemeExempt("reason")]` attribute /
`// theme-exempt:` comment so the legitimate exceptions (1px hairline, 0.5 snap, 3px focus, gradient/premultiply math,
transparent) stay legal **and self-documenting**. Compile-time, exact-span, ships in the existing generator project.

**Stopgap (land today):** a `Darkraise.Tests` test that greps the control tree for `new Color(` / `Color.FromArgb(` /
`"Consolas"` / bare numeric literals in the flagged call shapes and asserts the count stays at a frozen baseline — so
no *new* violations land while the 51 are burned down.

**Sequence:** grep-test now (stop the bleed) → add the tokens + remediate the 51 → replace the test with the analyzer
at baseline zero. Reject a review checklist as the sole mechanism — §12 is exactly the discipline that erodes without
machine enforcement (51 findings across otherwise-disciplined controls prove it).

## Full remediation checklist

Grouped by file, high→low. (Colors/derivation first — they affect correctness and the shared-token story; fonts and
sizes are mostly mechanical swaps once the tokens exist.)

**High**
- `MultiSelect.cs:562` raw white check → `Primary.Foreground`.
- `DataGrid.Selection.cs:163` (0.28) + `TreeView.cs:250` (0.20) → shared `Tokens.SelectionFill`.
- Mono font: `CodeDisplay.cs:60/559`, `CountdownTimer.cs:55/72`, `Kbd.cs:61/87` `"Consolas"` → `Tokens.FontFamilyMono`.

**Medium**
- Accent border: `WindowDialog.cs:332/342`, `ModalDialog.cs:307` `Lerp(Border, accent, 0.5)` → `AccentBorder`.
- Weight literals → `FontWeightBold`(600)/`FontWeightMedium`(500): `LabelBuilder.cs:25/32`, `Badge.cs:316/367`,
  `Chart.cs:1133`, `SidebarSection.cs:31`, `ThemeSettings.cs:219/232/268`, `TimePicker.cs:190`, `Toggle.cs:206`,
  `ModalDialog.cs:490`, `NotificationCard.cs:169`.
- Control-row heights frozen at 32 → `Tokens.Cell` (must follow density): `Collapsible.cs:17`, `TabControl.cs:18`,
  `ColorPicker.cs:228`, `SidebarCollapseButton.cs:22-23` (route both axes so it stays square).
- `Skeleton.cs:41` `CornerRadius(4)` → `RadiusSm`; `Alert.cs:20` `Padding(16,12)` → `SpacingLg`/`SpacingMd`.
- `Window.cs:456` light-branch white → `Surface1`.

**Low**
- Ghost close-chip (×4): `Banner.cs:165`, `Drawer.cs:296`, `NotificationCard.cs:269`, `ModalDialog.cs:421` →
  `SubtleHoverFill` fill + `RadiusSm` radius.
- `Highlight.cs:90` Primary@60 → `HighlightFill`.
- Radius literals `6f`/`4f` → `RadiusSm`: the close-chips above + `TabGlyphLayout.cs:155`.
- StackLayout gap literals → `Spacing*`: `Accordion.cs:16` (4→Xs), `ColorPicker.cs:262` (12→Md), `Alert.cs:21`,
  `Button.cs:45` IconTextGap(8)→`SpacingSm`, and ~40 similar constructor gaps.
- Row-height `FileBrowserView.cs:130` ItemHeight 32 → `Cell`.
- Font size ramps `Badge.cs:462` / `Kbd.cs:109` → Caption/`FontSize*` (per the §4 decision above).
- Live-switch: `ColorPicker.cs:225/287`, `FileBrowserView.cs:158/274/449` (patterns above).

## Status

Audit only — **no code changed** (docs-only phase). This is the remediation plan for a later code phase; it needs the
owner's go-ahead to execute. Relates to the theming findings T1–T7 in
[2026-07-07-design-signoff-review.md](2026-07-07-design-signoff-review.md) (T1 = the `SelectionFill` token, now
concretely scoped here).
