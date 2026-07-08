# Win32UI Render-Logic & Theme Review — 2026-07-02

Comprehensive multi-agent review of `src/Darkraise.Win32UI` focused on render logic, theme/color collisions, and state/invalidation correctness. 13 subsystem reviewers + per-finding adversarial verification (136 agents). Every finding below was CONFIRMED by an independent verifier reading the actual code; 13 additional candidate findings were refuted and dropped.

Counts: **4 high**, **46 medium**, **59 low**. A few findings were independently discovered by two reviewers and appear twice (noted where obvious).

> **Fix status (2026-07-02):** all 4 high and all 46 medium findings are fixed on `feat/win32ui-framework`, plus ~12 low findings that shared a file or pattern with a medium fix (Swap/ProgressBar/Skeleton/MultiSelect token swaps, Badge secondary pill, Panel theme snap, Window title/DWM/leak fixes, TitleVisible, CodeDisplay popup border, ImageView measure collapse, Center.MinHeight). The remaining ~47 low findings are still open. The backdrop-blur DPI low is resolved implicitly by pinning the render target to 96 DPI. Full test suite: 4180/4180 green after fixes.

---

## Theme token ground truth (used for all color claims)

```
WIN32UI THEMING CONTRACT — Default preset (Presets.For always returns DefaultDef→SurfaceStyles.Default), Neutral palette, Blue accent (defaults).

TOKENS (ThemeTokens): Background,Surface1,Surface2,Surface3 = raw elevation scale; doc comment reserves Surface1/2/3 for component-internal state (hover, press, alternating rows) — use role tokens for surface backgrounds. Roles: SurfaceBase(page/window bg), SurfaceRaised(cards/dialogs/toasts), SurfaceOverlay(combo dropdowns/menus/popovers), SurfaceSunken(tab strips/scroll tracks/search inputs), SurfaceSidebar(nav rail), SurfaceHeader(toolbar/menubar/statusbar). Text: Foreground/ForegroundMuted/ForegroundSubtle. Borders: Border==BorderDefault (structural outlines: inputs/popovers/cards), BorderSubtle (barely-there separators), BorderHover, BorderFocus=Primary.Base. WindowBorderColor=Lerp(Border,Primary.Base,(intensity-1)/3). ColorSet(Base,Hover,Pressed,Foreground): Primary(accent shade 500, SAME both modes), Destructive(red 600 dark/500 light), Success(emerald 400/500), Warning(amber 400/500), Info(blue 400/500), ChartColors[5]. SurfaceTokens = raw per palette+mode inputs (Background,Surface1-3,Foreground×3,Border,BorderHover); ThemeManager maps them to roles via SurfaceStyleRecipe.

DEFAULT RECIPE: SurfaceBase=Background; SurfaceRaised=dark?Surface1:Background; SurfaceOverlay=dark?Surface2:Background; SurfaceSunken=Surface1; SurfaceSidebar=Surface1(both); SurfaceHeader=dark?Surface1:Background; BorderSubtle=dark?Surface1:Surface2; BorderDefault=Border.

DARK/Neutral: Background=SurfaceBase #18181B(24,24,27); Surface1=SurfaceRaised=SurfaceSunken=SurfaceSidebar=SurfaceHeader=BorderSubtle #27272A(39,39,42); Surface2=SurfaceOverlay #343438(52,52,56); Surface3 #3F3F46(63,63,70); Foreground #FAFAFA; Muted #A1A1AA(161,161,170); Subtle #71717A(113,113,122); Border=BorderDefault #37373C(55,55,60); BorderHover #4B4B52(75,75,82).

LIGHT/Neutral: Background=SurfaceBase=SurfaceRaised=SurfaceOverlay=SurfaceHeader #FFFFFF; Surface1=SurfaceSunken=SurfaceSidebar #FAFAFA(250); Surface2=BorderSubtle #F5F5F5(245); Surface3=Border #E5E5E5(229); Foreground #0A0A0A; Muted #737373(115); Subtle #A3A3A3(163); BorderHover #D4D4D4(212).

PRIMARY (Blue shade 500 = HSL 217,0.91,0.60, both modes): Base RGB(60,131,246) #3C83F6. Hover=ShiftLightness(+0.08)→(99,156,248) #639CF8. Pressed=ShiftLightness(-0.15)→(10,90,219) #0A5ADB. Foreground=(250,250,250) (WCAG luminance 0.238<0.40 → white).

COLLISIONS (≤~5 RGB/channel): DARK: {Surface1,SurfaceRaised,SurfaceSunken,SurfaceSidebar,SurfaceHeader,BorderSubtle} identical; {Surface2,SurfaceOverlay} identical; Border(55,55,60) vs Surface2/SurfaceOverlay(52,52,56) Δ≤4 — Border-colored fill/stroke is effectively invisible on an overlay. LIGHT: {Background,SurfaceBase,SurfaceRaised,SurfaceOverlay,SurfaceHeader}=#FFF identical; {Surface1,SurfaceSunken,SurfaceSidebar} identical and Δ5 from white; {Surface2,BorderSubtle} identical and Δ5 from Surface1, Δ10 from white; Surface3==Border exactly. Non-collisions: dark Surface3 vs BorderHover Δ12; light Surface3 vs BorderHover Δ17.

CONVENTIONS: state fill must sit ≥1 raw step above the parent's RESOLVED color. Background/SurfaceBase parent → Surface1 hover (dark Δ15; light Δ5 — intentionally faint, Surface2 stronger). Surface1 parents (sidebar/header/raised-dark/sunken) → Surface2 or Surface3. Surface2/SurfaceOverlay parents (dropdown lists, popovers, Surface2 captions) → MUST use Surface3 (Surface2 wash == overlay bg in dark). Visible glyphs use Foreground/Muted, never Border/Surface*. BoxStyle: Background/BorderColor are Color? — null = not painted; border paints only when BorderColor set (PaintedBorderThickness else 0); per-edge BorderThickness collapses EffectiveRadius to 0; ClipChildren default true; BackgroundGradient paints under Background. ThemeRenderer reads static ThemeManager.Current; fontWeight>=600 → bold. ThemeManager: every Set* (Theme/Mode/Accent/Surface/SurfaceStyle/Preset/Radius/Density/...) rebuilds an immutable ThemeTokens then fires static event TokensChanged; Initialize rebuilds WITHOUT firing; Apply fires only if notify:true; subscribers re-read Current; propagation reaches only HWND-tree controls — detached overlay/host windows refresh themselves. Color.Lerp/ShiftLightness round-trip through byte truncation (±1 tolerance).
```

---

## High severity

### Graphics/Direct2D/D2DRenderTargetManager.cs:46 — dpi

HWND render target is created with default DPI (DpiX/DpiY = 0) in a per-monitor-DPI-aware-v2 process whose layout/hit-testing is in physical pixels, and SetDpi(96) is never called — on any display scale above 100% Direct2D auto-scales all drawing by dpi/96, rendering the entire UI oversized, clipped at right/bottom, and misaligned with hit-test geometry.

**Symptom:** On a 125%/150% display every window's content draws 1.25-1.5x oversized, clipped at the right/bottom edges, and mouse clicks land offset from the visible controls.

**Evidence:** D2DRenderTargetManager.cs:42-50: `var rtProps = new D2D1_RENDER_TARGET_PROPERTIES { ... DpiX = 0, DpiY = 0, ... }` then `CreateHwndRenderTarget`. Per D2D docs, dpi 0 for an HWND render target defaults to the desktop/system DPI, and "Direct2D automatically performs scaling to match the DPI setting ... if the user's DPI setting is 144 DPI, and you ask Direct2D to draw a 200 x 100 rectangle, the rectangle will be 300 x 150 physical pixels" (MS Learn, dpi-and-device-independent-pixels). MessageLoop.cs:23 opts the process into real DPI: `SetProcessDpiAwarenessContext(NativeConstants.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)`, so the desktop DPI is NOT virtualized to 96. Window.cs:1112-1136 lays out and renders in raw client pixels: `GetClientRect(Handle, out var clientRect); ... VisualTreeRenderer.Render(this, _d2dContext, w, h)`. A repo-wide grep finds no `SetDpi` call (only the interface declaration in D2D1Interfaces.cs:537). Window.cs:777-792 handles WM_DPICHANGED by resizing the window only; Control.cs:810 `OnDpiChanged` is an empty virtual. The offscreen capture paths mask the bug by explicitly passing `DpiX = 96` (Window.cs:1199, ControlRasterizer.cs:49), so screenshot-harness verification never sees it.

### Controls/TextBox.cs:494 — text

Single-line TextBox never scrolls its D2D-rendered text horizontally, so once typed text exceeds the field width the caret and newly typed characters are invisible.

**Symptom:** Typing past the field width leaves the visible text frozen at the start of the value while the caret and every newly typed character vanish off the clipped right edge.

**Evidence:** OnPaintContent always draws from character 0: `ctx.DrawText(displayText, ..., textX, contentArea.Y, textW, ...)` (line 494) and the caret at `caretX = textX + MeasureText(beforeCaret).Width` (lines 544-549). There is no EM_POSFROMCHAR/first-visible-char query anywhere in the file; the native EDIT (created with ES_AUTOHSCROLL, line 248) auto-scrolls internally but is parked offscreen at (-9999,-9999) (line 617). When MeasureText(beforeCaret).Width > textW, caretX lands past the content box and is clipped; the drawn string is clipped at textW so only the start of the value is visible.

### Controls/CheckBox.cs:140 — state

A disabled checked (or indeterminate) CheckBox draws the empty-box appearance — the checkmark vanishes, making disabled-checked indistinguishable from disabled-unchecked.

**Symptom:** A disabled checked or indeterminate checkbox draws as an empty gray box — identical to disabled-unchecked — so locked/read-only forms visually lose their check state.

**Evidence:** DrawIndicator: `if (!Enabled) { ctx.FillRoundedRectWithBorder(x, y, s, s, radius, Tokens.Surface2, Tokens.Border); return; }` (lines 140-144) returns before the `_checkT`/mark drawing, ignoring IsChecked/IsIndeterminate entirely. Bonus: in dark mode the disabled fill Surface2 (52,52,56) vs border Border (55,55,60) is Δ≤4, so the box outline is also invisible against its own fill.

### Controls/CascadeSelect.cs:36 — state

Changing an upper level of a fully-selected 3+ level CascadeSelect throws ArgumentOutOfRangeException (RemoveRange with negative count) inside the click dispatch, crashing the app.

**Symptom:** After picking values in all three dropdowns of a 3-level CascadeSelect, clicking a different value in the first dropdown crashes the application mid-click.

**Evidence:** Handler: `path.RemoveRange(capturedLevel, path.Count - capturedLevel);` then the repopulation loop does `next.SelectedIndex = -1;` which fires the downstream handler synchronously. Trace with 3 levels after selecting A/B/C (path=[A,B,C]): changing level 0 runs RemoveRange(0,3) then path=[A2] (Count=1); its loop sets level1.SelectedIndex=-1 -> level1 handler RemoveRange(1,0) OK, whose loop sets level2.SelectedIndex=-1 -> level2 handler runs `path.RemoveRange(2, 1 - 2)` = RemoveRange(2,-1) -> ArgumentOutOfRangeException. ComboBox.SelectedIndex setter (ComboBox.cs:38) invokes SelectionChanged synchronously from the mouse-up path routed through Popover.HandleMessage; Control.HandleMessage catches only EntryPointNotFoundException, so the exception unwinds through the WndProc.

---

## Medium severity

### Graphics/Direct2D/DWriteTextMeasurer.cs:122 — text (d2d-interop)

DWriteTextMeasurer creates text formats with the system font collection (IntPtr.Zero) while Direct2DDrawingContext creates them with FontRegistry.CollectionFor — any private font registered via FontRegistry.RegisterFontFile is measured/hit-tested with a fallback font but drawn with the real one.

**Symptom:** Any control using a font registered via FontRegistry.RegisterFontFile is sized with fallback-font metrics but painted with the real font: trailing text clipped or padded with excess whitespace, and caret/click hit-testing lands on the wrong character (worst in CodeDisplay column math).

**Evidence:** DWriteTextMeasurer.cs:120-129: `CreateTextFormat(fontFamily, IntPtr.Zero, (int)weight, ...)` — always the system collection. Direct2DDrawingContext.cs:392-394: `CreateTextFormat(fontFamily, FontRegistry.CollectionFor(fontFamily), // privately-loaded font, or IntPtr.Zero for the system collection`. FontRegistry.cs:76-78 documents the contract: "use the returned family name as a control's font family; the text pipeline resolves such families through CollectionFor" — but only the draw half does. All windowless layout measurement funnels through the mismatched path: ThemeRenderer.cs:85/104/123 (`DWriteTextMeasurer.Instance.MeasureText/HitTestPoint`) and CodeDisplay.cs:740 (per-char cell width).

### Graphics/CheckGlyphPainter.cs:32 — state (render-pipeline)

Disabled checkbox glyph never draws the checkmark or indeterminate dash, so a disabled checked/indeterminate item renders as an empty unchecked box.

**Symptom:** Disabling a TreeView turns every checked or indeterminate checkbox into an empty unchecked-looking box, so users cannot tell which nodes are selected.

**Evidence:** CheckGlyphPainter.Paint: `if (!enabled) { ctx.FillRoundedRectWithBorder(x, y, size, size, radius, tokens.Surface2, tokens.Border); return; }` — the early return runs before the `isChecked`/`isIndeterminate` branches (lines 44-52), discarding the state. Consumer: TreeView.Checkbox.cs:163-172 passes `Enabled` and `node.CheckState`. Additionally in dark mode the box border Border(55,55,60) vs fill Surface2(52,52,56) is Δ≤4/channel, so the disabled box also reads borderless.

### Graphics/CheckGlyphPainter.cs:47 — color-collision (render-pipeline)

Checked-glyph mark color is hardcoded white instead of tokens.Primary.Foreground, making the checkmark near-illegible on light accents (Amber/Yellow/Lime).

**Symptom:** With the Amber, Yellow, or Lime accent, checked checkboxes (CheckBox and TreeView) show a faint white check/dash on a bright fill at ~2:1 contrast instead of the dark contrast foreground.

**Evidence:** `var mark = Color.FromArgb(255, 255, 255, 255);` drawn on `checkedFill = tokens.Primary.Base/Hover`. AccentColor.BuildColorSet computes `fg = ColorHelper.GetContrastForeground(baseColor)` with a 0.40 luminance cutoff; Yellow-500 = HSL(45,0.93,0.47) ≈ RGB(231,176,8), luminance ≈ 0.48; Lime-500 ≈ RGB(130,203,21), luminance ≈ 0.47; Amber-500 ≈ RGB(245,159,10), luminance ≈ 0.48 — all > 0.40, so Primary.Foreground is dark (10,10,10) but the painted mark stays white (contrast ≈ 1.9:1 on yellow).

### Controls/Control.cs:222 — state (control-base)

IsFocused/IsFocusVisible are set without any Invalidate or InvalidateBoxStyle, so box-style focus rings never appear on keyboard focus (concrete victim: Toggle).

**Symptom:** Tab-focusing a Toggle shows no focus ring (and a ring baked in while hovered stays stuck after tabbing away) until a hover or theme change rebuilds its box style.

**Evidence:** Control.cs:222 `public bool IsFocused { get; protected internal set; }` and :272 `public bool IsFocusVisible { get; protected internal set; }` are plain auto-properties, unlike IsHovered/IsPressed which Invalidate() in their setters (lines 198-220). InputRouter.SetFocus (Core/InputRouter.cs:161-180) does `control.IsFocused = true; control.IsFocusVisible = focusVisible; control.OnGotFocus();` with no repaint, and base OnGotFocus/OnLostFocus are empty. Toggle.cs:93 declares the ring only in ComputeBoxStyle: `FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null` and overrides neither OnGotFocus nor OnLostFocus (its only InvalidateBoxStyle calls are IsOn:79, OnMouseEnter:177, OnMouseLeave:183). CurrentBoxStyle is cached (Control.cs:314-325), so even a full-window repaint keeps FocusRing=null.

### Controls/Divider.cs:40 — invalidation (control-base)

Vertical Divider measured under unbounded height returns int.MaxValue, overflowing ScrollViewer's content-height accumulation and blanking/garbling the page.

**Symptom:** A vertical Divider without an explicit Height inside scrollable content blanks everything after it (siblings flung to hugely negative Y) and the ScrollViewer stops scrolling.

**Evidence:** Divider.cs:37-40 `: new Size(Width > 0 ? Width : 1, HasExplicitHeight ? Height : available.Height);`. ScrollViewer.PerformLayout measures every child with `child.MeasureOverride(new Size(measureW, int.MaxValue))` (ScrollViewer.cs:496) and does `_contentHeight += desired.Height` (:499) — int.MaxValue plus anything wraps negative. ArrangeChildren then arranges the divider with childH = int.MaxValue and `yPos += childH` (:609-610) throws every following sibling to wildly negative Y. The horizontal branch has the same read-back flaw (`Height > 0 ? Height : 1` uses the last ARRANGED height, not HasExplicitHeight).

### Controls/Panel.cs:50 — invalidation (control-base)

Panel's visual-state properties Surface, BackgroundColor, and ShowBorder are auto-properties that never call InvalidateBoxStyle, so runtime changes are invisible against the cached CurrentBoxStyle.

**Symptom:** Setting panel.Surface/BackgroundColor/ShowBorder at runtime changes nothing on screen; the old background/border stays until the theme is switched.

**Evidence:** Panel.cs:44 `public Color? BackgroundColor { get; set; }`, :50 `public SurfaceLevel Surface { get; set; } = SurfaceLevel.None;`, :57 `public bool ShowBorder { get; set; }` — no setter bodies. ComputeBoxStyle (Panel.cs:95-114) reads them, but the renderer paints Control.CurrentBoxStyle which is cached after first build (Control.cs:314-325) and only rebuilt via InvalidateBoxStyle. Box wraps these correctly (Box.Variant/Bordered call InvalidateBoxStyle), proving the omission is on the raw Panel API.

### Controls/LayoutPrimitives/Stack.cs:82 — invalidation (control-base)

Layout-primitive setters (Stack/Inline Gap-Align-Justify, Grid Cols/Gap, DockPanel LastChildFill/SetDock, WrapPanel, UniformGrid, GridPanel, Center.Inline) re-arrange but never Invalidate and never re-measure the parent.

**Symptom:** Changing Gap/Cols/dock etc. on a live layout primitive rearranges its children inside its old, stale bounds — content clips or overlaps and sibling controls never shift — until the window is resized (and the repaint itself may lag until some other control invalidates).

**Evidence:** Stack.cs:80-85 `private void RebuildLayout() { Layout = BuildLayout(); if (IsVisualNode) PerformLayout(); }` — identical pattern in Grid.cs:51-71, DockPanel.cs:18-34, WrapPanel.cs:52-57, UniformGrid.cs:67-71, GridPanel.cs:43-47, Center.cs:42-56. PerformLayout only writes child geometry fields (ArrangeOverride, Control.cs:841-859) — nothing on that path calls InvalidateRenderHost, and PerformLayout arranges within the CURRENT bounds so a changed desired size (e.g. larger Gap) never propagates upward. Compare ScrollViewer.Overflow (ScrollViewer.cs:100-107) which correctly does `RequestHostLayout(); Invalidate();`.

### Controls/LayoutPrimitives/Box.cs:110 — invalidation (control-base)

Box.Spacing changes Padding but triggers no layout pass at all — children stay at their old positions after a repaint.

**Symptom:** Changing a Box's Spacing at runtime repaints the box but its children stay at their old positions/sizes until the window is resized.

**Evidence:** Box.cs:104-113 `set { _padding = value; Padding = new LayoutPadding(ResolveSpacing(value)); InvalidateBoxStyle(); }`. InvalidateBoxStyle only repaints (Control.cs:435-468); Padding participates in Panel.MeasureOverride/PerformLayout (Panel.cs:134, 176) which are never re-run. Control.Padding/Margin themselves are bare auto-properties (Control.cs:125-126) with no layout hook either.

### Controls/Control.cs:134 — invalidation (control-base)

Visible setter only repaints — it never triggers a layout pass although every layout manager skips invisible children, so hiding/showing leaves stale space or overlap.

**Symptom:** Toggling a control's Visible at runtime leaves an empty gap where it was (siblings don't reflow), or shows it at stale/zero bounds overlapping siblings, until an unrelated resize or layout pass runs.

**Evidence:** Control.cs:130-141 `set { _visible = value; if (IsVisualNode) InvalidateRenderHost(); else ... ShowWindow(...); }` — no RequestHostLayout. Measure/arrange paths all gate on Visible (Panel.MeasureOverride Panel.cs:160 `if (!child.Visible) continue;`, ScrollViewer.PerformLayout ScrollViewer.cs:491, Grid.cs:96, ContainerControl.cs:206), so visibility is size-affecting.

### Controls/WindowTitleBar.cs:160 — invalidation (window-chrome)

WindowActive setter only calls Invalidate(), never InvalidateBoxStyle(), so the caption strip's cached BoxStyle background never switches between the active and inactive caption fills.

**Symptom:** Deactivating the window dims the caption title text and button glyphs but the caption strip background keeps its active fill (Surface2 / full accent), producing half-dimmed, mismatched chrome; after a background theme switch the strip stays inactive-colored even when refocused.

**Evidence:** Setter (lines 160-173): `_windowActive = value; MinimizeButton.WindowActive = value; ... Invalidate();` — no InvalidateBoxStyle. The fill lives in ComputeBoxStyle (line 198): `Background = chrome.ResolveCaptionBackground(Tokens, _windowActive)` which resolves active=Surface2 / inactive=Surface1 (WindowChrome.cs 123-130), or accent vs Lerp(accent,Surface1,0.5) when AccentTitleBar. Control.cs 314-325 shows CurrentBoxStyle is cached after first build (`if (!_boxStyleInitialized ...)`) and is rebuilt only by InvalidateBoxStyle (Control.cs 435); Invalidate() merely repaints the cached style. Window.UpdateActiveState (Window.cs 1087-1095) calls only `_titleBar.WindowActive = active` + InvalidateVisual.

### Controls/WindowChrome.cs:138 — color-collision (window-chrome)

With AccentTitleBar in light mode, the inactive caption foreground (title text and min/max/close glyphs) has ~1.05:1 contrast against the inactive caption background — effectively invisible.

**Symptom:** In light mode with the accent title bar enabled, deactivating the window makes the title text and the minimize/maximize/close glyphs vanish into the pale-blue inactive caption (contrast ~1.03:1).

**Evidence:** ResolveCaptionForeground inactive (line 138): `ColorHelper.ShiftLightness(t.Primary.Foreground, -0.25f)` — Primary.Foreground=(250,250,250), HSL L 0.98→0.73 → RGB(186,186,186) (ColorHelper.cs 60-65 confirms pure L shift). ResolveCaptionBackground inactive (line 129): `Color.Lerp(t.Primary.Base, t.Surface1, 0.5f)` — light Surface1=#FAFAFA(250,250,250), accent (60,131,246) → (155,190,248). WCAG luminances ≈0.490 (fg) vs ≈0.505 (bg) → contrast ≈1.05:1. ResolveSystemButtonForeground (line 147) uses the identical ShiftLightness expression, so caption glyphs share the fault. Dark mode is fine: inactive bg lerps toward Surface1 #27272A → (49,85,144), contrast ≈3.9:1.

### Controls/DockPane.cs:123 — invalidation (window-chrome)

DockPane.Extent is a bare auto-property (no RequestHostLayout/Invalidate), and ShowResizeGrip evaluates `value && Extent > 0` at set time, so grip visibility and extent changes are order-dependent and silently stale.

**Symptom:** Resize grip silently never appears when ShowResizeGrip is assigned before Extent in an initializer, and a runtime Extent change leaves the pane at its old docked size until some unrelated layout pass.

**Evidence:** Line 123: `public int Extent { get; set; }` — contrast with Edge/Title/Icon/CollapsedExtent setters which all call RequestHostLayout()+Invalidate(). ShowResizeGrip setter (line 87): `bool want = value && Extent > 0;` creates/destroys the grip once, and nothing re-evaluates it when Extent later changes. Only the internal drag path SetExtentFromDrag (lines 107-120) reflows correctly.

### Controls/RadioButton.cs:117 — state (buttons-inputs)

A disabled selected RadioButton draws only the empty ring — the selection dot and Primary fill vanish, so a disabled radio group shows no selected option.

**Symptom:** Disabling a radio group makes every button render as an identical empty ring — the Primary fill and white dot of the selected option disappear.

**Evidence:** DrawIndicator: `if (!Enabled) { ctx.FillEllipse(x, y, s, s, Tokens.Border); ctx.FillEllipse(x + 1f, y + 1f, s - 2f, s - 2f, Tokens.Surface2); return; }` (lines 117-121) returns before the `_selectT` selected-fill/inner-dot drawing (lines 133-147), ignoring IsSelected.

### Controls/TextBox.cs:188 — invalidation (buttons-inputs)

TextBox.HasError is an auto-property that never invalidates the cached box style, so setting it at runtime does not repaint the error border until some other state change.

**Symptom:** Setting or clearing HasError at runtime leaves the TextBox/PasswordInput border unchanged (no red error border, or a stale one) until the user hovers or focuses the field.

**Evidence:** `public bool HasError { get; set; }` (line 188) has no setter body, while ComputeBoxStyle reads it: `HasError ? Tokens.Destructive.Base : ...` (line 413) and the destructive focus ring (line 424). CurrentBoxStyle is cached and only recomputed via InvalidateBoxStyle (called from hover/focus/press handlers, lines 642-670). PasswordInput has the same hole: `public bool HasError { set => _input.HasError = value; }` (PasswordInput.cs lines 54-58) with no InvalidateBoxStyle on the wrapper whose ComputeBoxStyle reads it (line 129). InputGroup.HasError (InputGroup.cs line 43) shows the correct pattern — it calls InvalidateBoxStyle().

### Controls/Button.cs:174 — color-collision (buttons-inputs)

Ghost/Outline button hover wash and Secondary hover fill use Tokens.Surface2, which is invisible (or inverts) on SurfaceOverlay/Surface2 parents in dark mode.

**Symptom:** In dark mode, hovering a Ghost/Outline button inside a popover, menu, or Surface2 title bar shows no background wash, and a default (Secondary) button's fill blends into the parent on hover as if it lost its surface.

**Evidence:** Ghost: `IsHovered ? Tokens.Surface2 : Color.Transparent` (line 174); Outline: same Surface2 hover fill (line 184); Secondary: rest Surface1, `IsHovered ? Tokens.Surface2` (line 191). Dark tokens: Surface2 (52,52,56) == SurfaceOverlay (52,52,56), Δ0. So on a popover/menu/Surface2 caption a hovered Ghost button shows zero fill change (only the fg Muted→Foreground shift remains), and a Secondary button's Surface1 (39,39,42) fill *disappears into the parent* on hover (52==52) — inverted feedback. Light mode is unaffected (overlay=#FFF vs Surface2 #F5F5F5, Δ10). This is the same defect class already fixed for Swap hover (commit b819978: 'hover wash uses Surface3 (visible on a Surface2 caption)') and CheckBox (CheckBox.cs lines 146-148).

### Controls/Kbd.cs:44 — color-collision (buttons-inputs)

Kbd keycap uses Surface2 fill with a Tokens.Border outline — in dark mode the border is invisible against its own fill (Δ≤4) and the whole keycap surface vanishes on SurfaceOverlay parents.

**Symptom:** In dark mode every Kbd keycap loses its 1px border (flat borderless blob), and inside dropdowns/popovers the keycap surface blends into the overlay entirely, leaving shortcut hints as bare floating text.

**Evidence:** `Background = Tokens.Surface2, BorderColor = Tokens.Border, BorderWidth = 1f` (lines 44-46). Dark: fill Surface2 (52,52,56) vs border Border (55,55,60) — Δ≤4 per channel, the '1px border ... physical key' look contributes nothing. On menu/popover hosts (SurfaceOverlay = Surface2 = (52,52,56) in dark) the fill is Δ0 from the parent, so a shortcut keycap in a dropdown renders as bare floating text plus a 10%-alpha inset shadow. Light mode is fine (fill 245, border 229, overlay 255).

### Controls/Field.cs:23 — invalidation (buttons-inputs)

Field.Error/Hint/Label setters neither re-reserve the padding strips nor repaint — an error assigned after Input never becomes visible (and Label set after Input paints over the input).

**Symptom:** Setting field.Error (or Hint) after construction shows nothing; after any forced repaint the error/hint text draws in a zero-height strip below the field where it is covered by the next control or clipped — validation messages never appear.

**Evidence:** `public string Label { get; set; } = ""; public string Hint { get; set; } = ""; public string Error { get; set; } = "";` (lines 21-23) are bare auto-properties. The top/bottom strips are computed only inside the Input setter: `int bottom = (string.IsNullOrEmpty(Hint) && string.IsNullOrEmpty(Error)) ? 0 : FooterStrip; Padding = new Padding(0, top, 0, bottom);` (lines 48-51). OnPaintContent draws the footer at `contentArea.Y + contentArea.Height + 2` (line 83) — with bottom padding 0 that lands outside the control's arranged bounds.

### Controls/Button.cs:27 — invalidation (buttons-inputs)

Button.Text setter only calls Invalidate() although text drives MeasureOverride width — runtime text changes render into a stale arranged box and clip.

**Symptom:** After a runtime text change, the button/checkbox label keeps its old width — longer text is clipped at both ends (shorter text floats in an oversized pill), and Toggle/Kbd don't even repaint the new text until something else forces a redraw.

**Evidence:** `set { _text = value; _measuredForText = null; Invalidate(); }` (lines 24-28) with MeasureOverride sizing from `Renderer.MeasureText(Text, ...)` (line 254). Label.cs documents this exact failure and the required fix: 'a bare Invalidate (repaint only) would draw into a stale arranged box' → its InvalidateAndRelayout calls RequestHostLayout (Label.cs lines 93-106). CheckBox.Text (CheckBox.cs lines 51-59) and RadioButton.Text (RadioButton.cs lines 55-63) have the same Invalidate-only setter; Toggle.Text/Icon/IconSize (Toggle.cs lines 22-28) and Kbd.Text/Size (Kbd.cs lines 26-27) invalidate nothing at all.

### Controls/RadioButton.cs:127 — color-collision (buttons-inputs)

RadioButton unselected hover fill uses Tokens.Surface2, invisible on Surface2/SurfaceOverlay parents in dark mode — CheckBox was already changed to Surface3 for exactly this case.

**Symptom:** In dark mode, hovering an unselected radio button inside a popover/menu makes its circle blend into the background (interior matches the overlay, ring nearly invisible) instead of lifting like the CheckBox next to it.

**Evidence:** `var unselFill = IsPressed ? Tokens.Surface3 : IsHovered ? Tokens.Surface2 : Tokens.Surface1;` (lines 126-128). Dark: hover Surface2 (52,52,56) == SurfaceOverlay/Surface2 parent (52,52,56). CheckBox.cs lines 146-148 carries the explicit fix comment: 'Hover/pressed lift to Surface3 (not Surface2) so the box stays distinct when the checkbox is hosted on a Surface2 background such as the DataGrid header' — RadioButton kept the old value. Hover border also stays plain Tokens.Border (line 129), which is Δ≤4 from Surface2 in dark, so no border cue either.

### Controls/AngleSlider.cs:80 — state (buttons-inputs)

AngleSlider does not capture the mouse during a thumb drag, so the angle stops tracking the moment the pointer leaves the 80x80 dial.

**Symptom:** While dragging the angle dial, the thumb freezes as soon as the cursor crosses the control's edge, then snaps to a new angle when the cursor re-enters.

**Evidence:** OnMouseDown (lines 80-84) only calls UpdateAngle — no `InputRouter.Capture(this)`, unlike Slider.OnMouseDown which captures explicitly (Slider.cs lines 198-201). InputRouter.HandleMouseMove routes moves to `_capturedControl ?? HitTest(...)` (InputRouter.cs line 39), so without capture, moves outside the control's bounds go to whatever control is under the cursor.

### Controls/ListBox.cs:255 — color-collision (data-controls)

ListBox hover fill uses Tokens.Surface2, which is identical to SurfaceOverlay in dark mode, so hover is invisible when the list is hosted borderless inside a Popover (TimePicker dropdown).

**Symptom:** In dark mode, moving the mouse over the hour/minute rows of an open TimePicker dropdown shows no hover highlight at all; rows look inert until clicked.

**Evidence:** ListBox.cs:249-256 `else if (isHovered) ctx.FillRoundedRect(..., Tokens.Surface2);` and ListBox.cs:200 `Background = ShowBorder ? Tokens.Background : (Color?)null` — borderless lists paint no background of their own. TimePicker.cs:168-174 creates `new ListBox { Width=56, Height=204, ShowBorder=false }` columns hosted in a Popover, and Popover.cs:226 clears its render target to `Tokens.SurfaceOverlay`. Contract: dark SurfaceOverlay == Surface2 == RGB(52,52,56) — Δ0 per channel. Contract rule: Surface2/SurfaceOverlay parents MUST use Surface3 (RGB 63,63,70) for state fills.

### Controls/DataGrid.Editing.cs:141 — theme (data-controls)

DataGrid checkbox-cell checkmark is hardcoded white instead of Tokens.Primary.Foreground, making the check invisible with light accents (Yellow/Amber/Lime).

**Symptom:** With a Yellow, Amber, or Lime accent, checked DataGrid/TreeView/CheckBox boxes show a faint white checkmark on a bright yellow-green fill (~2:1 contrast), while buttons correctly use dark accent-foreground text.

**Evidence:** DataGrid.Editing.cs:140-144 `ctx.FillRoundedRect(x, y, s, s, radius, Tokens.Primary.Base); var white = Color.FromArgb(255, 255, 255, 255); ... ctx.DrawLine(..., white, 2f);`. ColorHelper.cs:80-83 `GetContrastForeground` returns dark (10,10,10) when accent luminance > 0.40 — AccentColor.cs offers Amber/Yellow/Lime accents (Yellow-500 ≈ RGB(234,179,8), luminance ≈ 0.49). The shared CheckGlyphPainter.cs:47 (`var mark = Color.FromArgb(255,255,255,255)`) used by TreeView.Checkbox.cs:163 has the identical defect.

### Controls/TreeView.cs:397 — state (data-controls)

TreeView hover-action chips are never painted (and therefore never clickable) on the selected row, because the hover flag excludes selected rows.

**Symptom:** Hovering the currently selected tree row shows its badges/decorations instead of its action chips (e.g. New File/New Folder), and clicks where the chips should be just re-select the row.

**Evidence:** TreeView.cs:239 `bool isHovered = i == _hoveredIndex && !isSelected;` feeds TreeView.cs:397-398 `if (isHovered && node.Actions.Count > 0) trailingLeft = PaintActions(ctx, node, content);`. PaintActions is the only place `_actionRects` entries are added (line 503), and OnMouseDown routes action clicks via `ActionAt(x, y)` (line 721) which reads `_actionRects`.

### Controls/Tabs/Rendering/UnderlineTabStripRenderer.cs:54 — state (data-controls)

Disabled tabs render identically to enabled inactive tabs in all three tab-strip renderers — no dimming distinguishes the disabled state.

**Symptom:** A disabled tab looks exactly like a normal inactive tab at rest; clicking it does nothing with no visual explanation (only cues are missing hover fill and arrow cursor).

**Evidence:** UnderlineTabStripRenderer.cs:54-56 `var textColor = tab.IsEnabled ? (isActive ? rc.Tokens.Primary.Base : rc.Tokens.ForegroundMuted) : rc.Tokens.ForegroundMuted;` — the disabled branch resolves to the same ForegroundMuted (dark 161,161,170 / light 115,115,115) as the enabled-inactive branch. Same pattern at ElevatedTabStripRenderer.cs:178 and SegmentedTabStripRenderer.cs:57-59. ForegroundSubtle (113,113,122 / 163,163,163) exists for exactly this but is unused.

### Controls/Tabs/TabControl.cs:131 — invalidation (data-controls)

TabControl's Position/Variant/Sizing/OverflowMode/Min-Max-FixedTabWidth setters neither mark the layout dirty nor invalidate, so runtime changes render stale or not at all.

**Symptom:** Changing TabControl Variant/Position/Sizing/OverflowMode at runtime shows no change, then on the next unrelated repaint draws the new style into old tab geometry (mis-sized segments, clipped labels) until a resize or tab add/remove.

**Evidence:** TabControl.cs:131-137 `public TabPosition Position { get; set; } ... public TabVariant Variant { get; set; } ... public int FixedTabWidth { get; set; }` and line 179 `public TabOverflowMode OverflowMode { get; set; }` are bare auto-properties, while OnPaintContent gates re-measure on `_layoutDirty` (line 1055) and the renderer is chosen per paint from Variant (line 1054). Contrast with TabHeight (lines 148-157) and ContentPadding (lines 166-177) which correctly set `_layoutDirty = true; Invalidate();`.

### Controls/Steps.cs:22 — invalidation (data-controls)

Steps.CurrentStep and Steps.Labels setters never Invalidate, so progressing the wizard leaves the indicator painted at the old step.

**Symptom:** Advancing a wizard leaves the step circles, active ring, and connector lines painted at the previous step until some unrelated repaint (hover, resize) refreshes the window.

**Evidence:** Steps.cs:20-22 `public string[] Labels { get; set; } = []; public int CurrentStep { get; set; }` — bare auto-properties on a Control whose entire rendering (completed fill Tokens.Primary.Base, active ring, connector color at lines 42-67) is derived from CurrentStep. No Invalidate/RequestHostLayout anywhere in the setter path.

### Controls/Pagination.cs:62 — invalidation (data-controls)

Pagination.Variant, SizeVariant, and ShowFirstLast setters never rebuild cells or invalidate, so ShowFirstLast=true adds no First/Last buttons until an unrelated rebuild.

**Symptom:** Pagination initialized with ShowFirstLast=true after TotalPages (as in the demo) shows no First/Last chevron buttons, and runtime Variant/SizeVariant changes neither repaint nor resize the control, clipping larger cells.

**Evidence:** Pagination.cs:62-64 `public PaginationVariant Variant { get; set; } ...; public FontSize SizeVariant { get; set; } ...; public bool ShowFirstLast { get; set; }` are bare auto-properties. The cell list is only rebuilt in RebuildCells() (line 102), called from TotalPages/CurrentPage/VisiblePageCount setters; ShowFirstLast is consumed only inside RebuildCells (lines 111, 126), and SizeVariant changes cell size used by MeasureOverride (line 400) with no RequestHostLayout.

### Controls/QrCode.cs:237 — color-collision (indicators-visuals)

Inverted QR palette renders white modules on near-white Surface1 in light mode, producing an invisible, unscannable code.

**Symptom:** In light mode, a QrCode with Palette=Inverted appears as a blank near-white rectangle — modules and finder eyes are invisible and the code cannot be scanned.

**Evidence:** FgColor: `QrPalette.Inverted => new Color(255, 255, 255)` (line 228); BgColor: `QrPalette.Inverted => Tokens.Surface1` (line 237). Light/Neutral Surface1 = #FAFAFA (250,250,250) vs hardcoded white modules (255,255,255) — Δ5 per channel. Dark mode is fine (Surface1 #27272A vs white).

### Controls/ColorPickerParts.cs:272 — color-collision (indicators-visuals)

White preset swatch is completely invisible on the light-mode picker popover because preset swatches draw no border when inactive.

**Symptom:** In light mode the picker's preset grid shows an empty gap where the white swatch should be — a blank but clickable spot (cursor turns to a hand over nothing).

**Evidence:** `bool showBorder = _active || !BorderlessWhenInactive;` with `BorderWidth = !showBorder ? 0f : ...` (lines 272–278). ColorPicker.cs line 289 creates every preset with `BorderlessWhenInactive = true`, and DefaultPresets includes white `new(0xFF, 0xFF, 0xFF)` (ColorPicker.cs line 29). The popover surface is SurfaceOverlay = #FFFFFF in light mode.

### Controls/Badge.cs:410 — color-collision (indicators-visuals)

Default-variant overlay badge/dot is Primary.Base on Primary.Base when overlaid on a default (Primary) Button or default Avatar — the overlapping half of the pill/dot is invisible, and no separating ring is drawn.

**Symptom:** A default-variant count badge on a default (Primary) button merges into the button where it overlaps — the pill's inner half vanishes — and a default status dot tucked onto a default avatar disappears completely.

**Evidence:** `BadgeVariant.Default => (Tokens.Primary.Base, Tokens.Primary.Foreground, null)` (line 410); overlay paint fills with that bg and draws no ring (`border` is null → nothing at lines 276–285). Avatar.ComputeBoxStyle: `Background = CustomBackground ?? Tokens.Primary.Base` (Avatar.cs:43); ButtonVariant defaults to Primary whose fill is Tokens.Primary.Base (Button.cs:156). Both are RGB(60,131,246) in BOTH modes.

### Controls/Stat.cs:19 — invalidation (indicators-visuals)

Stat.Label/Value/Trend/TrendIsPositive are bare auto-properties that never Invalidate or RequestHostLayout, so live KPI updates leave stale pixels.

**Symptom:** Updating a Stat's Value/Trend at runtime keeps showing the old number/color (and old height if a row appeared/disappeared) until an unrelated repaint or relayout occurs.

**Evidence:** `public string Label { get; set; } = ""; public string Value { get; set; } = ""; public string Trend { get; set; } = ""; public bool TrendIsPositive { get; set; } = true;` (lines 19–24). MeasureOverride (lines 84–91) derives height from which strings are non-empty, so these are also size-affecting. Framework rule (Control.RequestHostLayout doc, and every peer setter e.g. Badge.Text lines 87–100) requires Invalidate + layout on such setters.

### Controls/Avatar.cs:32 — invalidation (indicators-visuals)

Avatar.Initials/Size/CustomBackground are bare auto-properties — CustomBackground feeds the CACHED box style and Size feeds measure, so runtime changes never appear.

**Symptom:** Changing an on-screen avatar's Initials/Size/CustomBackground at runtime shows no visible change — old letters, old 24/32/48px circle, and old fill color persist (color stays stale even across later repaints).

**Evidence:** `public string Initials { get; set; } = ""; public AvatarSize Size { get; set; } = AvatarSize.Md; public Color? CustomBackground { get; set; }` (lines 32–36). ComputeBoxStyle reads CustomBackground (line 43) but is only re-run via InvalidateBoxStyle (Control.cs:435, `CurrentBoxStyle` is cached at line 314); MeasureOverride reads Size (line 71) with no RequestHostLayout anywhere.

### Controls/Highlight.cs:20 — invalidation (indicators-visuals)

Highlight.Text/Query never Invalidate — the canonical type-to-filter use case leaves a stale highlight (and stale text) on screen.

**Symptom:** While typing in a filter box, the accent pill and highlighted letters in result rows stay frozen on the previous query (and a changed Text keeps its old width) until something else repaints the window.

**Evidence:** `public string Text { get; set; } = ""; public string Query { get; set; } = "";` (lines 20–21) with no setter logic; OnPaintContent recomputes match runs from these on paint only, and MeasureOverride (line 96) sizes from Text with no RequestHostLayout.

### Controls/TimePicker.cs:168 — color-collision (pickers-dialogs)

TimePicker dropdown hour/minute column hover is invisible in dark mode because the ListBox Surface2 hover fill equals the popover's SurfaceOverlay background.

**Symptom:** In dark mode, moving the mouse over the hour/minute rows in the TimePicker dropdown shows no hover highlight at all; only the already-selected row is highlighted.

**Evidence:** TimePicker.cs:168-174 creates the columns as `new() { Width = 56, Height = 204, ShowBorder = false }`; ListBox.ComputeBoxStyle (ListBox.cs:200) gives `Background = ShowBorder ? Tokens.Background : (Color?)null` so the columns paint no own background, and the hover branch (ListBox.cs:249-256) fills `Tokens.Surface2`. The hosting Panel is `Surface = SurfaceLevel.None` (TimePicker.cs:135) and Popover.HandlePaint clears its render target to `Tokens.SurfaceOverlay` (Popover.cs:226). Dark/Neutral: Surface2 = SurfaceOverlay = (52,52,56) — the hover fill is pixel-identical to the backdrop. Light: Surface2 #F5F5F5 on SurfaceOverlay #FFFFFF is visible.

### Dialogs/MessageDialog.cs:30 — clip (pickers-dialogs)

MessageDialog window height is hard-fixed at 180px and never grows with the wrapped message, so messages longer than roughly two lines push the OK/Cancel button row below the client area where it is clipped.

**Symptom:** Multi-line messages (e.g. exception text with newlines) overflow the fixed 180px dialog so the OK/Cancel row is cut off at the bottom and mouse-unreachable; long single-paragraph messages instead render as one unwrapped line running off the right edge.

**Evidence:** `Height = MinDialogHeight` (180, MessageDialog.cs:26-31) with `CanResize = false` (ModalHostWindow ctor, line 173) and no size-to-content pass despite the constant being named MinDialogHeight. Content is a plain vertical StackLayout: messageRow with `Margin(24,24,24,0)` and a wrapping Label, `SpacerControl(16)` (fixed 16px — SpacerControl.MeasureOverride returns `new Size(_size,_size)`), then buttonRow with `Margin(24,0,24,24)` and ControlHeight (~32px) buttons. Fixed overhead ≈ 96px against a ~145px client (180 minus native caption) leaves ~45px ≈ 2 lines at FontSizeMd; the stack does not scroll or compress, so overflow is clipped by the HWND.

### Controls/CodeHighlighting/SyntaxTheme.cs:141 — color-collision (codedisplay)

Dark-mode current-line highlight color (42,45,46) is within 6 RGB of the editor background SurfaceSunken #27272A (39,39,42), making the default-on HighlightCurrentLine feature effectively invisible.

**Symptom:** In dark mode a focused CodeDisplay shows no visible current-line highlight — the caret row looks identical to every other row despite HighlightCurrentLine being on by default.

**Evidence:** SyntaxTheme.Dark: `CurrentLine = new(42, 45, 46)`. CodeDisplay.ComputeBoxStyle: `Background = Tokens.SurfaceSunken` (dark SurfaceSunken = Surface1 = #27272A = 39,39,42). Rendering.cs:66 fills the caret row with `palette.CurrentLine` over that background — per-channel delta is (3,6,4), below the ~5-channel collision threshold. The VS Code Dark+ value 42,45,46 was tuned for a #1E1E1E (30,30,30) background (delta 12–16), not #27272A. Light mode is also halved: CurrentLine (240,240,240) on #FAFAFA (250) is delta 10 vs VS Code's intended delta 15 on white.

### Controls/CodeDisplay.Completion.cs:217 — clip (codedisplay)

Completion popup position uses the raw document line index instead of the visual row, so it is vertically mispositioned whenever folding, word wrap, or code-lens rows are active.

**Symptom:** With a folded region (or wrapped lines/code-lens rows) above the caret, the completion list renders one line-height per hidden line below (or above) the word being typed, visibly detached from the caret.

**Evidence:** PaintCompletion: `int py = _textTop - _scrollY + (_completionLine + 1) * _lineHeight;` and the flip branch `py = _textTop - _scrollY + _completionLine * _lineHeight - boxH;` multiply the DOCUMENT line by _lineHeight. Every other popup is row-aware: PaintHover uses `LineYCol(_hoverWordLine, ...)` (Completion.cs:444), PaintDiffPeek uses `LineToRow(_peekLine)` (Diagnostics.cs:440), PaintSignature uses `LineYCol` (Completion.cs:699). LineYCol maps line→visual row via LineColToRow; the completion path skips that mapping. The x anchor `caretVis * _charWidth` similarly ignores the wrap-segment base and InlayShift.

### Theming/ColorHelper.cs:83 — color-collision (theming-system)

GetContrastForeground's 0.40 luminance threshold picks white foreground on mid-luminance accents (Emerald/Teal/Cyan/Sky/Orange 500), yielding 2.3-2.7:1 button-label contrast where dark text would give 6.9-8.2:1.

**Symptom:** With the Cyan, Teal, Emerald, Sky, or Orange accent selected (or any light-mode Success control), filled buttons/badges show washed-out white labels at ~2.3-2.7:1 contrast that are hard to read.

**Evidence:** ColorHelper.cs:83 `return luminance > 0.40 ? new Color(10, 10, 10) : new Color(250, 250, 250);` fed by AccentColor.BuildColorSet (AccentColor.cs:44). Computed via the file's own math: Cyan 500 = RGB(7,182,213), luminance 0.383 -> white fg, contrast vs (250,250,250) = 2.32:1 (vs 8.17:1 for the dark fg). Teal 500 (20,184,165) lum 0.371 -> white 2.39:1; Emerald 500 (16,183,127) lum 0.355 -> white 2.48:1; Sky 500 (13,162,231) lum 0.317 -> white 2.74:1; Orange 500 (249,116,21) lum 0.327 -> white 2.67:1. ThemeManager.cs:275 also builds Success from Emerald 500 in light mode, so light-mode Success gets white-on-(16,183,127) at 2.48:1 while dark-mode Success (Emerald 400, lum 0.497) correctly gets dark text.

### Controls/ThemeSwitcher.cs:36 — resource-leak (theming-system)

ThemeSwitcher never disposes its detached Popover/ThemeSettings, so the ThemeSettings.TokensChanged subscription leaks forever after the switcher is removed.

**Symptom:** No direct visual defect; session memory grows and theme-axis changes get progressively slower as every discarded ThemeSwitcher's dead settings panel still re-syncs on each change.

**Evidence:** ThemeSwitcher.cs:36-47 creates `_settings = new ThemeSettings {...}` and `_popover = new Popover { Target = this, Content = _settings, ... }` but neither is a child of the switcher (Popover is a detached popup; Popover.cs:545-546 only `Detach(Content)` on teardown, and ContainerControl.Detach at ContainerControl.cs:69-75 does not dispose) and ThemeSwitcher has no OnDisposing override. ThemeSettings unsubscribes only in its own OnDisposing (ThemeSettings.cs:90-94: `ThemeManager.TokensChanged -= SyncFromTheme;`), which never runs. The static event roots the entire settings/popover graph.

### Core/InputRouter.cs:97 — state (layout-hittest)

InputRouter never clears IsPressed when the cursor leaves the pressed control, so OnClick fires on release outside the control and a press released outside the window leaves the control stuck in the pressed visual

**Symptom:** A button keeps its darker pressed fill after dragging off it, and its click action still fires when the mouse is released over a different control; releasing outside the window leaves it stuck pressed indefinitely.

**Evidence:** HandleMouseMove on target change only does `_hoveredControl.IsHovered = false; _hoveredControl.OnMouseLeave();` (lines 44-48) — it never touches `_pressedControl.IsPressed`. HandleMouseUp then does `var target = _capturedControl ?? _pressedControl; ... bool wasPressed = target.IsPressed; target.IsPressed = false; ... if (wasPressed && button == MouseButton.Left) target.OnClick();` (lines 93-103). Contrast the HWND path in Controls/Control.cs HandleMouseLeave (lines 599-611): `if (IsPressed) { IsPressed = false; }` — which correctly cancels the press. Button.cs takes no capture (its OnMouseDown/OnMouseUp just call base), so nothing else cancels either.

### Layout/StackLayout.cs:78 — clip (layout-hittest)

StackLayout (and FlowLayout, ToolBarLayout) discard the Arrange bounds origin, so Panel's BorderThickness layout inset is lost and children are placed over the left/top border

**Symptom:** In a Stack/Inline/WrapPanel/ToolBar with a left/top BorderThickness, children sit shifted left/up by the border width — their leading edge clipped at the border's inner edge when padding is small — leaving a doubled dead gap before the right/bottom border.

**Evidence:** StackLayout.Arrange: `int crossStart = Orientation == Orientation.Vertical ? padding.Left : padding.Top; ... int mainStart = ... padding.Top : padding.Left;` (lines 78-83) — bounds.X/bounds.Y are never added (FlowLayout line 88 `padding.Left + x + m.Left` and ToolBarLayout lines 56-59 same). DockLayout/GridLayout/CanvasLayout/UniformGridLayout all do add them. Panel.PerformLayout passes a NON-zero origin when a BorderThickness override is set: `bounds = new Rectangle(bounds.X + il, bounds.Y + it, ...)` (Panel.cs lines 195-202) then `Layout.Arrange(Children, bounds, ep)` (line 206). Stack : Panel with a StackLayout (Stack.cs line 27, 35) and WrapPanel : Panel with a FlowLayout (WrapPanel.cs lines 10-16).

### Layout/GridLayout.cs:108 — clip (layout-hittest)

Auto row/column measurement passes the track-axis budget as BOTH available width and height, so wrapping children in an Auto row are measured at the wrong width and the row height is wrong

**Symptom:** A wrapping label in an Auto grid row shows either a tall blank band under it or its last line(s) of text clipped, depending on whether the grid is wider or taller than it is wide.

**Evidence:** CalculateSizes(definitions, totalSize, ...) is called with `area.Height` for rows and `area.Width` for columns (lines 36-37, 54-55). Inside the Auto branch: `var desired = child.MeasureOverride(new Size((int)remaining, (int)remaining));` (line 108) — for a ROW pass, `remaining` is the remaining HEIGHT budget, yet it is supplied as the available WIDTH. The child's actual arranged width is the column width (line 66), which is unrelated to the grid's height.

### Controls/NotificationBanner.cs:381 — theme-propagation (misc-controls)

NotificationBanner never refreshes its hosted card subtree on theme change, so a visible banner paints new-theme text over a stale-theme card background and keeps a stale DWM border color.

**Symptom:** Switching dark→light while a banner is on screen leaves the card's dark background but repaints its title in near-black light-theme text (unreadable) and keeps the dark-theme DWM window border.

**Evidence:** The card is hosted as a visual node: `_card.IsVisualNode = true; Add(_card);` (line 381-382). ContainerControl.cs:106-110 documents that visual-node controls don't self-subscribe to TokensChanged and that overlay hosts "must drive this on theme change" — Popover does exactly that (`RefreshThemeTree(Content)` Popover.cs:309), but NotificationBanner contains no TokensChanged/RefreshThemeTree/OnThemeChanged code at all (grep confirms zero matches). The banner's own HWND subscription (Control.cs:505) runs only base Control.OnThemeChanged (InvalidateBoxStyle+Invalidate on itself), never the card's. The card's background comes from its CACHED box style (Control.cs:314-325 `CurrentBoxStyle` returns `_currentBoxStyle` until InvalidateBoxStyle) = old-theme `Tokens.SurfaceRaised`, while HandlePaint clears with live `Tokens.SurfaceRaised` (line 198) and OnPaintContent draws text with live `Tokens.Foreground`. DWM border set once in ShowPopup (line 399) is never re-sent.

### Controls/Highlight.cs:20 — invalidation (misc-controls)

Highlight.Text and Query are plain auto-properties that neither Invalidate nor RequestHostLayout, so a live search filter shows stale text/highlight.

**Symptom:** Typing in a live search filter leaves each Highlight row showing the previous text and old highlighted substring (at the old width) until an unrelated repaint or relayout occurs.

**Evidence:** `public string Text { get; set; } = "";` and `public string Query { get; set; } = "";` (lines 20-21) — no Invalidate(), no RequestHostLayout(), even though Text drives MeasureOverride (line 96 `Renderer.MeasureText(Text, ...)` sizes the control) and Query drives the painted match run. Contrast NotificationCard.Message (NotificationCard.cs:100-108), which calls RequestHostLayout() from its setter.

### Controls/NotificationBell.cs:21 — invalidation (misc-controls)

NotificationBell.UnreadCount is an auto-property with no Invalidate, so unread-count changes never repaint the badge.

**Symptom:** After updating UnreadCount at runtime, the bell keeps showing the old badge (stale number, or a badge that fails to appear/disappear) until an unrelated repaint such as hovering the bell.

**Evidence:** `public int UnreadCount { get; set; }` (line 21) mutates the value the paint path reads (`if (UnreadCount > 0)` line 33, badge text line 35) with no `Invalidate()` in the setter — violating the framework rule that state props must invalidate from the setter (hover state in the same file does: OnMouseEnter/OnMouseLeave call InvalidateBoxStyle, lines 69-79).

### Controls/ImageView.cs:227 — theme (misc-controls)

The transparency checkerboard uses hardcoded dark-gray colors, ignoring theme tokens — a dark checker slab in light mode.

**Symptom:** In light mode, selecting an image in the file dialog (or any ImageView with default settings) shows a large dark near-black checkerboard rectangle behind the image on an otherwise white pane.

**Evidence:** `var dark = new Color(36, 36, 40); var light = new Color(52, 52, 58);` (lines 227-228) — fixed near-dark-Surface values (Δ from dark Background #18181B is 12; from dark Surface2 #343438 it's ~16). In light mode the surrounding UI is #FFFFFF/#FAFAFA, so the checkerboard area renders as a large dark-gray block (RGB 36-52 vs 255, Δ~200+).

---

## Low severity

- **Graphics/Direct2D/Direct2DDrawingContext.cs:651** — SetClipPath silently degrades every path clip to the geometry's axis-aligned bounding box, so fills escape the intended rounded/path shape. _While an indeterminate ProgressBar segment sweeps through either track end, small accent-blue squares flash in the corner regions outside the track's rounded corners._
- **Graphics/Direct2D/Direct2DDrawingContext.cs:621** — Non-uniform CornerRadius is degraded throughout the context: asymmetric rounded clips fall back to a square axis-aligned clip, and gradient fills apply radius.TopLeft to all four corners. _A custom control with per-corner radii (e.g. rounded only on top) shows a gradient background rounded identically on all four corners (per the top-left value) and children bleeding square past the rounded corners despite ClipChildren._
- **Graphics/Direct2D/Direct2DDrawingContext.cs:879** — The Gaussian backdrop-blur path draws the device-pixel snapshot with DrawImage at 1:1 DIPs (no source→dest scaling), unlike the pyramid fallback which maps src to dst — whenever render-target DPI is not 96 the blurred backdrop is magnified and misaligned with the content behind it. _On displays with >100% system scaling, glass/dialog backdrops show a magnified (dpi/96×), misaligned crop of the content behind them instead of a blur of what is actually underneath._
- **Controls/Menu.cs:223** — Menu.GetItemWidth constructs a fresh DWriteTextMeasurer (with an empty format cache) on every call, so every mouse-move over the menubar re-creates IDWriteTextFormat and IDWriteTextLayout COM objects per item instead of using the shared cached Instance. _No visible rendering defect; at most marginally less smooth hover tracking over a menubar with many items, with transient native memory growth between GCs._
- **Graphics/TransitionEngine.cs:56** — TransitionEngine.Interpolate never copies BackgroundGradient into the interpolated BoxStyle, so a control's gradient disappears for the entire 150ms of every animated style change. _On any custom control whose ComputeBoxStyle sets BackgroundGradient, the gradient blinks off for ~150ms on every hover/press/focus transition and pops back when the tween finishes._
- **Graphics/BoxStyle.cs:79** — BoxStyle.Equals and GetHashCode omit BackgroundGradient, so a style change that only alters the gradient is short-circuited by InvalidateBoxStyle and never rendered. _A custom control whose hover or theme state changes only its background gradient keeps painting the old gradient until some other BoxStyle property (color, border, radius, opacity) also changes._
- **Graphics/VisualTreeRenderer.cs:350** — Inset shadows are clipped to the raw rounded Radius even when a per-edge border renders the box with square corners, so the shadow curvature mismatches the painted box. _A rounded control with a per-edge border (e.g. bottom-only underline) and an inset shadow shows the shadow curving away at each square-painted corner, leaving unshadowed corner notches._
- **Controls/ScrollViewer.cs:547** — Wheel-scrolling under a stationary cursor never re-evaluates hover: the previously hovered row keeps its highlight as it scrolls away and the row now under the cursor is not highlighted. _Wheel-scrolling a hover-highlighting list with the mouse stationary drags the old row's hover highlight along as it scrolls away, while the row now under the cursor stays unhighlighted until the mouse moves._
- **Controls/LayoutPrimitives/Center.cs:68** — Center.MinHeight is a dead property — Screen/Full never expand the control, so 'center on parent' silently does nothing. _A Center with MinHeight=Screen/Full inside a Stack or ScrollViewer hugs its child, so the content renders at the top instead of centered in the parent._
- **Controls/Panel.cs:126** — Panel.OnThemeChanged animates the theme swap (InvalidateBoxStyle default animate:true) and skips base.OnThemeChanged, so panels/cards/boxes crossfade 150ms while the rest of the UI snaps. _On theme toggle, panel/card/box/border backgrounds crossfade over 150ms while the window background, buttons, and text snap instantly — a brief visible tear during the switch._
- **Controls/Scrolling/ScrollbarPainter.cs:202** — Hover track chrome collides with dark-mode surfaces: the Border hairline is invisible on the Surface2 track fill, and the Surface2 track fill itself is invisible on SurfaceOverlay hosts. _In dark mode a hovered scrollbar shows no inner-edge hairline anywhere, and inside dropdowns/popovers the solid hover track disappears entirely — only the widened thumb and stepper arrows appear over the list background._
- **Controls/Divider.cs:20** — Divider strokes with Tokens.Border, which is numerically invisible on Surface2/SurfaceOverlay parents in dark mode. _In dark mode, a Divider inside a popover/dropdown (or any Surface2-filled container) shows no visible line — the content appears unseparated._
- **Controls/Window.cs:375** — For native-caption windows, DWMWA_TEXT_COLOR (and the caption tint) is computed from _isActive only at Show/theme-change time and is never re-pushed on WM_ACTIVATE, so the inactive caption colors in WindowChrome are dead code on the native path. _A native-caption window that loses focus keeps full-brightness title text (and full accent tint with AccentTitleBar) instead of dimming; conversely, switching theme while unfocused leaves the title permanently muted after refocus._
- **Controls/WindowTitleBar.cs:76** — TitleVisible is a bare auto-property — toggling it at runtime neither repaints nor re-arranges, leaving stale title pixels and stale Content placement. _After setting bar.TitleVisible = false (or true) at runtime, the title text and the Content slot's horizontal position stay visually unchanged until the window is resized or its activation state changes._
- **Controls/Window.cs:732** — WM_CLOSE that does not go through Close() (Alt+F4, taskbar close, native caption X) never unsubscribes ApplyWindowTheme from the static ThemeManager.TokensChanged, leaking the whole Window graph. _Nothing visible; process memory grows unboundedly in long-running sessions where dialogs/secondary windows are dismissed via Alt+F4 or taskbar close._
- **Controls/Window.cs:99** — Window.Title is a bare auto-property consumed only via GetWindowText at handle creation — changing it after Show() never updates the native caption/taskbar text. _Changing window.Title after the window is shown leaves the on-screen caption and taskbar/alt-tab label showing the old title._
- **Controls/AppShell.cs:27** — AppShell.ShowSidebar/RightPanel/BottomPanel are consumed only inside BuildLayout() during Bind(); setting them afterwards is a silent no-op. _Setting shell.RightPanel/BottomPanel or toggling ShowSidebar after Bind() changes nothing on screen — the pane never appears and the sidebar never hides, with no error or log._
- **Controls/TagsInput.cs:22** — TagsInput hosts a non-Flat TextBox inside its own bordered panel, producing a double-bordered input-within-an-input instead of one cohesive surface. _The tags field shows two nested rounded borders ~6px apart (both #E5E5E5 in light mode), and clicking in draws the blue focus ring around the small inner input instead of the whole container._
- **Controls/Slider.cs:171** — Diamond thumb uses ResetTransform plus a manual parent X/Y walk to rebuild its position, discarding any ancestor render transform (Viewbox scale, Transition/Animate effect space, snapshot rendering) — the diamond detaches from the track. _While a dialog/drawer/toast/transition animates in or out, a Diamond slider thumb draws detached at its final resting position while the track scales/slides; all other thumb shapes stay glued to the track._
- **Controls/SegmentedControl.cs:396** — SegmentedControl measures item width with a char-count heuristic (Length * fontSize * 0.7) instead of real text measurement, clipping labels made of wide glyphs. _In an auto-sized SegmentedControl, CJK (ideograph) segment labels — especially ones paired with icons — are clipped mid-glyph at the segment's right edge; Latin labels like "Warm"/"WWW" are unaffected._
- **Controls/MultiSelect.cs:569** — Unchecked checkbox outline in the MultiSelect dropdown uses Tokens.Border on the SurfaceOverlay popup — invisible in dark mode (delta <= 4 per channel). _In dark mode, unchecked checkboxes in the MultiSelect dropdown show no visible outline — each reads as a faint borderless dark square instead of an outlined box._
- **Controls/MenuPopup.cs:287** — Moving the cursor off an open menu never clears the row highlight — RouteMove only updates highlight when a popup is hit, leaving the last hovered item stuck in its hover fill. _With a context menu or dropdown open, sliding the cursor off the menu leaves the last-hovered row still filled with the gray hover highlight until the cursor re-enters or the menu closes._
- **Controls/Popover.cs:504** — Popover.LogicalClose clears the pressed and focused child but never the hovered child, so retained popover content reopens with a stale hover highlight. _Reopening a dropdown/popover shows the previously hovered row/button still highlighted (Surface3 fill) even though the cursor is elsewhere, until the mouse moves._
- **Controls/Popover.cs:363** — Reopening a popover during its leave animation skips SubscribeToAncestorScroll (and repositioning), so the reopened popup no longer tracks or dismisses on ancestor scroll. _After quickly re-clicking a trigger inside a ScrollViewer during the popover's close fade, the reopened popover stays frozen at its old screen position while the content scrolls, instead of following the trigger or dismissing._
- **Controls/MenuPopup.cs:79** — MenuPopup sets its DWM window border color once at Show and never re-pushes it on theme change, unlike Popover. _Switching theme while a context menu or menubar dropdown is open leaves the previous theme's 1px window outline (e.g. dark #37373C ring around a now-white menu) until the menu closes._
- **Controls/ComboBox.cs:369** — ComboBoxList (and MultiSelectList) scrolls to the selection only on the very first paint of its lifetime — reopening the dropdown keeps the old scroll offset with the selected/highlighted row off-screen. _Reopening a long combo/multi-select dropdown shows the previously scrolled position with the selected row out of view, then the viewport jumps on the first arrow-key press._
- **Controls/DataGrid.Editing.cs:203** — DataGrid's selection/focus outline pass clips with a square SetClip while the content pass deliberately uses a rounded clip, so outlines on the last visible row poke into the grid's rounded bottom corners. _With the last row selected and the grid scrolled to the bottom, the 1px blue selection outline cuts straight across the grid's rounded bottom-left corner, leaving stray accent pixels on/outside the border curve._
- **Controls/TreeView.Editing.cs:83** — RenameRect ignores the checkbox column, so the F2 inline-rename editor overlays the node's checkbox and is misaligned from the label when ShowCheckBoxes is on. _In a checkbox-enabled tree, pressing F2 opens the rename editor 22px left of the label, sitting on top of the row's checkbox, and the seed text visibly jumps left._
- **Controls/Chart.cs:1061** — Chart hover tooltip fills with SurfaceRaised, which in dark mode equals the chart's own Surface1 background, so the tooltip surface disappears into the plot. _In dark mode the chart hover tooltip has no visible surface — its fill matches the chart background exactly, leaving only a faint 1px outline instead of a raised card._
- **Controls/ImageView.cs:248** — MeasureOverride collapses the unspecified axis to 0 when only one of Width/Height is explicit, making the view (and its image) disappear. _An ImageView given only Width (in a vertical auto-sizing stack) or only Height (in a horizontal one) collapses to a zero-thickness strip — no image, no checkerboard._
- **Controls/Alert.cs:34** — Alert.Title/Description are bare auto-properties — no Invalidate and no relayout even though Description drives the measured (wrapped) height. _Changing an alert's Title/Description at runtime keeps showing the old text until an unrelated repaint, and a longer new description is clipped at the old measured height._
- **Controls/Icon.cs:44** — Icon.IconSize is size-affecting (MeasureOverride returns _iconSize) but the setter only Invalidates — no RequestHostLayout, so the layout slot stays at the old size. _Changing Icon.IconSize at runtime repaints the glyph at the new size inside the stale arranged slot — a grown icon overflows/clips its old box and neighbors never reflow; a shrunk icon leaves dead space._
- **Controls/ImageView.cs:227** — Transparency checkerboard hardcodes dark-gray cells (36,36,40 / 52,52,58), ignoring theme tokens — a dark checker panel inside a light-mode app. _In light mode, any ImageView with an image (e.g. the file-dialog preview pane) shows a conspicuous near-black dark-gray checkerboard rectangle against the white surrounding surfaces._
- **Controls/ProgressBar.cs:61** — Progress track fill uses raw Tokens.Surface2, which equals SurfaceOverlay in dark mode — an empty/indeterminate bar hosted in a popover, menu, or other Surface2 surface shows no track at all. _In dark mode, a progress bar at 0% inside a popover or menu shows nothing at all — no track — until the value rises and the accent fill appears._
- **Controls/Swap.cs:201** — SwapVariant.Filled resting fill is Tokens.Surface2, invisible on the Surface2 title-bar caption / SurfaceOverlay parents in dark mode — the same collision the hover wash was just fixed for. _A Filled-variant Swap placed in the default title-bar caption or any popover shows no fill at rest (dark and light), looking identical to the chrome-less Default variant until hovered._
- **Controls/Badge.cs:411** — Secondary badge pill fills with Tokens.Surface2, which equals the SurfaceOverlay background in dark mode — the pill shape disappears inside popovers/menus. _In dark mode, a Secondary badge inside a popover/dropdown/menu loses its pill background entirely — only bare white text shows, indistinguishable from a plain label._
- **Dialogs/MessageDialog.cs:186** — Dialogs dismissed via the native caption X never unsubscribe Window.ApplyWindowTheme from the static ThemeManager.TokensChanged event, leaking the whole dialog control tree once per dialog. _No visible UI defect; process memory grows steadily as each dialog dismissed with the title-bar X stays rooted forever._
- **Controls/Calendar.cs:469** — In Year and Decade views, hovering the current month/year replaces its Primary.Base 'today' outline with a plain Surface2 fill, making the today indicator vanish on hover — unlike Month view which keeps the outline. _In Year/Decade views, mousing over the current month/year makes its blue "today" outline disappear, leaving only a gray hover fill until the pointer leaves._
- **Controls/Calendar.cs:467** — Year and Decade views ignore MinDate/MaxDate entirely: months/years wholly outside the allowed range render identically to enabled cells and remain clickable, while Month view dims and blocks them. _With MinDate=2026-01-01, switching to Year or Decade view shows months/years entirely before the minimum as fully bright, hoverable, clickable cells (no dimming), and clicking one navigates into a month where every day is disabled._
- **Dialogs/FileBrowserView.cs:274** — FileBrowserView bakes theme token colors into Icon.ColorOverride at build time (empty-state icon, new-folder icon), so a theme mode or accent change while the browser is open leaves them tinted with stale colors. _After switching theme mode or accent while a file dialog is open, the empty-folder inbox icon and the new-folder-bar folder-plus icon stay tinted with the previous mode's gray / previous accent color while everything around them re-themes._
- **Controls/ListBox.cs:185** — ListBox hover index is only recomputed on mouse move, so wheel-scrolling with a stationary cursor leaves the hover highlight glued to the old item as it scrolls away, while the row actually under the cursor shows no hover. _After wheel-scrolling with the mouse still, the Surface2 hover bar rides the old row as it scrolls away while the row actually under the cursor stays unhighlighted until the mouse moves._
- **Controls/Calendar.cs:86** — Calendar's MinDate, MaxDate, FirstDayOfWeek and ShowOutOfMonthDays are auto-properties that never Invalidate, so changing them at runtime leaves the grid, disabled-date dimming, and day-of-week header stale until an unrelated repaint. _After setting MinDate/MaxDate/FirstDayOfWeek/ShowOutOfMonthDays on a visible Calendar, the grid keeps the old layout and newly out-of-range days stay full-brightness (yet unclickable) until the mouse hovers or another repaint occurs._
- **Controls/DatePicker.cs:36** — DatePicker.Format and Placeholder setters never Invalidate, so changing the display format (or placeholder) after a date is selected keeps rendering the old text until something else repaints the control. _After runtime `picker.Format = "MM/dd/yyyy"`, the picker keeps showing the old "2026-07-02"-style date text until you hover or focus it._
- **Controls/CodeDisplay.Rendering.cs:195** — Gutter/text separator painted with Tokens.BorderSubtle, which in dark mode is byte-identical to the editor background and in light mode is within 5 RGB of it — the separator never shows in either mode. _The 1px divider between the line-number gutter and the code text never appears (dark mode identical color, light mode Δ5), so the gutter boundary is conveyed only by number padding._
- **Controls/CodeDisplay.Completion.cs:224** — All in-editor popups (completion, hover, signature, diff peek, code-action menu, symbol picker) pair a Tokens.Surface3 fill with a Tokens.Border border, which are the same color in light mode and only ~8 apart in dark — the popup outline never renders distinctly. _CodeDisplay popups (completion, hover, signature, diff peek, code actions, symbol picker) render as flat borderless gray slabs — the 1px outline is pixel-identical to the fill in light mode and delta 8-10 in dark._
- **Controls/CodeDisplay.Rendering.cs:490** — Search-match and occurrence highlight widths ignore inlay-hint shift inside the span, unlike selection painting, so highlights under-cover the text when a hint chip falls inside the match. _With inlay hints active, a search-match or occurrence highlight that spans a hint chip stops short by the chip's width, leaving the tail characters of the match unhighlighted._
- **Controls/CodeDisplay.MultiCaret.cs:451** — Box-selection point mapping (VisualPositionFromPoint) converts y to a document line with raw line*lineHeight math, ignoring folded regions, wrap segments, and code-lens rows. _Shift+Alt column drag below a collapsed fold (or with word wrap/code lens) paints the box selection and carets on lines above the ones under the mouse, with extra carets stacked on the fold header._
- **Controls/ThemeSettings.cs:510** — ThemeAccentSwatch's hover wash is painted first and then fully over-drawn by the opaque base-color fill at identical bounds, so swatch hover feedback is invisible. _Hovering any non-active accent swatch in the ThemeSettings accent picker shows no visual highlight; only the cursor changes to a hand._
- **Theming/ThemeManager.cs:671** — In light mode, every palette except Neutral resolves BorderSubtle and BorderDefault to the exact same color, flattening the documented subtle-vs-structural border hierarchy. _In light mode with any non-Neutral palette, barely-there separators (BorderSubtle dividers) render at the same weight as structural input/card borders, flattening the border hierarchy._
- **Theming/ThemeManager.cs:688** — Dark-mode HSL-scale palettes (Zinc/Gray/Iron/Graphite/Sepia) map Border and Surface3 to the same scale step, so Border-stroked outlines vanish on Surface3 state fills. _In dark Zinc/Gray/Iron/Graphite/Sepia themes, the 1px outline around Surface3-filled elements (CodeDisplay completion/diagnostic popups, bordered content on hovered dropdown rows or selected tree rows) disappears, leaving flat unbordered blocks._
- **Theming/ChartColors.cs:38** — ChartColors treats AccentPreset.Default as index -1 and starts the ring at Red, while AccentColor.GetBaseColor resolves Default to Blue — chart palette disagrees with the primary accent family. _With accent explicitly set to AccentPreset.Default, primary buttons and focus rings render Blue while the first chart series (and the gradient window tint) render from a Red-anchored palette instead of the Blue tonal family._
- **Controls/Window.cs:1284** — Wheel scrolling never re-evaluates hover: the control that scrolled away keeps its hover highlight and the control now under the cursor gets none until the mouse physically moves _After wheel-scrolling with the mouse stationary, the item that scrolled away stays hover-highlighted (and the cursor shape stays stale) while the item now under the pointer shows no hover, until the mouse moves a pixel._
- **Layout/GridLayout.cs:69** — GridLayout truncates fractional star sizes independently for position (prefix sum) and width (span sum), producing 1px seams between cells and a lost 1px strip at the grid's right/bottom edge _1px parent-background hairlines between star-sized grid cells and a 1px uncovered strip at the grid's right/bottom edge, shifting position as the window resizes._
- **Layout/StackLayout.cs:43** — StackLayout.Measure offers children the full cross extent while Arrange subtracts child margins, so an auto-sized stack under-reports height for wrapping children with horizontal margins _The last line of a wrapping label with horizontal margins inside an auto-height stack is cut off (or overlapped by the next control below the stack)._
- **Layout/FlowLayout.cs:62** — FlowLayout and UniformGridLayout return available.Width verbatim from Measure, so under an unbounded width constraint (inside a horizontal stack) they report int.MaxValue and overflow the parent's size accumulation into negative values _A WrapPanel or UniformGrid inside a horizontal stack or horizontal ScrollViewer never wraps, and the region or its following siblings render blank/offscreen._
- **Graphics/SvgPathParser.cs:234** — Arc flags are parsed with the general ReadFloat number scanner, so spec-legal compact flag syntax ("A1 1 0 011 1") consumes following digits and corrupts all subsequent coordinates; malformed tails can throw or loop forever. _No visible symptom with today's curated icons; any minified SVG path added later would draw corrupted geometry, crash the paint with FormatException, or freeze the UI thread._
- **Controls/ToolBar.cs:147** — The toolbar's trailing hairline uses BorderSubtle, which in dark mode is numerically identical to its SurfaceHeader background — the divider is invisible in dark mode. _In dark mode the toolbar has no visible bottom/right hairline, so it blends seamlessly into any adjacent Surface1 region such as a sidebar._
- **Controls/Skeleton.cs:39** — Skeleton fill is Tokens.Surface2, which equals SurfaceOverlay in dark mode — a skeleton inside a popover/dropdown is completely invisible for its whole pulse cycle. _In dark mode, a loading skeleton placed inside a popover, dropdown, or menu panel renders as nothing — the loading area is a blank gap with no visible pulse._
- **Controls/ImageView.cs:221** — Every ImageView paint re-creates and re-uploads the full decoded image as a new D2D bitmap, so pan/zoom of large images repaints sluggishly. _Dragging or zooming a multi-megapixel image in an ImageView pans with visible lag/stutter because each frame re-uploads the entire pixel buffer to the render target._

---

## Refuted (reviewed, verified NOT real)

- src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:864 TryGaussianBlur uses blurRadius directly as the Gaussian standard deviation, making the hardware backdrop blur roughly 3x stronger than the CSS convention the rest of the file uses (sigma = blur/3) and than the software pyramid fallback.
- src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs:806 ResumeClips drops a geometry layer when re-pushing it fails, leaking the geometry COM pointer and desynchronizing the clip-stack depth recorded by earlier SaveState calls, so a later RestoreState pops someone else's clip.
- src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:194 Focus ring extends 3.5px outside the control's bounds but is painted inside the parent's default ClipChildren clip, so any focused control flush with its parent's padding box gets its ring cut off.
- src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs:159 GetChildRenderTransform applies its Offset in raw world space instead of mapping it through the transform's linear part, so a Viewbox nested under a scaling effect positions its content wrongly.
- src/Darkraise.Win32UI/Controls/TextBox.cs:406 Disabled TextBox/Textarea render pixel-identical to enabled — no dimming of border, background, or text — while input is silently blocked.
- src/Darkraise.Win32UI/Controls/Slider.cs:77 Disabled Slider dims only the thumb — the filled track portion keeps full-saturation Primary.Base, so the control still looks active.
- src/Darkraise.Win32UI/Controls/Menu.cs:223 Menu.GetItemWidth allocates a throwaway DWriteTextMeasurer per item per mouse-move, leaking one IDWriteTextFormat COM object per call (never released).
- src/Darkraise.Win32UI/Controls/TreeView.cs:829 ToggleExpand registers the chevron tween with bare OwnerWindow (no FindOwnerWindow fallback), unlike every other registration site, so the expander glyph freezes at its pre-toggle angle whenever OwnerWindow is unset.
- src/Darkraise.Win32UI/Controls/CodeDisplay.Folding.cs:453 Sticky-scroll header band fills with Tokens.Surface2 and separates with Tokens.BorderSubtle, both of which numerically vanish against the SurfaceSunken editor background in light mode (and the separator vanishes in dark mode too).
- src/Darkraise.Win32UI/Controls/CodeDisplay.Rendering.cs:273 Bracket-pair colorization re-draws each bracket glyph on top of the already-painted token glyph, a known double-draw ghosting pattern (bug class 9).
- src/Darkraise.Win32UI/Controls/CodeDisplay.Completion.cs:712 Signature-help popup draws the full label, then overdraws the active-parameter substring in a different color at a computed x offset — a second instance of the double-draw ghosting pattern.
- src/Darkraise.Win32UI/Controls/Toast.cs:215 Toast stack offsets are computed from the card's unclamped 360px width, so on windows narrower than ~384px stacked toasts with wrapping text overlap.
- src/Darkraise.Win32UI/Controls/Timer.cs:39 Timer.Reset() (and Pause-then-Reset) mutates Remaining without Invalidate, leaving the old countdown value on screen while paused.
