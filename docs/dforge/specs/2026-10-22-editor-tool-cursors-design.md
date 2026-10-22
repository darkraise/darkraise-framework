# Image Editor: Photoshop-style tool cursors

**Execution strategy:** sequential — one chain: the framework cursor builder, then the editor's cursor
descriptions and cache, then the controllers and the canvas that consume them.

**Branch / worktree:** `feat/editor-tool-cursors` in `../darkraise-framework-cursors`.

## Decisions

- **Scope.** Q: "How far should the Photoshop-style cursors go?" — owner: "Glyphs + modifier badges
  (Recommended)": each tool gets its own icon cursor with its hotspot on the working point, and a held
  modifier swaps the cursor (zoom +/−, selection add/subtract/intersect). No Caps Lock precise mode.
- **Painting tools.** Q: "What should painting tools (brush, pencil, eraser, clone, heal) show?" —
  owner: "Outline + small centre cross (Recommended)": the existing tip outline stays, the Windows
  crosshair is replaced by a small precise cross at the tip centre, and when the tip is too small to see
  the tool glyph is shown instead.
- **Approach.** Q: "How should the cursor glyphs be made?" — owner: "Vector glyphs, rasterized
  (Recommended)": vector paths drawn through Direct2D into pixels with a black stroke and white halo, at
  the size Windows uses for cursors at the current DPI, and cached. Rejected: hand-drawn `.cur` art (art
  per size and per badge), stock Windows cursors only (no eyedropper, bucket, wand or zoom glyphs).
- **Spec review answers (2026-10-22).** Alt timing — owner: "Must swap instantly" (no wait for a
  pointer move). Glyph size — "20 px, tune after look (Recommended)": one named constant. Status hint —
  "Fix the hint too (Recommended)". Clone/Healing outline — "Yes, add the outline (Recommended)".
  Glyph exceptions — "Accept the exceptions (Recommended)". Pan cursor — "Use the hand glyphs
  (Recommended)". Pointer-size slider — "DPI only for now (Recommended)". Finish — "Merge into master".

Finish: merge
- **Glyph source** (ruled while writing, from the approach): each cursor uses the glyph the tool rail
  already paints for that tool — the Lucide `IconKind` from `ToolRailView`, or the editor's own
  `EditorGlyphs` painter where the rail uses one (Clone, Spot Heal, Healing Brush,
  `ToolRailView.GlyphFor`). The only new glyph is the precise centre cross. Exceptions, where the
  working point must be visible: Move uses `MousePointer2` rather than the rail's four-arrow `Move`, and
  Marquee, Gradient and Shapes use the precise cross, as Photoshop does.

## Current state (read 2026-10-22)

- `IToolController` (public) has `CustomCursor? Cursor` and `CursorType SystemCursor`; every controller
  returns `Cursor => null`, so the canvas shows stock Cross, Arrow, Hand or IBeam.
- `CanvasControl.RefreshCursor` resolves: temporary pan → stock `Hand` (`IDC_HAND`, the link's pointing
  finger, not a grab hand); compare divider → `SizeWE`; else the driving tool's `Cursor`/`SystemCursor`.
  It already runs on every reduced pointer event (`Apply`), on tool switches and on focus loss.
- Brush, Pencil, Eraser (`BrushToolController`) and Spot Heal paint a tip outline in `PaintOverlay`
  through `OutlineFor`, clamped to `BrushToolController.MinOutlineRadiusPx` (3 DIP); Spot Heal's radius
  is its heal radius. Clone and Healing Brush (`CloneToolController`) paint only the source marker.
- The status hint for selection tools (`ToolHints.Selection`) is always given `Replace` as its base
  mode, so it ignores the strip's mode.
- Selection tools latch their combine mode at pointer-down (`SelectionModeState.Latch`); Move latches
  Alt-duplicate at press. Mid-drag, Shift and Alt mean constrain and from-centre, not add and subtract.
- `IconPainter` and `IconData` are internal to `Darkraise.Win32UI`, whose internals reach only
  `Darkraise.Win32UI.Tests`. `EditorGlyphs` painters are public `CustomIconPainter` delegates with a
  stroke that scales with size. `ControlRasterizer.Render(w, h, draw, scale)` (internal) paints into BGRA
  through a software Direct2D target and returns null on any exception. `CustomCursor.FromBgra` builds an
  owned HCURSOR; `HIconFactory` un-premultiplies.
- Windows applies a cursor only on `WM_SETCURSOR`. `Window.RefreshCursor()` (internal) re-applies it now,
  only for the control holding the mouse capture.
- `CanvasControl.HeldModifiers` is forced to none while keyboard focus is elsewhere (`_keyboardElsewhere`)
  and is re-polled per event; Alt can arrive as a system key routed to menu mode.

## Design

### 1. Framework: glyph cursors (`Darkraise.Win32UI`, public, additive)

```csharp
public readonly record struct CursorGlyph   // one glyph: a Lucide icon or a CustomIconPainter
{
    public static CursorGlyph Icon(IconKind kind);
    public static CursorGlyph Painted(CustomIconPainter painter);
}

public static CustomCursor CustomCursor.FromGlyph(CursorGlyph glyph, PointF hotspot, CursorGlyph? badge, int pixelSize);
public static byte[] CustomCursor.RenderGlyphPixels(CursorGlyph glyph, CursorGlyph? badge, int pixelSize);
public static int CustomCursor.SystemSize(double dpiScale);
public void Control.ApplyCursorNow();
protected internal virtual void Control.OnModifierKeysChanged();
```

The editor cannot reach `Control.OwnerWindow` or any `Window` instance member it would need (both
internal), so everything the editor calls is on `Control` or static on `CustomCursor`.

- **`Control.OnModifierKeysChanged()`** — called by the window when `WM_KEYDOWN`, `WM_KEYUP`,
  `WM_SYSKEYDOWN` or `WM_SYSKEYUP` carries Shift, Ctrl or Alt (generic or left/right codes), on the
  router's hovered control and then each of its ancestors, before any routing and whatever control has
  focus. It never consumes the message, so Alt's menu-bar handling is unchanged. Key repeats are not
  delivered. Alt reaches the window as `WM_SYSKEYDOWN` while the app is active (`Window.cs` WM_SYSKEYDOWN
  case), so this needs no keyboard hook. A focused `TextBox` receives its keys on its own native EDIT
  window (`TextBox.EditSubclassProc`), so both entry points call one internal
  `Window.NoteModifierKey(uint msg, int vk, IntPtr lParam)`, which decides and delivers.
- **`FromGlyph`** owns the layout and the look, so the editor never needs the internal icon painter:
  - Bitmap `pixelSize` square. The glyph is drawn in a `0.625 × pixelSize` slot (20 px at 32) inset 1 px
    from the top-left; the badge in a `0.375 × pixelSize` slot (12 px) in the bottom-right corner. The
    two fractions are named constants.
  - Halo: the glyph (and badge) is drawn in white at the eight 1 px offsets around its slot, then in black
    on top. This works for any painter, Lucide or `CustomIconPainter`, without a stroke-width parameter.
  - `hotspot` is in the 24-unit icon grid; pixel hotspot = inset + `hotspot × slot / 24`, rounded and
    clamped into the bitmap.
  - Failure throws `InvalidOperationException` naming the stage: rasterization (the internal rasterizer
    returned null) or `CreateIconIndirect`.
  - `RenderGlyphPixels` returns the same premultiplied BGRA, for previews and the contact sheet.
- **`Control.ApplyCursorNow()`** applies this control's cursor immediately through a widened internal
  `Window.RefreshCursor(Control)`. With the capture held by the control it behaves as today. With no
  capture it applies only if the control is the router's hovered control and the pointer lies inside the
  window's client rectangle. The router clears its hovered control on `WM_MOUSELEAVE`, so a pointer over
  another window or off the window never qualifies. Otherwise a no-op. NodeGraph keeps its capture-only
  call.
- **`CustomCursor.SystemSize(dpiScale)`** — `GetSystemMetricsForDpi(SM_CXCURSOR, round(96 × dpiScale))`
  through the pure internal `SystemSizeFor(metric, dpiScale)`, which returns `round(32 × dpiScale)` when
  the metric is 0. `SM_CXCURSOR` (13) is added to `NativeConstants`. The Windows pointer-size
  accessibility slider is out of scope (owner: DPI only for now).

These are not controls, variants, sizes or states, so no demo entry is owed.

### 2. Editor: cursor descriptions (`Darkraise.Imaging.Editor.Tools`)

```csharp
public readonly record struct ToolCursor(CursorGlyph Glyph, PointF Hotspot, CursorGlyph? Badge = null);
```

`EditorGlyphs` gains `PreciseCross`: four arms `(12,6)–(12,10.5)`, `(12,13.5)–(12,18)`,
`(6,12)–(10.5,12)`, `(13.5,12)–(18,12)` — a 10 px cross with a 2.5 px centre gap at 32 px; hotspot (12,12).

`IToolController` gains one default member:

```csharp
/// The cursor for the current state, or null to fall back to Cursor/SystemCursor. While a gesture is in
/// progress, a modifier-dependent cursor is the one the gesture latched at press, not the live keys.
ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => null;
```

Additive with a default body, so an implementer outside this assembly keeps compiling. `Cursor` and
`SystemCursor` stay as the fallback.

### 3. Editor: cursor cache (`ToolCursorCache`)

- `(ToolCursor, pixelSize)` → `CustomCursor`, process-wide; the set is bounded (about 20 glyphs × 4 badge
  states × the DPIs in use). Same key → same instance.
- A key whose `FromGlyph` throws is remembered as failed, written once to `Debug`/`Trace` with the
  exception message, exposed to tests, and resolves to null, so the stock fallback shows.
- On tool activation the canvas pre-builds that tool's no-modifier cursor at the current size, so the
  first move does not rasterize.

### 4. Tool → cursor table

Selection badges: `Plus` add, `Minus` subtract, `X` intersect, `none` replace — at rest from
`SelectionModeState.Resolve(Mode, modifiers)`; during a gesture from `SelectionModeState.Latched`. The
selection controllers' `HintFor` already passes the strip's `Mode` to `ToolHints.Selection`
(`MarqueeToolController`, `LassoToolController`, `WandToolController`); `ToolHints.For`'s `Replace` is
reached only by callers outside the selection tools. A test pins that hint and badge agree.

Gesture state the table needs: `HandToolController` exposes `IsDragging` (its drag anchor is set);
`MoveToolController` stores the gesture's `DuplicateFirst`, read at press.

| Tool | Glyph | Hotspot (24-unit) | Badge / variant |
|---|---|---|---|
| Move | `MousePointer2` | (4, 4.7) | Alt: `Copy` badge (at rest from Alt; mid-drag the latched duplicate flag) |
| Marquee rect / rounded / ellipse | `PreciseCross` | (12, 12) | selection badge |
| Lasso | `Lasso` | (7, 22) | selection badge |
| Polygon Lasso | `Spline` | (5, 19) | selection badge |
| Magic Wand | `Wand` | (15, 9) | selection badge |
| Crop | `Crop` | (6, 6) | — |
| Brush, Pencil, Eraser | `PreciseCross`; rail glyph when clamped | (12, 12) / glyph tip | — |
| Clone, Healing Brush | `PreciseCross`; `EditorGlyphs.CloneStamp` / `Healing` when clamped | (12, 12) / glyph point | Alt: `Crosshair` glyph at (12, 12) (set source) |
| Spot Heal | `PreciseCross`; `EditorGlyphs.Healing` when clamped | (12, 12) / (12, 12) | — |
| Gradient, Shapes | `PreciseCross` | (12, 12) | — |
| Paint Bucket | `PaintBucket` | (20, 22) | — |
| Eyedropper | `Pipette` | (2, 22) | — |
| Hand | `Hand`; `HandGrab` while dragging | (12, 12) | — |
| Zoom | `ZoomIn`; Alt → `ZoomOut` | (11, 11) | — |
| Type | unchanged (stock I-beam) | — | — |

Glyph-tip hotspots when clamped: Brush (3, 21), Pencil (2, 22), Eraser (5, 19), `CloneStamp` (12, 21),
`Healing` (12, 12). The plan checks every hotspot against the glyph's path data.

**Clamped**: `IsTipClamped(view, dpiScale)` is `radiusDip < MinOutlineRadiusPx`, with
`radiusDip = options.Size / 2 × view.Scale / dpiScale` (Spot Heal: `HealRadius() × view.Scale / dpiScale`),
independent of the hover point. Both `CursorFor` and `PaintOverlay` read it: when clamped, the glyph
shows and the outline is **not** drawn; otherwise the outline and the centre cross show together.

`CloneToolController` gains the tip outline the other painting tools have — `HoverPoint`, `OutlineFor`
with the brush-size radius clamped to `MinOutlineRadiusPx`, hover cleared in `PointerLeave` — so Clone
and Healing Brush show the same outline + cross.

Temporary pan (Space held, or a middle/Space drag) goes through the same cache: `Hand` at rest,
`HandGrab` while panning, replacing stock `IDC_HAND`. Out of scope, unchanged: Free Transform and
Develop crop (stock Cross), the compare divider (`SizeWE`), the placeholder tool (Arrow).

### 5. Canvas wiring (`CanvasControl`)

- `RefreshCursor` precedence: pan (cache glyph) → divider (`SizeWE`) →
  `Driver.CursorFor(mods, CurrentView, DpiScale)` resolved through the cache at
  `CustomCursor.SystemSize(DpiScale)` → `Driver.Cursor` → `Driver.SystemCursor` → Arrow.
- `mods` for the cursor is the live modifier probe whenever the pointer is over the canvas, whatever
  holds keyboard focus — not `HeldModifiers`, which reads none while focus is elsewhere. The cursor then
  shows what a click will do, because a press reads `Modifiers.Current` too. (The status hint keeps its
  current focus rule.)
- `RefreshCursor` additionally runs when: the canvas's `OnModifierKeysChanged` override is called (the
  window delivers it only while the canvas or a descendant is hovered); `HeldModifiers` changes; the active tool's `Options` raises
  `PropertyChanged` (brush size via `[`/`]` or the slider, heal radius); `SelectionModeState` raises
  `PropertyChanged` (strip mode); a gesture starts or ends. There is no separate DPI hook: DPI is read per
  call.
- The properties are written only when the resolved handle changes. When it changes, the canvas calls
  `ApplyCursorNow()` — through an internal `ApplyCursorNowForTest` hook that tests replace — so a
  modifier press with the pointer still swaps the cursor at once.

## Error handling

`FromGlyph` failure → named exception → cache logs once, marks the key failed, stock fallback.
`ApplyCursorNow` with the pointer outside the client area, or the control not hovered → no-op. `CursorFor` null → today's
behaviour exactly.

## Testing

- **Win32UI tests** (`Darkraise.Win32UI.Tests`, which see internals): `FromGlyph` output size and
  hotspot via `GetIconInfo`; the halo pixels are white with alpha and the glyph pixels black, read back
  from the colour bitmap; drawn with `DrawIconEx` over grey it matches the rasterized pixels; failure
  names its stage. `ApplyCursorNow` through `SetCursorForTest` with the pointer-in-client probe injected:
  applies under capture, applies for the hovered control with the pointer in the client area, no-op
  with the pointer outside it or for a non-hovered control. `Window.NoteModifierKey` called directly:
  delivers `OnModifierKeysChanged` to the hovered control and its ancestors for Shift/Ctrl/Alt down and
  up on key and system-key messages, not for repeats or other keys; the TextBox EDIT path delivers it
  too. No real HWND, per the test rules.
- **Editor tests**: a table test per tool over no modifiers, Shift, Alt and Shift+Alt, at rest and
  mid-gesture, and for painting tools a clamped and an unclamped tip, asserting the `ToolCursor`.
  Selection badges against `SelectionModeState.Resolve` with a non-Replace strip mode too. Canvas:
  precedence; a modifier change, an options change and a strip-mode change re-resolve; no write and no
  `ApplyCursorNowForTest` call when the handle is unchanged; unfocused canvas reads the live probe. Cache:
  identity, size keying, failed-key behaviour (with a throwing builder seam).
- **Visual**: a contact-sheet PNG of every cursor at 100, 150 and 200% on white, black and mid-grey
  backgrounds, built from `RenderGlyphPixels`, opened and looked at; then an owner feel pass in the
  Win32UI Demo's image editor page.

## Acceptance

A1. [test, high] Every tool in the table returns the glyph, hotspot and badge listed for it, for no modifiers, Shift, Alt and Shift+Alt with no gesture in progress.
A2. [test, high] At rest, a selection tool's badge equals the combine mode `SelectionModeState.Resolve` gives for the strip mode and the held keys, so badge and status hint agree.
A3. [test, neg, high] Mid-gesture the badge does not follow the live keys: Shift pressed during a Replace marquee drag shows no badge, and Alt released during a Move duplicate drag keeps the `Copy` badge.
A4. [test, high] A painting tool shows the outline plus `PreciseCross` while its own outline radius is unclamped, and only its rail glyph, with no outline, while clamped; Spot Heal decides on its heal radius.
A5. [test, high] `FromGlyph(pixelSize)` yields a `pixelSize`-square cursor at 32 and at 48 (read back with `GetIconInfo`), and the pure `CustomCursor.SystemSizeFor(metric, dpiScale)` returns the metric, or `round(32 × dpiScale)` when the metric is 0.
A6. [test, high] With the pointer still over the canvas and the marquee tool active, a Shift press (`OnModifierKeysChanged`) makes the canvas resolve the add-badge cursor and call `ApplyCursorNow`, whether or not the canvas has keyboard focus.
A7. [test, confirmed] With the pointer still over the canvas and the Zoom tool active, an Alt press arriving as `WM_SYSKEYDOWN` delivers `OnModifierKeysChanged` and swaps to the zoom-out cursor with no pointer move; the Alt release swaps back, and the window's existing Alt menu-bar behaviour is unchanged.
A8. [test, high] Changing brush size with `[`/`]` or the selection strip mode re-resolves the cursor without a pointer move.
A9. [test, neg, high] `ApplyCursorNow` never sets the cursor when the pointer is outside the window's client area or the control is not the router's hovered control (which the router clears when the pointer leaves the window); a tool returning null from `CursorFor` shows exactly today's cursor.
A10. [test, neg, high] Repeated pointer moves with an unchanged description build no new cursor, write no property and do not call `ApplyCursorNow`; the cache returns the same instance for the same key.
A11. [demo, confirmed] Each glyph reads clearly on white, black and mid-grey at 100% and 150%, and the hotspot lands on the tool's working point; the 20 px slot is one named constant, retuned after the owner sees the contact sheet.
A12. [test, high] Space-held and middle-button panning show `Hand` / `HandGrab` from the cache instead of the stock pointing finger.

## Riskiest assumption

That a 32-bit cursor built through `ControlRasterizer` → `HIconFactory.CreateHCursor` keeps its
anti-aliased alpha (the white halo) when Windows draws it, at the size `SM_CXCURSOR` reports, without the
system rescaling it. Evidence so far: `HIconFactory.BuildIconBitmaps` un-premultiplies and writes an
all-zero AND mask, and `MenuPopup.RenderOffscreen` already produces correct BGRA through
`ControlRasterizer`. Not yet observed for a cursor: unverified — the plan's first task verifies it (build
one glyph cursor, draw it with `DrawIconEx` into a 32-bit DIB over a grey fill, and compare the result
with the rasterized pixels composited over the same grey).

## Critic findings

Critic round (judge-opus), 2026-10-22: 0 Blocker, 4 High (4 fixed), 6 Medium (4 fixed, 2 answered), 4 Nit.

- High 1 — editor cannot reach the internal icon painter: fixed by `CustomCursor.FromGlyph` (§1).
- High 2 — badge followed live keys mid-drag: fixed; `CursorFor` returns the latched state (§2, §4, A3).
- High 3 — Clone and the healing tools use `EditorGlyphs`, and Spot Heal clamps on its heal radius:
  fixed by `CursorGlyph.Painted`, the offset-stamp halo, and per-tool `IsTipClamped` (§1, §4).
- High 4 — A5/A7 not writable from editor tests: fixed by splitting the tests and the
  `ApplyCursorNowForTest` hook (Testing, §5).
- Medium 5 — badges wrong while the canvas is unfocused: fixed; the cursor reads the live probe (§5).
- Medium 6 — options and strip-mode changes did not refresh; DPI trigger had no hook: fixed (§5, A8).
- Medium 7 — clamped outline vs glyph unspecified: fixed; the outline is hidden while clamped (§4, A4).
- Medium 8 — strokes too thin at cursor size: answered. The glyph slot is 20 px, so Lucide's 1.5-unit
  stroke is 1.25 px and the badge's 0.75 px; the offset-stamp halo gives every stroke a 1 px white rim
  on both sides, which keeps it legible on any image. A recorded decision (darkmem) rejected a minimum
  stroke for small UI icons because 0.75 px glyphs captured crisp; A11's contact sheet checks it here.
  `EditorGlyphs` stroke at `1.5 × size / 16` (1.875 px in the slot), heavier than the Lucide cursors
  beside them; the contact sheet judges that too.
- Medium 9 — silent rasterization failures: fixed; named exceptions, logged once, failed keys exposed.
- Medium 10 — the Windows pointer-size accessibility slider: answered; out of scope here, the cursors
  follow DPI only. Raised at the spec review.
- Nits — zero metric fallback, imports in `NativeMethods.User32.cs`, pan through the cache, pre-build on
  activation: all applied.

## Review rulings

Fable spec review, round 1, 2026-10-22 (applied as worded; no second round run):

- Clone and Healing Brush have no tip outline today: Current state corrected; `CloneToolController` gains `OutlineFor` (owner: yes).
- Wand hotspot moved from the handle end (3, 21) to the sparkle (15, 9).
- Move hotspot (4, 4) → (4, 4.7), the arrow's actual tip.
- The status hint ignores the strip mode: selection `HintFor` passes `Mode` (owner: fix the hint).
- "Clamped" defined as `radiusDip < MinOutlineRadiusPx`, independent of hover; Spot Heal uses its heal radius.
- A5 split into `FromGlyph` size read-back and a pure size function (now `CustomCursor.SystemSizeFor`).
- Hand exposes `IsDragging`; Move stores `DuplicateFirst`.
- `EditorGlyphs` stroke weight noted under Critic 8.
- "all 22 controllers" → "every controller"; "focus changes" → "focus loss".
- §5 states that an unfocused canvas swaps on the next pointer event.
- Kept: all other hotspots, the decisions mapping, slot geometry, and the testability of A1, A3, A4, A6, A8–A10, A12.

## Planning amendments (2026-10-22)

Found while writing the plan; each follows from code read then:

- `Control.OwnerWindow` and `FindOwnerWindow` are internal, so the editor cannot subscribe to a
  `Window` event or read a `Window` property: `Window.ModifierKeysChanged` became
  `Control.OnModifierKeysChanged()` delivered to the hovered chain, and `Window.SystemCursorSize`
  became `CustomCursor.SystemSize(dpiScale)`.
- `ApplyCursorNow` drops the `WindowFromPoint` check: the router clears its hovered control on
  `WM_MOUSELEAVE` (`Window.cs` WM_MOUSELEAVE case → `InputRouter.HandleMouseLeave`), so "hovered and
  inside the client rectangle" already excludes other windows. No new native import.
- `CustomCursor.RenderGlyphPixels` is public so the editor's contact sheet can read the pixels.
- The selection hint already passes the strip mode; the "hint fix" is a test, not a code change.
