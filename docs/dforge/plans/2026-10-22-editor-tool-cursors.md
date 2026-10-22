# Editor Tool Cursors Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dforge:subagent-driven-development for `subagent`, dforge:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give every Image Editor tool a Photoshop-style glyph cursor with modifier badges, applied the instant a modifier key changes.

**Architecture:** `Darkraise.Win32UI` gains a glyph cursor builder (`CursorGlyph`, `CustomCursor.FromGlyph`), an immediate cursor apply (`Control.ApplyCursorNow`) and a modifier-key notification (`Control.OnModifierKeysChanged`). The editor describes each tool's cursor as a `ToolCursor` value (`IToolController.CursorFor`), caches the built cursors (`ToolCursorCache`), and the canvas resolves, applies and refreshes them.

**Tech Stack:** C# / .NET 10, Win32 + Direct2D (software DC target), xUnit v3 on Microsoft Testing Platform.

**Spec:** docs/dforge/specs/2026-10-22-editor-tool-cursors-design.md

**Execution:** inline — `claude --model sonnet --effort high` — 3 of 13 tasks are heavy (Tasks 3, 4, 8, total 5) and are delegated; the rest are total 4 or less.

**Parallelism:** sequential — the spec's execution strategy: one chain, framework seams first, then the editor consumers.

**Plan review:** 2026-10-22 — dforge:judge-opus — executability 14 / coherence 18 / coverage 16 / assumptions 14 (round 1)

## Global Constraints

- Work only in the worktree `D:\Repositories\Personal\darkraise-framework-cursors` on branch `feat/editor-tool-cursors`; run every command from its root.
- `Darkraise.Win32UI` and `Darkraise.Imaging.Editor` build with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`: a new warning fails the build.
- Tests never create a real HWND (CLAUDE.md). Use the existing `*ForTest` seams and the seams this plan adds.
- `Darkraise.Win32UI.Tests` sees Win32UI internals; `Darkraise.Imaging.Editor.Tests` sees editor internals but not Win32UI internals.
- A test that initializes `ThemeManager` carries `[Collection("ThemeManager")]`.
- An override of a `protected internal` framework member: `protected internal override` in `Darkraise.Win32UI.Tests` (friend assembly), `protected override` in the editor (CS0507).
- Run tests with `bash tools/test.sh --project <core|win32ui|editor> "<filter text>" --timeout 900`; the script shuts the build server down. Never run `dotnet test` raw.
- Format every touched C# file with `csharpier format <files>` (standalone CLI, never `dotnet csharpier`).
- Comments only for a non-obvious why; file-scoped namespaces; English only.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period; one commit per task; never push.
- `System.Drawing.PointF` is used through the alias `using PointF = System.Drawing.PointF;` (no `using System.Drawing;`, which would clash with `Darkraise.Win32UI.Graphics.Color`).

## Contracts

- **C1 `CursorGlyph`** — `src/Darkraise.Win32UI/Controls/CursorGlyph.cs`, namespace `Darkraise.Win32UI.Controls`: `public readonly record struct CursorGlyph` with `public static CursorGlyph Icon(IconKind kind)`, `public static CursorGlyph Painted(CustomIconPainter painter)`, properties `IconKind Kind` and `CustomIconPainter? Painter`, and `internal void Draw(IDrawingContext ctx, float x, float y, float size, Color color)`.
- **C2 glyph cursors** — on `CustomCursor`: `public const float GlyphFraction = 0.625f`, `public const float BadgeFraction = 0.375f`, `public const int GlyphInset = 1`, `public static CustomCursor FromGlyph(CursorGlyph glyph, PointF hotspot, CursorGlyph? badge, int pixelSize)`, `public static byte[] RenderGlyphPixels(CursorGlyph glyph, CursorGlyph? badge, int pixelSize)` (premultiplied BGRA, `pixelSize²×4` bytes), `internal static (int X, int Y) GlyphHotspot(PointF hotspot, int pixelSize)`. Failures throw `InvalidOperationException`.
- **C3 cursor size** — `public static int CustomCursor.SystemSize(double dpiScale)`, `internal static int CustomCursor.SystemSizeFor(int metric, double dpiScale)`; `NativeConstants.SM_CXCURSOR = 13`.
- **C4 immediate apply** — `public void Control.ApplyCursorNow()`; `internal void Window.RefreshCursor(Control control)`; `internal Func<bool>? Window.PointerInClientForTest`.
- **C5 modifier notification** — `protected internal virtual void Control.OnModifierKeysChanged()`; `internal void Window.NoteModifierKey(uint msg, int vk, IntPtr lParam)`; `internal static bool Window.IsModifierTransition(uint msg, int vk, IntPtr lParam)`; `internal static void Window.DeliverModifierKeysChanged(Control? hovered)`; `internal static void TextBox.NoteModifierKeyFromEdit(Window? window, uint msg, nint wParam, IntPtr lParam)`.
- **C6 descriptions** — `src/Darkraise.Imaging.Editor/Tools/ToolCursor.cs`, namespace `Darkraise.Imaging.Editor.Tools`: `public readonly record struct ToolCursor(CursorGlyph Glyph, PointF Hotspot, CursorGlyph? Badge = null)` with `ToolCursor WithBadge(IconKind badge)`; `public static class ToolCursors` with fields `Cross, Move, MoveDuplicate, Lasso, PolygonLasso, Wand, Crop, PaintBucket, Eyedropper, Hand, HandGrab, ZoomIn, ZoomOut, SourcePick, BrushTip, PencilTip, EraserTip, CloneTip, HealTip`, methods `ForSelection(ToolCursor cursor, SelectionCombineMode mode)`, `TipFor(ToolId id)`, property `IReadOnlyList<ToolCursor> All`. `EditorGlyphs.PreciseCross` (`CustomIconPainter`).
- **C7 cache** — `src/Darkraise.Imaging.Editor/Tools/ToolCursorCache.cs` (thread-safe: `Get` takes a lock): `public sealed class ToolCursorCache` with `public ToolCursorCache()`, `internal ToolCursorCache(Func<ToolCursor, int, CustomCursor> build)`, `public static ToolCursorCache Shared`, `public CustomCursor? Get(ToolCursor cursor, int pixelSize)`, `internal int BuildCountForTest`, `internal IReadOnlyCollection<(ToolCursor Cursor, int Size)> FailedForTest`.
- **C8 tool member** — `IToolController`: `ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => null;`
- **C9 canvas** — `CanvasControl`: `internal ToolCursorCache CursorCache { get; set; }` (default `ToolCursorCache.Shared`), `internal Action? ApplyCursorNowForTest { get; set; }`, `internal void HandleModifierKeysChanged()`, `public SelectionModeState? SelectionModes { get; set; }`.
- **C10 painting tools** — `public bool IsTipClamped(CanvasViewState view, double dpiScale)` on `BrushToolController`, `SpotHealToolController` and `CloneToolController`; `CloneToolController` gains `public PointD? HoverPoint` and `public (PointD Center, double RadiusPx)? OutlineFor(CanvasViewState view, double dpiScale)`. `HandToolController.IsDragging`.

## Assumptions (evidence)

- Spec riskiest assumption (a 32-bit glyph cursor keeps its halo alpha when Windows draws it): unverified — Task 1 verifies it (`FromGlyph_DrawnByWindows_MatchesTheRasterizedPixels`).
- `ControlRasterizer.Render(w, h, paint, scale)` returns premultiplied BGRA or null on any failure: `src/Darkraise.Win32UI/Graphics/ControlRasterizer.cs:27-107` (read 2026-10-22).
- `HIconFactory.CreateHCursor` un-premultiplies and uses an all-zero AND mask: `src/Darkraise.Win32UI/Graphics/HIconFactory.cs:75-129`.
- The router clears its hovered control on `WM_MOUSELEAVE`: `Window.cs` WM_MOUSELEAVE case → `InputRouter.HandleMouseLeave` (`InputRouter.cs:396-417`).
- Alt reaches the window procedure as `WM_SYSKEYDOWN`/`WM_SYSKEYUP` while the app is active: `Window.cs:1510-1552`; a focused `TextBox` gets its keys on its EDIT subclass: `TextBox.cs` `EditSubclassProc`.
- Retained-mode key routing starts at `Window.cs:1424` (`if (_inputRouter is not null)` → `switch (msg)`).
- `OwnerWindow`/`FindOwnerWindow` are internal (`Control.cs:85,190`), hence the `Control`-level and static framework members.
- The selection hints already pass the strip mode: `MarqueeToolController.cs:110`, `LassoToolController.cs:105-106`, `WandToolController.cs:65`.
- The spec's "pre-build on activation" is already met: the workspace calls `canvas.RefreshCursor()` on every tool switch (`ImageEditorWorkspace.cs:1288,1327`), which builds the incoming tool's cursor.
- Options view models raise `PropertyChanged` (`ObservableObject.cs:13`); `SelectionModeState` is an `ObservableObject`.
- `CanvasControl` has no child controls, so it is itself the router's hovered control and `ApplyCursorNow`'s hover check holds for it (plan review, 2026-10-22, read of `CanvasControl.cs`).
- The spec §4 hotspots were read off each icon's path data on 2026-10-22 (`IconData.cs`: Pipette `M2 22` tip, Wand rays around (15, 9), Lasso tail `M7 22`, Spline lower node (5, 19), Crop corner (6, 6), PaintBucket drop bottom (20, 22), ZoomIn lens centre (11, 11), MousePointer2 tip `M4.037 4.688`; `EditorGlyphs.cs` CloneStamp base line y 21, Healing pad centre). Task 13's contact sheet checks them by eye.
- The finish merge: owner chose "merge into master"; the run's base is `feat/editor-tool-cursors`, so finishing merges into it and then into `master` in the primary checkout (run ruling, 2026-10-22).

## Task index

1. Glyph cursor builder
2. System cursor size
3. Apply a control's cursor now
4. Modifier-key notification in the window
5. Modifier keys from a focused text field
6. Tool cursor descriptions
7. Tool cursor cache
8. Canvas resolves described cursors
9. Canvas refreshes on modifier and option changes
10. Selection tool cursors
11. Move, hand, zoom and fixed-glyph cursors
12. Painting tool cursors
13. Contact sheet and visual check

---

### Task 1: Glyph cursor builder

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/CursorGlyph.cs`
- Modify: `src/Darkraise.Win32UI/Controls/CustomCursor.cs`
- Test: `tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs`

**Interfaces:**
- Consumes: nothing from earlier tasks.
- Produces: C1, C2.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using PointF = System.Drawing.PointF;

[Collection("ThemeManager")]
public class CursorGlyphTests
{
    public CursorGlyphTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void RenderGlyphPixels_IsPixelSizeSquare(int size)
    {
        var pixels = CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Pipette), null, size);

        Assert.Equal(size * size * 4, pixels.Length);
    }

    [Fact]
    public void GlyphHotspot_ScalesTheIconGridIntoTheGlyphSlot()
    {
        // 32 px: slot 20 px, 20/24 px per grid unit, plus the 1 px inset.
        Assert.Equal((3, 19), CustomCursor.GlyphHotspot(new PointF(2, 22), 32));
        Assert.Equal((11, 11), CustomCursor.GlyphHotspot(new PointF(12, 12), 32));
    }

    [Fact]
    public void GlyphHotspot_IsClampedIntoTheBitmap()
    {
        Assert.Equal((31, 0), CustomCursor.GlyphHotspot(new PointF(100, -5), 32));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void FromGlyph_CarriesTheScaledHotspot(int size)
    {
        var hotspot = new PointF(2, 22);
        using var cursor = CustomCursor.FromGlyph(CursorGlyph.Icon(IconKind.Pipette), hotspot, null, size);

        Assert.True(NativeMethods.GetIconInfo(cursor.Handle, out var info));
        try
        {
            Assert.Equal(CustomCursor.GlyphHotspot(hotspot, size), (info.xHotspot, info.yHotspot));
        }
        finally
        {
            NativeMethods.DeleteObject(info.hbmColor);
            NativeMethods.DeleteObject(info.hbmMask);
        }
    }

    [Fact]
    public void RenderGlyphPixels_HasABlackGlyphInsideAWhiteHalo()
    {
        var pixels = CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Pipette), CursorGlyph.Icon(IconKind.Plus), 32);

        // Premultiplied: a near-white halo pixel has every channel close to its alpha. The halo band is about
        // one pixel wide, so its pixels are rarely fully opaque; 200 is "clearly there".
        bool whiteHalo = false,
            opaqueBlack = false;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            whiteHalo |= a >= 200 && pixels[i] >= a - 8 && pixels[i + 1] >= a - 8 && pixels[i + 2] >= a - 8;
            opaqueBlack |= a == 255 && pixels[i] == 0 && pixels[i + 1] == 0 && pixels[i + 2] == 0;
        }
        Assert.True(whiteHalo, "no near-white halo pixel");
        Assert.True(opaqueBlack, "no opaque black glyph pixel");
    }

    [Fact]
    public void Painted_DrawsThroughTheCustomPainter()
    {
        int calls = 0;
        CustomIconPainter painter = (ctx, x, y, size, color) => calls++;

        CustomCursor.RenderGlyphPixels(CursorGlyph.Painted(painter), null, 32);

        // Eight halo stamps and the black pass.
        Assert.Equal(9, calls);
    }

    [Fact]
    public void Glyphs_CompareByIconAndPainter()
    {
        CustomIconPainter painter = (ctx, x, y, size, color) => { };
        Assert.Equal(CursorGlyph.Icon(IconKind.Wand), CursorGlyph.Icon(IconKind.Wand));
        Assert.NotEqual(CursorGlyph.Icon(IconKind.Wand), CursorGlyph.Icon(IconKind.Lasso));
        Assert.Equal(CursorGlyph.Painted(painter), CursorGlyph.Painted(painter));
    }

    [Fact]
    public void ARasterizationFailure_NamesItsStage()
    {
        CustomIconPainter throwing = (ctx, x, y, size, color) => throw new InvalidOperationException("painter");

        // ControlRasterizer swallows the painter's exception and returns null; FromGlyph reports the stage.
        var ex = Assert.Throws<InvalidOperationException>(
            () => CustomCursor.FromGlyph(CursorGlyph.Painted(throwing), new PointF(12, 12), null, 32)
        );
        Assert.Contains("rasterize", ex.Message);
    }

    [Fact]
    public void RenderGlyphPixels_RefusesATinyCursor()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomCursor.RenderGlyphPixels(CursorGlyph.Icon(IconKind.Wand), null, 4));
    }

    /// <summary>
    /// The spec's riskiest assumption: Windows draws the 32-bit cursor with its anti-aliased alpha intact.
    /// DrawIconEx is the drawing path the cursor itself takes, so drawn over grey it must match the
    /// rasterized pixels composited over the same grey.
    /// </summary>
    [Fact]
    public void FromGlyph_DrawnByWindows_MatchesTheRasterizedPixels()
    {
        const int size = 32;
        var glyph = CursorGlyph.Icon(IconKind.Pipette);
        var badge = CursorGlyph.Icon(IconKind.Plus);
        var pixels = CustomCursor.RenderGlyphPixels(glyph, badge, size);
        using var cursor = CustomCursor.FromGlyph(glyph, new PointF(2, 22), badge, size);

        var drawn = DrawOverGrey(cursor.Handle, size);

        int worst = 0;
        for (int i = 0; i < size * size; i++)
        {
            int alpha = pixels[i * 4 + 3];
            for (int c = 0; c < 3; c++)
            {
                int expected = pixels[i * 4 + c] + 128 * (255 - alpha) / 255;
                worst = Math.Max(worst, Math.Abs(expected - drawn[i * 4 + c]));
            }
        }
        Assert.True(worst <= 3, $"worst channel difference {worst}");
    }

    private static byte[] DrawOverGrey(IntPtr cursor, int size)
    {
        IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr dc = NativeMethods.CreateCompatibleDC(screen);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0,
        };
        IntPtr dib = NativeMethods.CreateDIBSection(dc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr old = NativeMethods.SelectObject(dc, dib);
        try
        {
            var grey = new byte[size * size * 4];
            for (int i = 0; i < grey.Length; i += 4)
            {
                grey[i] = grey[i + 1] = grey[i + 2] = 128;
                grey[i + 3] = 255;
            }
            Marshal.Copy(grey, 0, bits, grey.Length);
            Assert.True(NativeMethods.DrawIconEx(dc, 0, 0, cursor, size, size));
            var result = new byte[grey.Length];
            Marshal.Copy(bits, result, 0, result.Length);
            return result;
        }
        finally
        {
            NativeMethods.SelectObject(dc, old);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(dc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui CursorGlyphTests --timeout 900`
Expected: build FAILS — `CursorGlyph` and `CustomCursor.FromGlyph` do not exist.

- [ ] **Step 3: Write the implementation**

`src/Darkraise.Win32UI/Controls/CursorGlyph.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// One glyph of a <see cref="CustomCursor.FromGlyph"/> cursor: a Lucide <see cref="IconKind"/> or a
/// <see cref="CustomIconPainter"/>, drawn by the same painters the icon slots use.
/// </summary>
public readonly record struct CursorGlyph
{
    private CursorGlyph(IconKind kind, CustomIconPainter? painter)
    {
        Kind = kind;
        Painter = painter;
    }

    public IconKind Kind { get; }

    public CustomIconPainter? Painter { get; }

    public static CursorGlyph Icon(IconKind kind) => new(kind, null);

    public static CursorGlyph Painted(CustomIconPainter painter)
    {
        ArgumentNullException.ThrowIfNull(painter);
        return new(IconKind.None, painter);
    }

    internal void Draw(IDrawingContext ctx, float x, float y, float size, Color color)
    {
        if (Painter is { } painter)
            painter(ctx, x, y, size, color);
        else
            IconPainter.Stroke(ctx, Kind, x, y, size, color);
    }
}
```

In `src/Darkraise.Win32UI/Controls/CustomCursor.cs`, add `using PointF = System.Drawing.PointF;` below the existing usings, and add these members after `FromBgra`:

```csharp
    /// <summary>The share of the cursor the glyph slot takes: 20 px of a 32 px cursor.</summary>
    public const float GlyphFraction = 0.625f;

    /// <summary>The share of the cursor the badge slot takes, in the bottom-right corner.</summary>
    public const float BadgeFraction = 0.375f;

    /// <summary>Gap between the bitmap's top-left corner and the glyph slot, so the halo is not cut off.</summary>
    public const int GlyphInset = 1;

    /// <summary>
    /// A cursor drawn from <paramref name="glyph"/> (and an optional <paramref name="badge"/>) at
    /// <paramref name="pixelSize"/>, black over a white halo so it reads on any background.
    /// <paramref name="hotspot"/> is in the glyph's 24-unit icon grid.
    /// </summary>
    public static CustomCursor FromGlyph(CursorGlyph glyph, PointF hotspot, CursorGlyph? badge, int pixelSize)
    {
        var pixels = RenderGlyphPixels(glyph, badge, pixelSize);
        var (x, y) = GlyphHotspot(hotspot, pixelSize);
        IntPtr handle = HIconFactory.CreateHCursor(pixels, pixelSize, pixelSize, x, y);
        if (handle == IntPtr.Zero)
            throw new InvalidOperationException("CreateIconIndirect failed to build the glyph cursor.");
        return new CustomCursor(handle);
    }

    /// <summary>The premultiplied BGRA <see cref="FromGlyph"/> builds its cursor from, for previews.</summary>
    public static byte[] RenderGlyphPixels(CursorGlyph glyph, CursorGlyph? badge, int pixelSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelSize, 8);
        var rendered = ControlRasterizer.Render(
            pixelSize,
            pixelSize,
            (ctx, _, _) =>
            {
                DrawHaloed(ctx, glyph, GlyphInset, GlyphInset, pixelSize * GlyphFraction);
                if (badge is { } shownBadge)
                {
                    float badgeSlot = pixelSize * BadgeFraction;
                    DrawHaloed(ctx, shownBadge, pixelSize - badgeSlot, pixelSize - badgeSlot, badgeSlot);
                }
            }
        );
        return rendered?.Bgra ?? throw new InvalidOperationException("Direct2D could not rasterize the glyph cursor.");
    }

    internal static (int X, int Y) GlyphHotspot(PointF hotspot, int pixelSize)
    {
        float unit = pixelSize * GlyphFraction / 24f;
        int x = Math.Clamp((int)MathF.Round(GlyphInset + hotspot.X * unit), 0, pixelSize - 1);
        int y = Math.Clamp((int)MathF.Round(GlyphInset + hotspot.Y * unit), 0, pixelSize - 1);
        return (x, y);
    }

    // The halo is the glyph itself stamped white one pixel out in every direction, which works for any
    // painter: a CustomIconPainter takes no stroke width that a wider white pass could use.
    private static void DrawHaloed(IDrawingContext ctx, CursorGlyph glyph, float x, float y, float size)
    {
        var halo = new Color(255, 255, 255);
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx != 0 || dy != 0)
                    glyph.Draw(ctx, x + dx, y + dy, size, halo);
            }
        }
        glyph.Draw(ctx, x, y, size, new Color(0, 0, 0));
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui CursorGlyphTests --timeout 900`
Expected: PASS (11 tests). If `FromGlyph_DrawnByWindows_MatchesTheRasterizedPixels` fails, stop: the spec's riskiest assumption is false. Record the worst difference in the ledger and raise it as a blocker; do not loosen the tolerance.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/CursorGlyph.cs src/Darkraise.Win32UI/Controls/CustomCursor.cs tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs
git add src/Darkraise.Win32UI/Controls/CursorGlyph.cs src/Darkraise.Win32UI/Controls/CustomCursor.cs tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs
git commit -m "feat(win32ui): build cursors from icon glyphs"
```

### Task 2: System cursor size

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CustomCursor.cs`
- Modify: `src/Darkraise.Win32UI/Core/NativeConstants.cs`
- Test: `tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs`

**Interfaces:**
- Consumes: C2 (same file).
- Produces: C3.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests** (append to `CursorGlyphTests`)

```csharp
    [Theory]
    [InlineData(32, 1.0, 32)]
    [InlineData(48, 1.5, 48)]
    [InlineData(0, 1.0, 32)]
    [InlineData(0, 1.5, 48)]
    [InlineData(0, 2.0, 64)]
    public void SystemSizeFor_TakesTheMetric_OrScales32WhenItIsMissing(int metric, double dpiScale, int expected)
    {
        Assert.Equal(expected, CustomCursor.SystemSizeFor(metric, dpiScale));
    }

    [Fact]
    public void SystemSize_IsPositiveAt100Percent()
    {
        Assert.True(CustomCursor.SystemSize(1.0) > 0);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui CursorGlyphTests --timeout 900`
Expected: build FAILS — `SystemSizeFor` does not exist.

- [ ] **Step 3: Write the implementation**

In `NativeConstants.cs`, next to `SM_CXSCREEN`:

```csharp
    internal const int SM_CXCURSOR = 13; // cursor width at the DPI GetSystemMetricsForDpi is asked for
```

In `CustomCursor.cs`, after `GlyphHotspot`:

```csharp
    /// <summary>The cursor size Windows uses at <paramref name="dpiScale"/> (32 at 100%).</summary>
    public static int SystemSize(double dpiScale) =>
        SystemSizeFor(NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXCURSOR, (uint)Math.Round(96 * dpiScale)), dpiScale);

    internal static int SystemSizeFor(int metric, double dpiScale) => metric > 0 ? metric : (int)Math.Round(32 * dpiScale);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui CursorGlyphTests --timeout 900`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/CustomCursor.cs src/Darkraise.Win32UI/Core/NativeConstants.cs tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs
git add src/Darkraise.Win32UI/Controls/CustomCursor.cs src/Darkraise.Win32UI/Core/NativeConstants.cs tests/Darkraise.Win32UI.Tests/CursorGlyphTests.cs
git commit -m "feat(win32ui): report the system cursor size"
```

### Task 3: Apply a control's cursor now

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (the `RefreshCursor()` method, ~line 2050)
- Test: `tests/Darkraise.Win32UI.Tests/ApplyCursorNowTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C4.

**Implementer:** dforge:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ApplyCursorNowTests
{
    public ApplyCursorNowTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    /// <summary>A window with one probe under the pointer, SetCursor redirected into a list, no HWND.</summary>
    private static (Window Window, InputRouter Router, Probe Probe, List<IntPtr> Applied) Hovered(bool pointerInClient)
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe
        {
            Width = 100,
            Height = 50,
            Cursor = CursorType.SizeAll,
        };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;
        window.PointerInClientForTest = () => pointerInClient;
        return (window, router, probe, applied);
    }

    [Fact]
    public void TheHoveredControlsCursorIsApplied_WithThePointerInTheClientArea()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: true);

        probe.ApplyCursorNow();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_SIZEALL)], applied);
    }

    [Fact]
    public void NothingIsApplied_WithThePointerOutsideTheClientArea()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: false);

        probe.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void NothingIsApplied_ForAControlThatIsNotHovered()
    {
        var (window, _, _, applied) = Hovered(pointerInClient: true);
        var other = new Probe { Cursor = CursorType.Hand };
        window.Add(other);

        other.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void NothingIsApplied_AfterThePointerLeavesTheWindow()
    {
        var (_, router, probe, applied) = Hovered(pointerInClient: true);
        router.HandleMouseLeave();

        probe.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void UnderCapture_OnlyTheCapturingControlApplies()
    {
        var (window, _, probe, applied) = Hovered(pointerInClient: true);
        var other = new Probe { Cursor = CursorType.Hand };
        window.Add(other);
        other.CaptureMouse();

        probe.ApplyCursorNow();
        Assert.Empty(applied);

        other.ApplyCursorNow();
        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_HAND)], applied);
    }

    [Fact]
    public void ACustomCursorWinsOverTheStockOne()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: true);
        var bgra = new byte[] { 0, 0, 255, 255 };
        using var custom = CustomCursor.FromBgra(bgra, 1, 1, 0, 0);
        probe.CustomCursor = custom;

        probe.ApplyCursorNow();

        Assert.Equal([custom.Handle], applied);
    }

    [Fact]
    public void AControlWithNoWindow_DoesNothing()
    {
        new Probe().ApplyCursorNow();
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui ApplyCursorNowTests --timeout 900`
Expected: build FAILS — `ApplyCursorNow` and `PointerInClientForTest` do not exist.

- [ ] **Step 3: Write the implementation**

In `Window.cs`, replace the body of the existing `internal void RefreshCursor()` and add the members below it (keep the existing doc comment on `RefreshCursor()`):

```csharp
    internal void RefreshCursor()
    {
        if (_inputRouter?.CapturedControl is not { } captured)
            return;
        ApplyClientCursor(captured);
    }

    /// <summary>
    /// Applies <paramref name="control"/>'s cursor now, for <see cref="Control.ApplyCursorNow"/>. Under a capture
    /// only the capturing control applies, as in <see cref="RefreshCursor()"/>. With no capture the control must
    /// be the hovered one with the pointer inside the client area: the router clears its hovered control on
    /// WM_MOUSELEAVE, so the pair keeps the cursor off borders, other windows and the desktop.
    /// </summary>
    internal void RefreshCursor(Control control)
    {
        if (_inputRouter is not { } router)
            return;
        if (router.CapturedControl is { } captured)
        {
            if (ReferenceEquals(captured, control))
                ApplyClientCursor(captured);
            return;
        }
        if (ReferenceEquals(router.HoveredControl, control) && PointerInClient())
            ApplyClientCursor(control);
    }

    /// <summary>Replaces the real pointer position test, which needs an HWND.</summary>
    internal Func<bool>? PointerInClientForTest { get; set; }

    private bool PointerInClient()
    {
        if (PointerInClientForTest is { } probe)
            return probe();
        if (Handle == IntPtr.Zero || !NativeMethods.GetCursorPos(out var point))
            return false;
        if (!NativeMethods.ScreenToClient(Handle, ref point) || !NativeMethods.GetClientRect(Handle, out var client))
            return false;
        return point.X >= client.Left && point.X < client.Right && point.Y >= client.Top && point.Y < client.Bottom;
    }

    private void ApplyClientCursor(Control control)
    {
        var resolution = ResolveCursorTarget(
            NativeConstants.HTCLIENT,
            _titleBar is not null,
            control.Cursor,
            control.CustomCursor?.Handle
        );

        // Arrow resolves to "defer to the OS"; nothing runs after this, so load it.
        SetCursorHandle(resolution.CustomHandle ?? StockCursorHandle(resolution.StockId ?? NativeConstants.IDC_ARROW));
    }
```

In `Control.cs`, after the `CustomCursor` property:

```csharp
    /// <summary>
    /// Shows this control's <see cref="Cursor"/> or <see cref="CustomCursor"/> now rather than at the next mouse
    /// message. Windows applies a cursor only on WM_SETCURSOR, which a key press never sends, so a cursor that
    /// changes with a modifier key would otherwise wait for the pointer to move. A no-op unless this control
    /// holds the mouse capture, or is hovered with the pointer inside its window's client area.
    /// </summary>
    public void ApplyCursorNow() => (OwnerWindow ?? FindOwnerWindow())?.RefreshCursor(this);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui "ApplyCursorNowTests|WindowCursorTests|NodeGraphCursorTests" --timeout 900`
Expected: PASS. If the filter text does not accept alternation, run the three class names one after another.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/ApplyCursorNowTests.cs
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/ApplyCursorNowTests.cs
git commit -m "feat(win32ui): apply a control's cursor at once"
```

### Task 4: Modifier-key notification in the window

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Control.cs`
- Modify: `src/Darkraise.Win32UI/Controls/Window.cs` (retained-mode routing at ~line 1424, plus new members)
- Test: `tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs`

**Interfaces:**
- Consumes: nothing.
- Produces: C5 (except `TextBox.NoteModifierKeyFromEdit`, Task 5).

**Implementer:** dforge:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModifierKeyDeliveryTests
{
    public ModifierKeyDeliveryTests() => ThemeManager.Initialize();

    private const int Repeat = 1 << 30;

    private sealed class Probe : Control
    {
        public int Calls { get; private set; }

        protected internal override void OnModifierKeysChanged() => Calls++;
    }

    private sealed class Box : Panel
    {
        public int Calls { get; private set; }

        protected internal override void OnModifierKeysChanged() => Calls++;
    }

    [Theory]
    [InlineData(NativeConstants.WM_KEYDOWN, 0x10, 0, true)] // Shift down
    [InlineData(NativeConstants.WM_KEYUP, 0x10, 0, true)] // Shift up
    [InlineData(NativeConstants.WM_KEYDOWN, 0x11, 0, true)] // Ctrl
    [InlineData(NativeConstants.WM_SYSKEYDOWN, 0x12, 0, true)] // Alt arrives as a system key
    [InlineData(NativeConstants.WM_SYSKEYUP, 0x12, 0, true)]
    [InlineData(NativeConstants.WM_KEYDOWN, 0xA0, 0, true)] // left Shift
    [InlineData(NativeConstants.WM_KEYDOWN, 0xA5, 0, true)] // right Alt
    [InlineData(NativeConstants.WM_KEYDOWN, 0x10, Repeat, false)] // auto-repeat of a held Shift
    [InlineData(NativeConstants.WM_KEYDOWN, 0x41, 0, false)] // 'A'
    [InlineData(NativeConstants.WM_SYSKEYDOWN, 0x41, 0, false)] // Alt+A
    [InlineData(NativeConstants.WM_CHAR, 0x10, 0, false)]
    public void IsModifierTransition(uint msg, int vk, int lParam, bool expected)
    {
        Assert.Equal(expected, Window.IsModifierTransition(msg, vk, lParam));
    }

    [Fact]
    public void Delivery_ReachesTheHoveredControlAndEachAncestor()
    {
        var box = new Box();
        var probe = new Probe();
        box.Add(probe);

        Window.DeliverModifierKeysChanged(probe);

        Assert.Equal(1, probe.Calls);
        Assert.Equal(1, box.Calls);
    }

    [Fact]
    public void NoteModifierKey_ReachesTheHoveredControl_AndIgnoresOtherKeys()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe { Width = 100, Height = 50 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);

        window.NoteModifierKey(NativeConstants.WM_SYSKEYDOWN, 0x12, IntPtr.Zero);
        window.NoteModifierKey(NativeConstants.WM_KEYDOWN, 0x41, IntPtr.Zero);

        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public void NoteModifierKey_WithNothingHovered_DoesNothing()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));

        window.NoteModifierKey(NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui ModifierKeyDeliveryTests --timeout 900`
Expected: build FAILS — `OnModifierKeysChanged` and `NoteModifierKey` do not exist.

- [ ] **Step 3: Write the implementation**

In `Control.cs`, next to `OnMouseLeave`:

```csharp
    /// <summary>
    /// Shift, Ctrl or Alt went down or up while the pointer was over this control or one of its descendants,
    /// whatever holds keyboard focus. Default no-op. For a control whose cursor or hover feedback depends on the
    /// held keys; the key itself still goes wherever it went before.
    /// </summary>
    protected internal virtual void OnModifierKeysChanged() { }
```

In `Window.cs`, immediately inside the retained-mode block — after `if (_inputRouter is not null)` and its `{`, before `switch (msg)` — add:

```csharp
            NoteModifierKey(msg, (int)wParam, lParam);
```

and add these members next to `IsKeyRepeat`:

```csharp
    /// <summary>
    /// Tells the hovered control and its ancestors that a modifier key changed, before the key is routed and
    /// whatever has focus. Alt reaches here as WM_SYSKEYDOWN while the app is active, so no keyboard hook is
    /// needed. A focused TextBox's EDIT receives its keys itself and calls this from its subclass.
    /// </summary>
    internal void NoteModifierKey(uint msg, int vk, IntPtr lParam)
    {
        if (IsModifierTransition(msg, vk, lParam))
            DeliverModifierKeysChanged(_inputRouter?.HoveredControl);
    }

    internal static bool IsModifierTransition(uint msg, int vk, IntPtr lParam)
    {
        bool down = msg is NativeConstants.WM_KEYDOWN or NativeConstants.WM_SYSKEYDOWN;
        bool up = msg is NativeConstants.WM_KEYUP or NativeConstants.WM_SYSKEYUP;
        if (!down && !up)
            return false;
        // VK_SHIFT, VK_CONTROL, VK_MENU and their left/right codes.
        if (vk is not (0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5))
            return false;
        return !(down && IsKeyRepeat(lParam));
    }

    internal static void DeliverModifierKeysChanged(Control? hovered)
    {
        for (var control = hovered; control is not null; control = control.Parent)
            control.OnModifierKeysChanged();
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui "ModifierKeyDeliveryTests" --timeout 900`, then `bash tools/test.sh --project win32ui "SystemChordTests" --timeout 900` and `bash tools/test.sh --project win32ui "TextBoxAltRoutingTests" --timeout 900` (Alt routing must be unchanged).
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs
git add src/Darkraise.Win32UI/Controls/Control.cs src/Darkraise.Win32UI/Controls/Window.cs tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs
git commit -m "feat(win32ui): tell the hovered control of modifiers"
```

### Task 5: Modifier keys from a focused text field

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/TextBox.cs` (`EditSubclassProc` and a new static)
- Test: `tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs`

**Interfaces:**
- Consumes: C5 (`Window.NoteModifierKey`, `Control.OnModifierKeysChanged`).
- Produces: C5 (`TextBox.NoteModifierKeyFromEdit`).

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests** (append to `ModifierKeyDeliveryTests`)

```csharp
    [Fact]
    public void AFocusedTextFieldsEdit_StillDeliversModifiers()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe { Width = 100, Height = 50 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);

        TextBox.NoteModifierKeyFromEdit(window, NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero);

        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public void AnEditWithNoWindow_DeliversNothing()
    {
        TextBox.NoteModifierKeyFromEdit(null, NativeConstants.WM_KEYDOWN, 0x10, IntPtr.Zero);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project win32ui ModifierKeyDeliveryTests --timeout 900`
Expected: build FAILS — `NoteModifierKeyFromEdit` does not exist.

- [ ] **Step 3: Write the implementation**

In `TextBox.cs`, above `RouteSystemKey`:

```csharp
    /// <summary>
    /// The EDIT holds OS keyboard focus while its field is focused, so the window procedure never sees Shift,
    /// Ctrl or Alt go down; the subclass hands them over so the control under the pointer still hears them.
    /// </summary>
    internal static void NoteModifierKeyFromEdit(Window? window, uint msg, nint wParam, IntPtr lParam) =>
        window?.NoteModifierKey(msg, (int)wParam, lParam);
```

At the very top of `EditSubclassProc`'s body, before the `if (msg is NativeConstants.WM_MOUSEWHEEL ...)` chain:

```csharp
        if (
            (msg is NativeConstants.WM_KEYDOWN or NativeConstants.WM_KEYUP or NativeConstants.WM_SYSKEYDOWN or NativeConstants.WM_SYSKEYUP)
            && _editInstances.TryGetValue(hWnd, out var modifierOwner)
        )
            NoteModifierKeyFromEdit(modifierOwner.OwnerWindow ?? modifierOwner.FindOwnerWindow(), msg, wParam, lParam);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project win32ui ModifierKeyDeliveryTests --timeout 900`, then `bash tools/test.sh --project win32ui TextBox --timeout 900`.
Expected: PASS. The `EditSubclassProc` hook itself needs an HWND, so no test reaches it: read the diff and confirm the call sits at the top of the procedure. A key the window forwards to a focused EDIT (`Window.cs` WM_KEYDOWN case) is delivered twice; the second refresh changes nothing, so this is harmless.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs
git add src/Darkraise.Win32UI/Controls/TextBox.cs tests/Darkraise.Win32UI.Tests/ModifierKeyDeliveryTests.cs
git commit -m "feat(win32ui): pass modifiers from a focused field"
```

### Task 6: Tool cursor descriptions

**Files:**
- Create: `src/Darkraise.Imaging.Editor/Tools/ToolCursor.cs`
- Modify: `src/Darkraise.Imaging.Editor/EditorGlyphs.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorsTests.cs`

**Interfaces:**
- Consumes: C1.
- Produces: C6.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 0 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;
using PointF = System.Drawing.PointF;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolCursorsTests
{
    [Theory]
    [InlineData(SelectionCombineMode.Replace, IconKind.None)]
    [InlineData(SelectionCombineMode.Add, IconKind.Plus)]
    [InlineData(SelectionCombineMode.Subtract, IconKind.Minus)]
    [InlineData(SelectionCombineMode.Intersect, IconKind.X)]
    public void ASelectionModeBadgesTheCursor(SelectionCombineMode mode, IconKind badge)
    {
        var cursor = ToolCursors.ForSelection(ToolCursors.Lasso, mode);

        Assert.Equal(ToolCursors.Lasso.Glyph, cursor.Glyph);
        Assert.Equal(ToolCursors.Lasso.Hotspot, cursor.Hotspot);
        Assert.Equal(badge == IconKind.None ? null : CursorGlyph.Icon(badge), cursor.Badge);
    }

    [Fact]
    public void TipFor_GivesEachPaintingToolItsGlyph()
    {
        Assert.Equal(ToolCursors.BrushTip, ToolCursors.TipFor(ToolId.Brush));
        Assert.Equal(ToolCursors.PencilTip, ToolCursors.TipFor(ToolId.Pencil));
        Assert.Equal(ToolCursors.EraserTip, ToolCursors.TipFor(ToolId.Eraser));
        Assert.Equal(ToolCursors.CloneTip, ToolCursors.TipFor(ToolId.Clone));
        Assert.Equal(ToolCursors.HealTip, ToolCursors.TipFor(ToolId.HealingBrush));
        Assert.Equal(ToolCursors.HealTip, ToolCursors.TipFor(ToolId.SpotHeal));
    }

    [Fact]
    public void TheHotspotsAreTheSpecTablesWorkingPoints()
    {
        Assert.Equal(new PointF(4, 4.7f), ToolCursors.Move.Hotspot);
        Assert.Equal(new PointF(7, 22), ToolCursors.Lasso.Hotspot);
        Assert.Equal(new PointF(5, 19), ToolCursors.PolygonLasso.Hotspot);
        Assert.Equal(new PointF(15, 9), ToolCursors.Wand.Hotspot);
        Assert.Equal(new PointF(6, 6), ToolCursors.Crop.Hotspot);
        Assert.Equal(new PointF(20, 22), ToolCursors.PaintBucket.Hotspot);
        Assert.Equal(new PointF(2, 22), ToolCursors.Eyedropper.Hotspot);
        Assert.Equal(new PointF(11, 11), ToolCursors.ZoomIn.Hotspot);
        Assert.Equal(new PointF(12, 12), ToolCursors.Cross.Hotspot);
        Assert.Equal(new PointF(12, 21), ToolCursors.CloneTip.Hotspot);
    }

    [Fact]
    public void TheCrossIsThePreciseCrossGlyph()
    {
        Assert.Same(EditorGlyphs.PreciseCross, ToolCursors.Cross.Glyph.Painter);
        Assert.Same(EditorGlyphs.CloneStamp, ToolCursors.CloneTip.Glyph.Painter);
        Assert.Same(EditorGlyphs.Healing, ToolCursors.HealTip.Glyph.Painter);
    }

    [Fact]
    public void AllHoldsEveryDescriptionOnce_OnTheIconGrid()
    {
        Assert.Equal(31, ToolCursors.All.Count);
        Assert.Equal(ToolCursors.All.Count, ToolCursors.All.Distinct().Count());
        Assert.All(ToolCursors.All, c => Assert.InRange(c.Hotspot.X, 0f, 24f));
        Assert.All(ToolCursors.All, c => Assert.InRange(c.Hotspot.Y, 0f, 24f));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor ToolCursorsTests --timeout 900`
Expected: build FAILS — `ToolCursors` does not exist.

- [ ] **Step 3: Write the implementation**

In `EditorGlyphs.cs`, after `Healing`:

```csharp
    /// <summary>The precise cross: four arms around an open centre, so the pixel under the hotspot stays visible.</summary>
    public static readonly CustomIconPainter PreciseCross = Painter(
        Open((12, 6), (12, 10.5f)),
        Open((12, 13.5f), (12, 18)),
        Open((6, 12), (10.5f, 12)),
        Open((13.5f, 12), (18, 12))
    );
```

`src/Darkraise.Imaging.Editor/Tools/ToolCursor.cs`:

```csharp
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using PointF = System.Drawing.PointF;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// A tool's cursor as a value: the glyph, its hotspot in the 24-unit icon grid, and an optional badge.
/// <see cref="ToolCursorCache"/> turns it into a <see cref="CustomCursor"/>; keeping the controllers on values
/// keeps them testable without Direct2D.
/// </summary>
public readonly record struct ToolCursor(CursorGlyph Glyph, PointF Hotspot, CursorGlyph? Badge = null)
{
    public ToolCursor WithBadge(IconKind badge) => this with { Badge = CursorGlyph.Icon(badge) };
}

/// <summary>Every cursor the editor's tools show (spec §4), kept in one place so the table lives in one file.</summary>
public static class ToolCursors
{
    private static readonly PointF Centre = new(12, 12);

    public static readonly ToolCursor Cross = new(CursorGlyph.Painted(EditorGlyphs.PreciseCross), Centre);
    public static readonly ToolCursor Move = new(CursorGlyph.Icon(IconKind.MousePointer2), new(4, 4.7f));
    public static readonly ToolCursor MoveDuplicate = Move.WithBadge(IconKind.Copy);
    public static readonly ToolCursor Lasso = new(CursorGlyph.Icon(IconKind.Lasso), new(7, 22));
    public static readonly ToolCursor PolygonLasso = new(CursorGlyph.Icon(IconKind.Spline), new(5, 19));
    public static readonly ToolCursor Wand = new(CursorGlyph.Icon(IconKind.Wand), new(15, 9));
    public static readonly ToolCursor Crop = new(CursorGlyph.Icon(IconKind.Crop), new(6, 6));
    public static readonly ToolCursor PaintBucket = new(CursorGlyph.Icon(IconKind.PaintBucket), new(20, 22));
    public static readonly ToolCursor Eyedropper = new(CursorGlyph.Icon(IconKind.Pipette), new(2, 22));
    public static readonly ToolCursor Hand = new(CursorGlyph.Icon(IconKind.Hand), Centre);
    public static readonly ToolCursor HandGrab = new(CursorGlyph.Icon(IconKind.HandGrab), Centre);
    public static readonly ToolCursor ZoomIn = new(CursorGlyph.Icon(IconKind.ZoomIn), new(11, 11));
    public static readonly ToolCursor ZoomOut = new(CursorGlyph.Icon(IconKind.ZoomOut), new(11, 11));
    public static readonly ToolCursor SourcePick = new(CursorGlyph.Icon(IconKind.Crosshair), Centre);
    public static readonly ToolCursor BrushTip = new(CursorGlyph.Icon(IconKind.Brush), new(3, 21));
    public static readonly ToolCursor PencilTip = new(CursorGlyph.Icon(IconKind.Pencil), new(2, 22));
    public static readonly ToolCursor EraserTip = new(CursorGlyph.Icon(IconKind.Eraser), new(5, 19));
    public static readonly ToolCursor CloneTip = new(CursorGlyph.Painted(EditorGlyphs.CloneStamp), new(12, 21));
    public static readonly ToolCursor HealTip = new(CursorGlyph.Painted(EditorGlyphs.Healing), Centre);

    /// <summary>Every description a tool can return, for the contact sheet.</summary>
    public static IReadOnlyList<ToolCursor> All { get; } = BuildAll();

    public static ToolCursor ForSelection(ToolCursor cursor, SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Add => cursor.WithBadge(IconKind.Plus),
            SelectionCombineMode.Subtract => cursor.WithBadge(IconKind.Minus),
            SelectionCombineMode.Intersect => cursor.WithBadge(IconKind.X),
            _ => cursor,
        };

    /// <summary>The glyph a painting tool shows while its tip outline is too small to draw (spec §4).</summary>
    public static ToolCursor TipFor(ToolId id) =>
        id switch
        {
            ToolId.Brush => BrushTip,
            ToolId.Pencil => PencilTip,
            ToolId.Eraser => EraserTip,
            ToolId.Clone => CloneTip,
            ToolId.HealingBrush or ToolId.SpotHeal => HealTip,
            _ => Cross,
        };

    private static ToolCursor[] BuildAll()
    {
        ToolCursor[] plain =
        [
            Cross,
            Move,
            MoveDuplicate,
            Lasso,
            PolygonLasso,
            Wand,
            Crop,
            PaintBucket,
            Eyedropper,
            Hand,
            HandGrab,
            ZoomIn,
            ZoomOut,
            SourcePick,
            BrushTip,
            PencilTip,
            EraserTip,
            CloneTip,
            HealTip,
        ];
        ToolCursor[] selection = [Cross, Lasso, PolygonLasso, Wand];
        SelectionCombineMode[] modes = [SelectionCombineMode.Add, SelectionCombineMode.Subtract, SelectionCombineMode.Intersect];
        return [.. plain, .. selection.SelectMany(cursor => modes.Select(mode => ForSelection(cursor, mode)))];
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor ToolCursorsTests --timeout 900`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/ToolCursor.cs src/Darkraise.Imaging.Editor/EditorGlyphs.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorsTests.cs
git add src/Darkraise.Imaging.Editor/Tools/ToolCursor.cs src/Darkraise.Imaging.Editor/EditorGlyphs.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorsTests.cs
git commit -m "feat(editor): describe each tool's cursor"
```

### Task 7: Tool cursor cache

**Files:**
- Create: `src/Darkraise.Imaging.Editor/Tools/ToolCursorCache.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorCacheTests.cs`

**Interfaces:**
- Consumes: C2 (`CustomCursor.FromGlyph`), C6.
- Produces: C7.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 1 = 4

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

[Collection("ThemeManager")]
public sealed class ToolCursorCacheTests
{
    public ToolCursorCacheTests() => ThemeManager.Initialize();

    private static CustomCursor Tiny() => CustomCursor.FromBgra(new byte[] { 0, 0, 0, 255 }, 1, 1, 0, 0);

    [Fact]
    public void TheSameKey_IsBuiltOnce()
    {
        var cache = new ToolCursorCache((_, _) => Tiny());

        var first = cache.Get(ToolCursors.Wand, 32);
        var second = cache.Get(ToolCursors.Wand, 32);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, cache.BuildCountForTest);
    }

    [Fact]
    public void AnotherSizeOrBadge_IsAnotherCursor()
    {
        var cache = new ToolCursorCache((_, _) => Tiny());

        var small = cache.Get(ToolCursors.Wand, 32);
        var large = cache.Get(ToolCursors.Wand, 48);
        var badged = cache.Get(ToolCursors.Wand.WithBadge(IconKind.Plus), 32);

        Assert.NotSame(small, large);
        Assert.NotSame(small, badged);
        Assert.Equal(3, cache.BuildCountForTest);
    }

    [Fact]
    public void AFailedBuild_ResolvesToNull_AndIsNotRetried()
    {
        var cache = new ToolCursorCache((_, _) => throw new InvalidOperationException("Direct2D could not rasterize the glyph cursor."));

        Assert.Null(cache.Get(ToolCursors.Crop, 32));
        Assert.Null(cache.Get(ToolCursors.Crop, 32));

        Assert.Equal(1, cache.BuildCountForTest);
        Assert.Equal([(ToolCursors.Crop, 32)], cache.FailedForTest);
    }

    [Fact]
    public void TheDefaultBuilder_RasterizesARealCursor()
    {
        var cache = new ToolCursorCache();

        var cursor = cache.Get(ToolCursors.Eyedropper, 32);

        Assert.NotNull(cursor);
        Assert.NotEqual(IntPtr.Zero, cursor.Handle);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor ToolCursorCacheTests --timeout 900`
Expected: build FAILS — `ToolCursorCache` does not exist.

- [ ] **Step 3: Write the implementation**

```csharp
using System.Diagnostics;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Builds each (<see cref="ToolCursor"/>, pixel size) once and keeps it for the process: the set is bounded by
/// the tool table times the DPIs in use, so nothing is ever evicted. A key that fails to build is remembered and
/// resolves to null, so the canvas shows the tool's stock cursor instead of rebuilding on every move.
/// <see cref="Get"/> locks: <see cref="Shared"/> is process-wide, and test classes that run in parallel each
/// drive a canvas through it.
/// </summary>
public sealed class ToolCursorCache
{
    private readonly Func<ToolCursor, int, CustomCursor> _build;
    private readonly Dictionary<(ToolCursor, int), CustomCursor> _built = [];
    private readonly HashSet<(ToolCursor Cursor, int Size)> _failed = [];
    private readonly Lock _gate = new();

    public ToolCursorCache()
        : this(static (cursor, size) => CustomCursor.FromGlyph(cursor.Glyph, cursor.Hotspot, cursor.Badge, size)) { }

    internal ToolCursorCache(Func<ToolCursor, int, CustomCursor> build) => _build = build;

    public static ToolCursorCache Shared { get; } = new();

    internal int BuildCountForTest { get; private set; }

    internal IReadOnlyCollection<(ToolCursor Cursor, int Size)> FailedForTest => _failed;

    public CustomCursor? Get(ToolCursor cursor, int pixelSize)
    {
        lock (_gate)
            return GetLocked(cursor, pixelSize);
    }

    private CustomCursor? GetLocked(ToolCursor cursor, int pixelSize)
    {
        var key = (cursor, pixelSize);
        if (_built.TryGetValue(key, out var hit))
            return hit;
        if (_failed.Contains(key))
            return null;
        BuildCountForTest++;
        try
        {
            var made = _build(cursor, pixelSize);
            _built[key] = made;
            return made;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _failed.Add(key);
            Trace.TraceWarning($"Tool cursor {cursor} at {pixelSize} px could not be built: {ex.Message}");
            return null;
        }
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor ToolCursorCacheTests --timeout 900`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/ToolCursorCache.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorCacheTests.cs
git add src/Darkraise.Imaging.Editor/Tools/ToolCursorCache.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorCacheTests.cs
git commit -m "feat(editor): cache built tool cursors"
```

### Task 8: Canvas resolves described cursors

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/IToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs` (`RefreshCursor`, ~lines 592-623)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs`

**Interfaces:**
- Consumes: C3, C4, C6, C7.
- Produces: C8; C9 (`CursorCache`, `ApplyCursorNowForTest`).

**Implementer:** dforge:impl-sonnet-high
**Evaluation:** files 1 - spec 0 - coupling 2 - risk 2 = 5

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasCursorTests
{
    private sealed class DescribedTool : IToolController
    {
        public ToolCursor? Described { get; set; }

        public KeyModifiers? LastModifiers { get; private set; }

        public ToolId Id => ToolId.Eyedropper;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => null;

        public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale)
        {
            LastModifiers = modifiers;
            return Described;
        }

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    private static (CanvasControl Canvas, List<ToolCursor> Built, List<int> Applied) NewCanvas(
        Func<KeyModifiers>? modifiers = null
    )
    {
        var built = new List<ToolCursor>();
        var applied = new List<int>();
        var cache = new ToolCursorCache(
            (cursor, _) =>
            {
                built.Add(cursor);
                return CustomCursor.FromBgra(new byte[] { 0, 0, 0, 255 }, 1, 1, 0, 0);
            }
        );
        var canvas = new CanvasControl(post: _ => { })
        {
            Width = 400,
            Height = 300,
            SpaceKeyProbe = () => false,
            ModifierProbe = modifiers ?? (() => KeyModifiers.None),
            CursorCache = cache,
            ApplyCursorNowForTest = () => applied.Add(1),
        };
        return (canvas, built, applied);
    }

    [Fact]
    public void ADescribedCursorIsBuiltAndShown()
    {
        var (canvas, built, applied) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Eyedropper };

        canvas.RefreshCursor();

        Assert.NotNull(canvas.CustomCursor);
        Assert.Equal(CursorType.Cross, canvas.Cursor);
        Assert.Equal([ToolCursors.Eyedropper], built);
        Assert.Single(applied);
    }

    [Fact]
    public void ANullDescription_FallsBackToTheToolsOwnCursor()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = null };

        canvas.RefreshCursor();

        Assert.Null(canvas.CustomCursor);
        Assert.Equal(CursorType.Cross, canvas.Cursor);
        Assert.Empty(built);
    }

    [Fact]
    public void AnUnchangedCursor_IsNeitherRebuiltNorReapplied()
    {
        var (canvas, built, applied) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };

        canvas.RefreshCursor();
        canvas.RefreshCursor();
        canvas.RefreshCursor();

        Assert.Single(built);
        Assert.Single(applied);
    }

    [Fact]
    public void SpacePanning_ShowsTheOpenHandGlyph_NotTheStockFinger()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };
        canvas.Input.BeginTemporaryPan();

        canvas.RefreshCursor();

        Assert.Equal([ToolCursors.Hand], built);
        Assert.NotNull(canvas.CustomCursor);
        Assert.Equal(CursorType.Hand, canvas.Cursor);
    }

    [Fact]
    public void AMiddleButtonPan_ShowsTheGrabbingHand()
    {
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Wand };

        canvas.HandleMouseDown(MouseButton.Middle, 50, 50);

        Assert.Equal(ToolCursors.HandGrab, built[^1]);
        Assert.Equal(CursorType.Hand, canvas.Cursor);
    }

    [Fact]
    public void WithThePointerOverTheCanvas_TheLiveKeysReachTheTool_EvenWithoutFocus()
    {
        var (canvas, _, _) = NewCanvas(() => KeyModifiers.Shift);
        using var owned = canvas;
        var tool = new DescribedTool { Described = ToolCursors.Wand };
        canvas.ActiveTool = tool;
        canvas.HandleLostFocus();

        canvas.HandleMouseMove(50, 50);

        Assert.Equal(KeyModifiers.None, canvas.HeldModifiers);
        Assert.Equal(KeyModifiers.Shift, tool.LastModifiers);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor CanvasCursorTests --timeout 900`
Expected: build FAILS — `CursorFor`, `CursorCache` and `ApplyCursorNowForTest` do not exist.

- [ ] **Step 3: Write the implementation**

In `IToolController.cs`, inside `IToolController`, after `CursorType SystemCursor { get; }`:

```csharp
    /// <summary>
    /// The cursor this tool shows now (spec §4), or null to fall back to <see cref="Cursor"/> and
    /// <see cref="SystemCursor"/>. <paramref name="modifiers"/> are the keys held now; while a gesture is in
    /// progress a modifier-dependent cursor is the one the gesture latched at press instead, so the badge never
    /// promises what the drag in hand will not do. Default null, so an implementer outside this assembly keeps
    /// compiling.
    /// </summary>
    ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => null;
```

In `CanvasControl.cs`, replace the whole `RefreshCursor` method (doc comment included) with:

```csharp
    /// <summary>Where the canvas's glyph cursors come from. Replaced in tests with a cache whose builder records.</summary>
    internal ToolCursorCache CursorCache { get; set; } = ToolCursorCache.Shared;

    /// <summary>Replaces <see cref="Control.ApplyCursorNow"/> in tests, which have no window to apply a cursor to.</summary>
    internal Action? ApplyCursorNowForTest { get; set; }

    /// <summary>
    /// Re-reads the reducer's latches and the driving tool, and shows the matching cursor. Called after anything
    /// that can change them, including the command-driven half of the Space latch, which this control never sees.
    /// The pan cursor takes priority over the active tool's: a pan gesture is not tool use, and a middle or Space
    /// drag with a tool set must still read as panning. A changed cursor is applied at once rather than at the
    /// next mouse message, because a modifier key changes it with the pointer still.
    /// </summary>
    public void RefreshCursor()
    {
        var (custom, stock) = ResolveCursor();
        if (ReferenceEquals(custom, CustomCursor) && stock == Cursor)
            return;
        CustomCursor = custom;
        Cursor = stock;
        if (ApplyCursorNowForTest is { } apply)
            apply();
        else
            ApplyCursorNow();
    }

    private (CustomCursor? Custom, CursorType Stock) ResolveCursor()
    {
        if (_input.SpaceHeld || _input.IsPanning)
            return (Built(_input.IsPanning ? ToolCursors.HandGrab : ToolCursors.Hand), CursorType.Hand);
        if (_dividerDragging || _dividerHover)
            return (null, CursorType.SizeWE);
        if (Driver is not { } tool)
            return (null, CursorType.Arrow);
        if (tool.CursorFor(CursorModifiers(), CurrentView, DpiScale) is { } described && Built(described) is { } built)
            return (built, tool.SystemCursor);
        return (tool.Cursor, tool.SystemCursor);
    }

    private CustomCursor? Built(ToolCursor cursor) =>
        CursorCache.Get(cursor, Darkraise.Win32UI.Controls.CustomCursor.SystemSize(DpiScale));

    // Live whenever the pointer is over the canvas, whatever holds focus: a press reads Modifiers.Current too,
    // so the cursor shows what the click will do. HeldModifiers reads none while focus is elsewhere.
    private KeyModifiers CursorModifiers() => _pointer is not null ? ModifierProbe() : HeldModifiers;
```

`CustomCursor` is both a property of `Control` and a type here; the static call is written fully qualified so it cannot bind to the property.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor CanvasCursorTests --timeout 900`, then `bash tools/test.sh --project editor CanvasToolRoutingTests --timeout 900` (the existing cursor tests there must still pass).
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/IToolController.cs src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs
git add src/Darkraise.Imaging.Editor/Tools/IToolController.cs src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs
git commit -m "feat(editor): show described tool cursors"
```

### Task 9: Canvas refreshes on modifier and option changes

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs`
- Modify: `src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs` (next to `tools.ActiveChanged += OnActiveToolChanged;`, ~line 1330)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs`

**Interfaces:**
- Consumes: C5 (`Control.OnModifierKeysChanged`), C8, C9 (Task 8 members).
- Produces: C9 (`HandleModifierKeysChanged`, `SelectionModes`).

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 2 = 4

- [ ] **Step 1: Write the failing tests** (append to `CanvasCursorTests`; add `using Darkraise.Imaging.Selections;`)

```csharp
    private sealed class KeyedTool(ToolOptionsViewModel? options = null) : IToolController
    {
        public SelectionModeState Modes { get; } = new();

        public ToolId Id => ToolId.MarqueeRect;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => options;

        public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
            options is BrushOptionsViewModel brush && brush.Size > 50
                ? ToolCursors.BrushTip
                : ToolCursors.ForSelection(ToolCursors.Cross, SelectionModeState.Resolve(Modes.Mode, modifiers));

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    [Fact]
    public void AModifierPress_WithThePointerStill_ReBadgesAndApplies()
    {
        var held = KeyModifiers.None;
        var (canvas, built, applied) = NewCanvas(() => held);
        using var owned = canvas;
        canvas.ActiveTool = new KeyedTool();
        canvas.HandleMouseMove(50, 50);
        int appliedBefore = applied.Count;

        held = KeyModifiers.Shift;
        canvas.HandleModifierKeysChanged();

        Assert.Equal(ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Add), built[^1]);
        Assert.Equal(appliedBefore + 1, applied.Count);
    }

    [Fact]
    public void AModifierPress_ReachesTheCursor_WhileFocusIsElsewhere()
    {
        var held = KeyModifiers.None;
        var (canvas, built, _) = NewCanvas(() => held);
        using var owned = canvas;
        canvas.ActiveTool = new KeyedTool();
        canvas.HandleMouseMove(50, 50);
        canvas.HandleLostFocus();
        canvas.HandleMouseMove(51, 50);

        held = KeyModifiers.Shift;
        canvas.HandleModifierKeysChanged();

        Assert.Equal(ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Add), built[^1]);
    }

    [Fact]
    public void AnAltPressAndRelease_SwapsAndSwapsBack()
    {
        var held = KeyModifiers.None;
        var (canvas, built, _) = NewCanvas(() => held);
        using var owned = canvas;
        canvas.ActiveTool = new KeyedTool();
        canvas.HandleMouseMove(50, 50);
        var atRest = canvas.CustomCursor;

        held = KeyModifiers.Alt;
        canvas.HandleModifierKeysChanged();
        var subtracting = canvas.CustomCursor;
        held = KeyModifiers.None;
        canvas.HandleModifierKeysChanged();

        Assert.NotSame(atRest, subtracting);
        Assert.Same(atRest, canvas.CustomCursor);
        Assert.Equal(ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Subtract), built[^1]);
    }

    [Fact]
    public void AnOptionsChange_ReResolvesWithoutAPointerMove()
    {
        var options = new BrushOptionsViewModel { Size = 10 };
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new KeyedTool(options);
        canvas.RefreshCursor();

        options.Size = 80;

        Assert.Equal(ToolCursors.BrushTip, built[^1]);
    }

    [Fact]
    public void AStripModeChange_ReResolvesWithoutAPointerMove()
    {
        var tool = new KeyedTool();
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = tool;
        canvas.SelectionModes = tool.Modes;

        tool.Modes.Mode = SelectionCombineMode.Intersect;

        Assert.Equal(ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Intersect), built[^1]);
    }

    [Fact]
    public void AReplacedTool_IsNoLongerListenedTo()
    {
        var options = new BrushOptionsViewModel { Size = 10 };
        var (canvas, built, _) = NewCanvas();
        using var owned = canvas;
        canvas.ActiveTool = new KeyedTool(options);
        canvas.ActiveTool = new DescribedTool { Described = ToolCursors.Crop };
        canvas.RefreshCursor();
        int builds = built.Count;

        options.Size = 80;

        Assert.Equal(builds, built.Count);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor CanvasCursorTests --timeout 900`
Expected: build FAILS — `HandleModifierKeysChanged` and `SelectionModes` do not exist.

- [ ] **Step 3: Write the implementation**

In `CanvasControl.cs`, replace the `ActiveTool` setter body:

```csharp
        set
        {
            if (_activeTool?.Options is { } previous)
                previous.PropertyChanged -= OnCursorInputChanged;
            _activeTool = value;
            if (_activeTool?.Options is { } current)
                current.PropertyChanged += OnCursorInputChanged;
            HintInputsChanged?.Invoke(this, EventArgs.Empty);
        }
```

Add, after the `ActiveGesture` property:

```csharp
    /// <summary>
    /// The selection tools' shared mode (FR-SEL-04). The canvas listens so a strip-mode change re-badges the
    /// cursor with the pointer still. Null for a canvas with no selection tools. The workspace clears it on
    /// teardown: the mode belongs to the session and would otherwise keep this canvas alive.
    /// </summary>
    public SelectionModeState? SelectionModes
    {
        get => _selectionModes;
        set
        {
            if (_selectionModes is not null)
                _selectionModes.PropertyChanged -= OnCursorInputChanged;
            _selectionModes = value;
            if (_selectionModes is not null)
                _selectionModes.PropertyChanged += OnCursorInputChanged;
            RefreshCursor();
        }
    }

    private SelectionModeState? _selectionModes;

    private void OnCursorInputChanged(object? sender, PropertyChangedEventArgs e) => RefreshCursor();
```

Next to the other hook overrides (after `OnMouseLeave`):

```csharp
    protected override void OnModifierKeysChanged() => HandleModifierKeysChanged();
```

and next to `HandleMouseLeave`:

```csharp
    /// <summary>The window says Shift, Ctrl or Alt went down or up with the pointer over this canvas.</summary>
    internal void HandleModifierKeysChanged()
    {
        RefreshHeldModifiers();
        RefreshCursor();
    }
```

In `RefreshHeldModifiers`, after `HintInputsChanged?.Invoke(this, EventArgs.Empty);`, add `RefreshCursor();`.

In `ImageEditorWorkspace.cs`, directly after `undo.Push(activeToolAttachment.Dispose);`:

```csharp
            canvas.SelectionModes = tools.SelectionModes;
            undo.Push(() => canvas.SelectionModes = null);
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor CanvasCursorTests --timeout 900`, then `bash tools/test.sh --project editor Canvas --timeout 1500` and `bash tools/test.sh --project editor Workspace --timeout 1500`.
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs
git add src/Darkraise.Imaging.Editor/Canvas/CanvasControl.cs src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs tests/Darkraise.Imaging.Editor.Tests/Canvas/CanvasCursorTests.cs
git commit -m "feat(editor): refresh the cursor on key and option"
```

### Task 10: Selection tool cursors

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/MarqueeToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/LassoToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/WandToolController.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/SelectionToolCursorTests.cs`

**Interfaces:**
- Consumes: C6, C8.
- Produces: nothing new.

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class SelectionToolCursorTests
{
    private static readonly CanvasViewState View = new(1.0, new PointD(0, 0));

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static MarqueeToolController ActiveMarquee(SelectionModeState modes)
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, modes);
        tool.Activate(
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null, () => new FakeSelectionPort())
        );
        return tool;
    }

    public static TheoryData<KeyModifiers, SelectionCombineMode, SelectionCombineMode> Rows =>
        new()
        {
            { KeyModifiers.None, SelectionCombineMode.Replace, SelectionCombineMode.Replace },
            { KeyModifiers.Shift, SelectionCombineMode.Replace, SelectionCombineMode.Add },
            { KeyModifiers.Alt, SelectionCombineMode.Replace, SelectionCombineMode.Subtract },
            { KeyModifiers.Shift | KeyModifiers.Alt, SelectionCombineMode.Replace, SelectionCombineMode.Intersect },
            { KeyModifiers.None, SelectionCombineMode.Add, SelectionCombineMode.Add },
            { KeyModifiers.None, SelectionCombineMode.Subtract, SelectionCombineMode.Subtract },
        };

    [Theory]
    [MemberData(nameof(Rows))]
    public void AtRest_EachSelectionToolBadgesTheModeAPressWouldLatch(
        KeyModifiers held,
        SelectionCombineMode strip,
        SelectionCombineMode expected
    )
    {
        var modes = new SelectionModeState { Mode = strip };
        (IToolController Tool, ToolCursor Base)[] tools =
        [
            (new MarqueeToolController(ToolId.MarqueeRect, false, modes), ToolCursors.Cross),
            (new LassoToolController(ToolId.Lasso, false, modes), ToolCursors.Lasso),
            (new LassoToolController(ToolId.PolygonLasso, true, modes), ToolCursors.PolygonLasso),
            (new WandToolController(ToolId.Wand, new WandOptionsViewModel(), modes), ToolCursors.Wand),
        ];

        foreach (var (tool, cursor) in tools)
            Assert.Equal(ToolCursors.ForSelection(cursor, expected), tool.CursorFor(held, View, 1.0));
    }

    [Fact]
    public void ShiftPressedMidMarqueeDrag_KeepsTheLatchedReplace()
    {
        var tool = ActiveMarquee(new SelectionModeState());
        tool.PointerDown(At(10, 10));

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.Shift, View, 1.0));
    }

    [Fact]
    public void AltHeldAtPress_KeepsTheSubtractBadgeAfterItIsReleased()
    {
        var tool = ActiveMarquee(new SelectionModeState());
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        Assert.Equal(
            ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Subtract),
            tool.CursorFor(KeyModifiers.None, View, 1.0)
        );
    }

    [Fact]
    public void TheHintAndTheBadge_ReadTheStripMode()
    {
        var modes = new SelectionModeState { Mode = SelectionCombineMode.Add };
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, modes);

        Assert.Equal("Drag to add to the selection.", tool.HintFor(KeyModifiers.None));
        Assert.Equal(CursorGlyph.Icon(IconKind.Plus), tool.CursorFor(KeyModifiers.None, View, 1.0)?.Badge);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor SelectionToolCursorTests --timeout 900`
Expected: FAIL — `CursorFor` returns the interface default, null.

- [ ] **Step 3: Write the implementation**

`MarqueeToolController.cs`, after `SystemCursor`:

```csharp
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(ToolCursors.Cross, _anchor is not null ? modes.Latched : SelectionModeState.Resolve(modes.Mode, modifiers));
```

`LassoToolController.cs`, after `SystemCursor`:

```csharp
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(
            polygonal ? ToolCursors.PolygonLasso : ToolCursors.Lasso,
            _points.Count > 0 ? modes.Latched : SelectionModeState.Resolve(modes.Mode, modifiers)
        );
```

`WandToolController.cs`, after `SystemCursor` (a click tool: no gesture outlives the press):

```csharp
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        ToolCursors.ForSelection(ToolCursors.Wand, SelectionModeState.Resolve(modes.Mode, modifiers));
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor SelectionToolCursorTests --timeout 900`, then `bash tools/test.sh --project editor Marquee --timeout 900`, `... Lasso ...`, `... Wand ...`.
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/MarqueeToolController.cs src/Darkraise.Imaging.Editor/Tools/LassoToolController.cs src/Darkraise.Imaging.Editor/Tools/WandToolController.cs tests/Darkraise.Imaging.Editor.Tests/Tools/SelectionToolCursorTests.cs
git add src/Darkraise.Imaging.Editor/Tools/MarqueeToolController.cs src/Darkraise.Imaging.Editor/Tools/LassoToolController.cs src/Darkraise.Imaging.Editor/Tools/WandToolController.cs tests/Darkraise.Imaging.Editor.Tests/Tools/SelectionToolCursorTests.cs
git commit -m "feat(editor): badge selection tool cursors"
```

### Task 11: Move, hand, zoom and fixed-glyph cursors

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/MoveToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/HandToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/ZoomToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/CropToolController.cs`, `EyedropperToolController.cs`, `PaintBucketToolController.cs`, `GradientToolController.cs`, `ShapesToolController.cs` (one line each)
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorTableTests.cs`

**Interfaces:**
- Consumes: C6, C8.
- Produces: C10 (`HandToolController.IsDragging`).

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolCursorTableTests
{
    private static readonly CanvasViewState View = new(1.0, new PointD(0, 0));

    private static readonly KeyModifiers[] EveryChord =
    [
        KeyModifiers.None,
        KeyModifiers.Shift,
        KeyModifiers.Alt,
        KeyModifiers.Shift | KeyModifiers.Alt,
    ];

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static ToolCursor? Described(ToolId id, KeyModifiers held)
    {
        using var manager = new ToolManager(
            new CommandDispatcher(),
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null)
        );
        manager.Select(id);
        return manager.Active.CursorFor(held, View, 1.0);
    }

    [Theory]
    [InlineData(ToolId.Crop)]
    [InlineData(ToolId.Eyedropper)]
    [InlineData(ToolId.PaintBucket)]
    [InlineData(ToolId.Gradient)]
    [InlineData(ToolId.Shapes)]
    public void AFixedGlyphTool_ShowsItsCursorWhateverIsHeld(ToolId id)
    {
        var expected = id switch
        {
            ToolId.Crop => ToolCursors.Crop,
            ToolId.Eyedropper => ToolCursors.Eyedropper,
            ToolId.PaintBucket => ToolCursors.PaintBucket,
            _ => ToolCursors.Cross,
        };

        foreach (var held in EveryChord)
            Assert.Equal(expected, Described(id, held));
    }

    [Fact]
    public void Zoom_ShowsZoomOutWhileAltIsHeld()
    {
        Assert.Equal(ToolCursors.ZoomIn, Described(ToolId.Zoom, KeyModifiers.None));
        Assert.Equal(ToolCursors.ZoomIn, Described(ToolId.Zoom, KeyModifiers.Shift));
        Assert.Equal(ToolCursors.ZoomOut, Described(ToolId.Zoom, KeyModifiers.Alt));
        Assert.Equal(ToolCursors.ZoomOut, Described(ToolId.Zoom, KeyModifiers.Shift | KeyModifiers.Alt));
    }

    [Fact]
    public void Hand_GrabsWhileDragging()
    {
        var tool = new HandToolController();

        Assert.Equal(ToolCursors.Hand, tool.CursorFor(KeyModifiers.None, View, 1.0));
        tool.PointerDown(At(10, 10));
        Assert.True(tool.IsDragging);
        Assert.Equal(ToolCursors.HandGrab, tool.CursorFor(KeyModifiers.None, View, 1.0));
        tool.PointerUp(At(10, 10));
        Assert.Equal(ToolCursors.Hand, tool.CursorFor(KeyModifiers.None, View, 1.0));
    }

    private static MoveToolController ActiveMove()
    {
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => View,
                _ => { },
                new ToolColorState(),
                () => null,
                () => new LayerId(1),
                () => new FakeSelectionPort(),
                () => new FakeTransformPort()
            )
        );
        return tool;
    }

    [Fact]
    public void Move_ShowsTheDuplicateBadgeWhileAltIsHeldAtRest()
    {
        var tool = ActiveMove();

        Assert.Equal(ToolCursors.Move, tool.CursorFor(KeyModifiers.None, View, 1.0));
        Assert.Equal(ToolCursors.MoveDuplicate, tool.CursorFor(KeyModifiers.Alt, View, 1.0));
    }

    [Fact]
    public void Move_KeepsTheDuplicateBadgeAfterAltIsReleasedMidDrag()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        Assert.Equal(ToolCursors.MoveDuplicate, tool.CursorFor(KeyModifiers.None, View, 1.0));
    }

    [Fact]
    public void Move_DoesNotBadgeAPlainDragWhenAltIsPressedMidDrag()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10));

        Assert.Equal(ToolCursors.Move, tool.CursorFor(KeyModifiers.Alt, View, 1.0));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor ToolCursorTableTests --timeout 900`
Expected: build FAILS — `HandToolController.IsDragging` does not exist.

- [ ] **Step 3: Write the implementation**

`HandToolController.cs`, after `SystemCursor`:

```csharp
    public bool IsDragging => _dragAnchor is not null;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsDragging ? ToolCursors.HandGrab : ToolCursors.Hand;
```

`ZoomToolController.cs`, after `SystemCursor`:

```csharp
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        (modifiers & KeyModifiers.Alt) != 0 ? ToolCursors.ZoomOut : ToolCursors.ZoomIn;
```

`MoveToolController.cs`: add a field `private bool _duplicateFirst;` beside `_gesture`; in `PointerDown`, directly after `_gesture = start.Handle;`, add `_duplicateFirst = (e.Modifiers & KeyModifiers.Alt) != 0;`; after `SystemCursor` add:

```csharp
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        (_gesture is not null ? _duplicateFirst : (modifiers & KeyModifiers.Alt) != 0)
            ? ToolCursors.MoveDuplicate
            : ToolCursors.Move;
```

One line after `SystemCursor` in each remaining controller:

```csharp
    // CropToolController.cs
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Crop;
    // EyedropperToolController.cs
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Eyedropper;
    // PaintBucketToolController.cs
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.PaintBucket;
    // GradientToolController.cs and ShapesToolController.cs
    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Cross;
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor ToolCursorTableTests --timeout 900`, then `bash tools/test.sh --project editor Tools --timeout 1500`.
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/MoveToolController.cs src/Darkraise.Imaging.Editor/Tools/HandToolController.cs src/Darkraise.Imaging.Editor/Tools/ZoomToolController.cs src/Darkraise.Imaging.Editor/Tools/CropToolController.cs src/Darkraise.Imaging.Editor/Tools/EyedropperToolController.cs src/Darkraise.Imaging.Editor/Tools/PaintBucketToolController.cs src/Darkraise.Imaging.Editor/Tools/GradientToolController.cs src/Darkraise.Imaging.Editor/Tools/ShapesToolController.cs tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorTableTests.cs
git add src/Darkraise.Imaging.Editor/Tools tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorTableTests.cs
git commit -m "feat(editor): give each tool its glyph cursor"
```

### Task 12: Painting tool cursors

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Tools/BrushToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/SpotHealToolController.cs`
- Modify: `src/Darkraise.Imaging.Editor/Tools/CloneToolController.cs`
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/PaintingToolCursorTests.cs`

**Interfaces:**
- Consumes: C6, C8.
- Produces: C10 (`IsTipClamped`, Clone `HoverPoint`/`OutlineFor`).

**Implementer:** dforge:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 1 = 3

- [ ] **Step 1: Write the failing tests**

```csharp
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class PaintingToolCursorTests
{
    // At scale 1 a 20 px tip has a 10 DIP radius; at scale 0.1 it has 1 DIP, below the 3 DIP minimum.
    private static readonly CanvasViewState Near = new(1.0, new PointD(0, 0));
    private static readonly CanvasViewState Far = new(0.1, new PointD(0, 0));

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.None, KeyModifiers.None, 0);

    [Theory]
    [InlineData(ToolId.Brush, BrushToolKind.Brush)]
    [InlineData(ToolId.Pencil, BrushToolKind.Pencil)]
    [InlineData(ToolId.Eraser, BrushToolKind.Eraser)]
    public void ABrushTool_ShowsTheCrossWithItsOutline_AndItsGlyphWhenClamped(ToolId id, BrushToolKind kind)
    {
        var tool = new BrushToolController(id, kind, new BrushOptionsViewModel(id) { Size = 20 });
        tool.PointerMove(At(50, 50));

        Assert.False(tool.IsTipClamped(Near, 1.0));
        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.True(tool.IsTipClamped(Far, 1.0));
        Assert.Equal(ToolCursors.TipFor(id), tool.CursorFor(KeyModifiers.None, Far, 1.0));
    }

    [Theory]
    [InlineData(KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Shift | KeyModifiers.Alt)]
    public void ABrushToolsCursor_IgnoresModifiers(KeyModifiers held)
    {
        var tool = new BrushToolController(ToolId.Brush, BrushToolKind.Brush, new BrushOptionsViewModel { Size = 20 });

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(held, Near, 1.0));
        Assert.Equal(ToolCursors.BrushTip, tool.CursorFor(held, Far, 1.0));
    }

    [Fact]
    public void AClampedBrush_DrawsNoOutline()
    {
        var tool = new BrushToolController(ToolId.Brush, BrushToolKind.Brush, new BrushOptionsViewModel { Size = 20 });
        tool.PointerMove(At(50, 50));
        var near = new RecordingDrawingContext();
        var far = new RecordingDrawingContext();

        tool.PaintOverlay(near, Near, 1.0);
        tool.PaintOverlay(far, Far, 1.0);

        Assert.Single(near.Calls.OfType<RecordingDrawingContext.Ellipse>());
        Assert.Empty(far.Calls.OfType<RecordingDrawingContext.Ellipse>());
    }

    [Fact]
    public void SpotHeal_DecidesOnItsHealRadius()
    {
        var tool = new SpotHealToolController(ToolId.SpotHeal, new SpotHealOptionsViewModel { Size = 40 });

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.Equal(ToolCursors.HealTip, tool.CursorFor(KeyModifiers.None, new CanvasViewState(0.01, new PointD(0, 0)), 1.0));
    }

    [Theory]
    [InlineData(ToolId.Clone, BrushToolKind.CloneStamp)]
    [InlineData(ToolId.HealingBrush, BrushToolKind.HealingBrush)]
    public void ASourceTool_ShowsTheSourcePickerWhileAltIsHeld(ToolId id, BrushToolKind kind)
    {
        var tool = new CloneToolController(id, new CloneOptionsViewModel(id) { Size = 20 }, kind: kind);

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.None, Near, 1.0));
        Assert.Equal(ToolCursors.SourcePick, tool.CursorFor(KeyModifiers.Alt, Near, 1.0));
        Assert.Equal(ToolCursors.TipFor(id), tool.CursorFor(KeyModifiers.None, Far, 1.0));
    }

    [Fact]
    public void Clone_TracksAndDrawsItsTipOutline()
    {
        var tool = new CloneToolController(ToolId.Clone, new CloneOptionsViewModel { Size = 20 });

        Assert.Null(tool.OutlineFor(Near, 1.0));
        tool.PointerMove(At(50, 50));
        var outline = tool.OutlineFor(Near, 1.0);
        Assert.NotNull(outline);
        Assert.Equal(new PointD(50, 50), outline.Value.Center);
        Assert.Equal(10.0, outline.Value.RadiusPx);

        var dc = new RecordingDrawingContext();
        tool.PaintOverlay(dc, Near, 1.0);
        Assert.Single(dc.Calls.OfType<RecordingDrawingContext.Ellipse>());

        tool.PointerLeave();
        Assert.Null(tool.OutlineFor(Near, 1.0));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `bash tools/test.sh --project editor PaintingToolCursorTests --timeout 900`
Expected: build FAILS — `IsTipClamped` and `CloneToolController.OutlineFor` do not exist.

- [ ] **Step 3: Write the implementation**

`BrushToolController.cs`, after `PaintsOverlay`:

```csharp
    /// <summary>
    /// Whether the tip is too small on screen for its outline (spec §4): its radius would be raised to
    /// <see cref="MinOutlineRadiusPx"/>, so the tool's glyph shows instead of the outline and the cross.
    /// Independent of the hover point, because the cursor is decided before the pointer moves.
    /// </summary>
    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        options.Size / 2.0 * view.Scale / dpiScale < MinOutlineRadiusPx;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsTipClamped(view, dpiScale) ? ToolCursors.TipFor(id) : ToolCursors.Cross;
```

and make the first line of `PaintOverlay`'s body `if (IsTipClamped(view, dpiScale)) return;`.

`SpotHealToolController.cs`, after `PaintsOverlay`:

```csharp
    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        HealRadius() * view.Scale / dpiScale < BrushToolController.MinOutlineRadiusPx;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) =>
        IsTipClamped(view, dpiScale) ? ToolCursors.HealTip : ToolCursors.Cross;
```

and in `PaintOverlay` change `if (OutlineFor(view, dpiScale) is { } outline)` to `if (!IsTipClamped(view, dpiScale) && OutlineFor(view, dpiScale) is { } outline)` (the pending-stroke marks stay).

`CloneToolController.cs`:
- add `public PointD? HoverPoint { get; private set; }` beside `_hover`;
- in `PointerMove` and `PointerUp`, after `_hover = e.Document;`, add `HoverPoint = e.Document;`;
- in `Deactivate`, add `HoverPoint = null;`;
- add these members after `PaintsOverlay`:

```csharp
    public void PointerLeave() => HoverPoint = null;

    public bool IsTipClamped(CanvasViewState view, double dpiScale) =>
        options.Size / 2.0 * view.Scale / dpiScale < BrushToolController.MinOutlineRadiusPx;

    /// <summary>The tip outline in DIPs, as <c>BrushToolController.OutlineFor</c> computes its own.</summary>
    public (PointD Center, double RadiusPx)? OutlineFor(CanvasViewState view, double dpiScale)
    {
        if (HoverPoint is not { } point)
            return null;
        var physical = view.DocumentToScreen(point);
        var center = new PointD(physical.X / dpiScale, physical.Y / dpiScale);
        var radius = Math.Max(options.Size / 2.0 * view.Scale / dpiScale, BrushToolController.MinOutlineRadiusPx);
        return (center, radius);
    }

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale)
    {
        if (_stroke is null && (modifiers & KeyModifiers.Alt) != 0)
            return ToolCursors.SourcePick;
        return IsTipClamped(view, dpiScale) ? ToolCursors.TipFor(Id) : ToolCursors.Cross;
    }
```

- replace `PaintOverlay` with:

```csharp
    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(dc);
        var ink = new Color(255, 255, 255);
        if (!IsTipClamped(view, dpiScale) && OutlineFor(view, dpiScale) is { } outline)
            dc.DrawEllipse(
                (float)(outline.Center.X - outline.RadiusPx),
                (float)(outline.Center.Y - outline.RadiusPx),
                (float)(outline.RadiusPx * 2),
                (float)(outline.RadiusPx * 2),
                ink,
                1f
            );
        if (SourceMarkerFor(view, dpiScale) is not { } source)
            return;

        // DocumentToScreen answers in PHYSICAL device pixels and IDrawingContext draws in DIPs, so the
        // centre is divided here — the same conversion, and the same reason, as the brush outline's.
        var physical = view.DocumentToScreen(source);
        float cx = (float)(physical.X / dpiScale);
        float cy = (float)(physical.Y / dpiScale);
        dc.DrawLine(cx - (float)MarkerArmPx, cy, cx + (float)MarkerArmPx, cy, ink, 1f);
        dc.DrawLine(cx, cy - (float)MarkerArmPx, cx, cy + (float)MarkerArmPx, ink, 1f);
    }
```

If an existing test asserts that a clamped tip still paints its ring, it contradicts spec A4: change that assertion to the A4 rule and say so in the commit body.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `bash tools/test.sh --project editor PaintingToolCursorTests --timeout 900`, then `bash tools/test.sh --project editor Brush --timeout 900`, `... Clone ...`, `... SpotHeal ...`.
Expected: PASS.

- [ ] **Step 5: Format and commit**

```bash
csharpier format src/Darkraise.Imaging.Editor/Tools/BrushToolController.cs src/Darkraise.Imaging.Editor/Tools/SpotHealToolController.cs src/Darkraise.Imaging.Editor/Tools/CloneToolController.cs tests/Darkraise.Imaging.Editor.Tests/Tools/PaintingToolCursorTests.cs
git add src/Darkraise.Imaging.Editor/Tools/BrushToolController.cs src/Darkraise.Imaging.Editor/Tools/SpotHealToolController.cs src/Darkraise.Imaging.Editor/Tools/CloneToolController.cs tests/Darkraise.Imaging.Editor.Tests/Tools/PaintingToolCursorTests.cs
git commit -m "feat(editor): painting tools show cross or glyph"
```

### Task 13: Contact sheet and visual check

**Files:**
- Test: `tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorSheetTests.cs`

**Interfaces:**
- Consumes: C2 (`RenderGlyphPixels`, `GlyphFraction`, `GlyphInset`), C6.
- Produces: nothing.

**Implementer:** dforge:impl-sonnet-low
**Evaluation:** files 0 - spec 0 - coupling 1 - risk 0 = 1

- [ ] **Step 1: Write the test**

```csharp
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// Every tool cursor at 100, 150 and 200% on white, black and mid-grey, with the hotspot in red. Always checks
/// that each one rasterizes; writes the PNG only when DARKRAISE_CURSOR_SHEET names a path, for a person to look at.
/// </summary>
[Collection("ThemeManager")]
public sealed class ToolCursorSheetTests
{
    public ToolCursorSheetTests() => ThemeManager.Initialize();

    [Fact]
    public void EveryToolCursorRasterizesAtEveryScale()
    {
        int[] sizes = [32, 48, 64];
        byte[] backgrounds = [255, 0, 128];
        const int cell = 72;
        int width = cell * sizes.Length * backgrounds.Length;
        int height = cell * ToolCursors.All.Count;
        var sheet = new byte[width * height * 4];
        Array.Fill(sheet, (byte)200);

        for (int row = 0; row < ToolCursors.All.Count; row++)
        {
            var cursor = ToolCursors.All[row];
            for (int b = 0; b < backgrounds.Length; b++)
            {
                for (int s = 0; s < sizes.Length; s++)
                {
                    int size = sizes[s];
                    var pixels = CustomCursor.RenderGlyphPixels(cursor.Glyph, cursor.Badge, size);
                    Assert.Equal(size * size * 4, pixels.Length);
                    Assert.Contains(Enumerable.Range(0, size * size), i => pixels[i * 4 + 3] > 0);

                    int left = (b * sizes.Length + s) * cell + 4;
                    int top = row * cell + 4;
                    byte bg = backgrounds[b];
                    for (int y = 0; y < size; y++)
                    {
                        for (int x = 0; x < size; x++)
                        {
                            int src = (y * size + x) * 4;
                            int dst = ((top + y) * width + left + x) * 4;
                            int alpha = pixels[src + 3];
                            int under = bg * (255 - alpha) / 255;
                            sheet[dst] = (byte)(pixels[src + 2] + under);
                            sheet[dst + 1] = (byte)(pixels[src + 1] + under);
                            sheet[dst + 2] = (byte)(pixels[src] + under);
                            sheet[dst + 3] = 255;
                        }
                    }

                    float unit = size * CustomCursor.GlyphFraction / 24f;
                    int hx = Math.Clamp((int)MathF.Round(CustomCursor.GlyphInset + cursor.Hotspot.X * unit), 0, size - 1);
                    int hy = Math.Clamp((int)MathF.Round(CustomCursor.GlyphInset + cursor.Hotspot.Y * unit), 0, size - 1);
                    int hot = ((top + hy) * width + left + hx) * 4;
                    sheet[hot] = 255;
                    sheet[hot + 1] = 0;
                    sheet[hot + 2] = 0;
                }
            }
        }

        if (Environment.GetEnvironmentVariable("DARKRAISE_CURSOR_SHEET") is { Length: > 0 } path)
            File.WriteAllBytes(path, PngEncoder.EncodeRgba(sheet, width, height));
    }
}
```

- [ ] **Step 2: Run the test**

Run: `bash tools/test.sh --project editor ToolCursorSheetTests --timeout 900`
Expected: PASS.

- [ ] **Step 3: Write the sheet and look at it**

Run (Git Bash): `DARKRAISE_CURSOR_SHEET="$(cygpath -w "$TMP")/tool-cursors.png" bash tools/test.sh --project editor ToolCursorSheetTests --timeout 900`, then open the PNG with the Read tool.
Check, and record each in the plan's progress ledger (the `Task 13: complete` line): every glyph is black inside a visible white rim on white, black and grey; badges sit bottom-right and do not cover the hotspot; each red hotspot dot lies on the working point (pipette tip, bucket drip, wand sparkle, lasso tail, arrow tip, cross centre); nothing is clipped at the bitmap edge. A defect found here is fixed in the task that owns the code (hotspot values in `ToolCursor.cs`, layout in `CustomCursor.cs`) and the sheet is looked at again.

- [ ] **Step 4: Commit**

```bash
csharpier format tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorSheetTests.cs
git add tests/Darkraise.Imaging.Editor.Tests/Tools/ToolCursorSheetTests.cs
git commit -m "test(editor): render a tool cursor contact sheet"
```
