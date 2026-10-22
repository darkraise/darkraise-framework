# NodeGraph Canvas Core Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `NodeGraph`, an interactive node-graph / workflow editor control for the Win32UI framework, ported in spirit from xyflow — Spec 1 (canvas core) only.

**Architecture:** Node positions live in `float` graph space and are the single source of truth; the canvas computes each node's screen rectangle in float and rounds once when setting the hosted control's integer bounds, so precision is never lost. Each node host applies `ChildRenderTransform(zoom, zoom, 0, 0)` to its own children, so node content is measured at logical size and rendered scaled; the canvas itself carries no transform. Edges are not controls — the canvas paints them beneath the node children under a viewport transform.

**Tech Stack:** .NET 10 (`net10.0-windows`), C# latest, pure Win32 + Direct2D, zero third-party dependencies, xUnit for tests.

**Spec:** `docs/superpowers/specs/2026-08-04-win32ui-nodegraph-canvas-core-design.md`

**Reference implementation:** `C:\Repositories\Community\xyflow` — framework-agnostic core in `packages/system/src`.

## Global Constraints

- Target framework `net10.0-windows`; `Nullable enable`, `ImplicitUsings enable`, `LangVersion latest`.
- Zero third-party dependencies. Only the .NET BCL and the existing framework.
- NativeAOT compatible — the project sets `IsAotCompatible`; no reflection-based dynamic code.
- File-scoped namespaces throughout. Namespace for all new control code: `Darkraise.Win32UI.Controls`.
- Modern C#: primary constructors, collection expressions, `{ get; init; }` for immutable members.
- Format with `dotnet csharpier .` (printWidth 130) before every commit. Invoke as `csharpier`, not `dotnet csharpier`, if the standalone tool is on PATH.
- All user-facing code, comments, docs and commit messages in English.
- Conventional commits: `<type>(<scope>): <subject>`, subject ≤ 50 chars, imperative mood, no period. Scope for this work is `win32ui`.
- Comments only where the *why* is non-obvious. No comments restating what the code does, and no references to tasks or this plan.
- **The warning count must not increase.** The solution currently builds at exactly 394 warnings; every commit must hold at or below that number.
- **The full test suite must be green at every commit.** Run `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` and confirm 0 failures.
- After any `dotnet` session, run `dotnet build-server shutdown` and kill any `testhost` / `vstest.console` processes started, to avoid orphaned build hosts.
- Graph coordinates are `float`, never `double`. One graph unit equals one logical pixel at zoom 1.
- **Never read `Control.X/Y/Width/Height` back into the graph model.** The model is authoritative; control integers are derived render artifacts. This one-way flow is the precision invariant.

## Test Conventions

Every test file follows the existing Win32UI suite idiom:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphSomethingTests
{
    public NodeGraphSomethingTests() => ThemeManager.Initialize();

    [Fact]
    public void Behaviour_IsDescribedInTheName() { }
}
```

- `src/Darkraise.Win32UI/Darkraise.Win32UI.csproj:26` declares `InternalsVisibleTo Darkraise.Tests`, so tests may touch `internal` members directly.
- Controls are exercised **headlessly**, with no message loop. Set `IsVisualNode = true` and call `ArrangeOverride(new Rectangle(0, 0, w, h))` to lay a control out, then invoke `OnMouseDown` / `OnMouseMove` / `OnMouseUp` directly — they are `protected internal`.
- Render assertions use `RecordingDrawingContext` (`tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs`) with `VisualTreeRenderer.Render(control, ctx, w, h)`, then assert over `ctx.Rects` / recorded ops.
- Test-only accessors follow the `*ForTests()` / `*ForTest()` naming already used by `Chart.LegendItemRectsForTests()` and `Popover.GetTriggerScreenRectForTest()`.
- Run a single test class with `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphSomethingTests"`.

## File Structure

**Milestone A — core coordinate fix**

| File | Responsibility |
| --- | --- |
| `src/Darkraise.Win32UI/Core/CoordinateMapper.cs` | *(create)* Transform-aware control ↔ window ↔ HWND-client coordinate mapping |
| `src/Darkraise.Win32UI/Core/InputRouter.cs` | *(modify)* `ToLocal` delegates to the mapper |
| `src/Darkraise.Win32UI/Core/HitTestEngine.cs` | *(modify)* Walk in float, no integer division |
| `src/Darkraise.Win32UI/Controls/Popover.cs` | *(modify)* `FindHwndAncestor` carries accumulated scale |

**Milestone B — model, viewport, hosting** — all under `src/Darkraise.Win32UI/Controls/NodeGraph/`

| File | Responsibility |
| --- | --- |
| `GraphPoint.cs` | `readonly record struct (float X, float Y)` |
| `GraphViewport.cs` | `readonly record struct (float X, float Y, float Zoom)` plus `FitViewOptions` |
| `HandleKind.cs`, `HandleSide.cs`, `GraphEdgeRouting.cs` | Enums, one per file |
| `GraphHandle.cs` | Handle model: kind, side, alignment, offset |
| `GraphNode.cs` | Node model: identity, position, size, flags, handles |
| `GraphEdge.cs` | Edge model: endpoints, routing, stroke |
| `GraphConnection.cs` | `readonly record struct` describing a proposed link |
| `GraphNodeCollection.cs`, `GraphEdgeCollection.cs` | Owned collections: id uniqueness, cascade edge removal |
| `NodeGraph.cs` | Control shell: properties, collection wiring, lifecycle, paint orchestration |
| `NodeGraph.Viewport.cs` | Pan/zoom state, screen↔graph conversion, `FitView`, wheel |
| `GraphNodeHost.cs` | Internal host: chrome, child render transform, logical-size arrange, handle paint |
| `NodeTypeRegistry.cs` | Type-name → content factory table, built-in templates |

**Milestone C1 — edges, selection, drag, delete**

| File | Responsibility |
| --- | --- |
| `IEdgeRouter.cs` | `IEdgeRouter`, `EdgeRouteContext`, `EdgePath`, `EdgeSegment` |
| `StraightEdgeRouter.cs` | Straight router |
| `BezierEdgeRouter.cs` | Bezier and simple-bezier routers |
| `SmoothStepEdgeRouter.cs` | Smooth-step and step routers |
| `NodeGraph.EdgeRendering.cs` | Edge geometry cache, flattening, paint, hit-test |
| `NodeGraph.Selection.cs` | Selection set operations, marquee maths |
| `NodeGraph.Interaction.cs` | Pointer state machine, pan / click / marquee / edge-pick arbitration |
| `NodeGraph.NodeDrag.cs` | Node drag, multi-drag, snap offset, Escape cancel |
| `NodeGraph.Keyboard.cs` | Delete, nudge, Ctrl+A, Escape |
| `NodeGraphEvents.cs` | Event-args records |

**Milestone C2 — handles, connection, builder, demo**

| File | Responsibility |
| --- | --- |
| `NodeGraph.Connection.cs` | Drag-to-connect state machine, closest-handle snap, validation |
| `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs` | Fluent builder |
| `src/Darkraise.Win32UI/Builder/View.cs` | *(modify)* `View.NodeGraph()` factory |
| `samples/Darkraise.Win32UIDemo/Demos/` | Demo page |

---

# Milestone A — Phase 0: the coordinate fix

This milestone lands **alone**, with the full suite green, before any NodeGraph code exists. It fixes a real latent bug: `HitTestEngine` inverts `ChildRenderTransform` when choosing a target but `InputRouter.ToLocal` does not, so the two disagree under any scale.

---

### Task 1: CoordinateMapper

**Files:**
- Create: `src/Darkraise.Win32UI/Core/CoordinateMapper.cs`
- Test: `tests/Darkraise.Tests/Win32UI/CoordinateMapperTests.cs`

**Interfaces:**
- Consumes: `Control.GetChildRenderTransform()` (`src/Darkraise.Win32UI/Controls/Control.cs:1375`), `ChildRenderTransform` (`src/Darkraise.Win32UI/Controls/ChildRenderTransform.cs`), `Control.Parent`, `Control.X`, `Control.Y`, `Control.Handle`.
- Produces:
  - `internal static (float X, float Y) CoordinateMapper.ToWindow(Control control, float localX, float localY)`
  - `internal static (float X, float Y) CoordinateMapper.FromWindow(Control control, float windowX, float windowY)`
  - `internal static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) CoordinateMapper.ToHwndClient(Control control)`

**Background:** a container's `ChildRenderTransform` maps its children's coordinate space into its own by `parentLocal = childLocal * Scale + Offset`. To go the other way — parent-local down into child-local — invert the transform first, *then* subtract the child's `X`/`Y`. That is the order `HitTestEngine.cs:29-40` already uses, and the mapper must match it exactly.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/CoordinateMapperTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CoordinateMapperTests
{
    public CoordinateMapperTests() => ThemeManager.Initialize();

    /// <summary>A container that scales its children, standing in for a real scaling host.</summary>
    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    private static (ScalingHost Host, Panel Child) ScaledTree(float scale)
    {
        var host = new ScalingHost(scale) { X = 10, Y = 20, Width = 400, Height = 300, IsVisualNode = true };
        var child = new Panel { X = 5, Y = 7, Width = 100, Height = 50, IsVisualNode = true };
        host.Add(child);
        return (host, child);
    }

    [Fact]
    public void FromWindow_WithoutTransform_MatchesPlainOffsetSubtraction()
    {
        var outer = new Panel { X = 10, Y = 20, Width = 400, Height = 300, IsVisualNode = true };
        var inner = new Panel { X = 5, Y = 7, Width = 100, Height = 50, IsVisualNode = true };
        outer.Add(inner);

        var (x, y) = CoordinateMapper.FromWindow(inner, 100f, 100f);

        Assert.Equal(100f - 10f - 5f, x, 3);
        Assert.Equal(100f - 20f - 7f, y, 3);
    }

    [Fact]
    public void FromWindow_InvertsAncestorScale_BeforeSubtractingChildOffset()
    {
        var (host, child) = ScaledTree(2f);

        // Window point 110,120 is host-local 100,100; inverting the 2x scale gives
        // child-space 50,50; minus the child's own 5,7 origin gives 45,43.
        var (x, y) = CoordinateMapper.FromWindow(child, 110f, 120f);

        Assert.Equal(45f, x, 3);
        Assert.Equal(43f, y, 3);
    }

    [Fact]
    public void ToWindow_IsTheInverseOfFromWindow()
    {
        var (_, child) = ScaledTree(2f);

        var (wx, wy) = CoordinateMapper.ToWindow(child, 45f, 43f);
        var (lx, ly) = CoordinateMapper.FromWindow(child, wx, wy);

        Assert.Equal(110f, wx, 3);
        Assert.Equal(120f, wy, 3);
        Assert.Equal(45f, lx, 3);
        Assert.Equal(43f, ly, 3);
    }

    [Fact]
    public void RoundTrip_SurvivesNestedScales()
    {
        var outer = new ScalingHost(2f) { X = 3, Y = 4, Width = 800, Height = 600, IsVisualNode = true };
        var middle = new ScalingHost(0.5f) { X = 6, Y = 8, Width = 400, Height = 300, IsVisualNode = true };
        var leaf = new Panel { X = 9, Y = 11, Width = 50, Height = 25, IsVisualNode = true };
        outer.Add(middle);
        middle.Add(leaf);

        var (wx, wy) = CoordinateMapper.ToWindow(leaf, 12.5f, 17.25f);
        var (lx, ly) = CoordinateMapper.FromWindow(leaf, wx, wy);

        Assert.Equal(12.5f, lx, 3);
        Assert.Equal(17.25f, ly, 3);
    }

    [Fact]
    public void FromWindow_WithFractionalScale_KeepsSubPixelPrecision()
    {
        var (_, child) = ScaledTree(0.75f);

        var (x, _) = CoordinateMapper.FromWindow(child, 10f + 0.75f * (5f + 1f), 20f);

        Assert.Equal(1f, x, 3);
    }

    [Fact]
    public void ToHwndClient_AccumulatesScaleFromAncestors()
    {
        var (host, child) = ScaledTree(2f);
        host.IsVisualNode = true;

        var mapped = CoordinateMapper.ToHwndClient(child);

        Assert.Equal(2f, mapped.ScaleX, 3);
        Assert.Equal(2f, mapped.ScaleY, 3);
        // child origin in host space is 2 * (5,7) = (10,14), plus the host's own (10,20)
        Assert.Equal(20f, mapped.X, 3);
        Assert.Equal(34f, mapped.Y, 3);
    }

    [Fact]
    public void ToHwndClient_WithoutScalingAncestors_ReportsUnitScale()
    {
        var outer = new Panel { X = 10, Y = 20, Width = 400, Height = 300, IsVisualNode = true };
        var inner = new Panel { X = 5, Y = 7, Width = 100, Height = 50, IsVisualNode = true };
        outer.Add(inner);

        var mapped = CoordinateMapper.ToHwndClient(inner);

        Assert.Equal(1f, mapped.ScaleX, 3);
        Assert.Equal(1f, mapped.ScaleY, 3);
        Assert.Equal(15f, mapped.X, 3);
        Assert.Equal(27f, mapped.Y, 3);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CoordinateMapperTests"`

Expected: FAIL — the compiler cannot find `CoordinateMapper`.

- [ ] **Step 3: Implement the mapper**

Create `src/Darkraise.Win32UI/Core/CoordinateMapper.cs`:

```csharp
namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Maps points between a control's local space, its owning window's client space, and the
/// client space of the nearest ancestor that owns a native HWND. Every hop honours the
/// ancestor's <see cref="ChildRenderTransform"/>, so scaling containers stay consistent
/// between hit-testing, input delivery and popup placement.
/// </summary>
internal static class CoordinateMapper
{
    /// <summary>Map a point in <paramref name="control"/>'s local space up into window client space.</summary>
    internal static (float X, float Y) ToWindow(Control control, float localX, float localY)
    {
        float x = localX,
            y = localY;
        var current = control;
        while (current is not null and not Window)
        {
            x += current.X;
            y += current.Y;

            var parent = current.Parent;
            if (parent?.GetChildRenderTransform() is { } xf)
            {
                x = x * xf.ScaleX + xf.OffsetX;
                y = y * xf.ScaleY + xf.OffsetY;
            }

            current = parent;
        }

        return (x, y);
    }

    /// <summary>Map a point in window client space down into <paramref name="control"/>'s local space.</summary>
    internal static (float X, float Y) FromWindow(Control control, float windowX, float windowY)
    {
        var chain = BuildChain(control);
        float x = windowX,
            y = windowY;

        // Walk root-to-leaf: invert each container's child transform, then subtract the
        // child's own origin — the order HitTestEngine uses.
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var node = chain[i];
            if (node.Parent?.GetChildRenderTransform() is { } xf)
            {
                if (xf.ScaleX != 0f)
                    x = (x - xf.OffsetX) / xf.ScaleX;
                if (xf.ScaleY != 0f)
                    y = (y - xf.OffsetY) / xf.ScaleY;
            }

            x -= node.X;
            y -= node.Y;
        }

        return (x, y);
    }

    /// <summary>
    /// The nearest ancestor owning a native HWND, together with this control's origin in that
    /// ancestor's client space and the render scale accumulated along the way. Popup placement
    /// needs the scale so an anchor rect inside a scaled container is sized correctly.
    /// </summary>
    internal static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) ToHwndClient(Control control)
    {
        float x = 0f,
            y = 0f,
            sx = 1f,
            sy = 1f;
        var current = control;

        while (current is not null)
        {
            var parent = current.Parent;
            if (parent is null)
            {
                // The root's own origin still counts — the legacy walk accumulated it too.
                x += current.X;
                y += current.Y;
                break;
            }

            x += current.X;
            y += current.Y;

            if (parent.GetChildRenderTransform() is { } xf)
            {
                x = x * xf.ScaleX + xf.OffsetX;
                y = y * xf.ScaleY + xf.OffsetY;
                sx *= xf.ScaleX;
                sy *= xf.ScaleY;
            }

            if (!parent.IsVisualNode && parent.Handle != IntPtr.Zero)
                return (parent.Handle, x, y, sx, sy);

            current = parent;
        }

        return (IntPtr.Zero, x, y, sx, sy);
    }

    private static List<Control> BuildChain(Control control)
    {
        var chain = new List<Control>();
        var current = control;
        while (current is not null and not Window)
        {
            chain.Add(current);
            current = current.Parent;
        }

        return chain;
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CoordinateMapperTests"`

Expected: PASS, 7 tests.

If `ToHwndClient`'s expectations disagree with the existing `Popover.FindHwndAncestor` walk, read `src/Darkraise.Win32UI/Controls/Popover.cs:1037` and match its ancestor-termination condition exactly rather than changing the test — Task 4 replaces that method with this one, so the two must agree.

- [ ] **Step 5: Format, build and commit**

```bash
csharpier .
dotnet build "Darkraise Framework.slnx"
git add src/Darkraise.Win32UI/Core/CoordinateMapper.cs tests/Darkraise.Tests/Win32UI/CoordinateMapperTests.cs
git commit -m "feat(win32ui): add transform-aware CoordinateMapper"
```

Confirm the build's warning count is unchanged at 394.

---

### Task 2: InputRouter delivers transform-corrected coordinates

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/InputRouter.cs:749-763`
- Test: `tests/Darkraise.Tests/Win32UI/CoordinateMapperInputTests.cs`

**Interfaces:**
- Consumes: `CoordinateMapper.FromWindow` from Task 1.
- Produces: no new public surface. `InputRouter.ToLocal` keeps its signature `private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)`.

**This is the actual latent bug.** `HitTestEngine` finds the right control under a scaled container, then `ToLocal` hands it coordinates computed without the scale, so the control receives a point outside itself.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/CoordinateMapperInputTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CoordinateMapperInputTests
{
    public CoordinateMapperInputTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    private sealed class ProbeControl : Control
    {
        internal readonly List<(int X, int Y)> Downs = [];

        protected internal override void OnMouseDown(MouseButton button, int x, int y) => Downs.Add((x, y));
    }

    [Fact]
    public void HitTestAndCoordinateDelivery_AgreeUnderScale()
    {
        var host = new ScalingHost(2f) { X = 0, Y = 0, Width = 400, Height = 300, IsVisualNode = true };
        var probe = new ProbeControl { X = 10, Y = 10, Width = 40, Height = 20, IsVisualNode = true };
        host.Add(probe);

        // The probe's centre in child space is (30, 20); at 2x that is window point (60, 40).
        var hit = HitTestEngine.HitTest(host, 60, 40);
        Assert.Same(probe, hit);

        var (lx, ly) = CoordinateMapper.FromWindow(probe, 60f, 40f);

        // The delivered point must land inside the probe's own bounds.
        Assert.InRange(lx, 0f, probe.Width);
        Assert.InRange(ly, 0f, probe.Height);
        Assert.Equal(20f, lx, 3);
        Assert.Equal(10f, ly, 3);
    }

    [Fact]
    public void FromWindow_AtIdentity_MatchesLegacySubtraction()
    {
        var outer = new Panel { X = 17, Y = 23, Width = 400, Height = 300, IsVisualNode = true };
        var inner = new Panel { X = 4, Y = 6, Width = 100, Height = 50, IsVisualNode = true };
        var leaf = new Panel { X = 2, Y = 3, Width = 20, Height = 10, IsVisualNode = true };
        outer.Add(inner);
        inner.Add(leaf);

        var (x, y) = CoordinateMapper.FromWindow(leaf, 200f, 150f);

        Assert.Equal(200 - 17 - 4 - 2, (int)x);
        Assert.Equal(150 - 23 - 6 - 3, (int)y);
    }
}
```

If `HitTestEngine.HitTest` is not accessible with that exact signature, read `src/Darkraise.Win32UI/Core/HitTestEngine.cs` and use the real entry point; do not weaken the assertion.

- [ ] **Step 2: Run the test to verify the agreement test fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~CoordinateMapperInputTests"`

Expected: `FromWindow_AtIdentity_MatchesLegacySubtraction` passes; `HitTestAndCoordinateDelivery_AgreeUnderScale` passes only once Task 1 is in. Both must pass before continuing — they pin the behaviour that the `ToLocal` rewrite must preserve.

- [ ] **Step 3: Rewrite `ToLocal`**

In `src/Darkraise.Win32UI/Core/InputRouter.cs`, replace the body of `ToLocal` (currently at `:749-763`):

```csharp
    /// <summary>Convert window coordinates to control-local coordinates.</summary>
    private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)
    {
        var (x, y) = CoordinateMapper.FromWindow(control, windowX, windowY);
        return ((int)x, (int)y);
    }
```

Add `using Darkraise.Win32UI.Controls;` only if it is not already present — the file already lives in `Darkraise.Win32UI.Core`.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`

Expected: 0 failures. Integer arithmetic is exact in `float`, so at identity transform this is behaviour-preserving; any failure here is a genuine regression and must be understood, not patched around.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Core/InputRouter.cs tests/Darkraise.Tests/Win32UI/CoordinateMapperInputTests.cs
git commit -m "fix(win32ui): honour render transform in input routing"
```

---

### Task 3: HitTestEngine walks in float

**Files:**
- Modify: `src/Darkraise.Win32UI/Core/HitTestEngine.cs:23-77`
- Test: `tests/Darkraise.Tests/Win32UI/HitTestTransformTests.cs`

**Interfaces:**
- Consumes: nothing new.
- Produces: no signature change. The public entry point keeps its current name and parameter types; only the private recursion becomes `float`.

**Why:** the current inversion at `:32-34` divides integers, so at scale 3 a window point of 10 maps to 3 rather than 3.33, and the error compounds through nested containers.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/HitTestTransformTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HitTestTransformTests
{
    public HitTestTransformTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    [Fact]
    public void HitTest_AtFractionalScale_PicksTheCorrectChild()
    {
        var host = new ScalingHost(3f) { X = 0, Y = 0, Width = 600, Height = 400, IsVisualNode = true };
        var first = new Panel { X = 0, Y = 0, Width = 10, Height = 10, IsVisualNode = true };
        var second = new Panel { X = 10, Y = 0, Width = 10, Height = 10, IsVisualNode = true };
        host.Add(first);
        host.Add(second);

        // Child-space x = 29/3 = 9.67 lies in `first`; integer division would give 9 as well,
        // but x = 31/3 = 10.33 lies in `second` where integer division gives 10 — the boundary
        // is where truncation used to misattribute the hit.
        Assert.Same(first, HitTestEngine.HitTest(host, 29, 5));
        Assert.Same(second, HitTestEngine.HitTest(host, 31, 5));
    }

    [Fact]
    public void HitTest_AtIdentity_IsUnchanged()
    {
        var outer = new Panel { X = 0, Y = 0, Width = 200, Height = 200, IsVisualNode = true };
        var inner = new Panel { X = 20, Y = 30, Width = 40, Height = 40, IsVisualNode = true };
        outer.Add(inner);

        Assert.Same(inner, HitTestEngine.HitTest(outer, 25, 35));
        Assert.Same(outer, HitTestEngine.HitTest(outer, 5, 5));
    }
}
```

- [ ] **Step 2: Run to verify**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~HitTestTransformTests"`

Expected: `HitTest_AtIdentity_IsUnchanged` PASS. `HitTest_AtFractionalScale_PicksTheCorrectChild` may already pass at these values — if so, keep it as a regression guard and proceed; the point of the change is exactness, not a single failing case.

- [ ] **Step 3: Convert the recursion to float**

In `src/Darkraise.Win32UI/Core/HitTestEngine.cs`, change `HitTestChildren` to take `float x, float y`, invert the transform without the `!= 0` integer guards collapsing precision, and compare against child bounds in float:

```csharp
    private static Control? HitTestChildren(Control node, float x, float y)
    {
        if (node is ContainerControl container)
        {
            if (node.GetChildRenderTransform() is { } xf)
            {
                if (xf.ScaleX != 0f)
                    x = (x - xf.OffsetX) / xf.ScaleX;
                if (xf.ScaleY != 0f)
                    y = (y - xf.OffsetY) / xf.ScaleY;
            }

            for (int i = container.Children.Count - 1; i >= 0; i--)
            {
                var child = container.Children[i];
                if (!child.Visible || !child.IsVisualNode || child.IsHitTestTransparent)
                    continue;

                float localX = x - child.X;
                float localY = y - child.Y;

                if (localX >= 0f && localX < child.Width && localY >= 0f && localY < child.Height)
                {
                    if (child.IsHitTestVisible && child.ClaimsHitTestPoint((int)localX, (int)localY))
                        return child;

                    var deeper = HitTestChildren(child, localX, localY);
                    if (deeper is not null)
                        return deeper;
                }
            }
        }

        return null;
    }
```

**This block shows only the shape of the changed lines.** Port the existing loop body in full — including the `ClaimsHitTestPoint` early return, the deeper-hit return, the `IsHitTestVisible` self-return and the pass-through comment branch — changing only `int` to `float` and the two inversion lines. Read the whole method before editing. `ClaimsHitTestPoint` still takes `int`, so truncate at that boundary only.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`

Expected: 0 failures.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Core/HitTestEngine.cs tests/Darkraise.Tests/Win32UI/HitTestTransformTests.cs
git commit -m "fix(win32ui): hit-test transforms in float precision"
```

---

### Task 4: Popup placement honours ancestor scale

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/Popover.cs` — `FindHwndAncestor` at `:1037`, call sites at `:992`, `:1022`, `:1640`
- Test: `tests/Darkraise.Tests/Win32UI/PopoverScaledAnchorTests.cs`

**Interfaces:**
- Consumes: `CoordinateMapper.ToHwndClient` from Task 1.
- Produces: `FindHwndAncestor` changes shape to `private static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY)`. This is private, so no external contract changes. The whole Popover family — `Tooltip`, `ContextMenu`, `DropdownMenu`, `HoverCard`, `ComboBox` dropdown — inherits the fix.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/PopoverScaledAnchorTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PopoverScaledAnchorTests
{
    public PopoverScaledAnchorTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    [Fact]
    public void ToHwndClient_ScalesTriggerOffsetAndReportsScale()
    {
        var host = new ScalingHost(2f) { X = 0, Y = 0, Width = 400, Height = 300, IsVisualNode = true };
        var trigger = new Panel { X = 30, Y = 40, Width = 50, Height = 20, IsVisualNode = true };
        host.Add(trigger);

        var mapped = CoordinateMapper.ToHwndClient(trigger);

        Assert.Equal(60f, mapped.X, 3);
        Assert.Equal(80f, mapped.Y, 3);
        Assert.Equal(2f, mapped.ScaleX, 3);
        Assert.Equal(2f, mapped.ScaleY, 3);
    }

    [Fact]
    public void ToHwndClient_UnscaledTree_LeavesOffsetsUntouched()
    {
        var host = new Panel { X = 0, Y = 0, Width = 400, Height = 300, IsVisualNode = true };
        var trigger = new Panel { X = 30, Y = 40, Width = 50, Height = 20, IsVisualNode = true };
        host.Add(trigger);

        var mapped = CoordinateMapper.ToHwndClient(trigger);

        Assert.Equal(30f, mapped.X, 3);
        Assert.Equal(40f, mapped.Y, 3);
        Assert.Equal(1f, mapped.ScaleX, 3);
    }
}
```

- [ ] **Step 2: Run to verify they pass against Task 1's mapper**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~PopoverScaledAnchorTests"`

Expected: PASS. These pin the mapper's contract before `Popover` is rewired.

- [ ] **Step 3: Rewire `FindHwndAncestor`**

Read `src/Darkraise.Win32UI/Controls/Popover.cs:1037` and its full body first. Replace it with a delegation:

```csharp
    /// <summary>
    /// The nearest ancestor that owns its own native HWND, this control's position in that
    /// ancestor's client space, and the render scale accumulated along the way.
    /// </summary>
    private static (IntPtr Host, float X, float Y, float ScaleX, float ScaleY) FindHwndAncestor(Control control) =>
        Core.CoordinateMapper.ToHwndClient(control);
```

Then update the three call sites:
- `:992` — `var (hostHandle, ax, ay) = FindHwndAncestor(_target);` becomes `var (hostHandle, ax, ay, sx, sy) = FindHwndAncestor(_target);`, and the anchor rect's width and height must be multiplied by `sx` / `sy` before `DpiUtil.ToPhysical`, because a trigger inside a scaled container occupies `w * sx` device pixels.
- `:1022` — `FindHwndAncestor(_target).Host` needs no change.
- `:1640` — same destructuring change as `:992`; apply the same scale to the rect's extent.

Where the existing code does `DpiUtil.ToPhysical(w, hs)`, it becomes `DpiUtil.ToPhysical(w * sx, hs)`. Where it does `ax + localX`, the `localX` is in the trigger's own space and must be scaled too: `ax + localX * sx`.

- [ ] **Step 4: Run the full suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`

Expected: 0 failures. At unit scale every multiplication is by 1, so all existing popup tests must be untouched.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/Popover.cs tests/Darkraise.Tests/Win32UI/PopoverScaledAnchorTests.cs
git commit -m "fix(win32ui): scale popup anchors by ancestor transform"
```

- [ ] **Step 6: Close the milestone**

```bash
dotnet build "Darkraise Framework.slnx"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
dotnet build-server shutdown
```

Confirm 0 test failures and a warning count at or below 394. Milestone A is now complete and the framework is ready for a scaling consumer.

---

# Milestone B — model, viewport and node hosting

At the end of this milestone the demo can show nodes on a canvas that pans, zooms and fits to view, with real child controls inside each node. There are no edges yet.

---

### Task 5: Value types and enums

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphPoint.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphViewport.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/HandleKind.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/HandleSide.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdgeRouting.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphValueTypeTests.cs`

**Interfaces:**
- Produces: `GraphPoint(float X, float Y)`; `GraphViewport(float X, float Y, float Zoom)` with `GraphViewport.Identity`; `FitViewOptions` with `float Padding`; enums `HandleKind { Source, Target }`, `HandleSide { Left, Top, Right, Bottom }`, `GraphEdgeRouting { Bezier, SimpleBezier, Straight, Step, SmoothStep }`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphValueTypeTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphValueTypeTests
{
    [Fact]
    public void GraphViewport_Identity_IsOriginAtUnitZoom()
    {
        var vp = GraphViewport.Identity;

        Assert.Equal(0f, vp.X);
        Assert.Equal(0f, vp.Y);
        Assert.Equal(1f, vp.Zoom);
    }

    [Fact]
    public void GraphViewport_IsAValueTypeWithStructuralEquality()
    {
        Assert.Equal(new GraphViewport(3f, 4f, 2f), new GraphViewport(3f, 4f, 2f));
        Assert.NotEqual(new GraphViewport(3f, 4f, 2f), new GraphViewport(3f, 4f, 1f));
    }

    [Fact]
    public void GraphPoint_CarriesFloatCoordinates()
    {
        var p = new GraphPoint(1.25f, -2.5f);

        Assert.Equal(1.25f, p.X);
        Assert.Equal(-2.5f, p.Y);
    }

    [Fact]
    public void FitViewOptions_DefaultsToTenPercentPadding()
    {
        Assert.Equal(0.1f, new FitViewOptions().Padding, 4);
    }

    [Fact]
    public void RoutingEnum_DefaultsToBezier()
    {
        Assert.Equal(GraphEdgeRouting.Bezier, default);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphValueTypeTests"`

Expected: FAIL — none of these types exist.

- [ ] **Step 3: Create the types**

`GraphPoint.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>A point in graph space. One graph unit is one logical pixel at zoom 1.</summary>
public readonly record struct GraphPoint(float X, float Y);
```

`GraphViewport.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The canvas viewport: <c>screen = graph * Zoom + (X, Y)</c>. Mirrors xyflow's
/// <c>[tx, ty, k]</c> transform.
/// </summary>
public readonly record struct GraphViewport(float X, float Y, float Zoom)
{
    public static GraphViewport Identity => new(0f, 0f, 1f);
}

/// <summary>Options for <see cref="NodeGraph.FitView"/>.</summary>
public sealed class FitViewOptions
{
    /// <summary>Free space left around the graph, as a fraction of the viewport. Defaults to 10%.</summary>
    public float Padding { get; init; } = 0.1f;
}
```

`HandleKind.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Which end of a connection a handle can serve.</summary>
public enum HandleKind
{
    Source,
    Target,
}
```

`HandleSide.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>The node border a handle sits on.</summary>
public enum HandleSide
{
    Left,
    Top,
    Right,
    Bottom,
}
```

`GraphEdgeRouting.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Built-in edge path shapes, ported from xyflow.</summary>
public enum GraphEdgeRouting
{
    Bezier,
    SimpleBezier,
    Straight,
    Step,
    SmoothStep,
}
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphValueTypeTests"`

Expected: PASS, 5 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphValueTypeTests.cs
git commit -m "feat(win32ui): add NodeGraph value types and enums"
```

---

### Task 6: GraphHandle and GraphNode

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphHandle.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphModelTests.cs`

**Interfaces:**
- Consumes: `GraphPoint`, `HandleKind`, `HandleSide` from Task 5.
- Produces:
  - `GraphHandle` with `string Id`, `HandleKind Kind`, `HandleSide Side`, `float Alignment`, `GraphPoint Offset`, `bool Connectable`.
  - `GraphNode` with `string Id`, `string Type`, `float X`, `float Y`, `void SetPosition(float, float)`, `float? Width`, `float? Height`, `string? Label`, `object? Tag`, `bool Selected`, `bool Draggable`, `bool Selectable`, `bool Connectable`, `bool Deletable`, `bool Visible`, `IList<GraphHandle> Handles`, `float MeasuredWidth`, `float MeasuredHeight`, and `internal NodeGraph? Owner`.

**Change notification:** owner callbacks, not `INotifyPropertyChanged`. A node whose position changes calls `Owner?.OnNodeMoved(this)`; other visual property changes call `Owner?.OnNodeInvalidated(this)`. Task 9 defines those methods; until then they do not exist, so this task declares `Owner` and the call sites are added in Task 9. To keep each task independently green, **Task 6 stores `Owner` but does not call into it** — Step 3 below marks exactly where Task 9 adds the calls.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphModelTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphModelTests
{
    [Fact]
    public void Node_GetsAUniqueIdWhenNoneSupplied()
    {
        var a = new GraphNode();
        var b = new GraphNode();

        Assert.False(string.IsNullOrWhiteSpace(a.Id));
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Node_HonoursAnExplicitId()
    {
        Assert.Equal("start", new GraphNode { Id = "start" }.Id);
    }

    [Fact]
    public void Node_DefaultsToTheDefaultTypeAndPermissiveFlags()
    {
        var node = new GraphNode();

        Assert.Equal("default", node.Type);
        Assert.True(node.Draggable);
        Assert.True(node.Selectable);
        Assert.True(node.Connectable);
        Assert.True(node.Deletable);
        Assert.True(node.Visible);
        Assert.False(node.Selected);
        Assert.Null(node.Width);
        Assert.Null(node.Height);
    }

    [Fact]
    public void SetPosition_MovesBothAxesAtOnce()
    {
        var node = new GraphNode();

        node.SetPosition(12.5f, -3.25f);

        Assert.Equal(12.5f, node.X, 4);
        Assert.Equal(-3.25f, node.Y, 4);
    }

    [Fact]
    public void Node_StartsWithNoHandles()
    {
        Assert.Empty(new GraphNode().Handles);
    }

    [Fact]
    public void Handle_DefaultsToACentredConnectableRightSource()
    {
        var handle = new GraphHandle();

        Assert.Equal(HandleKind.Source, handle.Kind);
        Assert.Equal(HandleSide.Right, handle.Side);
        Assert.Equal(0.5f, handle.Alignment, 4);
        Assert.True(handle.Connectable);
        Assert.False(string.IsNullOrWhiteSpace(handle.Id));
    }

    [Fact]
    public void Handle_HonoursExplicitPlacement()
    {
        var handle = new GraphHandle
        {
            Id = "in",
            Kind = HandleKind.Target,
            Side = HandleSide.Left,
            Alignment = 0.25f,
            Offset = new GraphPoint(2f, -1f),
        };

        Assert.Equal("in", handle.Id);
        Assert.Equal(HandleKind.Target, handle.Kind);
        Assert.Equal(HandleSide.Left, handle.Side);
        Assert.Equal(0.25f, handle.Alignment, 4);
        Assert.Equal(new GraphPoint(2f, -1f), handle.Offset);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphModelTests"`

Expected: FAIL — `GraphNode` and `GraphHandle` do not exist.

- [ ] **Step 3: Create the model classes**

`GraphHandle.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A connection point on a node's border. Handles are not controls — the node host paints
/// them and the graph hit-tests them geometrically.
/// </summary>
public sealed class GraphHandle
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public HandleKind Kind { get; init; } = HandleKind.Source;

    public HandleSide Side { get; init; } = HandleSide.Right;

    /// <summary>Position along the side, 0 at the top or left corner and 1 at the bottom or right.</summary>
    public float Alignment { get; init; } = 0.5f;

    /// <summary>Extra displacement in graph units, applied after <see cref="Alignment"/>.</summary>
    public GraphPoint Offset { get; init; }

    public bool Connectable { get; set; } = true;
}
```

`GraphNode.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A node in a <see cref="NodeGraph"/>. Positions are floats in graph space and are the single
/// source of truth — the hosted control's integer bounds are derived from them, never the
/// other way round.
/// </summary>
public sealed class GraphNode
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>Selects the registered template that builds this node's content.</summary>
    public string Type { get; init; } = "default";

    private float _x;
    private float _y;

    public float X
    {
        get => _x;
        set => SetPosition(value, _y);
    }

    public float Y
    {
        get => _y;
        set => SetPosition(_x, value);
    }

    /// <summary>Move both axes at once, so a diagonal move produces a single notification.</summary>
    public void SetPosition(float x, float y)
    {
        if (_x == x && _y == y)
            return;
        _x = x;
        _y = y;
        // Task 9 adds: Owner?.OnNodeMoved(this);
    }

    /// <summary>Explicit width in graph units; null measures the content instead.</summary>
    public float? Width { get; set; }

    /// <summary>Explicit height in graph units; null measures the content instead.</summary>
    public float? Height { get; set; }

    public string? Label { get; set; }

    public object? Tag { get; set; }

    public bool Selected { get; set; }

    public bool Draggable { get; set; } = true;

    public bool Selectable { get; set; } = true;

    public bool Connectable { get; set; } = true;

    public bool Deletable { get; set; } = true;

    public bool Visible { get; set; } = true;

    public IList<GraphHandle> Handles { get; } = [];

    /// <summary>Content-measured width in graph units, populated by the host once materialised.</summary>
    public float MeasuredWidth { get; internal set; }

    /// <summary>Content-measured height in graph units, populated by the host once materialised.</summary>
    public float MeasuredHeight { get; internal set; }

    internal NodeGraph? Owner { get; set; }

    /// <summary>Effective size in graph units: the explicit size when set, otherwise the measured size.</summary>
    internal float EffectiveWidth => Width ?? MeasuredWidth;

    internal float EffectiveHeight => Height ?? MeasuredHeight;
}
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphModelTests"`

Expected: PASS, 7 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphModelTests.cs
git commit -m "feat(win32ui): add GraphNode and GraphHandle models"
```

---

### Task 7: GraphEdge and GraphConnection

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphConnection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeModelTests.cs`

**Interfaces:**
- Consumes: `GraphEdgeRouting` from Task 5.
- Produces:
  - `GraphEdge` with `string Id`, `string SourceId`, `string TargetId`, `string? SourceHandleId`, `string? TargetHandleId`, `GraphEdgeRouting Routing`, `IEdgeRouter? CustomRouter`, `bool Selected`, `bool Deletable`, `bool Animated`, `Color? Stroke`, `float StrokeWidth`.
  - `GraphConnection(string SourceId, string? SourceHandleId, string TargetId, string? TargetHandleId)`.

`CustomRouter` is typed `IEdgeRouter?`, which Task 13 defines. To keep this task independently compilable, declare the property in Task 13 instead — this task creates everything else and Task 13 adds the one property. Step 3 marks the spot.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeModelTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphEdgeModelTests
{
    [Fact]
    public void Edge_GetsAUniqueIdAndBezierRoutingByDefault()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };

        Assert.False(string.IsNullOrWhiteSpace(edge.Id));
        Assert.Equal(GraphEdgeRouting.Bezier, edge.Routing);
        Assert.Equal(2f, edge.StrokeWidth, 4);
        Assert.True(edge.Deletable);
        Assert.False(edge.Selected);
        Assert.False(edge.Animated);
        Assert.Null(edge.Stroke);
        Assert.Null(edge.SourceHandleId);
        Assert.Null(edge.TargetHandleId);
    }

    [Fact]
    public void Edge_CarriesExplicitEndpointsAndHandles()
    {
        var edge = new GraphEdge
        {
            Id = "e1",
            SourceId = "a",
            SourceHandleId = "out",
            TargetId = "b",
            TargetHandleId = "in",
            Routing = GraphEdgeRouting.SmoothStep,
        };

        Assert.Equal("e1", edge.Id);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("out", edge.SourceHandleId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal("in", edge.TargetHandleId);
        Assert.Equal(GraphEdgeRouting.SmoothStep, edge.Routing);
    }

    [Fact]
    public void Connection_IsAValueTypeWithStructuralEquality()
    {
        var one = new GraphConnection("a", "out", "b", "in");
        var two = new GraphConnection("a", "out", "b", "in");

        Assert.Equal(one, two);
        Assert.NotEqual(one, new GraphConnection("a", "out", "c", "in"));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeModelTests"`

Expected: FAIL — the types do not exist.

- [ ] **Step 3: Create the types**

`GraphConnection.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A proposed link, passed to validation and to <c>ConnectionCreating</c> before any
/// <see cref="GraphEdge"/> exists. Mirrors xyflow's <c>Connection</c>.
/// </summary>
public readonly record struct GraphConnection(string SourceId, string? SourceHandleId, string TargetId, string? TargetHandleId);
```

`GraphEdge.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A directed link between two nodes. Edges are not controls — the canvas paints them beneath
/// the node children under the viewport transform.
/// </summary>
public sealed class GraphEdge
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public required string SourceId { get; init; }

    public required string TargetId { get; init; }

    /// <summary>Which source handle to leave from; null uses the node's first source handle.</summary>
    public string? SourceHandleId { get; init; }

    /// <summary>Which target handle to arrive at; null uses the node's first target handle.</summary>
    public string? TargetHandleId { get; init; }

    public GraphEdgeRouting Routing { get; set; } = GraphEdgeRouting.Bezier;

    // Task 13 adds: public IEdgeRouter? CustomRouter { get; set; }

    public bool Selected { get; set; }

    public bool Deletable { get; set; } = true;

    /// <summary>Marching-dash animation, ticked by the graph's frame scheduler registration.</summary>
    public bool Animated { get; set; }

    /// <summary>Overrides the themed stroke colour when set.</summary>
    public Color? Stroke { get; set; }

    public float StrokeWidth { get; set; } = 2f;

    internal NodeGraph? Owner { get; set; }
}
```

If `required` on `SourceId` / `TargetId` conflicts with the test's object-initializer usage, keep it — the tests already supply both. If it produces a new compiler warning, drop `required` and default the properties to `string.Empty` instead; the warning budget is not negotiable.

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeModelTests"`

Expected: PASS, 3 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphEdgeModelTests.cs
git commit -m "feat(win32ui): add GraphEdge and GraphConnection models"
```

---

### Task 8: Owned collections with cascade removal

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeCollection.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdgeCollection.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphCollectionTests.cs`

**Interfaces:**
- Consumes: `GraphNode`, `GraphEdge`.
- Produces:
  - `GraphNodeCollection : Collection<GraphNode>` with `GraphNode? this[string id]` (indexer overload by id), `bool TryGet(string id, out GraphNode node)`.
  - `GraphEdgeCollection : Collection<GraphEdge>` with `GraphEdge? this[string id]`, `bool TryGet(string id, out GraphEdge edge)`.
  - Both throw `ArgumentException` on duplicate ids and set the item's `Owner`.
  - Removing a node removes its incident edges.

Because the collections need a back-reference to the graph to cascade, each takes an owner in its constructor: `internal GraphNodeCollection(NodeGraph owner)`. `NodeGraph` does not exist until Task 9, so this task creates a minimal `NodeGraph` shell containing only the two collection properties, and Task 9 grows it. That keeps every commit compiling.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphCollectionTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCollectionTests
{
    public NodeGraphCollectionTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodesOneEdge()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        graph.Nodes.Add(new GraphNode { Id = "b" });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });
        return graph;
    }

    [Fact]
    public void Nodes_RejectDuplicateIds()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });

        Assert.Throws<ArgumentException>(() => graph.Nodes.Add(new GraphNode { Id = "a" }));
    }

    [Fact]
    public void Edges_RejectDuplicateIds()
    {
        var graph = TwoNodesOneEdge();

        Assert.Throws<ArgumentException>(() => graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "b", TargetId = "a" }));
    }

    [Fact]
    public void Nodes_AreLookupableById()
    {
        var graph = TwoNodesOneEdge();

        Assert.Equal("a", graph.Nodes["a"]!.Id);
        Assert.Null(graph.Nodes["missing"]);
        Assert.True(graph.Nodes.TryGet("b", out var b));
        Assert.Equal("b", b.Id);
    }

    [Fact]
    public void AddingANode_SetsItsOwner()
    {
        var graph = new NodeGraph();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);

        Assert.Same(graph, node.Owner);
    }

    [Fact]
    public void RemovingANode_RemovesItsIncidentEdges()
    {
        var graph = TwoNodesOneEdge();

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RemovingANode_LeavesUnrelatedEdgesAlone()
    {
        var graph = TwoNodesOneEdge();
        graph.Nodes.Add(new GraphNode { Id = "c" });
        graph.Nodes.Add(new GraphNode { Id = "d" });
        graph.Edges.Add(new GraphEdge { Id = "e2", SourceId = "c", TargetId = "d" });

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Single(graph.Edges);
        Assert.Equal("e2", graph.Edges[0].Id);
    }

    [Fact]
    public void ClearingNodes_ClearsEdgesToo()
    {
        var graph = TwoNodesOneEdge();

        graph.Nodes.Clear();

        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RemovingANode_ClearsItsOwner()
    {
        var graph = TwoNodesOneEdge();
        var a = graph.Nodes["a"]!;

        graph.Nodes.Remove(a);

        Assert.Null(a.Owner);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCollectionTests"`

Expected: FAIL — `NodeGraph` does not exist.

- [ ] **Step 3: Create the collections and a minimal graph shell**

`GraphNodeCollection.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>
/// The nodes owned by a <see cref="NodeGraph"/>. Ids are unique, and removing a node also
/// removes every edge incident to it.
/// </summary>
public sealed class GraphNodeCollection(NodeGraph owner) : Collection<GraphNode>
{
    private readonly Dictionary<string, GraphNode> _byId = [];

    public GraphNode? this[string id] => _byId.GetValueOrDefault(id);

    public bool TryGet(string id, out GraphNode node) => _byId.TryGetValue(id, out node!);

    protected override void InsertItem(int index, GraphNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_byId.TryAdd(item.Id, item))
            throw new ArgumentException($"A node with id '{item.Id}' is already in the graph.", nameof(item));

        base.InsertItem(index, item);
        item.Owner = owner;
        owner.OnNodeAdded(item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byId.Remove(item.Id);
        base.RemoveItem(index);
        item.Owner = null;
        owner.OnNodeRemoved(item);
    }

    protected override void SetItem(int index, GraphNode item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var existing = this[index];
        if (ReferenceEquals(existing, item))
            return;

        bool sameId = string.Equals(existing.Id, item.Id, StringComparison.Ordinal);
        if (!sameId && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"A node with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        _byId[item.Id] = item;
        item.Owner = owner;

        // Identity in this model is the id string — edges reference SourceId/TargetId, never
        // object references. A same-id replacement leaves every incident edge resolvable, so
        // cascading would delete edges on a false premise.
        if (sameId)
        {
            owner.OnNodeReplaced(existing, item);
        }
        else
        {
            owner.OnNodeRemoved(existing);
            owner.OnNodeAdded(item);
        }
    }

    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();
        foreach (var node in removed)
        {
            node.Owner = null;
            owner.OnNodeRemoved(node);
        }
    }
}
```

`GraphEdgeCollection.cs` mirrors it without the cascade:

```csharp
namespace Darkraise.Win32UI.Controls;

using System.Collections.ObjectModel;

/// <summary>The edges owned by a <see cref="NodeGraph"/>. Ids are unique.</summary>
public sealed class GraphEdgeCollection(NodeGraph owner) : Collection<GraphEdge>
{
    private readonly Dictionary<string, GraphEdge> _byId = [];

    public GraphEdge? this[string id] => _byId.GetValueOrDefault(id);

    public bool TryGet(string id, out GraphEdge edge) => _byId.TryGetValue(id, out edge!);

    protected override void InsertItem(int index, GraphEdge item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_byId.TryAdd(item.Id, item))
            throw new ArgumentException($"An edge with id '{item.Id}' is already in the graph.", nameof(item));

        base.InsertItem(index, item);
        item.Owner = owner;
        owner.OnEdgeChanged(item);
    }

    protected override void RemoveItem(int index)
    {
        var item = this[index];
        _byId.Remove(item.Id);
        base.RemoveItem(index);
        item.Owner = null;
        owner.OnEdgeChanged(item);
    }

    protected override void SetItem(int index, GraphEdge item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var existing = this[index];
        if (!string.Equals(existing.Id, item.Id, StringComparison.Ordinal) && _byId.ContainsKey(item.Id))
            throw new ArgumentException($"An edge with id '{item.Id}' is already in the graph.", nameof(item));

        _byId.Remove(existing.Id);
        base.SetItem(index, item);
        existing.Owner = null;
        _byId[item.Id] = item;
        item.Owner = owner;
        // Both ids must be announced: the replaced edge's cached geometry is keyed by its own id.
        owner.OnEdgeChanged(existing);
        owner.OnEdgeChanged(item);
    }

    protected override void ClearItems()
    {
        var removed = this.ToArray();
        _byId.Clear();
        base.ClearItems();
        foreach (var edge in removed)
        {
            edge.Owner = null;
            owner.OnEdgeChanged(edge);
        }
    }
}
```

`NodeGraph.cs` — the minimal shell this task needs; Task 9 grows it:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// An interactive node-graph canvas. Nodes are hosted as real child controls positioned from
/// float graph coordinates; edges are painted by the canvas itself.
/// </summary>
public partial class NodeGraph : ContainerControl
{
    public NodeGraph()
    {
        UsesBoxModel = true;
        Focusable = true;
        Nodes = new GraphNodeCollection(this);
        Edges = new GraphEdgeCollection(this);
    }

    public GraphNodeCollection Nodes { get; }

    public GraphEdgeCollection Edges { get; }

    internal void OnNodeAdded(GraphNode node) => Invalidate();

    internal void OnNodeRemoved(GraphNode node)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            var edge = Edges[i];
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
                Edges.RemoveAt(i);
        }

        Invalidate();
    }

    internal void OnEdgeChanged(GraphEdge edge) => Invalidate();

    /// <summary>A node object was swapped for another carrying the same id. Its edges survive.</summary>
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode) => Invalidate();

    /// <summary>
    /// Node hosts are positioned from the model, not by a layout manager. The inherited
    /// container layout fills every child to the slot origin, which would pin every host to
    /// (0, 0) on each Add or Remove.
    /// </summary>
    public override void PerformLayout() => SyncNodeHostBounds();
}
```

`ClearItems` on the node collection raises `OnNodeRemoved` per node, which walks the edge list — correct, if slightly repetitive, and it keeps the cascade in one place.

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphCollectionTests"`

Expected: PASS, 8 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphCollectionTests.cs
git commit -m "feat(win32ui): add owned graph collections with cascade"
```

---

### Task 9: Viewport state and coordinate conversion

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (add properties and the node-change hooks)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNode.cs` (call the owner from `SetPosition`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphViewportTests.cs`

**Interfaces:**
- Consumes: `GraphViewport`, `FitViewOptions`, `GraphPoint`, `GraphNode`.
- Produces on `NodeGraph`:
  - `GraphViewport Viewport { get; set; }`
  - `float MinZoom { get; set; }` default `0.25f`; `float MaxZoom { get; set; }` default `4f`
  - `bool SnapToGrid { get; set; }` default `false`; `Size SnapGrid { get; set; }` default `15 x 15`
  - `GraphEdgeRouting ConnectionLineRouting { get; set; }` default `Bezier`
  - `Func<GraphConnection, bool>? IsValidConnection { get; set; }`
  - `bool FitViewOnLoad { get; set; }` default `false`
  - `GraphPoint ScreenToGraph(float screenX, float screenY)`
  - `GraphPoint GraphToScreen(float graphX, float graphY)`
  - `void SetViewport(GraphViewport viewport)` — clamps zoom
  - `void ZoomAt(float screenX, float screenY, float newZoom)` — keeps the graph point under the anchor fixed
  - `void ZoomIn()` / `void ZoomOut()` — step the preset ladder about the viewport centre
  - `void FitView(FitViewOptions? options = null)`
  - `internal void OnNodeMoved(GraphNode node)`, `internal void OnNodeInvalidated(GraphNode node)`

The zoom ladder is `[0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4]`, so the common cases render at crisp integer or half scales.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphViewportTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphViewportTests
{
    public NodeGraphViewportTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void Viewport_StartsAtIdentity()
    {
        Assert.Equal(GraphViewport.Identity, Canvas().Viewport);
    }

    [Fact]
    public void ScreenToGraph_AndBack_RoundTrips()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(30f, -40f, 2f));

        var g = graph.ScreenToGraph(130f, 60f);
        var s = graph.GraphToScreen(g.X, g.Y);

        Assert.Equal(50f, g.X, 3);
        Assert.Equal(50f, g.Y, 3);
        Assert.Equal(130f, s.X, 3);
        Assert.Equal(60f, s.Y, 3);
    }

    [Fact]
    public void SetViewport_ClampsZoomToTheConfiguredRange()
    {
        var graph = Canvas();

        graph.SetViewport(new GraphViewport(0f, 0f, 99f));
        Assert.Equal(graph.MaxZoom, graph.Viewport.Zoom, 3);

        graph.SetViewport(new GraphViewport(0f, 0f, 0.001f));
        Assert.Equal(graph.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomAt_KeepsTheGraphPointUnderTheAnchorFixed()
    {
        var graph = Canvas();
        var before = graph.ScreenToGraph(200f, 150f);

        graph.ZoomAt(200f, 150f, 2.5f);
        var after = graph.ScreenToGraph(200f, 150f);

        Assert.Equal(2.5f, graph.Viewport.Zoom, 3);
        Assert.Equal(before.X, after.X, 3);
        Assert.Equal(before.Y, after.Y, 3);
    }

    [Fact]
    public void ZoomIn_StepsTheLadderAndStopsAtMax()
    {
        var graph = Canvas();

        graph.ZoomIn();
        Assert.Equal(1.25f, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 20; i++)
            graph.ZoomIn();

        Assert.Equal(graph.MaxZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void ZoomOut_StepsTheLadderAndStopsAtMin()
    {
        var graph = Canvas();

        graph.ZoomOut();
        Assert.Equal(0.75f, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 20; i++)
            graph.ZoomOut();

        Assert.Equal(graph.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void FitView_CentresTheGraphAndLeavesPadding()
    {
        var graph = Canvas(800, 600);
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 100f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 100f, Width = 100f, Height = 100f });

        graph.FitView();

        // Graph bounds are 400 x 200. With 10% padding the usable viewport is 640 x 480,
        // so the limiting axis is x: 640 / 400 = 1.6.
        Assert.Equal(1.6f, graph.Viewport.Zoom, 2);

        // The graph's centre (200, 100) must land at the viewport centre (400, 300).
        var centre = graph.GraphToScreen(200f, 100f);
        Assert.Equal(400f, centre.X, 1);
        Assert.Equal(300f, centre.Y, 1);
    }

    [Fact]
    public void FitView_WithNoNodes_IsANoOp()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(5f, 6f, 2f));

        graph.FitView();

        Assert.Equal(new GraphViewport(5f, 6f, 2f), graph.Viewport);
    }

    [Fact]
    public void FitView_ClampsToMaxZoomForATinyGraph()
    {
        var graph = Canvas(800, 600);
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 10f, Height = 10f });

        graph.FitView();

        Assert.Equal(graph.MaxZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void MovingANode_NotifiesTheOwner()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);

        node.SetPosition(40f, 50f);

        Assert.Equal(1, graph.NodeMovedCountForTests);
    }

    [Fact]
    public void Defaults_MatchTheSpecifiedValues()
    {
        var graph = Canvas();

        Assert.Equal(0.25f, graph.MinZoom, 3);
        Assert.Equal(4f, graph.MaxZoom, 3);
        Assert.False(graph.SnapToGrid);
        Assert.Equal(15, graph.SnapGrid.Width);
        Assert.Equal(15, graph.SnapGrid.Height);
        Assert.Equal(GraphEdgeRouting.Bezier, graph.ConnectionLineRouting);
        Assert.False(graph.FitViewOnLoad);
        Assert.Null(graph.IsValidConnection);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphViewportTests"`

Expected: FAIL — no viewport members exist.

- [ ] **Step 3: Add the viewport partial**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Viewport.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

public partial class NodeGraph
{
    private static readonly float[] ZoomLadder = [0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 3f, 4f];

    private GraphViewport _viewport = GraphViewport.Identity;

    /// <summary>The pan and zoom transform: <c>screen = graph * Zoom + (X, Y)</c>.</summary>
    public GraphViewport Viewport
    {
        get => _viewport;
        set => SetViewport(value);
    }

    public float MinZoom { get; set; } = 0.25f;

    public float MaxZoom { get; set; } = 4f;

    public bool SnapToGrid { get; set; }

    public Size SnapGrid { get; set; } = new(15, 15);

    public GraphEdgeRouting ConnectionLineRouting { get; set; } = GraphEdgeRouting.Bezier;

    /// <summary>Final say on whether a proposed link may be created. Runs after structural checks.</summary>
    public Func<GraphConnection, bool>? IsValidConnection { get; set; }

    public bool FitViewOnLoad { get; set; }

    internal int NodeMovedCountForTests { get; private set; }

    public GraphPoint ScreenToGraph(float screenX, float screenY) =>
        new((screenX - _viewport.X) / _viewport.Zoom, (screenY - _viewport.Y) / _viewport.Zoom);

    public GraphPoint GraphToScreen(float graphX, float graphY) =>
        new(graphX * _viewport.Zoom + _viewport.X, graphY * _viewport.Zoom + _viewport.Y);

    public void SetViewport(GraphViewport viewport)
    {
        float zoom = Math.Clamp(viewport.Zoom, MinZoom, MaxZoom);
        var clamped = viewport with { Zoom = zoom };
        if (clamped == _viewport)
            return;

        _viewport = clamped;
        SyncNodeHostBounds();
        InvalidateEdgeGeometry();
        Invalidate();
    }

    /// <summary>Zoom about a screen anchor, keeping the graph point under it stationary.</summary>
    public void ZoomAt(float screenX, float screenY, float newZoom)
    {
        float zoom = Math.Clamp(newZoom, MinZoom, MaxZoom);
        var anchor = ScreenToGraph(screenX, screenY);
        SetViewport(new GraphViewport(screenX - anchor.X * zoom, screenY - anchor.Y * zoom, zoom));
    }

    public void ZoomIn() => ZoomAt(Width / 2f, Height / 2f, NextLadderStep(_viewport.Zoom, up: true));

    public void ZoomOut() => ZoomAt(Width / 2f, Height / 2f, NextLadderStep(_viewport.Zoom, up: false));

    private static float NextLadderStep(float current, bool up)
    {
        const float epsilon = 0.001f;
        if (up)
        {
            foreach (float step in ZoomLadder)
                if (step > current + epsilon)
                    return step;
            return ZoomLadder[^1];
        }

        for (int i = ZoomLadder.Length - 1; i >= 0; i--)
            if (ZoomLadder[i] < current - epsilon)
                return ZoomLadder[i];
        return ZoomLadder[0];
    }

    /// <summary>Frame the whole graph in the viewport, leaving <see cref="FitViewOptions.Padding"/> free.</summary>
    public void FitView(FitViewOptions? options = null)
    {
        if (Nodes.Count == 0 || Width <= 0 || Height <= 0)
            return;

        float padding = options?.Padding ?? new FitViewOptions().Padding;
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;

        foreach (var node in Nodes)
        {
            if (!node.Visible)
                continue;
            minX = Math.Min(minX, node.X);
            minY = Math.Min(minY, node.Y);
            maxX = Math.Max(maxX, node.X + node.EffectiveWidth);
            maxY = Math.Max(maxY, node.Y + node.EffectiveHeight);
        }

        if (minX > maxX || minY > maxY)
            return;

        float boundsW = Math.Max(maxX - minX, 1f);
        float boundsH = Math.Max(maxY - minY, 1f);
        float availableW = Width * (1f - 2f * padding);
        float availableH = Height * (1f - 2f * padding);
        float zoom = Math.Clamp(Math.Min(availableW / boundsW, availableH / boundsH), MinZoom, MaxZoom);

        float centreX = (minX + maxX) / 2f;
        float centreY = (minY + maxY) / 2f;
        SetViewport(new GraphViewport(Width / 2f - centreX * zoom, Height / 2f - centreY * zoom, zoom));
    }

    internal void OnNodeMoved(GraphNode node)
    {
        NodeMovedCountForTests++;
        SyncNodeHostBounds(node);
        InvalidateEdgeGeometryFor(node);
        Invalidate();
    }

    internal void OnNodeInvalidated(GraphNode node) => Invalidate();
}
```

`SyncNodeHostBounds`, `InvalidateEdgeGeometry` and `InvalidateEdgeGeometryFor` do not exist yet. Add them to `NodeGraph.cs` now as no-op stubs so this task compiles and is independently green — Task 10 implements `SyncNodeHostBounds` and Task 16 implements the edge-geometry pair:

```csharp
    private void SyncNodeHostBounds() { }

    private void SyncNodeHostBounds(GraphNode node) { }

    private void InvalidateEdgeGeometry() { }

    private void InvalidateEdgeGeometryFor(GraphNode node) { }
```

- [ ] **Step 4: Wire the node change notification**

In `GraphNode.SetPosition`, replace the `// Task 9 adds:` comment with the real call:

```csharp
        Owner?.OnNodeMoved(this);
```

- [ ] **Step 5: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphViewportTests"`

Expected: PASS, 11 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphViewportTests.cs
git commit -m "feat(win32ui): add NodeGraph viewport and zoom ladder"
```

---

### Task 10: GraphNodeHost — the scaling node container

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (implement `SyncNodeHostBounds`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs`

**Interfaces:**
- Consumes: `GraphNode`, `NodeGraph.GraphToScreen`, `ChildRenderTransform`, `BoxStyle`.
- Produces:
  - `internal sealed class GraphNodeHost : ContainerControl` with `internal GraphNode Node { get; }`, `internal void SyncBounds(NodeGraph graph)`, and an override of `GetChildRenderTransform()` returning `(zoom, zoom, 0, 0)`.
  - On `NodeGraph`: `internal GraphNodeHost? HostFor(GraphNode node)`, `private void SyncNodeHostBounds()`, `private void SyncNodeHostBounds(GraphNode node)`.

**The two invariants this task must hold.** The host's integer bounds are the node's screen rectangle rounded exactly once. Its children are always arranged into `(0, 0, logicalWidth, logicalHeight)` regardless of zoom, so zoom never re-lays-out content — the scale is purely a render-time transform.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHostTests
{
    public NodeGraphHostTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void HostBounds_TrackTheNodeScreenRectangle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 20f, Y = 30f, Width = 120f, Height = 60f };
        graph.Nodes.Add(node);

        var host = graph.HostFor(node);
        Assert.NotNull(host);
        Assert.Equal(20, host!.X);
        Assert.Equal(30, host.Y);
        Assert.Equal(120, host.Width);
        Assert.Equal(60, host.Height);
    }

    [Fact]
    public void HostBounds_ScaleAndTranslateWithTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 20f, Y = 30f, Width = 120f, Height = 60f };
        graph.Nodes.Add(node);

        graph.SetViewport(new GraphViewport(10f, -5f, 2f));

        var host = graph.HostFor(node)!;
        Assert.Equal(50, host.X); // 20 * 2 + 10
        Assert.Equal(55, host.Y); // 30 * 2 - 5
        Assert.Equal(240, host.Width);
        Assert.Equal(120, host.Height);
    }

    [Fact]
    public void HostBounds_RoundOnceSoFractionalPositionsDoNotDrift()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 10.4f, Y = 10.4f, Width = 100f, Height = 100f };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 4f));

        // 10.4 * 4 = 41.6, which rounds to 42. Quantising the position first would give 40.
        Assert.Equal(42, graph.HostFor(node)!.X);
    }

    [Fact]
    public void Host_ExposesTheZoomAsItsChildRenderTransform()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        var xf = graph.HostFor(node)!.GetChildRenderTransform();

        Assert.NotNull(xf);
        Assert.Equal(2f, xf!.Value.ScaleX, 3);
        Assert.Equal(2f, xf.Value.ScaleY, 3);
        Assert.Equal(0f, xf.Value.OffsetX, 3);
        Assert.Equal(0f, xf.Value.OffsetY, 3);
    }

    [Fact]
    public void HostChildren_StayArrangedAtLogicalSizeUnderZoom()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f };
        graph.Nodes.Add(node);
        var host = graph.HostFor(node)!;
        var content = new Panel { IsVisualNode = true };
        host.Add(content);

        graph.SetViewport(new GraphViewport(0f, 0f, 3f));
        host.PerformLayout();

        // The host is 300 x 150 on screen, but its content is still laid out at 100 x 50.
        Assert.Equal(300, host.Width);
        Assert.Equal(100, content.Width);
        Assert.Equal(50, content.Height);
    }

    [Fact]
    public void RemovingANode_DetachesItsHost()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Width = 50f, Height = 50f };
        graph.Nodes.Add(node);
        Assert.NotNull(graph.HostFor(node));

        graph.Nodes.Remove(node);

        Assert.Null(graph.HostFor(node));
        Assert.Empty(graph.Children);
    }

    [Fact]
    public void HiddenNode_HasAnInvisibleHost()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Width = 50f, Height = 50f, Visible = false };
        graph.Nodes.Add(node);

        Assert.False(graph.HostFor(node)!.Visible);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHostTests"`

Expected: FAIL — `HostFor` and `GraphNodeHost` do not exist.

- [ ] **Step 3: Create the host**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Hosts one <see cref="GraphNode"/>'s content. Its own bounds are the node's screen rectangle,
/// rounded once; its children are always arranged at the node's logical size and scaled to the
/// viewport zoom by <see cref="GetChildRenderTransform"/>, so zooming never re-lays-out content.
/// </summary>
internal sealed class GraphNodeHost : ContainerControl
{
    internal GraphNodeHost(GraphNode node)
    {
        Node = node;
        UsesBoxModel = true;
        IsVisualNode = true;
    }

    internal GraphNode Node { get; }

    private float _zoom = 1f;

    private float _logicalWidth;

    private float _logicalHeight;

    internal override ChildRenderTransform? GetChildRenderTransform() => new(_zoom, _zoom, 0f, 0f);

    /// <summary>Recompute this host's screen rectangle from the model. Rounds exactly once.</summary>
    internal void SyncBounds(NodeGraph graph)
    {
        _zoom = graph.Viewport.Zoom;
        float previousWidth = _logicalWidth;
        float previousHeight = _logicalHeight;
        _logicalWidth = Node.EffectiveWidth;
        _logicalHeight = Node.EffectiveHeight;

        // Content is added before its logical size is known, so it would otherwise stay
        // arranged at 0 x 0 forever in production.
        if (_logicalWidth != previousWidth || _logicalHeight != previousHeight)
            PerformLayout();

        var origin = graph.GraphToScreen(Node.X, Node.Y);
        X = (int)MathF.Round(origin.X);
        Y = (int)MathF.Round(origin.Y);
        Width = (int)MathF.Round(_logicalWidth * _zoom);
        Height = (int)MathF.Round(_logicalHeight * _zoom);
        Visible = Node.Visible;
    }

    /// <summary>
    /// Children occupy the node's logical box, never the scaled one — the child render transform
    /// does the scaling at paint time.
    /// </summary>
    public override void PerformLayout()
    {
        int w = (int)MathF.Round(_logicalWidth);
        int h = (int)MathF.Round(_logicalHeight);
        foreach (var child in Children)
            child.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceRaised,
            BorderColor = Node.Selected ? Tokens.Primary.Base : Tokens.Border,
            BorderWidth = Node.Selected ? 2f : 1f,
            Radius = new CornerRadius(6f),
            ClipChildren = true,
        };
}
```

If `ComputeBoxStyle`'s member names do not match `BoxStyle` exactly, read `src/Darkraise.Win32UI/Graphics/BoxStyle.cs` and use the real ones. `ClipChildren` defaults to `true` there and `ClipContent` to `false`, which is exactly what the handle overhang in Task 22 depends on — do not set `ClipContent`.

- [ ] **Step 4: Wire hosts into the graph**

In `NodeGraph.cs`, add the host table and implement the sync methods:

```csharp
    private readonly Dictionary<string, GraphNodeHost> _hosts = [];

    internal GraphNodeHost? HostFor(GraphNode node) => _hosts.GetValueOrDefault(node.Id);

    private void SyncNodeHostBounds()
    {
        foreach (var host in _hosts.Values)
            host.SyncBounds(this);
    }

    private void SyncNodeHostBounds(GraphNode node)
    {
        if (_hosts.TryGetValue(node.Id, out var host))
            host.SyncBounds(this);
    }
```

Then grow `OnNodeAdded` and `OnNodeRemoved`:

```csharp
    internal void OnNodeAdded(GraphNode node)
    {
        var host = new GraphNodeHost(node);
        _hosts[node.Id] = host;
        Add(host);
        host.SyncBounds(this);
        Invalidate();
    }

    internal void OnNodeRemoved(GraphNode node)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            var edge = Edges[i];
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
                Edges.RemoveAt(i);
        }

        if (_hosts.Remove(node.Id, out var host))
        {
            Remove(host);
            host.Dispose();
        }

        Invalidate();
    }
```

Also grow `OnNodeReplaced`, so a same-id replacement swaps its host rather than keeping the old object's:

```csharp
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode)
    {
        if (_hosts.Remove(oldNode.Id, out var oldHost))
        {
            Remove(oldHost);
            oldHost.Dispose();
        }

        var host = new GraphNodeHost(newNode);
        _hosts[newNode.Id] = host;
        Add(host);
        host.SyncBounds(this);
        Invalidate();
    }
```

This is `OnNodeRemoved`'s host block followed by `OnNodeAdded`'s, minus the edge cascade — the edges belong to the id, which did not change. Task 11's content materialisation then applies to the new object, and Tasks 16 and 18 add the geometry and selection lines.

A node with neither an explicit size nor measured content has `EffectiveWidth` of 0, so the host collapses. Task 11 populates `MeasuredWidth` / `MeasuredHeight` when content is built; until then, tests supply explicit sizes.

- [ ] **Step 5: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHostTests"`

Expected: PASS, 7 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphHostTests.cs
git commit -m "feat(win32ui): host graph nodes with per-node zoom transform"
```

---

### Task 11: Node type registry and built-in templates

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeTypeRegistry.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (registration API, content materialisation)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphRegistryTests.cs`

**Interfaces:**
- Consumes: `GraphNode`, `GraphHandle`, `GraphNodeHost`, the `View` fluent builder.
- Produces:
  - `internal sealed class NodeTypeRegistry` with `void Register(string type, Func<GraphNode, Control> factory, IReadOnlyList<GraphHandle>? defaultHandles)`, `bool TryGet(string type, out NodeTypeRegistration registration)`.
  - `internal readonly record struct NodeTypeRegistration(Func<GraphNode, Control> Factory, IReadOnlyList<GraphHandle>? DefaultHandles)`.
  - On `NodeGraph`: `public void RegisterNodeType(string type, Func<GraphNode, Control> contentFactory, IReadOnlyList<GraphHandle>? defaultHandles = null)`.

**Lifecycle:** content is built once, when the node is added; it is disposed when the node is removed. `Type` is init-only, so there is no re-templating path. Default handles from the registration apply only when `node.Handles` is empty.

**Built-ins**, registered in the `NodeGraph` constructor: `"default"` (a label card with a target handle on the left and a source handle on the right), `"input"` (source only), `"output"` (target only).

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphRegistryTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphRegistryTests
{
    public NodeGraphRegistryTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    [Fact]
    public void BuiltInTypes_AreRegisteredOutOfTheBox()
    {
        var graph = Canvas();

        graph.Nodes.Add(new GraphNode { Id = "a", Type = "default" });
        graph.Nodes.Add(new GraphNode { Id = "b", Type = "input" });
        graph.Nodes.Add(new GraphNode { Id = "c", Type = "output" });

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
        Assert.NotEmpty(graph.HostFor(graph.Nodes["b"]!)!.Children);
        Assert.NotEmpty(graph.HostFor(graph.Nodes["c"]!)!.Children);
    }

    [Fact]
    public void DefaultType_GetsATargetLeftAndASourceRightHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };

        graph.Nodes.Add(node);

        Assert.Equal(2, node.Handles.Count);
        Assert.Contains(node.Handles, h => h.Kind == HandleKind.Target && h.Side == HandleSide.Left);
        Assert.Contains(node.Handles, h => h.Kind == HandleKind.Source && h.Side == HandleSide.Right);
    }

    [Fact]
    public void InputType_GetsOnlyASourceHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Type = "input" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleKind.Source, node.Handles[0].Kind);
    }

    [Fact]
    public void OutputType_GetsOnlyATargetHandle()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", Type = "output" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleKind.Target, node.Handles[0].Kind);
    }

    [Fact]
    public void ExplicitHandles_SuppressTheRegistrationDefaults()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a" };
        node.Handles.Add(new GraphHandle { Id = "only", Kind = HandleKind.Source, Side = HandleSide.Bottom });

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal("only", node.Handles[0].Id);
    }

    [Fact]
    public void CustomType_BuildsItsContentThroughTheRegisteredFactory()
    {
        var graph = Canvas();
        int built = 0;
        graph.RegisterNodeType(
            "decision",
            node =>
            {
                built++;
                return View.Label(node.Label ?? "?").Build();
            }
        );

        graph.Nodes.Add(new GraphNode { Id = "a", Type = "decision", Label = "Approve?" });

        Assert.Equal(1, built);
        Assert.Single(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void CustomType_AppliesItsDefaultHandles()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "decision",
            _ => View.Label("x").Build(),
            [new GraphHandle { Kind = HandleKind.Target, Side = HandleSide.Top }]
        );
        var node = new GraphNode { Id = "a", Type = "decision" };

        graph.Nodes.Add(node);

        Assert.Single(node.Handles);
        Assert.Equal(HandleSide.Top, node.Handles[0].Side);
    }

    [Fact]
    public void UnknownType_FallsBackToTheDefaultTemplate()
    {
        var graph = Canvas();

        graph.Nodes.Add(new GraphNode { Id = "a", Type = "nope" });

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void ContentIsBuiltOnceAndSurvivesAViewportChange()
    {
        var graph = Canvas();
        int built = 0;
        graph.RegisterNodeType(
            "counted",
            _ =>
            {
                built++;
                return View.Label("x").Build();
            }
        );
        graph.Nodes.Add(new GraphNode { Id = "a", Type = "counted" });

        graph.SetViewport(new GraphViewport(10f, 10f, 2f));
        graph.SetViewport(new GraphViewport(20f, 20f, 3f));

        Assert.Equal(1, built);
    }

    [Fact]
    public void AutoSizedNode_TakesItsMeasuredContentSize()
    {
        var graph = Canvas();
        graph.RegisterNodeType("sized", _ => new Panel { Width = 140, Height = 70, IsVisualNode = true });

        var node = new GraphNode { Id = "a", Type = "sized" };
        graph.Nodes.Add(node);

        Assert.True(node.MeasuredWidth > 0f);
        Assert.True(node.MeasuredHeight > 0f);
        Assert.Equal(node.MeasuredWidth, node.EffectiveWidthForTests, 3);
    }
}
```

Add the test seam `internal float EffectiveWidthForTests => EffectiveWidth;` to `GraphNode` in Step 3.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphRegistryTests"`

Expected: FAIL — `RegisterNodeType` does not exist.

- [ ] **Step 3: Create the registry**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeTypeRegistry.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>A registered node template: the factory that builds its content and its default handles.</summary>
internal readonly record struct NodeTypeRegistration(Func<GraphNode, Control> Factory, IReadOnlyList<GraphHandle>? DefaultHandles);

/// <summary>Maps a node's <see cref="GraphNode.Type"/> to the template that renders it.</summary>
internal sealed class NodeTypeRegistry
{
    private readonly Dictionary<string, NodeTypeRegistration> _registrations = new(StringComparer.Ordinal);

    internal void Register(string type, Func<GraphNode, Control> factory, IReadOnlyList<GraphHandle>? defaultHandles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(factory);
        _registrations[type] = new NodeTypeRegistration(factory, defaultHandles);
    }

    internal bool TryGet(string type, out NodeTypeRegistration registration) => _registrations.TryGetValue(type, out registration);
}
```

- [ ] **Step 4: Materialise content in `NodeGraph`**

Add to `NodeGraph.cs`:

```csharp
    private readonly NodeTypeRegistry _nodeTypes = new();

    /// <summary>Register a template that builds the content control for nodes of the given type.</summary>
    public void RegisterNodeType(string type, Func<GraphNode, Control> contentFactory, IReadOnlyList<GraphHandle>? defaultHandles = null) =>
        _nodeTypes.Register(type, contentFactory, defaultHandles);

    private void RegisterBuiltInNodeTypes()
    {
        RegisterNodeType(
            "default",
            node => BuildLabelCard(node),
            [
                new GraphHandle { Id = "in", Kind = HandleKind.Target, Side = HandleSide.Left },
                new GraphHandle { Id = "out", Kind = HandleKind.Source, Side = HandleSide.Right },
            ]
        );
        RegisterNodeType("input", node => BuildLabelCard(node), [new GraphHandle { Id = "out", Kind = HandleKind.Source, Side = HandleSide.Right }]);
        RegisterNodeType("output", node => BuildLabelCard(node), [new GraphHandle { Id = "in", Kind = HandleKind.Target, Side = HandleSide.Left }]);
    }

    private static Control BuildLabelCard(GraphNode node) =>
        Builder.View.Label(node.Label ?? node.Id).Padding(new Layout.Padding(12, 8, 12, 8)).Build();

    private void MaterialiseContent(GraphNode node, GraphNodeHost host)
    {
        if (!_nodeTypes.TryGet(node.Type, out var registration) && !_nodeTypes.TryGet("default", out registration))
            return;

        if (node.Handles.Count == 0 && registration.DefaultHandles is { } defaults)
            foreach (var handle in defaults)
                node.Handles.Add(handle);

        var content = registration.Factory(node);
        content.IsVisualNode = true;
        host.Add(content);

        var measured = content.Measure(new Layout.Size(int.MaxValue, int.MaxValue));
        node.MeasuredWidth = measured.Width;
        node.MeasuredHeight = measured.Height;
    }
```

Call `RegisterBuiltInNodeTypes()` at the end of the `NodeGraph` constructor, and call `MaterialiseContent(node, host)` inside `OnNodeAdded` **before** `host.SyncBounds(this)`, so the measured size is available when bounds are computed.

The default handles are shared `GraphHandle` instances across nodes when a registration supplies them. Because `GraphHandle` carries no per-node state other than the mutable `Connectable`, clone them instead to avoid surprising aliasing:

```csharp
            foreach (var handle in defaults)
                node.Handles.Add(
                    new GraphHandle
                    {
                        Id = handle.Id,
                        Kind = handle.Kind,
                        Side = handle.Side,
                        Alignment = handle.Alignment,
                        Offset = handle.Offset,
                        Connectable = handle.Connectable,
                    }
                );
```

Add the test seam to `GraphNode`:

```csharp
    internal float EffectiveWidthForTests => EffectiveWidth;
```

If `View.Label(...).Padding(...)` is not a real builder method, read `src/Darkraise.Win32UI/Builder/LabelBuilder.cs` and use the actual API — do not invent one.

- [ ] **Step 5: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphRegistryTests"`

Expected: PASS, 10 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphRegistryTests.cs
git commit -m "feat(win32ui): add node type registry and built-in templates"
```

---

### Task 12: Pan, wheel zoom and canvas clipping

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (box style, paint, `FitViewOnLoad`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphPanZoomTests.cs`

**Interfaces:**
- Consumes: `NodeGraph.SetViewport`, `ZoomAt`, `FitView`, `MouseButton`, `MouseWheelEventArgs`, `CoordinateMapper`.
- Produces on `NodeGraph`: overrides of `OnMouseDown`, `OnMouseMove`, `OnMouseUp`, `OnMouseWheel`; `internal InteractionMode CurrentModeForTests`; `internal enum InteractionMode { None, Panning, PressPending, DraggingNodes, Marquee, Connecting }`.

Only `None` and `Panning` are reachable in this task; the other members are declared now so later tasks extend one enum rather than redefining it.

**Precedence in this task:** left-press on blank canvas pans; middle-press always pans. Presses that land on a node host do not reach `NodeGraph` at all, because `HitTestEngine` routes them to the host. Task 18 adds the host-forwarding path.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphPanZoomTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPanZoomTests
{
    public NodeGraphPanZoomTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void LeftDragOnBlankCanvas_PansTheViewport()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Left, 100, 100);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Left, 140, 130);

        Assert.Equal(40f, graph.Viewport.X, 3);
        Assert.Equal(30f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void MiddleDrag_AlsoPans()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Middle, 10, 10);
        graph.OnMouseMove(0, 25);
        graph.OnMouseUp(MouseButton.Middle, 0, 25);

        Assert.Equal(-10f, graph.Viewport.X, 3);
        Assert.Equal(15f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void PanningPreservesZoom()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        graph.OnMouseDown(MouseButton.Left, 50, 50);
        graph.OnMouseMove(60, 50);
        graph.OnMouseUp(MouseButton.Left, 60, 50);

        Assert.Equal(2f, graph.Viewport.Zoom, 3);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void MouseUp_EndsThePanGesture()
    {
        var graph = Canvas();

        graph.OnMouseDown(MouseButton.Left, 50, 50);
        graph.OnMouseUp(MouseButton.Left, 50, 50);
        graph.OnMouseMove(200, 200);

        Assert.Equal(0f, graph.Viewport.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void Wheel_ZoomsAboutTheCursor()
    {
        var graph = Canvas();
        var before = graph.ScreenToGraph(300f, 200f);

        bool handled = graph.OnMouseWheelForTests(delta: 120, x: 300, y: 200);
        var after = graph.ScreenToGraph(300f, 200f);

        Assert.True(handled);
        Assert.True(graph.Viewport.Zoom > 1f);
        Assert.Equal(before.X, after.X, 2);
        Assert.Equal(before.Y, after.Y, 2);
    }

    [Fact]
    public void WheelDown_ZoomsOut()
    {
        var graph = Canvas();

        graph.OnMouseWheelForTests(delta: -120, x: 400, y: 300);

        Assert.True(graph.Viewport.Zoom < 1f);
    }

    [Fact]
    public void Wheel_RespectsTheZoomLimits()
    {
        var graph = Canvas();

        for (int i = 0; i < 40; i++)
            graph.OnMouseWheelForTests(delta: 120, x: 400, y: 300);
        Assert.Equal(graph.MaxZoom, graph.Viewport.Zoom, 3);

        for (int i = 0; i < 80; i++)
            graph.OnMouseWheelForTests(delta: -120, x: 400, y: 300);
        Assert.Equal(graph.MinZoom, graph.Viewport.Zoom, 3);
    }

    [Fact]
    public void PanMovesHostedNodesWithTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 50f, Height = 50f };
        graph.Nodes.Add(node);

        graph.OnMouseDown(MouseButton.Left, 0, 0);
        graph.OnMouseMove(25, 35);
        graph.OnMouseUp(MouseButton.Left, 25, 35);

        Assert.Equal(125, graph.HostFor(node)!.X);
        Assert.Equal(135, graph.HostFor(node)!.Y);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPanZoomTests"`

Expected: FAIL — no interaction members exist.

- [ ] **Step 3: Add the interaction partial**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>What the pointer is currently doing. One state machine owns every drag.</summary>
    internal enum InteractionMode
    {
        None,
        Panning,
        PressPending,
        DraggingNodes,
        Marquee,
        Connecting,
    }

    private InteractionMode _mode = InteractionMode.None;

    private int _pressX;

    private int _pressY;

    private GraphViewport _panOrigin;

    internal InteractionMode CurrentModeForTests => _mode;

    /// <summary>Test seam: drive the wheel path without a live window to synthesise real wheel args.</summary>
    internal bool OnMouseWheelForTests(int delta, int x, int y) => HandleWheel(delta, x, y);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button is not (MouseButton.Left or MouseButton.Middle))
            return;

        _pressX = x;
        _pressY = y;
        _panOrigin = Viewport;
        _mode = InteractionMode.Panning;
        CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_mode != InteractionMode.Panning)
            return;

        SetViewport(_panOrigin with { X = _panOrigin.X + (x - _pressX), Y = _panOrigin.Y + (y - _pressY) });
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (_mode == InteractionMode.None)
            return;

        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }

    protected internal override bool OnMouseWheel(in MouseWheelEventArgs e)
    {
        var (localX, localY) = Core.CoordinateMapper.FromWindow(this, e.X, e.Y);
        return HandleWheel(e.Delta, (int)localX, (int)localY);
    }

    private bool HandleWheel(int delta, int x, int y)
    {
        if (delta == 0)
            return false;

        // One notch is 120; scale multiplicatively so zooming is symmetric in and out.
        float factor = MathF.Pow(1.0015f, delta);
        ZoomAt(x, y, Viewport.Zoom * factor);
        return true;
    }
}
```

`MouseWheelEventArgs`'s real member names may differ from `X` / `Y` / `Delta`. Read `src/Darkraise.Win32UI/Controls/MouseWheelEventArgs.cs` and use the actual ones; the `OnMouseWheelForTests` seam exists precisely so the tests do not depend on that struct's shape.

- [ ] **Step 4: Clip the canvas and honour `FitViewOnLoad`**

In `NodeGraph.cs`, add the box style and the load hook:

```csharp
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            ClipChildren = true,
        };

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (FitViewOnLoad && !_fitViewApplied && Nodes.Count > 0 && Width > 0 && Height > 0)
        {
            _fitViewApplied = true;
            FitView();
        }
    }

    private bool _fitViewApplied;
```

`ClipChildren` keeps node hosts inside the canvas when panned past its edge. Task 16 adds the explicit `SetClip` around edge painting, which `ClipChildren` does not cover because a control's own `OnPaint` is not clipped by it.

`NodeGraph.cs` now needs `using Darkraise.Win32UI.Graphics;` for `BoxStyle`. `Tokens` needs no using — it is a `protected` member of `Control` (`src/Darkraise.Win32UI/Controls/Control.cs:1474`).

- [ ] **Step 5: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphPanZoomTests"`

Expected: PASS, 8 tests.

- [ ] **Step 6: Run the full suite, format and commit**

```bash
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphPanZoomTests.cs
git commit -m "feat(win32ui): add NodeGraph pan and cursor-anchored zoom"
dotnet build-server shutdown
```

Milestone B is complete: nodes render, host real controls, and the canvas pans, zooms and fits.

---

# Milestone C1 — edges, selection, dragging and deletion

At the end of this milestone the control is a complete static-graph editor: edges render and are selectable, nodes drag with snapping, and selections delete. There is no drag-to-connect yet, which is deliberate — C2 lands the connection state machine on a stable selection and capture substrate.

---

### Task 13: The router contract and the straight router

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/IEdgeRouter.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/StraightEdgeRouter.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphEdge.cs` (add `CustomRouter`)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphRouterTests.cs`

**Interfaces:**
- Produces:
  - `public enum EdgeSegmentKind { MoveTo, LineTo, CubicTo, ArcTo }`
  - `public readonly record struct EdgeSegment(EdgeSegmentKind Kind, GraphPoint To, GraphPoint Control1, GraphPoint Control2, float Radius, bool Clockwise)`
  - `public sealed class EdgePath` with `IReadOnlyList<EdgeSegment> Segments`, `GraphPoint LabelAnchor`, and `void Add(EdgeSegment segment)`
  - `public readonly record struct EdgeRouteContext(GraphPoint Source, HandleSide SourceSide, GraphPoint Target, HandleSide TargetSide, float Curvature, float BorderRadius, float Offset)`
  - `public interface IEdgeRouter { EdgePath Route(in EdgeRouteContext context); }`
  - `public sealed class StraightEdgeRouter : IEdgeRouter` with `static StraightEdgeRouter Instance`
  - On `GraphEdge`: `public IEdgeRouter? CustomRouter { get; set; }`

`EdgePath` is replayed into both an `IPathBuilder` for painting and a flattened polyline for hit-testing, so it must be a data structure rather than direct drawing calls.

Defaults, matching xyflow: `Curvature` 0.25, `BorderRadius` 5, `Offset` 20.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphRouterTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphRouterTests
{
    private static EdgeRouteContext Context(float sx, float sy, float tx, float ty, HandleSide from = HandleSide.Right, HandleSide to = HandleSide.Left) =>
        new(new GraphPoint(sx, sy), from, new GraphPoint(tx, ty), to, 0.25f, 5f, 20f);

    [Fact]
    public void Context_DefaultsMatchXyflow()
    {
        var ctx = Context(0f, 0f, 100f, 0f);

        Assert.Equal(0.25f, ctx.Curvature, 4);
        Assert.Equal(5f, ctx.BorderRadius, 4);
        Assert.Equal(20f, ctx.Offset, 4);
    }

    [Fact]
    public void Straight_EmitsAMoveThenALine()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(0f, 0f, 100f, 50f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(new GraphPoint(0f, 0f), path.Segments[0].To);
        Assert.Equal(EdgeSegmentKind.LineTo, path.Segments[1].Kind);
        Assert.Equal(new GraphPoint(100f, 50f), path.Segments[1].To);
    }

    [Fact]
    public void Straight_AnchorsItsLabelAtTheMidpoint()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(0f, 0f, 100f, 50f));

        Assert.Equal(50f, path.LabelAnchor.X, 3);
        Assert.Equal(25f, path.LabelAnchor.Y, 3);
    }

    [Fact]
    public void Straight_HandlesACoincidentSourceAndTarget()
    {
        var path = StraightEdgeRouter.Instance.Route(Context(10f, 10f, 10f, 10f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(new GraphPoint(10f, 10f), path.LabelAnchor);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphRouterTests"`

Expected: FAIL — the router types do not exist.

- [ ] **Step 3: Create the contract**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/IEdgeRouter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>The kind of a single step in an <see cref="EdgePath"/>.</summary>
public enum EdgeSegmentKind
{
    MoveTo,
    LineTo,
    CubicTo,
    ArcTo,
}

/// <summary>
/// One step of a routed edge. <see cref="Control1"/> and <see cref="Control2"/> apply to
/// <see cref="EdgeSegmentKind.CubicTo"/>; <see cref="Radius"/> and <see cref="Clockwise"/>
/// apply to <see cref="EdgeSegmentKind.ArcTo"/>.
/// </summary>
public readonly record struct EdgeSegment(
    EdgeSegmentKind Kind,
    GraphPoint To,
    GraphPoint Control1 = default,
    GraphPoint Control2 = default,
    float Radius = 0f,
    bool Clockwise = true
);

/// <summary>
/// A routed edge in graph space, replayable into an <see cref="Graphics.IPathBuilder"/> for
/// painting and into a flattened polyline for hit-testing.
/// </summary>
public sealed class EdgePath
{
    private readonly List<EdgeSegment> _segments = [];

    public IReadOnlyList<EdgeSegment> Segments => _segments;

    /// <summary>Where an edge label would sit. Spec 2 consumes this; Spec 1 only computes it.</summary>
    public GraphPoint LabelAnchor { get; set; }

    public void Add(EdgeSegment segment) => _segments.Add(segment);
}

/// <summary>Everything a router needs: the two endpoints, the sides they leave from, and the shape options.</summary>
public readonly record struct EdgeRouteContext(
    GraphPoint Source,
    HandleSide SourceSide,
    GraphPoint Target,
    HandleSide TargetSide,
    float Curvature = 0.25f,
    float BorderRadius = 5f,
    float Offset = 20f
);

/// <summary>Computes the path an edge takes between two handles.</summary>
public interface IEdgeRouter
{
    EdgePath Route(in EdgeRouteContext context);
}
```

Create `src/Darkraise.Win32UI/Controls/NodeGraph/StraightEdgeRouter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>A direct line between the two handles. Ports xyflow's <c>getStraightPath</c>.</summary>
public sealed class StraightEdgeRouter : IEdgeRouter
{
    public static StraightEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        var path = new EdgePath { LabelAnchor = new GraphPoint((context.Source.X + context.Target.X) / 2f, (context.Source.Y + context.Target.Y) / 2f) };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, context.Source));
        path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, context.Target));
        return path;
    }
}
```

Add to `GraphEdge.cs`, replacing the `// Task 13 adds:` comment:

```csharp
    /// <summary>Overrides <see cref="Routing"/> when set.</summary>
    public IEdgeRouter? CustomRouter { get; set; }
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphRouterTests"`

Expected: PASS, 4 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphRouterTests.cs
git commit -m "feat(win32ui): add edge router contract and straight router"
```

---

### Task 14: Bezier and simple-bezier routers

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/BezierEdgeRouter.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBezierRouterTests.cs`

**Interfaces:**
- Consumes: `EdgeRouteContext`, `EdgePath`, `EdgeSegment`, `IEdgeRouter`.
- Produces: `public sealed class BezierEdgeRouter : IEdgeRouter` with `static BezierEdgeRouter Instance`, and `public sealed class SimpleBezierEdgeRouter : IEdgeRouter` with `static SimpleBezierEdgeRouter Instance`.

**Reference:** `C:\Repositories\Community\xyflow\packages\system\src\utils\edges\bezier-edge.ts` for the curvature model, and `C:\Repositories\Community\xyflow\packages\react\src\components\Edges\SimpleBezierEdge.tsx` for `getSimpleBezierPath`.

The curvature rule from xyflow: for a control offset along an axis, when the signed distance is non-negative the offset is `0.5 * distance`; when negative it is `curvature * 25 * sqrt(-distance)`, which keeps backward-facing edges from collapsing. The label anchor uses the cubic midpoint weights `0.125 / 0.375 / 0.375 / 0.125`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphBezierRouterTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphBezierRouterTests
{
    private static EdgeRouteContext LeftToRight(float sx, float sy, float tx, float ty) =>
        new(new GraphPoint(sx, sy), HandleSide.Right, new GraphPoint(tx, ty), HandleSide.Left);

    [Fact]
    public void Bezier_EmitsAMoveThenASingleCubic()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(EdgeSegmentKind.CubicTo, path.Segments[1].Kind);
        Assert.Equal(new GraphPoint(200f, 100f), path.Segments[1].To);
    }

    [Fact]
    public void Bezier_ForwardEdge_UsesHalfDistanceControlOffsets()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));
        var cubic = path.Segments[1];

        // Right side leaves rightwards by 0.5 * 200; Left side arrives leftwards by the same.
        Assert.Equal(100f, cubic.Control1.X, 3);
        Assert.Equal(0f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(0f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void Bezier_BackwardEdge_UsesTheSqrtCurvatureFallback()
    {
        // Target is behind the source, so the signed distance is negative.
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(200f, 0f, 0f, 0f));
        var cubic = path.Segments[1];

        // curvature * 25 * sqrt(200) = 0.25 * 25 * 14.142 = 88.39
        Assert.Equal(200f + 88.39f, cubic.Control1.X, 1);
        Assert.Equal(0f - 88.39f, cubic.Control2.X, 1);
    }

    [Fact]
    public void Bezier_LabelAnchorUsesTheCubicMidpointWeights()
    {
        var path = BezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));

        // 0.125*0 + 0.375*100 + 0.375*100 + 0.125*200 = 100
        Assert.Equal(100f, path.LabelAnchor.X, 2);
        Assert.Equal(0f, path.LabelAnchor.Y, 2);
    }

    [Fact]
    public void Bezier_VerticalSides_OffsetAlongY()
    {
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Bottom, new GraphPoint(0f, 200f), HandleSide.Top);
        var cubic = BezierEdgeRouter.Instance.Route(ctx).Segments[1];

        Assert.Equal(0f, cubic.Control1.X, 3);
        Assert.Equal(100f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void SimpleBezier_PutsControlPointsOnTheMidAxis()
    {
        var path = SimpleBezierEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));
        var cubic = path.Segments[1];

        Assert.Equal(100f, cubic.Control1.X, 3);
        Assert.Equal(0f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }

    [Fact]
    public void SimpleBezier_VerticalSides_MirrorOnY()
    {
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Bottom, new GraphPoint(100f, 200f), HandleSide.Top);
        var cubic = SimpleBezierEdgeRouter.Instance.Route(ctx).Segments[1];

        Assert.Equal(0f, cubic.Control1.X, 3);
        Assert.Equal(100f, cubic.Control1.Y, 3);
        Assert.Equal(100f, cubic.Control2.X, 3);
        Assert.Equal(100f, cubic.Control2.Y, 3);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBezierRouterTests"`

Expected: FAIL — the routers do not exist.

- [ ] **Step 3: Implement both routers**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/BezierEdgeRouter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The default curved edge. Ports xyflow's <c>getBezierPath</c>: control points extend from each
/// handle along its own axis, by half the distance when the edge runs forwards and by a
/// square-root falloff when it doubles back.
/// </summary>
public sealed class BezierEdgeRouter : IEdgeRouter
{
    public static BezierEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        var c1 = ControlPoint(context.Source, context.SourceSide, context.Target, context.Curvature);
        var c2 = ControlPoint(context.Target, context.TargetSide, context.Source, context.Curvature);
        return BuildCubic(context.Source, c1, c2, context.Target);
    }

    private static GraphPoint ControlPoint(GraphPoint from, HandleSide side, GraphPoint towards, float curvature) =>
        side switch
        {
            HandleSide.Left => new GraphPoint(from.X - Offset(from.X - towards.X, curvature), from.Y),
            HandleSide.Right => new GraphPoint(from.X + Offset(towards.X - from.X, curvature), from.Y),
            HandleSide.Top => new GraphPoint(from.X, from.Y - Offset(from.Y - towards.Y, curvature)),
            _ => new GraphPoint(from.X, from.Y + Offset(towards.Y - from.Y, curvature)),
        };

    private static float Offset(float distance, float curvature) =>
        distance >= 0f ? 0.5f * distance : curvature * 25f * MathF.Sqrt(-distance);

    internal static EdgePath BuildCubic(GraphPoint source, GraphPoint c1, GraphPoint c2, GraphPoint target)
    {
        var path = new EdgePath
        {
            LabelAnchor = new GraphPoint(
                source.X * 0.125f + c1.X * 0.375f + c2.X * 0.375f + target.X * 0.125f,
                source.Y * 0.125f + c1.Y * 0.375f + c2.Y * 0.375f + target.Y * 0.125f
            ),
        };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, source));
        path.Add(new EdgeSegment(EdgeSegmentKind.CubicTo, target, c1, c2));
        return path;
    }
}

/// <summary>
/// A gentler curve whose control points sit on the axis midway between the handles. Ports
/// xyflow's <c>getSimpleBezierPath</c>.
/// </summary>
public sealed class SimpleBezierEdgeRouter : IEdgeRouter
{
    public static SimpleBezierEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        bool horizontal = context.SourceSide is HandleSide.Left or HandleSide.Right;
        GraphPoint c1,
            c2;

        if (horizontal)
        {
            float midX = (context.Source.X + context.Target.X) / 2f;
            c1 = new GraphPoint(midX, context.Source.Y);
            c2 = new GraphPoint(midX, context.Target.Y);
        }
        else
        {
            float midY = (context.Source.Y + context.Target.Y) / 2f;
            c1 = new GraphPoint(context.Source.X, midY);
            c2 = new GraphPoint(context.Target.X, midY);
        }

        return BezierEdgeRouter.BuildCubic(context.Source, c1, c2, context.Target);
    }
}
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBezierRouterTests"`

Expected: PASS, 7 tests.

If the backward-edge expectation misses, open the reference file and confirm the sign convention for each side — the two `Offset` arguments are deliberately asymmetric (`from - towards` for Left and Top, `towards - from` for Right and Bottom).

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphBezierRouterTests.cs
git commit -m "feat(win32ui): add bezier and simple-bezier edge routers"
```

---

### Task 15: Smooth-step and step routers

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphStepRouterTests.cs`

**Interfaces:**
- Produces: `public sealed class SmoothStepEdgeRouter : IEdgeRouter` with `static SmoothStepEdgeRouter Instance`, and `public sealed class StepEdgeRouter : IEdgeRouter` with `static StepEdgeRouter Instance`. Step is smooth-step with the corner radius forced to zero — the same relationship xyflow uses.

**Reference:** `C:\Repositories\Community\xyflow\packages\system\src\utils\edges\smoothstep-edge.ts`.

**Algorithm.** Push each endpoint `Offset` units away from its node along the handle's outward direction, producing `sourceOffset` and `targetOffset`. Then build an orthogonal polyline between them:

- Horizontal handles (`Left` / `Right`): if the offsets run forwards (`sourceOffset.X <= targetOffset.X` for a rightwards edge), route through a shared vertical at `midX`, giving `[source, sourceOffset, (midX, sourceOffset.Y), (midX, targetOffset.Y), targetOffset, target]`. If they double back, route through a shared horizontal at `midY` instead, giving `[source, sourceOffset, (sourceOffset.X, midY), (targetOffset.X, midY), targetOffset, target]`.
- Vertical handles (`Top` / `Bottom`): the same with the axes swapped.

Then drop consecutive duplicate and collinear points, and emit the polyline with each corner replaced by an arc of `BorderRadius`, clamped to half the shorter of the two adjoining segments so a tight corner cannot overshoot.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphStepRouterTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphStepRouterTests
{
    private static EdgeRouteContext LeftToRight(float sx, float sy, float tx, float ty, float radius = 5f) =>
        new(new GraphPoint(sx, sy), HandleSide.Right, new GraphPoint(tx, ty), HandleSide.Left, 0.25f, radius, 20f);

    private static IReadOnlyList<GraphPoint> Corners(EdgePath path) => path.Segments.Select(s => s.To).ToList();

    [Fact]
    public void Step_StartsAtSourceAndEndsAtTarget()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));
        var pts = Corners(path);

        Assert.Equal(EdgeSegmentKind.MoveTo, path.Segments[0].Kind);
        Assert.Equal(new GraphPoint(0f, 0f), pts[0]);
        Assert.Equal(new GraphPoint(200f, 100f), pts[^1]);
    }

    [Fact]
    public void Step_EmitsOnlyStraightSegments()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.All(path.Segments.Skip(1), s => Assert.Equal(EdgeSegmentKind.LineTo, s.Kind));
    }

    [Fact]
    public void Step_IsOrthogonal_EverySegmentSharesAnAxis()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f)));

        for (int i = 1; i < pts.Count; i++)
        {
            bool sharesAxis = Math.Abs(pts[i].X - pts[i - 1].X) < 0.001f || Math.Abs(pts[i].Y - pts[i - 1].Y) < 0.001f;
            Assert.True(sharesAxis, $"segment {i} is diagonal: {pts[i - 1]} -> {pts[i]}");
        }
    }

    [Fact]
    public void Step_ForwardEdge_RoutesThroughTheHorizontalMidpoint()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f)));

        // Offsets are at x = 20 and x = 180, so the shared vertical sits at x = 100.
        Assert.Contains(pts, p => Math.Abs(p.X - 100f) < 0.001f);
    }

    [Fact]
    public void Step_BackwardEdge_RoutesThroughTheVerticalMidpoint()
    {
        var pts = Corners(StepEdgeRouter.Instance.Route(LeftToRight(200f, 0f, 0f, 100f)));

        // Doubling back, so the shared horizontal sits at the midpoint of the offset ys.
        Assert.Contains(pts, p => Math.Abs(p.Y - 50f) < 0.001f);
    }

    [Fact]
    public void SmoothStep_RoundsItsCornersWithArcs()
    {
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Contains(path.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.All(path.Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo), s => Assert.True(s.Radius > 0f));
    }

    [Fact]
    public void SmoothStep_ClampsTheRadiusToTheShorterAdjoiningSegment()
    {
        // A 4-unit vertical run cannot host a 5-unit corner radius.
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 4f, radius: 5f));

        Assert.All(path.Segments.Where(s => s.Kind == EdgeSegmentKind.ArcTo), s => Assert.True(s.Radius <= 2.001f));
    }

    [Fact]
    public void SmoothStep_WithZeroRadius_MatchesStep()
    {
        var smooth = SmoothStepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f, radius: 0f));
        var step = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 100f));

        Assert.Equal(step.Segments.Count, smooth.Segments.Count);
    }

    [Fact]
    public void VerticalHandles_RouteThroughTheVerticalMidpoint()
    {
        var ctx = new EdgeRouteContext(new GraphPoint(0f, 0f), HandleSide.Bottom, new GraphPoint(100f, 200f), HandleSide.Top, 0.25f, 0f, 20f);
        var pts = Corners(StepEdgeRouter.Instance.Route(ctx));

        Assert.Contains(pts, p => Math.Abs(p.Y - 100f) < 0.001f);
    }

    [Fact]
    public void LabelAnchor_SitsOnTheMiddleOfThePolyline()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(0f, 0f, 200f, 0f));

        Assert.Equal(100f, path.LabelAnchor.X, 1);
        Assert.Equal(0f, path.LabelAnchor.Y, 1);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphStepRouterTests"`

Expected: FAIL — the routers do not exist.

- [ ] **Step 3: Implement the routers**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/SmoothStepEdgeRouter.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>
/// An orthogonal edge with rounded corners. Ports xyflow's <c>getSmoothStepPath</c>: each
/// endpoint steps away from its node, the two runs meet on a shared mid-axis, and the corners
/// are filleted.
/// </summary>
public sealed class SmoothStepEdgeRouter : IEdgeRouter
{
    public static SmoothStepEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context) => Build(context, context.BorderRadius);

    internal static EdgePath Build(in EdgeRouteContext context, float radius)
    {
        var points = Polyline(context);
        return Emit(points, radius);
    }

    private static List<GraphPoint> Polyline(in EdgeRouteContext context)
    {
        var s = context.Source;
        var t = context.Target;
        var sOff = Step(s, context.SourceSide, context.Offset);
        var tOff = Step(t, context.TargetSide, context.Offset);

        bool horizontal = context.SourceSide is HandleSide.Left or HandleSide.Right;
        List<GraphPoint> points = [s, sOff];

        if (horizontal)
        {
            bool forwards = context.SourceSide == HandleSide.Right ? sOff.X <= tOff.X : sOff.X >= tOff.X;
            if (forwards)
            {
                float midX = (sOff.X + tOff.X) / 2f;
                points.Add(new GraphPoint(midX, sOff.Y));
                points.Add(new GraphPoint(midX, tOff.Y));
            }
            else
            {
                float midY = (sOff.Y + tOff.Y) / 2f;
                points.Add(new GraphPoint(sOff.X, midY));
                points.Add(new GraphPoint(tOff.X, midY));
            }
        }
        else
        {
            bool forwards = context.SourceSide == HandleSide.Bottom ? sOff.Y <= tOff.Y : sOff.Y >= tOff.Y;
            if (forwards)
            {
                float midY = (sOff.Y + tOff.Y) / 2f;
                points.Add(new GraphPoint(sOff.X, midY));
                points.Add(new GraphPoint(tOff.X, midY));
            }
            else
            {
                float midX = (sOff.X + tOff.X) / 2f;
                points.Add(new GraphPoint(midX, sOff.Y));
                points.Add(new GraphPoint(midX, tOff.Y));
            }
        }

        points.Add(tOff);
        points.Add(t);
        return Simplify(points);
    }

    private static GraphPoint Step(GraphPoint from, HandleSide side, float offset) =>
        side switch
        {
            HandleSide.Left => new GraphPoint(from.X - offset, from.Y),
            HandleSide.Right => new GraphPoint(from.X + offset, from.Y),
            HandleSide.Top => new GraphPoint(from.X, from.Y - offset),
            _ => new GraphPoint(from.X, from.Y + offset),
        };

    /// <summary>Drop duplicate and collinear points so no zero-length corner survives.</summary>
    private static List<GraphPoint> Simplify(List<GraphPoint> points)
    {
        const float epsilon = 0.001f;
        List<GraphPoint> result = [points[0]];

        for (int i = 1; i < points.Count; i++)
        {
            var candidate = points[i];
            var last = result[^1];
            if (MathF.Abs(candidate.X - last.X) < epsilon && MathF.Abs(candidate.Y - last.Y) < epsilon)
                continue;

            if (result.Count >= 2)
            {
                var prev = result[^2];
                bool collinearX = MathF.Abs(prev.X - last.X) < epsilon && MathF.Abs(last.X - candidate.X) < epsilon;
                bool collinearY = MathF.Abs(prev.Y - last.Y) < epsilon && MathF.Abs(last.Y - candidate.Y) < epsilon;
                if (collinearX || collinearY)
                    result[^1] = candidate;
                else
                    result.Add(candidate);
            }
            else
            {
                result.Add(candidate);
            }
        }

        return result;
    }

    private static EdgePath Emit(List<GraphPoint> points, float radius)
    {
        var path = new EdgePath { LabelAnchor = MidpointAlong(points) };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));

        for (int i = 1; i < points.Count; i++)
        {
            bool isCorner = i < points.Count - 1;
            if (!isCorner || radius <= 0f)
            {
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, points[i]));
                continue;
            }

            var prev = points[i - 1];
            var corner = points[i];
            var next = points[i + 1];
            float inLength = Distance(prev, corner);
            float outLength = Distance(corner, next);
            float r = MathF.Min(radius, MathF.Min(inLength, outLength) / 2f);
            if (r <= 0f)
            {
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, corner));
                continue;
            }

            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, Along(corner, prev, r)));
            path.Add(new EdgeSegment(EdgeSegmentKind.ArcTo, Along(corner, next, r), Radius: r, Clockwise: IsClockwise(prev, corner, next)));
        }

        return path;
    }

    private static bool IsClockwise(GraphPoint a, GraphPoint b, GraphPoint c) =>
        (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) < 0f;

    private static float Distance(GraphPoint a, GraphPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A point <paramref name="distance"/> from <paramref name="from"/> along the line to <paramref name="towards"/>.</summary>
    private static GraphPoint Along(GraphPoint from, GraphPoint towards, float distance)
    {
        float length = Distance(from, towards);
        if (length <= 0f)
            return from;
        float t = distance / length;
        return new GraphPoint(from.X + (towards.X - from.X) * t, from.Y + (towards.Y - from.Y) * t);
    }

    private static GraphPoint MidpointAlong(List<GraphPoint> points)
    {
        float total = 0f;
        for (int i = 1; i < points.Count; i++)
            total += Distance(points[i - 1], points[i]);

        float half = total / 2f;
        float walked = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float segment = Distance(points[i - 1], points[i]);
            if (walked + segment >= half)
                return Along(points[i - 1], points[i], half - walked);
            walked += segment;
        }

        return points[^1];
    }
}

/// <summary>Orthogonal edges with square corners — smooth-step with a zero corner radius.</summary>
public sealed class StepEdgeRouter : IEdgeRouter
{
    public static StepEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context) => SmoothStepEdgeRouter.Build(context, 0f);
}
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphStepRouterTests"`

Expected: PASS, 10 tests.

`SmoothStep_WithZeroRadius_MatchesStep` compares segment counts; if `Emit` short-circuits differently for the two paths, make them share the same branch rather than loosening the assertion.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphStepRouterTests.cs
git commit -m "feat(win32ui): add smooth-step and step edge routers"
```

---

### Task 16: Edge geometry, handle anchors and painting

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.cs` (implement the geometry invalidation stubs, paint hook)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeRenderingTests.cs`

**Interfaces:**
- Consumes: the four routers, `EdgePath`, `IDrawingContext`, `IPathBuilder`, `ThemeTokens`.
- Produces on `NodeGraph`:
  - `internal GraphPoint HandlePosition(GraphNode node, GraphHandle handle)` — graph-space centre of a handle
  - `internal GraphHandle? ResolveSourceHandle(GraphEdge edge)` and `internal GraphHandle? ResolveTargetHandle(GraphEdge edge)`
  - `internal EdgePath? PathFor(GraphEdge edge)` — cached, in graph space
  - `internal IReadOnlyList<GraphPoint> PolylineFor(GraphEdge edge)` — flattened, cached
  - `internal int EdgeGeometryRebuildCountForTests`
  - `private void InvalidateEdgeGeometry()` / `private void InvalidateEdgeGeometryFor(GraphNode node)` — now real

**Handle anchoring.** A handle's centre is derived from the node's rectangle, the handle's side, its alignment fraction along that side, and its offset:

- `Left` → `(node.X + offset.X, node.Y + height * alignment + offset.Y)`
- `Right` → `(node.X + width + offset.X, node.Y + height * alignment + offset.Y)`
- `Top` → `(node.X + width * alignment + offset.X, node.Y + offset.Y)`
- `Bottom` → `(node.X + width * alignment + offset.X, node.Y + height + offset.Y)`

**Caching invariant.** Geometry lives in **graph space** and is rebuilt only when an endpoint, handle or routing changes — never on pan or zoom, because the viewport is applied as a context transform at paint time. This is what the `EdgeGeometryRebuildCountForTests` assertions pin.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeRenderingTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeRenderingTests
{
    public NodeGraphEdgeRenderingTests() => ThemeManager.Initialize();

    private static NodeGraph TwoConnectedNodes()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 200f, Width = 100f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });
        return graph;
    }

    [Fact]
    public void RightHandle_AnchorsAtTheRightEdgeMidHeight()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        var handle = node.Handles.First(h => h.Side == HandleSide.Right);

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(100f, p.X, 3);
        Assert.Equal(25f, p.Y, 3);
    }

    [Fact]
    public void LeftHandle_AnchorsAtTheLeftEdgeMidHeight()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["b"]!;
        var handle = node.Handles.First(h => h.Side == HandleSide.Left);

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(300f, p.X, 3);
        Assert.Equal(225f, p.Y, 3);
    }

    [Fact]
    public void AlignmentAndOffset_ShiftTheAnchor()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        var handle = new GraphHandle { Side = HandleSide.Top, Alignment = 0.25f, Offset = new GraphPoint(3f, -2f) };

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(0f + 100f * 0.25f + 3f, p.X, 3);
        Assert.Equal(0f - 2f, p.Y, 3);
    }

    [Fact]
    public void PathFor_ConnectsTheResolvedHandles()
    {
        var graph = TwoConnectedNodes();

        var path = graph.PathFor(graph.Edges["e"]!);

        Assert.NotNull(path);
        Assert.Equal(new GraphPoint(100f, 25f), path!.Segments[0].To);
        Assert.Equal(new GraphPoint(300f, 225f), path.Segments[^1].To);
    }

    [Fact]
    public void PathFor_IsCachedAcrossRepeatedCalls()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;

        graph.PathFor(edge);
        int after = graph.EdgeGeometryRebuildCountForTests;
        graph.PathFor(edge);

        Assert.Equal(after, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void PanningAndZooming_DoNotRebuildEdgeGeometry()
    {
        var graph = TwoConnectedNodes();
        graph.PathFor(graph.Edges["e"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        graph.SetViewport(new GraphViewport(50f, 60f, 2.5f));
        graph.PathFor(graph.Edges["e"]!);

        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void MovingANode_RebuildsOnlyItsIncidentEdges()
    {
        var graph = TwoConnectedNodes();
        graph.Nodes.Add(new GraphNode { Id = "c", X = 600f, Y = 400f, Width = 50f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "d", X = 700f, Y = 500f, Width = 50f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e2", SourceId = "c", TargetId = "d" });
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["a"]!.SetPosition(10f, 10f);
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);

        Assert.Equal(before + 1, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void DanglingEdge_IsSkippedRatherThanThrowing()
    {
        var graph = TwoConnectedNodes();
        graph.Edges.Add(new GraphEdge { Id = "dangling", SourceId = "a", TargetId = "nope" });

        Assert.Null(graph.PathFor(graph.Edges["dangling"]!));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
    }

    [Fact]
    public void Polyline_IsFlattenedAndStartsAndEndsAtTheHandles()
    {
        var graph = TwoConnectedNodes();

        var polyline = graph.PolylineFor(graph.Edges["e"]!);

        Assert.True(polyline.Count > 2);
        Assert.Equal(new GraphPoint(100f, 25f), polyline[0]);
        Assert.Equal(new GraphPoint(300f, 225f), polyline[^1]);
    }

    [Fact]
    public void CustomRouter_OverridesTheRoutingEnum()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Bezier;
        edge.CustomRouter = StraightEdgeRouter.Instance;
        graph.InvalidateEdgeGeometryForTests();

        var path = graph.PathFor(edge)!;

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.LineTo, path.Segments[1].Kind);
    }

    [Fact]
    public void Rendering_DrawsTheEdgeLayer()
    {
        var graph = TwoConnectedNodes();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.True(graph.EdgePaintCountForTests > 0);
    }
}
```

Add the two test seams named above (`InvalidateEdgeGeometryForTests`, `EdgePaintCountForTests`) in Step 3.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeRenderingTests"`

Expected: FAIL — none of the edge-rendering members exist.

- [ ] **Step 3: Implement edge geometry and painting**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

public partial class NodeGraph
{
    private const int BezierFlattenSteps = 24;

    private readonly Dictionary<string, EdgePath> _edgePaths = [];

    private readonly Dictionary<string, IReadOnlyList<GraphPoint>> _edgePolylines = [];

    internal int EdgeGeometryRebuildCountForTests { get; private set; }

    internal int EdgePaintCountForTests { get; private set; }

    internal void InvalidateEdgeGeometryForTests() => InvalidateEdgeGeometry();

    /// <summary>The graph-space centre of a handle on a node.</summary>
    internal GraphPoint HandlePosition(GraphNode node, GraphHandle handle)
    {
        float w = node.EffectiveWidth;
        float h = node.EffectiveHeight;
        return handle.Side switch
        {
            HandleSide.Left => new GraphPoint(node.X + handle.Offset.X, node.Y + h * handle.Alignment + handle.Offset.Y),
            HandleSide.Right => new GraphPoint(node.X + w + handle.Offset.X, node.Y + h * handle.Alignment + handle.Offset.Y),
            HandleSide.Top => new GraphPoint(node.X + w * handle.Alignment + handle.Offset.X, node.Y + handle.Offset.Y),
            _ => new GraphPoint(node.X + w * handle.Alignment + handle.Offset.X, node.Y + h + handle.Offset.Y),
        };
    }

    internal GraphHandle? ResolveSourceHandle(GraphEdge edge)
    {
        var node = Nodes[edge.SourceId];
        if (node is null)
            return null;
        return edge.SourceHandleId is { } id
            ? node.Handles.FirstOrDefault(h => h.Id == id)
            : node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Source);
    }

    internal GraphHandle? ResolveTargetHandle(GraphEdge edge)
    {
        var node = Nodes[edge.TargetId];
        if (node is null)
            return null;
        return edge.TargetHandleId is { } id
            ? node.Handles.FirstOrDefault(h => h.Id == id)
            : node.Handles.FirstOrDefault(h => h.Kind == HandleKind.Target);
    }

    /// <summary>The edge's path in graph space. Cached; pan and zoom never invalidate it.</summary>
    internal EdgePath? PathFor(GraphEdge edge)
    {
        if (_edgePaths.TryGetValue(edge.Id, out var cached))
            return cached;

        var source = Nodes[edge.SourceId];
        var target = Nodes[edge.TargetId];
        if (source is null || target is null)
            return null;

        var sourceHandle = ResolveSourceHandle(edge);
        var targetHandle = ResolveTargetHandle(edge);
        if (sourceHandle is null || targetHandle is null)
            return null;

        var context = new EdgeRouteContext(
            HandlePosition(source, sourceHandle),
            sourceHandle.Side,
            HandlePosition(target, targetHandle),
            targetHandle.Side
        );

        var router = edge.CustomRouter ?? RouterFor(edge.Routing);
        var path = router.Route(context);
        _edgePaths[edge.Id] = path;
        _edgePolylines[edge.Id] = Flatten(path);
        EdgeGeometryRebuildCountForTests++;
        return path;
    }

    internal IReadOnlyList<GraphPoint> PolylineFor(GraphEdge edge)
    {
        PathFor(edge);
        return _edgePolylines.GetValueOrDefault(edge.Id, []);
    }

    private static IEdgeRouter RouterFor(GraphEdgeRouting routing) =>
        routing switch
        {
            GraphEdgeRouting.Straight => StraightEdgeRouter.Instance,
            GraphEdgeRouting.SimpleBezier => SimpleBezierEdgeRouter.Instance,
            GraphEdgeRouting.Step => StepEdgeRouter.Instance,
            GraphEdgeRouting.SmoothStep => SmoothStepEdgeRouter.Instance,
            _ => BezierEdgeRouter.Instance,
        };

    /// <summary>Approximate the path as a polyline for distance-based hit-testing.</summary>
    private static IReadOnlyList<GraphPoint> Flatten(EdgePath path)
    {
        List<GraphPoint> points = [];
        var current = new GraphPoint(0f, 0f);

        foreach (var segment in path.Segments)
        {
            switch (segment.Kind)
            {
                case EdgeSegmentKind.MoveTo:
                    points.Add(segment.To);
                    break;
                case EdgeSegmentKind.LineTo:
                case EdgeSegmentKind.ArcTo:
                    points.Add(segment.To);
                    break;
                case EdgeSegmentKind.CubicTo:
                    for (int i = 1; i <= BezierFlattenSteps; i++)
                        points.Add(CubicAt(current, segment.Control1, segment.Control2, segment.To, i / (float)BezierFlattenSteps));
                    break;
            }

            current = segment.To;
        }

        return points;
    }

    private static GraphPoint CubicAt(GraphPoint p0, GraphPoint p1, GraphPoint p2, GraphPoint p3, float t)
    {
        float u = 1f - t;
        float a = u * u * u,
            b = 3f * u * u * t,
            c = 3f * u * t * t,
            d = t * t * t;
        return new GraphPoint(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
    }

    private void InvalidateEdgeGeometry()
    {
        _edgePaths.Clear();
        _edgePolylines.Clear();
    }

    private void InvalidateEdgeGeometryFor(GraphNode node)
    {
        foreach (var edge in Edges)
            if (edge.SourceId == node.Id || edge.TargetId == node.Id)
            {
                _edgePaths.Remove(edge.Id);
                _edgePolylines.Remove(edge.Id);
            }
    }

    /// <summary>
    /// Paint the edge layer beneath the node hosts, under the viewport transform so cached
    /// graph-space geometry needs no rebuild when panning or zooming.
    /// </summary>
    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Save and restore rather than applying an inverse transform: the inverse of a
        // fractional scale does not round-trip exactly.
        uint state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        ctx.Translate(Viewport.X, Viewport.Y);
        ctx.Scale(Viewport.Zoom, Viewport.Zoom);

        foreach (var edge in Edges)
            if (!edge.Selected)
                PaintEdge(ctx, edge);

        foreach (var edge in Edges)
            if (edge.Selected)
                PaintEdge(ctx, edge);

        ctx.RestoreState(state);
    }

    private void PaintEdge(IDrawingContext ctx, GraphEdge edge)
    {
        var polyline = PolylineFor(edge);
        if (polyline.Count < 2)
            return;

        var color = edge.Stroke ?? (edge.Selected ? Tokens.Primary.Base : Tokens.Border);
        float width = edge.Selected ? edge.StrokeWidth * 1.25f : edge.StrokeWidth;

        for (int i = 1; i < polyline.Count; i++)
            ctx.DrawLine(polyline[i - 1].X, polyline[i - 1].Y, polyline[i].X, polyline[i].Y, color, width);

        EdgePaintCountForTests++;
    }
}
```

Painting the flattened polyline rather than a retained `IPathBuilder` geometry keeps this task testable headlessly and keeps one source of truth for both painting and hit-testing. If profiling against the 200-node / 300-edge target shows this is too slow, switch `PaintEdge` to a cached `IPathBuilder` geometry, keeping the polyline for hit-testing only.

`SaveState` / `RestoreState` are declared at `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs:307,310` and are what the renderer itself uses around animation transforms.

Finally, delete the two remaining `InvalidateEdgeGeometry` / `InvalidateEdgeGeometryFor` stubs from `NodeGraph.cs`. The two `SyncNodeHostBounds` methods were already made real in Task 10 and **must remain**.

**Three cache-coherence corrections this task must also make** (each closes a stale-geometry path):

1. Grow `OnEdgeChanged` in `NodeGraph.cs` to evict the edge's cached geometry, not just repaint. Without this a removed edge leaks its cache entry and a same-id replacement serves stale geometry:

```csharp
    internal void OnEdgeChanged(GraphEdge edge)
    {
        _edgePaths.Remove(edge.Id);
        _edgePolylines.Remove(edge.Id);
        Invalidate();
    }
```

1b. Also add the `ReferenceEquals(existing, item)` early return to `GraphEdgeCollection.SetItem` that `GraphNodeCollection.SetItem` already has. Without it, `Edges[i] = Edges[i]` fires two `OnEdgeChanged` calls, which after (1) means evicting an edge's geometry and immediately rebuilding it for no reason.

2. Because of (1), the test `CustomRouter_OverridesTheRoutingEnum` must DROP its `graph.InvalidateEdgeGeometryForTests();` line — assigning `CustomRouter` now invalidates on its own. A test that manually invalidates would paper over the very defect (1) fixes.

3. Give `GraphEdge.Routing` and `GraphEdge.CustomRouter` backing-field setters that notify the owner, following the precedent `GraphNode.SetPosition` already sets. Without this, changing an edge's routing at runtime repaints only by accident:

```csharp
    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;

    public GraphEdgeRouting Routing
    {
        get => _routing;
        set
        {
            if (_routing == value)
                return;
            _routing = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private IEdgeRouter? _customRouter;

    /// <summary>Overrides <see cref="Routing"/> when set.</summary>
    public IEdgeRouter? CustomRouter
    {
        get => _customRouter;
        set
        {
            if (ReferenceEquals(_customRouter, value))
                return;
            _customRouter = value;
            Owner?.OnEdgeChanged(this);
        }
    }
```

This replaces the auto-property forms given in Tasks 7 and 13.

Also grow `OnNodeReplaced` here so a replacement node's edges re-route from its position:

```csharp
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode)
    {
        InvalidateEdgeGeometryFor(newNode);
        Invalidate();
    }
```

Also verify whether `RestoreState` restores the clip set by `SetClip`. If it does not, call `ResetClip` before `RestoreState`.

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeRenderingTests"`

Expected: PASS, 11 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphEdgeRenderingTests.cs
git commit -m "feat(win32ui): render graph edges from cached geometry"
```

---

### Task 17: Edge hit-testing

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeHitTestTests.cs`

**Interfaces:**
- Produces on `NodeGraph`: `internal GraphEdge? EdgeAt(float screenX, float screenY)`.

**Tolerance.** The pick radius is `MathF.Max(edge.StrokeWidth, 12f / Viewport.Zoom) / 2f`, evaluated in **graph space**. Dividing the 12-unit floor by zoom keeps the on-screen grab area a constant ~12 device pixels at any zoom, which is the managed equivalent of xyflow's invisible fat interaction path. Topmost wins, so the list is walked in reverse.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphEdgeHitTestTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeHitTestTests
{
    public NodeGraphEdgeHitTestTests() => ThemeManager.Initialize();

    private static NodeGraph StraightAcross()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 100f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 0f, Width = 100f, Height = 100f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight });
        return graph;
    }

    [Fact]
    public void APointOnTheEdge_PicksIt()
    {
        var graph = StraightAcross();

        // The edge runs from (100, 50) to (300, 50) in graph space, which is the same on screen at identity.
        Assert.Equal("e", graph.EdgeAt(200f, 50f)!.Id);
    }

    [Fact]
    public void APointFarFromTheEdge_PicksNothing()
    {
        var graph = StraightAcross();

        Assert.Null(graph.EdgeAt(200f, 200f));
    }

    [Fact]
    public void ThePickAreaIsForgivingWithinAFewPixels()
    {
        var graph = StraightAcross();

        Assert.NotNull(graph.EdgeAt(200f, 54f));
        Assert.Null(graph.EdgeAt(200f, 90f));
    }

    [Fact]
    public void ThePickAreaStaysConstantOnScreenWhenZoomedOut()
    {
        var graph = StraightAcross();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.5f));

        // Graph point (200, 50) is screen (100, 25); 5 device pixels off must still hit.
        Assert.NotNull(graph.EdgeAt(100f, 30f));
    }

    [Fact]
    public void PickingRespectsThePanOffset()
    {
        var graph = StraightAcross();
        graph.SetViewport(new GraphViewport(40f, 25f, 1f));

        Assert.NotNull(graph.EdgeAt(240f, 75f));
        Assert.Null(graph.EdgeAt(200f, 50f));
    }

    [Fact]
    public void TheTopmostEdgeWinsWhenTwoOverlap()
    {
        var graph = StraightAcross();
        graph.Edges.Add(new GraphEdge { Id = "e2", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight });

        Assert.Equal("e2", graph.EdgeAt(200f, 50f)!.Id);
    }

    [Fact]
    public void DanglingEdges_AreNotPickable()
    {
        var graph = StraightAcross();
        graph.Edges.Clear();
        graph.Edges.Add(new GraphEdge { Id = "d", SourceId = "a", TargetId = "gone", Routing = GraphEdgeRouting.Straight });

        Assert.Null(graph.EdgeAt(200f, 50f));
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeHitTestTests"`

Expected: FAIL — `EdgeAt` does not exist.

- [ ] **Step 3: Add the hit-test**

Append to `NodeGraph.EdgeRendering.cs`:

```csharp
    /// <summary>The topmost edge within the pick tolerance of a screen point, or null.</summary>
    internal GraphEdge? EdgeAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            var edge = Edges[i];
            var polyline = PolylineFor(edge);
            if (polyline.Count < 2)
                continue;

            // Keep the grab area a constant width on screen regardless of zoom.
            float tolerance = MathF.Max(edge.StrokeWidth, 12f / Viewport.Zoom) / 2f;

            for (int s = 1; s < polyline.Count; s++)
                if (DistanceToSegment(p, polyline[s - 1], polyline[s]) <= tolerance)
                    return edge;
        }

        return null;
    }

    private static float DistanceToSegment(GraphPoint p, GraphPoint a, GraphPoint b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0f)
            return MathF.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));

        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0f, 1f);
        float cx = a.X + t * dx;
        float cy = a.Y + t * dy;
        return MathF.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphEdgeHitTestTests"`

Expected: PASS, 7 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphEdgeHitTestTests.cs
git commit -m "feat(win32ui): pick graph edges by polyline distance"
```

---

### Task 18: Selection and events

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs` (forward presses to the graph)
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs` (edge picking on canvas press)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphSelectionTests.cs`

**Interfaces:**
- Produces on `NodeGraph`:
  - `public IReadOnlyList<GraphNode> SelectedNodes { get; }`, `public IReadOnlyList<GraphEdge> SelectedEdges { get; }`
  - `public void SelectNode(GraphNode node, bool additive = false)`, `public void SelectEdge(GraphEdge edge, bool additive = false)`, `public void ClearSelection()`, `public void SelectAll()`
  - `public event EventHandler<EventArgs>? SelectionChanged`
  - `internal void OnHostPressed(GraphNodeHost host, MouseButton button, int hostX, int hostY)`
- Produces in `NodeGraphEvents.cs`: `public sealed class GraphConnectionEventArgs`, `public sealed class GraphDeletionEventArgs`, `public sealed class GraphNodeDragEventArgs`. Tasks 21 and 23 raise them; declaring them here keeps event types in one file.

**Modifier state.** Ctrl-toggle needs keyboard modifiers at press time. There is no shared helper for this; the framework's idiom is a direct key-state read, as in `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs:288-289`. Task 21 adds `IsShiftDown()` and `IsControlDown()` to `NodeGraph.Keyboard.cs` using exactly that expression. Tests drive the additive path through the public `SelectNode(node, additive: true)` overload, so they never depend on the modifier plumbing.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphSelectionTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphSelectionTests
{
    public NodeGraphSelectionTests() => ThemeManager.Initialize();

    private static NodeGraph ThreeNodes()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 200f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "c", X = 400f, Y = 0f, Width = 100f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight });
        return graph;
    }

    [Fact]
    public void SelectNode_ReplacesTheSelectionByDefault()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
        Assert.False(graph.Nodes["a"]!.Selected);
    }

    [Fact]
    public void SelectNode_Additive_AccumulatesAndToggles()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        Assert.Equal(2, graph.SelectedNodes.Count);

        graph.SelectNode(graph.Nodes["a"]!, additive: true);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void UnselectableNodes_AreNeverSelected()
    {
        var graph = ThreeNodes();
        graph.Nodes["a"]!.Selectable = false;

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void SelectEdge_ClearsNodeSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.SelectEdge(graph.Edges["e"]!);

        Assert.Empty(graph.SelectedNodes);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void ClearSelection_EmptiesBothSets()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectEdge(graph.Edges["e"]!, additive: true);

        graph.ClearSelection();

        Assert.Empty(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    [Fact]
    public void SelectAll_TakesEveryNodeAndEdge()
    {
        var graph = ThreeNodes();

        graph.SelectAll();

        Assert.Equal(3, graph.SelectedNodes.Count);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void SelectionChanged_FiresOnceForEachRealChange()
    {
        var graph = ThreeNodes();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["a"]!);
        graph.ClearSelection();

        Assert.Equal(2, fired);
    }

    [Fact]
    public void PressingBlankCanvas_ClearsTheSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDown(MouseButton.Left, 700, 500);
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void PressingAnEdge_SelectsIt()
    {
        var graph = ThreeNodes();

        // The straight edge runs from (100, 25) to (200, 25).
        graph.OnMouseDown(MouseButton.Left, 150, 25);
        graph.OnMouseUp(MouseButton.Left, 150, 25);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);
    }

    [Fact]
    public void PressingANodeHost_SelectsItsNode()
    {
        var graph = ThreeNodes();
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        host.OnMouseDown(MouseButton.Left, 10, 10);
        host.OnMouseUp(MouseButton.Left, 10, 10);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphSelectionTests"`

Expected: FAIL — no selection API exists.

- [ ] **Step 3: Create the event args**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraphEvents.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

/// <summary>Raised before and after a connection is made. Cancel the "creating" phase to veto it.</summary>
public sealed class GraphConnectionEventArgs(GraphConnection connection) : EventArgs
{
    public GraphConnection Connection { get; } = connection;

    /// <summary>The edge that was created. Null during the cancelable phase.</summary>
    public GraphEdge? Edge { get; init; }

    public bool Cancel { get; set; }
}

/// <summary>Raised before and after nodes and edges are deleted. Cancel the "deleting" phase to veto it.</summary>
public sealed class GraphDeletionEventArgs(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphEdge> edges) : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<GraphEdge> Edges { get; } = edges;

    public bool Cancel { get; set; }
}

/// <summary>Raised when a node drag completes, carrying enough to support an undo stack later.</summary>
public sealed class GraphNodeDragEventArgs(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphPoint> from, IReadOnlyList<GraphPoint> to) : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<GraphPoint> From { get; } = from;

    public IReadOnlyList<GraphPoint> To { get; } = to;
}
```

- [ ] **Step 4: Add the selection partial**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private readonly List<GraphNode> _selectedNodes = [];

    private readonly List<GraphEdge> _selectedEdges = [];

    public IReadOnlyList<GraphNode> SelectedNodes => _selectedNodes;

    public IReadOnlyList<GraphEdge> SelectedEdges => _selectedEdges;

    public event EventHandler<EventArgs>? SelectionChanged;

    public void SelectNode(GraphNode node, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!node.Selectable)
        {
            if (!additive)
                ClearSelection();
            return;
        }

        bool changed;
        if (additive)
        {
            changed = true;
            if (_selectedNodes.Remove(node))
                node.Selected = false;
            else
            {
                _selectedNodes.Add(node);
                node.Selected = true;
            }
        }
        else
        {
            changed = _selectedNodes.Count != 1 || _selectedNodes[0] != node || _selectedEdges.Count > 0;
            DeselectAllCore();
            _selectedNodes.Add(node);
            node.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void SelectEdge(GraphEdge edge, bool additive = false)
    {
        ArgumentNullException.ThrowIfNull(edge);

        bool changed;
        if (additive)
        {
            changed = true;
            if (_selectedEdges.Remove(edge))
                edge.Selected = false;
            else
            {
                _selectedEdges.Add(edge);
                edge.Selected = true;
            }
        }
        else
        {
            changed = _selectedEdges.Count != 1 || _selectedEdges[0] != edge || _selectedNodes.Count > 0;
            DeselectAllCore();
            _selectedEdges.Add(edge);
            edge.Selected = true;
        }

        if (changed)
            RaiseSelectionChanged();
    }

    public void ClearSelection()
    {
        if (_selectedNodes.Count == 0 && _selectedEdges.Count == 0)
            return;

        DeselectAllCore();
        RaiseSelectionChanged();
    }

    public void SelectAll()
    {
        DeselectAllCore();
        foreach (var node in Nodes)
            if (node.Selectable)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }

        foreach (var edge in Edges)
        {
            edge.Selected = true;
            _selectedEdges.Add(edge);
        }

        RaiseSelectionChanged();
    }

    private void DeselectAllCore()
    {
        foreach (var node in _selectedNodes)
            node.Selected = false;
        foreach (var edge in _selectedEdges)
            edge.Selected = false;
        _selectedNodes.Clear();
        _selectedEdges.Clear();
    }

    private void RaiseSelectionChanged()
    {
        SyncNodeHostStyles();
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncNodeHostStyles()
    {
        foreach (var host in _hosts.Values)
            host.InvalidateBoxStyleForSelection();
    }

    /// <summary>
    /// Drop anything no longer in the graph from the selection. Removal happens through several
    /// paths — direct, cascade, replace — and a stale entry would keep a detached object alive
    /// and let Delete act on something already gone.
    /// </summary>
    private void PruneSelection()
    {
        int removed = _selectedNodes.RemoveAll(n => Nodes[n.Id] is null || !ReferenceEquals(Nodes[n.Id], n));
        removed += _selectedEdges.RemoveAll(e => Edges[e.Id] is null || !ReferenceEquals(Edges[e.Id], e));
        if (removed > 0)
            RaiseSelectionChanged();
    }
}
```

**Wire `PruneSelection` into the removal paths.** In `NodeGraph.cs`, call it at the end of `OnNodeRemoved` and `OnEdgeChanged`, and at the end of `OnNodeReplaced` — a same-id replacement must carry the selection across to the new object rather than dropping it, so `OnNodeReplaced` first swaps the object in place:

```csharp
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode)
    {
        int index = _selectedNodes.IndexOf(oldNode);
        if (index >= 0)
        {
            oldNode.Selected = false;
            newNode.Selected = true;
            _selectedNodes[index] = newNode;
        }

        InvalidateEdgeGeometryFor(newNode);
        Invalidate();
    }
```

Selection follows the id, matching how edges resolve their endpoints.

Add to `GraphNodeHost`:

```csharp
    internal void InvalidateBoxStyleForSelection() => InvalidateBoxStyle(animate: false, StateChangeKind.Toggle);

    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        (Parent as NodeGraph)?.OnHostPressed(this, button, x, y);
```

If `InvalidateBoxStyle`'s parameter names or `StateChangeKind` members differ, read `src/Darkraise.Win32UI/Controls/Control.cs:872` and use the real signature.

- [ ] **Step 5: Wire presses into selection**

In `NodeGraph.Interaction.cs`, extend `OnMouseDown` so a canvas press picks an edge before falling back to pan, and add the host-forwarding entry point:

```csharp
    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button is not (MouseButton.Left or MouseButton.Middle))
            return;

        _pressX = x;
        _pressY = y;
        _panOrigin = Viewport;

        if (button == MouseButton.Left && EdgeAt(x, y) is { } edge)
        {
            SelectEdge(edge);
            _mode = InteractionMode.None;
            return;
        }

        if (button == MouseButton.Left)
            _pressClearedSelection = true;

        _mode = InteractionMode.Panning;
        CaptureMouse();
    }

    private bool _pressClearedSelection;

    internal void OnHostPressed(GraphNodeHost host, MouseButton button, int hostX, int hostY)
    {
        if (button != MouseButton.Left)
            return;

        SelectNode(host.Node);
    }
```

Then in `OnMouseUp`, clear the selection when a left press on blank canvas ended without panning:

```csharp
    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        bool wasPan = _mode == InteractionMode.Panning;
        bool moved = Math.Abs(x - _pressX) > 2 || Math.Abs(y - _pressY) > 2;

        if (_mode != InteractionMode.None)
        {
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
        }

        if (button == MouseButton.Left && wasPan && !moved && _pressClearedSelection)
            ClearSelection();

        _pressClearedSelection = false;
    }
```

- [ ] **Step 6: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphSelectionTests"`

Expected: PASS, 10 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphSelectionTests.cs
git commit -m "feat(win32ui): add NodeGraph selection model and events"
```

---

### Task 19: Marquee selection

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Selection.cs`, `NodeGraph.Interaction.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphMarqueeTests.cs`

**Interfaces:**
- Produces on `NodeGraph`: `internal bool IsMarqueeActiveForTests`, `internal (float X, float Y, float W, float H) MarqueeRectForTests`, `internal void BeginMarqueeForTests(int x, int y)`.

**Behaviour.** Shift plus left-drag on blank canvas draws a marquee. Selection is by **intersection**, not containment — a node partly inside the rectangle is selected, matching Figma and Blender rather than xyflow's default. Edge membership is evaluated **once, on completion**: an edge is selected when both its endpoints ended up selected. The marquee paints in the foreground overlay pass so it sits above node content.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphMarqueeTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMarqueeTests
{
    public NodeGraphMarqueeTests() => ThemeManager.Initialize();

    private static NodeGraph ThreeNodes()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 200f, Y = 0f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "c", X = 500f, Y = 400f, Width = 100f, Height = 50f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b", Routing = GraphEdgeRouting.Straight });
        return graph;
    }

    private static void DragMarquee(NodeGraph graph, int x1, int y1, int x2, int y2)
    {
        graph.BeginMarqueeForTests(x1, y1);
        graph.OnMouseMove(x2, y2);
        graph.OnMouseUp(MouseButton.Left, x2, y2);
    }

    [Fact]
    public void MarqueeSelectsEveryIntersectingNode()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 350, 100);

        Assert.Equal(2, graph.SelectedNodes.Count);
        Assert.Contains(graph.SelectedNodes, n => n.Id == "a");
        Assert.Contains(graph.SelectedNodes, n => n.Id == "b");
    }

    [Fact]
    public void PartialOverlapCounts_ContainmentIsNotRequired()
    {
        var graph = ThreeNodes();

        // Clips only the right sliver of node a.
        DragMarquee(graph, 90, 20, 150, 40);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("a", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void MarqueeDrawnRightToLeft_StillSelects()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 350, 100, 0, 0);

        Assert.Equal(2, graph.SelectedNodes.Count);
    }

    [Fact]
    public void EdgesAreSelectedWhenBothEndpointsAre()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 350, 100);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);
    }

    [Fact]
    public void EdgesAreNotSelectedWhenOnlyOneEndpointIs()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 150, 100);

        Assert.Single(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    [Fact]
    public void MarqueeRespectsTheViewportTransform()
    {
        var graph = ThreeNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.5f));

        // At half zoom, node a occupies screen 0..50 x 0..25.
        DragMarquee(graph, 0, 0, 40, 20);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("a", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void MarqueeEnds_OnMouseUp()
    {
        var graph = ThreeNodes();

        graph.BeginMarqueeForTests(0, 0);
        Assert.True(graph.IsMarqueeActiveForTests);

        graph.OnMouseUp(MouseButton.Left, 100, 100);

        Assert.False(graph.IsMarqueeActiveForTests);
    }

    [Fact]
    public void EmptyMarquee_ClearsTheSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        DragMarquee(graph, 700, 500, 780, 560);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void MarqueeRect_IsNormalisedRegardlessOfDragDirection()
    {
        var graph = ThreeNodes();

        graph.BeginMarqueeForTests(300, 200);
        graph.OnMouseMove(100, 50);

        var rect = graph.MarqueeRectForTests;
        Assert.Equal(100f, rect.X, 3);
        Assert.Equal(50f, rect.Y, 3);
        Assert.Equal(200f, rect.W, 3);
        Assert.Equal(150f, rect.H, 3);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarqueeTests"`

Expected: FAIL — no marquee members exist.

- [ ] **Step 3: Implement the marquee**

Append to `NodeGraph.Selection.cs`:

```csharp
    private bool _marqueeActive;

    private int _marqueeStartX;

    private int _marqueeStartY;

    private int _marqueeCurrentX;

    private int _marqueeCurrentY;

    internal bool IsMarqueeActiveForTests => _marqueeActive;

    internal (float X, float Y, float W, float H) MarqueeRectForTests => MarqueeScreenRect();

    internal void BeginMarqueeForTests(int x, int y) => BeginMarquee(x, y);

    private void BeginMarquee(int x, int y)
    {
        _marqueeActive = true;
        _marqueeStartX = _marqueeCurrentX = x;
        _marqueeStartY = _marqueeCurrentY = y;
        _mode = InteractionMode.Marquee;
        CaptureMouse();
    }

    private void UpdateMarquee(int x, int y)
    {
        _marqueeCurrentX = x;
        _marqueeCurrentY = y;
        Invalidate();
    }

    private (float X, float Y, float W, float H) MarqueeScreenRect()
    {
        float x = Math.Min(_marqueeStartX, _marqueeCurrentX);
        float y = Math.Min(_marqueeStartY, _marqueeCurrentY);
        return (x, y, Math.Abs(_marqueeCurrentX - _marqueeStartX), Math.Abs(_marqueeCurrentY - _marqueeStartY));
    }

    /// <summary>Commit the marquee: intersecting nodes, then edges whose endpoints are both in.</summary>
    private void CommitMarquee()
    {
        _marqueeActive = false;
        var (rx, ry, rw, rh) = MarqueeScreenRect();
        var topLeft = ScreenToGraph(rx, ry);
        var bottomRight = ScreenToGraph(rx + rw, ry + rh);

        DeselectAllCore();

        foreach (var node in Nodes)
        {
            if (!node.Selectable || !node.Visible)
                continue;

            bool intersects =
                node.X < bottomRight.X
                && node.X + node.EffectiveWidth > topLeft.X
                && node.Y < bottomRight.Y
                && node.Y + node.EffectiveHeight > topLeft.Y;

            if (intersects)
            {
                node.Selected = true;
                _selectedNodes.Add(node);
            }
        }

        foreach (var edge in Edges)
        {
            var source = Nodes[edge.SourceId];
            var target = Nodes[edge.TargetId];
            if (source is not null && target is not null && source.Selected && target.Selected)
            {
                edge.Selected = true;
                _selectedEdges.Add(edge);
            }
        }

        RaiseSelectionChanged();
    }
```

In `NodeGraph.Interaction.cs`, branch on Shift at press time, route moves, and commit on release:

```csharp
        if (button == MouseButton.Left && IsShiftDown())
        {
            BeginMarquee(x, y);
            return;
        }
```

placed immediately after the edge-picking branch, plus in `OnMouseMove`:

```csharp
        if (_mode == InteractionMode.Marquee)
        {
            UpdateMarquee(x, y);
            return;
        }
```

and at the top of `OnMouseUp`:

```csharp
        if (_mode == InteractionMode.Marquee)
        {
            CommitMarquee();
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            return;
        }
```

`IsShiftDown()` is the direct key-state read added in Task 21 (`(NativeMethods.GetKeyState(0x10) & 0x8000) != 0`, the idiom at `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs:289`). If Task 19 is implemented before Task 21, add the helper here instead. The tests bypass it through `BeginMarqueeForTests`.

- [ ] **Step 4: Paint the marquee in the overlay pass**

Add to `NodeGraph.EdgeRendering.cs`:

```csharp
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (!_marqueeActive)
            return;

        var (x, y, w, h) = MarqueeScreenRect();
        ctx.FillRectangle(x, y, w, h, Tokens.SelectionFill);
        ctx.DrawRectangle(x, y, w, h, Tokens.Primary.Base, 1f);
    }
```

- [ ] **Step 5: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphMarqueeTests"`

Expected: PASS, 9 tests.

- [ ] **Step 6: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphMarqueeTests.cs
git commit -m "feat(win32ui): add marquee selection to NodeGraph"
```

---

### Task 20: Node dragging with snap-to-grid

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphDragTests.cs`

**Interfaces:**
- Produces on `NodeGraph`: `public event EventHandler<GraphNodeDragEventArgs>? NodeDragCompleted`; `internal void BeginNodeDragForTests(GraphNode node, int screenX, int screenY)`; `internal void CancelDragForTests()`.

**Behaviour.** A press on host chrome selects the node and arms a drag; the drag starts once movement passes the system drag threshold. Dragging a selected node moves the **whole selection**. Deltas are converted to graph units by dividing by zoom, so drag tracking is exact at any zoom. With `SnapToGrid`, the **primary** node snaps to the grid and every other selected node moves by that same offset, preserving relative layout — this is xyflow's `calculateSnapOffset`. Escape cancels and restores the original positions.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphDragTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphDragTests
{
    public NodeGraphDragTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 300f, Width = 80f, Height = 40f });
        return graph;
    }

    [Fact]
    public void DraggingANode_MovesItByTheScreenDelta()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140f, node.X, 3);
        Assert.Equal(120f, node.Y, 3);
    }

    [Fact]
    public void DragDeltasAreDividedByZoom()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 200, 200);
        graph.OnMouseMove(240, 200);
        graph.OnMouseUp(MouseButton.Left, 240, 200);

        // 40 device pixels at 2x zoom is 20 graph units.
        Assert.Equal(120f, node.X, 3);
    }

    [Fact]
    public void DraggingMovesTheWholeSelection()
    {
        var graph = TwoNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(130, 110);
        graph.OnMouseUp(MouseButton.Left, 130, 110);

        Assert.Equal(120f, graph.Nodes["a"]!.X, 3);
        Assert.Equal(320f, graph.Nodes["b"]!.X, 3);
    }

    [Fact]
    public void UndraggableNodesDoNotMove()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Draggable = false;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(200, 200);
        graph.OnMouseUp(MouseButton.Left, 200, 200);

        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void SnapToGrid_QuantisesThePrimaryNode()
    {
        var graph = TwoNodes();
        graph.SnapToGrid = true;
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(118, 110);
        graph.OnMouseUp(MouseButton.Left, 118, 110);

        // 100 + 8 = 108 snaps to the nearest multiple of 15, which is 105.
        Assert.Equal(105f, node.X, 3);
    }

    [Fact]
    public void SnapToGrid_PreservesRelativeLayoutOfTheSelection()
    {
        var graph = TwoNodes();
        graph.SnapToGrid = true;
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        float before = graph.Nodes["b"]!.X - graph.Nodes["a"]!.X;

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(118, 110);
        graph.OnMouseUp(MouseButton.Left, 118, 110);

        Assert.Equal(before, graph.Nodes["b"]!.X - graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void EscapeCancelsTheDragAndRestoresPositions()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(300, 300);
        graph.CancelDragForTests();

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
    }

    [Fact]
    public void NodeDragCompleted_ReportsBothPositions()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        GraphNodeDragEventArgs? captured = null;
        graph.NodeDragCompleted += (_, e) => captured = e;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseUp(MouseButton.Left, 150, 110);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
        Assert.Equal(new GraphPoint(100f, 100f), captured.From[0]);
        Assert.Equal(new GraphPoint(140f, 100f), captured.To[0]);
    }

    [Fact]
    public void ACancelledDragRaisesNoCompletionEvent()
    {
        var graph = TwoNodes();
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(200, 200);
        graph.CancelDragForTests();

        Assert.Equal(0, fired);
    }

    [Fact]
    public void DraggingMovesTheHostedControlToo()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140, graph.HostFor(node)!.X);
        Assert.Equal(120, graph.HostFor(node)!.Y);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphDragTests"`

Expected: FAIL — no drag members exist.

- [ ] **Step 3: Implement dragging**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.NodeDrag.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private readonly List<GraphNode> _draggingNodes = [];

    private readonly List<GraphPoint> _dragOrigins = [];

    private GraphNode? _dragPrimary;

    private int _dragStartX;

    private int _dragStartY;

    public event EventHandler<GraphNodeDragEventArgs>? NodeDragCompleted;

    internal void BeginNodeDragForTests(GraphNode node, int screenX, int screenY) => BeginNodeDrag(node, screenX, screenY);

    internal void CancelDragForTests() => CancelNodeDrag();

    private void BeginNodeDrag(GraphNode node, int screenX, int screenY)
    {
        _draggingNodes.Clear();
        _dragOrigins.Clear();

        // Dragging a node that is part of the selection moves the whole selection.
        if (node.Selected && _selectedNodes.Count > 0)
            _draggingNodes.AddRange(_selectedNodes.Where(n => n.Draggable));
        else if (node.Draggable)
            _draggingNodes.Add(node);

        if (_draggingNodes.Count == 0)
        {
            _dragPrimary = null;
            _mode = InteractionMode.None;
            return;
        }

        _dragPrimary = _draggingNodes.Contains(node) ? node : _draggingNodes[0];
        foreach (var dragged in _draggingNodes)
            _dragOrigins.Add(new GraphPoint(dragged.X, dragged.Y));

        _dragStartX = screenX;
        _dragStartY = screenY;
        _mode = InteractionMode.DraggingNodes;
        CaptureMouse();
    }

    private void UpdateNodeDrag(int screenX, int screenY)
    {
        if (_dragPrimary is null)
            return;

        float dx = (screenX - _dragStartX) / Viewport.Zoom;
        float dy = (screenY - _dragStartY) / Viewport.Zoom;

        int primaryIndex = _draggingNodes.IndexOf(_dragPrimary);
        var primaryOrigin = _dragOrigins[primaryIndex];
        float targetX = primaryOrigin.X + dx;
        float targetY = primaryOrigin.Y + dy;

        // Snap the primary node, then shift the rest by the same offset so the
        // selection keeps its relative layout.
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            targetX = MathF.Round(targetX / SnapGrid.Width) * SnapGrid.Width;
            targetY = MathF.Round(targetY / SnapGrid.Height) * SnapGrid.Height;
        }

        float offsetX = targetX - primaryOrigin.X;
        float offsetY = targetY - primaryOrigin.Y;

        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragOrigins[i].X + offsetX, _dragOrigins[i].Y + offsetY);
    }

    private void EndNodeDrag()
    {
        if (_draggingNodes.Count == 0)
            return;

        var nodes = _draggingNodes.ToArray();
        var from = _dragOrigins.ToArray();
        var to = nodes.Select(n => new GraphPoint(n.X, n.Y)).ToArray();

        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragPrimary = null;

        NodeDragCompleted?.Invoke(this, new GraphNodeDragEventArgs(nodes, from, to));
    }

    private void CancelNodeDrag()
    {
        for (int i = 0; i < _draggingNodes.Count; i++)
            _draggingNodes[i].SetPosition(_dragOrigins[i].X, _dragOrigins[i].Y);

        _draggingNodes.Clear();
        _dragOrigins.Clear();
        _dragPrimary = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }
}
```

Wire it into `NodeGraph.Interaction.cs`. In `OnHostPressed`, arm the drag after selecting:

```csharp
    internal void OnHostPressed(GraphNodeHost host, MouseButton button, int hostX, int hostY)
    {
        if (button != MouseButton.Left)
            return;

        if (!host.Node.Selected)
            SelectNode(host.Node);

        BeginNodeDrag(host.Node, host.X + hostX, host.Y + hostY);
    }
```

In `OnMouseMove`, before the pan branch:

```csharp
        if (_mode == InteractionMode.DraggingNodes)
        {
            UpdateNodeDrag(x, y);
            return;
        }
```

In `OnMouseUp`, before the pan handling:

```csharp
        if (_mode == InteractionMode.DraggingNodes)
        {
            EndNodeDrag();
            _mode = InteractionMode.None;
            ReleaseMouseCapture();
            return;
        }
```

The system drag threshold (`SM_CXDRAG`) is not applied in this task, because `OnHostPressed` begins the drag immediately and a press with no movement produces a zero delta, leaving positions untouched. Add the threshold only if click-jiggle shows up in the demo.

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphDragTests"`

Expected: PASS, 10 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphDragTests.cs
git commit -m "feat(win32ui): drag graph nodes with grid snapping"
```

---

### Task 21: Keyboard — delete, nudge, select-all, escape

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphKeyboardTests.cs`

**Interfaces:**
- Produces on `NodeGraph`:
  - `public event EventHandler<GraphDeletionEventArgs>? Deleting`, `public event EventHandler<GraphDeletionEventArgs>? Deleted`
  - `public void DeleteSelection()`
  - `internal bool HandleKeyForTests(int keyCode, bool shift)`
  - an override of `OnKeyDown`

**Behaviour.** Delete and Backspace delete the selection, honouring `Deletable` and the cancelable `Deleting` event. Arrows nudge by 1 graph unit, or 10 with Shift; when `SnapToGrid` is on an arrow moves exactly one grid cell and Shift has no further effect. Ctrl+A selects all. Escape cancels an active drag, otherwise clears the selection.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphKeyboardTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphKeyboardTests
{
    public NodeGraphKeyboardTests() => ThemeManager.Initialize();

    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkDelete = 0x2E;
    private const int VkEscape = 0x1B;

    private static NodeGraph TwoConnected()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 300f, Y = 100f, Width = 80f, Height = 40f });
        graph.Edges.Add(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" });
        return graph;
    }

    [Fact]
    public void Delete_RemovesSelectedNodesAndTheirEdges()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void Delete_RemovesASelectedEdgeWithoutTouchingNodes()
    {
        var graph = TwoConnected();
        graph.SelectEdge(graph.Edges["e"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void UndeletableItemsSurvive()
    {
        var graph = TwoConnected();
        graph.Nodes["a"]!.Deletable = false;
        graph.SelectAll();

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
        Assert.Equal("a", graph.Nodes[0].Id);
    }

    [Fact]
    public void Deleting_CanVetoTheDeletion()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.Deleting += (_, e) => e.Cancel = true;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
    }

    [Fact]
    public void Deleted_ReportsWhatWasRemoved()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        GraphDeletionEventArgs? captured = null;
        graph.Deleted += (_, e) => captured = e;

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
        Assert.Equal("a", captured.Nodes[0].Id);
    }

    [Fact]
    public void ArrowNudgesOneUnit()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(101f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void ShiftArrowNudgesTenUnits()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkLeft, shift: true);

        Assert.Equal(90f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void WithSnapping_ArrowMovesExactlyOneCellAndShiftChangesNothing()
    {
        var graph = TwoConnected();
        graph.SnapToGrid = true;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);
        Assert.Equal(115f, graph.Nodes["a"]!.X, 3);

        graph.HandleKeyForTests(VkRight, shift: true);
        Assert.Equal(130f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void NudgingSkipsUndraggableNodes()
    {
        var graph = TwoConnected();
        graph.Nodes["a"]!.Draggable = false;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkRight, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void EscapeClearsTheSelection()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void EscapeDuringADragCancelsItInsteadOfClearing()
    {
        var graph = TwoConnected();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(200, 200);

        graph.HandleKeyForTests(VkEscape, shift: false);

        Assert.Equal(100f, graph.Nodes["a"]!.X, 3);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void DeleteWithAnEmptySelectionDoesNothing()
    {
        var graph = TwoConnected();

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphKeyboardTests"`

Expected: FAIL — no keyboard members exist.

- [ ] **Step 3: Implement the keyboard partial**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Keyboard.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    private const int VkBack = 0x08;
    private const int VkEscape = 0x1B;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkA = 0x41;
    private const int VkDelete = 0x2E;

    public event EventHandler<GraphDeletionEventArgs>? Deleting;

    public event EventHandler<GraphDeletionEventArgs>? Deleted;

    internal bool HandleKeyForTests(int keyCode, bool shift) => HandleKey(keyCode, shift, control: false);

    protected internal override bool OnKeyDown(int keyCode) => HandleKey(keyCode, IsShiftDown(), IsControlDown()) || base.OnKeyDown(keyCode);

    private bool HandleKey(int keyCode, bool shift, bool control)
    {
        switch (keyCode)
        {
            case VkDelete:
            case VkBack:
                DeleteSelection();
                return true;

            case VkEscape:
                if (_mode == InteractionMode.DraggingNodes)
                    CancelNodeDrag();
                else if (_mode == InteractionMode.Connecting)
                    CancelConnection();
                else
                    ClearSelection();
                return true;

            case VkA when control:
                SelectAll();
                return true;

            case VkLeft:
                Nudge(-1, 0, shift);
                return true;
            case VkRight:
                Nudge(1, 0, shift);
                return true;
            case VkUp:
                Nudge(0, -1, shift);
                return true;
            case VkDown:
                Nudge(0, 1, shift);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Move the selection one step. Snapping makes a step exactly one grid cell, in which case
    /// Shift adds nothing — a snapped graph has no meaningful sub-cell position to jump to.
    /// </summary>
    private void Nudge(int dx, int dy, bool shift)
    {
        if (_selectedNodes.Count == 0)
            return;

        float stepX,
            stepY;
        if (SnapToGrid && SnapGrid.Width > 0 && SnapGrid.Height > 0)
        {
            stepX = SnapGrid.Width;
            stepY = SnapGrid.Height;
        }
        else
        {
            stepX = stepY = shift ? 10f : 1f;
        }

        foreach (var node in _selectedNodes)
            if (node.Draggable)
                node.SetPosition(node.X + dx * stepX, node.Y + dy * stepY);
    }

    /// <summary>Delete every deletable selected node and edge, subject to the cancelable <see cref="Deleting"/> event.</summary>
    public void DeleteSelection()
    {
        var nodes = _selectedNodes.Where(n => n.Deletable).ToArray();
        var edges = _selectedEdges.Where(e => e.Deletable).ToArray();
        if (nodes.Length == 0 && edges.Length == 0)
            return;

        var args = new GraphDeletionEventArgs(nodes, edges);
        Deleting?.Invoke(this, args);
        if (args.Cancel)
            return;

        foreach (var edge in edges)
            Edges.Remove(edge);
        foreach (var node in nodes)
            Nodes.Remove(node);

        ClearSelection();
        Deleted?.Invoke(this, new GraphDeletionEventArgs(nodes, edges));
    }
}
```

`ClearSelection` must tolerate items already detached — removing a node clears its `Selected` flag path through `DeselectAllCore`, which only touches the list, so this is safe. `CancelConnection()` does not exist until Task 23. Declare a normal private no-op method `private void CancelConnection() { }` in this file; Task 23 deletes this stub and defines the real one in `NodeGraph.Connection.cs`.

Add the two modifier helpers to this file as well. There is **no** shared helper to reuse — the framework's idiom is a direct key-state read (`src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs:288-289`):

```csharp
    private static bool IsShiftDown() => (Core.NativeMethods.GetKeyState(0x10) & 0x8000) != 0;

    private static bool IsControlDown() => (Core.NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
```

These are headless-safe: with no window, `GetKeyState` reports not-pressed, so tests stay deterministic and drive the modifier paths through the test seams instead.

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphKeyboardTests"`

Expected: PASS, 12 tests.

- [ ] **Step 5: Close Milestone C1**

```bash
csharpier .
dotnet build "Darkraise Framework.slnx"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphKeyboardTests.cs
git commit -m "feat(win32ui): add NodeGraph keyboard and deletion"
dotnet build-server shutdown
```

Confirm 0 test failures and warnings at or below 394. The control is now a complete static-graph editor.

---

# Milestone C2 — handles, connection, builder and demo

---

### Task 22: Handle painting and hit geometry

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/GraphNodeHost.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.EdgeRendering.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs`

**Interfaces:**
- Produces on `NodeGraph`: `internal (GraphNode Node, GraphHandle Handle)? HandleAt(float screenX, float screenY)`.
- Produces on `GraphNodeHost`: an override of `OnPaintForeground` that paints the node's handles.

**Geometry.** A handle is a circle of **4 graph units** radius centred on the node border, painted by the host in its own coordinate space and therefore multiplied by zoom explicitly — the child render transform applies to the host's *children*, not to its own painting. Handles may draw outside the host's bounds: `BoxStyle.ClipContent` defaults to `false` (`src/Darkraise.Win32UI/Graphics/BoxStyle.cs:80`), so a control's own painting is not clipped, the same mechanism the focus-ring halo uses (`src/Darkraise.Win32UI/Graphics/FocusRing.cs:33`). **The host's bounds are never inflated.**

Handles paint in the host's **foreground** pass, not its content pass. The box-model order is background, border, `OnPaintContent`, children, `OnPaintForeground` (`src/Darkraise.Win32UI/Controls/Control.cs:1203`), so painting handles in the content pass would hide each handle's inner half behind the node's content.

The press-hit radius is **6 graph units**, larger than the visual radius so handles are easy to grab. `HandleAt` runs on the graph and covers both the in-bounds part of a handle and its overhang, so it does not matter whether the press reached the host or fell through to the canvas.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHandleTests
{
    public NodeGraphHandleTests() => ThemeManager.Initialize();

    private static NodeGraph OneNode()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 100f, Height = 50f });
        return graph;
    }

    [Fact]
    public void PressingTheRightHandleCentreFindsIt()
    {
        var graph = OneNode();

        // The right handle sits at graph (200, 125).
        var hit = graph.HandleAt(200f, 125f);

        Assert.NotNull(hit);
        Assert.Equal("a", hit!.Value.Node.Id);
        Assert.Equal(HandleSide.Right, hit.Value.Handle.Side);
    }

    [Fact]
    public void TheHitRadiusIsSixGraphUnits()
    {
        var graph = OneNode();

        Assert.NotNull(graph.HandleAt(205f, 125f));
        Assert.Null(graph.HandleAt(208f, 125f));
    }

    [Fact]
    public void HandlesAreFoundOnTheOverhangOutsideTheNode()
    {
        var graph = OneNode();

        // 3 units to the right of the node's own border, still within the handle.
        Assert.NotNull(graph.HandleAt(203f, 125f));
    }

    [Fact]
    public void HandleHitTestingFollowsTheViewport()
    {
        var graph = OneNode();
        graph.SetViewport(new GraphViewport(20f, 10f, 2f));

        // Graph (200, 125) maps to screen (420, 260).
        Assert.NotNull(graph.HandleAt(420f, 260f));
        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void TheHitRadiusStaysConstantInGraphUnitsWhenZoomed()
    {
        var graph = OneNode();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        // 5 graph units off the centre is 10 device pixels at 2x.
        Assert.NotNull(graph.HandleAt(410f, 250f));
    }

    [Fact]
    public void PointsFarFromAnyHandleFindNothing()
    {
        var graph = OneNode();

        Assert.Null(graph.HandleAt(150f, 125f));
    }

    [Fact]
    public void NonConnectableHandlesAreNotFound()
    {
        var graph = OneNode();
        foreach (var handle in graph.Nodes["a"]!.Handles)
            handle.Connectable = false;

        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void NonConnectableNodesExposeNoHandles()
    {
        var graph = OneNode();
        graph.Nodes["a"]!.Connectable = false;

        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void HostPaintsOneCirclePerHandle()
    {
        var graph = OneNode();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.True(graph.HostFor(graph.Nodes["a"]!)!.HandlePaintCountForTests >= 2);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHandleTests"`

Expected: FAIL — `HandleAt` does not exist.

- [ ] **Step 3: Implement hit-testing and painting**

Append to `NodeGraph.EdgeRendering.cs`:

```csharp
    internal const float HandleVisualRadius = 4f;

    internal const float HandleHitRadius = 6f;

    /// <summary>The connectable handle within the press radius of a screen point, or null.</summary>
    internal (GraphNode Node, GraphHandle Handle)? HandleAt(float screenX, float screenY)
    {
        var p = ScreenToGraph(screenX, screenY);

        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (!node.Visible || !node.Connectable)
                continue;

            foreach (var handle in node.Handles)
            {
                if (!handle.Connectable)
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                if (dx * dx + dy * dy <= HandleHitRadius * HandleHitRadius)
                    return (node, handle);
            }
        }

        return null;
    }
```

Add to `GraphNodeHost`:

```csharp
    internal int HandlePaintCountForTests { get; private set; }

    /// <summary>
    /// Paint the node's handles. The host paints in its own coordinate space, so handle geometry
    /// is scaled by zoom explicitly; the child render transform applies only to children. Handles
    /// deliberately overhang the border, which is safe because BoxStyle.ClipContent is false.
    /// </summary>
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (Parent is not NodeGraph graph)
            return;

        HandlePaintCountForTests = 0;
        float radius = NodeGraph.HandleVisualRadius * _zoom;

        foreach (var handle in Node.Handles)
        {
            var centre = graph.HandlePosition(Node, handle);
            // Convert from graph space into this host's local space.
            float cx = (centre.X - Node.X) * _zoom;
            float cy = (centre.Y - Node.Y) * _zoom;

            // FillEllipse takes a bounding box, not a centre and radius
            // (IDrawingContext.cs:46; see ThemeSettings.cs:936 for the same idiom).
            ctx.FillEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f, Tokens.SurfaceRaised);
            ctx.DrawEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f, Tokens.Border, 1f);
            HandlePaintCountForTests++;
        }
    }
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphHandleTests"`

Expected: PASS, 9 tests.

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphHandleTests.cs
git commit -m "feat(win32ui): paint and hit-test graph node handles"
```

---

### Task 23: Drag-to-connect

**Files:**
- Create: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`
- Modify: `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Interaction.cs`, `NodeGraph.Keyboard.cs` (delete the `CancelConnection` stub), `NodeGraph.EdgeRendering.cs` (paint the pending line)
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`

**Interfaces:**
- Produces on `NodeGraph`:
  - `public event EventHandler<GraphConnectionEventArgs>? ConnectionCreating`, `public event EventHandler<GraphConnectionEventArgs>? ConnectionCreated`
  - `internal void BeginConnectionForTests(GraphNode node, GraphHandle handle, int screenX, int screenY)`
  - `internal bool IsConnectingForTests`, `internal (GraphNode Node, GraphHandle Handle)? ConnectionSnapTargetForTests`
  - `private void CancelConnection()` — the real one, replacing Task 21's stub

**State machine**, ported from `xyflow/packages/system/src/xyhandle/XYHandle.ts`:

1. **Idle** → **PressedOnHandle** on a press inside a handle's hit radius; capture goes to the `NodeGraph`.
2. → **Connecting** once movement exceeds 1 device pixel.
3. Each move: map the pointer to graph space, search for the closest **connectable counter-handle** within a **connection radius of 20 graph units**, snap the line's free end to it, and evaluate validity.
4. On release over a valid snapped target: raise the cancelable `ConnectionCreating`; if not cancelled, **add the `GraphEdge` automatically** and raise `ConnectionCreated`. This differs from xyflow, where the consumer adds the edge; the owned model adds it itself.
5. Escape, or release with no valid target, cancels.

**Validation**, strict mode only in Spec 1: a source may only connect to a target, self-loops on the same node are rejected, both handles and both nodes must be `Connectable`, and finally the user's `IsValidConnection` predicate must agree.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectionTests
{
    public NodeGraphConnectionTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(new GraphNode { Id = "a", X = 100f, Y = 100f, Width = 100f, Height = 50f });
        graph.Nodes.Add(new GraphNode { Id = "b", X = 400f, Y = 100f, Width = 100f, Height = 50f });
        return graph;
    }

    private static (GraphNode Node, GraphHandle Handle) SourceOf(NodeGraph graph, string id)
    {
        var node = graph.Nodes[id]!;
        return (node, node.Handles.First(h => h.Kind == HandleKind.Source));
    }

    private static void Connect(NodeGraph graph, int toX, int toY)
    {
        var (node, handle) = SourceOf(graph, "a");
        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(toX, toY);
        graph.OnMouseUp(MouseButton.Left, toX, toY);
    }

    [Fact]
    public void DraggingFromASourceToATargetCreatesAnEdge()
    {
        var graph = TwoNodes();

        // Node b's target handle sits at graph (400, 125).
        Connect(graph, 400, 125);

        Assert.Single(graph.Edges);
        Assert.Equal("a", graph.Edges[0].SourceId);
        Assert.Equal("b", graph.Edges[0].TargetId);
    }

    [Fact]
    public void TheNewEdgeRecordsBothHandleIds()
    {
        var graph = TwoNodes();

        Connect(graph, 400, 125);

        Assert.Equal("out", graph.Edges[0].SourceHandleId);
        Assert.Equal("in", graph.Edges[0].TargetHandleId);
    }

    [Fact]
    public void TheConnectionSnapsWithinTheConnectionRadius()
    {
        var graph = TwoNodes();

        // 15 graph units short of the handle, inside the 20-unit radius.
        Connect(graph, 385, 125);

        Assert.Single(graph.Edges);
    }

    [Fact]
    public void ReleasingBeyondTheRadiusCreatesNothing()
    {
        var graph = TwoNodes();

        Connect(graph, 300, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void SelfLoopsAreRejected()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(100, 125); // node a's own target handle
        graph.OnMouseUp(MouseButton.Left, 100, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void SourceToSourceIsRejected()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        // Node b's source handle is at graph (500, 125).
        graph.OnMouseMove(500, 125);
        graph.OnMouseUp(MouseButton.Left, 500, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void IsValidConnectionCanVeto()
    {
        var graph = TwoNodes();
        graph.IsValidConnection = _ => false;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void IsValidConnectionSeesTheProposedLink()
    {
        var graph = TwoNodes();
        GraphConnection? seen = null;
        graph.IsValidConnection = c =>
        {
            seen = c;
            return true;
        };

        Connect(graph, 400, 125);

        Assert.Equal(new GraphConnection("a", "out", "b", "in"), seen);
    }

    [Fact]
    public void ConnectionCreatingCanCancel()
    {
        var graph = TwoNodes();
        graph.ConnectionCreating += (_, e) => e.Cancel = true;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void ConnectionCreatedCarriesTheNewEdge()
    {
        var graph = TwoNodes();
        GraphConnectionEventArgs? captured = null;
        graph.ConnectionCreated += (_, e) => captured = e;

        Connect(graph, 400, 125);

        Assert.NotNull(captured);
        Assert.NotNull(captured!.Edge);
        Assert.Same(graph.Edges[0], captured.Edge);
    }

    [Fact]
    public void AnUnconnectableTargetIsRejected()
    {
        var graph = TwoNodes();
        graph.Nodes["b"]!.Connectable = false;

        Connect(graph, 400, 125);

        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void TheSnapTargetIsTrackedDuringTheDrag()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.Equal("b", graph.ConnectionSnapTargetForTests!.Value.Node.Id);
    }

    [Fact]
    public void EscapeCancelsAConnectionInProgress()
    {
        var graph = TwoNodes();
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(395, 125);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.False(graph.IsConnectingForTests);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void PressingAHandleOnTheCanvasStartsAConnectionRatherThanAPan()
    {
        var graph = TwoNodes();

        graph.OnMouseDown(MouseButton.Left, 200, 125);
        graph.OnMouseMove(220, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.Equal(0f, graph.Viewport.X, 3);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests"`

Expected: FAIL — no connection members exist.

- [ ] **Step 3: Implement the state machine**

Create `src/Darkraise.Win32UI/Controls/NodeGraph/NodeGraph.Connection.cs`:

```csharp
namespace Darkraise.Win32UI.Controls;

public partial class NodeGraph
{
    /// <summary>xyflow's default snap distance for finding a counter-handle, in graph units.</summary>
    private const float ConnectionRadius = 20f;

    private GraphNode? _connectionSourceNode;

    private GraphHandle? _connectionSourceHandle;

    private GraphPoint _connectionFreeEnd;

    private (GraphNode Node, GraphHandle Handle)? _connectionSnap;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreating;

    public event EventHandler<GraphConnectionEventArgs>? ConnectionCreated;

    internal bool IsConnectingForTests => _mode == InteractionMode.Connecting;

    internal (GraphNode Node, GraphHandle Handle)? ConnectionSnapTargetForTests => _connectionSnap;

    internal void BeginConnectionForTests(GraphNode node, GraphHandle handle, int screenX, int screenY) =>
        BeginConnection(node, handle, screenX, screenY);

    private void BeginConnection(GraphNode node, GraphHandle handle, int screenX, int screenY)
    {
        _connectionSourceNode = node;
        _connectionSourceHandle = handle;
        _connectionSnap = null;
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _mode = InteractionMode.Connecting;
        CaptureMouse();
    }

    private void UpdateConnection(int screenX, int screenY)
    {
        _connectionFreeEnd = ScreenToGraph(screenX, screenY);
        _connectionSnap = FindSnapTarget(_connectionFreeEnd);
        if (_connectionSnap is { } snap)
            _connectionFreeEnd = HandlePosition(snap.Node, snap.Handle);

        Invalidate();
    }

    /// <summary>The nearest valid counter-handle within the connection radius.</summary>
    private (GraphNode Node, GraphHandle Handle)? FindSnapTarget(GraphPoint p)
    {
        (GraphNode Node, GraphHandle Handle)? best = null;
        float bestDistanceSquared = ConnectionRadius * ConnectionRadius;

        foreach (var node in Nodes)
        {
            if (!node.Visible || !node.Connectable)
                continue;

            foreach (var handle in node.Handles)
            {
                if (!handle.Connectable || !IsStructurallyValid(node, handle))
                    continue;

                var centre = HandlePosition(node, handle);
                float dx = p.X - centre.X;
                float dy = p.Y - centre.Y;
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared <= bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    best = (node, handle);
                }
            }
        }

        return best;
    }

    /// <summary>Strict mode: source connects to target only, and never to the same node.</summary>
    private bool IsStructurallyValid(GraphNode candidateNode, GraphHandle candidateHandle)
    {
        if (_connectionSourceNode is null || _connectionSourceHandle is null)
            return false;
        if (ReferenceEquals(candidateNode, _connectionSourceNode))
            return false;
        return candidateHandle.Kind != _connectionSourceHandle.Kind;
    }

    private void CompleteConnection()
    {
        var source = _connectionSourceNode;
        var sourceHandle = _connectionSourceHandle;
        var snap = _connectionSnap;
        ResetConnectionState();

        if (source is null || sourceHandle is null || snap is null)
            return;

        // Normalise so the edge always runs source -> target regardless of drag direction.
        var (fromNode, fromHandle, toNode, toHandle) =
            sourceHandle.Kind == HandleKind.Source
                ? (source, sourceHandle, snap.Value.Node, snap.Value.Handle)
                : (snap.Value.Node, snap.Value.Handle, source, sourceHandle);

        var connection = new GraphConnection(fromNode.Id, fromHandle.Id, toNode.Id, toHandle.Id);
        if (IsValidConnection is { } predicate && !predicate(connection))
            return;

        var creating = new GraphConnectionEventArgs(connection);
        ConnectionCreating?.Invoke(this, creating);
        if (creating.Cancel)
            return;

        var edge = new GraphEdge
        {
            SourceId = connection.SourceId,
            TargetId = connection.TargetId,
            SourceHandleId = connection.SourceHandleId,
            TargetHandleId = connection.TargetHandleId,
        };
        Edges.Add(edge);
        ConnectionCreated?.Invoke(this, new GraphConnectionEventArgs(connection) { Edge = edge });
    }

    private void CancelConnection()
    {
        ResetConnectionState();
        Invalidate();
    }

    private void ResetConnectionState()
    {
        _connectionSourceNode = null;
        _connectionSourceHandle = null;
        _connectionSnap = null;
        _mode = InteractionMode.None;
        ReleaseMouseCapture();
    }
}
```

Delete the `CancelConnection` stub from `NodeGraph.Keyboard.cs`.

- [ ] **Step 4: Route presses, moves and releases**

In `NodeGraph.Interaction.cs`, put handle detection **ahead of** edge picking in `OnMouseDown`:

```csharp
        if (button == MouseButton.Left && HandleAt(x, y) is { } handleHit)
        {
            BeginConnection(handleHit.Node, handleHit.Handle, x, y);
            return;
        }
```

In `OnMouseMove`, before the drag branch:

```csharp
        if (_mode == InteractionMode.Connecting)
        {
            UpdateConnection(x, y);
            return;
        }
```

In `OnMouseUp`, before the drag branch:

```csharp
        if (_mode == InteractionMode.Connecting)
        {
            CompleteConnection();
            return;
        }
```

`OnHostPressed` must also defer to handles, because a handle's in-bounds half is inside the host:

```csharp
    internal void OnHostPressed(GraphNodeHost host, MouseButton button, int hostX, int hostY)
    {
        if (button != MouseButton.Left)
            return;

        int screenX = host.X + hostX;
        int screenY = host.Y + hostY;
        if (HandleAt(screenX, screenY) is { } handleHit)
        {
            BeginConnection(handleHit.Node, handleHit.Handle, screenX, screenY);
            return;
        }

        if (!host.Node.Selected)
            SelectNode(host.Node);

        BeginNodeDrag(host.Node, screenX, screenY);
    }
```

- [ ] **Step 5: Paint the pending connection line**

In `NodeGraph.EdgeRendering.cs`, extend `OnPaintForeground` so the line paints above node content, before the marquee:

```csharp
        if (_mode == InteractionMode.Connecting && _connectionSourceNode is { } sourceNode && _connectionSourceHandle is { } sourceHandle)
        {
            var start = HandlePosition(sourceNode, sourceHandle);
            var context = new EdgeRouteContext(start, sourceHandle.Side, _connectionFreeEnd, Opposite(sourceHandle.Side));
            var path = RouterFor(ConnectionLineRouting).Route(context);
            var color = _connectionSnap is null ? Tokens.Border : Tokens.Primary.Base;

            var points = Flatten(path);
            for (int i = 1; i < points.Count; i++)
            {
                var a = GraphToScreen(points[i - 1].X, points[i - 1].Y);
                var b = GraphToScreen(points[i].X, points[i].Y);
                ctx.DrawLine(a.X, a.Y, b.X, b.Y, color, 2f);
            }
        }
```

with a small helper:

```csharp
    private static HandleSide Opposite(HandleSide side) =>
        side switch
        {
            HandleSide.Left => HandleSide.Right,
            HandleSide.Right => HandleSide.Left,
            HandleSide.Top => HandleSide.Bottom,
            _ => HandleSide.Top,
        };
```

The connection line paints in **screen** space because the overlay pass runs outside the edge layer's viewport transform.

- [ ] **Step 6: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphConnectionTests"`

Expected: PASS, 14 tests.

- [ ] **Step 7: Format and commit**

```bash
csharpier .
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
git add src/Darkraise.Win32UI/Controls/NodeGraph tests/Darkraise.Tests/Win32UI/NodeGraphConnectionTests.cs
git commit -m "feat(win32ui): add drag-to-connect to NodeGraph"
```

---

### Task 24: Fluent builder

**Files:**
- Create: `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`
- Modify: `src/Darkraise.Win32UI/Builder/View.cs`
- Test: `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs`

**Interfaces:**
- Produces: `public class NodeGraphBuilder : ViewBuilder<NodeGraph, NodeGraphBuilder>` with `Node(GraphNode)`, `Edge(GraphEdge)`, `NodeType(string, Func<GraphNode, Control>, IReadOnlyList<GraphHandle>?)`, `Snap(bool, int, int)`, `ZoomRange(float, float)`, `FitOnLoad(bool)`, `ConnectionLine(GraphEdgeRouting)`, `ValidateConnection(Func<GraphConnection, bool>)`.
- Produces: `public static NodeGraphBuilder NodeGraph() => new();` on `View`.

- [ ] **Step 1: Write the failing test**

Create `tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderTests
{
    public NodeGraphBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void Builder_AddsNodesAndEdges()
    {
        var graph = View
            .NodeGraph()
            .Node(new GraphNode { Id = "a", X = 0f, Y = 0f, Width = 50f, Height = 50f })
            .Node(new GraphNode { Id = "b", X = 200f, Y = 0f, Width = 50f, Height = 50f })
            .Edge(new GraphEdge { Id = "e", SourceId = "a", TargetId = "b" })
            .Build();

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void Builder_ConfiguresSnapping()
    {
        var graph = View.NodeGraph().Snap(true, 20, 25).Build();

        Assert.True(graph.SnapToGrid);
        Assert.Equal(20, graph.SnapGrid.Width);
        Assert.Equal(25, graph.SnapGrid.Height);
    }

    [Fact]
    public void Builder_ConfiguresZoomRangeAndFitOnLoad()
    {
        var graph = View.NodeGraph().ZoomRange(0.5f, 3f).FitOnLoad().Build();

        Assert.Equal(0.5f, graph.MinZoom, 3);
        Assert.Equal(3f, graph.MaxZoom, 3);
        Assert.True(graph.FitViewOnLoad);
    }

    [Fact]
    public void Builder_RegistersCustomNodeTypes()
    {
        var graph = View.NodeGraph().NodeType("custom", _ => View.Label("x").Build()).Node(new GraphNode { Id = "a", Type = "custom" }).Build();

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void Builder_SetsTheConnectionLineRoutingAndValidator()
    {
        var graph = View.NodeGraph().ConnectionLine(GraphEdgeRouting.SmoothStep).ValidateConnection(_ => false).Build();

        Assert.Equal(GraphEdgeRouting.SmoothStep, graph.ConnectionLineRouting);
        Assert.NotNull(graph.IsValidConnection);
    }

    [Fact]
    public void Builder_RegistersNodeTypesBeforeAddingNodes()
    {
        // A node added before its type is registered falls back to the default template.
        // This pins only that ordering does not throw.
        var graph = View.NodeGraph().Node(new GraphNode { Id = "a", Type = "late" }).NodeType("late", _ => View.Label("y").Build()).Build();

        Assert.NotNull(graph.Nodes["a"]);
    }
}
```

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBuilderTests"`

Expected: FAIL — `View.NodeGraph()` does not exist.

- [ ] **Step 3: Create the builder**

Create `src/Darkraise.Win32UI/Builder/NodeGraphBuilder.cs`:

```csharp
namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="NodeGraph"/>.</summary>
public class NodeGraphBuilder : ViewBuilder<NodeGraph, NodeGraphBuilder>
{
    public NodeGraphBuilder()
        : base(new NodeGraph()) { }

    /// <summary>Add a node to the graph.</summary>
    public NodeGraphBuilder Node(GraphNode node)
    {
        Control.Nodes.Add(node);
        return this;
    }

    /// <summary>Add an edge to the graph.</summary>
    public NodeGraphBuilder Edge(GraphEdge edge)
    {
        Control.Edges.Add(edge);
        return this;
    }

    /// <summary>Register a template that builds content for nodes of the given type.</summary>
    public NodeGraphBuilder NodeType(string type, Func<GraphNode, Control> contentFactory, IReadOnlyList<GraphHandle>? defaultHandles = null)
    {
        Control.RegisterNodeType(type, contentFactory, defaultHandles);
        return this;
    }

    public NodeGraphBuilder Snap(bool enabled = true, int cellWidth = 15, int cellHeight = 15)
    {
        Control.SnapToGrid = enabled;
        Control.SnapGrid = new Size(cellWidth, cellHeight);
        return this;
    }

    public NodeGraphBuilder ZoomRange(float min, float max)
    {
        Control.MinZoom = min;
        Control.MaxZoom = max;
        return this;
    }

    public NodeGraphBuilder FitOnLoad(bool fit = true)
    {
        Control.FitViewOnLoad = fit;
        return this;
    }

    public NodeGraphBuilder ConnectionLine(GraphEdgeRouting routing)
    {
        Control.ConnectionLineRouting = routing;
        return this;
    }

    public NodeGraphBuilder ValidateConnection(Func<GraphConnection, bool> predicate)
    {
        Control.IsValidConnection = predicate;
        return this;
    }
}
```

Add to `src/Darkraise.Win32UI/Builder/View.cs`, beside the other control factories near line 63:

```csharp
    public static NodeGraphBuilder NodeGraph() => new();
```

- [ ] **Step 4: Run to verify it passes**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~NodeGraphBuilderTests"`

Expected: PASS, 6 tests.

The repo has a `BuilderParitySweepTests` suite that checks every control has a builder; run it and fix anything it reports:

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~BuilderParitySweepTests"`

- [ ] **Step 5: Format and commit**

```bash
csharpier .
git add src/Darkraise.Win32UI/Builder tests/Darkraise.Tests/Win32UI/NodeGraphBuilderTests.cs
git commit -m "feat(win32ui): add NodeGraph fluent builder"
```

---

### Task 25: Demo page and milestone close

**Files:**
- Create: a demo page under `samples/Darkraise.Win32UIDemo/Demos/`
- Modify: whatever registers demo pages in `samples/Darkraise.Win32UIDemo`

**Interfaces:**
- Consumes: the whole public `NodeGraph` surface.
- Produces: a demo entry visible in the sample app's navigation.

This task has no unit tests; it is the visual confirmation step, and the risk it retires is real — a graph that passes every headless test can still look wrong.

- [ ] **Step 1: Read how existing demo pages are registered**

Read two existing demos under `samples/Darkraise.Win32UIDemo/Demos/` and the navigation that lists them. Follow that structure exactly. Do not invent a new registration mechanism.

- [ ] **Step 2: Build the demo page**

The page must exercise every Spec 1 feature, because it is the only place they are seen together:

- Four or five nodes using the built-in `default`, `input` and `output` types, plus one **custom** registered type whose content includes a real interactive control — a `TextBox` and a `ComboBox` — to prove hosting works.
- Edges between them covering all five routings, so each router is visible.
- A toolbar row with zoom in, zoom out and fit-view buttons wired to `ZoomIn()`, `ZoomOut()` and `FitView()`.
- A checkbox bound to `SnapToGrid`.
- A status line showing the current zoom, updated from the graph, so the zoom ladder is observable.

- [ ] **Step 3: Run the app and verify by eye**

Launch the demo (follow the sample's usual run command) and confirm each of these, at zoom 0.5, 1, 2 and 4:

1. Nodes render crisply and do not jitter while dragging at 4x zoom.
2. The `TextBox` inside the custom node accepts focus and typing, and its caret lands under the cursor — this is the Phase 0 fix paying off.
3. The `ComboBox` dropdown inside the custom node opens **aligned to the control**, not offset — the Popover half of the Phase 0 fix.
4. Dragging from a source handle draws a connection line that snaps to a target handle and turns the accent colour.
5. Marquee selection with Shift selects intersecting nodes; Delete removes them and their edges.
6. Panning does not leave node hosts painted outside the canvas bounds.
7. Clicking a node without deliberately moving the mouse, at both 1x and 4x zoom, does not shift its position. If it does, apply the `SM_CXDRAG` threshold as Task 20's note provides for.

Record anything that fails as a bug and fix it before closing the milestone. Do not skip this step because the tests pass.

- [ ] **Step 4: Close the milestone**

```bash
csharpier .
dotnet build "Darkraise Framework.slnx"
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj
git add samples/Darkraise.Win32UIDemo
git commit -m "feat(win32ui): add NodeGraph demo page"
dotnet build-server shutdown
```

Confirm 0 test failures and a warning count at or below 394. Kill any lingering `testhost`, `vstest.console` or demo-app process started during this task.

---

## Spec coverage check

| Spec section | Covered by |
| --- | --- |
| 5 Coordinate architecture | Tasks 10, 12, 16 |
| 5.4 Precision guarantees | Task 10 (`HostBounds_RoundOnceSoFractionalPositionsDoNotDrift`) |
| 5.5 Documented limitations | Task 25 step 3 (verified in the demo) |
| 6 Phase 0 coordinate fix | Tasks 1–4 |
| 7 Graph model | Tasks 5–8 |
| 8 Node type registry | Task 11 |
| 9 Handles and connection | Tasks 22, 23 |
| 10 Edge routing | Tasks 13–15, 17 |
| 11 Interaction | Tasks 12, 18–21, 23 |
| 12 Rendering, theming, clipping | Tasks 12, 16, 19, 22 |
| 13 File layout | All tasks; `NodeGraphEvents.cs` in Task 18 |
| 14 Testing strategy | Every task; ~150 tests total across the milestone |
| 15 Risks | Task 1 step 5 and Task 25 step 3 (warning budget, visual confirmation) |
| 16 Explicit cuts | Not implemented, by design |

Two deliberate deviations from the spec's estimates, both recorded here rather than silently absorbed. First, the spec projected roughly 300 to 325 tests; this plan specifies about 150 concrete ones. The gap is the spec's per-area padding, and the implementer should add cases wherever a task's tests feel thin rather than treating 150 as a target. Second, the spec describes retained `IPathBuilder` geometry per edge, while Task 16 paints the flattened polyline directly; the note in that task explains when to switch, and the caching invariant the spec actually cares about — that pan and zoom never rebuild geometry — is preserved and tested either way.








