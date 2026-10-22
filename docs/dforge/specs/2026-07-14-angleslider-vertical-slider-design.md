# AngleSlider anatomy + vertical Slider — design (Phase 7.10, findings DR-12/DR-13, G6/DR-1; absorbs 07-02 #12/DR-8)

Status: accepted 2026-07-14 (controller design off the 7.10 recon). Normative acceptance contract:
docs/win32ui/design/range-pickers.md — family grammar (:3-10), §Slider (:12-108), §AngleSlider
(:205-284). This doc records mechanism decisions + absorbed slices; the contract governs
recipes/values/keyboard.

## What exists (recon-verified)

Slider (343 lines) is horizontal-only: no Orientation member, X-only hit mapping (UpdateValueFromX
:320-332), left-to-right fill, height fixed to ControlHeight; builder has no orientation. Keyboard IS
done and pinned (Task 4.5b — ValueScrollKeyboardTests, incl. Esc-restores-pre-drag; the review's DR-3
is stale). Token divergences: rail Surface2 (:75) not SurfaceSunken; thumb stroke Surface3 in every
state (:106/:111/:116) not Border/BorderSubtle (the DR-9 slice). The Diamond thumb still does
`ResetTransform + manual parent-chain walk` (:162-186 — the 07-02 #12/DR-8 transform-detach bug). No
motion tween on track-click/programmatic sets (DR-11 — NOT this item). AngleSlider (164 lines) paints
only a 2px Border ring + 12px plain thumb + a NON-SPEC 4px center dot; zero is at 3 o'clock (cos/sin
:71-73, Atan2 :129 — DR-12); no sweep, no sunken ring, no readout, no notch (DR-13); no state recipes
(ComputeBoxStyle => Default, no focus ring despite Focusable — the DR-15 ladder); keyboard IS done and
pinned (arrows/Shift 15°/Home/wrap — DR-14 stale). Precedents: CircularProgressBar.DrawArc (:247-275,
MoveTo-first stray-spoke guard + 360° AddEllipse degenerate case) is the sweep mechanism; AngleTween
(internal, reduced-motion aware) is the shorter-arc interpolator DR-16 names; RatingGroup is the
sibling state/focus model.

## Mechanism decisions — Slider orientation (G6 = Build)

1. **`public Orientation Orientation { get; set; }`** (existing layout enum; Horizontal default;
   setter invalidates + RequestHostLayout). Vertical = identical anatomy rotated 90°: rail a 4px pill
   along Y, **fill grows UPWARD from the bottom** (bottom = Min), thumb travels Y, hit mapping
   inverted-Y (UpdateValueFromPoint replaces UpdateValueFromX — one shared mapper parameterized on
   axis). Measure: horizontal = length 200 default (min 120) × Cell cross; vertical = Cell cross ×
   length 200 default (min 96). Ticks render RIGHT of the rail when vertical (below when horizontal),
   growing the cross axis to CellLg exactly as today. Labels are NEVER rotated. Pixel-snap the rail's
   Y (X when vertical). Keyboard is orientation-independent (the pinned 4.5b table stands verbatim —
   Up/Right always +Step). `SliderBuilder` gains `.Vertical()`/`.WithOrientation(...)`.

2. **One shared painter, parameterized on axis** — no duplicated vertical paint path. While the
   painter is rewritten, adopt the contract tokens (ABSORBED DR-9 slice, 3 literals): rail
   SurfaceSunken (was Surface2), thumb stroke Border (was Surface3), disabled stroke BorderSubtle.
   Pins added; no existing test pins the old tokens (SliderTests is measure-only).

3. **#12/DR-8 fix**: the Diamond thumb rotates about its WORLD-space center via
   `ctx.TransformPoint(...)` (design-system §11 discipline — transforms post-multiply; pivot through
   TransformPoint), never `ResetTransform` + manual ancestor walks. The manual `ax/ay` chain sum dies.

## Mechanism decisions — AngleSlider rebuild

4. **12-o'clock zero, clockwise (DR-12)**: paint maps angle θ → screen via (θ − 90°) in BOTH
   directions — thumb/sweep placement AND the Atan2 input inverse (pointer at top = 0°, right = 90°).

5. **Full anatomy (DR-13)**: ring track = 4px circular stroke SurfaceSunken (radius = box/2 −
   SpacingXs); sweep = Primary.Base 4px arc, ROUNDED caps, 0°→value clockwise (CircularProgressBar's
   path mechanism: MoveTo-first, 360° degenerate → full ellipse; rebuilt only on angle change);
   thumb = 12px Primary.Base circle + 1px Border stroke riding the ring; readout centered, Body 13
   Foreground, "{deg}°" (pressed → Emphasis 14/600 per the states table); origin notch 1×4px Border
   just OUTSIDE the ring at 12 o'clock (disabled → BorderSubtle). The center dot is REMOVED
   (sanctioned: non-spec — DR-13 says so explicitly).

6. **Variants**: `public bool Compact` — 48×48 box, readout hidden (default 80×80, readout shown).
   `public float? Step` (degrees) — snaps drag AND overrides the keyboard step (Shift stays 15°);
   **Alt held during drag bypasses the snap** (contract). Null = continuous drag, 1° keyboard
   (existing pinned behavior unchanged).

7. **States ladder (the contract table; DR-15 absorbed — it IS the AC section)**: thumb hover
   Primary.Hover (90/140 tempo), pressed Primary.Pressed instant + readout Emphasis; focus-visible =
   1px BorderFocus CIRCLE + 3px halo @25% just outside the ring track (a stroked ellipse — circular,
   NOT the bounding square, and not BoxStyle's rect ring: paint it in the control's own pass);
   disabled 45% + notch BorderSubtle. Wired through the standard state invalidation (setters
   invalidate).

8. **Motion**: programmatic `ValueDegrees` changes animate sweep+thumb along the SHORTER arc over
   150ms (Tokens.MotionStateMs) via the existing internal `AngleTween` (reduced-motion aware for
   free); crossing 0° never unwinds a full turn; drag tracks 1:1 instantly. Requires the established
   FrameScheduler continuous registration (OwnerWindow set — the known gotcha) with unregister at
   settle.

## Out of scope (ledgered)

Slider track-click/programmatic value tween (DR-11); Slider wheel/IScrollable; RangeSlider (Appendix
B, stays proposed); Slider Small/size-ramp sweep (Phase 8); AngleSlider invalid state (contract: N/A);
value tooltip changes beyond the vertical-side placement clause.

## Tests (acceptance)

(a) Orientation: vertical paint ops — rail along Y pixel-snapped X, fill anchored at BOTTOM growing
up, ticks right of rail; hit map bottom=Min/top=Max; measure 96-min/Cell-cross; horizontal regression
pins (200 default, existing measure tests untouched); builder round-trip. (b) Keyboard unchanged in
BOTH orientations (Up/Right +, pinned table; Esc-restore still green). (c) DR-9 pins: rail
SurfaceSunken, stroke Border, disabled BorderSubtle. (d) #12: Diamond thumb under an ancestor render
transform rotates about the TRANSFORMED center (TransformPoint path; regression with a translated
parent); no ResetTransform call remains. (e) DR-12: value 0° paints thumb at top-center, 90° at
right (clockwise); pointer-at-top input yields 0°. (f) Anatomy ops: sunken ring, sweep arc rounded
caps 0→value (zero value = no arc; 360 → ellipse), thumb + Border stroke, readout text (hidden when
Compact), notch outside ring at 12, NO center dot (regression pin on its removal). (g) States: hover/
pressed fills at tempo, pressed readout Emphasis, circular focus ring+halo ops (keyboard-only),
disabled 45% + notch BorderSubtle. (h) Step: drag snaps to Step, Alt bypasses, keyboard steps by
Step; null-Step behavior unchanged (existing ValueScrollKeyboardTests pins stay green verbatim).
(i) Shorter-arc: 350°→10° animates through 0 (AngleTween), reduced-motion snaps, settle unregisters.
Demo: vertical sliders + rebuilt AngleSlider (default/compact/stepped) sections.
