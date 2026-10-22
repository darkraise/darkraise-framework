# Task 8.2b Wave 2 — report

Baseline verified before work: a361bb1, suite 6,367 passed / 1 skipped / 0 failed, DRUI020 = 228
(raw 456, `-t:Rebuild`, "Build succeeded").

**Commit range:** `a361bb1..3c9c75e` — 13 commits, local only. (One external commit, `abe7a84`
"docs(win32ui): ledger 8.2b wave 1", landed between the baseline and my first commit; it is not
part of this wave's work.)

| Commit | Cluster | Sites cleared | DRUI020 after | Pins lowered |
|---|---|---|---|---|
| eb7bf43 | Sidebar family (Sidebar/SidebarSection/SidebarItem + named deferrals) | 16 (12 fixed / 4 exempted) | 212 | durations 7→6 |
| 5d84f8c | ThemeSettings | 14 (5 fixed / 3 exempted / 6 deleted-redundant) | 198 | — |
| e664169 | Badge + Avatar + NotificationBell | 22 (13 fixed / 9 exempted) | 176 | inline colors 12→11, 10f-class 3→2 |
| 20f538b | Kbd (shadow→hairline rewrite + type ramp) | 9 (9 fixed) | 167 | inline colors 11→10 |
| 2471754 | Modal family (WindowDialog/ModalDialog/Drawer/Collapsible) | 27 (10 fixed / 17 exempted) | 140 | inline colors 10→9 |
| d525b22 | Tab strips (TabGlyphLayout/ElevatedTabStripRenderer/TabControl) | 14 (2 fixed / 12 exempted) | 126 | durations 6→5 |
| 31398f7 | Chart family (Chart/ChartLayoutEngine/ChartScale/CartesianChartRenderer) | 12 (11 fixed / 1 exempted) | 114 | — |
| 6d9fa52 | Date/time + Popover ContentPadding sentinels (10 files) | 23 (12 fixed / 11 sentinel-routed) | 91 | — |
| 1c24214 | Overlays (Popover/Tooltip/HoverCard/Menu/MenuRendering/PopoverPositioner) | 11 (6 fixed / 5 exempted) | 80 | 10f-class 2→1 |
| 68cbeec | Remaining FIX tail (23 files) | 30 (28 fixed / 2 exempted) | 50 | durations 5→3, weights 1→0 |
| c28d96c | Remaining EXEMPT tail (24 files) | 50 (50 exempted/named-zero) | **0** | — |
| c416745 | `.editorconfig`: DRUI020 severity warning → **error** | — | 0 at error | — |
| 3c9c75e | LiteralBaselineTests retired | — | — | file deleted |

Monotonically decreasing at every step; every count from a "Build succeeded" `-t:Rebuild`
(project builds per cluster, full `Darkraise Framework.slnx` rebuild at the final gate).

**Final gate:** full-solution `-t:Rebuild` → "Build succeeded", 0 DRUI020 occurrences, 0 errors,
at error severity. Suite **6,363 passed / 1 skipped / 0 failed** (two consecutive runs). Delta vs
wave-1's 6,367: +1 new Kbd hairline paint pin, −5 retired ratchet facts (net −4, exactly the
ledger'd expectation). `csharpier check` clean over `src/Darkraise.Win32UI/` +
`tests/Darkraise.Tests/` (920 files).

## Flip-bites probe evidence (c416745)

With severity flipped and a throwaway `private const int ProbeGap = 7;` in Kbd.cs:

```
Kbd.cs(21,34): error DRUI020: Hardcoded padding/gap literal in Controls/Builder — resolve from a
Tokens.* value or a §3.6 named rule, or apply [ThemeExempt("reason")] ...
Build FAILED.
```

Probe removed (never committed; `git diff` empty afterwards), clean rebuild "Build succeeded"
with 0 DRUI020.

## Ratchet retirement delta (3c9c75e)

Pins at the moment of deletion: inline colors 9, font families 0, durations 3, weights 0,
10f-class 1 — every pin lowered in the same commit as the change that invalidated it, both
directions green throughout. The commit body records the succession argument: DRUI020 at error is
a strict superset of all five regex families (the analyzer file documents the per-pattern
equivalences), and each surviving pinned literal now carries a member-level `[ThemeExempt]` the
analyzer verifies — strictly more than the text ratchet could. Suite expectation adjusted −5.

## Wave-1 named deferrals — all consumed

- **SidebarSection.cs:23/:45** (now :35/:57): joined the rhythm exemptions as `[ThemeExempt]`
  consts `LabelToRowsGap` (ruling-2 rationale) and `InterRowGap` (navigation.md:36-37's own
  "2px vertical gap between rows" — the spec pins that literal, so it carries the spec citation
  rather than the divergence rationale).
- **Drawer.cs:279**: composes from the constant —
  `Tokens.ScrimModalBackdrop.WithAlpha((byte)(backdrop.A * Eased))` — byte-identical to the old
  `110 * Eased` (DrawerAnimationTests' independent 110-based pin still passes).

## Sanctioned visual corrections applied (all triage-named)

Badge text ramp + §3.4 contrast foreground (white/amber-950 → `ColorHelper.GetContrastForeground`);
Avatar Lg 48→40, ramp 10/18→11/14 (SF-34); NotificationBell 9→11; Kbd Md 11→12 + shadow→
BorderSubtle hairline; ModalDialog TitleIconGap 10→8; SidebarItem icon gap 10→8; Sidebar
transition 250→240; TabControl content swap 150→90; TabGlyphLayout icon gap 6→8; Chart 600/300→240,
hover 140→150, ChartLayoutEngine 6/16→4/12; TimePicker dropdown inset 8→4; Tooltip 6→SpacingSm/
SpacingXs asymmetric; HoverCard slide 10→8; Banner 10→8/12; Stat 10→12; ToolBar 2→4; TreeView 6→8
(icon) and 6→4 (checkbox); DataGrid cell padding 8→12; Marquee 32→48; Transition 300→180;
Swap 200→150. All duration fixes gained reduced-motion zeroing via the tokens.

## Triage / ruling deviations (with evidence)

1. **`Padding(0)` EXEMPT sites → `Padding.Zero`** (SidebarItem:110, TimePicker:35, DatePicker:39,
   DateInput:29, DockPane:34, NumberInput:27, PasswordInput:24, RadioGroup:32, Field:17,
   Accordion:15, ButtonGroup:44). The named zero (`Layout.Padding.Zero`, pre-existing) removes the
   literal entirely — the same disposition the triage itself chose for Sidebar.cs:54/65 —
   value-identical and stronger than an attribute. ThemeSettings' five redundant `Padding(0)`
   assignments were deleted per the triage's own "can simply be deleted" action.
2. **`ContentPadding = 0` family (8 EXEMPT sites) → named sentinels.** Minted
   `Popover.DefaultContentPadding (-1)` / `Popover.NoContentPadding (0)` (each carrying the
   exemption once) and routed ComboBox, DropdownMenu, MultiSelect, CascadeSelect, both DataGrid
   editors, DatePicker, and ThemeSwitcher through them — §3.6's "named so no control writes the
   literal" beats 8 scattered attributes.
3. **CornerRadius.None self-correction.** 2471754 minted `CornerRadius.None` for the scrim fills;
   `CornerRadius.Zero` already existed (Button.cs used it, my pre-mint grep missed it at line 40).
   c28d96c removes `None`; the sites use `Zero`.
4. **SidebarItem.cs:31 vertical inset.** The triage FIX named `SpacingMd` for the horizontal 12
   only; the line's second literal (vertical 6) was unaddressed. Exempted as `RowVerticalPadding`:
   the row's height is pinned to `Tokens.ControlHeight` in `MeasureOverride`, and navigation.md is
   silent on the inner vertical inset.
5. **WindowDialog.cs:305.** The triage EXEMPT covered only the structural zeros; the line also
   carries the unaddressed 14px footer top gap. Kept byte-identical inside the exempt
   `FooterTopGap` member with both facts in the reason.
6. **Sidebar.cs:76/113 named one token per line, but each line carries two values.** Fixed the 4s
   to `SpacingXs` and the 8s to `SpacingSm` — both value-preserving.
7. **ThemeSettings "class already rebuilds on TokensChanged" is not true** — `SyncFromTheme` only
   resyncs row values. Added explicit `Padding`/row-stack re-resolution there (beside the existing
   `CornerRadius` re-resolve) so the token routes actually track density changes.
8. **Alert.cs:154**: took the triage's own alternative ("simply drop the argument") — `fontWeight: 0`
   restated `MeasureText`'s default.

## Suite-stability fixes required by verification (not triage scope)

- **ChartLayoutTests, ContextMenuPositionTests** now `[Collection("ThemeManager")]` + Initialize:
  my ChartLayoutEngine/PopoverPositioner token routes made them read `ThemeManager.Current` live,
  which raced the parallel theme-mutating collections (reproduced, 4-5 failures/run, deterministic
  fix).
- **SliderRebuildTests** drove the live-keyboard `OnKeyDown(int)` overload, which reads the real
  Shift state via `GetKeyState` — a physically held Shift during a run turned Step into 10× (seen
  once: expected 6, got 10 = clamped max). Switched to the existing explicit-shift seam.
- **Textarea resize drag** read the real screen cursor via `GetCursorPos`; a physical mouse move
  between the test's OnMouseDown/OnMouseMove faked a drag delta (seen twice). Added a
  `CursorScreenYForTests` seam mirroring `InputRouter.CursorWindowPositionForTests`; the test pins
  the cursor. Both were pre-existing environmental flakes surfaced by this machine being in active
  use during runs; both root-caused, neither suppressed.

## Named deferrals

**None.** Every triage verdict is consumed; DRUI020 = 0 at error severity; the ratchet is retired.
(Recorded for the 8.7 docs pass, not deferrals of this task: wave 1's Badge-pill-vs-RadiusSm and
modals.md scrim-recipe divergences remain doc items, plus ruling 2's navigation.md reconciliation.)
