# CSS Box Model Rendering Engine — Design Specification

> Adopt the browser's CSS Appendix E paint algorithm for Darkraise.Win32UI controls

**Date:** 2026-03-29
**Status:** Approved
**Project:** `Darkraise.Win32UI`
**Depends on:** Existing Win32UI framework (Controls, Graphics, Theming, Layout)

---

## 1. Overview

Rewrite the Win32UI rendering pipeline to follow the CSS 2.2 Appendix E paint order. Every control becomes a declarative "styled box" with properties (background, border, radius, shadow, focus ring, opacity). The `VisualTreeRenderer` handles all box chrome in a fixed order. Controls only override `OnPaintContent()` for their unique interior (checkmark, text, thumb, etc.).

### Goals

1. **CSS-equivalent paint order** — shadow → background → border → content → children (clipped) → focus ring
2. **Box shadow with Gaussian blur** — D2D effects for accurate CSS `box-shadow`; GDI+ multi-layer fallback
3. **Automatic border-radius child clipping** — `overflow: hidden` equivalent for all containers
4. **Animated state transitions** — 150ms ease-out color/opacity interpolation on hover/press/focus
5. **Universal disabled opacity** — `opacity: 0.5` for all controls when `Enabled=false`
6. **Focus ring as outer ring shadow** — CSS `ring-[3px] ring-ring/50` pattern, no layout impact
7. **Eliminate per-control paint duplication** — controls never paint their own bg/border/shadow/focus ring

### Non-Goals

- Full CSS property parser or stylesheet engine
- CSS animations (`@keyframes`) — only state transitions
- CSS `position: absolute/fixed` or z-index stacking contexts
- CSS `backdrop-filter: blur()` — requires compositing infrastructure beyond current scope

---

## 2. Architecture

### 2.1 Paint Pipeline (CSS 2.2 Appendix E, adapted)

For each visual node, `VisualTreeRenderer.RenderNode` executes:

```
Step 0:   Opacity layer        if !Enabled → PushOpacity(0.5); else if Opacity < 1 → PushOpacity(Opacity)
Step 1:   Outer box shadows    foreach outer shadow in Shadows (reverse order) → DrawBoxShadow(...)
Step 2:   Background           if Background has value → FillRoundedRect(bounds, radius, bg)
Step 2.5: Inset box shadows    foreach inset shadow in Shadows → DrawInsetBoxShadow(...)
Step 3:   Border               if BorderColor has value → FillRoundedRectWithBorder(...)
Step 4:   Content              node.OnPaintContent(ctx, contentArea) — see content area formula below
Step 5:   Children             if container: SetClipPath(inner rounded rect) → recurse children → ResetClip
Step 6:   Focus ring           if IsFocused && FocusRing set → draw outer ring shadow
Step 7:   Pop opacity          if step 0 pushed → PopOpacity()
```

**Content area formula (Step 4):**
The content area is the CSS content-box — the space inside border and padding:
```
contentArea.X      = BorderWidth + Padding.Left
contentArea.Y      = BorderWidth + Padding.Top
contentArea.Width  = Width  - 2 * BorderWidth - Padding.Horizontal
contentArea.Height = Height - 2 * BorderWidth - Padding.Vertical
```
This matches the CSS `box-sizing: border-box` model where `Width`/`Height` define the border-box.

### 2.2 Control Responsibility Split

**Before (current):** Each control's `OnPaint` handles everything — background fill, border stroke, hover color, focus ring, content, child clipping. Duplicated across 25+ controls.

**After:** Controls implement two methods:

```csharp
// Declare visual properties based on current state (hover, pressed, focused, etc.)
protected virtual BoxStyle ComputeBoxStyle() => BoxStyle.Default;

// Paint only the unique interior (text, checkmark, thumb, icon, rows, etc.)
protected virtual void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) { }
```

Controls call `InvalidateBoxStyle()` on state changes (mouse enter/leave, focus, pressed, theme
change). This caches the result in `Control.CurrentBoxStyle`. The renderer reads the cached
`CurrentBoxStyle` — it never calls `ComputeBoxStyle()` directly. Zero per-frame allocation.

### 2.3 Component Diagram

```
┌─────────────────────────────────────────────────────────┐
│ Window (WM_PAINT)                                       │
│                                                         │
│  ┌──────────────────────┐                               │
│  │ VisualTreeRenderer   │ walks tree, applies pipeline  │
│  │                      │ per node:                     │
│  │  for each node:      │                               │
│  │   1. BoxShadowPainter│──→ IDrawingContext.DrawBoxShadow │
│  │   2. BackgroundPaint │──→ FillRoundedRect            │
│  │   3. BorderPaint     │──→ FillRoundedRectWithBorder  │
│  │   4. ContentPaint    │──→ node.OnPaintContent()      │
│  │   5. ChildClip+Recurse──→ SetClipPath + recurse      │
│  │   6. FocusRingPaint  │──→ DrawFocusRing              │
│  │   7. OpacityPop      │──→ PopOpacity                 │
│  └──────────────────────┘                               │
│                                                         │
│  ┌──────────────────────┐   ┌────────────────────────┐  │
│  │ TransitionEngine     │   │ FrameScheduler         │  │
│  │ - lerps BoxStyle     │◄──│ - single 16ms timer    │  │
│  │ - per control        │   │ - drives all animations│  │
│  └──────────────────────┘   └────────────────────────┘  │
└─────────────────────────────────────────────────────────┘
```

---

## 3. New Types

### 3.1 BoxStyle

```csharp
namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Declarative visual properties for a control — equivalent to CSS computed style.
/// Value type to avoid per-frame GC allocation (ComputeBoxStyle is called on state change,
/// cached in Control, and read by the renderer — never allocated per frame).
/// </summary>
public record struct BoxStyle
{
    public Color? Background { get; init; }
    public Color? BorderColor { get; init; }
    public float BorderWidth { get; init; }
    public CornerRadius Radius { get; init; }
    public ReadOnlyMemory<BoxShadow> Shadows { get; init; }   // backed by static arrays for presets
    public FocusRing? FocusRing { get; init; }
    public bool ClipChildren { get; init; } = true;
    public float Opacity { get; init; } = 1f;

    public BoxStyle() { }
    public static BoxStyle Default => new();
}
```

> **Design note:** `BoxStyle` is a `record struct` (value type) to avoid GC pressure. The
> `Shadows` field uses `ReadOnlyMemory<BoxShadow>` backed by static arrays for the common
> Tailwind presets (`BoxShadow.ShadowSm`, `BoxShadow.ShadowMd`, etc.), so preset shadows
> share a single allocation for the lifetime of the process.

### 3.2 CornerRadius

```csharp
/// <summary>
/// Per-corner border radius, matching CSS border-radius shorthand.
/// </summary>
public readonly record struct CornerRadius(
    float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public CornerRadius(float uniform) : this(uniform, uniform, uniform, uniform) { }
    public bool HasRounding => TopLeft > 0 || TopRight > 0 || BottomRight > 0 || BottomLeft > 0;
    public float Uniform => TopLeft; // for the common case

    /// <summary>Compute inner corner radius after border inset (CSS spec: max(0, outer - borderWidth)).</summary>
    public CornerRadius Inner(float borderWidth) => new(
        MathF.Max(0, TopLeft - borderWidth),
        MathF.Max(0, TopRight - borderWidth),
        MathF.Max(0, BottomRight - borderWidth),
        MathF.Max(0, BottomLeft - borderWidth));

    public static CornerRadius Zero => new(0);
}
```

### 3.3 BoxShadow

```csharp
/// <summary>
/// CSS box-shadow equivalent. All shadows are painted behind the element.
/// Among multiple shadows, they are painted in reverse list order (last first)
/// so that the first shadow in the list appears topmost, matching CSS behavior.
/// </summary>
public readonly record struct BoxShadow(
    float OffsetX, float OffsetY, float BlurRadius, float SpreadRadius,
    Color Color, bool Inset = false)
{
    public bool IsNone => Color.A == 0 && BlurRadius == 0 && SpreadRadius == 0;

    // Tailwind shadow-* presets
    public static BoxShadow None => new(0, 0, 0, 0, Color.Transparent);
    public static BoxShadow Xs  => new(0, 1, 2, 0, new Color(0, 0, 0, 13));
    public static BoxShadow Sm  => new(0, 1, 3, 0, new Color(0, 0, 0, 26));
    public static BoxShadow Md  => new(0, 4, 6, -1, new Color(0, 0, 0, 26));
    public static BoxShadow Lg  => new(0, 10, 15, -3, new Color(0, 0, 0, 26));
    public static BoxShadow Xl  => new(0, 20, 25, -5, new Color(0, 0, 0, 26));

    // Tailwind shadow-xs includes an inset highlight (v4):
    // shadow-xs = 0 1px 2px rgba(0,0,0,0.05), inset 0 1px 0 rgba(255,255,255,0.05)
    public static BoxShadow InsetHighlight =>
        new(0, 1, 0, 0, new Color(255, 255, 255, 13), Inset: true);

    // Tailwind compound shadows (static arrays — shared, zero allocation)
    private static readonly BoxShadow[] _shadowSm = [new(0, 1, 2, 0, new Color(0, 0, 0, 13))];
    private static readonly BoxShadow[] _shadowMd = [
        new(0, 4, 6, -1, new Color(0, 0, 0, 26)),
        new(0, 2, 4, -2, new Color(0, 0, 0, 13))
    ];
    private static readonly BoxShadow[] _shadowXsInset = [
        new(0, 1, 2, 0, new Color(0, 0, 0, 13)),
        new(0, 1, 0, 0, new Color(255, 255, 255, 13), Inset: true)
    ];

    public static ReadOnlyMemory<BoxShadow> ShadowSm => _shadowSm;
    public static ReadOnlyMemory<BoxShadow> ShadowMd => _shadowMd;
    public static ReadOnlyMemory<BoxShadow> ShadowXsInset => _shadowXsInset;  // Tailwind shadow-xs
}
```

> **Prerequisite:** `Color` struct needs a `WithAlpha(byte alpha)` method:
> ```csharp
> public Color WithAlpha(byte alpha) => new(R, G, B, alpha);
> ```

### 3.4 FocusRing

```csharp
/// <summary>
/// CSS focus-visible ring — rendered as outer box-shadow, no layout impact.
/// shadcn v4: focus-visible:ring-[3px] ring-ring/50
/// </summary>
public readonly record struct FocusRing(Color Color, float Width = 3f, float Offset = 2f)
{
    public static FocusRing Default(ThemeTokens tokens) =>
        new(tokens.Primary.Base.WithAlpha(128), 3f, 2f);
}
```

### 3.5 TransitionEngine

```csharp
/// <summary>
/// Interpolates BoxStyle properties over 150ms with cubic-bezier easing.
/// Driven by the shared FrameScheduler.
/// </summary>
internal class TransitionEngine
{
    private BoxStyle _from;
    private BoxStyle _to;
    private float _progress;      // 0..1
    private float _duration;      // ms, default 150

    public BoxStyle Current { get; private set; }
    public bool IsAnimating => _progress < 1f;

    public void Start(BoxStyle from, BoxStyle to, float durationMs = 150f);
    public void Tick(float deltaMs); // advances _progress, lerps Current

    // Interpolated properties: Background, BorderColor, Shadow.Color, Opacity
    // Non-interpolated (instant): Radius, BorderWidth, ClipChildren, FocusRing
}
```

### 3.6 FrameScheduler

```csharp
/// <summary>
/// Single per-Window timer (16ms ≈ 60fps) that drives all active TransitionEngines.
/// Avoids per-control timer proliferation.
/// </summary>
internal class FrameScheduler
{
    private const int TimerId = 100;          // reserved; existing controls use 1, 50, 60
    private const int FrameIntervalMs = 16;   // ~60fps

    private readonly HashSet<Control> _activeTransitions = [];

    public void Register(Control control);    // adds to tick list, starts timer if needed
    public void Unregister(Control control);  // removes, stops timer when empty

    // On tick: foreach control → control.TransitionEngine.Tick(16ms) → Invalidate()
}
```

---

## 4. IDrawingContext Extensions

### New methods required:

```csharp
/// <summary>Push an opacity layer. All subsequent drawing is composited at the given opacity.</summary>
void PushOpacity(float opacity);

/// <summary>Pop the opacity layer pushed by PushOpacity.</summary>
void PopOpacity();

/// <summary>
/// Draw a box shadow with Gaussian blur. The shadow shape matches the element's border-radius.
/// D2D: uses ID2D1Effect (GaussianBlur) on a temporary bitmap.
/// GDI+: approximates with concentric semi-transparent rounded rects.
/// </summary>
void DrawBoxShadow(float x, float y, float w, float h, CornerRadius radius, BoxShadow shadow);
```

### D2D Implementation Notes

**PushOpacity / PopOpacity:**
- Use `ID2D1RenderTarget.CreateLayer()` + `PushLayer()` with `D2D1_LAYER_PARAMETERS.opacity`
- Track layer stack alongside clip stack in `_stateStack`

**DrawBoxShadow (Gaussian blur):**

> **D2D 1.1 requirement:** `ID2D1Effect` and `DrawImage` are only available on
> `ID2D1DeviceContext`, not the base `ID2D1HwndRenderTarget`. The current codebase
> creates an `ID2D1HwndRenderTarget`. To enable effects:
> - Create `ID3D11Device` + `IDXGIDevice` → `ID2D1Device` → `ID2D1DeviceContext`
> - Use `ID2D1DeviceContext.CreateBitmapFromDxgiSurface` for the swap chain bitmap
> - Or: `QueryInterface` the existing `ID2D1HwndRenderTarget` for `ID2D1DeviceContext`
>   (works on Windows 8+ / Platform Update for Win7, which is the NativeAOT baseline)
>
> This upgrade from `ID2D1HwndRenderTarget` → `ID2D1DeviceContext` is a Phase 1 prerequisite.

1. `QueryInterface` the `ID2D1HwndRenderTarget` for `ID2D1DeviceContext`
2. Create `ID2D1BitmapRenderTarget` (compatible) sized to `(w + 2*spread + 4*blur, h + 2*spread + 4*blur)`
3. `BeginDraw()` on temp target, fill rounded-rect with shadow `Color`
4. Create `ID2D1Effect` (CLSID_D2D1GaussianBlur), set `D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION` = `BlurRadius / 2`
5. `_deviceContext.DrawImage(blurEffect, offset)` — composites blurred bitmap at `(OffsetX, OffsetY)` behind element
6. Cache the temp bitmap per shadow preset to avoid per-frame allocation

**Inset shadows:**
- Inset shadows are painted *after* the background (Step 2.5) and *before* the border (Step 3)
- Rendered by filling the shadow color inside the element, masked to the shadow spread area
- D2D: create a geometry that is the element shape minus the inset shape, fill with shadow color, then blur
- Used for Tailwind `shadow-xs` inset highlight on Buttons and Inputs

**GDI+ Fallback:**
- Outer shadows: approximate with 5 concentric `FillRoundedRect` calls at expanding size and decreasing alpha
- Uses `alpha_step = shadow.Color.A / 5` per layer
- Inset shadows: approximate with 3 concentric inset `FillRoundedRect` calls at decreasing size and alpha

### SetClipPath Fix (D2D Geometry Clipping)

The existing `SetClipPath` degrades to bounding-box in D2D. This must be fixed:
- Use `ID2D1RenderTarget.CreateLayer()` + `PushLayer()` with `D2D1_LAYER_PARAMETERS.geometricMask` set to the path geometry
- Track geometry layers separately in `_stateStack` (distinguish rect clips from geometry clips from opacity layers)

---

## 5. Control Migration Pattern

### Before (current Button.OnPaint):

```csharp
protected override void OnPaint(PaintEventArgs e)
{
    var (bg, fg, border) = GetColors();
    var radius = Tokens.RadiusMd;
    // Background
    if (border.HasValue && bg.A > 0)
        e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius, bg, border.Value);
    else if (bg.A > 0)
        e.Context.FillRoundedRect(0, 0, w, h, radius, bg);
    else if (border.HasValue)
        e.Context.DrawRoundedRect(0, 0, w, h, radius, border.Value);
    // Text
    Renderer.DrawText(e.Context, Text, fg, ...);
    // Focus ring
    if (IsFocused)
        e.Context.DrawRoundedRect(1, 1, w-2, h-2, radius-1, Tokens.Primary.Base, 2f);
}
```

### After (migrated):

```csharp
protected override BoxStyle ComputeBoxStyle()
{
    var (bg, _, border) = GetColors();
    return new BoxStyle
    {
        Background = bg.A > 0 ? bg : null,
        BorderColor = border,
        BorderWidth = 1f,
        Radius = new CornerRadius(Tokens.RadiusMd),
        Shadows = Variant == ButtonVariant.Primary ? BoxShadow.ShadowSm : [],
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };
}

protected override void OnPaintContent(IDrawingContext ctx, Rectangle area)
{
    var (_, fg, _) = GetColors();
    if (!string.IsNullOrEmpty(Text))
        Renderer.DrawText(ctx, Text, fg, area, Tokens.FontSizeMd, Tokens.FontWeightMedium,
            hAlign: 1, vAlign: 1);
}
```

### Migration for each control category:

| Category | ComputeBoxStyle provides | OnPaintContent paints |
|----------|-------------------------|----------------------|
| **Button** | bg, border, radius, shadow-xs, focus ring | text + icon |
| **Card/Panel** | bg (Surface1), border, radius, shadow-sm | nothing (children only) |
| **TextBox** | bg, border, radius, focus ring | EDIT child + placeholder text |
| **CheckBox** | nothing (indicator IS content) | indicator box + checkmark + label |
| **RadioButton** | nothing (indicator IS content) | circle + dot + label |
| **ComboBox trigger** | bg (Surface1), border, radius | text + chevron |
| **ComboBox popup** | bg (Surface1), border, radius, shadow-md | items (clipped by auto-clip) |
| **ListBox** | bg, border, focus ring | items with selection highlights |
| **DataGrid** | bg, border, focus ring | header + rows + cells |
| **TabControl** | bg (Surface1) | tab strip + active indicator |
| **Slider** | nothing | track + fill + thumb |
| **ProgressBar** | nothing | track + fill (clipped) |
| **ToggleSwitch** | nothing | track + thumb + label |
| **Toast** | bg (Surface1), border, radius, shadow-lg | stripe + icon + text |
| **MenuPopup** | bg (Surface1), border, radius, shadow-md | items (clipped by auto-clip) |

---

## 6. Animated State Transitions

### Transition properties (interpolated):

| Property | Interpolation | Example |
|----------|--------------|---------|
| `Background` | Color LERP (per-channel) | rest→hover: Surface1→Surface2 |
| `BorderColor` | Color LERP | rest→focus: Border→Primary.Base |
| `Shadow[].Color` | Alpha LERP | hover: shadow alpha 0→26 |
| `Opacity` | Float LERP | enabled→disabled: 1.0→0.5 |

### Non-interpolated (instant):

| Property | Reason |
|----------|--------|
| `Radius` | Geometry change; animate would require path interpolation |
| `BorderWidth` | Layout-affecting; instant change is expected |
| `ClipChildren` | Boolean flag |
| `FocusRing` | Presence is binary; ring color can transition |

### Easing function:

```
cubic-bezier(0.4, 0, 0.2, 1)  — CSS "ease-out" (Tailwind default)
Duration: 150ms
```

### Control integration:

```csharp
// In Control base class:
private TransitionEngine? _transition;
private BoxStyle _currentBoxStyle = BoxStyle.Default;

internal BoxStyle CurrentBoxStyle => _transition?.IsAnimating == true
    ? _transition.Current
    : _currentBoxStyle;

protected void InvalidateBoxStyle()
{
    var target = ComputeBoxStyle();
    if (_currentBoxStyle != target)
    {
        _transition ??= new TransitionEngine();
        _transition.Start(_currentBoxStyle, target);
        OwnerWindow?.FrameScheduler.Register(this);
        _currentBoxStyle = target;
    }
}

// Called from OnMouseEnter, OnMouseLeave, OnGotFocus, OnLostFocus, etc:
protected override void OnMouseEnter()
{
    base.OnMouseEnter();
    InvalidateBoxStyle();
}
```

---

## 7. Implementation Phases

### Phase 1: Core Infrastructure
- Upgrade D2D render target: `ID2D1HwndRenderTarget` → `ID2D1DeviceContext` (via `QueryInterface`)
  - Required for `ID2D1Effect` (Gaussian blur), `DrawImage`, and opacity layers
  - Add `ID2D1DeviceContext` COM interface declaration with `[GeneratedComInterface]`
- `BoxStyle`, `CornerRadius`, `BoxShadow`, `FocusRing` types
- `Color.WithAlpha(byte)` and `Color.Lerp(Color, Color, float)` methods
- `IDrawingContext.PushOpacity/PopOpacity` (D2D layer-based + GDI+ fallback)
- `IDrawingContext.DrawBoxShadow` (D2D effect-based + GDI+ multi-layer approximation)
- Fix `Direct2DDrawingContext.SetClipPath` to use `PushLayer` with geometry mask
- `CornerRadius` support in `IPathBuilder.AddRoundedRect` (per-corner)

### Phase 2: Renderer Rewrite
- `VisualTreeRenderer.RenderNode` follows the 7-step CSS pipeline
- `Control.ComputeBoxStyle()` virtual method + `CurrentBoxStyle` property
- `Control.OnPaintContent()` virtual method (defaults to calling `OnPaint` for backward compat)
- Backward compatibility: `OnPaintContent` default impl calls legacy `OnPaint`. Controls migrated to the new model override `ComputeBoxStyle()` + `OnPaintContent()` and set a flag `UsesBoxModel = true` so the renderer skips legacy `OnPaint`. Unmigrated controls continue to work via the legacy path until migrated.

### Phase 3: Control Migration (batch 1 — containers + simple controls)
- Card, Panel, Window → `ComputeBoxStyle` + empty `OnPaintContent`
- Button, Label, Icon, Divider, SpacerControl → migrate
- Remove all per-control bg/border/shadow/focus-ring paint code

### Phase 4: Control Migration (batch 2 — form controls)
- TextBox, CheckBox, RadioButton, ToggleSwitch, Slider, ProgressBar
- ComboBox (trigger + popup), DatePicker (trigger + popup)

### Phase 5: Control Migration (batch 3 — complex controls)
- ListBox, DataGrid, TreeView, TabControl
- Menu, MenuPopup, ContextMenu, ToolBar, StatusBar
- Toast, Animate, ScrollViewer, SegmentedControl

### Phase 6: Animated Transitions
- `TransitionEngine` + `FrameScheduler`
- `Color.Lerp`, `BoxStyle` interpolation
- Wire `InvalidateBoxStyle()` into all state-change handlers
- Easing function (`CubicBezierEase`)

---

## 8. Testing Strategy

### Unit tests (no HWND needed):
- `BoxStyle` equality and default values
- `CornerRadius.Inner()` computation
- `BoxShadow` preset values
- `TransitionEngine.Tick()` interpolation correctness
- `Color.Lerp` channel interpolation
- `FrameScheduler` registration/unregistration

### Integration tests (visual node mode):
- Panel with `BoxStyle.Background` renders fill at correct bounds
- Card with `CornerRadius` clips children to rounded shape
- Button `ComputeBoxStyle` returns correct style per variant × state
- Disabled control renders at 50% opacity
- Nested containers apply cumulative clip

### Visual validation (demo app):
- Side-by-side comparison with shadcn reference screenshots
- All 5 button variants × 4 states (rest, hover, press, disabled)
- Card with shadow-sm visible against dark/light backgrounds
- Focus ring visible on all interactive controls via Tab navigation
- Smooth 150ms color transition on hover enter/leave
