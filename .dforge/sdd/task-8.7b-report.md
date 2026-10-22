# Task 8.7b report — roadmap-closing docs pass

Implementer report. Branch `feat/win32ui-framework`, baseline `a55f2cd`. Eight items, eight commits, all
docs-only (`docs/win32ui/**/*.md`); verified per-commit that no non-doc file was touched. The concurrent
agent's changelog commit (`3384b19`) is interleaved in the range and is not mine.

**Commit range:** `a55f2cd..d5b6604` — mine: `89f335b`, `688880b`, `9a74594`, `4c2b541`, `0cdf75e`,
`0f10821`, `e9f5c18`, `d5b6604`.

## Per-item summary

### Item 1 — Primary-accent derivation drift → `89f335b`

design-system.md §3.4 gained a "Reference hexes vs resolved values" paragraph after the accent table:
neutral (§3.1–§3.3) and semantic hexes are authored byte-exact; the `Primary` bases are stored as HSL
ramps and resolve through HSL→RGB at theme build, so a resolved channel may differ ±1/255 from the
printed reference (default teal resolves `#14B8A5` dark). Evidence: `AccentPalette.cs:121-134` (teal
ramp), `:277-282` (`ColorHelper.FromHsl` resolve), `AccentColor.cs:43-44` (shade 500 dark / 600 light),
`ThemeManager.cs:294-303` (semantic bases authored as byte literals — which is why the tolerance is
scoped to the `Primary` row only, a precision the ruling's "non-Neutral" wording glossed over),
`ThemeManager.cs:434,443` (neutrals authored byte-exact).

### Item 2 — text-input.md placeholder-ellipsis contradiction → `688880b`

Resolved in favor of §9 per ruling: placeholders carry no ellipsis. Fixed five spots: the Search preset
placeholder ("Search…" → "Search"), the TextBox copy rule (now states "no terminal period and no
ellipsis (§9)" with the example de-ellipsized), Textarea's invitation example plus its explicit
"ellipsis allowed here" waiver (the direct §9 contradiction), InputGroup's "Write a reply…", and
TagsInput's "Add a tag…". Kept as sanctioned §9 case-2 in-progress status labels: "Verifying…"
(InputOTP busy) and "Listening…" (HotkeyInput armed). Note: the docket's :35-vs-:58 line refs had
drifted; the ban clause and examples were re-located by pattern.

### Item 3 — SegmentedControl Filled-hover adjudication → `9a74594`

**The two clauses:** Variants said a hovered-unselected Filled segment fills `Surface3`; the States
table said `Surface1` "one step above the sunken track".

**What the control actually does** (read, not run — `SegmentedControl.cs`): the Filled/Elevated track
rests at `Surface1` (`TrackRestFill`, :46-47, :114 — not `SurfaceSunken`); a hovered-unselected segment
fills `Tokens.HoverStepFor(HostSurface, TrackRestFill)` (:138-142), i.e. one visible step above the
track resolved host-relatively via the SurfaceStepping rung ladder (`SurfaceStepping.cs:27-35,63-80`) —
**`Surface2` on page-level hosts** — and pressed takes `PressStepFor`, one further step (`Surface3`).

**Which clause won:** neither, verbatim. The States clause's *model* won (one step above the track), but
with the correct step being `Surface2`, not `Surface1`; the Variants clause's `Surface3` is actually the
pressed step. The spec now states the host-relative rule with the page-level resolution in both places.

Consequential same-section truth fixes, all read from the renderer: track fill is variant-owned
(`Surface1` Filled/Elevated, host surface Outlined); segment fills inset 1px (Elevated chip 2px);
separators are 1px `Border` between unselected neighbors; unselected labels are `Foreground`
(`ForegroundMuted` only in Elevated), Outlined's selected label `Primary.Base` (:314-316); a hovered
*selected* chip stays `Primary.Base` — `isHov` excludes the selected index (:129) and the chip fill has
no hover branch (:142) — spec now says re-clicking the selection is a no-op so it offers no hover shift.

### Item 4 — Badge radius → `0cdf75e`

status.md's Badge container changed from `RadiusSm` to a pill at `RadiusPill` (§3.6, clamped to half
the height) per ruling. Evidence: `Badge.cs:290-298` (`Radius = CornerRadius(Tokens.RadiusPill)` on the
inline box) and `:370-379` (overlay path at `h/2` capsule). Same divergence fixed where it was
restated: design-system.md §5's `RadiusSm` example list dropped "badges", and navigation.md's Sidebar
badge bullet ("`RadiusSm` pill") now reads "`RadiusPill` capsule". Kbd verified still `RadiusSm`
(`Kbd.cs:62`) and untouched.

### Item 5 — Modal scrim → `0f10821`

modals.md's shared-scrim recipe changed from "`SurfaceBase` at 60% alpha" to `ScrimModalBackdrop`
(§3.6, fixed black 110/255 ≈ 43%, both themes), blur-snapshot half unchanged. Evidence:
`ModalDialog.cs:420`, `Drawer.cs:279`, `ThemeTokens.cs:145`. The controls-catalog ModalDialog row
carried the same stale "at 60% alpha" and was fixed with it. modals.md's WindowDialog blocked-owner row
now names `ScrimOwnerDim` (shipped `Window.cs:668`; its "~40% black" value was already truthful).

### Item 6 — Sidebar rail rhythm → `e9f5c18`

navigation.md's Sidebar anatomy replaced the SpacingLg-per-section model with the shipped hand-tuned
2/6px rhythm as a new "Rail rhythm" bullet, and the section-label inset is now the composed 12px
(4px section inset + 8px label margin). Evidence — every constant carries the `[ThemeExempt]` whose
reason text names this very reconciliation: `Sidebar.cs:24` SectionsHostPadding (0,2,0,6), `:30`
InterSectionGap 2; `SidebarSection.cs:19` SectionPadding (4,2,4,8), `:25` LabelMargin (8,2,0,6), `:31`
LabelToRowsGap 2, `:37` InterRowGap 2; `SidebarItem.cs:19` RowVerticalPadding 6, row height pinned to
`ControlHeight` (`:207`).

### Item 7 — §3.6 additions → `4c2b541`

design-system.md §3.6's table gained rows for `FormLabelGap` (6px), `RadiusPill` (9999 sentinel), and
the per-role scrims `ScrimOwnerDim` (0,0,0,100), `ScrimModalBackdrop` (0,0,0,110), `ScrimMediaHover` /
`ScrimMediaRest` (0,0,0,120 / 0,0,0,70), marked *fixed*; the deliberate-non-unification note from the
code comment is carried under the table; the fixed-constants axis bullet and §5's Pill-axis sentence
name them. Evidence: `ThemeTokens.cs:131-151,188-196` and `RadiusTokens.cs` (`Pill = 9999`), both from
commit `9167807`; role confirmation at the four call sites (ModalDialog/Drawer/Window/Carousel).

### Item 8 — known-limitations.md refresh → `d5b6604`

Removals, each verified against the tree: §7's "All-or-nothing clipping (Resolved)" — verified
`ContainerControl.Overflow` at `ContainerControl.cs:23` + `Controls/Overflow.cs`; fixed by `70b3742` —
and §7's "No universal Min/Max (Resolved)" — verified `Control.cs:220-271` and the `Measure` clamp at
`Control.cs:1238-1243`; fixed by `8ac56ba`. The still-open stretch-vs-Max residue inside the second
entry was kept as its own `[gap]` bullet; the "No ellipsis (partially resolved)" entry stays (Label
trims, listed consumers still hard-clip); Stack.Wrap/Grid.Responsive stubs re-verified `[Obsolete]`
(`LayoutPrimitiveBuilders.cs:99,139`). Additions: §9 window work-area clamp (`Window.cs:1261-1269`,
`HandleGetMinMaxInfo` caps `ptMaxSize`/`ptMaxTrackSize` at `rcWork` — the docket's :1272-1273 had
drifted to the `ptMinTrackSize` lines); §10 `IDrawingContext.DrawImageData` byte[]-narrowing
(`IDrawingContext.cs:178-200`; 8.5a deferral #2, ledgered `b2dd921`); §11 the sanctioned §9 case-1
ellipsis record for "Go to symbol…" (`CodeDisplay.Outline.cs:254`).

## Could-not-verify / chose-not-to-change (named)

1. **Sidebar section-label styling** — navigation.md says Caption 11/600 `ForegroundSubtle` sentence
   case; shipped (`SidebarSection.cs:51-58`) renders `ToUpperInvariant()` (ALL-CAPS), `FontSize.Sm`
   (12px), bold, `ThemeColor.Muted`. ALL-CAPS collides with §4's Kbd-only exemption, a load-bearing
   rule, so per the governing principle this may be a *code* bug rather than a doc to align — no ruling
   covers it. Left unchanged, escalating here.
2. **Sidebar rail icon size** — navigation.md says 20px rail icons (§8); shipped `SidebarItem.cs:47`
   is `IconSize = 16`, and the collapsed-width invariant comment (`Sidebar.cs:44-47`) computes with a
   16px icon. No ruling; left unchanged, flagged.
3. **Carousel arrow recipe** — containers.md prescribes `SurfaceOverlay` fill + 1px `Border` +
   `Foreground` glyph, hover `Surface3`; shipped (`Carousel.cs:682-706`) paints
   `ScrimMediaRest`/`ScrimMediaHover` plates with a fixed white glyph, and the code comment says CL-19
   owns any further arrow redesign. Item 7's §3.6 rows now name the media pair (making this drift
   visible), but rewriting the Carousel spec was not ruled — left unchanged, flagged.
4. **window-shell.md "~40% black scrim"** (:47, :59) — value-accurate but not yet using the
   `ScrimOwnerDim` name; left for a naming sweep (modals.md's cross-reference to it now carries the
   name).
5. **AppBar search placeholder "Search projects…"** (navigation.md:442) — carries a self-declared
   case-1 sanction ("it opens an overlay requiring input"), which is only true of the collapsed
   sub-720px icon form; the expanded search is an inline input, where item 2's no-ellipsis ruling would
   apply. Outside item 2's scope (text-input.md); left unchanged, flagged for a controller call.
6. **`AccentColor.cs:39` XML doc** states the teal preset "yields `#14B8A6`" — the same
   nominal-vs-resolved imprecision item 1 fixed in the doc, but it is code, which I may not touch;
   flagged for the code-side agent.
7. **Hovered-selected segment vs §6** — shipped SegmentedControl never shifts the selected chip to
   `Primary.Hover` (evidence in item 3). The spec now describes that reality. If the controller reads
   §6's "Solid-accent controls: `Primary.Hover`" hover row as binding on committed-value chips (it does
   bind on CheckBox/RadioButton per their specs), this is a code gap to raise — reported rather than
   re-litigated.
8. **Modal blur radius "8px"** (modals.md) — pre-existing value adjacent to the item-5 edit; not part
   of any ruling and not verified against the blur call site, so it was left exactly as it stood.

No ruling was found to be contradicted by evidence; the one precision correction applied (item 1's
tolerance being scoped to the accent row because semantics are authored byte-exact) narrows the ruling
rather than overturning it.
