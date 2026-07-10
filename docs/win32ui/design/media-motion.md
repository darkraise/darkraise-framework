# Media & motion - design spec

Media & motion controls carry imagery, generated graphics, and animation into an otherwise text-and-surface system.
They obey two shared rules stricter than the rest of the library. First, **motion is causality** (design system §1.4):
nothing in this category loops ambiently — every animation is either a progress signal (the sole sanctioned loop) or a
bounded response to a user action or state change, and every continuous effect must unregister from the
`FrameScheduler` the moment it is idle (§11 budget). Second, **generated graphics keep token discipline**: icons,
QR modules, signature ink, and timer digits are drawn with `Foreground*`, `Primary`, and semantic tokens exactly like
text, never with `Border*`/`Surface*` colors, and the two deliberate exceptions (the QR scan patch and the signature
pad, which stay light in both themes for machine readability and export parity) are called out explicitly below. All
controls here honour reduced motion by snapping to end states (§7), and none of them may invent a new current-item
marker or semantic hue (§2, §3.4).

---

## Icon

### Purpose & when to use

`Icon` renders a single stroke-drawn Lucide glyph (`IconKind`) as passive content: a decoration beside a label, a
leading glyph in a list row, an empty-state illustration, a status marker paired with text. It is **not interactive**.
When the user should click the glyph, do NOT wire events on `Icon` — use `Button` (icon-only variant) which brings the
full §6 state matrix, hit target, and tooltip obligation. For an icon that must spin or pulse, wrap it in `Animate`;
`Icon` itself never moves.

### Anatomy

1. **Glyph** — the Lucide path, stroke-only, round caps and round joins, drawn on a square design grid and centered in
   the control's content box both axes.
2. **Content box** — defaults to exactly the glyph size (16×16 or 20×20); any extra space granted by layout centers
   the glyph, never stretches it.

There is no background, border, or padding of its own. Spacing to adjacent text is the host's job: `SpacingSm` (8)
between an icon and its label inside rows and buttons, `SpacingXs` (4) in dense grid cells.

Stroke width scales with the 16px = 2px baseline (§8), i.e. size ÷ 8:

| Icon size | Stroke | Where                                              |
|-----------|--------|-----------------------------------------------------|
| 16px      | 2px    | Inside controls: buttons, inputs, menu items, badges, table cells |
| 20px      | 2.5px  | Sidebar rails and page headers only (toolbars, tabs, and pagination stay 16px — they are `Cell`-height) |
| 32px+     | 2px fixed | Empty-state and dialog illustrations only — at large sizes proportional stroke turns cartoonish, so clamp to 2px |

### Variants & sizes

- **Inline 16** (default) — the only size permitted inside `Cell`-height controls.
- **Navigation 20** — sidebar rails and page headers only (toolbars, tabs, and pagination use Inline 16).
- **Illustrative 32/48** — empty states and message dialogs; always `ForegroundSubtle` or a semantic base color, never `Primary` (an accent-colored decoration would read as interactive).
- **Color**: default inherits the effective text color of its context (`ThemeColor.Default`). Standalone icons use `Foreground` (primary meaning) or `ForegroundMuted` (secondary). Semantic icons use the matching semantic base and must sit next to text or a tooltip carrying the same meaning (§10).
- **ColorOverride** — an escape hatch for hosts that compute a color no token expresses (e.g. the accent title bar's caption foreground). Application code must not use it to invent palette; if a color is needed repeatedly, it belongs in the tokens.

### States

`Icon` is non-interactive, so hover/pressed/focus/selected do not apply to the icon itself — they belong to the host
control, and the icon simply follows the host's foreground color through each state (e.g. a menu item's icon takes the
item's text color at rest, hover, and disabled).

| State    | Recipe                                                                        |
|----------|-------------------------------------------------------------------------------|
| Rest     | Resolved color (inherit → override → `ThemeColor`).                           |
| Disabled | Follows host: rendered at 45% opacity together with the host's content (§6). A standalone disabled icon also drops to 45%. |
| Busy     | Not applicable — swap the icon for a `Spinner`, don't animate the icon in place unless wrapped in `Animate`. |

Inside interactive rows the icon must set `IsHitTestVisible = false` so hit-testing resolves to the row, not the glyph.

### Motion

None of its own. Color changes driven by the host's state transitions follow the host's timing (90ms micro fades).
Rotation (chevrons) and looping (spinners) are the host's or `Animate`'s responsibility.

### Content & copy

Icons carry no text. When an icon is the only content of an interactive element, that element requires a tooltip whose
text is sentence case and names the action's result ("Copy link", not "Copy Link" or "Link"). Decorative icons need no
tooltip. Never use an icon alone to convey a semantic state — pair with text (§10).

### Keyboard & accessibility

Not focusable, never in tab order. Contrast: glyphs meant to be seen need ≥ 3:1 against their surface, which
`Foreground` and `ForegroundMuted` guarantee; `ForegroundSubtle` is reserved for empty-state art where reduced salience
is the point. `Border*`/`Surface*` colors are banned for glyphs.

### Do / Don't

- **Do** use 16px icons inside every `Cell`-height control; **don't** mix 16 and 20 in the same row of controls.
- **Do** let the icon inherit its host's text color; **don't** hard-set `Primary` on a decorative icon.
- **Do** wrap in `Animate` for a loading spin; **don't** subclass `Icon` to add rotation.
- **Do** set `IsHitTestVisible = false` on icons inside clickable rows; **don't** attach click handlers to `Icon`.
- **Do** clamp illustrative stroke at 2px; **don't** scale stroke past 2.5px anywhere.

### D2D notes

Path geometry is cached per (kind, scale) — invalidate the cache on either changing, and dispose the old path.
Stroke with round caps/joins to match Lucide. Pixel-snap the glyph's translated origin at 1× scale so 2px strokes
don't land on half-pixels and blur. Icon paint is free-tier (§11): no shadows, no per-frame work.

---

## ImageView

### Purpose & when to use

`ImageView` displays a decoded raster image — a photo, a texture, an exported asset, a generated bitmap — scaled to fit
its box and centered, over a transparency checkerboard so alpha reads honestly. Use it wherever the app must show pixels
it already holds or can decode: preview panes in a file browser, asset inspectors, large avatars, a title-bar brand
logo. Do NOT use it for icons (use `Icon` — vector glyphs stay crisp at every DPI), for scannable codes (use `QrCode`),
or for charts (use `Chart`). It is a viewer, not an editor: no drawing, cropping, or annotation.

### Anatomy

1. **Checkerboard** — the backing well, drawn first: 12px cells alternating `Surface1` and `Surface3`, so transparent
   regions of the image read as transparent rather than as a solid fill. Suppressed by `ShowCheckerboard = false` for
   images known to be opaque (a logo on the chrome surface).
2. **Image** — premultiplied BGRA8 pixels, blitted via `IDrawingContext.DrawImageData`, scaled by the contain-fit
   factor (`min(boxW/imgW, boxH/imgH)`) times the current `Zoom`, centered in the content box plus any pan offset.
3. No border, header, or padding of its own — frame it in a `Border`/`Box` (layout.md media-clip recipe) when an
   outline is wanted.

Pixels arrive two ways: `SetImage(bgra, width, height)` for callers that decode their own formats (PNG, DDS/BC, Klei
KTEX, SR GI, …) into premultiplied BGRA first, or `LoadFile(path, maxDimension)`, which decodes the common raster
formats (PNG, JPEG, BMP, GIF, TIFF, ICO) via GDI+ and downscales to fit (never upscales). `ClearImage` drops the buffer.

### Variants & sizes

No enum variants; the display is configured by properties:
- **Fit (default)** — `Zoom` 1 fits the whole image in the box, letterboxed over the checkerboard.
- **Zoomed** — `Zoom` scales relative to fit, clamped to `[0.1, 16]`; `ZoomBy(factor)` multiplies it, `ResetView`
  returns to fit and clears pan. Above fit, left-drag pans; at or below fit the image recenters and pan is disabled.
- **Alpha inspection** — `AlphaOnly` renders the alpha channel as opaque grayscale, for checking transparency masks.
- **Checkerboard off** — `ShowCheckerboard = false` for opaque images or logos on chrome.
- Sizing: honors an explicit `Width`/`Height`; with one axis fixed it derives the other from the image aspect ratio;
  with neither, it fills the space its parent grants.

### States

`ImageView` is display content; the only pointer interaction is pan-drag while zoomed in.

| State    | Recipe                                                                                              |
|----------|-----------------------------------------------------------------------------------------------------|
| Rest     | Checkerboard + fitted image (or checkerboard alone when empty).                                       |
| Pan (drag, zoom > 1) | Left-drag translates the image; the pointer is captured so a release outside the control still ends the drag. No cursor/fill change on the control itself. |
| Empty (no image) | The checkerboard well alone (or nothing when the checkerboard is off) — a labelled empty-state invitation is the host's job (§9). |
| Disabled | Follows the host: the image dims to 45% with its disabled subtree (§6).                               |
| Hover / pressed / focus / selected / invalid / busy | Not applicable — not a control surface; a "decoding" placeholder is a host `Skeleton` sized to the view. |

### Motion

None of its own. Setting, clearing, zooming, or panning repaints immediately — no cross-fade, no zoom-tween (a viewer
tracks input 1:1). This honours §1.4: nothing here loops or animates ambiently.

### Content & copy

The image carries no text. Captions ("1920 × 1080 · PNG") sit below the view in a `ForegroundMuted` Small/12 `Label`,
never baked onto the pixels. The empty-state line ("Drop an image to preview") is the host's, per §9.

### Keyboard & accessibility

Not focusable in 1.0; pan is pointer-only, so any zoom/pan a keyboard user needs is driven from host buttons (`ZoomBy`,
`ResetView`). The image is content pixels the token system does not govern; meaning that lives only in an image must
also be available as text (§10). The checkerboard uses `Surface1`/`Surface3` — structure, not information — and is
exempt from the contrast floors.

### Do / Don't

- **Do** use `LoadFile` for the common formats and `SetImage` for pixels you decoded yourself; **don't** hand it a
  compressed byte stream — it draws raw BGRA only.
- **Do** keep the checkerboard on for anything that may carry alpha; **don't** disable it and let transparency read as a
  solid block.
- **Do** frame previews in a `Border` (media-clip recipe) when an outline is wanted; **don't** look for a border
  property on `ImageView` — it has none.
- **Do** downscale large sources via `maxDimension`; **don't** feed an 8000px image at full size into a 200px box.

### D2D notes

`DrawImageData` blits a premultiplied BGRA bitmap — cache the decoded buffer on the control (it does) and never decode
per frame. Contain-fit math floors to whole device pixels so the image edge stays crisp; `PixelPerfect` signals
nearest-neighbour intent for crisp upscaling. The checkerboard is a grid of solid `FillRectangle` cells — free-tier,
zero per-frame cost at rest. Release the (potentially multi-megabyte) pixel buffer on dispose.

---

## QrCode

### Purpose & when to use

`QrCode` renders a scannable QR matrix from `Text` — pairing links, device onboarding, 2FA secrets, payment handles.
Use it whenever a phone camera is the expected consumer. Do NOT use it as a decorative texture or as a data
visualization — for showing data, use `Chart`; for a short shareable string the user will copy by hand, a read-only
`TextBox` with a copy button is faster than scanning.

### Anatomy

1. **Scan patch** — an always-light rounded rectangle (`RadiusLg` 8, clamped) that contains everything scannable. It
   stays light in both themes: scanners want dark-on-light, so the patch is the one sanctioned surface that ignores the
   theme. On dark `SurfaceBase` the patch itself provides the contrast; no extra border is needed, but on light
   surfaces add a 1px `BorderSubtle` outline so the patch edge doesn't vanish.
2. **Quiet zone** — 4 modules of patch background on all four sides, inside the patch. This is a scannability floor:
   never below 4; offer up to 8 for print/export contexts.
3. **Module field** — the data modules, centered in the patch; module size = floor(available ÷ (matrix + 2 × quiet
   zone)), whole pixels only.
4. **Finder eyes** — the three corner patterns, styled by `EyeStyle`.
5. **Center content** (optional) — logo/icon/monogram over the middle, on a rounded backing patch.

The patch is the control's visual bounds; give it `SpacingMd` (12) breathing room from surrounding content.

### Variants & sizes

- **Sizes**: Sm 96px (inline confirmation, tooltips), Md 160px (default — cards, dialogs), Lg 240px (pairing screens
  meant to be scanned from arm's length). Sizes are the patch side including quiet zone.
- **Module shape**: `Square` (default, maximum scanner tolerance), `Rounded` (softer, brand-friendly), `Dots`
  (decorative; require error correction Q or better because dots shrink effective module area).
- **Eye style**: `Square` or `Rounded` — match the module shape family (Rounded eyes with Rounded/Dots modules).
- **Palette**: `Classic` (near-black modules on the light patch — default and safest), `Accent` (modules in
  `Primary.Base`; permitted only when the accent preset is dark enough to hold ~4:1 against the patch — light presets
  must fall back to Classic), `Inverted` (theme-flipped, for embedding in already-light printed material only; never
  use on-screen in dark theme).
- **Embedded logo**: `Center` content at `CenterRatio` ≤ 0.25 (default 0.2) with `CenterBacking` on — a patch-colored
  rounded backing (`RadiusSm` 4) padded `SpacingXs` (4) around the content. A center REQUIRES error correction H at
  ratio > 0.2, Q at ≤ 0.2. Center content is non-interactive (`IsHitTestVisible = false`).

### States

The control is non-interactive; hover/pressed/focus/selected do not apply.

| State   | Recipe                                                                                          |
|---------|--------------------------------------------------------------------------------------------------|
| Rest    | Patch + modules per palette.                                                                       |
| Disabled | Whole control at 45% opacity — but prefer hiding it: a QR that can't be scanned shouldn't invite a scan. |
| Empty (`Text` blank) | Keep the footprint: patch renders with a centered 32px `QrCode` icon in `ForegroundSubtle` (light-palette value, since the patch is light) and the caption "Nothing to encode yet" in Small/12. |
| Invalid (encode failure / over capacity) | Same placeholder layout, icon `TriangleAlert` in `Destructive` base, message "Content is too long to encode" in Small/12 `Destructive` below the patch. Never render a partial matrix. |
| Busy    | Not applicable — encoding is synchronous; if the *content* is being fetched, show a `Skeleton` sized like the patch. |

### Motion

On `Text` change the new matrix cross-fades in over 150ms (state duration); no per-module animation, no scan-line
effects — decorative motion over a scannable artifact hurts scanning and violates §1.4. Reduced motion: swap instantly.

### Content & copy

The QR itself has no text. Captions under a QR say what scanning does, sentence case, one line: "Scan to open on your
phone". Error and empty messages per the states table. Never print the encoded URL inside the patch; put it below in
`ForegroundMuted` Small/12 if the user needs a manual fallback.

### Keyboard & accessibility

Not focusable. The information encoded must always be reachable without a camera — pair the code with the plain text
or a copy action nearby (§10: never a single channel). Contrast is a hard scannability requirement, not just WCAG:
modules must hold ≥ 4:1 against the patch, which is why Accent palette gates on the preset and custom `Foreground`
colors must be checked before use.

### Do / Don't

- **Do** keep the 4-module quiet zone at every size; **don't** trade it away to enlarge modules.
- **Do** require ECC Q/H when using Dots modules or a center logo; **don't** stack Dots + logo + ECC L and hope.
- **Do** show the encoded link as selectable text nearby; **don't** make the QR the only path to the destination.
- **Do** use whole-pixel module sizes; **don't** scale a rendered matrix (fractional modules alias and break scans).
- **Don't** animate modules, add gradients across the field, or watermark the patch — the patch belongs to the scanner.

### D2D notes

Batch module fills into one path geometry per color rather than issuing one FillRect per module (a v10 code is ~3000
modules). Clamp the patch radius to min(w,h)/2 before D2D (§5). Rounded/Dots shapes: build once per matrix and cache;
rebuild only on text/style change. Center backing is drawn after the module field, then the center child on top — no
shadow on the backing (it is inside a flat patch, nothing floats).

---

## SignaturePad

### Purpose & when to use

`SignaturePad` captures a freehand signature with the mouse or pen and exports it as an image — consent forms,
approvals, delivery confirmation. Use it when a drawn mark is legally or emotionally meaningful. Do NOT use it for
typed names (use `TextBox`), for sketching or markup (it is deliberately single-color, no eraser — a future annotation
control owns that), or as a confirmation gate for destructive actions (use `AlertDialog` with a typed confirmation).

### Anatomy

1. **Pad** — an always-light writing surface (export parity: the exported PNG matches what the user saw, and dark ink
   stays visible in both themes), 1px `Border` outline, `RadiusMd` (6). Minimum size 280×`CellLg`×3 (280×120); default
   fills available width up to 480px.
2. **Baseline** — a 1px dashed hairline at 72% of pad height, inset `SpacingLg` (16) from both sides, in the light
   palette's `BorderSubtle`; a small "×" glyph (12px, light palette `ForegroundSubtle`) sits at the baseline's left
   end. The baseline is a writing guide and is excluded from export.
3. **Placeholder** — "Sign here" in Body/13, light palette `ForegroundSubtle`, centered above the baseline; visible
   only while the pad is empty and disappears on the first stroke.
4. **Ink** — near-black strokes (fixed dark ink independent of theme), default 2.5px width, round caps.
5. **Action row** — outside and below the pad, right-aligned, gap `SpacingSm` (8): ghost `CellSm` (24) buttons
   "Undo" (icon `Undo2`) and "Clear" (icon `Trash2`). Both live outside the pad so they can never be inked over.

### Variants & sizes

- **Default** — pad + baseline + action row, for forms.
- **Compact** — pad only at 280×96, actions provided by the host (e.g. a dialog's footer); baseline retained.
- **Read-only** — renders captured strokes with no cursor change, no placeholder, no actions; used to display a stored
  signature. Border drops to `BorderSubtle`.

No size axis beyond these: signatures need room, and shrinking the pad below the minimum produces unusable scrawl.

### States

| State         | Recipe                                                                                      |
|---------------|----------------------------------------------------------------------------------------------|
| Rest          | Pad fill light, 1px `Border`, crosshair cursor over the pad.                                   |
| Hover         | Border → `BorderHover`, 90ms in / 140ms out. Pad fill never changes (it is paper, not a button). |
| Pressed (drawing) | No fill/border change — the appearing ink IS the pressed feedback. Pointer is captured for the stroke's duration. |
| Focus-visible | 1px `BorderFocus` + 3px accent halo at 25% alpha outside bounds (§6), keyboard focus only.     |
| Selected      | Not applicable.                                                                                |
| Disabled      | Pad and ink at 45% opacity, border `BorderSubtle`, default cursor, input ignored. Action row disabled with it. |
| Invalid       | 1px `Destructive` border + 12px message with icon below the action row: "Add your signature to continue". Halo turns destructive while invalid (§6). Clears on first stroke. |
| Busy (exporting) | Footprint kept; action row swaps to a `Spinner` + "Saving…"; pad input ignored, focus preserved. |

"Undo" and "Clear" are disabled while the pad is empty.

### Motion

Ink renders with zero latency — no smoothing animation, no stroke replay. "Undo" removes the last stroke instantly.
"Clear" fades all strokes out over 150ms (state duration) so the wipe reads as caused, then fires `Changed`; reduced
motion clears instantly. No entrance animation for the pad itself.

### Content & copy

Placeholder: "Sign here" (sentence case, two words, never a legal sentence — legal text belongs in the form label
above the pad, e.g. "Signature" with Emphasis/14). Buttons: "Undo", "Clear" — one word each, no ellipsis (neither
opens a dialog). Validation message per the states table. Read-only variant may show a caption below in
`ForegroundMuted` Small/12: "Signed 12 May 2026".

### Keyboard & accessibility

Tab focuses the pad (focus-visible ring per §6), then the action row buttons in visual order. While the pad is
focused: Ctrl+Z = undo last stroke, Delete or Backspace = clear all. A signature cannot be drawn by keyboard, so any
flow requiring one must offer an alternative completion path (typed-name affirmation) at the form level — note this in
app guidance, the control cannot solve it alone. Ink contrast on the light pad is ≥ 12:1 by construction; custom
`StrokeColor` values must keep ≥ 4.5:1 against `PadColor`.

### Do / Don't

- **Do** keep the pad light in both themes; **don't** theme it dark for aesthetic parity — exports would flip.
- **Do** put Undo/Clear outside the pad; **don't** float buttons over the writing surface.
- **Do** clamp recorded points to the pad and clip ink to the rounded bounds; **don't** let captured strokes paint or export outside it.
- **Do** disable Clear/Undo when empty; **don't** pop a confirmation dialog for Clear — Undo-per-stroke plus the low cost of re-signing doesn't warrant one.
- **Don't** add pens, colors, or erasers — that's an annotation tool, not a signature pad.

### D2D notes

Clip `OnPaintContent` to the rounded pad rect explicitly — the renderer does not auto-clip a host's own drawing, only
children. Strokes are polylines; draw with round caps so segment joints don't notch. A single-point tap renders a
filled dot of stroke width. Capture the pointer on stroke start so leaving the pad doesn't chord the stroke. Export
rasterizes strokes only (no baseline, no placeholder) onto `PadColor`. All free-tier drawing; no per-frame cost when
idle.

---

## CountdownTimer

### Purpose & when to use

`CountdownTimer` displays live remaining (or elapsed) time — session expiry, OTP validity, rest intervals, recording
duration. Use it when the user must *watch* time pass. Do NOT use it for task progress (use `ProgressBar` /
`CircularProgressBar` — those measure work done, not wall clock), for timestamps ("updated 5 min ago" is a `Label`),
or as a general clock.

### Anatomy

**Digits variant (default):**
1. **Digit block** — `MM:SS`, switching to `HH:MM:SS` at ≥ 1 hour, in Cascadia Mono (fallback Consolas) so digits are
   tabular and the block never jitters as digits change. Weight 600.
2. Optional **caption** below, Small/12 `ForegroundMuted`, gap `SpacingXs` (4): "Time remaining".

**Ring variant:**
1. **Track** — a full circle, 3px stroke, in `Surface3`.
2. **Arc** — the remaining fraction, 3px stroke, round caps, starting at 12 o'clock and depleting clockwise, in
   `Primary.Base`.
3. **Digit block** — centered inside the ring, same rules as above, sized one type step below the equivalent digits
   variant so it fits with `SpacingSm` (8) clearance from the track.

### Variants & sizes

| Variant | Size | Digits type step | Ring diameter | Use case |
|---------|------|------------------|---------------|----------|
| Digits Sm | — | Title 16/600      | —    | Inline in toolbars, status bars |
| Digits Md (default) | — | Display 28/700 | — | Cards, dialogs |
| Ring Sm  | —   | Small 12/600     | 48px | Dense dashboards, OTP fields |
| Ring Md  | —   | Title 16/600     | 96px | Focus screens, rest timers |

Count-up mode (recording, elapsed session) uses the digits variant only — a depleting ring is meaningless without a
known total.

### States

The timer is a display control (start/pause live on host buttons), so pointer states do not apply.

| State    | Recipe                                                                                           |
|----------|-----------------------------------------------------------------------------------------------------|
| Rest (running) | Digits `Foreground`; ring arc `Primary.Base`, track `Surface3`.                                 |
| Paused   | Digits and arc drop to `ForegroundMuted` / `Primary` at 45% alpha; caption appends "— paused".        |
| Warning (≤ 20% remaining or ≤ 10s, whichever is later) | Arc and digits switch to `Warning` base over 150ms. Color change only — no blinking. |
| Elapsed (0:00) | Digits and arc (empty) switch to `Destructive` base; caption becomes "Time's up". Host decides what happens next via `Elapsed`. |
| Disabled | 45% opacity, timer frozen.                                                                            |
| Busy / invalid / selected | Not applicable.                                                                      |

Color is never the only signal: warning/elapsed changes pair with the caption text change (§10). On the
**Ring Sm** size the Warning and Elapsed states keep the 12px digits at `Foreground` and let only the arc take the
semantic hue — 12px digits cannot clear the 3:1 large-text floor a recolor needs (see Keyboard & accessibility).

### Motion

The seconds digits update discretely each second — never animate digit glyphs (no flips, no slides; this is a tool,
not a departure board). The ring arc, by contrast, depletes continuously per frame for smoothness — this is the
sanctioned progress-indicator loop (§7) and keeps running under reduced motion. Threshold color changes fade over
150ms. On `Reset`, the arc refills over 240ms (expressive) so the reset reads as an action's result.

### Content & copy

Time formats: `MM:SS` under an hour, `HH:MM:SS` from one hour — no unit suffixes, no days (a countdown longer than
99 hours belongs in a date label, not a live timer). Captions are sentence case, ≤ 24 characters: "Time remaining",
"Code expires in", "Time's up". Never ALL-CAPS digits captions.

### Keyboard & accessibility

Not focusable; controlling buttons (start/pause/reset) are ordinary `Button`s supplied by the host and carry the
keyboard story. Digits at `Foreground` meet ≥ 4.5:1; `Warning`/`Destructive` digit colors meet ≥ 3:1 as large text at
Title size and above — Ring Sm's 12px digits must therefore stay `Foreground` and let only the arc carry the semantic
hue. Pair every color threshold with a text change (caption) per §10.

### Do / Don't

- **Do** use the mono family for digits; **don't** render digits in Segoe (proportional digits make the block wobble every second).
- **Do** deplete the ring clockwise from 12 o'clock; **don't** invert direction per app — muscle memory is system-wide.
- **Do** freeze and unregister from the frame scheduler while paused; **don't** keep ticking invisibly.
- **Do** pair color thresholds with caption text; **don't** blink or pulse digits as a warning.
- **Don't** use the ring for unknown totals — count-up gets digits only.

### D2D notes

Measure and draw digits with the same API and the same weight parameterization — mixing the bold style flag with
weight-threshold measurement clips the tail (§11). Reserve the block width by measuring `00:00:00` so layout never
shifts. The ring arc is an arc path stroked with round caps; per-frame invalidation is confined to the control's rect.
Register with `FrameScheduler` as continuous only while `IsRunning`; unregister on pause, elapsed, and dispose (§11:
continuous effects must stop when idle).

---

## Animate

### Purpose & when to use

`Animate` wraps one child and applies a looping motion preset — the general-purpose wrapper for looping motion —
Spinner and the progress indicators own their own continuous motion — kept narrow on purpose. Use it exclusively to signal *ongoing background activity or a live event source*. For enter/leave
choreography use `Transition`; for measurable progress use `ProgressBar`; for a plain loading glyph, `Spinner` already
composes spin + icon and should be preferred over hand-rolling `Animate` + `Icon`.

### Anatomy

1. **Wrapper** — invisible: no fill, no border, no padding; sized by its child; never clips (`ClipChildren` false —
   Ping and Bounce intentionally escape the child's bounds).
2. **Child** — a single control, typically a 16px `Icon` or a small `Panel` dot. Transform pivot is the child's own
   center.

### Variants & sizes

Each preset has exactly one sanctioned meaning; using them interchangeably is a spec violation:

| Preset | Motion | Cycle | Meaning / use case |
|--------|--------|-------|--------------------|
| Spin   | 360° rotation, linear | 1000ms | Indeterminate activity — the progress-indicator exception to the looping ban. Only on rotationally suggestive glyphs (`LoaderCircle`, `RefreshCw`). |
| Pulse  | Opacity 100% → 55% → 100%, ease-in-out | 2000ms | "Content is on its way" placeholders. Prefer the `Skeleton` control, which owns this preset; direct Pulse use is for custom placeholder shapes only. |
| Ping   | A scaling, fading echo ring expanding from the child (child itself static) | 1000ms | A *live* attention point — an unread indicator fed by an active stream. Runs only while the triggering condition holds; a static unread state uses a plain `Badge` dot instead. |
| Bounce | Vertical sine, −6px peak | 1000ms | Onboarding-only pointer cue ("look down here"). At most one on screen, and it must stop on first user interaction. Avoid in production chrome. |

No size axis — the wrapper takes the child's size. Duration is fixed per preset; do not slow presets down for drama.

### States

`Animate` is a modifier, not an interactive control; the child keeps its own state matrix. The wrapper's contract is
its `IsActive` lifecycle:

| State | Recipe |
|-------|--------|
| Active | Preset runs; wrapper registered as continuous with the `FrameScheduler`. |
| Inactive | Transform resets to identity over one 90ms fade (no mid-air freeze), wrapper unregisters. |
| Disabled child | Child renders per §6 disabled (45%); the wrapper must be set inactive too — a spinning disabled control is a contradiction. |
| Hover / pressed / focus / selected / invalid / busy | Not applicable to the wrapper; pass through to the child. |

### Motion

The presets ARE the motion; timings above. Easing: Spin linear (constant angular velocity reads calm), Pulse and
Bounce ease-in-out, Ping ease-out (echo decelerates as it fades). Reduced motion: Spin continues (progress exception);
Pulse degrades to a static 70%-opacity placeholder; Ping degrades to the static dot; Bounce stops entirely.

### Content & copy

None of its own. A Spin used as page-level loading must be accompanied by text ("Loading projects…") within
`SpacingSm` — motion alone is not an accessible status channel (§10).

### Keyboard & accessibility

The wrapper is never focusable and adds nothing to tab order; interactive children remain reachable and receive input
normally (interactive wrapped controls require retained render mode). Animated content must not be the only carrier of
meaning: pair Spin with text, Ping with an accessible count or label on the host row.

### Do / Don't

- **Do** stop the animation when the awaited work finishes; **don't** leave a Spin running after content arrives.
- **Do** use `Spinner` for the standard loading glyph; **don't** rebuild it from `Animate` + `Icon` per screen.
- **Do** reserve Ping for live event sources; **don't** ping a static unread count — use a `Badge`.
- **Do** keep at most one Bounce on screen during onboarding; **don't** ship Bounce in everyday chrome.
- **Don't** wrap large containers — presets are for glyph-scale content; animating a card burns frame budget and reads as noise.

### D2D notes

Transforms post-multiply in world space: map the child-center pivot through `TransformPoint` before the
translate–rotate/scale–translate sandwich, or ancestor translation flings the child off-screen (§11). Pivot on the
*child's* center, not the wrapper's — a stretched wrapper's midpoint is nowhere near a small child. Ping's echo is
drawn as a stroked circle whose opacity animates (never blur radius). Continuous registration only while `IsActive`;
unregister on deactivate and dispose. Non-tree/overlay usage must set `OwnerWindow` or ticks silently stop.

---

## Transition

### Purpose & when to use

`Transition` wraps one child and plays a finite enter/leave animation when `Show` toggles — the causality tool (§1.4)
for content that appears or disappears in place: validation messages, expanding detail sections, swapped panel
content, dismissible hints. Overlay controls (`Popover`, `ModalDialog`, `Drawer`, `Toast`) own their §7 entrance patterns
already — never wrap them in `Transition`. For looping motion use `Animate`; for expand/collapse rows with layout
reflow use `Collapsible` (Unfold pattern), since `Transition` does not animate layout height.

### Anatomy

1. **Wrapper** — invisible, unstyled, sized by its child; contributes no fill, border, or padding.
2. **Child** — one control or container. Hidden from layout and hit-testing once a leave completes; made visible at
   enter start.

### Variants & sizes

Type presets, each mapped to a §7 pattern and one job:

| Type | Pattern | Recipe | Use for |
|------|---------|--------|---------|
| Fade | Pop (opacity half) | Opacity 0 → 1 | Default. In-place content swaps, hint text, anything without a spatial cause. |
| Scale | Pop | Opacity 0 → 1 + scale 0.96 → 1 about the child center | Content whose trigger is *at* the content (inline editors, revealed cards); reads as "materialize". |
| Fly | Slide-lite | Opacity 0 → 1 + translate from `Distance` (default `SpacingLg` 16, range 8–24) along `Direction` | List item insertions, form sections revealed below their trigger. Direction points *toward* rest (Up = enters moving up). |
| Slide | Slide (clip reveal) | Translate the full child extent behind a clip, no fade | Edge-attached content: inline side panels, expanding toolbars. The only preset that clips. |

Direction for Fly/Slide must match the spatial cause: content revealed by a control above it flies Up into place;
a panel attached to the right edge slides Left in.

### States

A modifier control — the child owns the §6 matrix. The wrapper's states are its animation phases:

| State | Recipe |
|-------|--------|
| Shown | Identity transform, full opacity, child interactive. |
| Entering | Preset plays 180ms ease-out (240ms expressive is permitted for card-sized content and above). Child is visible and hit-testable immediately — input must not wait for the animation. |
| Leaving | Preset reverses at 60% of enter duration (110ms / 145ms), ease-in. Child stops accepting input at leave *start*. |
| Hidden | Child `Visible = false`, removed from hit-testing; wrapper keeps zero cost. |
| Initial `Show = false` | Child starts hidden with no flash and no spurious leave animation. |

### Motion

Durations per §7: 180ms enter / ~110ms leave for control-scale content; 240ms / ~145ms for card-scale. Easing
ease-out in, ease-in out. Chained reveals (a list of items entering) stagger by 30ms up to a 150ms cap, never longer.
Reduced motion: `Show` snaps both ways; the visibility contract (hidden child leaves layout/hit-testing) is unchanged.

### Content & copy

None of its own. When transitioning a validation or status message in, the message text follows the host control's
voice rules (§9); the transition never delays the message's availability to the user.

### Keyboard & accessibility

The wrapper is not focusable. If the child (or a descendant) holds focus when `Show` turns false, focus must move to
the toggle's trigger or the nearest neighbor before the leave starts — focus is never lost (§10). A child made shown
does not steal focus; the user tabs into it normally. Because entering content is interactive immediately, keyboard
users are never gated on animation completion.

### Do / Don't

- **Do** default to Fade; **don't** reach for Fly/Slide unless there is a spatial cause to express.
- **Do** point Fly's direction at the trigger relationship; **don't** pick directions for variety.
- **Do** use `Collapsible` when surrounding layout must reflow; **don't** fake height animation with Slide.
- **Do** move focus out before hiding a focused child; **don't** let a leave animation strand focus on a hidden control.
- **Don't** wrap `Popover`/`ModalDialog`/`Toast` — overlays own their §7 entrances.

### D2D notes

Effects apply through `IVisualEffect` on the renderer: opacity plus transform, with a bounds clip only for Slide and
only while animating (a permanent clip would truncate child shadows). Scale pivots on the child center mapped to world
space via `TransformPoint` (post-multiplied transforms, §11). Slide travel must cover the full child extent so the
clip fully hides it at progress 0. Skip all effect work at progress 1 (identity fast path). When toggled before
attachment to a live render tree, snap to the target state — never animate without a running `FrameScheduler`.
