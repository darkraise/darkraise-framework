# Task 8.2b Wave 1 — report

Baseline verified before work: e413ec4, suite 6,364 passed / 1 skipped / 0 failed, DRUI020 = 400
(raw 800 ÷ 2, `-t:Rebuild`, "Build succeeded").

**Commit range:** `e413ec4..201c241` (4 commits, local only)

| Commit | Cluster | DRUI020 after | Suite |
|---|---|---|---|
| 9167807 | A — mint §3.6 constants (Theming/ + pinning tests) | 400 (unchanged, as expected) | 6,367 / 1 skip / 0 fail |
| 490e7ed | B — SyntaxTheme.cs | 334 (−66) | 6,367 / 1 skip / 0 fail |
| 86e2ca5 | C — ColorPicker.cs + ColorPickerParts.cs | 278 (−56) | 6,367 / 1 skip / 0 fail |
| 201c241 | D — the four ruled families | 228 (−50) | 6,367 / 1 skip / 0 fail |

**Final: suite 6,367 passed / 1 skipped / 0 failed; DRUI020 = 228 (raw 456).** Monotonically
decreasing at every step; every count taken from a "Build succeeded" `-t:Rebuild` build.
(+3 suite tests are the new constant pins in `ThemeTokenTests`.)

## Cluster A — new §3.6 constants (9167807)

All in `Theming/` (outside analyzer scope): `ThemeTokens.FormLabelGap => 6`;
`ThemeTokens.RadiusPill => RadiusTokens.Pill` with `RadiusTokens.Pill = 9999` as the single written
sentinel (the Pill axis `Button` row now resolves from it); per-role scrims `ScrimOwnerDim`
(0,0,0,100), `ScrimModalBackdrop` (0,0,0,110), `ScrimMediaHover`/`ScrimMediaRest`
(0,0,0,120 / 0,0,0,70) — values byte-identical, roles deliberately not unified.
Pinning tests: `SystemConstants_AreFixedAcrossThemes` extended (FormLabelGap 6, RadiusPill 9999),
new `ScrimConstants_KeepPerRoleValues` (both modes), new `RadiusPill_MatchesTheRadiusTokensSentinel`
(ThemeTokens ↔ RadiusTokens agreement).

## Cluster B — SyntaxTheme.cs, 66 sites (490e7ed)

48 fixed to their triage-named semantic homes (Ruler→`Border`, DiagnosticError/DiffDeleted→
`Destructive.Base`, DiagnosticWarning→`Warning.Base`, DiagnosticInfo/DiffModified→`Info.Base`,
DiagnosticHint→`ForegroundMuted`, DiffAdded→`Success.Base`) — sanctioned visual corrections.
18 exempted: the two bracket-pair rainbows (`[ThemeExempt]` VS Code Dark/Light fixed reference
palettes).

**Liveness finding (the caution was warranted):** `DarkChrome`/`LightChrome` were
`static readonly ChromeLiterals` tables — token reads placed there would have been snapshotted once
at type load (the Task 2.7 / L16–L20 stale-token bug class). But `SyntaxTheme.Dark`/`Light` are
uncached properties calling `Build()` fresh on every access, so the restructure dissolved the
tables into `Build()` itself: every semantic entry is now a live `ThemeManager.Current` read at
call time, and the only remaining statics are the two `[ThemeExempt]` bracket-rainbow `Color[]`
fields (genuinely fixed). Net: the chrome now tracks theme/accent/palette switches with no
snapshot risk. One pre-existing approximation carries over unchanged and is documented in the
code: `Build(mode)` for the *off-mode* palette approximates via the live tokens (the only
production call site always requests the live mode).

## Cluster C — ColorPicker.cs + ColorPickerParts.cs, 56 sites (86e2ca5)

Exempted 51: `DefaultPresets` (27 diagnostics, one field-level `[ThemeExempt]` — reference swatch
content), `_value` black seed (3, user data), HueSlider spectrum stops (21, extracted to a
`[ThemeExempt]` static `HueStops` field — color-model constants; also stops rebuilding the array
per paint). Fixed 5: root label gap 6 → `Tokens.FormLabelGap` (ruling-1 family member), area gap
8 → `Tokens.SpacingSm`, `FlowLayout(8, 8)` → `Tokens.SpacingSm` ×2, and
`ColorSwatchButton.Radius` converted to a nullable override resolved `Radius ?? Tokens.RadiusMd`
in `ComputeBoxStyle` (property initializers can't reach instance tokens). One test updated for the
nullable type (`ColorPickerTests.cs:184`, `int` → `int?` local); the test's assertions still pin
the same live-re-resolve behavior.

## Cluster D — the four ruled families, 50 sites (201c241)

- **Label gap (ruling 1), 4 fixed:** Field.cs, RadioGroup.cs, ThemeSettings.cs ×2 →
  `Tokens.FormLabelGap`, value-identical (ColorPicker's landed in cluster C).
- **Pill (ruling 3), 9 fixed:** Box, Badge, Avatar, Carousel, NotificationBell, Steps ×4 →
  `Tokens.RadiusPill`, value-identical.
- **Scrims (ruling 4), 24 cleared (20 fixed + 4 exempt):** Window.cs `DisabledDimScrim` static
  field deleted, paint site reads `Tokens.ScrimOwnerDim`; ModalDialog backdrop →
  `Tokens.ScrimModalBackdrop`; Carousel arrow plates → `Tokens.ScrimMediaHover/Rest` (the static
  `PaintArrow` now takes a `ThemeTokens` parameter). The white arrow glyph (255,255,255,230) is a
  `[ThemeExempt]` field; its disabled variant now derives via `DisabledOpacity` per the triage FIX
  (alpha 90 → 103 — the one sanctioned visual delta in this cluster).
- **Sidebar rhythm (ruling 2), 13 exempted:** the 2px/6px rhythm values extracted to
  `[ThemeExempt]` members (`Sidebar.SectionsHostPadding`, `Sidebar.InterSectionGap`,
  `SidebarSection.SectionPadding`, `SidebarSection.LabelMargin`) carrying the ruling-2 rationale;
  values unchanged.

**Pins lowered (same commit):** `LiteralBaselineTests` inline-color pin 17 → 12 (Carousel scrim
pair −2, glyph pair −2 via the target-typed exempt field, ModalDialog −1). No other pattern's
count moved; the two-direction ratchet passes.

## Triage / ruling corrections found (with evidence)

1. **Ruling 4's Carousel line refs were off.** The 120/70 black pair sits entirely on
   Carousel.cs:683 (two `new Color(0,0,0,…)` on one line); line 687 holds the *white glyph* pair,
   which the triage itself verdicts separately (enabled EXEMPT / disabled FIX-via-DisabledOpacity).
   Handled per the actual code + triage verdicts; the ruling's intent (the 120/70 pair) is fully
   satisfied.
2. **Badge.cs:288 — triage and ruling genuinely conflict, and the underlying spec divergence is
   real.** Triage: FIX → `Tokens.RadiusSm`, citing status.md ("Container: rounded rect,
   `RadiusSm`" — confirmed at docs/win32ui/design/status.md:20, which reserves pill for *overlay
   count* badges). Ruling 3 lists 288 as a pill site with "zero visual change (same value)".
   I followed the ruling (→ `Tokens.RadiusPill`, no visual change), but the inline Badge container
   *does* render as a pill today while the spec says RadiusSm — that reconciliation (doc change vs.
   a sanctioned visual snap) needs an owner, suggest the 8.7 docs pass.
3. **ModalDialog.cs:420 — same shape.** Triage: FIX → `SurfaceBase.WithAlpha(153)` per modals.md:8-9
   (confirmed: the spec'd shared scrim is "SurfaceBase at 60% alpha"). Ruling 4: keep black@110
   byte-identical as `ScrimModalBackdrop`. Ruling applied; the modals.md spec-vs-implementation
   divergence (black@110 ≈ 43% vs SurfaceBase@60%) is recorded here for the 8.7 docs pass.

## Named deferrals (out of wave-1 scope, for wave 2)

- **SidebarSection.cs:23 and :45** (2px inter-row stack gaps): :23's triage FIX ("drop the spacing
  argument") was paired with the label-margin restructure that ruling 2 overruled — applying it
  alone would change visuals (2 → 0 gap), which ruling 2 forbids. Both sites should join the
  ruling-2 rhythm exemption in wave 2.
- **Drawer.cs:279** (`new Color(0, 0, 0, (byte)(110 * Eased))`): sibling of the modal backdrop —
  should compose from `Tokens.ScrimModalBackdrop` (e.g. alpha-scale it) in its file's wave.
- All other remaining FIX/EXEMPT sites in files this wave touched (ThemeSettings 43/44/72/283…,
  Badge 522/553-555…, Avatar 211-223, NotificationBell 75, Sidebar 54/65/76/113/217,
  SidebarSection 40, Field 17/106, RadioGroup 32, ModalDialog 37, Carousel 261) are Wave-2 scope
  per the brief and remain flagged — verified none of the wave-1 assigned lines still appear in
  the DRUI020 output (SyntaxTheme.cs and ColorPicker*.cs emit zero diagnostics).
