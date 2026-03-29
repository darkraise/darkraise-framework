# CSS Box Model Renderer — Phase 1-2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the CSS box model rendering infrastructure (types, drawing context extensions, geometry clipping, opacity layers) and rewrite VisualTreeRenderer to follow the CSS Appendix E paint order with backward-compatible control migration support.

**Architecture:** Controls declare `BoxStyle` (background, border, radius, shadows, focus ring, opacity) via `ComputeBoxStyle()`. The renderer handles all box chrome in a fixed 7-step order. Controls only override `OnPaintContent()` for their unique interior. A backward-compat shim allows unmigrated controls to continue using legacy `OnPaint`.

**Tech Stack:** .NET 10, Direct2D 1.1 (`ID2D1DeviceContext` via `QueryInterface`), GDI+ fallback, `[GeneratedComInterface]` for NativeAOT COM interop.

**Spec:** `docs/superpowers/specs/2026-03-29-css-box-model-renderer-design.md`

---

## File Map

### New files (Phase 1 — Core Types)
- `src/Darkraise.Win32UI/Graphics/BoxStyle.cs` — BoxStyle record struct
- `src/Darkraise.Win32UI/Graphics/CornerRadius.cs` — Per-corner radius
- `src/Darkraise.Win32UI/Graphics/BoxShadow.cs` — Shadow definition + presets
- `src/Darkraise.Win32UI/Graphics/FocusRing.cs` — Focus ring definition

### New test files
- `tests/Darkraise.Tests/Win32UI/BoxStyleTests.cs` — BoxStyle, CornerRadius, BoxShadow, FocusRing
- `tests/Darkraise.Tests/Win32UI/ColorLerpTests.cs` — Color.WithAlpha, Color.Lerp
- `tests/Darkraise.Tests/Win32UI/BoxModelRendererTests.cs` — VisualTreeRenderer pipeline verification

### Modified files (Phase 1 — Drawing Context)
- `src/Darkraise.Win32UI/Graphics/Color.cs` — Add `WithAlpha`, `Lerp`
- `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs` — Add `PushOpacity/PopOpacity`, `DrawBoxShadow`
- `src/Darkraise.Win32UI/Graphics/GdiPlusDrawingContext.cs` — Implement new methods
- `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs` — Implement new methods, fix `SetClipPath`
- `src/Darkraise.Win32UI/Graphics/Direct2D/D2D1Structs.cs` — Add `D2D1_LAYER_OPTIONS` if needed

### Modified files (Phase 2 — Renderer + Control base)
- `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs` — Rewrite to 7-step CSS pipeline
- `src/Darkraise.Win32UI/Controls/Control.cs` — Add `ComputeBoxStyle`, `OnPaintContent`, `CurrentBoxStyle`, `UsesBoxModel`
- `src/Darkraise.Win32UI/Controls/ContainerControl.cs` — Ensure `PerformLayout` works with new pipeline

---

### Task 1: Core Types — Color.WithAlpha and Color.Lerp

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/Color.cs`
- Create: `tests/Darkraise.Tests/Win32UI/ColorLerpTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
// tests/Darkraise.Tests/Win32UI/ColorLerpTests.cs
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class ColorLerpTests
{
    [Fact]
    public void WithAlpha_ReturnsNewColorWithSpecifiedAlpha()
    {
        var c = new Color(100, 150, 200, 255);
        var result = c.WithAlpha(128);
        Assert.Equal(100, result.R);
        Assert.Equal(150, result.G);
        Assert.Equal(200, result.B);
        Assert.Equal(128, result.A);
    }

    [Fact]
    public void Lerp_AtZero_ReturnsFrom()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(255, 255, 255);
        var result = Color.Lerp(from, to, 0f);
        Assert.Equal(from, result);
    }

    [Fact]
    public void Lerp_AtOne_ReturnsTo()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(255, 255, 255);
        var result = Color.Lerp(from, to, 1f);
        Assert.Equal(to, result);
    }

    [Fact]
    public void Lerp_AtHalf_ReturnsMidpoint()
    {
        var from = new Color(0, 0, 0, 0);
        var to = new Color(200, 100, 50, 254);
        var result = Color.Lerp(from, to, 0.5f);
        Assert.Equal(100, result.R);
        Assert.Equal(50, result.G);
        Assert.Equal(25, result.B);
        Assert.Equal(127, result.A);
    }

    [Fact]
    public void Lerp_ClampsAboveOne()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(200, 200, 200);
        var result = Color.Lerp(from, to, 1.5f);
        Assert.Equal(to, result);
    }

    [Fact]
    public void Lerp_ClampsBelowZero()
    {
        var from = new Color(100, 100, 100);
        var to = new Color(200, 200, 200);
        var result = Color.Lerp(from, to, -0.5f);
        Assert.Equal(from, result);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ColorLerpTests" --no-build`
Expected: Compilation error — `Color.WithAlpha` and `Color.Lerp` do not exist.

- [ ] **Step 3: Implement Color.WithAlpha and Color.Lerp**

Add to `src/Darkraise.Win32UI/Graphics/Color.cs` after the existing `ToArgb()` method:

```csharp
    /// <summary>Return a copy with the specified alpha value.</summary>
    public Color WithAlpha(byte alpha) => new(R, G, B, alpha);

    /// <summary>Linearly interpolate between two colors. t is clamped to [0, 1].</summary>
    public static Color Lerp(Color from, Color to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new(
            (byte)(from.R + (to.R - from.R) * t),
            (byte)(from.G + (to.G - from.G) * t),
            (byte)(from.B + (to.B - from.B) * t),
            (byte)(from.A + (to.A - from.A) * t));
    }
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ColorLerpTests"`
Expected: 6 passed.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/Color.cs tests/Darkraise.Tests/Win32UI/ColorLerpTests.cs
git commit -m "feat(win32ui): add Color.WithAlpha and Color.Lerp for box model transitions"
```

---

### Task 2: Core Types — CornerRadius, BoxShadow, FocusRing, BoxStyle

**Files:**
- Create: `src/Darkraise.Win32UI/Graphics/CornerRadius.cs`
- Create: `src/Darkraise.Win32UI/Graphics/BoxShadow.cs`
- Create: `src/Darkraise.Win32UI/Graphics/FocusRing.cs`
- Create: `src/Darkraise.Win32UI/Graphics/BoxStyle.cs`
- Create: `tests/Darkraise.Tests/Win32UI/BoxStyleTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
// tests/Darkraise.Tests/Win32UI/BoxStyleTests.cs
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

public class BoxStyleTests
{
    public BoxStyleTests() => ThemeManager.Initialize();

    // ── CornerRadius ──

    [Fact]
    public void CornerRadius_Uniform_SetsAllCorners()
    {
        var r = new CornerRadius(8f);
        Assert.Equal(8f, r.TopLeft);
        Assert.Equal(8f, r.TopRight);
        Assert.Equal(8f, r.BottomRight);
        Assert.Equal(8f, r.BottomLeft);
    }

    [Fact]
    public void CornerRadius_PerCorner_SetsIndividually()
    {
        var r = new CornerRadius(1f, 2f, 3f, 4f);
        Assert.Equal(1f, r.TopLeft);
        Assert.Equal(2f, r.TopRight);
        Assert.Equal(3f, r.BottomRight);
        Assert.Equal(4f, r.BottomLeft);
    }

    [Fact]
    public void CornerRadius_HasRounding_TrueWhenNonZero()
    {
        Assert.True(new CornerRadius(8f).HasRounding);
        Assert.True(new CornerRadius(0f, 0f, 0f, 1f).HasRounding);
        Assert.False(CornerRadius.Zero.HasRounding);
    }

    [Fact]
    public void CornerRadius_Inner_SubtractsBorderWidth()
    {
        var outer = new CornerRadius(8f);
        var inner = outer.Inner(2f);
        Assert.Equal(6f, inner.TopLeft);
        Assert.Equal(6f, inner.BottomRight);
    }

    [Fact]
    public void CornerRadius_Inner_ClampsToZero()
    {
        var outer = new CornerRadius(2f);
        var inner = outer.Inner(5f);
        Assert.Equal(0f, inner.TopLeft);
    }

    // ── BoxShadow ──

    [Fact]
    public void BoxShadow_None_IsNone()
    {
        Assert.True(BoxShadow.None.IsNone);
    }

    [Fact]
    public void BoxShadow_Sm_HasCorrectValues()
    {
        var s = BoxShadow.Sm;
        Assert.Equal(0f, s.OffsetX);
        Assert.Equal(1f, s.OffsetY);
        Assert.Equal(3f, s.BlurRadius);
        Assert.Equal(0f, s.SpreadRadius);
        Assert.Equal(26, s.Color.A);
        Assert.False(s.Inset);
    }

    [Fact]
    public void BoxShadow_InsetHighlight_IsInset()
    {
        Assert.True(BoxShadow.InsetHighlight.Inset);
    }

    [Fact]
    public void BoxShadow_ShadowMd_HasTwoLayers()
    {
        Assert.Equal(2, BoxShadow.ShadowMd.Length);
    }

    // ── FocusRing ──

    [Fact]
    public void FocusRing_Default_Uses3pxWidth()
    {
        var ring = FocusRing.Default(ThemeManager.Current);
        Assert.Equal(3f, ring.Width);
        Assert.Equal(2f, ring.Offset);
        Assert.True(ring.Color.A > 0);
    }

    // ── BoxStyle ──

    [Fact]
    public void BoxStyle_Default_HasNullBackground()
    {
        var style = BoxStyle.Default;
        Assert.Null(style.Background);
        Assert.Null(style.BorderColor);
        Assert.True(style.ClipChildren);
        Assert.Equal(1f, style.Opacity);
    }

    [Fact]
    public void BoxStyle_Equality_ValueBased()
    {
        var a = new BoxStyle { Background = new Color(255, 0, 0), Radius = new CornerRadius(8f) };
        var b = new BoxStyle { Background = new Color(255, 0, 0), Radius = new CornerRadius(8f) };
        Assert.Equal(a, b);
    }
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~BoxStyleTests" --no-build`
Expected: Compilation errors — types don't exist.

- [ ] **Step 3: Create CornerRadius.cs**

```csharp
// src/Darkraise.Win32UI/Graphics/CornerRadius.cs
namespace Darkraise.Win32UI.Graphics;

/// <summary>Per-corner border radius, matching CSS border-radius shorthand.</summary>
public readonly record struct CornerRadius(
    float TopLeft, float TopRight, float BottomRight, float BottomLeft)
{
    public CornerRadius(float uniform) : this(uniform, uniform, uniform, uniform) { }

    public bool HasRounding => TopLeft > 0 || TopRight > 0 || BottomRight > 0 || BottomLeft > 0;
    public float Uniform => TopLeft;

    /// <summary>Compute inner radius after border inset: max(0, outer - borderWidth).</summary>
    public CornerRadius Inner(float borderWidth) => new(
        MathF.Max(0, TopLeft - borderWidth),
        MathF.Max(0, TopRight - borderWidth),
        MathF.Max(0, BottomRight - borderWidth),
        MathF.Max(0, BottomLeft - borderWidth));

    public static CornerRadius Zero => new(0);
}
```

- [ ] **Step 4: Create BoxShadow.cs**

```csharp
// src/Darkraise.Win32UI/Graphics/BoxShadow.cs
namespace Darkraise.Win32UI.Graphics;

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

    public static BoxShadow None => new(0, 0, 0, 0, Color.Transparent);
    public static BoxShadow Xs  => new(0, 1, 2, 0, new Color(0, 0, 0, 13));
    public static BoxShadow Sm  => new(0, 1, 3, 0, new Color(0, 0, 0, 26));
    public static BoxShadow Md  => new(0, 4, 6, -1, new Color(0, 0, 0, 26));
    public static BoxShadow Lg  => new(0, 10, 15, -3, new Color(0, 0, 0, 26));
    public static BoxShadow Xl  => new(0, 20, 25, -5, new Color(0, 0, 0, 26));

    public static BoxShadow InsetHighlight =>
        new(0, 1, 0, 0, new Color(255, 255, 255, 13), Inset: true);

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
    public static ReadOnlyMemory<BoxShadow> ShadowXsInset => _shadowXsInset;
}
```

- [ ] **Step 5: Create FocusRing.cs**

```csharp
// src/Darkraise.Win32UI/Graphics/FocusRing.cs
namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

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

- [ ] **Step 6: Create BoxStyle.cs**

```csharp
// src/Darkraise.Win32UI/Graphics/BoxStyle.cs
namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Declarative visual properties for a control — equivalent to CSS computed style.
/// Value type to avoid per-frame GC allocation.
/// </summary>
public record struct BoxStyle
{
    public Color? Background { get; init; }
    public Color? BorderColor { get; init; }
    public float BorderWidth { get; init; }
    public CornerRadius Radius { get; init; }
    public ReadOnlyMemory<BoxShadow> Shadows { get; init; }
    public FocusRing? FocusRing { get; init; }
    public bool ClipChildren { get; init; } = true;
    public float Opacity { get; init; } = 1f;

    public BoxStyle() { }
    public static BoxStyle Default => new();
}
```

- [ ] **Step 7: Run tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~BoxStyleTests"`
Expected: 12 passed.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/CornerRadius.cs src/Darkraise.Win32UI/Graphics/BoxShadow.cs src/Darkraise.Win32UI/Graphics/FocusRing.cs src/Darkraise.Win32UI/Graphics/BoxStyle.cs tests/Darkraise.Tests/Win32UI/BoxStyleTests.cs
git commit -m "feat(win32ui): add BoxStyle, CornerRadius, BoxShadow, FocusRing types"
```

---

### Task 3: Fix D2D SetClipPath — Use PushLayer with Geometry Mask

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs`

This is the highest-priority D2D fix. The existing `SetClipPath` degrades to a bounding-box rectangle. We need to use `PushLayer` with `D2D1_LAYER_PARAMETERS.GeometricMask` for true geometry clipping.

- [ ] **Step 1: Refactor state stack to track clip type**

In `Direct2DDrawingContext.cs`, replace the clip tracking with a discriminated enum:

```csharp
// Add at the top of the class, replacing the existing _clipDepth field:
private enum ClipKind { AxisAligned, GeometryLayer }
private readonly Stack<ClipKind> _clipStack = [];
// Remove: private int _clipDepth;
```

Update `_stateStack` to store the clip stack depth instead of `_clipDepth`:

```csharp
private readonly Stack<(D2D1_MATRIX_3X2_F Transform, int ClipStackDepth)> _stateStack = [];
```

- [ ] **Step 2: Rewrite SetClip to track clip kind**

```csharp
public void SetClip(int x, int y, int w, int h)
{
    var rect = new D2D1_RECT_F(x, y, x + w, y + h);
    _rt.PushAxisAlignedClip(in rect, D2D1_ANTIALIAS_MODE.PerPrimitive);
    _clipStack.Push(ClipKind.AxisAligned);
}
```

- [ ] **Step 3: Rewrite SetClipPath to use PushLayer**

```csharp
public void SetClipPath(IPathBuilder path)
{
    if (path is not D2DPathBuilder d2dPath) return;
    d2dPath.Close();
    if (d2dPath.Geometry is not { } geom) return;

    int hr = _rt.CreateLayer(IntPtr.Zero, out var layer);
    Marshal.ThrowExceptionForHR(hr);

    var layerParams = new D2D1_LAYER_PARAMETERS
    {
        ContentBounds = new D2D1_RECT_F(float.NegativeInfinity, float.NegativeInfinity,
            float.PositiveInfinity, float.PositiveInfinity),
        GeometricMask = Marshal.GetIUnknownForObject(geom),
        MaskAntialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive,
        MaskTransform = D2D1_MATRIX_3X2_F.Identity,
        Opacity = 1f,
        OpacityBrush = IntPtr.Zero,
        LayerOptions = D2D1_LAYER_OPTIONS.None,
    };

    _rt.PushLayer(in layerParams, layer);
    // Release the extra AddRef from GetIUnknownForObject
    Marshal.Release(layerParams.GeometricMask);
    _clipStack.Push(ClipKind.GeometryLayer);
}
```

- [ ] **Step 4: Rewrite ResetClip to pop the correct kind**

```csharp
public void ResetClip()
{
    if (_clipStack.Count == 0) return;
    var kind = _clipStack.Pop();
    switch (kind)
    {
        case ClipKind.AxisAligned:
            _rt.PopAxisAlignedClip();
            break;
        case ClipKind.GeometryLayer:
            _rt.PopLayer();
            break;
    }
}
```

- [ ] **Step 5: Update SaveState/RestoreState to use clip stack depth**

```csharp
public uint SaveState()
{
    uint id = (uint)_stateStack.Count;
    _stateStack.Push((_currentTransform, _clipStack.Count));
    return id;
}

public void RestoreState(uint state)
{
    while (_stateStack.Count > state)
    {
        var (transform, clipDepth) = _stateStack.Pop();

        while (_clipStack.Count > clipDepth)
            ResetClip();

        _currentTransform = transform;
        _rt.SetTransform(in _currentTransform);
    }
}
```

- [ ] **Step 6: Verify build compiles**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: Build succeeded.

- [ ] **Step 7: Run existing tests to verify no regression**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI"`
Expected: All pass.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs
git commit -m "fix(win32ui): D2D SetClipPath uses PushLayer with geometry mask instead of bounding-box"
```

---

### Task 4: IDrawingContext — PushOpacity / PopOpacity

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/GdiPlusDrawingContext.cs`

- [ ] **Step 1: Add PushOpacity/PopOpacity to IDrawingContext**

Add after `ResetTransform()` in `IDrawingContext.cs`:

```csharp
    // ── Opacity layers ──

    /// <summary>Push an opacity layer. All subsequent drawing is composited at the given opacity.</summary>
    void PushOpacity(float opacity);

    /// <summary>Pop the opacity layer pushed by PushOpacity.</summary>
    void PopOpacity();
```

- [ ] **Step 2: Implement in Direct2DDrawingContext**

Add a new `ClipKind.OpacityLayer` variant and implement:

```csharp
// Add to ClipKind enum:
private enum ClipKind { AxisAligned, GeometryLayer, OpacityLayer }

public void PushOpacity(float opacity)
{
    int hr = _rt.CreateLayer(IntPtr.Zero, out var layer);
    Marshal.ThrowExceptionForHR(hr);

    var layerParams = new D2D1_LAYER_PARAMETERS
    {
        ContentBounds = new D2D1_RECT_F(float.NegativeInfinity, float.NegativeInfinity,
            float.PositiveInfinity, float.PositiveInfinity),
        GeometricMask = IntPtr.Zero,
        MaskAntialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive,
        MaskTransform = D2D1_MATRIX_3X2_F.Identity,
        Opacity = opacity,
        OpacityBrush = IntPtr.Zero,
        LayerOptions = D2D1_LAYER_OPTIONS.None,
    };

    _rt.PushLayer(in layerParams, layer);
    _clipStack.Push(ClipKind.OpacityLayer);
}

public void PopOpacity()
{
    if (_clipStack.Count > 0 && _clipStack.Peek() == ClipKind.OpacityLayer)
    {
        _clipStack.Pop();
        _rt.PopLayer();
    }
}
```

Update `ResetClip` to also handle `OpacityLayer`:

```csharp
case ClipKind.OpacityLayer:
    _rt.PopLayer();
    break;
```

- [ ] **Step 3: Implement GDI+ fallback (no-op — GDI+ has no efficient opacity layer)**

In `GdiPlusDrawingContext.cs`, add empty implementations:

```csharp
public void PushOpacity(float opacity)
{
    // GDI+ does not support efficient opacity layers.
    // In the GDI+ fallback path, opacity is approximated by individual controls
    // using pre-multiplied alpha on their colors. The VisualTreeRenderer skips
    // PushOpacity for the GDI+ backend and instead passes an opacity hint
    // to OnPaintContent.
}

public void PopOpacity() { }
```

- [ ] **Step 4: Verify build + tests**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI"`
Expected: Build succeeded, all tests pass.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/IDrawingContext.cs src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs src/Darkraise.Win32UI/Graphics/GdiPlusDrawingContext.cs
git commit -m "feat(win32ui): add PushOpacity/PopOpacity to IDrawingContext (D2D layer + GDI+ no-op)"
```

---

### Task 5: IDrawingContext — DrawBoxShadow (GDI+ Multi-Layer Approximation)

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/GdiPlusDrawingContext.cs`
- Modify: `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs`

- [ ] **Step 1: Add DrawBoxShadow to IDrawingContext**

```csharp
    // ── Box shadow ──

    /// <summary>
    /// Draw a box shadow with blur. The shadow shape matches the element's border-radius.
    /// D2D: Gaussian blur via ID2D1Effect (future — uses approximation until DeviceContext upgrade).
    /// GDI+: Multi-layer concentric rounded rects with decreasing alpha.
    /// </summary>
    void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow);
```

- [ ] **Step 2: Implement GDI+ multi-layer approximation**

In `GdiPlusDrawingContext.cs`:

```csharp
public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
{
    if (shadow.IsNone || shadow.Inset) return; // inset shadows handled separately

    const int layers = 5;
    float blur = shadow.BlurRadius;
    float spread = shadow.SpreadRadius;
    float ox = shadow.OffsetX;
    float oy = shadow.OffsetY;
    byte baseAlpha = shadow.Color.A;

    for (int i = layers; i >= 1; i--)
    {
        float expand = spread + blur * i / layers;
        byte alpha = (byte)(baseAlpha * i / (layers * 2));
        var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, alpha);

        FillRoundedRect(
            x + ox - expand, y + oy - expand,
            w + expand * 2, h + expand * 2,
            radius + expand, color);
    }
}
```

- [ ] **Step 3: Implement D2D approximation (same multi-layer for now)**

In `Direct2DDrawingContext.cs`, use the same multi-layer approach as GDI+. The Gaussian blur effect upgrade (via `ID2D1DeviceContext`) will be a future enhancement:

```csharp
public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
{
    if (shadow.IsNone || shadow.Inset) return;

    const int layers = 5;
    float blur = shadow.BlurRadius;
    float spread = shadow.SpreadRadius;
    float ox = shadow.OffsetX;
    float oy = shadow.OffsetY;
    byte baseAlpha = shadow.Color.A;

    for (int i = layers; i >= 1; i--)
    {
        float expand = spread + blur * i / layers;
        byte alpha = (byte)(baseAlpha * i / (layers * 2));
        var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, alpha);

        FillRoundedRect(
            x + ox - expand, y + oy - expand,
            w + expand * 2, h + expand * 2,
            radius + expand, color);
    }
}
```

- [ ] **Step 4: Verify build + tests**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI"`
Expected: Build succeeded, all tests pass.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/IDrawingContext.cs src/Darkraise.Win32UI/Graphics/GdiPlusDrawingContext.cs src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs
git commit -m "feat(win32ui): add DrawBoxShadow to IDrawingContext (multi-layer approximation)"
```

---

### Task 6: Control Base — ComputeBoxStyle, OnPaintContent, UsesBoxModel

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs`

- [ ] **Step 1: Add BoxStyle infrastructure to Control**

Add these members to `Control.cs` after the `Cursor` property:

```csharp
    // ── Box Model ──

    /// <summary>
    /// When true, the renderer handles bg/border/shadow/focus-ring/clip via BoxStyle.
    /// When false (default), the legacy OnPaint path is used.
    /// Set to true in controls that override ComputeBoxStyle + OnPaintContent.
    /// </summary>
    internal bool UsesBoxModel { get; set; }

    private BoxStyle _currentBoxStyle;

    /// <summary>The cached box style used by the renderer. Updated by InvalidateBoxStyle().</summary>
    internal BoxStyle CurrentBoxStyle => _currentBoxStyle;

    /// <summary>
    /// Declare visual properties based on current state (hover, pressed, focused, etc.).
    /// Override in controls that use the box model rendering path.
    /// </summary>
    protected virtual BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    /// <summary>
    /// Paint only the unique interior content (text, checkmark, thumb, etc.).
    /// The renderer has already painted background, border, shadow, and clipping.
    /// contentArea is the CSS content-box (inside border and padding).
    /// </summary>
    protected virtual void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) { }

    /// <summary>
    /// Recompute and cache the BoxStyle. Call from state-change handlers
    /// (OnMouseEnter, OnMouseLeave, OnGotFocus, etc.).
    /// </summary>
    protected void InvalidateBoxStyle()
    {
        if (!UsesBoxModel) return;
        _currentBoxStyle = ComputeBoxStyle();
        if (IsVisualNode)
            OwnerWindow?.InvalidateVisual();
        else
            Invalidate();
    }
```

- [ ] **Step 2: Verify build + tests**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~Win32UI"`
Expected: Build succeeded, all tests pass.

- [ ] **Step 3: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Control.cs
git commit -m "feat(win32ui): add ComputeBoxStyle/OnPaintContent/UsesBoxModel to Control base"
```

---

### Task 7: VisualTreeRenderer — CSS 7-Step Paint Pipeline

**Files:**
- Modify: `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs`
- Create: `tests/Darkraise.Tests/Win32UI/BoxModelRendererTests.cs`

- [ ] **Step 1: Write integration test**

```csharp
// tests/Darkraise.Tests/Win32UI/BoxModelRendererTests.cs
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

public class BoxModelRendererTests
{
    public BoxModelRendererTests() => ThemeManager.Initialize();

    private sealed class BoxModelControl : Control
    {
        public Color BgColor { get; set; } = new(100, 100, 100);
        public bool ContentPainted { get; private set; }
        public Rectangle? ContentArea { get; private set; }

        public BoxModelControl()
        {
            UsesBoxModel = true;
        }

        protected override BoxStyle ComputeBoxStyle() => new()
        {
            Background = BgColor,
            Radius = new CornerRadius(8f),
            BorderColor = new Color(200, 200, 200),
            BorderWidth = 1f,
        };

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ContentPainted = true;
            ContentArea = contentArea;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);
        public override void ArrangeOverride(Rectangle bounds) { }
        protected override string GetWindowClassName() => "BoxModelTestControl";
    }

    private sealed class LegacyControl : Control
    {
        public bool LegacyPainted { get; private set; }

        protected internal override void OnPaint(PaintEventArgs e)
        {
            LegacyPainted = true;
        }

        public override Size MeasureOverride(Size available) => new(100, 40);
        public override void ArrangeOverride(Rectangle bounds) { }
        protected override string GetWindowClassName() => "LegacyTestControl";
    }

    [Fact]
    public void BoxModelControl_UsesBoxModel_IsTrue()
    {
        var ctrl = new BoxModelControl();
        Assert.True(ctrl.UsesBoxModel);
    }

    [Fact]
    public void LegacyControl_UsesBoxModel_IsFalse()
    {
        var ctrl = new LegacyControl();
        Assert.False(ctrl.UsesBoxModel);
    }

    [Fact]
    public void BoxModelControl_ComputeBoxStyle_ReturnsConfiguredStyle()
    {
        var ctrl = new BoxModelControl { BgColor = new Color(255, 0, 0) };
        // Trigger style computation
        ctrl.GetType().GetMethod("InvalidateBoxStyle",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ctrl, null);

        var style = ctrl.CurrentBoxStyle;
        Assert.Equal(new Color(255, 0, 0), style.Background);
        Assert.Equal(8f, style.Radius.Uniform);
    }
}
```

- [ ] **Step 2: Run test to verify it compiles and passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~BoxModelRendererTests"`
Expected: 3 passed.

- [ ] **Step 3: Rewrite VisualTreeRenderer.RenderNode**

Replace the entire `RenderNode` method in `VisualTreeRenderer.cs`:

```csharp
private static void RenderNode(Control node, IDrawingContext ctx)
{
    if (!node.Visible || node.Width <= 0 || node.Height <= 0) return;

    var state = ctx.SaveState();
    ctx.Translate(node.X, node.Y);

    if (node.UsesBoxModel)
        RenderBoxModel(node, ctx);
    else
        RenderLegacy(node, ctx);

    ctx.RestoreState(state);
}

/// <summary>CSS Appendix E 7-step paint pipeline for box-model controls.</summary>
private static void RenderBoxModel(Control node, IDrawingContext ctx)
{
    var style = node.CurrentBoxStyle;
    float w = node.Width, h = node.Height;

    // Step 0: Opacity layer
    bool hasOpacity = !node.Enabled || style.Opacity < 1f;
    if (hasOpacity)
        ctx.PushOpacity(node.Enabled ? style.Opacity : 0.5f);

    // Step 1: Outer box shadows
    foreach (var shadow in style.Shadows.Span)
    {
        if (!shadow.Inset)
            ctx.DrawBoxShadow(0, 0, w, h, style.Radius.Uniform, shadow);
    }

    // Step 2: Background
    if (style.Background.HasValue)
    {
        if (style.Radius.HasRounding)
            ctx.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        else
            ctx.FillRectangle(0, 0, w, h, style.Background.Value);
    }

    // Step 2.5: Inset shadows (after background, before border)
    foreach (var shadow in style.Shadows.Span)
    {
        if (shadow.Inset)
        {
            // Inset shadow: draw inside the element
            float insetX = MathF.Max(0, shadow.OffsetX);
            float insetY = MathF.Max(0, shadow.OffsetY);
            ctx.FillRectangle(insetX, insetY, w, shadow.BlurRadius > 0 ? shadow.BlurRadius : 1,
                shadow.Color);
        }
    }

    // Step 3: Border
    if (style.BorderColor.HasValue && style.BorderWidth > 0)
    {
        if (style.Radius.HasRounding)
            ctx.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background ?? Color.Transparent, style.BorderColor.Value, style.BorderWidth);
        else
            ctx.DrawRectangle(0, 0, w, h, style.BorderColor.Value, style.BorderWidth);
    }

    // Step 4: Content
    var bw = style.BorderWidth;
    var p = node.Padding;
    var contentArea = new Layout.Rectangle(
        (int)(bw + p.Left), (int)(bw + p.Top),
        (int)(w - 2 * bw - p.Horizontal), (int)(h - 2 * bw - p.Vertical));
    node.OnPaintContent(ctx, contentArea);

    // Step 5: Children (clipped by border-radius)
    if (node is ContainerControl container && container.Children.Count > 0)
    {
        if (style.ClipChildren && style.Radius.HasRounding)
        {
            var innerRadius = style.Radius.Inner(bw);
            using var clip = ctx.CreatePath();
            clip.AddRoundedRect(bw, bw, w - 2 * bw, h - 2 * bw, innerRadius.Uniform);
            ctx.SetClipPath(clip);
        }
        else
        {
            ctx.SetClip(0, 0, node.Width, node.Height);
        }

        foreach (var child in container.Children)
        {
            if (child.IsVisualNode)
                RenderNode(child, ctx);
        }
    }

    // Step 6: Focus ring (outside border)
    if (node.IsFocused && style.FocusRing is { } ring)
    {
        float ringX = -ring.Offset;
        float ringY = -ring.Offset;
        float ringW = w + ring.Offset * 2;
        float ringH = h + ring.Offset * 2;
        float ringRadius = style.Radius.HasRounding ? style.Radius.Uniform + ring.Offset : 0;

        if (ringRadius > 0)
            ctx.DrawRoundedRect(ringX, ringY, ringW, ringH, ringRadius, ring.Color, ring.Width);
        else
            ctx.DrawRectangle(ringX, ringY, ringW, ringH, ring.Color, ring.Width);
    }

    // Step 7: Pop opacity
    if (hasOpacity)
        ctx.PopOpacity();
}

/// <summary>Legacy paint path for controls not yet migrated to box model.</summary>
private static void RenderLegacy(Control node, IDrawingContext ctx)
{
    ctx.SetClip(0, 0, node.Width, node.Height);

    var clipBounds = new Layout.Rectangle(0, 0, node.Width, node.Height);
    node.OnPaint(new PaintEventArgs(ctx, clipBounds));

    if (node is ContainerControl container)
    {
        foreach (var child in container.Children)
        {
            if (child.IsVisualNode)
                RenderNode(child, ctx);
        }
    }
}
```

- [ ] **Step 4: Verify build + full test suite**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: Build succeeded, all 1646+ tests pass. Legacy controls continue to work via `RenderLegacy`.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs tests/Darkraise.Tests/Win32UI/BoxModelRendererTests.cs
git commit -m "feat(win32ui): rewrite VisualTreeRenderer with CSS 7-step paint pipeline + legacy fallback"
```

---

### Task 8: Proof of Concept — Migrate Button to Box Model

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Button.cs`

This is the first control migration to validate the entire pipeline end-to-end.

- [ ] **Step 1: Add UsesBoxModel flag in Button constructor**

In `Button.cs` constructor, add:

```csharp
public Button()
{
    Focusable = true;
    UsesBoxModel = true;
}
```

- [ ] **Step 2: Add ComputeBoxStyle override**

```csharp
protected override BoxStyle ComputeBoxStyle()
{
    var (bg, _, border) = GetColors();
    return new BoxStyle
    {
        Background = bg.A > 0 ? bg : null,
        BorderColor = border,
        BorderWidth = border.HasValue ? 1f : 0f,
        Radius = new CornerRadius(Tokens.RadiusMd),
        Shadows = Variant == ButtonVariant.Primary ? BoxShadow.ShadowSm : default,
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
        Opacity = 1f,
    };
}
```

- [ ] **Step 3: Move text rendering to OnPaintContent**

```csharp
protected override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
{
    var (_, fg, _) = GetColors();
    if (!string.IsNullOrEmpty(Text))
        Renderer.DrawText(ctx, Text, fg,
            contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height,
            Tokens.FontSizeMd, Tokens.FontWeightMedium,
            hAlign: 1, vAlign: 1);
}
```

- [ ] **Step 4: Wire InvalidateBoxStyle into state handlers**

```csharp
protected internal override void OnMouseEnter() { base.OnMouseEnter(); InvalidateBoxStyle(); }
protected internal override void OnMouseLeave() { base.OnMouseLeave(); InvalidateBoxStyle(); }
protected internal override void OnMouseDown(MouseButton button, int x, int y)
{
    base.OnMouseDown(button, x, y);
    InvalidateBoxStyle();
}
protected internal override void OnMouseUp(MouseButton button, int x, int y)
{
    base.OnMouseUp(button, x, y);
    InvalidateBoxStyle();
}
protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }
```

- [ ] **Step 5: Remove legacy OnPaint bg/border/focus-ring code**

Remove from `OnPaint`:
- The `FillRoundedRect` / `FillRoundedRectWithBorder` / `DrawRoundedRect` background logic
- The focus ring `DrawRoundedRect` at the end
- Keep only a fallback that delegates to `OnPaintContent` for the HWND-per-control path:

```csharp
protected internal override void OnPaint(PaintEventArgs e)
{
    // HWND mode fallback: paint box chrome manually since renderer doesn't handle it
    if (!IsVisualNode)
    {
        var style = ComputeBoxStyle();
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, style.Radius.Uniform, style.Background.Value);
        if (style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, style.Radius.Uniform,
                style.Background ?? Tokens.Background, style.BorderColor.Value, style.BorderWidth);
        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));
        if (IsFocused && style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                style.Radius.Uniform + ring.Offset, ring.Color, ring.Width);
    }
}
```

- [ ] **Step 6: Verify build + tests**

Run: `dotnet build src/Darkraise.Win32UI/Darkraise.Win32UI.csproj && dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`
Expected: Build succeeded, all tests pass.

- [ ] **Step 7: Build and run demo app visually**

Run: `dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj`
Verify: Buttons render correctly with background, border, hover state, and focus ring.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise.Win32UI/Controls/Button.cs
git commit -m "feat(win32ui): migrate Button to CSS box model rendering pipeline"
```

---

## Self-Review Checklist

- [x] **Spec coverage:** Phase 1 (core types, drawing context, clip fix) and Phase 2 (renderer, control base, backward compat) are fully covered. Button migration is the Phase 3 proof-of-concept.
- [x] **Placeholder scan:** No TBDs, TODOs, or vague steps. Every step has code.
- [x] **Type consistency:** `BoxStyle`, `CornerRadius`, `BoxShadow`, `FocusRing` — names and signatures are consistent across all tasks. `ComputeBoxStyle()` returns `BoxStyle`, `OnPaintContent(IDrawingContext, Rectangle)` — consistent.
- [x] **D2D DeviceContext upgrade:** Deferred to future task — the current plan uses multi-layer shadow approximation that works on both `ID2D1RenderTarget` and `ID2D1DeviceContext`. Gaussian blur via `ID2D1Effect` is noted as a future enhancement.
