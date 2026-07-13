# ButtonGroup fused-segment rebuild — design (Phase 7.1, finding A-17)

Status: accepted 2026-07-13 (controller design off the 7.1 recon). Normative acceptance contract:
docs/win32ui/design/actions.md §ButtonGroup (anatomy/states/motion/keyboard/D2D notes). This doc records
the mechanism decisions and sanctioned breaks; it does not restate the contract.

## What exists (recon-verified @ 8d92462)

ButtonGroup is a 75-line `Panel` with a zero-gap horizontal StackLayout and the 4.5a Left/Right roving
`OnKeyDown` (no-wrap, disabled-skip, focus-only — 6 tests in RovingGroupKeyboardTests). Everything else in
A-17 is open: doubled 2px seams, uniform per-segment radii, no z-bump. `CornerRadius` is per-corner capable
end-to-end for FILL/STROKE (record struct + IPathBuilder per-corner path); only `SetClipRoundedRect`
degrades non-uniform radii to a square clip (§M #2) — irrelevant here because Button never clips children.
`Control.PaintOnTop` (Control.cs:359) exists and is unused by Button/ButtonGroup.

## Mechanism decisions

1. **Segment position seam**: internal enum `ButtonGroupPosition { None, First, Middle, Last }` +
   `internal Button.GroupPosition` (default None). ButtonGroup assigns positions whenever its child list
   changes (single child = both ends rounded: First|Last semantics — add a `Sole` member or treat
   single-child as None; DECISION: `Sole` member, rounds all four). `Button.ComputeBoxStyle` maps:
   None → uniform `RadiusButton` (today's behavior, bit-identical); First → (R,0,0,R); Middle → 0;
   Last → (0,R,R,0); Sole → uniform R. No BoxStyle change needed.

2. **Shared 1px divider = −1px overlap arrange** (NOT suppressed leading borders — recon gotcha:
   non-uniform `PaintedBorderThickness` degrades `EffectiveRadius`/focus-ring to square). ButtonGroup owns
   its arrangement: children lay out horizontally with each subsequent child shifted −1px so adjacent 1px
   borders coincide; group desired width = Σ children − (n−1). Implementation may be a PerformLayout
   override or a tiny dedicated layout; the public `Layout` property stops being the extension point —
   SANCTIONED BREAK: the demo's "vertical ButtonGroup" hack (reassigning Layout) is deleted with the
   banned-pattern demo cleanup (A-31); actions.md defines no vertical group.

3. **Divider never recolors** (actions.md States): grouped segments (GroupPosition != None) pin their
   BORDER color to the variant's rest border across hover/pressed (fills still change and stop at the
   seam). Rationale: with overlap, the top-painted segment's border IS the shared divider; if hover changed
   border color (Outline variant does today) the z-bump would recolor the seam, violating the contract.
   Focus-visible is exempt — the ring/halo is ink, not the divider.

4. **Z-order bump**: when grouped, Button maintains `PaintOnTop = IsHovered || IsPressed || IsFocusVisible`
   (updated in the same state transitions that call InvalidateBoxStyle; cleared when leaving the group).
   This puts the active segment's border and 3px halo above both neighbors. Hit-testing/layout order
   unchanged (PaintOnTop is paint-only by contract).

5. **Keyboard**: the existing 4.5a OnKeyDown is kept verbatim (its 6 tests must stay green untouched).

6. **No same-variant/size enforcement** (A-17's required list omits it; the spec's Do/Don't governs
   usage). The demo becomes the exemplar instead: replace the four current sections — "Mixed variants",
   "Vertical", and the Primary-as-current-page "pager" are A-31 banned patterns — with spec-conformant
   variants (joined Secondary row, icon-only toolbar segments, per-segment Disabled showing the
   BorderSubtle divider drop, and a pager built correctly). Where selection semantics were being faked,
   the demo copy points at SegmentedControl.

7. **Disabled divider** (actions.md States): a disabled segment's dividers drop to `BorderSubtle` — with
   the pin-to-rest-border rule this means the grouped border color resolves per-segment:
   disabled → BorderSubtle (under the 45% dim), else variant rest border.

## Out of scope

Size ramp coupling (7.2 lands next; group height text in actions.md references the shared size token —
until 7.2, all segments are the single 32px size, which satisfies "same size token" trivially). Split
button (spec bans it here). SegmentedControl. §M #2 clip degradation (not hit).

## Tests (acceptance)

Render-level via RecordingDrawingContext (the established VisualEffectRenderTests shape): (a) 3-segment
group paints exactly ONE 1px hairline between adjacent segments (assert border-rect coincidence at the
seam x-coordinates, group width = Σ−2); (b) end segments emit per-corner radii (First left-rounded only,
Last right-rounded only, Middle square) — assert via the recorded rounded-rect ops' CornerRadius; (c)
hovered middle segment paints AFTER its neighbors (op sequence) and its fill does not cross the seam; (d)
focus-visible segment's ring/halo ops present and painted above neighbors; (e) grouped hover does NOT
change border color (Outline variant pin); (f) disabled segment's border = BorderSubtle; (g) standalone
Button (GroupPosition None) box style bit-identical to today (regression pin); (h) the 6 existing keyboard
tests untouched and green; (i) single-child group rounds all corners (Sole).
